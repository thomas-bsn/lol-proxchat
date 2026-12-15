public record FakePlayerArgs(string ServerUrl, string Room, string Name, string Discord)
{
    public const string Usage =
        "Usage : FakePlayer [--server <url>] [--room <id>] [--name <pseudo LoL>] [--discord <username Discord>]";

    public static FakePlayerArgs Parse(string[] args)
    {
        var a = new FakePlayerArgs("https://lol-proxchat-production.up.railway.app", "TEST", "FakePlayer#TEST", "");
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
                _ => throw new ArgumentException($"Option inconnue : {args[i]}")
            };
        }
        return a;
    }
}
