using LoLProximityChat.Core.Services;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

public class SignalRClientTests
{
    [Fact]
    public async Task OnPlayerJoined_receives_name_and_discord_username_from_hub()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<RoomService>();
        await using var app = builder.Build();
        app.MapHub<ProximityHub>("/proximity");
        await app.StartAsync();
        var url = app.Urls.First();

        await using var alice = new SignalRClient(url);
        await using var bob   = new SignalRClient(url);
        var joined = new TaskCompletionSource<(string, string)>(TaskCreationOptions.RunContinuationsAsynchronously);
        alice.OnPlayerJoined += (name, discord) => joined.TrySetResult((name, discord));

        await alice.ConnectAsync();
        await bob.ConnectAsync();
        await alice.JoinGameAsync("ROOM", "Alice", "alice_dc");
        await bob.JoinGameAsync("ROOM", "Bob", "bob_dc");

        Assert.Equal(("Bob", "bob_dc"), await joined.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
