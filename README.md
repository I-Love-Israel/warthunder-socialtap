# War Thunder → SocialTap status

A tiny Windows tray app that shows what you're doing in War Thunder as an activity card on your
[SocialTap](https://www.socialtap.social) profile.

| You are…                | Card title              | Card subtitle                               |
| ----------------------- | ----------------------- | ------------------------------------------- |
| In a battle             | `War Thunder · BR 9.0`  | `In battle on Normandy · Playing for 1h 05m · Team: #3 (last seen) · Lineup seen: M1A1, M3A3 Bradley · Used: M1A1` |
| In the hangar / menus   | `War Thunder`           | `Idle`                                      |
| Not running War Thunder | *(card is removed)*     |                                             |

- **BR** – the battle rating of the highest-rated vehicle you've used in the current battle.
- **Playing for** – how long your current play session has lasted. Short breaks in the hangar
  (under 20 minutes) don't reset it.
- **Map** – the game doesn't expose the map name while you play, so the app *learns* it: the first
  time you play a map it reads the name from the replay the game saves afterwards, and from then on
  it recognises that map in the first seconds of a battle. (Needs replay auto-save, which is on by default.)
- **Team placement (Windows)** – reads the English scoreboard's "My place in the team" label
  automatically when it is visible. Open the scoreboard normally; there is nothing to type.
  The card labels this **last seen**, hides it after 90 seconds, and clears it between battles.
  War Thunder's local web interface does not provide live scoreboard ranks, so the app cannot
  update placement while the scoreboard is hidden and never estimates it from kills or score.
- **Lineup seen (Windows)** – automatically recognises vehicle names on visible hangar or spawn
  cards. It shows the vehicles it could read, so obscured or unreadable cards may be missing.
  It discards a previous lineup if you spawn a vehicle that isn't in it, and expires it after
  30 minutes without a new reading. Names use the public vehicle-name datamine, cached weekly.
- **Used (Windows)** – automatically lists distinct vehicles you've driven or flown in the current
  battle, using the game's local telemetry. It starts fresh for each battle.

Screen reading works only while the English-language game window is visible and in the foreground.
It uses Windows' built-in, offline text recognition every two seconds; images are kept in memory
and are never saved or uploaded. Only recognised placement and vehicle names go to your status card.
An installed Windows OCR language is required; if unavailable, telemetry and used vehicles still work.
Long lineups are shortened with a `+N` count to fit SocialTap's 256-character subtitle.

On a Mac? See [mac/](mac/README.md).

## Is this safe with BattlEye / Easy Anti-Cheat?

The Windows app reads three sources:

1. Reads `http://127.0.0.1:8111` – War Thunder's own built-in local web page (the official
   "browser map"), using ordinary HTTP requests like a web browser would.
2. Reads the header of replay files the game has already saved to disk.
3. Uses offline Windows OCR to read the visible game window's scoreboard and vehicle cards.

It never reads game memory, injects into the game, sends game input, or changes game files.
No promise can be made on Gaijin's behalf. Set `ReadGameScreen` to `false` in `src/Config.cs`
and rebuild to use only the local web interface and saved replays.

## Install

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
| `BrMode`                 | `RB`      | Which rating to show: `AB`, `RB` or `SB`                       |
| `Visibility`             | `friends` | `friends` or `all` (any signed-in SocialTap user)              |
| `ShowIdleWhenGameClosed` | `false`   | `true` keeps an "Idle" card up even when the game is closed    |
| `SessionGapMinutes`      | `20`      | Hangar time after which "Playing for" starts over              |
| `BackgroundPhoto`        | Steam art | Public HTTPS image shown behind the card                       |
| `ReadGameScreen`         | `true`    | Offline automatic reading of the visible scoreboard and lineup (Windows) |
| `ScreenReadSeconds`      | `2`       | Interval between game-screen reads (Windows)                    |
| `PlacementMaxAgeSeconds` | `90`      | How long to keep the last observed team rank (Windows)          |

## How it's organised

```
src/
  Program.cs       tray icon, menu, background loop
  Tracker.cs       battle/idle state and when to publish
  Telemetry.cs     reads the game's local web page
  GameScreen.cs    offline Windows OCR of the foreground game window
  ScreenParser.cs recognises placement labels and vehicle-card names
  BattleDetails.cs battle placement, observed lineup, and vehicles used
  VehicleNames.cs public vehicle-name lookup, cached weekly
  BrTable.cs       vehicle → battle rating lookup (public datamine, cached weekly)
  MapLearner.cs    minimap fingerprinting + map names from replays
  SocialTap.cs     SocialTap integration-status API
  OAuth.cs         "Connect to SocialTap" login (authorization code + PKCE)
  Util.cs          paths, logging, HTTP
  Config.cs        settings
  Secrets.cs.example   template for your token (Secrets.cs itself is git-ignored)
build.ps1 / install.ps1 / uninstall.ps1
```

App data (log, BR cache, learned maps) lives in `%LOCALAPPDATA%\WarThunderSocialTap`.

## Verification

Run `powershell -ExecutionPolicy Bypass -File tests/run.ps1` for parser, battle-state, card-length,
and real Windows OCR checks. These use generated test images and example credentials, and do not
capture the desktop or publish a status card.

Vehicle ratings come from the community [War Thunder Datamine](https://github.com/gszabi99/War-Thunder-Datamine).
This project is not affiliated with Gaijin Entertainment or SocialTap.
