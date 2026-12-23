"""Pure logic for the macOS app: turning recognised screen text into map, lineup and team place.

Nothing in this file touches the network, the screen or the disk, so it can be tested on its own
(see test_logic.py). It is a line-for-line port of the Windows app's ScreenParser, VehicleIndex,
MapNames and BattleDetails, which were tuned against real War Thunder screens.
"""
import re

# ---------------------------------------------------------------- text on screen


class Line:
    """One piece of text found on screen. Position and size are in pixels of the captured window."""
    __slots__ = ("text", "x", "y", "w", "h")

    def __init__(self, text, x, y, w, h):
        self.text, self.x, self.y, self.w, self.h = text, float(x), float(y), float(w), float(h)

    @property
    def cy(self):
        return self.y + self.h / 2

    @property
    def right(self):
        return self.x + self.w


class Reading:
    """What one look at the game window told us. Fields stay empty when that thing was not on screen."""

    def __init__(self, captured_at, window_state=None):
        self.captured_at = captured_at
        self.window_state = window_state  # "", "In battle", "Loading", ... or None if unknown
        self.mode = None                  # "AB", "RB" or "SB"
        self.mission_type = None          # e.g. "Domination"
        self.map_name = None              # e.g. "Abandoned factory"
        self.respawn_screen = False       # the vehicle-selection screen inside a battle
        self.lineup = []                  # vehicle ids in crew-slot order (respawn screen only)
        self.lineup_top_br = None         # highest battle rating printed on those cards
        self.placement = None             # "My place in the team: N"


class CardRows:
    """Where the two text rows of the vehicle cards are, in pixels of the captured window."""

    def __init__(self, name_y, br_y, unit):
        self.name_y, self.br_y = name_y, br_y  # vertical centre of each row
        self.unit = unit                       # size of one "1080p pixel" in this capture
        self.costs = []                        # (x centre, spawn cost) of each card

    @property
    def top(self):
        return self.name_y - 14 * self.unit

    @property
    def bottom(self):
        return self.br_y + 14 * self.unit


# ---------------------------------------------------------------- names

_FOLD = {"I": "1", "L": "1", "O": "0", "S": "5", "Z": "2", "B": "8"}


def clean_name(name):
    """Removes the game's icon glyphs (nation flags, premium/squadron markers) from a vehicle name."""
    if not name:
        return ""
    return "".join(c for c in name
                   if " " <= c <= "~" or "À" <= c <= "ɏ" or "Ѐ" <= c <= "ӿ").strip()


def compact(text):
    """Letters and digits only, with look-alike characters folded (M1A1 is often read as MIAI)."""
    return "".join(_FOLD.get(c, c) for c in text.upper() if c.isalnum())


def simple(text):
    return "".join(c for c in text.lower() if c.isalnum())


def distance(a, b, limit):
    """Edit distance, giving up early once it exceeds limit."""
    if abs(len(a) - len(b)) > limit:
        return limit + 1
    prev = list(range(len(b) + 1))
    for i in range(1, len(a) + 1):
        cur = [i] + [0] * len(b)
        for j in range(1, len(b) + 1):
            cost = 0 if a[i - 1] == b[j - 1] else 1
            cur[j] = min(prev[j] + 1, cur[j - 1] + 1, prev[j - 1] + cost)
        if min(cur) > limit:
            return limit + 1
        prev = cur
    return prev[len(b)]


def rank_to_br(rank):
    return round(rank / 3.0 + 1.0, 1)


class Vehicle:
    def __init__(self, vid, name, brs):
        self.id = vid
        self.name = clean_name(name)     # as shown in game, without icon glyphs
        self.compact = compact(self.name)
        self.brs = list(brs)             # every battle rating the vehicle has in any mode


class Tables:
    """Vehicle names, battle ratings and map names, as loaded from the public datamine."""

    def __init__(self, vehicle_names=None, ranks=None, map_names=None):
        self.vehicle_names = vehicle_names or {}  # id -> name as in the game's language file
        self.ranks = ranks or {}                  # id -> (arcade, realistic, simulator, tank realistic, tank simulator)
        self.map_names = map_names or {}          # internal map id -> in-game name
        self._vehicles = None
        self._stamp = None

    # -- vehicles --

    def vehicles(self):
        stamp = (len(self.vehicle_names), len(self.ranks))
        if self._vehicles is None or stamp != self._stamp:
            built = []
            for vid, name in self.vehicle_names.items():
                v = Vehicle(vid, name, self.brs(vid))
                if len(v.compact) >= 2:
                    built.append(v)
            self._vehicles, self._stamp = built, stamp
        return self._vehicles

    def brs(self, vid):
        result = []
        for rank in self.ranks.get(vid, ()):
            if rank >= 0 and rank_to_br(rank) not in result:
                result.append(rank_to_br(rank))
        return result

    def lookup_br(self, vid, mode):
        ranks = self.ranks.get(vid)
        if not ranks:
            return None
        rank = ranks[{"AB": 0, "SB": 2}.get(mode, 1)]
        if rank < 0:
            rank = ranks[1]
        return rank_to_br(rank) if rank >= 0 else None

    def display(self, vid):
        if not vid:
            return None
        name = clean_name(self.vehicle_names.get(vid, ""))
        if name:
            return name
        first = vid.find("_")
        return (vid[first + 1:] if first >= 0 else vid).replace("_", " ").upper()

    def is_real_vehicle(self, vid):
        """False for the placeholder the game reports while a mission is loading."""
        if not vid or vid.startswith("dummy"):
            return False
        return any(c.isalnum() for c in self.display(vid))

    def is_nuke_carrier(self, clean):
        """The aircraft the game lends everyone for a nuclear strike (2500 SP) - not part of a lineup."""
        return any(vid.endswith("_killstreak") and clean_name(name) == clean
                   for vid, name in self.vehicle_names.items())

    # -- maps --

    _PREFIXES = ("", "avg_", "air_", "avn_")

    def _find_map(self, slug):
        for prefix in self._PREFIXES:
            name = self.map_names.get(prefix + slug)
            if name:
                return name
        return None

    def map_display(self, value):
        """In-game name for a map id ("avg_egypt_sinai" -> "Sinai"); also accepts a plain name."""
        if not value:
            return None
        key = simple(value)
        for official in self.map_names.values():
            if simple(official) == key:
                return official
        slug = value.strip().lower().replace(" ", "_")
        name = self._find_map(slug)
        if name:
            return name
        shorter = slug
        while "_" in shorter[1:]:
            shorter = shorter[:shorter.rindex("_")]
            if "_" not in shorter and (shorter + "_") in self._PREFIXES:
                break
            name = self._find_map(shorter)
            if name:
                return name
        return pretty_map_name(slug) or value

    def map_canonical(self, read):
        """The game's own spelling for a map name read off the screen, forgiving one misread letter."""
        key = simple(read)
        if len(key) < 3:
            return None
        close, ambiguous = None, False
        for value in self.map_names.values():
            candidate = simple(value)
            if candidate == key:
                return value
            if len(key) >= 6 and distance(key, candidate, 1) <= 1:
                if close is not None and close != value:
                    ambiguous = True
                close = value
        return None if ambiguous else close


def pretty_map_name(level):
    s = re.sub(r"^(avg|air|avn|avia|arcade)_", "", level.lower()).replace("_", " ").strip()
    return s.title() if s else None


_NAME_PAIR = re.compile(r'^"([^"]+)";"((?:[^"]|"")*)"')
_MARKUP = re.compile(r"<[^>]*>|\{[^}]*\}")


def parse_vehicle_names(csv_text):
    """units.csv from the datamine: keep the short ("_shop") English name of every vehicle."""
    names = {}
    for line in csv_text.splitlines():
        m = _NAME_PAIR.match(line)
        if not m or not m.group(1).endswith("_shop"):
            continue
        name = _MARKUP.sub("", m.group(2).replace('""', '"')).strip()
        if not name or "\\n" in name:
            continue
        names[m.group(1)[:-5]] = name
    return names


def parse_map_names(csv_text):
    """missions_locations.csv from the datamine: "location/<id>";"<English name>";..."""
    names = {}
    for line in csv_text.splitlines():
        m = _NAME_PAIR.match(line)
        if not m or not m.group(1).startswith("location/"):
            continue
        map_id = m.group(1)[len("location/"):].lower()
        name = m.group(2).replace('""', '"').replace("​", "").strip()
        if name and "/" not in map_id:
            names[map_id] = name
    return names


# ---------------------------------------------------------------- matching card text to vehicles


def _score(read, target, lenient):
    """Lower is better; -1 = not this vehicle."""
    if read == target:
        return 0
    # An icon in front of the name is often read as one or two stray characters.
    for k in (1, 2):
        if len(read) - k >= 3 and read[k:] == target:
            return k
    # A long name with only its first letters garbled: "-V-29SMT(9-19)" for "MiG-29SMT (9-19)".
    tail = 0
    while tail < len(read) and tail < len(target) and read[-1 - tail] == target[-1 - tail]:
        tail += 1
    if tail >= 7 and tail * 10 >= len(target) * 7 and len(read) <= len(target) + 2:
        return 3
    if not lenient:
        return -1
    allowed = 2 if len(target) >= 8 else (1 if len(target) >= 4 else 0)
    if allowed > 0:
        d = distance(read, target, allowed)
        if d <= allowed:
            return 2 + d * 2
        for k in (1, 2, 3):
            if len(read) - k >= 3 and distance(read[k:], target, 1) <= 1:
                return 5 + k
    # The start of the name hidden behind an icon: "pard 2A4M" for "Leopard 2A4M".
    if len(read) >= 4 and len(read) * 10 >= len(target) * 6 and target.endswith(read):
        return 7
    return -1


def _plainer(a, b):
    if bool(a.brs) != bool(b.brs):
        return bool(a.brs)
    return len(a.id) < len(b.id)


def match_vehicle(read_name, br, vehicles):
    """Best vehicle for a name read from a card, or None when unsure.

    A loose match is only accepted when the battle rating printed on the same card agrees with the
    vehicle's real battle rating.
    """
    read = compact(read_name)
    if len(read) < 2:
        return None
    best, best_score, ambiguous = None, None, False
    for v in vehicles:
        br_agrees = br is not None and any(abs(b - br) < 0.05 for b in v.brs)
        score = _score(read, v.compact, br_agrees)
        if score < 0:
            continue
        score = score * 2 + (0 if br_agrees else 1)  # between equally good names, the agreeing rating wins
        if best is None or score < best_score:
            best, best_score, ambiguous = v, score, False
        elif score == best_score:
            if v.compact != best.compact:
                ambiguous = True
            elif _plainer(v, best):
                best = v  # same name: prefer the ordinary vehicle over event copies
    return None if ambiguous else best


# ---------------------------------------------------------------- reading the screen

# "Realistic Battles, [Domination] Abandoned factory" - top-left of the loading and respawn screens.
_HEADER = re.compile(r"(Arcade|Realistic|Simulator)\s+Battles?\s*[,.]\s*[\[\(\{]\s*([^\]\)\}]{3,30})[\]\)\}]\s*(.{3,40})$",
                     re.IGNORECASE)
_SPAWN_COST = re.compile(r"^\d{2,4}\s*[sS5][pP]$")
_BR_WITH_DOT = re.compile(r"^\D?(\d{1,2})[.,](\d)(?!\d)")
_BR_NO_DOT = re.compile(r"^(\d{1,2})(\d)\D*$")
_PLACE = re.compile(r"\b(?:my\s+)?(?:place|position)\s+(?:in|on)\s+(?:the\s+)?team\s*[:\-]?\s*(\d{1,2})(?!\d)",
                    re.IGNORECASE)
_MAP_CHARS = re.compile(r"^[^\W_](?:[^\W_]|[ '\-.]){2,38}$")


def _clean_map_name(raw):
    name = re.sub(r"\s+", " ", raw).strip().rstrip(".,;:|").strip()
    return name if _MAP_CHARS.match(name) else None


def parse_screen(lines, width, height, captured_at, window_state=None):
    """Reads everything except the vehicle cards, which need a sharper second look (find_card_rows)."""
    result = Reading(captured_at, window_state)
    for line in lines:
        # The mission header sits in the top-left corner.
        if result.map_name is None and line.y < height * 0.08 and line.x < width * 0.12:
            header = _HEADER.search(line.text.strip())
            if header:
                name = _clean_map_name(header.group(3))
                if name:
                    kind = header.group(1).lower()
                    result.mode = "AB" if kind.startswith("a") else ("SB" if kind.startswith("s") else "RB")
                    result.mission_type = header.group(2).strip()
                    result.map_name = name
        place = _PLACE.search(line.text)
        if place and 1 <= int(place.group(1)) <= 32:
            result.placement = int(place.group(1))
    result.respawn_screen = find_card_rows(lines, height) is not None and result.map_name is not None
    return result


def find_card_rows(lines, height):
    """On the respawn screen every vehicle card has its spawn cost ("100 SP") printed above it.
    Those labels tell us exactly where the name row and the battle-rating row are."""
    tops = sorted(l.cy for l in lines if l.y < height * 0.25 and _SPAWN_COST.match(l.text.strip()))
    if len(tops) < 2:
        return None
    y = tops[len(tops) // 2]
    if sum(1 for t in tops if abs(t - y) < height * 0.01) < 2:
        return None
    unit = height / 1080.0
    rows = CardRows(y + 28 * unit, y + 52 * unit, unit)
    for l in lines:
        text = l.text.strip()
        if abs(l.cy - y) > height * 0.01 or not _SPAWN_COST.match(text):
            continue
        rows.costs.append((l.x + l.w / 2, int(re.match(r"\d+", text).group(0))))
    return rows


def parse_br(text):
    t = text.strip()
    m = _BR_WITH_DOT.match(t) or _BR_NO_DOT.match(t)
    if not m:
        return None
    whole, tenth = int(m.group(1)), int(m.group(2))
    if whole < 1 or whole > 20 or tenth not in (0, 3, 7):
        return None
    return whole + tenth / 10.0


def parse_cards(words, rows, vehicles, is_nuke_carrier=None):
    """Turns the words of the card strip into vehicles, left to right. Returns (ids, top rating).

    Each card shows the name with the battle rating right below it, 152 "1080p pixels" apart from
    the next card.
    """
    u, tolerance = rows.unit, 11 * rows.unit
    top_br = 0.0
    # At top tier the game adds a 2500 SP nuclear-strike aircraft at the end of the strip.
    not_yours = [x for x, cost in rows.costs if cost >= 2000]

    # The strip may be read in overlapping pieces, so words in the overlap can arrive twice.
    unique = []
    for w in words:
        if not any(abs(o.x - w.x) < 8 * u and abs(o.cy - w.cy) < 8 * u and abs(o.right - w.right) < 12 * u
                   for o in unique):
            unique.append(w)

    names, ratings = [], []
    for w in unique:
        if abs(w.cy - rows.br_y) < tolerance:
            br = parse_br(w.text)
            if br is not None:
                ratings.append((w, br))
        elif abs(w.cy - rows.name_y) < tolerance:
            names.append(w)
    names.sort(key=lambda w: w.x)
    ratings.sort(key=lambda r: r[0].x)

    found = []  # (card position, vehicle)
    used = [False] * len(names)
    for word, br in ratings:
        # The rating starts 102 px right of the card's left edge; the card is 152 px wide.
        left, right = word.x - 106 * u, word.x + 52 * u
        parts = []
        for i, n in enumerate(names):
            centre = n.x + n.w / 2
            if used[i] or centre < left or centre > right:
                continue
            used[i] = True
            parts.append(n.text)
        if not parts:
            continue
        match = match_vehicle(" ".join(parts), br, vehicles)
        if match is None:
            continue
        found.append((left, match))
        top_br = max(top_br, br)

    # Cards whose rating was not readable: only an (almost) exact name is good enough.
    loose, loose_left, last_right = [], 0.0, None
    for i in range(len(names) + 1):
        end = i == len(names)
        if not end and used[i]:
            continue
        if end or (loose and names[i].x - last_right > 30 * u):
            if loose:
                match = match_vehicle(" ".join(loose), None, vehicles)
                # The shared nuclear-strike aircraft is the one card that never shows a rating.
                nuke = match is not None and is_nuke_carrier is not None and is_nuke_carrier(match.name)
                if match is not None and len(match.compact) >= 4 and not nuke:
                    found.append((loose_left - 60 * u, match))
            loose = []
        if end:
            break
        if not loose:
            loose_left = names[i].x
        loose.append(names[i].text)
        last_right = names[i].right

    found.sort(key=lambda f: f[0])
    ids, last_x = [], None
    for x, vehicle in found:
        if any(x - 20 * u < cost_x < x + 172 * u for cost_x in not_yours):
            continue
        if ids and last_x is not None and x - last_x < 90 * u:
            continue
        if vehicle.id in ids:
            continue
        ids.append(vehicle.id)
        last_x = x
    return ids, (top_br if top_br > 0 else None)


# ---------------------------------------------------------------- what is known about the battle


def list_text(label, names, budget):
    """Fits as many names as the space allows and counts the rest: "Lineup: A, B, C +4"."""
    text = ""
    for i, name in enumerate(names):
        candidate = text + ("" if i == 0 else ", ") + name
        rest = " +%d" % (len(names) - i - 1) if i + 1 < len(names) else ""
        if len(label) + len(candidate) + len(rest) > budget:
            if i == 0:
                return None
            return label + text + " +%d" % (len(names) - i)
        text = candidate
    return label + text


class BattleDetails:
    """Map, lineup, team place and vehicles played in the current battle.

    Everything here was either read off the game's own screens or reported by its local web page.
    Times are plain numbers (seconds).
    """

    def __init__(self, tables, log=None):
        self.tables = tables
        self.log = log or (lambda message: None)
        self.in_battle = False
        self.battle_start = 0.0
        # Map header seen on the loading screen, which appears a moment before the battle "starts".
        self._loading_map = None
        self._loading_mode = None
        self._loading_at = 0.0
        self._reset()

    def _reset(self):
        self.used = []
        self.lineup = []
        self.lineup_top_br = None
        self.map_name = None
        self.mode = None
        self.placement = None
        self._unconfirmed_map = None

    def begin_battle(self, now):
        self._reset()
        self.in_battle = True
        self.battle_start = now
        if self._loading_map and now - self._loading_at <= 120:
            self.map_name, self.mode = self._loading_map, self._loading_mode
            self.log("Map read from loading screen: " + self.map_name)
        self._loading_map = None

    def end_battle(self):
        self._reset()
        self.in_battle = False

    def observe_vehicle(self, vid):
        if self.tables.is_real_vehicle(vid) and vid not in self.used:
            self.used.append(vid)

    def observe_screen(self, reading, now):
        if reading is None or reading.captured_at > now + 2 or now - reading.captured_at > 20:
            return
        if reading.map_name:
            official = self.tables.map_canonical(reading.map_name)
            if not self.in_battle:
                # Only the loading screen counts here; the results screen of the previous battle
                # shows the same kind of header and must not leak into the next battle.
                if reading.window_state == "Loading" and official:
                    self._loading_map, self._loading_mode = official, reading.mode
                    self._loading_at = reading.captured_at
            elif reading.captured_at >= self.battle_start - 5:
                # A name the game's own map list knows is trusted at once; anything else has to be
                # read the same way twice, so a one-off misreading never reaches the card.
                accepted = official
                if accepted is None and self._unconfirmed_map == reading.map_name:
                    accepted = reading.map_name
                self._unconfirmed_map = reading.map_name
                if accepted and (self.map_name is None or (official and self.map_name != official)):
                    self.map_name = accepted
                    self.log("Map read from screen: " + self.map_name)
                if reading.mode:
                    self.mode = reading.mode
        if not self.in_battle or reading.captured_at < self.battle_start:
            return
        # Keep the fullest reading: a tooltip can hide a card for a moment, but cards never
        # disappear from a lineup in the middle of a battle.
        if reading.respawn_screen and len(reading.lineup) >= 2 and len(reading.lineup) >= len(self.lineup):
            if list(reading.lineup) != self.lineup:
                self.log("Lineup read: " + ", ".join(self.tables.display(v) for v in reading.lineup))
            self.lineup = list(reading.lineup)
            if reading.lineup_top_br is not None:
                self.lineup_top_br = reading.lineup_top_br
        if reading.placement is not None:
            if self.placement != reading.placement:
                self.log("Team place read: #%d" % reading.placement)
            self.placement = reading.placement

    def battle_rating(self, default_mode="RB"):
        """Top rating printed on your lineup's cards, or failing that the best vehicle spawned so far."""
        best = self.lineup_top_br
        for vid in self.used:
            br = self.tables.lookup_br(vid, self.mode or default_mode)
            if br is not None and (best is None or br > best):
                best = br
        return best

    def vehicle_text(self, budget):
        """"Lineup: A, B, C" (from the respawn screen) or "Played: A, B" (vehicles spawned so far)."""
        ids = list(self.lineup)
        for vid in self.used:
            if vid not in ids:
                ids.append(vid)  # never contradict what was actually driven
        if not ids:
            return None
        names = []
        for vid in ids:
            name = self.tables.display(vid)
            if name not in names:
                names.append(name)
        return list_text("Lineup: " if self.lineup else "Played: ", names, budget)


def format_duration(seconds):
    minutes = max(1, int(seconds // 60))
    if minutes < 60:
        return "%dm" % minutes
    return "%dh %02dm" % (minutes // 60, minutes % 60)


def window_state_from_title(title):
    """"War Thunder ... - In battle" -> "In battle"; a bare game title -> "" (hangar); otherwise None."""
    if not title or not title.lower().startswith("war thunder"):
        return None
    return title.rsplit(" - ", 1)[1].strip() if " - " in title else ""
