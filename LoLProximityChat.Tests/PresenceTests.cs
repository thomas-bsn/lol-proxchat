using LoLProximityChat.Core.Services;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

public class PresenceTests
{
    private static async Task<WebApplication> StartServerAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSignalR();
        builder.Services.AddSingleton<RoomService>();
        builder.Services.AddSingleton<ServerStats>();
        builder.Services.AddSingleton<PresenceService>();
        var app = builder.Build();
        app.MapHub<ProximityHub>("/proximity");
        await app.StartAsync();
        return app;
    }

    [Fact]
    public void Answers_only_about_the_names_asked_ignoring_case()
    {
        var presence = new PresenceService();
        presence.Set("a", "Alice");
        presence.Set("b", "bob");
        Assert.Equal(["alice"], presence.Online(["alice", "carol"]));
        presence.Remove("a");
        Assert.Empty(presence.Online(["alice"]));
        presence.Set("b", ""); // forgotten
        Assert.Empty(presence.Online(["bob"]));
    }

    [Fact]
    public async Task An_app_that_says_its_Riot_ID_shows_as_having_Rift_Voice_until_it_disconnects()
    {
        await using var app = await StartServerAsync();
        var url = app.Urls.First();

        var alice = new SignalRClient(url);
        await using var bob = new SignalRClient(url);
        await alice.ConnectAsync();
        await bob.ConnectAsync();
        Assert.True(await alice.SetRiotIdAsync("Alice#EUW"));

        Assert.Equal(["alice#euw"], await bob.WhoHasRiftVoiceAsync(["alice#euw", "Carol#EUW"])); // in the asker's spelling
        await alice.DisposeAsync();
        await Task.Delay(300); // the server sees the disconnection
        Assert.Empty((await bob.WhoHasRiftVoiceAsync(["Alice#EUW"]))!);
    }

    [Fact]
    public async Task A_player_in_a_room_has_Rift_Voice_without_saying_it()
    {
        await using var app = await StartServerAsync();
        var url = app.Urls.First();

        await using var alice = new SignalRClient(url);
        await using var bob = new SignalRClient(url);
        await alice.ConnectAsync();
        await bob.ConnectAsync();
        await alice.JoinGameAsync("ROOM", "Alice#EUW");

        Assert.Equal(["Alice#EUW"], await bob.WhoHasRiftVoiceAsync(["Alice#EUW"]));
    }
}
