using LoLProximityChat.Core.Services;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

// TURN for strict NATs (#44): coturn use-auth-secret credentials, handed only to players in a room of two or more
public class TurnTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private readonly List<SignalRClient> _clients = new();

    [Fact]
    public void Credentials_expire_in_a_day_and_are_signed_with_the_shared_secret()
    {
        var turn = new TurnCredentials("s3cret", "turn:nas:3478?transport=udp, turn:nas:3478?transport=tcp", new ManualTime());

        var relay = turn.IceServers().Single(s => s.Username is not null);

        Assert.Equal(new[] { "turn:nas:3478?transport=udp", "turn:nas:3478?transport=tcp" }, relay.Urls);
        Assert.Equal("1797537600:riftvoice", relay.Username); // 2026-12-17 20:00 UTC, one day after ManualTime's now
        Assert.Equal("lFfWiBng8nF5XjpjxcYkhDnXVl0=", relay.Credential); // openssl dgst -sha1 -hmac s3cret | base64
    }

    [Fact]
    public void Without_a_secret_only_stun_is_given()
    {
        var servers = new TurnCredentials(null, "turn:nas:3478", new ManualTime()).IceServers();

        Assert.All(servers, s => Assert.All(s.Urls, u => Assert.StartsWith("stun:", u)));
        Assert.NotEmpty(servers);
    }

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<RoomService>();
        builder.Services.AddSingleton<ServerStats>();
        builder.Services.AddSingleton<PresenceService>();
        builder.Services.AddSingleton(new TurnCredentials("s3cret", "turn:nas:3478", new ManualTime()));
        _app = builder.Build();
        _app.MapHub<ProximityHub>("/proximity");
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (var c in _clients) await c.DisposeAsync();
        await _app.DisposeAsync();
    }

    private async Task<SignalRClient> Connect()
    {
        var client = new SignalRClient(_app.Urls.First());
        _clients.Add(client);
        await client.ConnectAsync();
        return client;
    }

    [Fact]
    public async Task A_player_in_a_room_gets_the_relay_with_its_credentials()
    {
        var alice = await Connect();
        await alice.JoinGameAsync("ROOM", "Alice#EUW");
        await (await Connect()).JoinGameAsync("ROOM", "Bob#EUW");

        var servers = await alice.GetIceServersAsync();

        var relay = Assert.Single(servers!, s => s.Username is not null);
        Assert.Equal(new[] { "turn:nas:3478" }, relay.Urls);
        Assert.Equal("1797537600:riftvoice", relay.Username);
        Assert.Equal("lFfWiBng8nF5XjpjxcYkhDnXVl0=", relay.Credential);
    }

    [Fact]
    public async Task A_caller_outside_any_room_gets_no_credentials()
    {
        var stranger = await Connect();

        Assert.Null(await stranger.GetIceServersAsync());
    }

    [Fact]
    public async Task A_player_alone_in_its_room_gets_no_credentials()
    {
        var alice = await Connect();
        await alice.JoinGameAsync("SOLO", "Alice#EUW"); // anyone with the app can make up a room: alone, nobody to relay to

        Assert.Null(await alice.GetIceServersAsync());
    }

    [Fact]
    public async Task A_player_who_left_the_room_gets_no_credentials()
    {
        var alice = await Connect();
        await alice.JoinGameAsync("ROOM", "Alice#EUW");
        await alice.LeaveGameAsync();

        Assert.Null(await alice.GetIceServersAsync());
    }
}
