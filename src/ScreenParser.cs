using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WarThunderSocialTap
{
    /// <summary>One piece of text found on screen. Position and size are in pixels of the captured game window.</summary>
    class ScreenLine
    {
        public string Text;
        public double X, Y, W, H;
        public double CenterY { get { return Y + H / 2; } }
        public double Right { get { return X + W; } }
    }

    /// <summary>What one look at the game window told us. Fields stay empty when that thing was not on screen.</summary>
    class ScreenReading
    {
        public DateTime CapturedAt;
        public string WindowState;                  // from the window title: "", "In battle", "Loading", ...
        public string Mode;                         // "AB", "RB" or "SB"
        public string MissionType;                  // e.g. "Domination"
        public string MapName;                      // e.g. "Abandoned factory"
        public bool RespawnScreen;                  // the vehicle-selection screen inside a battle
        public string[] Lineup = new string[0];     // vehicle ids in crew-slot order (respawn screen only)
        public double? LineupTopBr;                 // highest battle rating printed on those cards
        public int? Placement;                      // row of the player on the scoreboard, 1 = top
        public int? TeamSize;
    }

    /// <summary>Where the two text rows of the vehicle cards are, in pixels of the captured window.</summary>
    class CardRows
    {
        public double NameY, BrY;   // vertical centre of each row
        public double Unit;         // size of one "1080p pixel" in this capture (window height / 1080)
        public List<KeyValuePair<double, int>> Costs = new List<KeyValuePair<double, int>>(); // x centre -> spawn cost of each card
        public double Top { get { return NameY - 14 * Unit; } }
        public double Bottom { get { return BrY + 14 * Unit; } }
    }

    /// <summary>Pure text-and-position logic: no screen access, so it can be tested with recorded samples.</summary>
    static class ScreenParser
    {
        // "Realistic Battles, [Domination] Abandoned factory" - top-left of the loading and respawn screens.
        static readonly Regex Header = new Regex(@"(Arcade|Realistic|Simulator)\s+Battles?\s*[,.]\s*[\[\(\{]\s*([^\]\)\}]{3,30})[\]\)\}]\s*(.{3,40})$", RegexOptions.IgnoreCase);
        static readonly Regex SpawnCost = new Regex(@"^\d{2,4}\s*[sS5][pP]$");
        static readonly Regex BrWithDot = new Regex(@"^\D?(\d{1,2})[.,](\d)(?!\d)");
        static readonly Regex BrNoDot = new Regex(@"^(\d{1,2})(\d)\D*$");
        static readonly Regex PlaceText = new Regex(@"\b(?:my\s+)?(?:place|position)\s+(?:in|on)\s+(?:the\s+)?team\s*[:\-]?\s*(\d{1,2})(?!\d)", RegexOptions.IgnoreCase);
        static readonly Regex MapChars = new Regex(@"^[\p{L}\d][\p{L}\d '\-\.]{2,38}$");

        /// <summary>Reads everything except the vehicle cards, which need a sharper second look (see FindCardRows).</summary>
        public static ScreenReading Parse(IList<ScreenLine> lines, double width, double height, DateTime capturedAt, string windowState)
        {
            var result = new ScreenReading();
            result.CapturedAt = capturedAt;
            result.WindowState = windowState;
            foreach (ScreenLine line in lines)
            {
                // The mission header sits in the top-left corner.
                if (result.MapName == null && line.Y < height * 0.08 && line.X < width * 0.12)
                {
                    Match header = Header.Match(line.Text.Trim());
                    if (header.Success)
                    {
                        string map = CleanMapName(header.Groups[3].Value);
                        if (map != null)
                        {
                            string kind = header.Groups[1].Value.ToLowerInvariant();
                            result.Mode = kind.StartsWith("a") ? "AB" : (kind.StartsWith("s") ? "SB" : "RB");
                            result.MissionType = header.Groups[2].Value.Trim();
                            result.MapName = map;
                        }
                    }
                }
                Match place = PlaceText.Match(line.Text);
                int value;
                if (place.Success && int.TryParse(place.Groups[1].Value, out value) && value >= 1 && value <= 32)
                    result.Placement = value;
            }
            result.RespawnScreen = FindCardRows(lines, height) != null && result.MapName != null;
            Scoreboard.Read(lines, width, height, result);
            return result;
        }

        static string CleanMapName(string raw)
        {
            string map = Regex.Replace(raw, @"\s+", " ").Trim().TrimEnd('.', ',', ';', ':', '|').Trim();
            return MapChars.IsMatch(map) ? map : null;
        }

        /// <summary>
        /// On the respawn screen every vehicle card has its spawn cost ("100 SP") printed above it.
        /// Those labels tell us exactly where the name row and the battle-rating row are.
        /// </summary>
        public static CardRows FindCardRows(IList<ScreenLine> lines, double height)
        {
            var tops = new List<double>();
            foreach (ScreenLine line in lines)
                if (line.Y < height * 0.25 && SpawnCost.IsMatch(line.Text.Trim())) tops.Add(line.CenterY);
            if (tops.Count < 2) return null;
            tops.Sort();
            double y = tops[tops.Count / 2];
            int agree = 0;
            foreach (double t in tops) if (Math.Abs(t - y) < height * 0.01) agree++;
            if (agree < 2) return null;
            var rows = new CardRows();
            rows.Unit = height / 1080.0;
            rows.NameY = y + 28 * rows.Unit;
            rows.BrY = y + 52 * rows.Unit;
            foreach (ScreenLine line in lines)
            {
                string text = line.Text.Trim();
                if (Math.Abs(line.CenterY - y) > height * 0.01 || !SpawnCost.IsMatch(text)) continue;
                int cost;
                if (int.TryParse(Regex.Match(text, @"^\d+").Value, out cost))
                    rows.Costs.Add(new KeyValuePair<double, int>(line.X + line.W / 2, cost));
            }
            return rows;
        }

        public static double? ParseBr(string text)
        {
            string t = text.Trim();
            Match m = BrWithDot.Match(t);
            if (!m.Success) m = BrNoDot.Match(t);
            if (!m.Success) return null;
            int whole = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int tenth = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (whole < 1 || whole > 20 || (tenth != 0 && tenth != 3 && tenth != 7)) return null;
            return whole + tenth / 10.0;
        }

        /// <summary>
        /// Turns the words of the card strip into vehicles, left to right. Each card shows the name
        /// with the battle rating right below it, 152 "1080p pixels" apart from the next card.
        /// </summary>
        public static List<string> ParseCards(IList<ScreenLine> words, CardRows rows, IList<VehicleEntry> vehicles, out double topBr)
        {
            topBr = 0;
            double u = rows.Unit, tolerance = 11 * u;
            // At top tier the game adds a 2500 SP nuclear-strike aircraft at the end of the strip.
            // It is offered to everyone and is not part of your lineup.
            var notYours = new List<double>();
            foreach (KeyValuePair<double, int> cost in rows.Costs)
                if (cost.Value >= 2000) notYours.Add(cost.Key);
            var names = new List<ScreenLine>();
            var ratings = new List<KeyValuePair<ScreenLine, double>>();
            // The strip is read in overlapping pieces, so words in the overlap arrive twice.
            var unique = new List<ScreenLine>();
            foreach (ScreenLine w in words)
            {
                bool seen = false;
                foreach (ScreenLine other in unique)
                    if (Math.Abs(other.X - w.X) < 8 * u && Math.Abs(other.CenterY - w.CenterY) < 8 * u && Math.Abs(other.Right - w.Right) < 12 * u) seen = true;
                if (!seen) unique.Add(w);
            }
            foreach (ScreenLine w in unique)
            {
                if (Math.Abs(w.CenterY - rows.BrY) < tolerance)
                {
                    double? br = ParseBr(w.Text);
                    if (br.HasValue) ratings.Add(new KeyValuePair<ScreenLine, double>(w, br.Value));
                }
                else if (Math.Abs(w.CenterY - rows.NameY) < tolerance) names.Add(w);
            }
            names.Sort(delegate(ScreenLine a, ScreenLine b) { return a.X.CompareTo(b.X); });
            ratings.Sort(delegate(KeyValuePair<ScreenLine, double> a, KeyValuePair<ScreenLine, double> b) { return a.Key.X.CompareTo(b.Key.X); });

            var found = new List<KeyValuePair<double, VehicleEntry>>(); // card position -> vehicle
            var used = new bool[names.Count];
            foreach (KeyValuePair<ScreenLine, double> rating in ratings)
            {
                // The rating starts 102 px right of the card's left edge; the card is 152 px wide.
                double left = rating.Key.X - 106 * u, right = rating.Key.X + 52 * u;
                string text = "";
                for (int i = 0; i < names.Count; i++)
                {
                    double centre = names[i].X + names[i].W / 2;
                    if (used[i] || centre < left || centre > right) continue;
                    used[i] = true;
                    text += (text.Length > 0 ? " " : "") + names[i].Text;
                }
                if (text.Length == 0) continue;
                VehicleEntry match = VehicleIndex.Match(text, rating.Value, vehicles);
                if (match == null) continue;
                found.Add(new KeyValuePair<double, VehicleEntry>(left, match));
                if (rating.Value > topBr) topBr = rating.Value;
            }

            // Cards whose rating was not readable: only an exact name is good enough.
            string loose = "";
            double looseLeft = 0, lastRight = double.MinValue;
            for (int i = 0; i <= names.Count; i++)
            {
                bool end = i == names.Count;
                if (!end && used[i]) continue;
                if (end || (loose.Length > 0 && names[i].X - lastRight > 30 * u))
                {
                    if (loose.Length > 0)
                    {
                        VehicleEntry match = VehicleIndex.Match(loose, null, vehicles);
                        // The shared nuclear-strike aircraft is the one card that never shows a rating.
                        if (match != null && match.Compact.Length >= 4 && !VehicleNames.IsNukeCarrier(match.Name)) found.Add(new KeyValuePair<double, VehicleEntry>(looseLeft - 60 * u, match));
                    }
                    loose = "";
                }
                if (end) break;
                if (loose.Length == 0) looseLeft = names[i].X;
                loose += (loose.Length > 0 ? " " : "") + names[i].Text;
                lastRight = names[i].Right;
            }

            found.Sort(delegate(KeyValuePair<double, VehicleEntry> a, KeyValuePair<double, VehicleEntry> b) { return a.Key.CompareTo(b.Key); });
            var ids = new List<string>();
            double lastX = double.MinValue;
            foreach (KeyValuePair<double, VehicleEntry> card in found)
            {
                bool special = false;
                foreach (double costX in notYours)
                    if (costX > card.Key - 20 * u && costX < card.Key + 172 * u) special = true;
                if (special) continue;
                // The strip is read in overlapping pieces, so the same card can turn up twice.
                if (card.Key - lastX < 90 * u && ids.Count > 0) continue;
                if (ids.Contains(card.Value.Id)) continue;
                ids.Add(card.Value.Id);
                lastX = card.Key;
            }
            return ids;
        }
    }
}
