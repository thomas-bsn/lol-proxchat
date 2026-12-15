using Microsoft.AspNetCore.SignalR.Client;

FakePlayerArgs opts;
try { opts = FakePlayerArgs.Parse(args); }
catch (ArgumentException ex)
{
    Console.WriteLine(ex.Message);
    Console.WriteLine(FakePlayerArgs.Usage);
    return 1;
}

var serverUrl       = $"{opts.ServerUrl}/proximity";
var gameId          = opts.Room;
var playerName      = opts.Name;
var discordUsername = opts.Discord; // doit être dans ton vocal Discord pour que son volume varie

var connection = new HubConnectionBuilder()
    .WithUrl(serverUrl)
    .WithAutomaticReconnect()
    .Build();

connection.On<Dictionary<string, float>>("VolumesUpdated", volumes =>
{
    foreach (var (player, vol) in volumes)
        Console.WriteLine($"[VOLUME] {player} -> {vol * 100:F0}%");
});

connection.On<string, string>("PlayerJoined", (name, discord) =>
    Console.WriteLine($"[EVENT] PlayerJoined: {name}"));

connection.On<string>("PlayerLeft", name =>
    Console.WriteLine($"[EVENT] PlayerLeft: {name}"));

await connection.StartAsync();
Console.WriteLine($"[OK] Connecté à {serverUrl} — connectionId={connection.ConnectionId}");

await connection.InvokeAsync("JoinGame", gameId, playerName, discordUsername);
Console.WriteLine($"[OK] JoinGame envoyé → room {gameId}");

// Démarre juste à côté du centre de la map (position du mode test du client)
float x = 7227f, y = 7400;

Console.WriteLine("Commandes : R (rapprocher de 500), E (éloigner de 500), M (centre/proche), F (loin, hors range), Q (quitter)");

var cts = new CancellationTokenSource();

// Envoie la position toutes les secondes en background
_ = Task.Run(async () =>
{
    while (!cts.Token.IsCancellationRequested)
    {
        await connection.InvokeAsync("UpdatePosition", gameId, playerName, x, y);
        Console.Write($"\r[POS] ({x:F0}, {y:F0})                    ");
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
        case ConsoleKey.Q:
            cts.Cancel();
            await connection.InvokeAsync("LeaveGame", gameId, playerName);
            await connection.StopAsync();
            Console.WriteLine("\n[OK] Déconnecté");
            return 0;
    }
}