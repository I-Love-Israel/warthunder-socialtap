using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace WarThunderSocialTap
{
    /// <summary>Turns game telemetry into the card text and decides when to publish it.</summary>
    class Tracker
    {
        class PendingMap
        {
            public string Hash;
            public DateTime Start;
            public DateTime End;
        }

        const string Dot = " · ";

        // battle state
        bool inBattle;
        bool testDrive;
        int missedTicks;
        DateTime battleStart;
        string mapHash;
        string mapFromFingerprint;
        bool fingerprintTaught;
        DateTime lastMapTry = DateTime.MinValue;
        readonly List<PendingMap> pending = new List<PendingMap>();
        readonly BattleDetails details = new BattleDetails();
        string lastResult;
        DateTime lastResultAt = DateTime.MinValue;

        // play session: how long you have actually been playing, battles and hangar time included
        DateTime sessionStart = DateTime.MinValue;
        DateTime lastActive = DateTime.MinValue;
        DateTime sessionSavedAt = DateTime.MinValue;

        // publish state
        string lastSentKey;
        DateTime lastSentAt = DateTime.MinValue;
        DateTime nextAllowed = DateTime.MinValue;
        bool cardActive;
        string publishNote;

        public string Status = "Starting";

        /// <summary>Set after a new login so the card is sent again straight away.</summary>
        public volatile bool ForceRepublish;

        public Tracker()
        {
            LoadSession();
        }

        /// <summary>Runs one cycle. Returns how many seconds to wait before the next one.</summary>
        public int Tick()
        {
            TelemetrySnapshot snap = Telemetry.Read();
            DateTime now = DateTime.Now;
            string windowState = snap.Reachable ? GameWindow.State() : null;

            // What the screen showed since the last cycle belongs to the battle that was running
            // then - in particular "My place in the team", which appears as you leave a battle.
            ScreenReading[] readings = GameScreen.TakeReadings();
            bool wasInBattle = inBattle;
            if (wasInBattle) foreach (ScreenReading reading in readings) details.ObserveScreen(reading, now);

            // The window title says when the game is back in the hangar or queueing, even if the
            // local page still shows the last mission for a moment.
            bool backInHangar = windowState == "" || windowState == "Waiting for game";
            if (snap.Reachable && snap.InBattle && !backInHangar)
            {
                missedTicks = 0;
                if (!inBattle) StartBattle(now);
                // The window title also tells a real battle from a test drive.
                if (windowState != null) testDrive = windowState.IndexOf("Test", StringComparison.OrdinalIgnoreCase) >= 0;
                IdentifyMap(now);
            }
            else if (inBattle)
            {
                // Telemetry blinks off for a moment between respawns; wait a few cycles before calling
                // it over - unless the game itself says the battle is done.
                missedTicks++;
                if (!snap.Reachable || backInHangar || missedTicks >= 3) EndBattle(now);
            }

            LearnPendingMaps(now);
            if (!wasInBattle) foreach (ScreenReading reading in readings) details.ObserveScreen(reading, now);
            if (inBattle && snap.InBattle) details.ObserveVehicle(snap.VehicleId);
            TeachFingerprint();
            TrackSession(now, snap.Reachable);

            string title = null, subtitle = null, state;
            string playing = SessionLive(now) ? "Playing for " + FormatDuration(now - sessionStart) : null;
            if (!snap.Reachable)
            {
                state = "War Thunder not running";
                if (Config.ShowIdleWhenGameClosed) { title = "War Thunder"; subtitle = "Idle"; }
            }
            else if (inBattle && testDrive)
            {
                title = "War Thunder";
                subtitle = Join("Test drive", playing);
                state = "Test drive";
            }
            else if (inBattle)
            {
                double? br = details.BattleRating();
                string brText = br.HasValue ? "BR " + br.Value.ToString("0.0", CultureInfo.InvariantCulture) : null;
                string map = details.MapName ?? MapNames.Display(mapFromFingerprint);
                title = Join("War Thunder", brText);
                subtitle = "In battle" + (map != null ? " on " + map : "");
                if (details.Placement.HasValue) subtitle = Join(subtitle, "#" + details.Placement.Value + " on team");
                subtitle = Join(subtitle, playing);
                subtitle = Join(subtitle, details.VehicleText(256 - subtitle.Length - Dot.Length));
                state = "In battle" + (brText != null ? ", " + brText : "") + (map != null ? ", " + map : "") +
                        (details.Placement.HasValue ? ", #" + details.Placement.Value : "");
            }
            else
            {
                title = "War Thunder";
                subtitle = "Idle";
                if (lastResult != null && (now - lastResultAt).TotalMinutes <= Config.LastResultMinutes) subtitle = Join(subtitle, lastResult);
                subtitle = Join(subtitle, playing);
                state = "Idle";
            }

            Publish(now, title, subtitle);
            Status = publishNote == null ? state : state + " (" + publishNote + ")";
            return snap.Reachable ? Config.PollSeconds : Config.PollSeconds * 3;
        }

        static string Join(string a, string b)
        {
            return string.IsNullOrEmpty(b) ? a : a + Dot + b;
        }

        /// <summary>Removes the card when the app is closed.</summary>
        public void Shutdown()
        {
            SaveSession(DateTime.Now, true);
            if (cardActive) SocialTap.Delete();
            cardActive = false;
        }

        void StartBattle(DateTime now)
        {
            inBattle = true;
            testDrive = false;
            details.BeginBattle(now);
            battleStart = now;
            mapHash = null;
            mapFromFingerprint = null;
            fingerprintTaught = false;
            lastMapTry = DateTime.MinValue;
            Log.Write("Battle started");
        }

        void EndBattle(DateTime now)
        {
            string map = details.MapName ?? MapNames.Display(mapFromFingerprint);
            if (details.Placement.HasValue && !testDrive)
            {
                // The final scoreboard usually appears just as the battle ends, so keep the result
                // on the idle card for a little while.
                lastResult = "Last battle: #" + details.Placement.Value + " on team" + (map != null ? " on " + map : "");
                lastResultAt = now;
            }
            if (mapHash != null && mapFromFingerprint == null && details.MapName == null && !testDrive)
            {
                var p = new PendingMap();
                p.Hash = mapHash;
                p.Start = battleStart;
                p.End = now;
                pending.Add(p);
            }
            inBattle = false;
            details.EndBattle();
            missedTicks = 0;
            Log.Write((testDrive ? "Test drive ended" : "Battle ended") + (map != null ? " (" + map + ")" : ""));
            testDrive = false;
        }

        // ---- play session ------------------------------------------------------------------

        // "Playing" means being in a battle, or having the game in front and touching the keyboard
        // or mouse. A game left open in the background, or left alone for a while, doesn't count.
        void TrackSession(DateTime now, bool gameRunning)
        {
            bool active = inBattle || (gameRunning && GameWindow.IsForeground() && GameWindow.SecondsSinceInput() < 300);
            if (!active) return;
            if (!SessionLive(now)) sessionStart = now;
            lastActive = now;
            SaveSession(now, false);
        }

        bool SessionLive(DateTime now)
        {
            return sessionStart != DateTime.MinValue && (now - lastActive).TotalMinutes <= Config.SessionGapMinutes;
        }

        // The session survives a restart of this app (for example after reinstalling it).
        void LoadSession()
        {
            try
            {
                string path = Paths.In("session.dat");
                if (!File.Exists(path)) return;
                string[] parts = File.ReadAllText(path).Split('|');
                if (parts.Length != 2) return;
                var start = new DateTime(long.Parse(parts[0], CultureInfo.InvariantCulture));
                var active = new DateTime(long.Parse(parts[1], CultureInfo.InvariantCulture));
                DateTime now = DateTime.Now;
                if (start <= active && active <= now && (now - active).TotalMinutes <= Config.SessionGapMinutes)
                {
                    sessionStart = start;
                    lastActive = active;
                }
            }
            catch { }
        }

        void SaveSession(DateTime now, bool force)
        {
            if (sessionStart == DateTime.MinValue) return;
            if (!force && (now - sessionSavedAt).TotalSeconds < 60) return;
            sessionSavedAt = now;
            try
            {
                File.WriteAllText(Paths.In("session.dat"),
                    sessionStart.Ticks.ToString(CultureInfo.InvariantCulture) + "|" + lastActive.Ticks.ToString(CultureInfo.InvariantCulture));
            }
            catch { }
        }

        // ---- map ---------------------------------------------------------------------------

        // The map name normally comes straight off the loading / respawn screen. The minimap
        // fingerprint is the fallback for when that screen was never seen (app started mid-battle,
        // game not in front): it recognises maps this PC has seen before.
        void IdentifyMap(DateTime now)
        {
            if (mapHash != null) return;
            // Give the mission a moment to finish loading so the minimap belongs to this battle.
            if ((now - battleStart).TotalSeconds < 10) return;
            if ((now - lastMapTry).TotalSeconds < 10) return;
            lastMapTry = now;
            byte[] img = Telemetry.MapImage();
            if (img == null) return;
            mapHash = MapLearner.Fingerprint(img);
            if (mapHash == null) return;
            mapFromFingerprint = MapLearner.Lookup(mapHash);
            if (mapFromFingerprint != null) Log.Write("Map recognised from minimap: " + MapNames.Display(mapFromFingerprint));
        }

        // Once the screen has told us the map, remember its minimap so it is recognised next time
        // even without seeing the screen.
        void TeachFingerprint()
        {
            if (!inBattle || testDrive || fingerprintTaught || mapHash == null || details.MapName == null) return;
            fingerprintTaught = true;
            if (mapFromFingerprint != null && MapNames.Display(mapFromFingerprint) == details.MapName) return;
            MapLearner.Learn(mapHash, details.MapName);
            mapFromFingerprint = details.MapName;
        }

        void LearnPendingMaps(DateTime now)
        {
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                PendingMap p = pending[i];
                string name = MapLearner.FindReplayMap(p.Start, p.End.AddMinutes(3));
                if (name != null)
                {
                    MapLearner.Learn(p.Hash, name);
                    pending.RemoveAt(i);
                }
                else if (now > p.End.AddMinutes(3))
                {
                    pending.RemoveAt(i); // no replay was saved (replays turned off)
                }
            }
        }

        // ---- publishing --------------------------------------------------------------------

        void Publish(DateTime now, string title, string subtitle)
        {
            if (ForceRepublish)
            {
                ForceRepublish = false;
                lastSentKey = null;
                lastSentAt = DateTime.MinValue;
                nextAllowed = DateTime.MinValue;
                publishNote = null;
            }

            if (title == null)
            {
                if (cardActive)
                {
                    SocialTap.Delete();
                    cardActive = false;
                    lastSentKey = null;
                }
                publishNote = SocialTap.DryRun ? "not connected" : null;
                return;
            }

            string key = title + "\n" + subtitle;
            int refreshEvery = inBattle ? Config.BattleRefreshSeconds : Config.IdleRefreshSeconds;
            double sinceLast = (now - lastSentAt).TotalSeconds;
            bool due = key != lastSentKey ? sinceLast >= 15 : sinceLast >= refreshEvery;
            if (!due || now < nextAllowed) return;

            int status = SocialTap.Put(title, subtitle);
            if (status == 200)
            {
                cardActive = true;
                lastSentKey = key;
                lastSentAt = now;
                publishNote = SocialTap.DryRun ? "not connected" : null;
            }
            else if (status == 401 || (status >= 300 && status < 400))
            {
                if (SocialTap.TryRefresh()) { nextAllowed = now; publishNote = "token renewed"; }
                else { nextAllowed = now.AddMinutes(5); publishNote = "token rejected"; }
            }
            else if (status == 403)
            {
                nextAllowed = now.AddMinutes(5);
                publishNote = "token lacks integration.status scope";
            }
            else if (status == 429)
            {
                nextAllowed = now.AddMinutes(2);
                publishNote = "rate limited";
            }
            else
            {
                nextAllowed = now.AddSeconds(30);
                publishNote = status == 0 ? "SocialTap unreachable" : "SocialTap error " + status;
            }
        }

        internal static string FormatDuration(TimeSpan t)
        {
            int minutes = (int)Math.Max(1, Math.Floor(t.TotalMinutes));
            if (minutes < 60) return minutes + "m";
            return (minutes / 60) + "h " + (minutes % 60).ToString("00") + "m";
        }
    }
}
