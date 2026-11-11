using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WarThunderSocialTap
{
    /// <summary>English vehicle names from the same public datamine as the BR table.</summary>
    static class VehicleNames
    {
        static volatile Dictionary<string, string> names = new Dictionary<string, string>();
        static readonly Regex CsvPair = new Regex("^\"([^\"]+)\";\"((?:[^\"]|\"\")*)\"");
        static readonly Regex Markup = new Regex("<[^>]*>|\\{[^}]*\\}");
        static string CachePath { get { return Paths.In("vehicle-names.tsv"); } }

        public static void Load()
        {
            try
            {
                if (File.Exists(CachePath))
                {
                    var loaded = new Dictionary<string, string>();
                    foreach (string line in File.ReadAllLines(CachePath))
                    {
                        int tab = line.IndexOf('\t');
                        if (tab > 0) loaded[line.Substring(0, tab)] = line.Substring(tab + 1);
                    }
                    names = loaded;
                }
            }
            catch (Exception ex) { Log.Write("Vehicle names cache: " + ex.Message); }
        }

        public static void Refresh()
        {
            try
            {
                if (names.Count > 500 && (DateTime.Now - File.GetLastWriteTime(CachePath)).TotalDays < 7) return;
                HttpResult result = Http.Get(Config.VehicleNamesUrl, 20000);
                if (result.Status != 200) return;
                Dictionary<string, string> loaded = Parse(result.Body);
                if (loaded.Count < 500) return;
                var cache = new StringBuilder();
                foreach (var pair in loaded) cache.Append(pair.Key).Append('\t').Append(pair.Value).Append('\n');
                File.WriteAllText(CachePath, cache.ToString());
                names = loaded;
                Log.Write("Vehicle names updated: " + names.Count);
            }
            catch (Exception ex) { Log.Write("Vehicle names update: " + ex.Message); }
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
                    if (!match.Success || !match.Groups[1].Value.EndsWith("_shop", StringComparison.Ordinal)) continue;
                    string id = match.Groups[1].Value;
                    string name = Markup.Replace(match.Groups[2].Value.Replace("\"\"", "\""), "").Trim();
                    if (name.Length == 0 || name.Contains("\\n")) continue;
                    loaded[id.Substring(0, id.Length - 5)] = name;
                }
            }
            return loaded;
        }

        public static string Display(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            string name;
            if (names.TryGetValue(id, out name)) return name;
            int first = id.IndexOf('_');
            return (first >= 0 ? id.Substring(first + 1) : id).Replace('_', ' ').ToUpperInvariant();
        }

        public static Dictionary<string, string> All { get { return names; } }

        internal static string Compact(string text)
        {
            var result = new StringBuilder();
            foreach (char c in text.ToUpperInvariant())
            {
                if (!char.IsLetterOrDigit(c)) continue;
                // Windows OCR commonly reads M1A1 as MIAI. Apply the same folding to
                // recognised text and the dictionary, including O/0 and lower-case l.
                result.Append(c == 'I' || c == 'L' ? '1' : (c == 'O' ? '0' : c));
            }
            return result.ToString();
        }
    }
}
