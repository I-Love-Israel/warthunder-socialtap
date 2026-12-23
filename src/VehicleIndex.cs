using System;
using System.Collections.Generic;

namespace WarThunderSocialTap
{
    class VehicleEntry
    {
        public string Id;
        public string Name;     // as shown in game, without icon glyphs
        public string Compact;  // letters and digits only, with look-alike characters folded
        public double[] Brs;    // every battle rating the vehicle has (arcade / realistic / simulator)
    }

    /// <summary>
    /// Matches vehicle names read off the screen to real vehicles. Text recognition makes small
    /// mistakes ("TL72B3A" for "T-72B3A"), so a loose match is only accepted when the battle rating
    /// printed on the same card agrees with the vehicle's real battle rating.
    /// </summary>
    static class VehicleIndex
    {
        static List<VehicleEntry> entries = new List<VehicleEntry>();
        static int builtFor = -1;
        static readonly object Gate = new object();

        public static List<VehicleEntry> All()
        {
            lock (Gate)
            {
                Dictionary<string, string> names = VehicleNames.All;
                int stamp = names.Count * 31 + BrTable.Count;
                if (stamp == builtFor) return entries;
                var built = new List<VehicleEntry>();
                foreach (KeyValuePair<string, string> pair in names)
                {
                    string name = VehicleNames.Clean(pair.Value);
                    string compact = VehicleNames.Compact(name);
                    if (compact.Length < 2) continue;
                    var e = new VehicleEntry();
                    e.Id = pair.Key;
                    e.Name = name;
                    e.Compact = compact;
                    e.Brs = BrTable.Brs(pair.Key);
                    built.Add(e);
                }
                entries = built;
                builtFor = stamp;
                return entries;
            }
        }

        public static VehicleEntry Build(string id, string name, params double[] brs)
        {
            var e = new VehicleEntry();
            e.Id = id;
            e.Name = name;
            e.Compact = VehicleNames.Compact(name);
            e.Brs = brs;
            return e;
        }

        /// <summary>Best vehicle for a name read from a card, or null when unsure.</summary>
        public static VehicleEntry Match(string readName, double? br, IList<VehicleEntry> all)
        {
            string read = VehicleNames.Compact(readName);
            if (read.Length < 2) return null;
            VehicleEntry best = null;
            int bestScore = int.MaxValue;
            bool ambiguous = false;
            foreach (VehicleEntry e in all)
            {
                bool brAgrees = br.HasValue && HasBr(e, br.Value);
                int score = Score(read, e.Compact, brAgrees);
                if (score < 0) continue;
                score = score * 2 + (brAgrees ? 0 : 1); // between equally good names, the one whose rating agrees wins
                if (score < bestScore) { best = e; bestScore = score; ambiguous = false; }
                else if (score == bestScore && best != null)
                {
                    if (e.Compact != best.Compact) ambiguous = true;
                    else if (Plainer(e, best)) best = e; // same name: prefer the ordinary vehicle over event copies
                }
            }
            return ambiguous ? null : best;
        }

        static bool Plainer(VehicleEntry a, VehicleEntry b)
        {
            if ((a.Brs.Length > 0) != (b.Brs.Length > 0)) return a.Brs.Length > 0;
            return a.Id.Length < b.Id.Length;
        }

        static bool HasBr(VehicleEntry e, double br)
        {
            foreach (double b in e.Brs) if (Math.Abs(b - br) < 0.05) return true;
            return false;
        }

        // Lower is better; -1 = not this vehicle.
        static int Score(string read, string target, bool lenient)
        {
            if (read == target) return 0;
            // An icon in front of the name is often read as one or two stray characters.
            for (int k = 1; k <= 2 && read.Length - k >= 3; k++)
                if (read.Substring(k) == target) return k;
            // A long name with only its first letters garbled: "-V-29SMT(9-19)" for "MiG-29SMT (9-19)".
            int tail = 0;
            while (tail < read.Length && tail < target.Length && read[read.Length - 1 - tail] == target[target.Length - 1 - tail]) tail++;
            if (tail >= 7 && tail * 10 >= target.Length * 7 && read.Length <= target.Length + 2) return 3;
            if (!lenient) return -1;

            int allowed = target.Length >= 8 ? 2 : (target.Length >= 4 ? 1 : 0);
            if (allowed > 0)
            {
                int d = Distance(read, target, allowed);
                if (d <= allowed) return 2 + d * 2;
                for (int k = 1; k <= 3 && read.Length - k >= 3; k++)
                    if (Distance(read.Substring(k), target, 1) <= 1) return 5 + k;
            }
            // The start of the name hidden behind an icon: "pard 2A4M" for "Leopard 2A4M".
            if (read.Length >= 4 && read.Length * 10 >= target.Length * 6 && target.EndsWith(read, StringComparison.Ordinal)) return 7;
            return -1;
        }

        // Edit distance, giving up early once it exceeds max.
        internal static int Distance(string a, string b, int max)
        {
            if (Math.Abs(a.Length - b.Length) > max) return max + 1;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                int rowMin = cur[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + cost);
                    if (cur[j] < rowMin) rowMin = cur[j];
                }
                if (rowMin > max) return max + 1;
                int[] swap = prev; prev = cur; cur = swap;
            }
            return prev[b.Length];
        }
    }
}
