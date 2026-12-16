using LoLProximityChat.Core.Services;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

public class PresenceTests
{
    [Fact]
    public void Answers_only_about_the_names_asked_ignoring_case()
    {
        var presence = new PresenceService();
        presence.Set("a", "Alice");
        presence.Set("b", "bob");
        Assert.Equal(["alice"], presence.Online(["alice", "carol"]));
        presence.Remove("a");
        Assert.Empty(presence.Online(["alice"]));
        presence.Set("b", ""); // unlinked
        Assert.Empty(presence.Online(["bob"]));
    }

    [Fact]
    public async Task An_app_that_says_its_Discord_name_shows_as_having_Rift_Voice_until_it_disconnects()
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

        var alice = new SignalRClient(url);
        await using var bob = new SignalRClient(url);
        await alice.ConnectAsync();
        await bob.ConnectAsync();
        Assert.True(await alice.SetDiscordAsync("alice_dc"));

        Assert.Equal(["Alice_DC"], await bob.WhoHasRiftVoiceAsync(["Alice_DC", "carol"])); // in the asker's spelling
        await alice.DisposeAsync();
        await Task.Delay(300); // the server sees the disconnection
        Assert.Empty((await bob.WhoHasRiftVoiceAsync(["alice_dc"]))!);
    }
}
