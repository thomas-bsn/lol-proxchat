using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using LoLProximityChat.Server.Hubs;
using LoLProximityChat.Server.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace LoLProximityChat.Server.Admin
{
    // The dashboard at /admin: pages for the browser, JSON under /admin/api (session required)
    public static class AdminEndpoints
    {
        public const string LoginLimit = "admin-login";
        private static readonly int[] PageSizes = [5, 10, 25, 50];

        public static void MapAdmin(this WebApplication app, string username, string password)
        {
            app.MapGet("/", () => Results.Redirect("/admin"));

            // One address, two pages (sign-in or dashboard): never cached, or the sign-in form comes back after signing in
            IResult Page(HttpContext ctx, string file)
            {
                ctx.Response.Headers.CacheControl = "no-store";
                return Results.Content(File.ReadAllText(Path.Combine(app.Environment.WebRootPath, "admin",
                    ctx.User.Identity?.IsAuthenticated == true ? file : "login.html")), "text/html; charset=utf-8");
            }
            app.MapGet("/admin", (HttpContext ctx) => Page(ctx, "index.html"));
            app.MapGet("/admin/rooms/{code}", (HttpContext ctx) => Page(ctx, "room.html"));
            foreach (var (file, type) in new[] { ("admin.css", "text/css; charset=utf-8"), ("admin.js", "text/javascript; charset=utf-8"), ("favicon.ico", "image/x-icon"), ("icon.png", "image/png") })
                app.MapGet($"/admin/{file}", () => Results.File(Path.Combine(app.Environment.WebRootPath, "admin", file), type));

            app.MapPost("/admin/login", async (HttpContext ctx) =>
            {
                var form = await ctx.Request.ReadFormAsync();
                // both compared, in constant time: the answer time tells nothing about either
                if (!(Same(form["username"].ToString(), username) & Same(form["password"].ToString(), password)))
                    return Results.Redirect("/admin?error=1");
                var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, username)], CookieAuthenticationDefaults.AuthenticationScheme);
                await ctx.SignInAsync(new ClaimsPrincipal(identity));
                return Results.Redirect("/admin");
            }).RequireRateLimiting(LoginLimit);

            app.MapPost("/admin/logout", async (HttpContext ctx) =>
            {
                await ctx.SignOutAsync();
                return Results.Redirect("/admin");
            });

            var api = app.MapGroup("/admin/api").RequireAuthorization();

            api.MapGet("/state", async (string? q, int? page, int? size, RoomService rooms, ServerStats stats, ResourceMonitor resources, RelayMonitor relay) =>
            {
                var all = rooms.Snapshot();
                var query = q?.Trim().ToLowerInvariant() ?? "";
                var matches = query == "" ? null : all
                    .SelectMany(r => r.Players.Select(p => (room: r, player: p)))
                    .Where(m => new[] { m.player.Riot, m.player.Champion }.Any(v => v.ToLowerInvariant().Contains(query)))
                    .Select(m => new { room = m.room.Code, test = m.room.Test, m.player.Riot, m.player.Champion, m.player.Team, m.player.Dead })
                    .ToList();
                var (p, s) = Paging(page, size, matches?.Count ?? all.Count);
                return Results.Ok(new
                {
                    health = new
                    {
                        connections = stats.Connections,
                        players = all.Sum(r => r.Players.Count),
                        rooms = all.Count,
                        positionsPerSecond = Math.Round(stats.Positions.PerSecond, 1),
                        volumeMessagesPerSecond = Math.Round(stats.VolumeMessages.PerSecond, 1),
                        minClientVersion = ProximityHub.MinClientVersion,
                        version = Environment.GetEnvironmentVariable("APP_VERSION") is { Length: > 0 } v ? v : "dev",
                        uptimeSeconds = (long)stats.Uptime.TotalSeconds,
                    },
                    resources = resources.Read(),
                    relay = await relay.ReadAsync(),
                    rooms = new { total = all.Count, page = p, size = s, items = matches == null ? all.Skip((p - 1) * s).Take(s).ToList() : [] },
                    matches = matches == null ? null : new { total = matches.Count, page = p, size = s, items = matches.Skip((p - 1) * s).Take(s).ToList() },
                });
            });

            api.MapGet("/rooms/{code}", (string code, RoomService rooms) =>
                rooms.GetRoom(code) is { } room ? Results.Ok(room) : Results.NotFound());

            api.MapGet("/rooms/{code}/log", (string code, long? after, RoomService rooms) =>
                rooms.GetLog(code, after ?? 0) is { } lines ? Results.Ok(lines) : Results.NotFound());

            api.MapGet("/history", (string? q, int? page, int? size, HistoryStore history) =>
            {
                var s = PageSizes.Contains(size ?? 0) ? size!.Value : 10;
                var p = Math.Max(1, page ?? 1);
                var (total, games) = history.Query(q, p, s);
                return Results.Ok(new { stats = history.Stats(), total, page = p, size = s, items = games });
            });
        }

        // 5, 10, 25 or 50 per page (10 by default); a page past the end shows the last one
        private static (int page, int size) Paging(int? page, int? size, int total)
        {
            var s = PageSizes.Contains(size ?? 0) ? size!.Value : 10;
            var last = Math.Max(1, (total + s - 1) / s);
            return (Math.Clamp(page ?? 1, 1, last), s);
        }

        private static bool Same(string given, string expected) =>
            CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
    }
}
