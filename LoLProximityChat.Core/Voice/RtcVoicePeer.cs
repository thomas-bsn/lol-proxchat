using Concentus;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace LoLProximityChat.Core.Voice;

// One WebRTC connection (SIPSorcery) carrying Opus 48 kHz mono 20 ms both ways, as proven by VoiceProof (#42).
// No trickle: the offer and the answer go out once ICE gathering is done, candidates inside.
public sealed class RtcVoicePeer : IVoicePeer
{
    const int Rate = 48000, Frame = 960;
    static readonly TimeSpan GatherTimeout = TimeSpan.FromSeconds(5); // STUN can be slow: send what we have

    readonly RTCPeerConnection _pc;
    readonly TaskCompletionSource _gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly JitterBuffer _jitter = new();
    readonly GainRamp _gain = new();
    readonly IOpusDecoder _decoder = OpusCodecFactory.CreateDecoder(Rate, 1);
    readonly float[] _pcm = new float[Rate * 120 / 1000]; // the longest Opus frame
    volatile float _volume;

    public event Action? Failed;
    public bool Connected => _pc.connectionState == RTCPeerConnectionState.connected;
    public float Volume { get => _volume; set => _volume = value; }
    public double BufferedMs => _jitter.BufferedMs;

    public RtcVoicePeer(IReadOnlyList<IceServer> iceServers)
    {
        _pc = new RTCPeerConnection(new RTCConfiguration
        {
            iceServers = iceServers.Select(s => new RTCIceServer { urls = s.Urls, username = s.Username, credential = s.Credential }).ToList(),
        });
        _pc.addTrack(new MediaStreamTrack(
            new List<AudioFormat> { new(AudioCodecsEnum.OPUS, 111, Rate, 2, "minptime=10;useinbandfec=1") },
            MediaStreamStatusEnum.SendRecv));
        _pc.onicegatheringstatechange += s => { if (s == RTCIceGatheringState.complete) _gathered.TrySetResult(); };
        _pc.onconnectionstatechange += s =>
        {
            if (s is RTCPeerConnectionState.failed or RTCPeerConnectionState.disconnected) Failed?.Invoke();
        };
        _pc.OnRtpPacketReceived += (_, media, packet) =>
        {
            if (media != SDPMediaTypesEnum.audio) return;
            try
            {
                var samples = _decoder.Decode(packet.Payload, _pcm, _pcm.Length, false);
                _jitter.Write(_pcm.AsSpan(0, samples));
            }
            catch (Exception) { } // one bad packet: a 20 ms gap, the jitter buffer covers it
        };
    }

    public async Task<string> CreateOfferAsync()
    {
        await _pc.setLocalDescription(_pc.createOffer());
        return await LocalDescriptionAsync();
    }

    public async Task<string> AcceptOfferAsync(string offer)
    {
        Remote(RTCSdpType.offer, offer);
        await _pc.setLocalDescription(_pc.createAnswer());
        return await LocalDescriptionAsync();
    }

    public void AcceptAnswer(string answer) => Remote(RTCSdpType.answer, answer);

    public void SendOpus(byte[] opus)
    {
        if (Connected) _pc.SendAudio(Frame, opus);
    }

    public void Read(Span<float> output)
    {
        _jitter.Read(output);
        _gain.Apply(output, _volume);
    }

    public void Close() => _pc.close();

    void Remote(RTCSdpType type, string sdp)
    {
        var result = _pc.setRemoteDescription(new RTCSessionDescriptionInit { type = type, sdp = sdp });
        if (result != SetDescriptionResultEnum.OK) throw new InvalidOperationException($"remote {type} refused: {result}");
    }

    async Task<string> LocalDescriptionAsync()
    {
        if (_pc.iceGatheringState == RTCIceGatheringState.complete) _gathered.TrySetResult(); // may finish before the handler was attached
        await Task.WhenAny(_gathered.Task, Task.Delay(GatherTimeout));
        return _pc.localDescription.sdp.ToString();
    }
}
