using System.Diagnostics;
using LoLProximityChat.Core.Services;
using LoLProximityChat.Core.Voice;

FakePlayerArgs opts;
try { opts = FakePlayerArgs.Parse(args); }
catch (ArgumentException ex)
{
    Console.WriteLine(ex.Message);
    Console.WriteLine(FakePlayerArgs.Usage);
    return 1;
}

var gameId     = opts.Room;
var playerName = opts.Name;

// The app's own client and voice: the fake player is a real peer, and sends back what it hears (echo)
var connection = new SignalRClient(opts.ServerUrl);
var voice = new VoiceSession(connection);

var lastVolumes = new Dictionary<string, int>();
connection.OnVolumesUpdated += volumes =>
{
    // ~4.5 updates/s per real player, mostly the same: print a player's volume only when it changes
    foreach (var (player, vol) in volumes)
    {
        var percent = (int)Math.Round(vol * 100);
        if (lastVolumes.TryGetValue(player, out var last) && last == percent) continue;
        lastVolumes[player] = percent;
        Console.WriteLine($"[VOLUME] {player} -> {percent}%");
    }
};
connection.OnPlayerJoined += name => Console.WriteLine($"[EVENT] PlayerJoined: {name}");
connection.OnPlayerLeft   += name => Console.WriteLine($"[EVENT] PlayerLeft: {name}");
voice.TalkingChanged += (name, talking) => Console.WriteLine(talking ? $"[VOIX] {name} parle (renvoyé en écho)" : $"[VOIX] {name} se tait");

await connection.ConnectAsync();
if (connection.LastError != null || connection.UpdateRequired)
{
    Console.WriteLine($"[ERREUR] Connexion impossible : {connection.LastError ?? "version du serveur différente"}");
    return 1;
}
Console.WriteLine($"[OK] Connecté à {opts.ServerUrl}");

voice.Join(playerName); // before JoinGame: its ExistingPlayers start the calls
await connection.JoinGameAsync(gameId, playerName);
await connection.SetChampionAsync(opts.Champion, 0, opts.Team);
Console.WriteLine($"[OK] Room {gameId} rejointe ({opts.Champion}) : tout ce que j'entends est renvoyé");

var cts = new CancellationTokenSource();
void Echo(float[] buffer, int count) // no Span in the async loop
{
    voice.ReadMix(buffer.AsSpan(0, count));
    voice.SendMic(buffer.AsSpan(0, count));
}

// Echo: every 20 ms, what the room says (at its volumes) goes back to the room
_ = Task.Run(async () =>
{
    const int Rate = 48000;
    var clock = Stopwatch.StartNew();
    long done = 0;
    var buffer = new float[Rate / 10];
    var connected = 0;
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
    while (await timer.WaitForNextTickAsync(cts.Token))
    {
        // the timer drifts: read exactly the samples due since the start, capped to 100 ms after a stall
        var due = (int)Math.Min(clock.ElapsedTicks * Rate / Stopwatch.Frequency - done, buffer.Length);
        done += due;
        Echo(buffer, due);

        var now = voice.ConnectedPeers.Count();
        if (now != connected) Console.WriteLine($"[VOIX] {(connected = now)} joueur(s) connecté(s) en direct");
    }
});

// Démarre juste à côté du centre de la map (position du mode test du client)
float x = 7227f, y = 7400;

Console.WriteLine("Commandes : R (rapprocher de 500), E (éloigner de 500), M (centre/proche), F (loin, hors range), D (mort / vivant), Q (quitter)");

(float, float)? lastPos = null;
var dead = false;

// Envoie la position toutes les secondes en background (affichée seulement quand elle change)
_ = Task.Run(async () =>
{
    while (!cts.Token.IsCancellationRequested)
    {
        await connection.UpdatePositionAsync(x, y);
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
            await connection.SetDeadAsync(dead);
            Console.WriteLine(dead ? "\n[DEAD] Mort : seuls les morts t'entendent" : "\n[ALIVE] Vivant");
            break;
        case ConsoleKey.Q:
            cts.Cancel();
            voice.Leave();
            await connection.LeaveGameAsync();
            await voice.DisposeAsync();
            await connection.DisposeAsync();
            Console.WriteLine("\n[OK] Déconnecté");
            return 0;
    }
}