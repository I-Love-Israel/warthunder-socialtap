using System;
using System.Collections.Generic;

namespace WarThunderSocialTap
{
    /// <summary>Only publishes observed facts; never estimates a scoreboard rank from kills.</summary>
    class BattleDetails
    {
        const string Dot = " · ";
        readonly List<string> used = new List<string>();
        string[] lineup = new string[0];
        DateTime lineupAt = DateTime.MinValue;
        DateTime battleStart;
        DateTime placementAt = DateTime.MinValue;
        int? placement;

        public void BeginBattle(DateTime now)
        {
            battleStart = now;
            used.Clear();
            placement = null;
            placementAt = DateTime.MinValue;
        }

        public void EndBattle()
        {
            used.Clear();
            placement = null;
        }

        public void ObserveVehicle(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            if (!used.Contains(id)) used.Add(id);
            // A different loadout may have been selected while the app wasn't watching the game.
            // Discard an incompatible screen-read lineup rather than show the previous one.
            if (lineup.Length > 0 && Array.IndexOf(lineup, VehicleNames.Display(id)) < 0)
                lineup = new string[0];
        }

        public void ObserveScreen(ScreenReading reading, DateTime now, bool inBattle)
        {
            if (reading == null || reading.CapturedAt > now || (now - reading.CapturedAt).TotalSeconds > 15) return;
            if (reading.Lineup.Length > 0 && reading.CapturedAt > lineupAt)
            {
                if (string.Join("|", lineup) != string.Join("|", reading.Lineup))
                    Log.Write("Lineup read: " + string.Join(", ", reading.Lineup));
                lineup = (string[])reading.Lineup.Clone();
                lineupAt = reading.CapturedAt;
            }
            if (inBattle && reading.Placement.HasValue && reading.CapturedAt >= battleStart && reading.CapturedAt > placementAt)
            {
                if (placement != reading.Placement) Log.Write("Team placement read: #" + reading.Placement.Value);
                placement = reading.Placement;
                placementAt = reading.CapturedAt;
            }
        }

        public string Subtitle(string prefix, DateTime now, bool inBattle)
        {
            string result = Fit(prefix, 120);
            if (inBattle && placement.HasValue && (now - placementAt).TotalSeconds <= Config.PlacementMaxAgeSeconds)
                result += Dot + "Team: #" + placement.Value + " (last seen)";
            bool hasLineup = lineup.Length > 0 && (now - lineupAt).TotalMinutes <= 30;
            bool hasUsed = inBattle && used.Count > 0;
            int sections = (hasLineup ? 1 : 0) + (hasUsed ? 1 : 0);
            if (sections == 0) return result;
            int budget = (256 - result.Length - Dot.Length * sections) / sections;
            if (hasLineup) result += Dot + ListText("Lineup seen: ", lineup, budget);
            if (hasUsed)
            {
                var names = new List<string>();
                foreach (string id in used)
                {
                    string name = VehicleNames.Display(id);
                    if (!names.Contains(name)) names.Add(name);
                }
                result += Dot + ListText("Used: ", names.ToArray(), 256 - result.Length - Dot.Length);
            }
            return result;
        }

        static string ListText(string label, string[] names, int budget)
        {
            string text = "";
            for (int i = 0; i < names.Length; i++)
            {
                string candidate = text + (i == 0 ? "" : ", ") + names[i];
                string suffix = i + 1 < names.Length ? " +" + (names.Length - i - 1) : "";
                if (label.Length + candidate.Length + suffix.Length > budget)
                {
                    if (i == 0) return label + Fit(names[0], Math.Max(1, budget - label.Length - suffix.Length)) + suffix;
                    return label + text + " +" + (names.Length - i);
                }
                text = candidate;
            }
            return label + text;
        }

        static string Fit(string text, int max)
        {
            if (text.Length <= max) return text;
            int end = Math.Max(0, max - 1);
            if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--;
            return text.Substring(0, end).TrimEnd() + "…";
        }
    }
}
