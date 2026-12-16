using LoLProximityChat.Core.Services;
using LoLProximityChat.Core.Voice;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

// Real WebRTC (SIPSorcery) and Opus (Concentus) between two sessions on this machine, signaled by the real hub (#45)
public class VoiceSessionTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private readonly List<IAsyncDisposable> _owned = new();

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
        foreach (var o in _owned) await o.DisposeAsync();
        await _app.DisposeAsync();
    }

    private async Task<(SignalRClient signalR, VoiceSession voice)> Join(string name, float x,
        Func<SignalRClient, Func<Task<IReadOnlyList<IceServer>>>>? ice = null)
    {
        var signalR = new SignalRClient(_app.Urls.First());
        var voice = new VoiceSession(signalR, ice?.Invoke(signalR) ?? (() => Task.FromResult<IReadOnlyList<IceServer>>([]))); // host candidates only
        _owned.Add(voice);
        _owned.Add(signalR);
        await signalR.ConnectAsync();
        voice.Join(name);
        await signalR.JoinGameAsync("ROOM", name, "");
        await signalR.UpdatePositionAsync(x, 0);
        return (signalR, voice);
    }

    // Alice speaks (a 440 Hz tone, at the mic's pace) while Bob's speakers play: the loudest 20 ms Bob heard
    private static async Task<float> Loudest(VoiceSession alice, VoiceSession bob, TimeSpan during)
    {
        var tone = new float[960];
        var output = new float[960];
        var loudest = 0f;
        var t = 0;
        var end = DateTime.UtcNow + during;
        while (DateTime.UtcNow < end)
        {
            for (var i = 0; i < tone.Length; i++, t++) tone[i] = 0.5f * MathF.Sin(2 * MathF.PI * 440 * t / 48000);
            alice.SendMic(tone);
            bob.ReadMix(output);
            loudest = Math.Max(loudest, output.Max(Math.Abs));
            await Task.Delay(20);
        }
        return loudest;
    }

    [Fact]
    public async Task Two_players_of_a_room_hear_each_other_at_the_volume_the_server_gives()
    {
        var (aliceSignalR, alice) = await Join("Alice", 0);
        var (bobSignalR, bob) = await Join("Bob", 0); // same spot: 100 %

        Assert.True(await Loudest(alice, bob, TimeSpan.FromSeconds(4)) > 0.2f, "Bob should hear Alice");
        Assert.True(await Loudest(bob, alice, TimeSpan.FromSeconds(1)) > 0.2f, "and Alice hear Bob");

        await aliceSignalR.UpdatePositionAsync(0, 0); // still there (positions go stale after 5 s)
        await bobSignalR.UpdatePositionAsync(5000, 0); // far away: silent
        await Loudest(alice, bob, TimeSpan.FromMilliseconds(300)); // the volume slides down while Bob's speakers play
        Assert.True(await Loudest(alice, bob, TimeSpan.FromSeconds(1)) < 0.01f, "too far to be heard");
    }

    [Fact]
    public async Task A_player_who_comes_back_to_the_room_is_heard_again()
    {
        var (_, alice) = await Join("Alice", 0);
        var (bobSignalR, bob) = await Join("Bob", 0);
        Assert.True(await Loudest(alice, bob, TimeSpan.FromSeconds(4)) > 0.2f);

        // what the app does when Bob's network comes back: the server sees him join again
        bob.Join("Bob");
        await bobSignalR.JoinGameAsync("ROOM", "Bob", "");
        await bobSignalR.UpdatePositionAsync(0, 0);

        Assert.True(await Loudest(alice, bob, TimeSpan.FromSeconds(4)) > 0.2f, "Bob should hear Alice again");
    }

    [Fact]
    public async Task The_ice_servers_are_asked_once_in_the_room_where_the_server_gives_them()
    {
        List<IceServer>? fromServer = null;
        var asked = 0;
        Func<Task<IReadOnlyList<IceServer>>> FromServer(SignalRClient s) => async () =>
        {
            asked++;
            fromServer = await s.GetIceServersAsync(); // null outside a room (#44)
            return [];
        };
        var (_, alice) = await Join("Alice", 0, FromServer);
        var (_, bob) = await Join("Bob", 0);

        Assert.True(await Loudest(alice, bob, TimeSpan.FromSeconds(4)) > 0.2f);
        Assert.NotNull(fromServer);
        Assert.Equal(1, asked); // once per room, not per call
    }
}
