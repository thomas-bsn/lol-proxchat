using LoLProximityChat.Core.Services;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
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
        await using var app = builder.Build();
        app.MapHub<ProximityHub>("/proximity");
        await app.StartAsync();
        var url = app.Urls.First();

        await using var me   = new SignalRClient(url);
        await using var fake = new SignalRClient(url);
        var heard = new TaskCompletionSource<float>(TaskCreationOptions.RunContinuationsAsynchronously);
        fake.OnVolumesUpdated += v => { if (v.TryGetValue("Me", out var vol)) heard.TrySetResult(vol); };

        await me.ConnectAsync();
        await fake.ConnectAsync();
        using var cts = new CancellationTokenSource();
        var run = TestMode.RunAsync(me, "Me", "me_dc", cts.Token);

        await fake.JoinGameAsync("TEST", "Fake", "fake_dc");
        await fake.UpdatePositionAsync("TEST", "Fake", 7400, 7400);

        Assert.Equal(1f, await heard.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        cts.Cancel();
        await run; // stops cleanly on cancel
    }
}
