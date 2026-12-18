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
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<SignalRClient, float> _x = new();

    // Like the app's tracker: the position goes again ~4x/s, else the listener lists stop and expire (VoiceRoom.ListenersExpiry)
    private async Task Move(SignalRClient signalR, float x)
    {
        bool first;
        lock (_x) { first = !_x.ContainsKey(signalR); _x[signalR] = x; }
        await signalR.UpdatePositionAsync(x, 0);
        if (first) _ = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                await Task.Delay(250);
                float at;
                lock (_x) at = _x[signalR];
                try { await signalR.UpdatePositionAsync(at, 0); } catch { }
            }
        });
    }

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
        _stop.Cancel();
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
        await signalR.JoinGameAsync("ROOM", name);
        await Move(signalR, x);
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

        await Move(aliceSignalR, 0); // still there (positions go stale after 5 s)
        await Move(bobSignalR, 5000); // far away: silent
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
        await bobSignalR.JoinGameAsync("ROOM", "Bob");
        await Move(bobSignalR, 0);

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

    // Bob's speakers play while Alice sends what the mic gives
    private static async Task Play(VoiceSession alice, VoiceSession bob, float amplitude, TimeSpan during)
    {
        var mic = new float[960];
        var output = new float[960];
        var t = 0;
        var end = DateTime.UtcNow + during;
        while (DateTime.UtcNow < end)
        {
            for (var i = 0; i < mic.Length; i++, t++) mic[i] = amplitude * MathF.Sin(2 * MathF.PI * 440 * t / 48000);
            alice.SendMic(mic);
            bob.ReadMix(output);
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task Bob_sees_Alice_talking_from_what_he_hears_of_her_and_not_while_she_sends_silence()
    {
        var (_, alice) = await Join("Alice", 0);
        var (bobSignalR, bob) = await Join("Bob", 0);
        var changes = new List<(string, bool)>();
        bob.TalkingChanged += (name, talking) => { lock (changes) changes.Add((name, talking)); };

        await Play(alice, bob, 0, TimeSpan.FromSeconds(4)); // connected, gate closed: silence frames
        Assert.False(bob.IsTalking("Alice"));

        await Play(alice, bob, 0.5f, TimeSpan.FromSeconds(1));
        Assert.True(bob.IsTalking("Alice"));

        await Play(alice, bob, 0, TimeSpan.FromSeconds(1)); // past the hold
        Assert.False(bob.IsTalking("Alice"));
        lock (changes) Assert.Equal([("Alice", true), ("Alice", false)], changes);

        // too far to be heard: no ring either, it would tell where Alice is
        await Move(bobSignalR, 5000);
        await Play(alice, bob, 0, TimeSpan.FromMilliseconds(300));
        await Play(alice, bob, 0.5f, TimeSpan.FromSeconds(1));
        Assert.False(bob.IsTalking("Alice"));
    }
}
