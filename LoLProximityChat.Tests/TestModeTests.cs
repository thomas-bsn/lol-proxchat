using LoLProximityChat.Core.Services;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

public class TestModeTests
{
    [Fact]
    public async Task Test_mode_joins_room_TEST_at_map_centre_so_a_nearby_fake_player_hears_it_at_full_volume()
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

        await using var me   = new SignalRClient(url);
        await using var fake = new SignalRClient(url);
        var heard = new TaskCompletionSource<float>(TaskCreationOptions.RunContinuationsAsynchronously);
        // "Me" is reported at 0 until test mode has sent its first position: wait for the positioned value.
        fake.OnVolumesUpdated += v => { if (v.TryGetValue("Me", out var vol) && vol > 0) heard.TrySetResult(vol); };

        await me.ConnectAsync();
        await fake.ConnectAsync();
        using var cts = new CancellationTokenSource();
        var run = TestMode.RunAsync(me, "Me", cts.Token);

        await fake.JoinGameAsync("TEST", "Fake");
        await fake.UpdatePositionAsync(7400, 7400);

        Assert.Equal(1f, await heard.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        cts.Cancel();
        await run; // stops cleanly on cancel
    }

    // Hub dont UpdatePosition échoue toujours (ex. connexion coupée pendant l'appel)
    public class FailingHub : Hub
    {
        public static int Calls;
        public Task JoinGame(string gameId, string playerName) => Task.CompletedTask;
        public Task UpdatePosition(float x, float y)
        {
            Interlocked.Increment(ref Calls);
            throw new HubException("boom");
        }
    }

    [Fact]
    public async Task Test_mode_keeps_running_when_sending_a_position_fails()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        await using var app = builder.Build();
        app.MapHub<FailingHub>("/proximity");
        await app.StartAsync();

        await using var me = new SignalRClient(app.Urls.First());
        await me.ConnectAsync();
        using var cts = new CancellationTokenSource();
        var run = TestMode.RunAsync(me, "Me", cts.Token);

        var clock = System.Diagnostics.Stopwatch.StartNew(); // not DateTime: the wall clock jumps under WSL
        while (Volatile.Read(ref FailingHub.Calls) < 2 && clock.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(50);

        Assert.True(FailingHub.Calls >= 2, "the loop stopped after the first failure");
        cts.Cancel();
        await run; // ne relance pas l'exception
    }
}
