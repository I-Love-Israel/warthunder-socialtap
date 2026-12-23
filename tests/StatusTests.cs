using System;
using System.Collections.Generic;
using System.Drawing;
using Windows.Media.Ocr;

namespace WarThunderSocialTap
{
    /// <summary>
    /// Checks for the screen-reading and card logic. The vehicle-card samples below are what Windows
    /// OCR really produced on a 1920x1080 respawn screen (positions in pixels), so the matching is
    /// tested against real misreadings rather than idealised text.
    /// </summary>
    static class StatusTests
    {
        static int passed;
        static readonly DateTime Now = new DateTime(2026, 11, 11, 15, 0, 0);

        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("FAILED: " + message);
            passed++;
            Console.WriteLine("PASS: " + message);
        }

        static ScreenLine At(string text, double x, double y, double w, double h)
        {
            var line = new ScreenLine();
            line.Text = text; line.X = x; line.Y = y; line.W = w; line.H = h;
            return line;
        }

        static List<VehicleEntry> Vehicles()
        {
            return new List<VehicleEntry> {
                VehicleIndex.Build("ussr_t_72b3_2017", "T-72B3A", 12.0), VehicleIndex.Build("ussr_t_80bvm", "T-80BVM", 13.3),
                VehicleIndex.Build("ussr_t_90m_2020", "T-90M", 13.0), VehicleIndex.Build("ussr_2s38", "2S38", 10.7),
                VehicleIndex.Build("su_30sm", "Su-30SM", 14.7, 14.0), VehicleIndex.Build("ussr_t_80u_e1", "T-80U-E1", 12.3),
                VehicleIndex.Build("ussr_pantsyr_sm_sv", "Pantsir SM-SV", 13.3), VehicleIndex.Build("ussr_t_80u", "T-80U", 12.0),
                VehicleIndex.Build("sw_t_80u", "T 80 U", 11.7), VehicleIndex.Build("ussr_pantsyr_s1", "Pantsir-S1", 12.3),
                VehicleIndex.Build("mig_29smt_9_19", "MiG-29SMT (9-19)", 13.7), VehicleIndex.Build("ussr_t_80b", "T-80B", 10.3),
                VehicleIndex.Build("germ_leopard_2a4m_can", "Leopard 2A4M", 12.3), VehicleIndex.Build("germ_leopard_2a4", "Leopard 2A4", 10.7),
                VehicleIndex.Build("germ_flakpz_gepard", "Gepard", 8.7), VehicleIndex.Build("germ_leopard_2pl", "Leopard 2PL", 12.7),
                VehicleIndex.Build("fa_18c_switzerland", "F/A-18C", 12.7, 12.3) };
        }

        // Spawn-cost labels above the cards, as read from the full screenshot.
        static List<ScreenLine> CostLabels()
        {
            var lines = new List<ScreenLine>();
            double[] xs = { 269, 421, 573, 725, 836, 1029, 1184, 1296, 1451, 1633 };
            string[] costs = { "100 sp", "100 sp", "100 sp", "100 sp", "1008 sp", "100 sp", "70 sp", "100 sp", "70 sp", "2500 sp" };
            for (int i = 0; i < xs.Length; i++) lines.Add(At(costs[i], xs[i], 94, 42, 10));
            return lines;
        }

        // The enlarged card strip, including words that arrive twice from overlapping pieces.
        static List<ScreenLine> Strip()
        {
            return new List<ScreenLine> {
                At("T-72B3A", 304, 121, 52, 10), At("T-80BVM", 453, 121, 54, 10), At("T-90M", 621, 121, 39, 10), At("13.0", 622, 145, 26, 10),
                At("T-90M", 621, 121, 39, 10), At("238", 782, 121, 30, 10), At("10.7—", 774, 145, 40, 10), At("13.0", 622, 145, 25, 10),
                At("Su-30SM", 911, 121, 53, 10), At("14.0", 926, 145, 25, 10), At(".", 957, 148, 8, 4), At("T-80U-E1", 1058, 121, 57, 10),
                At("Pantsir", 1184, 121, 42, 10), At("SM-SV", 1231, 121, 38, 10), At("13.3", 1230, 145, 25, 10),
                At("Pantsir", 1184, 121, 42, 10), At("SM-SV", 1231, 121, 38, 10), At("13.3", 1230, 145, 26, 10),
                At("T-80U", 1383, 121, 37, 10), At("12.0", 1382, 145, 25, 10), At("Pantsir-S1", 1510, 121, 61, 10), At("12.3", 1534, 145, 25, 10),
                At("-V-29SMT(9-19)", 1593, 120, 131, 12), At(">", 1736, 117, 13, 14) };
        }

        static string Names(IEnumerable<string> ids, List<VehicleEntry> vehicles)
        {
            var names = new List<string>();
            foreach (string id in ids)
                foreach (VehicleEntry v in vehicles) if (v.Id == id) names.Add(v.Name);
            return string.Join(", ", names.ToArray());
        }

        [STAThread]
        public static int Main()
        {
            try
            {
                var vehicles = Vehicles();
                VehicleNames.Use(new Dictionary<string, string> {
                    { "ussr_t_72b3_2017", "T-72B3A" }, { "ussr_t_80bvm", "T-80BVM" }, { "ussr_t_90m_2020", "T-90M" }, { "ussr_2s38", "␗▄2S38" },
                    { "mig_29smt_9_19", "MiG-29SMT (9-19)" }, { "mig_29smt_9_19_killstreak", "☢MiG-29SMT (9-19)" }, { "dummy_plane", "..." } });
                MapNames.Use(MapNames.Parse(
                    "\"location/avg_abandoned_factory\";\"Abandoned Factory\";\"x\"\n\"location/avg_egypt_sinai\";\"Sinai\";\"x\"\n" +
                    "\"location/avg_syria\";\"Middle East\";\"x\"\n\"location/avg_american_valley\";\"American Desert\";\"x\"\n"));

                // ---- map header ----
                ScreenReading r = ScreenParser.Parse(new List<ScreenLine> { At("Realistic Battles, [Domination] Abandoned factory", 15, 17, 302, 13) }, 1920, 1080, Now, "In battle");
                Check(r.MapName == "Abandoned factory" && r.MissionType == "Domination" && r.Mode == "RB", "Reads map, mission type and mode from the respawn screen header");
                r = ScreenParser.Parse(new List<ScreenLine> { At("Realistic Battles, [Domination] American Desert", 68, 57, 302, 13) }, 1920, 1080, Now, "Loading");
                Check(r.MapName == "American Desert", "Reads the same header on the loading screen");
                r = ScreenParser.Parse(new List<ScreenLine> { At("Realistic Battles, [Domination] Abandoned factory", 793, 54, 335, 15) }, 1920, 1080, Now, "");
                Check(r.MapName == null, "Ignores the header of the results screen (centred, previous battle)");
                r = ScreenParser.Parse(new List<ScreenLine> { At("Arcade Battles, [Conquest #2] Sinai", 15, 17, 250, 13) }, 1920, 1080, Now, "In battle");
                Check(r.Mode == "AB" && r.MapName == "Sinai", "Detects arcade mode from the header");

                // ---- team place (the screen shown as you leave or finish a battle) ----
                r = ScreenParser.Parse(new List<ScreenLine> { At("Mission is in progress", 793, 430, 334, 30), At("My place in the team: 8", 827, 733, 265, 22),
                    At("Mission Score", 1313, 937, 108, 14), At("970", 1371, 880, 45, 20) }, 1920, 1080, Now, "In battle");
                Check(r.Placement == 8, "Reads 'My place in the team' from the end-of-battle screen");
                r = ScreenParser.Parse(new List<ScreenLine> { At("Mission Score", 1313, 937, 108, 14), At("970", 1371, 880, 45, 20), At("Deaths 3", 1137, 937, 55, 14) }, 1920, 1080, Now, "In battle");
                Check(!r.Placement.HasValue, "Never works out a place from score or kills");

                // ---- map names ----
                Check(MapNames.Canonical("Abandoned factory") == "Abandoned Factory", "Uses the game's own spelling of a map name");
                Check(MapNames.Canonical("Abandoned faclory") == "Abandoned Factory", "Forgives one misread letter in a map name");
                Check(MapNames.Canonical("Qwerty Hills") == null, "Does not invent maps the game doesn't have");
                Check(MapNames.Display("avg_egypt_sinai") == "Sinai" && MapNames.Display("Egypt Sinai") == "Sinai", "Translates internal map ids (and old stored names) to in-game names");
                Check(MapNames.Display("avg_syria") == "Middle East", "Internal id 'syria' is shown as the in-game 'Middle East'");
                Check(MapNames.Display("avg_some_new_map") == "Some New Map", "Falls back to a readable name for unknown maps");

                // ---- vehicle cards ----
                List<ScreenLine> labels = CostLabels();
                CardRows rows = ScreenParser.FindCardRows(labels, 1080);
                Check(rows != null && Math.Abs(rows.NameY - 127) < 3 && Math.Abs(rows.BrY - 151) < 3, "Locates the card name and rating rows from the spawn-cost labels");
                double topBr;
                List<string> ids = ScreenParser.ParseCards(Strip(), rows, vehicles, out topBr);
                Check(Names(ids, vehicles) == "T-72B3A, T-80BVM, T-90M, 2S38, Su-30SM, T-80U-E1, Pantsir SM-SV, T-80U, Pantsir-S1",
                    "Reads the full real lineup in slot order: " + Names(ids, vehicles));
                Check(topBr == 14.0, "Top battle rating comes from the cards (14.0)");
                Check(!ids.Contains("mig_29smt_9_19"), "Leaves out the shared 2500 SP nuke aircraft");
                Check(ids.Contains("ussr_t_80u") && !ids.Contains("sw_t_80u"), "Rating on the card tells T-80U (12.0) from the Swedish T 80 U (11.7)");

                // Misreadings seen at native resolution, each rescued by the rating on the card.
                var rough = new List<ScreenLine> { At("TL72B3A", 305, 122, 52, 10), At("12.0—", 319, 146, 39, 10),
                    At("Cepard", 760, 122, 45, 10), At("8.7", 783, 146, 20, 10), At("pard 2A4M", 430, 122, 70, 10), At("12.3 —", 471, 146, 39, 10),
                    At("OF/A-18C", 599, 122, 61, 10), At("12.3", 622, 146, 25, 10) };
                ids = ScreenParser.ParseCards(rough, rows, vehicles, out topBr);
                Check(Names(ids, vehicles) == "T-72B3A, Leopard 2A4M, F/A-18C, Gepard", "Recovers misread names when the rating agrees: " + Names(ids, vehicles));
                var junk = new List<ScreenLine> { At("125 mm gun", 300, 122, 80, 10), At("3BM60", 480, 122, 40, 10), At("Leopard", 640, 122, 48, 10) };
                Check(ScreenParser.ParseCards(junk, rows, vehicles, out topBr).Count == 0, "Never guesses a vehicle from unrelated or partial text");
                Check(ScreenParser.FindCardRows(new List<ScreenLine> { At("100 sp", 269, 94, 42, 10) }, 1080) == null, "A single stray label is not treated as a card strip");
                Check(ScreenParser.ParseBr("13.0—") == 13.0 && ScreenParser.ParseBr("140") == 14.0 && ScreenParser.ParseBr("12.5") == null && ScreenParser.ParseBr("450") == null,
                    "Accepts only real battle ratings");

                // ---- names ----
                Check(VehicleNames.Display("ussr_2s38") == "2S38", "Strips the game's icon glyphs from vehicle names");
                Check(!VehicleNames.IsRealVehicle("dummy_plane") && VehicleNames.IsRealVehicle("ussr_t_80bvm"), "Ignores the placeholder vehicle reported while loading");
                Check(VehicleNames.IsNukeCarrier("MiG-29SMT (9-19)") && !VehicleNames.IsNukeCarrier("T-90M"), "Knows the nuclear-strike aircraft");

                // ---- battle details ----
                var details = new BattleDetails();
                var loading = new ScreenReading { CapturedAt = Now, WindowState = "Loading", MapName = "American Desert", Mode = "RB" };
                details.ObserveScreen(loading, Now);
                details.BeginBattle(Now.AddSeconds(8));
                Check(details.MapName == "American Desert" && details.Mode == "RB", "Map from the loading screen is known the moment the battle starts");
                details.ObserveVehicle("dummy_plane");
                details.ObserveVehicle("ussr_t_80bvm");
                Check(details.VehicleText(200) == "Played: T-80BVM", "Before the lineup is seen, shows the vehicles actually played");
                var respawn = new ScreenReading { CapturedAt = Now.AddSeconds(10), WindowState = "In battle", MapName = "American Desert", Mode = "RB", RespawnScreen = true,
                    Lineup = new[] { "ussr_t_72b3_2017", "ussr_t_80bvm", "ussr_t_90m_2020", "ussr_2s38" }, LineupTopBr = 13.3 };
                details.ObserveScreen(respawn, Now.AddSeconds(11));
                Check(details.VehicleText(200) == "Lineup: T-72B3A, T-80BVM, T-90M, 2S38", "Shows the lineup read from the respawn screen");
                Check(details.BattleRating() == 13.3, "Battle rating is the top rating of the lineup");
                var partial = new ScreenReading { CapturedAt = Now.AddSeconds(14), WindowState = "In battle", RespawnScreen = true, Lineup = new[] { "ussr_t_80bvm", "ussr_2s38" }, LineupTopBr = 13.3 };
                details.ObserveScreen(partial, Now.AddSeconds(15));
                Check(details.VehicleText(200) == "Lineup: T-72B3A, T-80BVM, T-90M, 2S38", "A reading with cards hidden behind a tooltip does not shrink the lineup");
                details.ObserveVehicle("mig_29smt_9_19");
                Check(details.VehicleText(200) == "Lineup: T-72B3A, T-80BVM, T-90M, 2S38, MiG-29SMT (9-19)", "A vehicle you actually spawn is always included");
                Check(details.VehicleText(30) == "Lineup: T-72B3A, T-80BVM +3", "Long lineups are shortened with a count: " + details.VehicleText(30));
                details.ObserveScreen(new ScreenReading { CapturedAt = Now.AddSeconds(20), WindowState = "In battle", Placement = 4, TeamSize = 16 }, Now.AddSeconds(21));
                Check(details.Placement == 4, "Keeps the team place seen on the scoreboard");
                details.EndBattle();
                var results = new ScreenReading { CapturedAt = Now.AddSeconds(30), WindowState = "", MapName = "Sinai", Mode = "RB" };
                details.ObserveScreen(results, Now.AddSeconds(31));
                details.BeginBattle(Now.AddSeconds(40));
                Check(details.MapName == null && details.Placement == null && details.VehicleText(200) == null, "Nothing from the previous battle leaks into the next one");
                details.ObserveScreen(new ScreenReading { CapturedAt = Now.AddSeconds(45), WindowState = "In battle", MapName = "Qwerty Hills" }, Now.AddSeconds(46));
                Check(details.MapName == null, "An unknown map name is not trusted after a single reading");
                details.ObserveScreen(new ScreenReading { CapturedAt = Now.AddSeconds(47), WindowState = "In battle", MapName = "Qwerty Hills" }, Now.AddSeconds(48));
                Check(details.MapName == "Qwerty Hills", "...but is accepted once read the same way twice (new maps still work)");

                Check(Tracker.FormatDuration(TimeSpan.FromSeconds(20)) == "1m" && Tracker.FormatDuration(TimeSpan.FromMinutes(125)) == "2h 05m", "Formats play time");

                // ---- real Windows OCR on a drawn respawn screen ----
                OcrEngine engine = GameScreen.CreateEngine();
                Check(engine != null, "Windows OCR is available");
                using (var bitmap = new Bitmap(1920, 1080))
                using (Graphics g = Graphics.FromImage(bitmap))
                using (var small = new Font("Segoe UI", 10))
                {
                    g.Clear(Color.FromArgb(24, 32, 40));
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                    g.DrawString("Realistic Battles, [Domination] Abandoned factory", small, Brushes.White, 12, 10);
                    string[] names = { "T-72B3A", "T-80BVM", "T-90M", "Pantsir SM-SV" };
                    string[] brs = { "12.0", "13.3", "13.0", "13.3" };
                    for (int i = 0; i < names.Length; i++)
                    {
                        int left = 217 + 152 * i;
                        g.DrawString("100 SP", small, Brushes.LightGray, left + 50, 90);
                        SizeF size = g.MeasureString(names[i], small);
                        g.DrawString(names[i], small, Brushes.White, left + 145 - size.Width, 118);
                        g.DrawString(brs[i], small, Brushes.White, left + 100, 142);
                    }
                    ScreenReading pixels = GameScreen.Recognize(bitmap, Now, "In battle", engine, vehicles);
                    Check(pixels.MapName == "Abandoned factory", "Real OCR reads the map header from pixels");
                    Check(pixels.RespawnScreen && Names(pixels.Lineup, vehicles) == "T-72B3A, T-80BVM, T-90M, Pantsir SM-SV",
                        "Real OCR reads small vehicle-card text from pixels: " + Names(pixels.Lineup, vehicles));
                }
                Console.WriteLine(passed + " checks passed.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
