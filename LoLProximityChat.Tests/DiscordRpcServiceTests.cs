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
        Assert.Equal("Non connecté", rpc.Status);
    }

    [Fact]
    public async Task Refused_authorization_is_reported_in_status()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHORIZE","evt":"ERROR","data":{"code":5000,"message":"OAuth2 Error: user denied"}}""");
        Assert.False(rpc.IsAuthorized);
        Assert.Equal("Autorisation refusée : OAuth2 Error: user denied", rpc.Status);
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
        Assert.Equal("Échange de token échoué : HTTP 500", rpc.Status);
    }

    [Fact]
    public async Task Failed_authentication_is_reported_in_status()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","evt":"ERROR","data":{"code":4009,"message":"Invalid access token"}}""");
        Assert.False(rpc.IsAuthorized);
        Assert.Equal("Authentification échouée : Invalid access token", rpc.Status);
    }

    [Fact]
    public async Task Successful_authentication_marks_service_authorized()
    {
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHENTICATE","data":{"user":{"username":"me"}}}""");
        Assert.True(rpc.IsAuthorized);
        Assert.Equal("Autorisé", rpc.Status);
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
}
