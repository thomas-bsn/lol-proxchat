using Concentus;
using Concentus.Enums;
using LoLProximityChat.Core.Services;

namespace LoLProximityChat.Core.Voice;

// The room's voice (#45): one WebRTC peer per other player, each heard at the volume the server computes.
// Audio devices stay outside (WindowsAudio): they push the mic in SendMic and pull the speakers from ReadMix,
// both 48 kHz mono float. No Windows dependency: tested on Linux.
public sealed class VoiceSession : IAsyncDisposable
{
    const int Frame = 960; // 20 ms at 48 kHz

    static readonly IReadOnlyList<IceServer> Stun = [new IceServer(["stun:stun.l.google.com:19302"], null, null)];

    readonly Func<Task<IReadOnlyList<IceServer>>> _iceServers;
    readonly VoiceRoom _room;
    readonly object _iceLock = new();
    Task<IReadOnlyList<IceServer>>? _ice; // asked once per room, by its first call

    readonly IOpusEncoder _encoder = OpusCodecFactory.CreateEncoder(48000, 1, OpusApplication.OPUS_APPLICATION_VOIP);
    readonly float[] _frame = new float[Frame];
    readonly byte[] _encoded = new byte[1275]; // the largest Opus packet
    int _framed;
    float[] _mixTemp = [];

    // iceServers: the single source of ICE servers, asked once the player is in its room.
    // Default: the server's STUN + TURN with fresh credentials (#44), STUN only if it gives none.
    public VoiceSession(SignalRClient signalR, Func<Task<IReadOnlyList<IceServer>>>? iceServers = null)
    {
        _iceServers = iceServers ?? (async () => await signalR.GetIceServersAsync() is { Count: > 0 } servers ? servers : Stun);
        _encoder.Bitrate = 32000;
        _room = new VoiceRoom(_ => new RtcVoicePeer(IceServersAsync), signalR.SendSignalAsync);

        signalR.OnExistingPlayers += names =>
        {
            foreach (var name in names) _room.PlayerPresentAsync(name).LogErrors("Voice");
        };
        signalR.OnPlayerJoined += (name, _) => _room.PlayerPresentAsync(name).LogErrors("Voice");
        signalR.OnPlayerLeft += _room.PlayerLeft;
        signalR.OnSignalReceived += (from, kind, payload) => _room.SignalAsync(from, kind, payload).LogErrors("Voice");
        signalR.OnVolumesUpdated += _room.SetVolumes;
    }

    // Before SignalRClient.JoinGameAsync: its ExistingPlayers start the calls
    public void Join(string me)
    {
        _room.Join(me);
        lock (_iceLock) _ice = null;
    }

    Task<IReadOnlyList<IceServer>> IceServersAsync()
    {
        lock (_iceLock) return _ice ??= FetchIceServersAsync();
    }

    async Task<IReadOnlyList<IceServer>> FetchIceServersAsync()
    {
        // shortcut: a failed fetch gives STUN only for the whole room; ask again per call if strict NATs suffer from it
        try { return await _iceServers(); }
        catch (Exception e)
        {
            Console.WriteLine($"[Voice] ICE servers: {e.Message}");
            return Stun;
        }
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
