using Microsoft.AspNetCore.SignalR.Client;

FakePlayerArgs opts;
try { opts = FakePlayerArgs.Parse(args); }
catch (ArgumentException ex)
{
    Console.WriteLine(ex.Message);
    Console.WriteLine(FakePlayerArgs.Usage);
    return 1;
}

var serverUrl       = $"{opts.ServerUrl}/proximity?v=3"; // the server's MinClientVersion
var gameId          = opts.Room;
var playerName      = opts.Name;
var discordUsername = opts.Discord; // doit être dans ton vocal Discord pour que son volume varie

var connection = new HubConnectionBuilder()
    .WithUrl(serverUrl)
    .WithAutomaticReconnect()
    .Build();

var lastVolumes = new Dictionary<string, int>();
connection.On<Dictionary<string, float>>("VolumesUpdated", volumes =>
{
    // ~4.5 updates/s per real player, mostly the same: print a player's volume only when it changes
    foreach (var (player, vol) in volumes)
    {
        var percent = (int)Math.Round(vol * 100);
        if (lastVolumes.TryGetValue(player, out var last) && last == percent) continue;
        lastVolumes[player] = percent;
        Console.WriteLine($"[VOLUME] {player} -> {percent}%");
    }
});

connection.On<string, string>("PlayerJoined", (name, discord) =>
    Console.WriteLine($"[EVENT] PlayerJoined: {name}"));

connection.On<string>("PlayerLeft", name =>
    Console.WriteLine($"[EVENT] PlayerLeft: {name}"));

await connection.StartAsync();
Console.WriteLine($"[OK] Connecté à {serverUrl} — connectionId={connection.ConnectionId}");

await connection.InvokeAsync("JoinGame", gameId, playerName, discordUsername);
await connection.InvokeAsync("SetChampion", opts.Champion, 0, opts.Team);
Console.WriteLine($"[OK] JoinGame envoyé → room {gameId} ({opts.Champion})");

// Démarre juste à côté du centre de la map (position du mode test du client)
float x = 7227f, y = 7400;

Console.WriteLine("Commandes : R (rapprocher de 500), E (éloigner de 500), M (centre/proche), F (loin, hors range), D (mort / vivant), Q (quitter)");

var cts = new CancellationTokenSource();

(float, float)? lastPos = null;
var dead = false;

// Envoie la position toutes les secondes en background (affichée seulement quand elle change)
_ = Task.Run(async () =>
{
    while (!cts.Token.IsCancellationRequested)
    {
        await connection.InvokeAsync("UpdatePosition", x, y);
        if ((x, y) != lastPos)
        {
            lastPos = (x, y);
            Console.WriteLine($"[POS] ({x:F0}, {y:F0})");
        }
        await Task.Delay(1000, cts.Token);
    }
}, cts.Token);

while (true)
{
    var key = Console.ReadKey(intercept: true).Key;
    switch (key)
    {
        case ConsoleKey.R: (x, y) = FakePlayerArgs.Step(x, y, 7400, 7400, -500); break;
        case ConsoleKey.E: (x, y) = FakePlayerArgs.Step(x, y, 7400, 7400, 500); break;
        case ConsoleKey.M: x = 7400; y = 7400; Console.WriteLine("\n[MOVE] Centre de la map (même position que le mode test)"); break;
        case ConsoleKey.F: x = 4000;  y = 4000; Console.WriteLine("\n[MOVE] Far (hors range)"); break;
        case ConsoleKey.D:
            dead = !dead;
            await connection.InvokeAsync("SetDead", dead);
            Console.WriteLine(dead ? "\n[DEAD] Mort : seuls les morts t'entendent" : "\n[ALIVE] Vivant");
            break;
        case ConsoleKey.Q:
            cts.Cancel();
            await connection.InvokeAsync("LeaveGame");
            await connection.StopAsync();
            Console.WriteLine("\n[OK] Déconnecté");
            return 0;
    }
}