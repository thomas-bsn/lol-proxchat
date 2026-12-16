using System.Threading.RateLimiting;
using LoLProximityChat.Server.Admin;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

var builder = WebApplication.CreateBuilder(args);
var port = Environment.GetEnvironmentVariable("PORT") ?? "5128";

builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
builder.Services.AddSignalR();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RoomService>();
builder.Services.AddSingleton<ServerStats>();
builder.Services.AddSingleton<PresenceService>();
builder.Services.AddSingleton<ResourceMonitor>();
// TURN relay for strict NATs (#44): without TURN_SECRET and TURN_URLS the voice gets STUN only
builder.Services.AddSingleton(sp => new TurnCredentials(builder.Configuration["TURN_SECRET"], builder.Configuration["TURN_URLS"], sp.GetRequiredService<TimeProvider>()));
builder.Services.AddHttpClient();

// The history and the admin session keys live on the /data volume (DATA_DIR), to survive a redeploy
static string DataDir(IConfiguration config) => config["DATA_DIR"] is { Length: > 0 } dir ? dir : Path.Combine(AppContext.BaseDirectory, "data");
builder.Services.AddSingleton(sp => new HistoryStore(Path.Combine(DataDir(sp.GetRequiredService<IConfiguration>()), "riftvoice.db"), sp.GetRequiredService<TimeProvider>()));
builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(DataDir(builder.Configuration), "keys")));

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "riftvoice_admin";
    o.Cookie.Path = "/admin";
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.ExpireTimeSpan = TimeSpan.FromDays(7);
    o.SlidingExpiration = true;
    o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
});
builder.Services.AddAuthorization();
// shortcut: behind Forgeyard's proxy every visitor has the proxy's address, so this limit is shared by all; trust X-Forwarded-For if that starts to hurt
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AdminEndpoints.LoginLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

app.UseRateLimiter();
app.MapHub<ProximityHub>("/proximity");

// an empty variable (e.g. a compose default "${VAR:-}") counts as missing
string? Env(string name) => app.Configuration[name] is { Length: > 0 } v ? v : null;

// ── Tableau de bord /admin ─────────────────────────────────────────────────
// Sans ADMIN_USERNAME et ADMIN_PASSWORD, /admin n'existe pas (404) : le serveur voix marche quand même.
if (Env("ADMIN_USERNAME") is { } adminUser && Env("ADMIN_PASSWORD") is { } adminPassword)
    app.MapAdmin(adminUser, adminPassword);
else
    app.Logger.LogWarning("[ADMIN] ADMIN_USERNAME ou ADMIN_PASSWORD manquant : /admin est désactivé");

// Every room that closes goes to the history (the test room excepted); a server stop closes them all
var rooms   = app.Services.GetRequiredService<RoomService>();
var history = app.Services.GetRequiredService<HistoryStore>();
rooms.RoomClosed += room =>
{
    try { history.Add(room); }
    catch (Exception ex) { app.Logger.LogError(ex, "[HISTORY] Partie {Code} non enregistrée", room.Code); }
};
app.Lifetime.ApplicationStopping.Register(() => rooms.CloseAll("restart"));

// ── Endpoint OAuth Discord ─────────────────────────────────────────────────
// Lu au démarrage : sans secret le serveur refuse de démarrer plutôt que d'envoyer null à Discord.
var clientId     = Env("DISCORD_CLIENT_ID")
                   ?? app.Configuration["Discord:ClientId"]
                   ?? throw new InvalidOperationException("DISCORD_CLIENT_ID (ou Discord:ClientId) manquant");
var clientSecret = Env("DISCORD_CLIENT_SECRET")
                   ?? app.Configuration["Discord:ClientSecret"]
                   ?? throw new InvalidOperationException("DISCORD_CLIENT_SECRET (ou Discord:ClientSecret) manquant");
var redirectUri  = Env("DISCORD_REDIRECT_URI")
                   ?? app.Configuration["Discord:RedirectUri"]
                   ?? "http://localhost";

app.MapPost("/auth/discord/token", async (TokenRequest? body, IHttpClientFactory factory, ILogger<Program> logger) =>
{
    if (body?.Code is null)
        return Results.BadRequest("code manquant");

    var http = factory.CreateClient();
    var response = await http.PostAsync("https://discord.com/api/oauth2/token",
        new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"]    = "authorization_code",
            ["code"]          = body.Code,
            ["redirect_uri"]  = redirectUri,
            ["client_id"]     = clientId,
            ["client_secret"] = clientSecret,
        }));

    if (!response.IsSuccessStatusCode)
    {
        // le corps d'erreur Discord ne contient pas de secret (ex. {"error":"invalid_grant"})
        logger.LogWarning("[DISCORD AUTH] Échange token échoué : {Status} {Error}",
            (int)response.StatusCode, await response.Content.ReadAsStringAsync());
        return Results.Problem("Échange token échoué");
    }

    var json        = await response.Content.ReadAsStringAsync();
    var tokenResult = System.Text.Json.JsonDocument.Parse(json);
    var accessToken = tokenResult.RootElement
        .GetProperty("access_token").GetString();

    logger.LogInformation("[DISCORD AUTH] Token obtenu");
    return Results.Ok(new { access_token = accessToken });
});


app.Run();

record TokenRequest(string? Code);

public partial class Program; // for the tests' WebApplicationFactory