using System.Text.Json.Serialization;

namespace LoLProximityChat.Core.Models
{
    public class PlayerInfo
    {
        [JsonPropertyName("summonerName")]
        public string SummonerName { get; set; } = "";

        // "GameName#TAG"; summonerName is stale since the Riot ID change (Nov 2023)
        [JsonPropertyName("riotId")]
        public string RiotId { get; set; } = "";

        [JsonPropertyName("isBot")]
        public bool IsBot { get; set; }

        public string Name => RiotId != "" ? RiotId : SummonerName;

        [JsonPropertyName("championName")]
        public string ChampionName { get; set; } = "";

        // Clé interne non localisée, ex. "game_character_displayname_Nunu"
        [JsonPropertyName("rawChampionName")]
        public string RawChampionName { get; set; } = "";

        // Skin number (Data Dragon's "num"), 0 = base skin
        [JsonPropertyName("skinID")]
        public int SkinId { get; set; }

        [JsonPropertyName("team")]
        public string Team { get; set; } = ""; // "ORDER" | "CHAOS"

        [JsonPropertyName("isDead")]
        public bool IsDead { get; set; }

        [JsonPropertyName("position")]
        public string Position { get; set; } = ""; // TOP | JUNGLE | MIDDLE | BOTTOM | UTILITY

        // Renseigné localement après désérialisation
        public bool IsLocalPlayer { get; set; }

        public string TeamLabel => Team == "ORDER" ? "Bleu" : "Rouge";
    }
}