using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;

var builder = WebApplication.CreateBuilder(args);
var port = Environment.GetEnvironmentVariable("PORT") ?? "5128";

builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
builder.Services.AddSignalR();
builder.Services.AddSingleton<RoomService>();
builder.Services.AddHttpClient();

var app = builder.Build();

app.MapHub<ProximityHub>("/proximity");

// ── Endpoint OAuth Discord ─────────────────────────────────────────────────
// Lu au démarrage : sans secret le serveur refuse de démarrer plutôt que d'envoyer null à Discord.
// an empty variable (e.g. a compose default "${VAR:-}") counts as missing
static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;

var clientId     = Env("DISCORD_CLIENT_ID")
                   ?? builder.Configuration["Discord:ClientId"]
                   ?? throw new InvalidOperationException("DISCORD_CLIENT_ID (ou Discord:ClientId) manquant");
var clientSecret = Env("DISCORD_CLIENT_SECRET")
                   ?? builder.Configuration["Discord:ClientSecret"]
                   ?? throw new InvalidOperationException("DISCORD_CLIENT_SECRET (ou Discord:ClientSecret) manquant");
var redirectUri  = Env("DISCORD_REDIRECT_URI")
                   ?? builder.Configuration["Discord:RedirectUri"]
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