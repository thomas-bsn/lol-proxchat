using System.IO.Pipes;
using LoLProximityChat.Core.Audio;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace LoLProximityChat.Tests;

public class DiscordRpcServiceTests
{
    // URL jamais contactée par ces tests (l'échange de token a son propre serveur local)
    private static DiscordRpcService NewService() => new("client", "http://127.0.0.1:1");

    [Fact]
    public void Before_connecting_status_says_not_connected()
    {
        var rpc = NewService();
        Assert.False(rpc.IsAuthorized);
        Assert.Equal("DiscordNotConnected", rpc.Status);
    }

    [Fact]
    public async Task Refused_authorization_is_reported_in_status()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHORIZE","evt":"ERROR","data":{"code":5000,"message":"OAuth2 Error: user denied"}}""");
        Assert.False(rpc.IsAuthorized);
        Assert.Equal(("DiscordAuthDenied", "OAuth2 Error: user denied"), (rpc.Status, rpc.StatusDetail));
    }

    [Fact]
    public async Task Failed_token_exchange_is_reported_in_status()
    {
        // serveur local qui refuse l'échange (127.0.0.1:1 peut pendre jusqu'au timeout HttpClient de 100 s)
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapPost("/auth/discord/token", () => Results.StatusCode(500));
        await app.StartAsync();

        var rpc = new DiscordRpcService("client", app.Urls.First());
        await rpc.HandleMessageAsync("""{"cmd":"AUTHORIZE","data":{"code":"abc"}}""");
        Assert.False(rpc.IsAuthorized);
        Assert.Equal(("DiscordTokenFailed", "HTTP 500"), (rpc.Status, rpc.StatusDetail));
    }

    [Fact]
    public async Task Failed_authentication_is_reported_in_status()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","evt":"ERROR","data":{"code":4009,"message":"Invalid access token"}}""");
        Assert.False(rpc.IsAuthorized);
        Assert.Equal(("DiscordAuthFailed", "Invalid access token"), (rpc.Status, rpc.StatusDetail));
    }

    [Fact]
    public async Task Successful_authentication_marks_service_authorized()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{"user":{"id":"42","username":"me","avatar":null}}}""");
        Assert.True(rpc.IsAuthorized);
        Assert.Equal("DiscordAuthorized", rpc.Status);
    }

    [Fact]
    public async Task Authentication_exposes_the_current_discord_user()
    {
        var rpc = NewService();
        Assert.Null(rpc.CurrentUser);
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{"user":{"id":"42","username":"me","avatar":"abc123"}}}""");
        Assert.Equal(new DiscordUser("42", "me", "abc123"), rpc.CurrentUser);
    }

    [Fact]
    public async Task Voice_member_is_found_by_discord_username_ignoring_case()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{}}""");
        await rpc.HandleMessageAsync("""
            {"cmd":"GET_SELECTED_VOICE_CHANNEL","data":{"id":"chan","voice_states":[
              {"user":{"id":"111","username":"alice"}},
              {"user":{"id":"222","username":"bob"}}]}}
            """);

        Assert.Equal("111", rpc.FindVoiceUserId("Alice"));
        Assert.Equal("222", rpc.FindVoiceUserId("bob"));
        Assert.Null(rpc.FindVoiceUserId("carol"));
        Assert.Null(rpc.FindVoiceUserId(""));
    }

    [Fact]
    public async Task Voice_member_carries_their_avatar_hash()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{}}""");
        await rpc.HandleMessageAsync("""
            {"cmd":"GET_SELECTED_VOICE_CHANNEL","data":{"id":"chan","voice_states":[
              {"user":{"id":"111","username":"alice","avatar":"a1b2"}},
              {"user":{"id":"222","username":"bob","avatar":null}}]}}
            """);

        Assert.Equal(new DiscordUser("111", "alice", "a1b2"), rpc.FindVoiceUser("Alice"));
        Assert.Equal(new DiscordUser("222", "bob", null), rpc.FindVoiceUser("bob"));
        Assert.Null(rpc.FindVoiceUser("carol"));
    }

    [Fact]
    public async Task Leaving_the_voice_channel_empties_members()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{}}""");
        await rpc.HandleMessageAsync("""{"cmd":"GET_SELECTED_VOICE_CHANNEL","data":{"id":"chan","voice_states":[{"user":{"id":"111","username":"alice"}}]}}""");
        await rpc.HandleMessageAsync("""{"cmd":"GET_SELECTED_VOICE_CHANNEL","data":null}""");

        Assert.Null(rpc.FindVoiceUserId("alice"));
        Assert.Empty(rpc.VoiceMembers);
    }

    [Fact]
    public async Task Connecting_twice_keeps_the_existing_pipe()
    {
        // faux Discord : la 2e instance ne doit jamais recevoir de connexion
        NamedPipeServerStream NewPipe() => new("discord-ipc-0", PipeDirection.InOut, 2,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        using var first  = NewPipe();
        using var second = NewPipe();
        var firstAccepted  = first.WaitForConnectionAsync();
        var secondAccepted = second.WaitForConnectionAsync();

        using var rpc = NewService();
        await rpc.ConnectAsync();
        await firstAccepted;
        await rpc.ConnectAsync();

        Assert.NotSame(secondAccepted, await Task.WhenAny(secondAccepted, Task.Delay(300)));
        Assert.True(rpc.IsPipeConnected);
    }

    // ── Faux Discord : lit/écrit les trames IPC (opcode + longueur + JSON) ──
    private static NamedPipeServerStream NewFakeDiscord() => new("discord-ipc-0", PipeDirection.InOut, 1,
        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    private static async Task<string> ReadFrameAsync(Stream pipe)
    {
        var header = new byte[8];
        await pipe.ReadExactlyAsync(header).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        var body = new byte[BitConverter.ToInt32(header, 4)];
        await pipe.ReadExactlyAsync(body).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        return System.Text.Encoding.UTF8.GetString(body);
    }

    private static async Task WriteFrameAsync(Stream pipe, string json)
    {
        var body = System.Text.Encoding.UTF8.GetBytes(json);
        await pipe.WriteAsync(BitConverter.GetBytes(1));
        await pipe.WriteAsync(BitConverter.GetBytes(body.Length));
        await pipe.WriteAsync(body);
        await pipe.FlushAsync();
    }

    private const string Ready = """{"cmd":"DISPATCH","evt":"READY","data":{}}""";

    // Connecte le service au faux Discord et consomme le handshake
    private static async Task ConnectToFakeAsync(DiscordRpcService rpc, NamedPipeServerStream discord)
    {
        var accepted = discord.WaitForConnectionAsync();
        await rpc.ConnectAsync();
        await accepted;
        await ReadFrameAsync(discord);
    }

    [Fact]
    public async Task Saved_token_is_reused_without_a_new_discord_popup()
    {
        using var discord = NewFakeDiscord();
        using var rpc = new DiscordRpcService("client", "http://127.0.0.1:1", "saved-token");
        await ConnectToFakeAsync(rpc, discord);

        await WriteFrameAsync(discord, Ready);
        var sent = await ReadFrameAsync(discord);

        Assert.Contains("\"cmd\":\"AUTHENTICATE\"", sent);
        Assert.Contains("saved-token", sent);
    }

    [Fact]
    public async Task Without_a_token_discord_asks_only_once_the_user_clicks_link()
    {
        using var discord = NewFakeDiscord();
        using var rpc = NewService();
        await ConnectToFakeAsync(rpc, discord);

        await WriteFrameAsync(discord, Ready);
        var early = ReadFrameAsync(discord);
        Assert.NotSame(early, await Task.WhenAny(early, Task.Delay(300)));

        await rpc.LinkAsync();
        Assert.Contains("\"cmd\":\"AUTHORIZE\"", await early);
    }

    [Fact]
    public async Task Accepted_token_is_reported_so_the_app_can_save_it()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        app.MapPost("/auth/discord/token", () => Results.Ok(new { access_token = "fresh-token" }));
        await app.StartAsync();

        var rpc = new DiscordRpcService("client", app.Urls.First());
        var changes = 0;
        rpc.OnLinkChanged += () => changes++;
        await rpc.HandleMessageAsync("""{"cmd":"AUTHORIZE","data":{"code":"abc"}}""");
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{"user":{"id":"42","username":"me","avatar":null}}}""");

        Assert.Equal("fresh-token", rpc.AccessToken);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task Rejected_saved_token_is_dropped_and_discord_asks_again()
    {
        using var discord = NewFakeDiscord();
        using var rpc = new DiscordRpcService("client", "http://127.0.0.1:1", "expired-token");
        var changes = 0;
        rpc.OnLinkChanged += () => changes++;
        await ConnectToFakeAsync(rpc, discord);

        await WriteFrameAsync(discord, Ready);
        await ReadFrameAsync(discord); // AUTHENTICATE
        await WriteFrameAsync(discord, """{"cmd":"AUTHENTICATE","evt":"ERROR","data":{"code":4009,"message":"Invalid access token"}}""");

        Assert.Contains("\"cmd\":\"AUTHORIZE\"", await ReadFrameAsync(discord));
        Assert.Null(rpc.AccessToken);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task Unlink_forgets_the_account()
    {
        var rpc = new DiscordRpcService("client", "http://127.0.0.1:1", "token");
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{"user":{"id":"42","username":"me","avatar":null}}}""");

        rpc.Unlink();

        Assert.Null(rpc.AccessToken);
        Assert.Null(rpc.CurrentUser);
        Assert.False(rpc.IsAuthorized);
    }

    [Theory]
    [InlineData(true, 200)]  // friend set to 200 % before the game gets 200 % back
    [InlineData(false, 100)] // setting off: back to Discord's default
    public async Task Resetting_volumes_restores_what_the_friend_had_before_the_game(bool restore, int expected)
    {
        using var discord = NewFakeDiscord();
        using var rpc = new DiscordRpcService("client", "http://127.0.0.1:1", "token");
        await ConnectToFakeAsync(rpc, discord);
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{"user":{"id":"1","username":"me","avatar":null}}}""");
        await ReadFrameAsync(discord); // SUBSCRIBE VOICE_CHANNEL_SELECT
        await ReadFrameAsync(discord); // GET_SELECTED_VOICE_CHANNEL
        string Channel(int volume) => $$$"""{"cmd":"GET_SELECTED_VOICE_CHANNEL","data":{"id":"c1","voice_states":[{"volume":{{{volume}}},"user":{"id":"7","username":"friend"}}]}}""";
        await rpc.HandleMessageAsync(Channel(200));
        for (var i = 0; i < 5; i++) await ReadFrameAsync(discord); // SUBSCRIBE voice states + speaking

        await rpc.SetUserVolumeAsync("7", 0.3f);
        Assert.Contains("\"volume\":30", await ReadFrameAsync(discord));
        await rpc.HandleMessageAsync(Channel(30)); // Discord echoes the lowered volume

        await rpc.ResetVolumesAsync(restore);
        var sent = await ReadFrameAsync(discord);
        Assert.Contains("\"user_id\":\"7\"", sent);
        Assert.Contains($"\"volume\":{expected}", sent);
    }

    [Fact]
    public async Task Unchanged_volumes_are_not_resent_and_concurrent_updates_keep_their_order()
    {
        using var discord = NewFakeDiscord();
        using var rpc = new DiscordRpcService("client", "http://127.0.0.1:1", "token");
        await ConnectToFakeAsync(rpc, discord);
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{"user":{"id":"1","username":"me","avatar":null}}}""");
        await ReadFrameAsync(discord); // SUBSCRIBE VOICE_CHANNEL_SELECT
        await ReadFrameAsync(discord); // GET_SELECTED_VOICE_CHANNEL

        // fired without awaiting, like the SignalR handler does
        var updates = new[] { 0.3f, 0.3f, 0.3f, 0.5f }.Select(v => rpc.SetUserVolumeAsync("7", v)).ToList();
        await Task.WhenAll(updates);

        Assert.Contains("\"volume\":30", await ReadFrameAsync(discord));
        Assert.Contains("\"volume\":50", await ReadFrameAsync(discord));
    }

    [Fact]
    public async Task Joining_a_channel_subscribes_to_who_is_speaking_in_it()
    {
        using var discord = NewFakeDiscord();
        using var rpc = new DiscordRpcService("client", "http://127.0.0.1:1", "token");
        await ConnectToFakeAsync(rpc, discord);
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{"user":{"id":"1","username":"me","avatar":null}}}""");
        await ReadFrameAsync(discord); // SUBSCRIBE VOICE_CHANNEL_SELECT
        await ReadFrameAsync(discord); // GET_SELECTED_VOICE_CHANNEL

        await rpc.HandleMessageAsync("""{"cmd":"GET_SELECTED_VOICE_CHANNEL","data":{"id":"c1","voice_states":[]}}""");
        var sent = new List<string>();
        for (var i = 0; i < 5; i++) sent.Add(await ReadFrameAsync(discord));

        foreach (var evt in new[] { "SPEAKING_START", "SPEAKING_STOP" })
            Assert.Contains(sent, f => f.Contains("\"cmd\":\"SUBSCRIBE\"") && f.Contains($"\"evt\":\"{evt}\"") && f.Contains("\"channel_id\":\"c1\""));
    }

    [Fact]
    public async Task Speaking_events_tell_who_is_talking()
    {
        var rpc = NewService();
        var changes = new List<(string, bool)>();
        rpc.OnSpeakingChanged += (id, talking) => changes.Add((id, talking));
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{}}""");
        await rpc.HandleMessageAsync("""{"cmd":"GET_SELECTED_VOICE_CHANNEL","data":{"id":"c1","voice_states":[{"user":{"id":"7","username":"friend"}}]}}""");

        await rpc.HandleMessageAsync("""{"cmd":"DISPATCH","evt":"SPEAKING_START","data":{"channel_id":"c1","user_id":"7"}}""");
        Assert.True(rpc.IsSpeaking("7"));

        await rpc.HandleMessageAsync("""{"cmd":"DISPATCH","evt":"SPEAKING_STOP","data":{"channel_id":"c1","user_id":"7"}}""");
        Assert.False(rpc.IsSpeaking("7"));
        Assert.Equal([("7", true), ("7", false)], changes);
    }

    [Fact]
    public async Task Someone_who_leaves_the_channel_while_talking_stops_talking()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{}}""");
        await rpc.HandleMessageAsync("""{"cmd":"GET_SELECTED_VOICE_CHANNEL","data":{"id":"c1","voice_states":[{"user":{"id":"7","username":"friend"}}]}}""");
        await rpc.HandleMessageAsync("""{"cmd":"DISPATCH","evt":"SPEAKING_START","data":{"user_id":"7"}}""");

        await rpc.HandleMessageAsync("""{"cmd":"GET_SELECTED_VOICE_CHANNEL","data":null}""");

        Assert.False(rpc.IsSpeaking("7"));
    }
}
