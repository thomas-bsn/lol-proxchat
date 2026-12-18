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
    const float Audible = 0.01f; // -40 dBFS as heard: a player sending silence (TalkGate closed) is below
    readonly Dictionary<string, long> _lastHeard = new(); // Riot ID -> Environment.TickCount64 of the last audible buffer
    readonly HashSet<string> _talking = new();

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
        signalR.OnPlayerJoined += name => _room.PlayerPresentAsync(name).LogErrors("Voice");
        signalR.OnPlayerLeft += _room.PlayerLeft;
        signalR.OnSignalReceived += (from, kind, payload) => _room.SignalAsync(from, kind, payload).LogErrors("Voice");
        signalR.OnVolumesUpdated += _room.SetVolumes;
        signalR.OnListenersUpdated += _room.SetListeners;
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

    public void Leave()
    {
        _room.Leave();
        Talking([]);
    }

    // Who we hear talking (the cards' green ring), by Riot ID. Only what we hear, after the proximity volume:
    // a player too far or dead for us never shows talking, the ring would tell where they are (LoLProxChat audio.ts:705-722).
    // Raised on the playback thread: post it to the UI thread.
    public event Action<string, bool>? TalkingChanged;

    public bool IsTalking(string riotId)
    {
        lock (_talking) return _talking.Contains(riotId);
    }

    // Riot IDs we hear, for the diagnostic
    public IEnumerable<string> ConnectedPeers => _room.Peers.Where(p => p.peer.Connected).Select(p => p.name);

    // Capture thread: any number of samples, sent by 20 ms Opus frames to the connected peers that hear us (#63)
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
            _room.SendOpus(_encoded[..length]);
        }
    }

    // Playback thread: every peer at its volume, summed
    public void ReadMix(Span<float> output)
    {
        output.Clear();
        if (_mixTemp.Length < output.Length) _mixTemp = new float[output.Length];
        var temp = _mixTemp.AsSpan(0, output.Length);
        var now = Environment.TickCount64;
        var heard = new List<string>();
        foreach (var (name, peer) in _room.Peers)
        {
            peer.Read(temp);
            var peak = 0f;
            for (var i = 0; i < output.Length; i++)
            {
                output[i] += temp[i];
                peak = Math.Max(peak, Math.Abs(temp[i]));
            }
            if (peak >= Audible) _lastHeard[name] = now;
            if (_lastHeard.TryGetValue(name, out var last) && now - last < TalkGate.Hold.TotalMilliseconds) heard.Add(name);
        }
        Talking(heard);
    }

    void Talking(List<string> now)
    {
        List<(string, bool)> changes;
        lock (_talking)
        {
            changes = now.Where(n => !_talking.Contains(n)).Select(n => (n, true))
                .Concat(_talking.Where(n => !now.Contains(n)).Select(n => (n, false))).ToList();
            if (changes.Count == 0) return;
            _talking.Clear();
            _talking.UnionWith(now);
        }
        foreach (var (name, talking) in changes) TalkingChanged?.Invoke(name, talking);
    }

    public ValueTask DisposeAsync()
    {
        Leave();
        return ValueTask.CompletedTask;
    }
}
