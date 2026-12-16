using Concentus;
using Concentus.Enums;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Core.Voice;

public record IceServer(string Urls, string? Username = null, string? Credential = null);

// The room's voice (#45): one WebRTC peer per other player, each heard at the volume the server computes.
// Audio devices stay outside (WindowsAudio): they push the mic in SendMic and pull the speakers from ReadMix,
// both 48 kHz mono float. No Windows dependency: tested on Linux.
public sealed class VoiceSession : IAsyncDisposable
{
    const int Frame = 960; // 20 ms at 48 kHz

    // The single source of ICE servers. #44 plugs the server's TURN credentials here.
    public static Task<IReadOnlyList<IceServer>> DefaultIceServers() =>
        Task.FromResult<IReadOnlyList<IceServer>>([new IceServer("stun:stun.l.google.com:19302")]);

    readonly Func<Task<IReadOnlyList<IceServer>>> _iceServers;
    readonly VoiceRoom _room;
    IReadOnlyList<IceServer> _ice = [];

    readonly IOpusEncoder _encoder = OpusCodecFactory.CreateEncoder(48000, 1, OpusApplication.OPUS_APPLICATION_VOIP);
    readonly float[] _frame = new float[Frame];
    readonly byte[] _encoded = new byte[1275]; // the largest Opus packet
    int _framed;
    float[] _mixTemp = [];

    public VoiceSession(SignalRClient signalR, Func<Task<IReadOnlyList<IceServer>>>? iceServers = null)
    {
        _iceServers = iceServers ?? DefaultIceServers;
        _encoder.Bitrate = 32000;
        _room = new VoiceRoom(_ => new RtcVoicePeer(_ice), signalR.SendSignalAsync);

        signalR.OnExistingPlayers += names =>
        {
            foreach (var name in names) _room.PlayerPresentAsync(name).LogErrors("Voice");
        };
        signalR.OnPlayerJoined += (name, _) => _room.PlayerPresentAsync(name).LogErrors("Voice");
        signalR.OnPlayerLeft += _room.PlayerLeft;
        signalR.OnSignalReceived += (from, kind, payload) => _room.SignalAsync(from, kind, payload).LogErrors("Voice");
        signalR.OnVolumesUpdated += _room.SetVolumes;
    }

    // Before SignalRClient.JoinGameAsync (its ExistingPlayers start the calls). ICE servers are fetched per room.
    public async Task JoinAsync(string me)
    {
        _room.Leave();
        _ice = await _iceServers();
        _room.Join(me);
    }

    public void Leave() => _room.Leave();

    // Riot IDs we hear, for the diagnostic
    public IEnumerable<string> ConnectedPeers => _room.Peers.Where(p => p.peer.Connected).Select(p => p.name);

    // Capture thread: any number of samples, sent by 20 ms Opus frames to every connected peer
    public void SendMic(ReadOnlySpan<float> samples)
    {
        while (samples.Length > 0)
        {
            var n = Math.Min(Frame - _framed, samples.Length);
            samples[..n].CopyTo(_frame.AsSpan(_framed));
            samples = samples[n..];
            if ((_framed += n) < Frame) return;
            _framed = 0;
            var length = _encoder.Encode(_frame, Frame, _encoded, _encoded.Length);
            var packet = _encoded[..length];
            foreach (var (_, peer) in _room.Peers) peer.SendOpus(packet);
        }
    }

    // Playback thread: every peer at its volume, summed
    public void ReadMix(Span<float> output)
    {
        output.Clear();
        if (_mixTemp.Length < output.Length) _mixTemp = new float[output.Length];
        var temp = _mixTemp.AsSpan(0, output.Length);
        foreach (var (_, peer) in _room.Peers)
        {
            peer.Read(temp);
            for (var i = 0; i < output.Length; i++) output[i] += temp[i];
        }
    }

    public ValueTask DisposeAsync()
    {
        _room.Leave();
        return ValueTask.CompletedTask;
    }
}
