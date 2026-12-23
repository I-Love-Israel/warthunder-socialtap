using System;
using System.Collections.Generic;

namespace WarThunderSocialTap
{
    /// <summary>
    /// What is known about the current battle: map, lineup, team place and the vehicles played.
    /// Everything here was either read off the game's own screens or reported by its local web page.
    /// </summary>
    class BattleDetails
    {
        readonly List<string> used = new List<string>();
        string[] lineup = new string[0];
        double? lineupTopBr;
        DateTime battleStart = DateTime.MinValue;
        bool inBattle;

        // Map header seen on the loading screen, which appears a moment before the battle "starts".
        string loadingMap, loadingMode;
        DateTime loadingAt = DateTime.MinValue;
        string unconfirmedMap;

        public string MapName { get; private set; }     // as the game writes it, e.g. "Abandoned Factory"
        public string Mode { get; private set; }        // "AB", "RB", "SB" or null if not seen yet
        public int? Placement { get; private set; }
        public int? TeamSize { get; private set; }

        public void BeginBattle(DateTime now)
        {
            Reset();
            inBattle = true;
            battleStart = now;
            if (loadingMap != null && (now - loadingAt).TotalSeconds <= 120)
            {
                MapName = loadingMap;
                Mode = loadingMode;
                Log.Write("Map read from loading screen: " + MapName);
            }
            loadingMap = null;
        }

        public void EndBattle()
        {
            Reset();
            inBattle = false;
        }

        void Reset()
        {
            used.Clear();
            lineup = new string[0];
            lineupTopBr = null;
            MapName = null;
            Mode = null;
            Placement = null;
            TeamSize = null;
            unconfirmedMap = null;
        }

        public void ObserveVehicle(string id)
        {
            if (!VehicleNames.IsRealVehicle(id)) return;
            if (!used.Contains(id)) used.Add(id);
        }

        public void ObserveScreen(ScreenReading reading, DateTime now)
        {
            if (reading == null || reading.CapturedAt > now.AddSeconds(2) || (now - reading.CapturedAt).TotalSeconds > 20) return;

            if (reading.MapName != null)
            {
                string official = MapNames.Canonical(reading.MapName);
                if (!inBattle)
                {
                    // Only the loading screen counts here; the results screen of the previous battle
                    // shows the same kind of header and must not leak into the next battle.
                    if (reading.WindowState == "Loading" && official != null)
                    {
                        loadingMap = official;
                        loadingMode = reading.Mode;
                        loadingAt = reading.CapturedAt;
                    }
                }
                else if (reading.CapturedAt >= battleStart.AddSeconds(-5))
                {
                    // A name the game's own map list knows is trusted at once; anything else has to be
                    // read the same way twice, so a one-off misreading never reaches the card.
                    string accepted = official;
                    if (accepted == null && unconfirmedMap == reading.MapName) accepted = reading.MapName;
                    unconfirmedMap = reading.MapName;
                    if (accepted != null && (MapName == null || (official != null && MapName != official)))
                    {
                        MapName = accepted;
                        Log.Write("Map read from screen: " + MapName);
                    }
                    if (reading.Mode != null) Mode = reading.Mode;
                }
            }

            if (!inBattle || reading.CapturedAt < battleStart) return;

            // Keep the fullest reading: a tooltip can hide a card for a moment, but cards never
            // disappear from a lineup in the middle of a battle.
            if (reading.RespawnScreen && reading.Lineup.Length >= 2 && reading.Lineup.Length >= lineup.Length)
            {
                if (string.Join("|", lineup) != string.Join("|", reading.Lineup))
                    Log.Write("Lineup read: " + NamesOf(reading.Lineup));
                lineup = (string[])reading.Lineup.Clone();
                if (reading.LineupTopBr.HasValue) lineupTopBr = reading.LineupTopBr;
            }

            if (reading.Placement.HasValue)
            {
                if (Placement != reading.Placement) Log.Write("Team place read: #" + reading.Placement.Value +
                    (reading.TeamSize.HasValue ? " of " + reading.TeamSize.Value : ""));
                Placement = reading.Placement;
                TeamSize = reading.TeamSize;
            }
        }

        /// <summary>
        /// The battle rating you are playing at: the top rating printed on your lineup's cards,
        /// or failing that the highest-rated vehicle you have spawned so far.
        /// </summary>
        public double? BattleRating()
        {
            double? best = lineupTopBr;
            foreach (string id in used)
            {
                double? br = BrTable.Lookup(id, Mode);
                if (br.HasValue && (!best.HasValue || br.Value > best.Value)) best = br;
            }
            return best;
        }

        /// <summary>"Lineup: A, B, C" (from the respawn screen) or "Played: A, B" (vehicles spawned so far), or null.</summary>
        public string VehicleText(int budget)
        {
            var ids = new List<string>(lineup);
            foreach (string id in used) if (!ids.Contains(id)) ids.Add(id); // never contradict what was actually driven
            if (ids.Count == 0) return null;
            var names = new List<string>();
            foreach (string id in ids)
            {
                string name = VehicleNames.Display(id);
                if (!names.Contains(name)) names.Add(name);
            }
            return ListText(lineup.Length > 0 ? "Lineup: " : "Played: ", names, budget);
        }

        static string NamesOf(string[] ids)
        {
            var names = new List<string>();
            foreach (string id in ids) names.Add(VehicleNames.Display(id));
            return string.Join(", ", names.ToArray());
        }

        // Fits as many names as the space allows and counts the rest: "Lineup: A, B, C +4".
        internal static string ListText(string label, List<string> names, int budget)
        {
            string text = "";
            for (int i = 0; i < names.Count; i++)
            {
                string candidate = text + (i == 0 ? "" : ", ") + names[i];
                string rest = i + 1 < names.Count ? " +" + (names.Count - i - 1) : "";
                if (label.Length + candidate.Length + rest.Length > budget)
                {
                    if (i == 0) return null;
                    return label + text + " +" + (names.Count - i);
                }
                text = candidate;
            }
            return label + text;
        }
    }
}
