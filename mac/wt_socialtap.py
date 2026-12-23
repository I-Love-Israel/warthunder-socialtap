#!/usr/bin/env python3
"""War Thunder -> SocialTap status, macOS version.

Runs in the background (as a login item installed by install.sh) and shows what you are doing in
War Thunder as an activity card on your SocialTap profile. Uses only the Python standard library,
plus a small native helper (wt_helper.swift) for reading the game window.

It only looks at the game from the outside: War Thunder's own local web page
(http://127.0.0.1:8111), replay files the game has already saved, and an ordinary screenshot of
the game window. It never touches the game process and never sends it any input.

    python3 wt_socialtap.py --connect   # one-time SocialTap login in your browser
    python3 wt_socialtap.py --check     # print what the app can currently see (for troubleshooting)
    python3 wt_socialtap.py             # run (install.sh sets this up to start at login)
"""
import base64
import collections
import hashlib
import json
import os
import re
import secrets
import signal
import socket
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import webbrowser
from pathlib import Path


def oauth_device_name():
    try:
        host = re.sub(r"\.local$", "", socket.gethostname())
    except OSError:
        host = ""
    label = re.sub(r"[^A-Za-z0-9._()-]+", " ", host).strip()[:64].rstrip()
    return label if re.search(r"[A-Za-z0-9]", label) else "Mac"

import subprocess


HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))

from wt_logic import (BattleDetails, Line, Tables, find_card_rows, format_duration,  # noqa: E402
                      parse_cards, parse_map_names, parse_screen, parse_vehicle_names,
                      window_state_from_title)

DATA = Path.home() / "Library" / "Application Support" / "WarThunderSocialTap"

DEFAULTS = {
    "client_id": "",                      # your SocialTap OAuth client ID
    "access_token": "",                   # optional: paste a token instead of using --connect
    "br_mode": "RB",                      # AB, RB or SB - only used until the mode is read from the screen
    "visibility": "friends",              # friends or all
    "show_idle_when_game_closed": False,  # True keeps an "Idle" card up when the game is closed
    "session_gap_minutes": 20,            # time away from the game after which "Playing for" starts over
    "background_photo": "https://cdn.cloudflare.steamstatic.com/steam/apps/236390/header.jpg",
    "game_dir": "",                       # War Thunder folder, only needed if replays aren't found
    "read_game_screen": True,             # read map, lineup and team place off the game window
    "screen_read_seconds": 3,             # how often the game window is read while it is in front
    "last_result_minutes": 10,            # how long "Last battle: #3 on team" stays on the idle card
}

TELEMETRY = os.environ.get("WTST_TELEMETRY_URL", "http://127.0.0.1:8111").rstrip("/")
SOCIALTAP = os.environ.get("WTST_SOCIALTAP_URL", "https://www.socialtap.social").rstrip("/")
REDIRECT_URI = "http://127.0.0.1:8765/callback"
CALLBACK_PORT = 8765
SCOPE = "integration.status"
DATAMINE = "https://raw.githubusercontent.com/gszabi99/War-Thunder-Datamine/master/"
BR_DATA_URL = DATAMINE + "char.vromfs.bin_u/config/wpcost.blkx"
VEHICLE_NAMES_URL = DATAMINE + "lang.vromfs.bin_u/lang/units.csv"
MAP_NAMES_URL = DATAMINE + "lang.vromfs.bin_u/lang/missions_locations.csv"
CACHE_DAYS = 7
POLL_SECONDS = 5
BATTLE_REFRESH_SECONDS = 60
IDLE_REFRESH_SECONDS = 300
USER_AGENT = "WarThunderSocialTap/1.0"
DOT = " · "


# ---------------------------------------------------------------- basics

def load_config():
    cfg = dict(DEFAULTS)
    path = HERE / "config.json"
    if path.exists():
        try:
            cfg.update(json.loads(path.read_text(encoding="utf-8")))
        except Exception as e:  # noqa: BLE001
            log("config.json could not be read: %s" % e)
    return cfg


def log(msg):
    try:
        DATA.mkdir(parents=True, exist_ok=True)
        path = DATA / "app.log"
        if path.exists() and path.stat().st_size > 1000000:
            path.replace(DATA / "app.log.old")
        with open(path, "a", encoding="utf-8") as f:
            f.write(time.strftime("%Y-%m-%d %H:%M:%S") + "  " + msg + "\n")
    except Exception:  # noqa: BLE001
        pass
    if sys.stdout and sys.stdout.isatty():
        print(msg)


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    """A bounce to a login page must not look like success."""

    def redirect_request(self, *args, **kwargs):
        return None


_local = urllib.request.build_opener(urllib.request.ProxyHandler({}), _NoRedirect)
_remote = urllib.request.build_opener(_NoRedirect)


def http(method, url, token=None, body=None, ctype=None, timeout=15):
    """Returns (status, body_bytes). Status 0 means the connection failed."""
    req = urllib.request.Request(url, data=body, method=method)
    req.add_header("User-Agent", USER_AGENT)
    if token:
        req.add_header("Authorization", "Bearer " + token)
    if ctype:
        req.add_header("Content-Type", ctype)
    opener = _local if url.startswith(("http://127.0.0.1", "http://localhost")) else _remote
    try:
        with opener.open(req, timeout=timeout) as resp:
            return resp.status, resp.read()
    except urllib.error.HTTPError as e:
        try:
            return e.code, e.read()
        except Exception:  # noqa: BLE001
            return e.code, b""
    except Exception:  # noqa: BLE001
        return 0, b""


# ---------------------------------------------------------------- game telemetry

VALID_TRUE = re.compile(r'"valid"\s*:\s*true')
TYPE_FIELD = re.compile(r'"type"\s*:\s*"([^"]+)"')


def read_telemetry():
    """Returns (game_running, in_battle, vehicle_id)."""
    status, ind = http("GET", TELEMETRY + "/indicators", timeout=2.5)
    if status == 0:
        return False, False, None
    # A mission map only exists inside a battle. (The indicators stay "valid" in the hangar.)
    mstatus, minfo = http("GET", TELEMETRY + "/map_info.json", timeout=2.5)
    in_battle = mstatus == 200 and bool(VALID_TRUE.search(minfo.decode("utf-8", "replace")))
    vehicle = None
    if in_battle and status == 200:
        text = ind.decode("utf-8", "replace")
        if VALID_TRUE.search(text):
            m = TYPE_FIELD.search(text)
            if m:
                vehicle = m.group(1).strip().lower().rsplit("/", 1)[-1] or None
    return True, in_battle, vehicle


def map_fingerprint():
    status, img = http("GET", TELEMETRY + "/map.img", timeout=5)
    if status != 200 or len(img) < 100:
        return None
    return hashlib.sha256(img).hexdigest()


# ---------------------------------------------------------------- datamine tables (cached on disk)

_RANK_KEYS = ('"economicRankArcade"', '"economicRankHistorical"', '"economicRankSimulation"',
              '"economicRankTankHistorical"', '"economicRankTankSimulation"')


class Data:
    """Battle ratings, vehicle names and map names from the public datamine, refreshed weekly."""

    def __init__(self):
        self.tables = Tables()
        self.br_path = DATA / "br-cache2.tsv"
        self.names_path = DATA / "vehicle-names.tsv"
        self.maps_path = DATA / "map-names.tsv"
        self.next_attempt = 0.0
        self.updating = False
        self._load()

    @staticmethod
    def _read_pairs(path):
        pairs = {}
        if path.exists():
            for line in path.read_text(encoding="utf-8").splitlines():
                key, tab, value = line.partition("\t")
                if tab:
                    pairs[key] = value
        return pairs

    def _load(self):
        try:
            ranks = {}
            if self.br_path.exists():
                for line in self.br_path.read_text(encoding="utf-8").splitlines():
                    p = line.split("\t")
                    if len(p) == 6:
                        ranks[p[0]] = tuple(int(x) for x in p[1:])
            self.tables.ranks = ranks
            self.tables.vehicle_names = self._read_pairs(self.names_path)
            self.tables.map_names = self._read_pairs(self.maps_path)
            log("Loaded from cache: %d ratings, %d vehicle names, %d map names"
                % (len(ranks), len(self.tables.vehicle_names), len(self.tables.map_names)))
        except Exception as e:  # noqa: BLE001
            log("Cache unreadable: %s" % e)

    @staticmethod
    def _stale(path, have):
        return not have or not path.exists() or time.time() - path.stat().st_mtime > CACHE_DAYS * 86400

    def ensure_fresh(self):
        now = time.time()
        if now < self.next_attempt or self.updating:
            return
        t = self.tables
        if not (self._stale(self.br_path, t.ranks) or self._stale(self.names_path, t.vehicle_names)
                or self._stale(self.maps_path, t.map_names)):
            self.next_attempt = now + 3600
            return
        self.next_attempt = now + 1800
        self.updating = True
        threading.Thread(target=self._refresh, daemon=True).start()

    def refresh_now(self):
        self.updating = True
        self._refresh()

    def _refresh(self):
        try:
            t = self.tables
            if self._stale(self.maps_path, t.map_names):
                self._fetch_pairs(MAP_NAMES_URL, parse_map_names, self.maps_path, "map_names", 50, "Map names")
            if self._stale(self.names_path, t.vehicle_names):
                self._fetch_pairs(VEHICLE_NAMES_URL, parse_vehicle_names, self.names_path, "vehicle_names", 500,
                                  "Vehicle names")
            if self._stale(self.br_path, t.ranks):
                self._fetch_ranks()
        finally:
            self.updating = False

    def _fetch_pairs(self, url, parser, path, attribute, minimum, label):
        try:
            req = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
            with urllib.request.urlopen(req, timeout=60) as resp:
                parsed = parser(resp.read().decode("utf-8", "replace"))
            if len(parsed) < minimum:
                raise RuntimeError("only %d entries" % len(parsed))
            path.write_text("".join("%s\t%s\n" % kv for kv in parsed.items()), encoding="utf-8")
            setattr(self.tables, attribute, parsed)
            log("%s updated: %d" % (label, len(parsed)))
        except Exception as e:  # noqa: BLE001
            log("%s update failed (will retry later): %s" % (label, e))

    def _fetch_ranks(self):
        try:
            t = {}
            req = urllib.request.Request(BR_DATA_URL, headers={"User-Agent": USER_AGENT})
            with urllib.request.urlopen(req, timeout=60) as resp:
                current, ranks = None, None
                # ~30 MB of pretty-printed JSON: scan line by line, top-level keys are vehicles.
                for raw in resp:
                    line = raw.decode("utf-8", "replace").rstrip("\r\n")
                    trimmed = line.lstrip()
                    indent = len(line) - len(trimmed)
                    if indent == 2 and trimmed.startswith('"') and trimmed.endswith("{"):
                        if current and max(ranks[:3]) >= 0:
                            t[current] = tuple(ranks)
                        current = trimmed[1:trimmed.index('"', 1)].lower()
                        ranks = [-1] * len(_RANK_KEYS)
                    elif indent == 4 and current and trimmed.startswith('"economicRank'):
                        for i, key in enumerate(_RANK_KEYS):
                            if trimmed.startswith(key):
                                try:
                                    ranks[i] = int(trimmed.split(":", 1)[1].strip().rstrip(","))
                                except ValueError:
                                    pass
                if current and max(ranks[:3]) >= 0:
                    t[current] = tuple(ranks)
            if len(t) < 500:
                raise RuntimeError("only %d vehicles parsed, keeping old data" % len(t))
            self.br_path.write_text(
                "".join(k + "".join("\t%d" % r for r in v) + "\n" for k, v in t.items()), encoding="utf-8")
            self.tables.ranks = t
            log("BR table updated: %d vehicles" % len(t))
        except Exception as e:  # noqa: BLE001
            log("BR table update failed (will retry later): %s" % e)


# ---------------------------------------------------------------- map fallback: minimap + replays

LEVEL_PATH = re.compile(rb"levels/([A-Za-z0-9_]+)\.bin")


class MapLearner:
    """Fallback for when the map header was never seen on screen: remembers the minimap of every
    map whose name became known (from the screen, or from the replay saved after the battle)."""

    def __init__(self, game_dir):
        self.path = DATA / "known-maps.json"
        self.known = {}
        try:
            if self.path.exists():
                self.known = json.loads(self.path.read_text(encoding="utf-8"))
        except Exception:  # noqa: BLE001
            self.known = {}
        home = Path.home()
        candidates = [
            Path(game_dir) if game_dir else None,
            home / "My Games" / "WarThunder",
            home / "Library" / "Application Support" / "Steam" / "steamapps" / "common" / "War Thunder",
            home / "Library" / "Application Support" / "WarThunder",
            home / "Library" / "Application Support" / "Gaijin" / "WarThunder",
            Path("/Applications/WarThunder"),
        ]
        self.replay_dirs = [c / "Replays" for c in candidates if c]

    def lookup(self, fingerprint):
        return self.known.get(fingerprint)

    def learn(self, fingerprint, value):
        self.known[fingerprint] = value
        try:
            self.path.write_text(json.dumps(self.known, indent=1), encoding="utf-8")
        except Exception as e:  # noqa: BLE001
            log("Could not save known maps: %s" % e)

    def find_replay_map(self, start, end):
        """Map id from the newest replay saved between the two times, or None."""
        best, best_time = None, 0.0
        for d in self.replay_dirs:
            try:
                if not d.is_dir():
                    continue
                for f in d.glob("*.wrpl"):
                    t = f.stat().st_mtime
                    if start <= t <= end and t > best_time:
                        best, best_time = f, t
            except Exception:  # noqa: BLE001
                continue
        if not best:
            return None
        try:
            with open(best, "rb") as f:
                m = LEVEL_PATH.search(f.read(2048))
            return m.group(1).decode("ascii").lower() if m else None
        except Exception:  # noqa: BLE001
            return None


# ---------------------------------------------------------------- reading the game window

class ScreenReader:
    """Looks at the War Thunder window while it is in front: an ordinary screenshot, read with
    Apple's built-in offline text recognition. The picture is deleted again straight away."""

    def __init__(self, cfg, data):
        self.cfg, self.data = cfg, data
        self.helper = HERE / "wt-helper"
        self.enabled = bool(cfg["read_game_screen"]) and self.helper.exists()
        self.state, self.state_at = None, 0.0
        self.title_has_states = False
        self._readings = collections.deque(maxlen=12)
        self._lock = threading.Lock()
        self._logged_failure = False

    def start(self):
        if not self.enabled:
            log("Screen reading is off (%s)" % ("turned off in config.json" if self.helper.exists()
                                                else "the wt-helper tool was not built - see README"))
            return
        log("Screen reading ready (Apple text recognition)")
        threading.Thread(target=self._run, daemon=True).start()

    def take_readings(self):
        with self._lock:
            readings = list(self._readings)
            self._readings.clear()
        return readings

    def _fresh_state(self):
        return self.state if self.state and time.time() - self.state_at < 15 else None

    def game_in_front(self):
        st = self._fresh_state()
        return bool(st and st.get("gameFront"))

    def idle_seconds(self):
        st = self._fresh_state()
        return float(st.get("idle", 0)) if st else 0.0

    def window_state(self):
        """"In battle", "Loading", "" (hangar)... from the window title, or None when unknown.

        The title is only trusted once it has been seen to carry a state at all, so a build of the
        game whose title never changes cannot make the app think it is always in the hangar."""
        st = self._fresh_state()
        if not st:
            return None
        for window in st.get("windows", []):
            state = window_state_from_title(window.get("title"))
            if state:
                self.title_has_states = True
            if state is not None:
                return state if self.title_has_states else None
        return None

    def _run(self):
        while True:
            try:
                reading = self.read_once()
                if reading and (reading.map_name or reading.placement is not None or reading.lineup):
                    with self._lock:
                        self._readings.append(reading)
                self._logged_failure = False
            except Exception as e:  # noqa: BLE001
                if not self._logged_failure:
                    log("Screen reading: %r" % e)
                self._logged_failure = True
            time.sleep(max(1, int(self.cfg["screen_read_seconds"])))

    def _call(self, *args, timeout=30):
        out = subprocess.run([str(self.helper)] + list(args), capture_output=True, text=True, timeout=timeout)
        text = out.stdout.strip()
        return json.loads(text.splitlines()[-1]) if text else None

    def read_once(self, verbose=False):
        st = self._call("state", timeout=10)
        self.state, self.state_at = st, time.time()
        self.window_state()
        if not st or not st.get("gameFront") or not st.get("windows"):
            return None
        window = max(st["windows"], key=lambda w: w.get("width", 0) * w.get("height", 0))
        shot = DATA / "screen.png"
        try:
            subprocess.run(["/usr/sbin/screencapture", "-x", "-o", "-l", str(window["id"]), "-t", "png", str(shot)],
                           capture_output=True, timeout=15)
            if not shot.exists() or shot.stat().st_size < 1000:
                return None
            captured = time.time()
            result = self._call("ocr", str(shot))
            if not result or "lines" not in result:
                return None
            width, height = result["width"], result["height"]
            lines = [Line(l["t"], l["x"], l["y"], l["w"], l["h"]) for l in result["lines"]]
            if verbose:
                print("  picture %dx%d, %d pieces of text" % (width, height, len(lines)))
                for l in lines[:40]:
                    print("    x=%d y=%d  %s" % (l.x, l.y, l.text))
            reading = parse_screen(lines, width, height, captured, self.window_state())
            rows = find_card_rows(lines, height)
            if rows and reading.respawn_screen:
                # The names on the vehicle cards are small, so that strip is read again, enlarged.
                top, bottom = max(0, int(rows.top)), min(height, int(rows.bottom))
                zoom = max(1.0, min(3.0, 8000.0 / width))
                strip = self._call("ocr", str(shot), "0", str(top), str(width), str(bottom - top), "%.2f" % zoom)
                if strip and "lines" in strip:
                    words = [Line(l["t"], l["x"], l["y"], l["w"], l["h"]) for l in strip["lines"]]
                    tables = self.data.tables
                    reading.lineup, reading.lineup_top_br = parse_cards(words, rows, tables.vehicles(),
                                                                        tables.is_nuke_carrier)
            return reading
        finally:
            try:
                shot.unlink()
            except OSError:
                pass


# ---------------------------------------------------------------- SocialTap

class SocialTap:
    def __init__(self, cfg):
        self.cfg = cfg
        self.client_id = cfg["client_id"]
        self.access = cfg["access_token"]
        self.refresh = ""
        self.token_path = DATA / "tokens.json"
        try:
            if self.token_path.exists():
                saved = json.loads(self.token_path.read_text(encoding="utf-8"))
                if saved.get("hardcoded", "") == cfg["access_token"]:
                    self.access = saved.get("access", self.access)
                    self.refresh = saved.get("refresh", "")
        except Exception as e:  # noqa: BLE001
            log("Saved login unreadable: %s" % e)

    @property
    def dry_run(self):
        return not self.access

    def set_tokens(self, access, refresh):
        self.access = access
        if refresh:
            self.refresh = refresh
        try:
            DATA.mkdir(parents=True, exist_ok=True)
            self.token_path.write_text(json.dumps(
                {"hardcoded": self.cfg["access_token"], "access": self.access, "refresh": self.refresh}),
                encoding="utf-8")
            os.chmod(self.token_path, 0o600)  # readable by your user only
        except Exception as e:  # noqa: BLE001
            log("Could not save login: %s" % e)

    def put(self, title, subtitle):
        if self.dry_run:
            log("[not connected - not sent] %s | %s" % (title, subtitle))
            return 200
        body = json.dumps({"title": title[:128], "subtitle": subtitle[:256],
                           "background_photo": self.cfg["background_photo"],
                           "visibility": self.cfg["visibility"]}).encode("utf-8")
        status, resp = http("PUT", SOCIALTAP + "/api/integration-status", self.access, body,
                            "application/json; charset=utf-8")
        if status == 200 and b"integration_status" not in resp:
            log("SocialTap answered 200 but not with a status card - treating as failure")
            return 500
        if status == 200:
            log("Published: %s | %s" % (title, subtitle))
        else:
            log("Publish failed: HTTP %d %s" % (status, resp[:200].decode("utf-8", "replace")))
        return status

    def delete(self):
        if self.dry_run:
            return 200
        status, _ = http("DELETE", SOCIALTAP + "/api/integration-status", self.access, timeout=10)
        log("Cleared card: HTTP %d" % status)
        return status

    def _token_request(self, fields):
        body = urllib.parse.urlencode(fields).encode("ascii")
        status, resp = http("POST", SOCIALTAP + "/api/oauth/token", None, body,
                            "application/x-www-form-urlencoded")
        if status != 200:
            return status, None
        try:
            return status, json.loads(resp.decode("utf-8"))
        except Exception:  # noqa: BLE001
            return status, None

    def try_refresh(self):
        if not self.refresh or not self.client_id:
            return False
        status, d = self._token_request({"grant_type": "refresh_token", "refresh_token": self.refresh,
                                         "client_id": self.client_id})
        if not d or not d.get("access_token"):
            log("Token renewal failed: HTTP %d" % status)
            return False
        self.set_tokens(d["access_token"], d.get("refresh_token"))
        log("Access token renewed")
        return True

    def connect(self):
        """One-time login: OAuth authorization code flow with PKCE. Returns None on success."""
        if not self.client_id:
            return "No client ID yet. Put it in config.json first."
        verifier = _b64url(secrets.token_bytes(32))
        challenge = _b64url(hashlib.sha256(verifier.encode("ascii")).digest())
        # SocialTap rejects a 22-character state with invalid_request.
        state = _b64url(secrets.token_bytes(32))
        srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        try:
            srv.bind(("127.0.0.1", CALLBACK_PORT))
        except OSError:
            return "Port %d is in use by another program. Close it and try again." % CALLBACK_PORT
        srv.listen(5)
        srv.settimeout(1.0)
        url = SOCIALTAP + "/api/oauth/authorize?" + urllib.parse.urlencode({
            "response_type": "code", "client_id": self.client_id, "redirect_uri": REDIRECT_URI,
            "scope": SCOPE, "state": state, "code_challenge": challenge,
            "code_challenge_method": "S256", "device_name": oauth_device_name()})
        print("Opening SocialTap in your browser. If nothing opens, go to:\n" + url)
        webbrowser.open(url)
        code, error = None, None
        deadline = time.time() + 300
        try:
            while code is None and error is None and time.time() < deadline:
                try:
                    conn, _ = srv.accept()
                except socket.timeout:
                    continue
                with conn:
                    conn.settimeout(5)
                    try:
                        request = conn.recv(8192).decode("ascii", "replace")
                    except Exception:  # noqa: BLE001
                        continue
                    target = request.split(" ")[1] if request.count(" ") >= 2 else ""
                    q = urllib.parse.parse_qs(urllib.parse.urlsplit(target).query)
                    if not target.startswith("/callback"):
                        page = "Nothing to see here."
                    elif "error" in q:
                        error = "SocialTap said: " + q["error"][0]
                        page = "Login was not completed. You can close this tab."
                    elif q.get("state", [""])[0] != state:
                        page = "This login link is out of date. Run --connect again."
                    elif "code" not in q:
                        page = "No code received. Run --connect again."
                    else:
                        code = q["code"][0]
                        page = ("Connected! War Thunder will now show on your SocialTap profile. "
                                "You can close this tab.")
                    html = ('<!doctype html><meta charset="utf-8"><body style="font-family:sans-serif;'
                            'background:#111;color:#eee;text-align:center;padding-top:15vh"><h2>%s</h2>'
                            % page).encode("utf-8")
                    conn.sendall(b"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n"
                                 b"Content-Length: %d\r\nConnection: close\r\n\r\n" % len(html) + html)
        finally:
            srv.close()
        if error:
            return error
        if code is None:
            return "Timed out waiting for the SocialTap login."
        status, d = self._token_request({"grant_type": "authorization_code", "code": code,
                                         "redirect_uri": REDIRECT_URI, "client_id": self.client_id,
                                         "code_verifier": verifier})
        if not d or not d.get("access_token"):
            return "SocialTap refused the login code (HTTP %d)." % status
        self.set_tokens(d["access_token"], d.get("refresh_token"))
        log("Connected to SocialTap")
        return None


def _b64url(b):
    return base64.urlsafe_b64encode(b).rstrip(b"=").decode("ascii")


# ---------------------------------------------------------------- tracker

def join(a, b):
    return a + DOT + b if b else a


class Tracker:
    """Turns what the game shows into the card text and decides when to publish it."""

    def __init__(self, cfg, st, data, screen):
        self.cfg, self.st, self.data, self.screen = cfg, st, data, screen
        self.maps = MapLearner(cfg["game_dir"])
        self.details = BattleDetails(data.tables, log)
        # battle state
        self.in_battle = False
        self.test_drive = False
        self.missed = 0
        self.battle_start = 0.0
        self.map_hash = None
        self.map_from_fingerprint = None
        self.fingerprint_taught = False
        self.last_map_try = 0.0
        self.pending = []  # (fingerprint, battle_start, battle_end)
        self.last_result = None
        self.last_result_at = 0.0
        # play session: how long you have actually been playing, battles and hangar time included
        self.session_start = 0.0
        self.last_active = 0.0
        self.session_saved_at = 0.0
        self._load_session()
        # publish state
        self.last_key = None
        self.last_sent = 0.0
        self.next_allowed = 0.0
        self.card_active = False

    # -- one cycle --

    def tick(self):
        now = time.time()
        self.data.ensure_fresh()
        running, battle, vehicle = read_telemetry()
        window_state = self.screen.window_state() if running else None
        tables = self.data.tables

        # What the screen showed since the last cycle belongs to the battle that was running
        # then - in particular "My place in the team", which appears as you leave a battle.
        readings = self.screen.take_readings()
        was_in_battle = self.in_battle
        if was_in_battle:
            for reading in readings:
                self.details.observe_screen(reading, now)

        # The window title says when the game is back in the hangar or queueing, even if the
        # local page still shows the last mission for a moment.
        back_in_hangar = window_state in ("", "Waiting for game")
        if running and battle and not back_in_hangar:
            self.missed = 0
            if not self.in_battle:
                self._start_battle(now)
            # The window title also tells a real battle from a test drive.
            if window_state is not None:
                self.test_drive = "test" in window_state.lower()
            self._identify_map(now)
        elif self.in_battle:
            # Telemetry blinks off for a moment between respawns; wait a few cycles before calling
            # it over - unless the game itself says the battle is done.
            self.missed += 1
            if not running or back_in_hangar or self.missed >= 3:
                self._end_battle(now)

        self._learn_pending_maps(now)
        if not was_in_battle:
            for reading in readings:
                self.details.observe_screen(reading, now)
        if self.in_battle and battle:
            self.details.observe_vehicle(vehicle)
        self._teach_fingerprint()
        self._track_session(now, running)

        title = subtitle = None
        playing = "Playing for " + format_duration(now - self.session_start) if self._session_live(now) else None
        if not running:
            if self.cfg["show_idle_when_game_closed"]:
                title, subtitle = "War Thunder", "Idle"
        elif self.in_battle and self.test_drive:
            title, subtitle = "War Thunder", join("Test drive", playing)
        elif self.in_battle:
            br = self.details.battle_rating(self.cfg["br_mode"])
            title = join("War Thunder", "BR %.1f" % br if br is not None else None)
            game_map = self.details.map_name or tables.map_display(self.map_from_fingerprint)
            subtitle = "In battle" + (" on " + game_map if game_map else "")
            if self.details.placement is not None:
                subtitle = join(subtitle, "#%d on team" % self.details.placement)
            subtitle = join(subtitle, playing)
            subtitle = join(subtitle, self.details.vehicle_text(256 - len(subtitle) - len(DOT)))
        else:
            title, subtitle = "War Thunder", "Idle"
            if self.last_result and now - self.last_result_at <= self.cfg["last_result_minutes"] * 60:
                subtitle = join(subtitle, self.last_result)
            subtitle = join(subtitle, playing)

        self._publish(now, title, subtitle)
        return POLL_SECONDS if running else POLL_SECONDS * 3

    def shutdown(self):
        self._save_session(time.time(), True)
        if self.card_active:
            self.st.delete()
            self.card_active = False

    # -- battle --

    def _start_battle(self, now):
        self.in_battle = True
        self.test_drive = False
        self.details.begin_battle(now)
        self.battle_start = now
        self.map_hash = None
        self.map_from_fingerprint = None
        self.fingerprint_taught = False
        self.last_map_try = 0.0
        log("Battle started")

    def _end_battle(self, now):
        game_map = self.details.map_name or self.data.tables.map_display(self.map_from_fingerprint)
        if self.details.placement is not None and not self.test_drive:
            # The final place appears just as you leave, so keep it on the idle card for a while.
            self.last_result = "Last battle: #%d on team" % self.details.placement + (" on " + game_map if game_map else "")
            self.last_result_at = now
        if self.map_hash and not self.map_from_fingerprint and not self.details.map_name and not self.test_drive:
            self.pending.append((self.map_hash, self.battle_start, now))
        self.in_battle = False
        self.details.end_battle()
        self.missed = 0
        log(("Test drive ended" if self.test_drive else "Battle ended") + (" (%s)" % game_map if game_map else ""))
        self.test_drive = False

    # -- play session --

    # "Playing" means being in a battle, or having the game in front and touching the keyboard
    # or mouse. A game left open in the background, or left alone for a while, doesn't count.
    def _track_session(self, now, running):
        active = self.in_battle or (running and self.screen.game_in_front() and self.screen.idle_seconds() < 300)
        if not active:
            return
        if not self._session_live(now):
            self.session_start = now
        self.last_active = now
        self._save_session(now, False)

    def _session_live(self, now):
        return self.session_start > 0 and now - self.last_active <= self.cfg["session_gap_minutes"] * 60

    def _load_session(self):
        try:
            saved = json.loads((DATA / "session.json").read_text(encoding="utf-8"))
            start, active, now = float(saved["start"]), float(saved["active"]), time.time()
            if start <= active <= now and now - active <= self.cfg["session_gap_minutes"] * 60:
                self.session_start, self.last_active = start, active
        except Exception:  # noqa: BLE001
            pass

    def _save_session(self, now, force):
        if self.session_start <= 0 or (not force and now - self.session_saved_at < 60):
            return
        self.session_saved_at = now
        try:
            (DATA / "session.json").write_text(json.dumps({"start": self.session_start, "active": self.last_active}),
                                               encoding="utf-8")
        except Exception:  # noqa: BLE001
            pass

    # -- map fallback --

    def _identify_map(self, now):
        if self.map_hash is not None:
            return
        # Let the mission finish loading so the minimap belongs to this battle.
        if now - self.battle_start < 10 or now - self.last_map_try < 10:
            return
        self.last_map_try = now
        self.map_hash = map_fingerprint()
        if not self.map_hash:
            return
        self.map_from_fingerprint = self.maps.lookup(self.map_hash)
        if self.map_from_fingerprint:
            log("Map recognised from minimap: " + self.data.tables.map_display(self.map_from_fingerprint))

    def _teach_fingerprint(self):
        """Once the screen has told us the map, remember its minimap for next time."""
        if (not self.in_battle or self.test_drive or self.fingerprint_taught or not self.map_hash
                or not self.details.map_name):
            return
        self.fingerprint_taught = True
        if self.map_from_fingerprint and self.data.tables.map_display(self.map_from_fingerprint) == self.details.map_name:
            return
        self.maps.learn(self.map_hash, self.details.map_name)
        self.map_from_fingerprint = self.details.map_name
        log("Learned minimap of " + self.details.map_name)

    def _learn_pending_maps(self, now):
        for item in list(self.pending):
            fingerprint, start, end = item
            map_id = self.maps.find_replay_map(start, end + 180)
            if map_id:
                self.maps.learn(fingerprint, map_id)
                log("Learned minimap of " + self.data.tables.map_display(map_id) + " (from the replay)")
                self.pending.remove(item)
            elif now > end + 180:
                self.pending.remove(item)  # no replay was saved

    # -- publishing --

    def _publish(self, now, title, subtitle):
        if title is None:
            if self.card_active:
                self.st.delete()
                self.card_active = False
                self.last_key = None
            return
        key = title + "\n" + subtitle
        refresh_every = BATTLE_REFRESH_SECONDS if self.in_battle else IDLE_REFRESH_SECONDS
        since = now - self.last_sent
        due = since >= 15 if key != self.last_key else since >= refresh_every
        if not due or now < self.next_allowed:
            return
        status = self.st.put(title, subtitle)
        if status == 200:
            self.card_active = True
            self.last_key, self.last_sent = key, now
        elif status == 401 or 300 <= status < 400:
            self.next_allowed = now if self.st.try_refresh() else now + 300
        elif status == 403:
            log("The token lacks the integration.status scope")
            self.next_allowed = now + 300
        elif status == 429:
            self.next_allowed = now + 120
        else:
            self.next_allowed = now + 30


# ---------------------------------------------------------------- main

def check(cfg, data, screen):
    """Prints what the app can currently see, to make problems on a new Mac easy to pin down."""
    print("Data folder: %s" % DATA)
    data.refresh_now()
    t = data.tables
    print("Tables: %d ratings, %d vehicle names, %d map names" % (len(t.ranks), len(t.vehicle_names), len(t.map_names)))
    running, battle, vehicle = read_telemetry()
    print("Game's local page (127.0.0.1:8111): %s" % ("reachable" if running else "NOT reachable - is War Thunder running?"))
    if running:
        print("  in a mission: %s, vehicle: %s (%s)" % (battle, vehicle, t.display(vehicle) if vehicle else "-"))
    print("Replay folders found: %s" % ([str(d) for d in MapLearner(cfg["game_dir"]).replay_dirs if d.is_dir()] or "none"))
    if not screen.helper.exists():
        print("Screen helper: NOT built (install.sh builds it; needs Apple's command line tools)")
        return 0
    try:
        st = screen._call("state", timeout=10)
    except Exception as e:  # noqa: BLE001
        print("Screen helper failed: %r" % e)
        return 1
    print("App in front: %s; keyboard/mouse idle for %.0fs" % (st.get("front"), st.get("idle", 0)))
    print("War Thunder windows: %s" % (st.get("windows") or "none found"))
    if st.get("windows") and not any(w.get("title") for w in st["windows"]):
        print("  (no window title visible: allow Screen Recording for this program in System Settings >"
              " Privacy & Security, then try again)")
    if not st.get("gameFront"):
        print("War Thunder is not in front, so the screen is not read. Run this with the game in front, e.g.:")
        print("    sleep 8; python3 '%s' --check      (then switch to the game)" % Path(__file__).resolve())
        return 0
    reading = screen.read_once(verbose=True)
    if reading is None:
        print("Could not read the game window (no picture, or no text found).")
        return 0
    print("Read: map=%r mode=%r respawn screen=%s place=%r top BR=%r" %
          (reading.map_name, reading.mode, reading.respawn_screen, reading.placement, reading.lineup_top_br))
    print("Lineup: %s" % ", ".join(t.display(v) for v in reading.lineup))
    return 0


def main():
    cfg = load_config()
    st = SocialTap(cfg)

    if "--connect" in sys.argv:
        problem = st.connect()
        print(problem or "Connected to SocialTap.")
        return 1 if problem else 0

    data = Data()
    screen = ScreenReader(cfg, data)
    if "--check" in sys.argv:
        return check(cfg, data, screen)

    log("App started" + (" (not connected to SocialTap yet - nothing will be sent)" if st.dry_run else ""))
    screen.start()
    tracker = Tracker(cfg, st, data, screen)

    def stop(*_):
        tracker.shutdown()
        log("App closed")
        sys.exit(0)

    signal.signal(signal.SIGTERM, stop)
    signal.signal(signal.SIGINT, stop)

    while True:
        wait = POLL_SECONDS
        try:
            wait = tracker.tick()
        except Exception as e:  # noqa: BLE001
            log("Error: %r" % e)
        time.sleep(wait)


if __name__ == "__main__":
    sys.exit(main())
