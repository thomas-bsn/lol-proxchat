using LoLProximityChat.Core.Services;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

// WebRTC signaling relayed by the hub (#43): offer / answer / candidate, only inside a room
public class SignalingTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private readonly List<SignalRClient> _clients = new();

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<RoomService>();
        builder.Services.AddSingleton<ServerStats>();
        builder.Services.AddSingleton<PresenceService>();
        _app = builder.Build();
        _app.MapHub<ProximityHub>("/proximity");
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var c in _clients) await c.DisposeAsync();
        await _app.DisposeAsync();
    }

    private async Task<(SignalRClient client, List<(string from, string kind, string payload)> received)> Join(string room, string name)
    {
        var client = new SignalRClient(_app.Urls.First());
        _clients.Add(client);
        var received = new List<(string, string, string)>();
        client.OnSignalReceived += (from, kind, payload) => { lock (received) received.Add((from, kind, payload)); };
        await client.ConnectAsync();
        await client.JoinGameAsync(room, name, "");
        return (client, received);
    }

    // a refused signal is never delivered: wait a little, then check nothing arrived
    private static async Task<List<(string, string, string)>> Settled(List<(string, string, string)> received)
    {
        await Task.Delay(200);
        lock (received) return received.ToList();
    }

    private static async Task<(string, string, string)> First(List<(string, string, string)> received)
    {
        for (var i = 0; i < 100; i++)
        {
            lock (received) if (received.Count > 0) return received[0];
            await Task.Delay(50);
        }
        throw new TimeoutException("no signal received");
    }

    [Fact]
    public async Task A_signal_reaches_a_player_of_the_same_room_with_the_sender_name()
    {
        var (alice, _) = await Join("ROOM", "Alice#EUW");
        var (_, bobGot) = await Join("ROOM", "Bob#EUW");

        Assert.True(await alice.SendSignalAsync("Bob#EUW", "offer", "v=0 sdp"));

        Assert.Equal(("Alice#EUW", "offer", "v=0 sdp"), await First(bobGot));
    }

    [Fact]
    public async Task A_signal_to_a_player_of_another_room_is_refused()
    {
        var (mallory, _) = await Join("OTHER", "Mallory#EUW");
        var (_, bobGot) = await Join("ROOM", "Bob#EUW");
        var (_, otherBobGot) = await Join("OTHER", "Bob#EUW"); // same Riot ID in the caller's room gets it, not ROOM's

        Assert.False(await mallory.SendSignalAsync("Nobody#EUW", "offer", "sdp"));
        Assert.True(await mallory.SendSignalAsync("Bob#EUW", "offer", "sdp"));

        Assert.Empty(await Settled(bobGot));
        Assert.Single(await Settled(otherBobGot));
    }

    [Fact]
    public async Task A_player_who_has_not_joined_cannot_signal()
    {
        await Join("ROOM", "Bob#EUW");
        var lurker = new SignalRClient(_app.Urls.First());
        _clients.Add(lurker);
        await lurker.ConnectAsync();

        Assert.False(await lurker.SendSignalAsync("Bob#EUW", "offer", "sdp"));
    }

    [Theory]
    [InlineData("bye")]
    [InlineData("Offer")]
    [InlineData("")]
    public async Task An_unknown_kind_is_refused(string kind)
    {
        var (alice, _) = await Join("ROOM", "Alice#EUW");
        var (_, bobGot) = await Join("ROOM", "Bob#EUW");

        Assert.False(await alice.SendSignalAsync("Bob#EUW", kind, "sdp"));
        Assert.Empty(await Settled(bobGot));
    }

    [Fact]
    public async Task A_payload_over_16_KB_is_refused_and_16_KB_passes()
    {
        var (alice, _) = await Join("ROOM", "Alice#EUW");
        var (_, bobGot) = await Join("ROOM", "Bob#EUW");

        Assert.False(await alice.SendSignalAsync("Bob#EUW", "offer", new string('a', 16 * 1024 + 1)));
        Assert.True(await alice.SendSignalAsync("Bob#EUW", "answer", new string('a', 16 * 1024)));

        Assert.Equal("answer", Assert.Single(await Settled(bobGot)).Item2);
    }

    [Fact]
    public async Task A_player_who_left_no_longer_receives_signals()
    {
        var (alice, _) = await Join("ROOM", "Alice#EUW");
        var (bob, bobGot) = await Join("ROOM", "Bob#EUW");
        await bob.LeaveGameAsync();

        Assert.False(await alice.SendSignalAsync("Bob#EUW", "candidate", "c"));
        Assert.Empty(await Settled(bobGot));
    }

    [Fact]
    public async Task After_a_reconnection_signals_go_to_the_new_connection()
    {
        var (alice, _) = await Join("ROOM", "Alice#EUW");
        var (_, oldBobGot) = await Join("ROOM", "Bob#EUW");
        var (_, newBobGot) = await Join("ROOM", "Bob#EUW"); // the app rejoined before the old connection dropped

        Assert.True(await alice.SendSignalAsync("Bob#EUW", "offer", "sdp"));

        Assert.Equal(("Alice#EUW", "offer", "sdp"), await First(newBobGot));
        Assert.Empty(await Settled(oldBobGot));
    }

    [Fact]
    public async Task A_player_cannot_signal_itself()
    {
        var (alice, aliceGot) = await Join("ROOM", "Alice#EUW");

        Assert.False(await alice.SendSignalAsync("Alice#EUW", "offer", "sdp"));
        Assert.Empty(await Settled(aliceGot));
    }

    [Fact]
    public async Task A_reconnecting_player_is_not_listed_among_the_existing_players()
    {
        await Join("ROOM", "Alice#EUW");
        await Join("ROOM", "Bob#EUW");
        var rejoin = new SignalRClient(_app.Urls.First());
        _clients.Add(rejoin);
        var existing = new TaskCompletionSource<List<string>>();
        rejoin.OnExistingPlayers += names => existing.TrySetResult(names);
        await rejoin.ConnectAsync();
        await rejoin.JoinGameAsync("ROOM", "Bob#EUW", ""); // the app rejoined before the old connection dropped

        Assert.Equal(new[] { "Alice#EUW" }, await existing.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_client_that_is_not_connected_cannot_signal()
    {
        var offline = new SignalRClient(_app.Urls.First());
        _clients.Add(offline);

        Assert.False(await offline.SendSignalAsync("Bob#EUW", "offer", "sdp"));
    }
}
