using LoLProximityChat.Core.Services;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

public class SignalRClientTests
{
    [Fact]
    public async Task OnPlayerJoined_receives_the_name_from_hub()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<RoomService>();
        builder.Services.AddSingleton<ServerStats>();
        builder.Services.AddSingleton<PresenceService>();
        await using var app = builder.Build();
        app.MapHub<ProximityHub>("/proximity");
        await app.StartAsync();
        var url = app.Urls.First();

        await using var alice = new SignalRClient(url);
        await using var bob   = new SignalRClient(url);
        var joined = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        alice.OnPlayerJoined += name => joined.TrySetResult(name);

        await alice.ConnectAsync();
        await bob.ConnectAsync();
        await alice.JoinGameAsync("ROOM", "Alice");
        await bob.JoinGameAsync("ROOM", "Bob");

        Assert.Equal("Bob", await joined.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_client_without_a_protocol_version_is_told_to_update_and_a_current_one_is_not()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<RoomService>();
        builder.Services.AddSingleton<ServerStats>();
        builder.Services.AddSingleton<PresenceService>();
        await using var app = builder.Build();
        app.MapHub<ProximityHub>("/proximity");
        await app.StartAsync();
        var url = app.Urls.First();

        // a build from before the version check: no ?v=
        await using var old = new HubConnectionBuilder().WithUrl($"{url}/proximity").Build();
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        old.On("UpdateRequired", () => told.TrySetResult());
        await old.StartAsync();
        await told.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // protocol 4: sends its voice to the whole room (#63)
        await using var v2 = new HubConnectionBuilder().WithUrl($"{url}/proximity?v=4").Build();
        var toldV2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        v2.On("UpdateRequired", () => toldV2.TrySetResult());
        await v2.StartAsync();
        await toldV2.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await using var current = new SignalRClient(url);
        await current.ConnectAsync();
        await current.JoinGameAsync("ROOM", "Alice"); // throws if the server dropped us
        await current.SetChampionAsync("Zed", 29, "ORDER");
        Assert.False(current.UpdateRequired);
        var alice = app.Services.GetRequiredService<RoomService>().GetRoom("ROOM")!.Players.Single();
        Assert.Equal(("Zed", 29, "ORDER"), (alice.Champion, alice.Skin, alice.Team));
    }

    [Fact]
    public async Task Same_name_in_another_room_does_not_affect_the_player()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<RoomService>();
        builder.Services.AddSingleton<ServerStats>();
        builder.Services.AddSingleton<PresenceService>();
        await using var app = builder.Build();
        app.MapHub<ProximityHub>("/proximity");
        await app.StartAsync();
        var url = app.Urls.First();

        await using var alice   = new SignalRClient(url);
        await using var bob     = new SignalRClient(url);
        await using var mallory = new SignalRClient(url);
        foreach (var c in new[] { alice, bob, mallory }) await c.ConnectAsync();
        var aliceHearsBob = new TaskCompletionSource<float>(TaskCreationOptions.RunContinuationsAsynchronously); // ignore le 0 envoyé avant que Bob ait une position
        alice.OnVolumesUpdated += v => { if (v.TryGetValue("Bob", out var vol) && vol > 0) aliceHearsBob.TrySetResult(vol); };
        var malloryLeft = false;
        alice.OnPlayerLeft += _ => malloryLeft = true;

        await alice.JoinGameAsync("ROOM", "Alice");
        await bob.JoinGameAsync("ROOM", "Bob");
        await mallory.JoinGameAsync("OTHER", "Alice"); // même pseudo, autre room
        await mallory.UpdatePositionAsync(0, 0);
        await mallory.LeaveGameAsync();
        await alice.UpdatePositionAsync(7400, 7400);
        await bob.UpdatePositionAsync(7400, 7400);

        Assert.Equal(1f, await aliceHearsBob.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(malloryLeft);
    }

    [Fact]
    public async Task Each_player_is_told_who_hears_it()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<RoomService>();
        builder.Services.AddSingleton<ServerStats>();
        builder.Services.AddSingleton<PresenceService>();
        await using var app = builder.Build();
        app.MapHub<ProximityHub>("/proximity");
        await app.StartAsync();
        var url = app.Urls.First();

        await using var alice = new SignalRClient(url);
        await using var bob   = new SignalRClient(url);
        await alice.ConnectAsync();
        await bob.ConnectAsync();
        var heardBy = new TaskCompletionSource<List<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        alice.OnListenersUpdated += l => { if (l.Count > 0) heardBy.TrySetResult(l); };

        await alice.JoinGameAsync("ROOM", "Alice");
        await bob.JoinGameAsync("ROOM", "Bob");
        await alice.UpdatePositionAsync(7400, 7400);
        await bob.UpdatePositionAsync(7400, 7400);

        Assert.Equal(["Bob"], await heardBy.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
