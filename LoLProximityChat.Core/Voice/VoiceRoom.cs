namespace LoLProximityChat.Core.Voice;

// One WebRTC connection to another player of the room, as VoiceRoom sees it
public interface IVoicePeer
{
    Task<string> CreateOfferAsync();
    Task<string> AcceptOfferAsync(string offer); // returns the answer
    void AcceptAnswer(string answer);
    bool Connected { get; }
    event Action? Failed; // the connection is lost or could not be made
    float Volume { get; set; } // 0..1, from the server's VolumesUpdated
    void SendOpus(byte[] opus); // one 20 ms frame of our voice, dropped while not connected
    void Read(Span<float> output); // its voice, at Volume, for the mixer
    void Close();
}

// Who we hold a voice connection to in the room, and who calls whom (#45). No Windows dependency: tested on Linux.
// The smaller Riot ID offers (VoicePeers.ShouldOffer), the other answers. Peers come and go with the room's
// ExistingPlayers / PlayerJoined / PlayerLeft; a PlayerJoined for a name we hold a peer for is a reconnection: new peer.
public sealed class VoiceRoom(
    Func<string, IVoicePeer> createPeer,
    Func<string, string, string, Task<bool>> sendSignal, // to, kind, payload: SignalRClient.SendSignalAsync
    Func<TimeSpan, Task>? delay = null,
    TimeProvider? time = null)
{
    readonly Func<TimeSpan, Task> _delay = delay ?? (t => Task.Delay(t));
    readonly TimeProvider _time = time ?? TimeProvider.System;
    readonly object _lock = new();
    readonly Dictionary<string, IVoicePeer> _peers = new();
    Dictionary<string, float> _volumes = new();
    HashSet<string> _listeners = new(); // who hears us, from the server's ListenersUpdated: nobody until it says
    DateTimeOffset _listenersAt;
    string? _me;

    // Before SignalRClient.JoinGameAsync: the server answers it with ExistingPlayers
    public void Join(string me)
    {
        Leave();
        lock (_lock) _me = me;
    }

    // Hangs up everyone; events still arriving for the old room are ignored
    public void Leave()
    {
        lock (_lock)
        {
            _me = null;
            foreach (var peer in _peers.Values) peer.Close();
            _peers.Clear();
            _volumes = new();
            _listeners = new();
        }
    }

    public (string name, IVoicePeer peer)[] Peers
    {
        get { lock (_lock) return _peers.Select(p => (p.Key, p.Value)).ToArray(); }
    }

    public void PlayerLeft(string name)
    {
        lock (_lock) Drop(name);
    }

    // Lists come ~4x/s while the room sends positions; the server only recomputes on those, so an old list means nobody
    public static readonly TimeSpan ListenersExpiry = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15); // ICE gathering alone can take 5 s per side

    // From ExistingPlayers (we joined) and PlayerJoined (they joined, or came back)
    public Task PlayerPresentAsync(string name) => DialAsync(name, replacing: null);

    // Only the offerer calls again; the other side gets a new offer and swaps its peer for a new one
    async Task DialAsync(string name, IVoicePeer? replacing)
    {
        IVoicePeer peer;
        lock (_lock)
        {
            if (_me == null || name == _me) return;
            if (replacing != null && _peers.GetValueOrDefault(name) != replacing) return; // already replaced, or gone
            Drop(name);
            if (!Services.VoicePeers.ShouldOffer(_me, name)) return; // its offer will come
            peer = Add(name);
            peer.Failed += () => _ = RetryAsync(name, peer);
        }
        bool sent;
        try
        {
            var offer = await peer.CreateOfferAsync();
            if (!IsCurrent(name, peer)) return;
            sent = await sendSignal(name, "offer", offer);
        }
        catch (Exception e)
        {
            Console.WriteLine($"[Voice] offer to {name}: {e.Message}");
            sent = false;
        }
        _ = sent ? WatchAsync(name, peer) : RetryAsync(name, peer);
    }

    async Task RetryAsync(string name, IVoicePeer peer)
    {
        await _delay(RetryDelay);
        await DialAsync(name, peer);
    }

    async Task WatchAsync(string name, IVoicePeer peer)
    {
        await _delay(ConnectTimeout);
        if (!peer.Connected) await DialAsync(name, peer);
    }

    public async Task SignalAsync(string from, string kind, string payload)
    {
        if (kind == "answer")
        {
            lock (_lock) _peers.GetValueOrDefault(from)?.AcceptAnswer(payload);
            return;
        }
        if (kind != "offer") return;
        IVoicePeer peer;
        lock (_lock)
        {
            if (_me == null || from == _me || Services.VoicePeers.ShouldOffer(_me, from)) return; // we are the one who calls it
            Drop(from); // a new offer: it reconnects
            peer = Add(from);
        }
        // a bad offer only costs this call: the offerer calls again when it gets no connection
        var answer = await peer.AcceptOfferAsync(payload);
        if (IsCurrent(from, peer)) await sendSignal(from, "answer", answer);
    }

    // VolumesUpdated: a player the server leaves out is not in its room (anymore): silent
    public void SetVolumes(Dictionary<string, float> volumes)
    {
        lock (_lock)
        {
            _volumes = volumes;
            foreach (var (name, peer) in _peers) peer.Volume = volumes.GetValueOrDefault(name);
        }
    }

    // ListenersUpdated (#63): the server decides who receives our voice, so a modified client out of range gets nothing
    public void SetListeners(List<string> names)
    {
        lock (_lock)
        {
            if (_me == null) return; // a late event from the room we left
            _listeners = names.ToHashSet();
            _listenersAt = _time.GetUtcNow();
        }
    }

    // Capture thread: one Opus frame of our voice, to the peers that hear us only
    public void SendOpus(byte[] packet)
    {
        IVoicePeer[] to;
        lock (_lock)
        {
            if (_time.GetUtcNow() - _listenersAt > ListenersExpiry) return;
            to = _peers.Where(p => _listeners.Contains(p.Key)).Select(p => p.Value).ToArray();
        }
        foreach (var peer in to) peer.SendOpus(packet);
    }

    IVoicePeer Add(string name)
    {
        var peer = _peers[name] = createPeer(name);
        peer.Volume = _volumes.GetValueOrDefault(name); // silent until the server gives its volume
        return peer;
    }

    void Drop(string name)
    {
        if (_peers.Remove(name, out var old)) old.Close();
    }

    bool IsCurrent(string name, IVoicePeer peer)
    {
        lock (_lock) return _peers.GetValueOrDefault(name) == peer;
    }
}
