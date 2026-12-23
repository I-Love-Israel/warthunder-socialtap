"""Checks for the macOS app's screen-reading logic (wt_logic.py).

Run on a Mac with:  python3 test_logic.py

The vehicle-card strip below is what Windows OCR really produced on a 1920x1080 respawn screen,
so the matching is tested against real misreadings rather than idealised text.
"""
import sys
from datetime import datetime
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from wt_logic import (BattleDetails, Line, Reading, Tables, find_card_rows, format_duration,  # noqa: E402
                      list_text, parse_br, parse_cards, parse_map_names, parse_screen,
                      parse_vehicle_names, window_state_from_title)

passed = 0


def check(condition, message):
    global passed
    if not condition:
        raise AssertionError("FAILED: " + message)
    passed += 1
    print("PASS: " + message)


def tables():
    names = {
        "ussr_t_72b3_2017": "T-72B3A", "ussr_t_80bvm": "T-80BVM", "ussr_t_90m_2020": "T-90M",
        "ussr_2s38": "␗▄2S38", "mig_29smt_9_19": "MiG-29SMT (9-19)",
        "mig_29smt_9_19_killstreak": "☢MiG-29SMT (9-19)", "dummy_plane": "...",
        "su_30sm": "Su-30SM", "ussr_t_80u_e1": "T-80U-E1", "ussr_pantsyr_sm_sv": "Pantsir SM-SV",
        "ussr_t_80u": "T-80U", "sw_t_80u": "T 80 U", "ussr_pantsyr_s1": "Pantsir-S1",
        "germ_leopard_2a4m_can": "Leopard 2A4M", "germ_leopard_2a4": "Leopard 2A4",
        "germ_flakpz_gepard": "Gepard", "germ_leopard_2pl": "Leopard 2PL",
        "fa_18c_switzerland": "◌" + "F/A-18C",
    }
    # Realistic-mode ranks: battle rating = rank / 3 + 1 (so 33 -> 12.0, 36 -> 13.0, 37 -> 13.3).
    ranks = {
        "ussr_t_72b3_2017": (33, 33, 33, -1, -1), "ussr_t_80bvm": (37, 37, 37, -1, -1),
        "ussr_t_90m_2020": (36, 36, 36, -1, -1), "ussr_2s38": (29, 29, 29, -1, -1),
        "mig_29smt_9_19": (38, 38, 38, -1, -1), "su_30sm": (39, 39, 39, -1, -1),
        "ussr_t_80u_e1": (34, 34, 34, -1, -1), "ussr_pantsyr_sm_sv": (37, 37, 37, -1, -1),
        "ussr_t_80u": (33, 33, 33, -1, -1), "sw_t_80u": (32, 32, 32, -1, -1),
        "ussr_pantsyr_s1": (34, 34, 34, -1, -1), "germ_leopard_2a4m_can": (34, 34, 34, -1, -1),
        "germ_leopard_2a4": (29, 29, 29, -1, -1), "germ_flakpz_gepard": (23, 23, 23, -1, -1),
        "germ_leopard_2pl": (35, 35, 35, -1, -1), "fa_18c_switzerland": (34, 34, 34, -1, -1),
    }
    maps = parse_map_names('"location/avg_abandoned_factory";"Abandoned Factory";"x"\n'
                           '"location/avg_egypt_sinai";"Sinai";"x"\n'
                           '"location/avg_syria";"Middle East";"x"\n'
                           '"location/avg_american_valley";"American Desert";"x"\n')
    return Tables(names, ranks, maps)


def line(text, x, y, w=40, h=10):
    return Line(text, x, y, w, h)


NOW = datetime(2026, 11, 11, 15, 0, 0).timestamp()
T = tables()

# ---- csv parsing ----
check(parse_vehicle_names('"us_test_shop";"Tank ""Special""";"x"\n"us_test_0";"Long";"x"\n')
      == {"us_test": 'Tank "Special"'}, "Parses datamine CSV quoting and short-name keys")

# ---- map header ----
r = parse_screen([line("Realistic Battles, [Domination] Abandoned factory", 15, 17, 302, 13)], 1920, 1080, NOW)
check(r.map_name == "Abandoned factory" and r.mission_type == "Domination" and r.mode == "RB",
      "Reads map, mission type and mode from the respawn screen header")
r = parse_screen([line("Realistic Battles, [Domination] American Desert", 68, 57, 302, 13)], 1920, 1080, NOW, "Loading")
check(r.map_name == "American Desert", "Reads the same header on the loading screen")
r = parse_screen([line("Realistic Battles, [Domination] Abandoned factory", 793, 54, 335, 15)], 1920, 1080, NOW)
check(r.map_name is None, "Ignores the header of the results screen (centred, previous battle)")
r = parse_screen([line("Arcade Battles, [Conquest #2] Sinai", 15, 17, 250, 13)], 1920, 1080, NOW)
check(r.mode == "AB" and r.map_name == "Sinai", "Detects arcade mode from the header")

# ---- map names ----
check(T.map_canonical("Abandoned factory") == "Abandoned Factory", "Uses the game's own spelling of a map name")
check(T.map_canonical("Abandoned faclory") == "Abandoned Factory", "Forgives one misread letter in a map name")
check(T.map_canonical("Qwerty Hills") is None, "Does not invent maps the game doesn't have")
check(T.map_display("avg_egypt_sinai") == "Sinai" and T.map_display("Egypt Sinai") == "Sinai",
      "Translates internal map ids (and old stored names) to in-game names")
check(T.map_display("avg_syria") == "Middle East", "Internal id 'syria' is shown as the in-game 'Middle East'")
check(T.map_display("avg_some_new_map") == "Some New Map", "Falls back to a readable name for unknown maps")

# ---- team place ----
r = parse_screen([line("Mission is in progress", 793, 430, 334, 30), line("My place in the team: 8", 827, 733, 265, 22),
                  line("Mission Score", 1313, 937, 108, 14), line("970", 1371, 880, 45, 20)], 1920, 1080, NOW)
check(r.placement == 8, "Reads 'My place in the team' from the end-of-battle screen")
r = parse_screen([line("Mission Score", 1313, 937, 108, 14), line("970", 1371, 880, 45, 20)], 1920, 1080, NOW)
check(r.placement is None, "Never works out a place from score or kills")

# ---- vehicle cards: the real strip from a 1920x1080 respawn screen ----
costs = [line(c, x, 94, 42, 10) for x, c in [(269, "100 sp"), (421, "100 sp"), (573, "100 sp"), (725, "100 sp"),
                                              (836, "1008 sp"), (1029, "100 sp"), (1184, "70 sp"), (1296, "100 sp"),
                                              (1451, "70 sp"), (1633, "2500 sp")]]
rows = find_card_rows(costs, 1080)
check(rows is not None and abs(rows.name_y - 127) < 3 and abs(rows.br_y - 151) < 3,
      "Locates the card name and rating rows from the spawn-cost labels")

STRIP = [
    line("T-72B3A", 304, 121, 52), line("T-80BVM", 453, 121, 54), line("T-90M", 621, 121, 39), line("13.0", 622, 145, 26),
    line("T-90M", 621, 121, 39), line("238", 782, 121, 30), line("10.7—", 774, 145, 40), line("13.0", 622, 145, 25),
    line("Su-30SM", 911, 121, 53), line("14.0", 926, 145, 25), line(".", 957, 148, 8, 4), line("T-80U-E1", 1058, 121, 57),
    line("Pantsir", 1184, 121, 42), line("SM-SV", 1231, 121, 38), line("13.3", 1230, 145, 25),
    line("Pantsir", 1184, 121, 42), line("SM-SV", 1231, 121, 38), line("13.3", 1230, 145, 26),
    line("T-80U", 1383, 121, 37), line("12.0", 1382, 145, 25), line("Pantsir-S1", 1510, 121, 61), line("12.3", 1534, 145, 25),
    line("-V-29SMT(9-19)", 1593, 120, 131, 12), line(">", 1736, 117, 13, 14),
]
ids, top = parse_cards(STRIP, rows, T.vehicles(), T.is_nuke_carrier)
names = [T.display(i) for i in ids]
check(names == ["T-72B3A", "T-80BVM", "T-90M", "2S38", "Su-30SM", "T-80U-E1", "Pantsir SM-SV", "T-80U", "Pantsir-S1"],
      "Reads the full real lineup in slot order: " + ", ".join(names))
check(top == 14.0, "Top battle rating comes from the cards (14.0)")
check("mig_29smt_9_19" not in ids, "Leaves out the shared 2500 SP nuke aircraft")
check("ussr_t_80u" in ids and "sw_t_80u" not in ids,
      "Rating on the card tells T-80U (12.0) from the Swedish T 80 U (11.7)")

ROUGH = [line("TL72B3A", 305, 122, 52), line("12.0—", 319, 146, 39),
         line("Cepard", 760, 122, 45), line("8.7", 783, 146, 20), line("pard 2A4M", 430, 122, 70), line("12.3 —", 471, 146, 39),
         line("OF/A-18C", 599, 122, 61), line("12.3", 622, 146, 25)]
ids, _ = parse_cards(ROUGH, rows, T.vehicles(), T.is_nuke_carrier)
check([T.display(i) for i in ids] == ["T-72B3A", "Leopard 2A4M", "F/A-18C", "Gepard"],
      "Recovers misread names when the rating agrees: " + ", ".join(T.display(i) for i in ids))
ids, _ = parse_cards([line("125 mm gun", 300, 122, 80), line("3BM60", 480, 122, 40), line("Leopard", 640, 122, 48)],
                     rows, T.vehicles(), T.is_nuke_carrier)
check(ids == [], "Never guesses a vehicle from unrelated or partial text")
check(find_card_rows([line("100 sp", 269, 94, 42)], 1080) is None, "A single stray label is not treated as a card strip")
check(parse_br("13.0—") == 13.0 and parse_br("140") == 14.0 and parse_br("12.5") is None and parse_br("450") is None,
      "Accepts only real battle ratings")

# ---- names ----
check(T.display("ussr_2s38") == "2S38", "Strips the game's icon glyphs from vehicle names")
check(not T.is_real_vehicle("dummy_plane") and T.is_real_vehicle("ussr_t_80bvm"),
      "Ignores the placeholder vehicle reported while loading")

# ---- battle details ----
d = BattleDetails(T)
loading = Reading(NOW, "Loading")
loading.map_name, loading.mode = "American Desert", "RB"
d.observe_screen(loading, NOW)
d.begin_battle(NOW + 8)
check(d.map_name == "American Desert" and d.mode == "RB", "Map from the loading screen is known the moment the battle starts")
d.observe_vehicle("dummy_plane")
d.observe_vehicle("ussr_t_80bvm")
check(d.vehicle_text(200) == "Played: T-80BVM", "Before the lineup is seen, shows the vehicles actually played")
resp = Reading(NOW + 10, "In battle")
resp.respawn_screen = True
resp.lineup = ["ussr_t_72b3_2017", "ussr_t_80bvm", "ussr_t_90m_2020", "ussr_2s38"]
resp.lineup_top_br = 13.3
d.observe_screen(resp, NOW + 11)
check(d.vehicle_text(200) == "Lineup: T-72B3A, T-80BVM, T-90M, 2S38", "Shows the lineup read from the respawn screen")
check(d.battle_rating() == 13.3, "Battle rating is the top rating of the lineup")
part = Reading(NOW + 14, "In battle")
part.respawn_screen = True
part.lineup = ["ussr_t_80bvm", "ussr_2s38"]
part.lineup_top_br = 13.3
d.observe_screen(part, NOW + 15)
check(d.vehicle_text(200) == "Lineup: T-72B3A, T-80BVM, T-90M, 2S38",
      "A reading with cards hidden behind a tooltip does not shrink the lineup")
d.observe_vehicle("mig_29smt_9_19")
check(d.vehicle_text(200) == "Lineup: T-72B3A, T-80BVM, T-90M, 2S38, MiG-29SMT (9-19)",
      "A vehicle you actually spawn is always included")
check(d.vehicle_text(30) == "Lineup: T-72B3A, T-80BVM +3", "Long lineups are shortened with a count: " + d.vehicle_text(30))
placed = Reading(NOW + 20, "In battle")
placed.placement = 4
d.observe_screen(placed, NOW + 21)
check(d.placement == 4, "Keeps the team place seen on the scoreboard")
d.end_battle()
results = Reading(NOW + 30, "")
results.map_name = "Sinai"
results.mode = "RB"
d.observe_screen(results, NOW + 31)
d.begin_battle(NOW + 40)
check(d.map_name is None and d.placement is None and d.vehicle_text(200) is None,
      "Nothing from the previous battle leaks into the next one")
unknown = Reading(NOW + 45, "In battle")
unknown.map_name = "Qwerty Hills"
d.observe_screen(unknown, NOW + 46)
check(d.map_name is None, "An unknown map name is not trusted after a single reading")
d.observe_screen(unknown, NOW + 48)
check(d.map_name == "Qwerty Hills", "...but is accepted once read the same way twice (new maps still work)")

# ---- formatting and window titles ----
check(format_duration(20) == "1m" and format_duration(125 * 60) == "2h 05m", "Formats play time")
check(list_text("Lineup: ", ["A"], 3) is None, "Gives up rather than cut a single name")
check(window_state_from_title("War Thunder (DirectX 12, 64bit) - In battle") == "In battle", "Reads the state from the window title")
check(window_state_from_title("War Thunder (DirectX 12, 64bit)") == "", "A bare game title means the hangar")
check(window_state_from_title("Safari") is None, "Other windows are not the game")

print("%d checks passed." % passed)
