using LoLProximityChat.Core.Audio;

namespace LoLProximityChat.Tests;

public class DiscordRpcServiceTests
{
    // port 1 : connexion refusée immédiatement, donc l'échange de token échoue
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
        var rpc = NewService();
        await rpc.HandleMessageAsync("""{"cmd":"AUTHORIZE","data":{"code":"abc"}}""");
        Assert.False(rpc.IsAuthorized);
        Assert.StartsWith("Échange de token échoué", rpc.Status);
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
}
