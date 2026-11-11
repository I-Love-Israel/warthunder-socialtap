using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace WarThunderSocialTap
{
    class ScreenLine
    {
        public string Text;
        public double Y; // Fraction of the game client height.
    }

    class ScreenReading
    {
        public DateTime CapturedAt;
        public int? Placement;
        public string[] Lineup = new string[0]; // Only vehicle names actually recognised on screen.
    }

    static class ScreenParser
    {
        static readonly Regex Place = new Regex(@"\b(?:my\s+)?(?:place|position)\s+(?:in|on)\s+(?:the\s+)?team\s*[:\-]?\s*(\d{1,2})(?!\d)", RegexOptions.IgnoreCase);
        static readonly Regex PlaceLabel = new Regex(@"\b(?:my\s+)?(?:place|position)\s+(?:in|on)\s+(?:the\s+)?team\s*[:\-]?\s*$", RegexOptions.IgnoreCase);
        static readonly Regex Number = new Regex(@"^\s*(\d{1,2})\s*$");
        static readonly Regex VehicleScreen = new Regex(@"\b(to\s+battle|spawn\s+points?|spawn\s+cost|choose\s+(?:a\s+)?(?:crew|vehicle)|select\s+(?:a\s+)?vehicle|crew\s+slots?)\b", RegexOptions.IgnoreCase);

        public static ScreenReading Parse(IList<ScreenLine> lines, DateTime capturedAt, Dictionary<string, string> vehicleNames)
        {
            var result = new ScreenReading();
            result.CapturedAt = capturedAt;
            bool vehicleScreen = false, scoreboard = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string text = lines[i].Text;
                if (VehicleScreen.IsMatch(text)) vehicleScreen = true;
                Match place = Place.Match(text);
                if (!place.Success && PlaceLabel.IsMatch(text) && i + 1 < lines.Count &&
                    Math.Abs(lines[i + 1].Y - lines[i].Y) < 0.045)
                    place = Number.Match(lines[i + 1].Text);
                if (PlaceLabel.IsMatch(text) || Place.IsMatch(text)) scoreboard = true;
                int value;
                if (place.Success && int.TryParse(place.Groups[1].Value, out value) && value >= 1 && value <= 64)
                    result.Placement = value;
            }
            if (!vehicleScreen || scoreboard) return result;

            // Read only the vehicle-card bands. Never mistake other players' scoreboard vehicles
            // or kill feed for the user's lineup. Match longest names first (M1A1 AIM vs M1A1).
            var candidates = new List<KeyValuePair<string, string>>();
            foreach (var pair in vehicleNames)
            {
                string compact = VehicleNames.Compact(pair.Value);
                if (compact.Length >= 3) candidates.Add(new KeyValuePair<string, string>(compact, pair.Value));
            }
            candidates.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b) { return b.Key.Length.CompareTo(a.Key.Length); });
            var top = new List<string>();
            var bottom = new List<string>();
            foreach (ScreenLine line in lines)
            {
                if (line.Y > 0.42 && line.Y < 0.75) continue;
                string remaining = VehicleNames.Compact(line.Text);
                var matches = new List<KeyValuePair<int, string>>();
                foreach (var candidate in candidates)
                {
                    int index = remaining.IndexOf(candidate.Key, StringComparison.Ordinal);
                    if (index < 0) continue;
                    matches.Add(new KeyValuePair<int, string>(index, candidate.Value));
                    remaining = remaining.Substring(0, index) + new string(' ', candidate.Key.Length) + remaining.Substring(index + candidate.Key.Length);
                }
                matches.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b) { return a.Key.CompareTo(b.Key); });
                List<string> band = line.Y >= 0.75 ? bottom : top;
                foreach (var match in matches) if (!band.Contains(match.Value)) band.Add(match.Value);
            }
            // The hangar's cards are along the bottom; spawn cards are along the top.
            result.Lineup = (bottom.Count > 0 ? bottom : top).ToArray();
            return result;
        }
    }
}
