namespace LoLProximityChat.Core.Services
{
    public static class ChampionLabels
    {
        /// <summary>Index of the classifier label matching the champion, or -1.
        /// Ignores case, spaces and punctuation ("Kai'Sa" = "KaiSa", "Dr. Mundo" = "Dr_ Mundo").
        /// Tries the Live API rawChampionName key first ("game_character_displayname_Nunu" → "Nunu"),
        /// since championName is localized and not always the label ("Nunu et Willump").</summary>
        public static int FindIndex(IReadOnlyDictionary<int, string> labels, string championName, string rawChampionName = "")
        {
            var rawKey = rawChampionName[(rawChampionName.LastIndexOf('_') + 1)..];
            var idx = Find(labels, rawKey);
            return idx >= 0 ? idx : Find(labels, championName);
        }

        private static int Find(IReadOnlyDictionary<int, string> labels, string championName)
        {
            var key = Normalize(championName);
            if (key == "monkeyking") key = "wukong"; // Riot's internal id for Wukong
            if (key == "nunu") key = "nunuwillump"; // LoLProxChat labels say "Nunu _ Willump", the raw key says "Nunu"
            if (key == "") return -1;

            foreach (var (idx, name) in labels)
                if (Normalize(name) == key) return idx;
            return -1;
        }

        private static string Normalize(string s)
            => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
    }
}
