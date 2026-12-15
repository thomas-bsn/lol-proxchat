using System.Text.Json.Serialization;

namespace LoLProximityChat.Core.Models
{
    public class ActivePlayer
    {
        [JsonPropertyName("summonerName")]
        public string SummonerName { get; set; } = "";

        [JsonPropertyName("riotId")]
        public string RiotId { get; set; } = "";

        public string Name => RiotId != "" ? RiotId : SummonerName;
    }

    // mappe /liveclientdata/gamestats
    public class GameStats
    {
        [JsonPropertyName("gameTime")]
        public float GameTime { get; set; }
    }

    public class GameState
    {
        public bool   IsInGame         { get; set; }
        public string LocalPlayerName  { get; set; } = "";
        public List<PlayerInfo> Players { get; set; } = [];
        public float  GameTime         { get; set; }

        public List<PlayerInfo> OrderTeam => Players.Where(p => p.Team == "ORDER").ToList();
        public List<PlayerInfo> ChaosTeam => Players.Where(p => p.Team == "CHAOS").ToList();
        public PlayerInfo? LocalPlayer   => Players.FirstOrDefault(p => p.IsLocalPlayer);
    }
}