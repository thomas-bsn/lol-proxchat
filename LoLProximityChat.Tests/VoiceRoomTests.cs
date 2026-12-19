using LoLProximityChat.Core.Voice;

namespace LoLProximityChat.Tests;

public class VoiceRoomTests
{
    class FakePeer(string name) : IVoicePeer
    {
        public readonly string Name = name;
        public string? Offer, Answer;
        public bool Closed;
        public bool Connected { get; set; }
        public float Volume { get; set; }
        public event Action? Failed;
        public void Fail() => Failed?.Invoke();
        public Task<string> CreateOfferAsync() => Task.FromResult($"offer to {Name}");
        public Task<string> AcceptOfferAsync(string offer) { Offer = offer; return Task.FromResult($"answer to {Name}"); }
        public void AcceptAnswer(string answer) => Answer = answer;
        public int Sent;
        public void SendOpus(byte[] opus) => Sent++;
        public void Read(Span<float> output) => output.Clear();
        public void Close() => Closed = true;
    }

    // Everything the room created and sent, and the delays it waits on, released by hand
    class Harness
    {
        public readonly List<FakePeer> Peers = [];
        public readonly List<(string to, string kind, string payload)> Sent = [];
        public readonly List<(TimeSpan time, TaskCompletionSource done)> Waits = [];
        public bool Accept = true; // what the server answers to SendSignal
        public readonly VoiceRoom Room;
        public readonly ManualTime Time = new();

        public Harness(string me, bool join = true)
        {
            Room = new VoiceRoom(
                name => { var p = new FakePeer(name); Peers.Add(p); return p; },
                (to, kind, payload) => { Sent.Add((to, kind, payload)); return Task.FromResult(Accept); },
                time => { var tcs = new TaskCompletionSource(); Waits.Add((time, tcs)); return tcs.Task; },
                Time);
            if (join) Room.Join(me);
        }

        public FakePeer Live(string name) => Peers.Last(p => p.Name == name && !p.Closed);
    }

    [Fact]
    public async Task The_smaller_riot_id_offers_and_the_other_waits_for_its_offer()
    {
        var bob = new Harness("Bob");
        await bob.Room.PlayerPresentAsync("Alice");
        await bob.Room.PlayerPresentAsync("Zed");

        Assert.Equal([("Zed", "offer", "offer to Zed")], bob.Sent); // Bob < Zed: Bob calls; Alice < Bob: Alice will

        await bob.Room.SignalAsync("Alice", "offer", "alice's offer");
        Assert.Equal("alice's offer", bob.Live("Alice").Offer);
        Assert.Equal(("Alice", "answer", "answer to Alice"), bob.Sent[^1]);

        await bob.Room.SignalAsync("Zed", "answer", "zed's answer");
        Assert.Equal("zed's answer", bob.Live("Zed").Answer);
    }

    [Fact]
    public async Task Each_peer_plays_at_the_volume_the_server_gives_it_and_is_silent_until_then()
    {
        var bob = new Harness("Bob");
        await bob.Room.PlayerPresentAsync("Zed");
        Assert.Equal(0f, bob.Live("Zed").Volume);

        bob.Room.SetVolumes(new() { ["Zed"] = 0.5f, ["Yasuo"] = 1f });
        Assert.Equal(0.5f, bob.Live("Zed").Volume);

        await bob.Room.PlayerPresentAsync("Yasuo"); // connected after the volume came: gets it at once
        Assert.Equal(1f, bob.Live("Yasuo").Volume);

        bob.Room.SetVolumes(new() { ["Yasuo"] = 0.2f }); // Zed missing: no longer in the room for the server
        Assert.Equal(0f, bob.Live("Zed").Volume);
    }

    [Fact]
    public async Task A_player_who_leaves_is_hung_up_and_leaving_the_room_hangs_up_everyone()
    {
        var bob = new Harness("Bob");
        await bob.Room.PlayerPresentAsync("Yasuo");
        await bob.Room.PlayerPresentAsync("Zed");

        bob.Room.PlayerLeft("Yasuo");
        Assert.True(bob.Peers[0].Closed);
        Assert.False(bob.Peers[1].Closed);

        bob.Room.Leave();
        Assert.True(bob.Peers[1].Closed);
        await bob.Room.PlayerPresentAsync("Zed"); // a late event from the old room
        Assert.Equal(2, bob.Peers.Count);
    }

    [Fact]
    public async Task A_player_who_joins_again_gets_a_fresh_connection()
    {
        var bob = new Harness("Bob");
        await bob.Room.PlayerPresentAsync("Zed");
        var first = bob.Live("Zed");

        await bob.Room.PlayerPresentAsync("Zed"); // Zed lost the server and came back

        Assert.True(first.Closed);
        Assert.NotSame(first, bob.Live("Zed"));
        Assert.Equal(2, bob.Sent.Count(s => s.kind == "offer"));
    }

    [Fact]
    public async Task A_dropped_connection_is_called_again_by_the_offerer_after_a_pause()
    {
        var bob = new Harness("Bob");
        await bob.Room.PlayerPresentAsync("Zed");
        await bob.Room.SignalAsync("Alice", "offer", "alice's offer");
        var zed = bob.Live("Zed");
        zed.Connected = true;

        bob.Live("Alice").Fail(); // Alice calls back, not Bob
        zed.Fail();
        var retry = bob.Waits.Single(w => w.time == VoiceRoom.RetryDelay);
        Assert.Equal(1, bob.Sent.Count(s => s.kind == "offer")); // not before the pause
        retry.done.SetResult();

        Assert.True(zed.Closed);
        Assert.Equal(2, bob.Sent.Count(s => s.to == "Zed" && s.kind == "offer"));
        Assert.Equal(3, bob.Peers.Count);
    }

    [Fact]
    public async Task An_offer_left_unanswered_is_sent_again()
    {
        var bob = new Harness("Bob");
        await bob.Room.PlayerPresentAsync("Zed");
        await bob.Room.PlayerPresentAsync("Yasuo");
        bob.Live("Yasuo").Connected = true;

        foreach (var w in bob.Waits.Where(w => w.time == VoiceRoom.ConnectTimeout).ToList()) w.done.SetResult();

        Assert.Equal(2, bob.Sent.Count(s => s.to == "Zed"));
        Assert.Equal(1, bob.Sent.Count(s => s.to == "Yasuo")); // connected in time
    }

    [Fact]
    public async Task An_offer_the_server_refused_is_sent_again_after_a_pause()
    {
        var bob = new Harness("Bob") { Accept = false };
        await bob.Room.PlayerPresentAsync("Zed"); // e.g. the server lost us for a moment
        bob.Accept = true;

        bob.Waits.Single(w => w.time == VoiceRoom.RetryDelay).done.SetResult();

        Assert.Equal(2, bob.Sent.Count(s => s.to == "Zed"));
    }

    [Fact]
    public async Task Our_voice_goes_only_to_the_players_the_server_says_hear_us_and_to_nobody_before_or_after()
    {
        var bob = new Harness("Bob");
        await bob.Room.PlayerPresentAsync("Zed");
        await bob.Room.PlayerPresentAsync("Yasuo");
        bob.Room.SendOpus([1]); // no list yet: nobody
        Assert.Equal(0, bob.Live("Zed").Sent);

        bob.Room.SetListeners(["Zed", "Unknown"]);
        bob.Room.SendOpus([1]);
        Assert.Equal((1, 0), (bob.Live("Zed").Sent, bob.Live("Yasuo").Sent));

        bob.Room.SetListeners([]); // out of range, dead, or stale position
        bob.Room.SendOpus([1]);
        Assert.Equal(1, bob.Live("Zed").Sent);

        bob.Room.SetListeners(["Zed"]);
        bob.Room.Join("Bob"); // a new room forgets the old list
        await bob.Room.PlayerPresentAsync("Zed");
        bob.Room.SendOpus([1]);
        Assert.Equal(0, bob.Live("Zed").Sent);
    }

    [Fact]
    public async Task A_listener_list_that_stops_coming_expires_and_our_voice_goes_to_nobody()
    {
        var bob = new Harness("Bob");
        await bob.Room.PlayerPresentAsync("Zed");
        bob.Room.SetListeners(["Zed"]);

        bob.Time.Advance(TimeSpan.FromSeconds(1.9));
        bob.Room.SendOpus([1]);
        Assert.Equal(1, bob.Live("Zed").Sent);

        bob.Time.Advance(TimeSpan.FromSeconds(0.2)); // 2.1 s without a new list
        bob.Room.SendOpus([1]);
        Assert.Equal(1, bob.Live("Zed").Sent);

        bob.Room.SetListeners(["Zed"]);
        bob.Room.SendOpus([1]);
        Assert.Equal(2, bob.Live("Zed").Sent);
    }

    [Fact]
    public async Task A_listener_list_arriving_before_we_join_is_ignored()
    {
        var bob = new Harness("Bob", join: false);
        bob.Room.SetListeners(["Zed"]); // a late event from the previous room
        bob.Room.Join("Bob");
        await bob.Room.PlayerPresentAsync("Zed");
        bob.Room.SendOpus([1]);
        Assert.Equal(0, bob.Live("Zed").Sent);
    }
}
