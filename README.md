# War Thunder → SocialTap status

A tiny Windows tray app that shows what you're doing in War Thunder as an activity card on your
[SocialTap](https://www.socialtap.social) profile.

| You are…                | Card title              | Card subtitle                               |
| ----------------------- | ----------------------- | ------------------------------------------- |
| In a battle             | `War Thunder · BR 10.7` | `In battle on Aral Sea · Playing for 1h 05m · Lineup: XM800T, M1128, XM246, M3A3 Bradley, A-10A` |
| In a test drive         | `War Thunder`           | `Test drive · Playing for 1h 05m`           |
| In the hangar / menus   | `War Thunder`           | `Idle · Last battle: #3 on team on Aral Sea · Playing for 1h 05m` |
| Not running War Thunder | *(card is removed)*     |                                             |

- **BR** – the battle rating you are playing at: the top rating printed on your lineup's cards.
  (Until the lineup has been seen, the highest-rated vehicle you have spawned.)
- **Map** – read from the game's own loading / respawn screen ("Realistic Battles, [Domination]
  Aral Sea"), so it is right from the first seconds of a battle and uses the in-game name.
  If that screen was never seen (app started mid-battle, game not in front), the app falls back to
  recognising the minimap of maps it has seen before.
- **Lineup** – the vehicles on the respawn screen's card strip, in crew-slot order. Each name is
  checked against the battle rating printed on its card, so a misread letter can't turn it into a
  different vehicle. The 2500 SP nuclear-strike aircraft the game lends everyone is left out.
  Before the respawn screen has been seen, the card shows `Played:` with the vehicles you spawned.
- **Playing for** – how long you have been playing: in a battle, or using the game window. It
  keeps counting through the hangar and queue, and starts over after 20 minutes away from the game.
  A game left open in the background doesn't count.
- **Team place** – when you leave or finish a battle the game shows "My place in the team: N".
  The app reads that and the idle card shows `Idle · Last battle: #3 on team on Aral Sea` for the
  next ten minutes. There is no live place *during* a battle yet: the game's local web page has no
  scoreboard, and reading the Tab scoreboard off the screen is not implemented.

Screen reading (map, lineup, team place) works while the English-language game window is in
front. It uses Windows' built-in, offline text recognition every two seconds on a picture of the
game window that stays in memory and is thrown away – nothing is saved or uploaded except the few
words that go on your card. If Windows has no OCR language installed, BR and play time still work.
Long lineups are shortened with a `+N` count to fit SocialTap's 256-character subtitle.

On a Mac? See [mac/](mac/README.md).

## Is this safe with BattlEye / Easy Anti-Cheat?

The Windows app reads four things, all from the outside:

1. `http://127.0.0.1:8111` – War Thunder's own built-in local web page (the official
   "browser map"), using ordinary HTTP requests like a web browser would.
2. The header of replay files the game has already saved to disk.
3. A plain screenshot of the game window (the same kind any screenshot or streaming tool takes),
   read with offline Windows OCR.
4. The game window's title and whether it is in front, the way the taskbar sees it.

It never reads game memory, injects into the game, sends game input, or changes game files.
No promise can be made on Gaijin's behalf. Set `ReadGameScreen` to `false` in `src/Config.cs`
and rebuild to use only the local web interface and saved replays.

## Install

For the Windows release executable, complete step 1, then save only the public OAuth client ID in `client-id.txt` next to the executable. Launch it and continue at step 4. The Windows and Mac apps include your computer name when requesting consent, so you can identify each device under Authorized apps.

Requires Windows 10/11. Nothing else to install – it compiles with the C# compiler built into Windows.

1. Create an OAuth client on SocialTap with:
   - scope: `integration.status`
   - callback / redirect URL: `http://127.0.0.1:8765/callback`
2. Copy `src/Secrets.cs.example` to `src/Secrets.cs` and put the client ID in it.
3. Right-click `install.ps1` → **Run with PowerShell**
   (or run `powershell -ExecutionPolicy Bypass -File install.ps1`).
4. Right-click the War Thunder icon in the system tray → **Connect to SocialTap...** and approve
   access in the browser tab that opens.

The install step builds the app, puts it in `%LOCALAPPDATA%\Programs\WarThunderSocialTap`, registers
it to start with Windows, and launches it. Hover over the tray icon for the current status;
right-click for the log or to exit.

You only connect once: the login is saved (encrypted for your Windows account) and renewed
automatically. Until you connect, the app only writes what it *would* publish to its log.

Run `install.ps1` again after changing any setting. Run `uninstall.ps1` to remove everything.

Prefer not to use the login? Paste an access token with the `integration.status` scope into
`Secrets.cs` instead.

## Settings

Edit `src/Config.cs`, then re-run `install.ps1`:

| Setting                  | Default   | Meaning                                                        |
| ------------------------ | --------- | -------------------------------------------------------------- |
| `BrMode`                 | `RB`      | Rating to show until the game mode is read from the screen: `AB`, `RB` or `SB` |
| `Visibility`             | `friends` | `friends` or `all` (any signed-in SocialTap user)              |
| `ShowIdleWhenGameClosed` | `false`   | `true` keeps an "Idle" card up even when the game is closed    |
| `SessionGapMinutes`      | `20`      | Time away from the game after which "Playing for" starts over  |
| `BackgroundPhoto`        | Steam art | Public HTTPS image shown behind the card                       |
| `ReadGameScreen`         | `true`    | Offline reading of map, lineup and team place from the game window (Windows) |
| `ScreenReadSeconds`      | `2`       | Interval between game-screen reads (Windows)                    |
| `LastResultMinutes`      | `10`      | How long "Last battle: #3 on team" stays on the idle card       |

## How it's organised

```
src/
  Program.cs       tray icon, menu, background loop
  Tracker.cs       battle/idle state and when to publish
  Telemetry.cs     reads the game's local web page
  GameWindow.cs    window title / in-front / last-input checks (play time, battle vs test drive)
  GameScreen.cs    screenshot of the game window + offline Windows OCR
  ScreenParser.cs  finds the map header and the vehicle cards in the recognised text
  VehicleIndex.cs  matches card text to real vehicles, checked against the card's rating
  Scoreboard.cs    team place from the in-battle scoreboard (not implemented yet)
  BattleDetails.cs what is known about the current battle: map, lineup, place, vehicles played
  VehicleNames.cs  public vehicle-name lookup, cached weekly
  MapNames.cs      internal map ids → in-game map names, cached weekly
  BrTable.cs       vehicle → battle rating lookup (public datamine, cached weekly)
  MapLearner.cs    minimap fingerprinting + map ids from replays (fallback for the map)
  SocialTap.cs     SocialTap integration-status API
  OAuth.cs         "Connect to SocialTap" login (authorization code + PKCE)
  Util.cs          paths, logging, HTTP
  Config.cs        settings
  Secrets.cs.example   template for your token (Secrets.cs itself is git-ignored)
build.ps1 / install.ps1 / uninstall.ps1
```

App data (log, saved login, caches, learned maps) lives in `%LOCALAPPDATA%\WarThunderSocialTap`.

> **If you install from inside an AI coding assistant or another Microsoft Store app:** those run
> programs in a private copy of AppData and the registry, so a normal "start with Windows" entry
> written from there silently never reaches Windows. `install.ps1` handles this: it writes and
> verifies the startup entry through WMI, launches the app through Explorer so it runs as an
> ordinary program, and the app adopts any login / learned maps left in such a private copy.

## Verification

Run `powershell -ExecutionPolicy Bypass -File tests/run.ps1` for the map-header, vehicle-card,
battle-state, card-length and real Windows OCR checks. The vehicle-card samples are what Windows OCR
really produced on a 1920×1080 respawn screen. The tests use a drawn test image and example
credentials; they do not capture the desktop or publish a status card.

Vehicle ratings come from the community [War Thunder Datamine](https://github.com/gszabi99/War-Thunder-Datamine).
This project is not affiliated with Gaijin Entertainment or SocialTap.
