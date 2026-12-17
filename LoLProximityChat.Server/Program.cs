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
builder.Services.AddSingleton(sp => new RelayMonitor(builder.Configuration["TURN_METRICS_URL"], sp.GetRequiredService<TimeProvider>()));
// TURN relay for strict NATs (#44): without TURN_SECRET the voice gets STUN only. Its address: TURN_URLS, else TURN_HOST,
// else the box's public IP, found by itself (only looked up when a secret is set and no address is given)
builder.Services.AddSingleton<PublicAddress>();
var turnHost = builder.Configuration["TURN_HOST"];
var autoHost = !string.IsNullOrEmpty(builder.Configuration["TURN_SECRET"]) && string.IsNullOrEmpty(builder.Configuration["TURN_URLS"]) && string.IsNullOrEmpty(turnHost);
if (autoHost) builder.Services.AddHostedService(sp => sp.GetRequiredService<PublicAddress>());
builder.Services.AddSingleton(sp => new TurnCredentials(builder.Configuration["TURN_SECRET"], builder.Configuration["TURN_URLS"], sp.GetRequiredService<TimeProvider>(),
    autoHost ? () => sp.GetRequiredService<PublicAddress>().Current : () => turnHost));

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

app.Run();

public partial class Program; // for the tests' WebApplicationFactory