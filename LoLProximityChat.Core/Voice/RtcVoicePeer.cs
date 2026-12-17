using Concentus;
using IceServer = LoLProximityChat.Core.Services.IceServer; // not SIPSorcery's
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;

namespace LoLProximityChat.Core.Voice;

// One WebRTC connection (SIPSorcery) carrying Opus 48 kHz mono 20 ms both ways, as proven by VoiceProof (#42).
// No trickle: the offer and the answer go out once ICE gathering is done, candidates inside.
// The connection itself is made at the first offer or answer: the ICE servers are only known once in the room (#44).
public sealed class RtcVoicePeer : IVoicePeer
{
    const int Rate = 48000, Frame = 960;
    static readonly TimeSpan GatherTimeout = TimeSpan.FromSeconds(5); // STUN can be slow: send what we have

    readonly Func<Task<IReadOnlyList<IceServer>>> _iceServers;
    readonly ConnectionDrop _drop = new();
    RTCPeerConnection? _pc;
    bool _closed;
    readonly object _lock = new();
    readonly TaskCompletionSource _gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly JitterBuffer _jitter = new();
    readonly GainRamp _gain = new();
    readonly IOpusDecoder _decoder = OpusCodecFactory.CreateDecoder(Rate, 1);
    readonly float[] _pcm = new float[Rate * 120 / 1000]; // the longest Opus frame
    volatile float _volume;

    public event Action? Failed
    {
        add => _drop.Failed += value;
        remove => _drop.Failed -= value;
    }
    public bool Connected => _pc?.connectionState == RTCPeerConnectionState.connected;
    public float Volume { get => _volume; set => _volume = value; }
    public double BufferedMs => _jitter.BufferedMs;

    public RtcVoicePeer(Func<Task<IReadOnlyList<IceServer>>> iceServers) => _iceServers = iceServers;

    async Task<RTCPeerConnection> ConnectionAsync()
    {
        var servers = await _iceServers();
        lock (_lock)
        {
            if (_closed) throw new ObjectDisposedException("voice peer closed");
            return _pc ??= Create(servers);
        }
    }

    RTCPeerConnection Create(IReadOnlyList<IceServer> servers)
    {
        var pc = new RTCPeerConnection(new RTCConfiguration
        {
            iceServers = servers.SelectMany(s => s.Urls.Select(url => new RTCIceServer { urls = url, username = s.Username, credential = s.Credential })).ToList(),
        });
        pc.addTrack(new MediaStreamTrack(
            new List<AudioFormat> { new(AudioCodecsEnum.OPUS, 111, Rate, 2, "minptime=10;useinbandfec=1") },
            MediaStreamStatusEnum.SendRecv));
        pc.onicegatheringstatechange += s => { if (s == RTCIceGatheringState.complete) _gathered.TrySetResult(); };
        pc.onconnectionstatechange += _drop.OnState;
        pc.OnRtpPacketReceived += (_, media, packet) =>
        {
            if (media != SDPMediaTypesEnum.audio) return;
            try
            {
                var samples = _decoder.Decode(packet.Payload, _pcm, _pcm.Length, false);
                _jitter.Write(_pcm.AsSpan(0, samples));
            }
            catch (Exception) { } // one bad packet: a 20 ms gap, the jitter buffer covers it
        };
        return pc;
    }

    public async Task<string> CreateOfferAsync()
    {
        var pc = await ConnectionAsync();
        await pc.setLocalDescription(pc.createOffer());
        return await LocalDescriptionAsync(pc);
    }

    public async Task<string> AcceptOfferAsync(string offer)
    {
        var pc = await ConnectionAsync();
        Remote(pc, RTCSdpType.offer, offer);
        await pc.setLocalDescription(pc.createAnswer());
        return await LocalDescriptionAsync(pc);
    }

    public void AcceptAnswer(string answer)
    {
        if (_pc != null) Remote(_pc, RTCSdpType.answer, answer); // no connection yet: not our offer's answer
    }

    public void SendOpus(byte[] opus)
    {
        if (Connected) _pc!.SendAudio(Frame, opus);
    }

    public void Read(Span<float> output)
    {
        _jitter.Read(output);
        _gain.Apply(output, _volume);
    }

    public void Close()
    {
        lock (_lock)
        {
            _closed = true;
            _pc?.close();
        }
    }

    static void Remote(RTCPeerConnection pc, RTCSdpType type, string sdp)
    {
        var result = pc.setRemoteDescription(new RTCSessionDescriptionInit { type = type, sdp = sdp });
        if (result != SetDescriptionResultEnum.OK) throw new InvalidOperationException($"remote {type} refused: {result}");
    }

    async Task<string> LocalDescriptionAsync(RTCPeerConnection pc)
    {
        if (pc.iceGatheringState == RTCIceGatheringState.complete) _gathered.TrySetResult(); // may finish before the handler was attached
        await Task.WhenAny(_gathered.Task, Task.Delay(GatherTimeout));
        return pc.localDescription.sdp.ToString();
    }
}

// When a connection counts as lost: "failed" at once, "disconnected" only if it lasts Grace. ICE often says
// disconnected for a 1 s Wi-Fi blip and comes back on its own; redialing then costs 7-10 s of silence.
public sealed class ConnectionDrop(Func<TimeSpan, Task>? delay = null)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(5);

    readonly Func<TimeSpan, Task> _delay = delay ?? (t => Task.Delay(t));
    int _changes; // a disconnection is still the current state if nothing changed since

    public event Action? Failed;

    public void OnState(RTCPeerConnectionState state)
    {
        var change = Interlocked.Increment(ref _changes);
        if (state == RTCPeerConnectionState.failed) Failed?.Invoke();
        else if (state == RTCPeerConnectionState.disconnected) _ = FailIfStillDownAsync(change);
    }

    async Task FailIfStillDownAsync(int change)
    {
        await _delay(Grace);
        if (Volatile.Read(ref _changes) == change) Failed?.Invoke();
    }
}
