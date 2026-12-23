namespace WarThunderSocialTap
{
    /// <summary>Everything you might want to tweak lives here. Rebuild with install.ps1 after editing.</summary>
    static class Config
    {
        // War Thunder's built-in local web interface (the official "browser map").
        // Vehicle telemetry uses plain HTTP GETs. Optional offline OCR reads the visible game window.
        public const string TelemetryUrl = "http://127.0.0.1:8111";

        public const string SocialTapBase = "https://www.socialtap.social";

        // Picture shown behind the card. Must be a public HTTPS image URL.
        public const string BackgroundPhoto = "https://cdn.cloudflare.steamstatic.com/steam/apps/236390/header.jpg";

        // "friends" or "all" (all = any signed-in SocialTap user).
        public const string Visibility = "friends";

        // Which battle rating to show: "AB" (arcade), "RB" (realistic) or "SB" (simulator).
        // Only used until the game mode has been read from the screen, which normally happens
        // at the start of every battle.
        public const string BrMode = "RB";

        // true  = show an "Idle" card even when War Thunder is closed.
        // false = remove the card when War Thunder is closed (it only says "Idle" in the hangar).
        public static readonly bool ShowIdleWhenGameClosed = false;

        // "Playing for" counts from when you started playing (in a battle, or using the game window)
        // and starts over after you have been away from the game for this long.
        public const int SessionGapMinutes = 20;

        public const int PollSeconds = 5;            // how often the local game page is read
        public const int BattleRefreshSeconds = 60;  // card refresh while in battle
        public const int IdleRefreshSeconds = 300;   // card refresh while idle (cards expire after 15 min)

        // Read the map, lineup and team place off the game window while it is in front (offline
        // Windows text recognition; pictures stay in memory on this PC and are thrown away).
        public static readonly bool ReadGameScreen = true;
        public const int ScreenReadSeconds = 2;
        public const int LastResultMinutes = 10;     // how long "Last battle: #3 on team" stays on the idle card
        public const string VehicleNamesUrl = "https://raw.githubusercontent.com/gszabi99/War-Thunder-Datamine/master/lang.vromfs.bin_u/lang/units.csv";

        // In-game map names ("avg_egypt_sinai" -> "Sinai") from the same public datamine.
        public const string MapNamesUrl = "https://raw.githubusercontent.com/gszabi99/War-Thunder-Datamine/master/lang.vromfs.bin_u/lang/missions_locations.csv";

        // Vehicle battle ratings come from the public War Thunder datamine and are cached for a week.
        public const string BrDataUrl = "https://raw.githubusercontent.com/gszabi99/War-Thunder-Datamine/master/char.vromfs.bin_u/config/wpcost.blkx";
        public const int BrCacheDays = 7;
    }
}
