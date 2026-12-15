namespace LoLProximityChat.Core.Services
{
    // Mode test sans LoL : rejoint la room TEST et envoie une position fixe au centre de la map.
    public static class TestMode
    {
        public const string Room = "TEST";
        public const float CenterX = 7400f, CenterY = 7400f;

        public static async Task RunAsync(SignalRClient signalR, string playerName, string discordUsername, CancellationToken ct)
        {
            await signalR.JoinGameAsync(Room, playerName, discordUsername);
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await signalR.UpdatePositionAsync(Room, playerName, CenterX, CenterY);
                    await Task.Delay(1000, ct);
                }
            }
            catch (OperationCanceledException) { }
        }
    }
}
