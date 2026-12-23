using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WarThunderSocialTap
{
    /// <summary>
    /// Turns the game's internal map ids ("avg_egypt_sinai") into the names shown in game ("Sinai"),
    /// using the same public datamine as the BR table. Cached on disk and refreshed weekly.
    /// </summary>
    static class MapNames
    {
        static volatile Dictionary<string, string> names = new Dictionary<string, string>();
        static readonly Regex CsvPair = new Regex("^\"location/([^\"]+)\";\"((?:[^\"]|\"\")*)\"");
        static readonly string[] Prefixes = { "", "avg_", "air_", "avn_" };
        static string CachePath { get { return Paths.In("map-names.tsv"); } }

        public static int Count { get { return names.Count; } }

        internal static void Use(Dictionary<string, string> table) { names = table; } // for tests

        public static void Load()
        {
            try
            {
                if (!File.Exists(CachePath)) return;
                var loaded = new Dictionary<string, string>();
                foreach (string line in File.ReadAllLines(CachePath))
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0) loaded[line.Substring(0, tab)] = line.Substring(tab + 1);
                }
                names = loaded;
            }
            catch (Exception ex) { Log.Write("Map names cache: " + ex.Message); }
        }

        public static void Refresh()
        {
            try
            {
                if (names.Count > 50 && (DateTime.Now - File.GetLastWriteTime(CachePath)).TotalDays < 7) return;
                HttpResult result = Http.Get(Config.MapNamesUrl, 20000);
                if (result.Status != 200) return;
                Dictionary<string, string> loaded = Parse(result.Body);
                if (loaded.Count < 50) return;
                var cache = new StringBuilder();
                foreach (var pair in loaded) cache.Append(pair.Key).Append('\t').Append(pair.Value).Append('\n');
                File.WriteAllText(CachePath, cache.ToString());
                names = loaded;
                Log.Write("Map names updated: " + names.Count);
            }
            catch (Exception ex) { Log.Write("Map names update: " + ex.Message); }
        }

        internal static Dictionary<string, string> Parse(string csv)
        {
            var loaded = new Dictionary<string, string>();
            using (var reader = new StringReader(csv))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    Match match = CsvPair.Match(line);
                    if (!match.Success) continue;
                    string id = match.Groups[1].Value.ToLowerInvariant();
                    string name = match.Groups[2].Value.Replace("\"\"", "\"").Replace("​", "").Trim();
                    if (name.Length == 0 || id.Contains("/")) continue;
                    loaded[id] = name;
                }
            }
            return loaded;
        }

        /// <summary>
        /// In-game name for a level id. Also accepts the old style names this app used to store
        /// ("Egypt Sinai"), so maps learned before still get their proper name.
        /// </summary>
        public static string Display(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            string simple = Simple(value);
            foreach (string official in names.Values)
                if (Simple(official) == simple) return official; // already a proper name
            string slug = value.Trim().ToLowerInvariant().Replace(' ', '_');
            string name = Find(slug);
            if (name != null) return name;
            // "avg_normandy_snow" -> try "avg_normandy"
            string shorter = slug;
            int cut;
            while ((cut = shorter.LastIndexOf('_')) > 0)
            {
                shorter = shorter.Substring(0, cut);
                if (shorter.IndexOf('_') < 0 && Array.IndexOf(Prefixes, shorter + "_") >= 0) break; // only the prefix is left
                name = Find(shorter);
                if (name != null) return name;
            }
            return MapLearner.PrettyName(slug) ?? value;
        }

        /// <summary>
        /// The game's own spelling for a map name read off the screen ("Abandoned factory" ->
        /// "Abandoned Factory"), forgiving one misread letter. Null if the game has no such map.
        /// </summary>
        public static string Canonical(string read)
        {
            string key = Simple(read);
            if (key.Length < 3) return null;
            string close = null;
            bool ambiguous = false;
            foreach (string value in names.Values)
            {
                string candidate = Simple(value);
                if (candidate == key) return value;
                if (key.Length >= 6 && VehicleIndex.Distance(key, candidate, 1) <= 1)
                {
                    if (close != null && close != value) ambiguous = true;
                    close = value;
                }
            }
            return ambiguous ? null : close;
        }

        static string Simple(string text)
        {
            var result = new StringBuilder();
            foreach (char c in text.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) result.Append(c);
            return result.ToString();
        }

        static string Find(string slug)
        {
            Dictionary<string, string> table = names;
            string name;
            foreach (string prefix in Prefixes)
                if (table.TryGetValue(prefix + slug, out name)) return name;
            return null;
        }
    }
}
