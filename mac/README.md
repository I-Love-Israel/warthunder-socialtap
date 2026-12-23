# macOS version

The same card as the Windows app, as a background app that starts when you log in. It has no menu
bar icon; it just runs quietly.

| You are…                | Card title              | Card subtitle                               |
| ----------------------- | ----------------------- | ------------------------------------------- |
| In a battle             | `War Thunder · BR 10.7` | `In battle on Aral Sea · Playing for 1h 05m · #9 on team · Lineup: XM800T, M1128, XM246` |
| In a test drive         | `War Thunder`           | `Test drive · Playing for 1h 05m`           |
| In the hangar / menus   | `War Thunder`           | `Idle · Last battle: #9 on team on Aral Sea · Playing for 1h 05m` |
| Not running War Thunder | *(card is removed)*     |                                             |

What it reads, all from the outside:

- War Thunder's local web page (`127.0.0.1:8111`) for battle, vehicle and test-drive state.
- A screenshot of the game window while it is in front, read with Apple's built-in, offline text
  recognition. The picture is deleted again straight away; only the few words that go on the card
  are kept. This gives the **map**, the **lineup** (with battle ratings checked against the cards),
  and your **team place** shown on the end-of-battle screen.
- The window title and whether the game is in front, to tell hangar, queue, battle and test drive
  apart, and to count "Playing for" only while you are actually using the game.

It never touches the game process and never sends the game any input.

> This version was written on Windows. The screen-reading logic passes its 40 checks in
> `test_logic.py`, and the Python files compile, but the app and the Swift helper have never run on
> a Mac. If something doesn't work, the log at `~/Library/Application Support/WarThunderSocialTap/app.log`
> says why.

## Install

1. Copy this `mac` folder to your Mac.
2. Copy `config.example.json` to `config.json` and put your SocialTap client ID in it.
   The OAuth client needs the scope `integration.status` and the callback URL
   `http://127.0.0.1:8765/callback`.
3. Open Terminal in the folder and run:

```bash
bash install.sh
```

Needs Python 3.8+ and Apple's developer tools (`xcode-select --install`, which also builds the
screen helper). Your browser opens once so you can approve access on SocialTap. After that the app
runs by itself at every login. `bash uninstall.sh` removes it.

### Screen Recording permission

Reading the map, lineup and team place uses a screenshot of the game window, so macOS asks for
**Screen Recording** permission the first time. Allow it for the helper (`wt-helper`) or for
Terminal/Python, whichever macOS lists, in **System Settings → Privacy & Security → Screen Recording**.
Without it, the app still shows BR, play time and vehicles played, just without the screen data.

To check what the app can see at any time, with War Thunder in front:

```bash
python3 "$HOME/Library/Application Support/WarThunderSocialTap/wt_socialtap.py" --check
```

## Tests

`python3 test_logic.py` runs the screen-reading checks on the same kind of real samples the Windows
version was tuned with.

## Settings

Edit `config.json`, then run `install.sh` again. The main ones:

| Setting                      | Default | Meaning                                                   |
| ---------------------------- | ------- | --------------------------------------------------------- |
| `br_mode`                    | `RB`    | Rating to use until the mode is read from the screen      |
| `read_game_screen`           | `true`  | Read map, lineup and team place from the game window      |
| `screen_read_seconds`        | `3`     | How often the game window is read while it is in front    |
| `last_result_minutes`        | `10`    | How long "Last battle: #3 on team" stays on the idle card |
| `show_idle_when_game_closed` | `false` | Keep an "Idle" card up when the game is closed            |
| `game_dir`                   | empty   | War Thunder folder, only needed if replays are not found  |

## Files

- `wt_socialtap.py` – the app: game state, play time, publishing, the one-time login
- `wt_logic.py` – reading the screen text: map, lineup, team place (no network, no screen access)
- `wt_helper.swift` – the small native helper: finds the game window and reads its text
- `test_logic.py` – checks for `wt_logic.py`
- `install.sh` / `uninstall.sh` – install and remove the login-time app
