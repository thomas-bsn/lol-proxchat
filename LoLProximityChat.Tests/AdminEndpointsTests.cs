using System.Net;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LoLProximityChat.Tests;

public class AdminEndpointsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("riftvoice-admin").FullName;
    private readonly List<IDisposable> _factories = new();

    public void Dispose()
    {
        foreach (var f in _factories) f.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    private WebApplicationFactory<Program> Server(bool admin = true)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("DISCORD_CLIENT_ID", "id");
            b.UseSetting("DISCORD_CLIENT_SECRET", "secret");
            b.UseSetting("DATA_DIR", _dir);
            b.UseSetting("ADMIN_USERNAME", admin ? "admin" : "");
            b.UseSetting("ADMIN_PASSWORD", admin ? "correct horse" : "");
        });
        _factories.Add(factory);
        return factory;
    }

    // https: the session cookie is Secure
    private static HttpClient Client(WebApplicationFactory<Program> server) =>
        server.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static Task<HttpResponseMessage> Login(HttpClient client, string password) =>
        client.PostAsync("/admin/login", new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = "admin", ["password"] = password }));

    [Fact]
    public async Task Without_credentials_admin_does_not_exist()
    {
        var client = Client(Server(admin: false));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin/api/state")).StatusCode);
    }

    [Fact]
    public async Task Api_answers_401_without_a_session()
    {
        var client = Client(Server());
        foreach (var url in new[] { "/admin/api/state", "/admin/api/rooms/ROOM", "/admin/api/rooms/ROOM/log", "/admin/api/history" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Without_a_session_the_pages_show_the_login_form()
    {
        var client = Client(Server());
        var response = await client.GetAsync("/admin");
        Assert.Contains("action=\"/admin/login\"", await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoStore); // the same address shows the dashboard once signed in
        Assert.Equal("/admin", (await client.GetAsync("/")).Headers.Location?.OriginalString);
        Assert.Equal("image/x-icon", (await client.GetAsync("/admin/favicon.ico")).Content.Headers.ContentType?.MediaType); // the app's icon
    }

    [Fact]
    public async Task Wrong_password_is_refused()
    {
        var client = Client(Server());
        var response = await Login(client, "wrong");
        Assert.Equal("/admin?error=1", response.Headers.Location?.OriginalString);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Right_password_opens_a_session_until_logout()
    {
        var server = Server();
        var client = Client(server);
        var response = await Login(client, "correct horse");
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie.ToLowerInvariant());
        Assert.Contains("secure", cookie.ToLowerInvariant());
        Assert.Contains("samesite=strict", cookie.ToLowerInvariant());

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/admin/api/state")).StatusCode);
        Assert.DoesNotContain("action=\"/admin/login\"", await client.GetStringAsync("/admin"));

        await client.PostAsync("/admin/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/admin/api/state")).StatusCode);
    }

    [Fact]
    public async Task Too_many_login_attempts_get_429()
    {
        var client = Client(Server());
        HttpResponseMessage last = null!;
        for (var i = 0; i < 11; i++) last = await Login(client, "wrong");
        Assert.Equal(HttpStatusCode.TooManyRequests, last.StatusCode);
    }

    [Fact]
    public async Task State_pages_rooms_and_never_sends_coordinates()
    {
        var server = Server();
        var client = Client(server);
        await Login(client, "correct horse");
        var rooms = server.Services.GetRequiredService<RoomService>();
        for (var i = 0; i < 12; i++) rooms.AddPlayer($"c{i}", $"P{i}#EUW", $"ROOM{i}", "");
        rooms.UpdatePosition("c0", 4321, 8765);
        rooms.SetChampion("c3", "Zed", 0, "ORDER");

        var page2 = await client.GetStringAsync("/admin/api/state?page=2&size=5");
        Assert.Contains("\"total\":12,\"page\":2,\"size\":5", page2);
        Assert.DoesNotContain("4321", await client.GetStringAsync("/admin/api/state?size=50"));
        Assert.DoesNotContain("4321", await client.GetStringAsync("/admin/api/rooms/ROOM0"));

        var search = await client.GetStringAsync("/admin/api/state?q=zed");
        Assert.Contains("\"matches\":{\"total\":1", search);
        Assert.Contains("\"room\":\"ROOM3\"", search);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/admin/api/rooms/GONE/log")).StatusCode);
        Assert.Contains("P1#EUW joined", await client.GetStringAsync("/admin/api/rooms/ROOM1/log?after=0"));
    }

    [Fact]
    public async Task A_closed_game_shows_in_the_history()
    {
        var server = Server();
        var client = Client(server);
        await Login(client, "correct horse");
        var rooms = server.Services.GetRequiredService<RoomService>();
        rooms.AddPlayer("a", "Alice#EUW", "54F81B7B", "alice");
        rooms.AddPlayer("t", "Tester", RoomService.TestRoom, "");
        rooms.RemovePlayer("a");
        rooms.RemovePlayer("t");

        var history = await client.GetStringAsync("/admin/api/history");
        Assert.Contains("\"total\":1,\"page\":1,\"size\":10", history);
        Assert.Contains("54F81B7B", history);
        Assert.DoesNotContain("Tester", history);
    }
}
