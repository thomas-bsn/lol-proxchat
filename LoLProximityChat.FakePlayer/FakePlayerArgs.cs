public record FakePlayerArgs(string ServerUrl, string Room, string Name, string Discord, string Champion = "Garen", string Team = "CHAOS")
{
    public const string Usage =
        "Usage : FakePlayer [--server <url>] [--room <id>] [--name <pseudo LoL>] [--discord <username Discord>] [--champion <clé Data Dragon, ex. Zed>] [--team ORDER|CHAOS]";

    public static FakePlayerArgs Parse(string[] args)
    {
        var a = new FakePlayerArgs("http://localhost:5128", "TEST", "FakePlayer#TEST", "");
        for (int i = 0; i < args.Length; i += 2)
        {
            if (i + 1 >= args.Length) throw new ArgumentException($"Valeur manquante pour {args[i]}");
            var v = args[i + 1];
            a = args[i] switch
            {
                "--server"  => a with { ServerUrl = v },
                "--room"    => a with { Room = v },
                "--name"    => a with { Name = v },
                "--discord" => a with { Discord = v },
                "--champion" => a with { Champion = v },
                "--team"     => a with { Team = v },
                _ => throw new ArgumentException($"Option inconnue : {args[i]}")
            };
        }
        return a;
    }

    // Avance (step > 0 éloigne, step < 0 rapproche) en ligne droite par rapport au centre (cx, cy), sans le dépasser.
    public static (float x, float y) Step(float x, float y, float cx, float cy, float step)
    {
        float dx = x - cx, dy = y - cy, d = MathF.Sqrt(dx * dx + dy * dy);
        var (ux, uy) = d < 0.001f ? (-1f, 0f) : (dx / d, dy / d); // au centre : on s'éloigne vers la gauche
        float nd = Math.Max(0, d + step);
        return (cx + ux * nd, cy + uy * nd);
    }
}
