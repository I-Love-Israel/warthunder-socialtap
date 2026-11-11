using System;
using System.Collections.Generic;
using System.Drawing;
using Windows.Media.Ocr;

namespace WarThunderSocialTap
{
    static class StatusTests
    {
        static int passed;
        static readonly DateTime Now = new DateTime(2026, 11, 10, 20, 0, 0);
        static Dictionary<string, string> Names()
        {
            return new Dictionary<string, string> { { "us_m1a1", "M1A1" }, { "us_m1a1_aim", "M1A1 AIM" },
                { "germ_leopard_2a7v", "Leopard 2A7V" }, { "germ_embt", "EMBT" }, { "sw_cv90105", "CV 90105" } };
        }
        static ScreenLine Line(string text, double y) { return new ScreenLine { Text = text, Y = y }; }
        static ScreenReading Parse(params ScreenLine[] lines) { return ScreenParser.Parse(lines, Now, Names()); }
        static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            passed++;
            Console.WriteLine("PASS: " + message);
        }

        [STAThread]
        public static int Main()
        {
            try
            {
                Check(Parse(Line("My place in the team: 3", .9)).Placement == 3, "Reads actual team placement");
                Check(Parse(Line("My place in the team:", .9), Line("12", .92)).Placement == 12, "Reads wrapped placement label");
                Check(!Parse(Line("Score: 2340", .7), Line("Team kills: 9", .8)).Placement.HasValue, "Never invents rank from score or kills");
                Check(!Parse(Line("My place in the team: 123", .9)).Placement.HasValue, "Rejects invalid placement");
                var lineup = Parse(Line("Spawn points: 450", .02), Line("M1A1 AIM", .12), Line("Leopard 2A7V", .12));
                Check(lineup.Lineup.Length == 2 && lineup.Lineup[0] == "M1A1 AIM", "Reads spawn lineup without confusing similar models");
                Check(Parse(Line("To Battle!", .1), Line("EMBT", .85), Line("EMBT", .88)).Lineup.Length == 1, "Deduplicates hangar vehicle cards");
                Check(Parse(Line("Leopard 2A7V destroyed M1A1", .8)).Lineup.Length == 0, "Ignores vehicle names in battle feed");
                Check(Parse(Line("To Battle!", .1), Line("My place in the team: 2", .9), Line("M1A1 AIM", .15)).Lineup.Length == 0, "Never uses scoreboard opponents as lineup");
                Check(Parse(Line("To Battle!", .1), Line("EMBT", .55)).Lineup.Length == 0, "Ignores names outside vehicle card bands");

                var details = new BattleDetails();
                details.BeginBattle(Now.AddSeconds(-5));
                details.ObserveScreen(new ScreenReading { CapturedAt = Now, Placement = 3, Lineup = new [] { "M1A1", "Leopard 2A7V" } }, Now, true);
                details.ObserveVehicle("us_m1a1");
                details.ObserveVehicle("us_m1a1");
                string card = details.Subtitle("In battle · Playing for 2m", Now, true);
                Check(card.Contains("Team: #3 (last seen)") && card.Contains("Used: M1A1"), "Combines automatic placement and deduplicated used vehicles");
                Check(!details.Subtitle("In battle", Now.AddSeconds(91), true).Contains("Team:"), "Hides expired placement");
                details.BeginBattle(Now.AddSeconds(1));
                details.ObserveScreen(new ScreenReading { CapturedAt = Now, Placement = 3 }, Now.AddSeconds(2), true);
                Check(!details.Subtitle("In battle", Now.AddSeconds(2), true).Contains("Team:"), "Old battle placement cannot leak into next battle");
                Check(!details.Subtitle("In battle", Now.AddSeconds(2), true).Contains("Used:"), "Resets used vehicles between battles");
                details.ObserveVehicle("germ_embt");
                Check(!details.Subtitle("In battle", Now.AddSeconds(2), true).Contains("Lineup seen:"), "Discards an incompatible previous lineup");
                var many = new string[10];
                for (int i = 0; i < many.Length; i++) many[i] = new string('X', 120) + i;
                details.ObserveScreen(new ScreenReading { CapturedAt = Now.AddSeconds(3), Placement = 12, Lineup = many }, Now.AddSeconds(3), true);
                card = details.Subtitle(new string('M', 300), Now.AddSeconds(3), true);
                Check(card.Length <= 256 && card.Contains("Team: #12") && card.Contains("Lineup seen:") && card.Contains("Used:"), "Fits long lists within SocialTap's 256 character limit");
                details.EndBattle();
                card = details.Subtitle("Idle", Now.AddSeconds(4), false);
                Check(!card.Contains("Team:") && !card.Contains("Used:"), "Hangar never shows stale battle placement or used vehicles");

                var names = VehicleNames.Parse("\"us_test_shop\";\"Tank \"\"Special\"\"\";\"Other language\"\n\"us_test_0\";\"Long name\"\n");
                Check(names.Count == 1 && names["us_test"] == "Tank \"Special\"", "Parses real datamine CSV quoting and short-name keys");

                // Exercise Windows' real OCR engine with pixels, not just pre-written OCR output.
                OcrEngine engine = OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
                Check(engine != null, "Windows English OCR is available");
                using (var bitmap = new Bitmap(1400, 900))
                using (Graphics graphics = Graphics.FromImage(bitmap))
                using (var font = new Font("Segoe UI", 28))
                {
                    graphics.Clear(Color.Black);
                    graphics.DrawString("My place in the team: 7", font, Brushes.White, 80, 750);
                    ScreenReading pixels = GameScreen.Recognize(bitmap, Now, engine, Names());
                    Check(pixels.Placement == 7, "Real Windows OCR reads team rank from image pixels");
                    graphics.Clear(Color.Black);
                    graphics.DrawString("Spawn points: 450", font, Brushes.White, 80, 15);
                    graphics.DrawString("Leopard 2A7V", font, Brushes.White, 80, 100);
                    graphics.DrawString("M1A1 AIM", font, Brushes.White, 500, 100);
                    pixels = GameScreen.Recognize(bitmap, Now, engine, Names());
                    if (pixels.Lineup.Length != 2)
                        foreach (var line in GameScreen.RecognizeLines(bitmap, engine)) Console.WriteLine("Synthetic OCR: " + line.Text);
                    Check(pixels.Lineup.Length == 2, "Real Windows OCR reads lineup cards from image pixels");
                }
                Console.WriteLine(passed + " checks passed.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
