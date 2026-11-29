"""Act 1, mission 5: Border Brawl, on the owner's map (1.5 Border Brawl - Proposed.dat, 2026-11-25): writes 1.5 Border Brawl.dat.

Run: python3 build_m5.py <repo root>. Keeps the owner's map; sets the units the script spawns aside (spawned by triggers at
the tiles the owner placed them on), swaps the Blakian units to their kinds, names those the script uses, and writes the
script. North is up the screen (y down). The river is the border; the bridge (0,-4) is the crossing; the village (0,1) is
the bandit camp."""
import sys, json, copy
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from patch import *
import unity_dat

ROOT = sys.argv[1]
SCEN = ROOT + "/Assets/Resources/Campaign/Scenarios/"
SRC, OUT = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.abspath(__file__)), "maps", "1.5-proposed.dat"), SCEN + "1.5 Border Brawl.dat"   # (the owner's proposed map, kept here: deleted from the repo once adopted)
d = json.load(open(SRC))
US, JORI, BLAKIA = 0, 112, 113
HUMAN = US   # (by id: three sides, and the bandits' AI must never read as the player)
TEAM_US, TEAM_JORI, TEAM_BLAKIA = 1, 2, 2          # Jori and the bandits work together until he turns on them
OUR_HQ, JORI_HQ, BLAKIA_HQ = (-8, 8), (8, 0), (0, -8)
CAMP, BRIDGE = (0, 1), (0, -4)
ROCKETS_AT, ROCKETS_VIEW = (2, 3), (1, 2)          # Jori's rockets; between them and the camp bandit at (1,0)
ZOOM_WIDE = 22                                     # a step out from the close-ups (17): a scene with two ends
OVER_BRIDGE = (0, -5)                             # the north end: within 1 of it is the bridge and the bank beyond
FOREST, MOUNTAIN = (-5, 3), (-6, 3)             # the sight lesson's tiles (probed: Alpha reaches the forest on turn 1, the mountain from it on turn 2)
PERCH = (-3, 5)                                   # the bandit on the mountain (artillery lesson)
ATTACK_FROM = (-4, 5)                             # where the grunt attacks it from
ALCOVE = (-3, 4)                                  # among three mountains: a unit there cannot fall back from (-4,4)
PIN_FROM = (-4, 4)
BIG_GUN_AT = (-2, -1)                             # where the owner put the Blakian tank
PIN_TANK_AT = (-6, 6)

def dist(a, b): return max(abs(a[0] - b[0]), abs(a[1] - b[1]), abs((a[0] + a[1]) - (b[0] + b[1])))
def screen_y(x, y):
    z = -x - y; j = z + (x - (x & 1)) // 2
    return j * 6.5 - (3.25 if x % 2 == 0 else 0)
# Jori's road north to the bridge broken up by pine and grass (owner): his column is slowed by the ground.
SLOW = {(7, 0): "Grassland", (5, -1): "Grassland", (5, -2): "Pine", (5, -3): "Grassland", (4, -3): "Pine", (2, -3): "Grassland", (4, 0): "Pine"}
for t in d["tiles"]:
    if (t["x"], t["y"]) in SLOW: assert t["terrain"] == "Road"; t["terrain"] = SLOW[(t["x"], t["y"])]
terrain = {(t["x"], t["y"]): t["terrain"] for t in d["tiles"]}
assert terrain[BRIDGE] == "Bridge" and terrain[PERCH] == "Mountains" and terrain[ALCOVE] == "Road" and terrain[FOREST] == "Pine" and terrain[MOUNTAIN] == "Mountains"
for m in ((-2, 4), (-2, 3), (-3, 5)): assert terrain[m] == "Mountains", m

# ---------------------------------------------------------------- sides
d["players"] = [
    {"personal_name": "OPFOR", "id": US, "displayColor": {"r": 1.0, "g": 0.0, "b": 0.0, "a": 1.0}, "factionName": "Federation", "AI": False,
     "aiProfile": "", "factionLocked": True, "money": 0, "eliminated": False, "eliminable": True, "team": TEAM_US, "bystander": False},
    {"personal_name": "BLUE (Jori)", "id": JORI, "displayColor": {"r": 0.0, "g": 0.5294118, "b": 1.0, "a": 1.0}, "factionName": "Federation", "AI": True,
     "aiProfile": "Jori", "factionLocked": True, "money": 0, "eliminated": False, "eliminable": False, "team": TEAM_JORI, "bystander": False},
    {"personal_name": "Blakia", "id": BLAKIA, "displayColor": {"r": 0.55, "g": 0.275, "b": 0.0, "a": 1.0}, "factionName": "", "AI": True,
     "aiProfile": "", "factionLocked": True, "money": 0, "eliminated": False, "eliminable": False, "team": TEAM_BLAKIA, "bystander": False},
]
d.update({"active": 0, "day": 0, "purchases": "off", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "off", "allies": "on",
          "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})

# ---------------------------------------------------------------- units: kinds, names, who starts on the board
KIND = {"Rebel": "Bandit", "Grunt Guerilla Variant": "Grunt Union Variant", "Quad Cannon": "Gunner Anti Air",
        "Supplies Cache": "Supplies", "Tank Rebel Variant": "Tank Rebel Variant"}
def kind(u): return u["gameobject_name"].replace("(Clone)", "").strip()
NORTH = {(-1, -6), (1, -7), (1, -8), (-1, -7), (-2, -6), (2, -8)}         # over the river: spawned on the approach
JORI_PARTY = {(1, 1), (3, 1), (2, 3)}                                     # at the camp from the start (in the fog); the (1,1) grunt stands on the camp
OUR_LATER = {(-7, 8), (-6, 7), (-8, 6), (-8, 7), (-8, 8)}                 # after the sight lesson
NAMES = {(-7, 6): "Alpha", (-7, 7): "Bravo", (-6, 8): "OPFOR Battery", (-7, 8): "OPFOR Recon", (-6, 7): "OPFOR Truck",
         (-8, 6): "OPFOR Supplies 1", (-8, 7): "OPFOR Supplies 2", (-8, 8): "OPFOR Tank",
         PERCH: "Mountain Bandit", (1, 0): "Camp Bandit", (1, 1): "Blue 1", (3, 1): "BLUE Supplies", (2, 3): "BLUE Rockets",
         BIG_GUN_AT: "Blakian Tank", (1, -8): "Blakian AA",
         (6, 0): "BLUE Recon", (7, 0): "BLUE APC", (7, -1): "BLUE Tank 1", (8, -2): "BLUE Tank 2", (8, -1): "BLUE Truck",
         (7, 1): "BLUE Battery", (8, 0): "Blue 3", (6, 2): "Blue 4", (6, 1): "Blue 5", (5, 3): "Blue 6", (5, 2): "BLUE Supplies 2", (5, 1): "BLUE Supplies 3"}
units, later = [], {"north": [], "jori": [], "ours": [], "big gun": []}
for u in d["units"]:
    xy = (u["x"], u["y"])
    u = copy.deepcopy(u)
    k = kind(u)
    if u["owner_id"] == BLAKIA: k = KIND.get(k, k)
    u["gameobject_name"] = k + "(Clone)"
    u["personalName"] = NAMES.get(xy, u["personalName"])
    if xy == (1, 0): u["owner_id"] = JORI        # with Jori's men at the camp: his, until he turns on them
    if xy in NORTH: later["north"].append((k, xy, u["personalName"]))
    elif xy == BIG_GUN_AT: later["big gun"].append((k, xy, u["personalName"]))
    elif u["owner_id"] == JORI and xy not in JORI_PARTY and xy != (1, 0): later["jori"].append((k, xy, u["personalName"]))
    elif xy in OUR_LATER: later["ours"].append((k, xy, u["personalName"]))
    else: units.append(u)
# The blue grunt (owner's, placed beside it for reference) stands on the camp: one grunt there, not two.
g = next(u for u in units if u["personalName"] == "Blue 1")
g.update({"x": CAMP[0], "y": CAMP[1], "z": -CAMP[0] - CAMP[1]})
d["units"] = units
occupied = {(u["x"], u["y"]) for u in units}
assert len(occupied) == len(units)
def spawns(group, side, ready=True):
    out = []
    for k, xy, n in later[group]:
        sp = spawn(side, k.replace(" Federation Variant", ""), xy, n, ready=ready)
        out.append(sp)
    return out

T = []
def add(t): T.append(t); return t
JORI_TURN = "Jori's turn now"; BLAKIA_TURN = "Blakia's turn now"

# ---------------------------------------------------------------- named conditions
add(part(JORI_TURN, DayReached, Side=JORI, Value=0))
add(part(BLAKIA_TURN, DayReached, Side=BLAKIA, Value=0))
add(part("Jori advances", AfterTrigger, AfterTrigger="5.12 Full advance"))
add(part("Perch bandit killed", UnitKilled, Side=BLAKIA, UnitTag="Mountain Bandit"))
add(part("Perch bandit spotted", UnitSpotted, Side=BLAKIA, UnitTag="Mountain Bandit", SeenBy=HUMAN))
add(part("Ours near the bridge", UnitsInArea, Side=HUMAN, **area(BRIDGE, 3)))
add(part("Jori near the bridge", UnitsInArea, Side=JORI, **area(BRIDGE, 3)))
add(part("We are out", UnitsAtMost, Side=HUMAN, Value=0))
add(part("Our HQ taken", BuildingCaptured, Side=BLAKIA, BuildingKind="HQ", **area(OUR_HQ)))
add(part("Our supplies killed", UnitKilled, Side=HUMAN, UnitKind="Supplies", KilledBy=BLAKIA))
add(part("Our truck killed", UnitKilled, Side=HUMAN, UnitKind="Truck", KilledBy=BLAKIA))
add(part("Camp taken", BuildingCaptured, Side=HUMAN, **area(CAMP)))
add(part("Camp destroyed", BuildingDestroyed, **area(CAMP)))
add(part("Our seventh turn", TurnStarted, Side=HUMAN, Count=7))
add(part("Jori not found", NoneOf, Parts=["5.9 Jori's units", "5.9a The exhibition bandits"]))
add(part("Pin tank hit it", UnitDamaged, Side=BLAKIA, UnitTag="Blakian Tank", Value=6))

# ---------------------------------------------------------------- the end: lose (the only way), the bridge (a win whoever takes it)
add(trigger("S3 Catastrophe", AnyOf, [say(
    ("Anna", "This is a catastrophe. You've allowed an international incident. Pull back now and we might be able to mitigate the damage.")),
    {"Type": Lose, "Side": HUMAN}], Parts=["We are out", "Our HQ taken"]))
add(trigger("5.20 Bridge ours", AllOf, [*disable("5.21 Bridge Jori's"), cam_tile(BRIDGE), say(
    ("Opfor Soldier", "We've secured the bridge!"),
    ("Jori", "What?! No! I was so close!"),
    ("Blakian Elder", "They're crossing the bridge! It's an invasion! Kill them all!"),
    ("Anna", "Wait! That's not what's happening!"),
    ("Opfor Soldier", "We're under attack!"),
    ("Jori", "There's no time to debate! Secure the bridgehead!")),
    say(("", "Objective: Destroy the Blakian forces or capture their HQ.")), {"Type": SetAIObjective, "Side": JORI, "TileX": OVER_BRIDGE[0], "TileY": OVER_BRIDGE[1], "On": True}], Parts=["Bridge reached by us", "Jori advances"]))
add(part("Bridge reached by us", UnitsInArea, Side=HUMAN, **area(OVER_BRIDGE, 1)))   # on the bridge or just over it (a unit driving over never stands on it)
add(trigger("5.21 Bridge Jori's", AllOf, [*disable("5.20 Bridge ours"), cam_tile(BRIDGE), say(
    ("Jori", "Hah! The bridge is mine! On to Blakia!")),
    say(("", "Objective: Destroy the Blakian forces or capture their HQ.")), {"Type": SetAIObjective, "Side": JORI, "TileX": BLAKIA_HQ[0], "TileY": BLAKIA_HQ[1], "On": True}], Parts=["Bridge reached by Jori", "Jori advances"]))
add(part("Bridge reached by Jori", UnitsInArea, Side=JORI, **area(OVER_BRIDGE, 1)))

add(part("Blakia wiped out", UnitsAtMost, Side=BLAKIA, Value=0))
add(part("Over the river came", AfterTrigger, AfterTrigger="5.14 The border"))
add(part("Blakia beaten", AllOf, Parts=["Blakia wiped out", "Over the river came"]))
add(part("Their HQ ours", BuildingCaptured, Side=HUMAN, BuildingKind="HQ", **area(BLAKIA_HQ)))
add(part("Their HQ Jori's", BuildingCaptured, Side=JORI, BuildingKind="HQ", **area(BLAKIA_HQ)))
add(trigger("5.22 Area secured", AnyOf, [{"Type": Win, "Side": HUMAN}], Parts=["Blakia beaten", "Their HQ ours", "Their HQ Jori's"]))

def north_of_river():
    """Land over the river: in each column, above its water (the edge columns, with none, as their neighbours)."""
    top = {}
    for (x, y), t in terrain.items():
        if t in ("Water", "Shallows", "Bridge"): top[x] = min(top.get(x, 99), y)
    xs = sorted({x for x, _ in terrain})
    for x in xs:
        if x not in top: top[x] = top[min((k for k in top), key=lambda k: abs(k - x))] + (1 if x < 0 else 0)
    return sorted(xy for xy in terrain if xy[1] < top[xy[0]] and terrain[xy] not in ("Water", "Shallows"))
NORTH_LAND = north_of_river()
assert all(screen_y(*xy) > screen_y(*CAMP) for xy in NORTH_LAND), "the north bank flood leaked south"
def cover(tiles):
    left, out = set(tiles), []
    while left:
        best = None
        for c in tiles:
            for r in (2, 1, 0):
                a_ = {xy for xy in terrain if dist(xy, c) <= r}
                if not a_ <= set(tiles): continue
                gain = len(a_ & left)
                if best is None or gain > best[0]: best = (gain, c, r)
                break
        out.append((best[1], best[2])); left -= {xy for xy in terrain if dist(xy, best[1]) <= best[2]}
    return out
OVER = cover(NORTH_LAND)
for i, (c, r) in enumerate(OVER): add(part("Over the river %d" % (i + 1), UnitsInArea, Side=HUMAN, **area(c, r)))
add(part("We crossed", AnyOf, Parts=["Over the river %d" % (i + 1) for i in range(len(OVER))]))
add(trigger("5.23 Invaded", AllOf, [say(
    ("Anna", "You just invaded Blakia! I'm terminating your command.")), {"Type": Lose, "Side": HUMAN}], Parts=["We crossed", "Jori not found"]))

# ---------------------------------------------------------------- the start
add(trigger("Briefing: the camp", Briefing, [mark_tile("camp", CAMP, "Bandit Camp"), cam_tile(CAMP, 0.6)]))   # (marked, not revealed: Jori's men there are the surprise)
# His men at the camp keep still until found, and are fed meanwhile (cut off from his HQ they would starve).
add(trigger("Jori waits", TurnStarted, [hold(JORI, ""), *[{"Type": SetStat, "UnitSide": JORI, "UnitTag": "", "Stat": s, "Value": 99, "Mode": 0} for s in (1, 2, 3)]],
    Side=JORI, Repeat=True))
add(trigger("Perch holds", TurnStarted, [hold(BLAKIA, "Mountain Bandit")], Side=BLAKIA, Repeat=True))   # until the artillery lesson
add(trigger("5.1 Blakian soil", LevelStart, [
    {"Type": ProtectGround, "TileX": BRIDGE[0], "TileY": BRIDGE[1], "Radius": 0, "On": True},
    say(("", "Objective: Destroy the Bandit Camp or capture it.")),
    cam_unit("Alpha"), say(
    ("Anna", "We're on Blakian soil, so be careful. We don't know what's out there. Units that are on low elevation cannot see into the forests and hills past the first tile.")),
    cam_tile(FOREST), mark_unit("alpha", "Alpha", "Click me"), *enable("5.2 Alpha selected", "5.2 Off the mark")]))
# Sight: into the woods, then up the mountain (a turn later: a squad climbs a mountain only from beside it).
add(trigger("5.2 Alpha selected", UnitSelected, [unmark("alpha"), mark_tile("forest", FOREST, "Move here"), *enable("5.3 In the woods")],
    enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="Alpha"))
add(trigger("5.3 In the woods", UnitEnters, [unmark("forest"), *disable("5.2 Off the mark", "5.2 Off the mark again"), say(
    ("Anna", "Good, now you can see into the forest.")),
    *reset("Sight turn"), *enable("Sight turn", "5.3b Next turn")], enabled=False, Side=HUMAN, UnitTag="Alpha", **area(FOREST)))
# (Turn 2: the squad in the woods is fresh and beside the mountain. After the pin lesson's opening, when both start this turn.)
# (Not in the middle of the pin lesson: once it is over, the same turn. The tank's lesson is never cut into.)
add(part("Sight turn", TurnStarted, Side=HUMAN, Count=1))
add(part("Not pinning", NoneOf, Parts=["Pinning"]))
add(part("Pinning", AllOf, Parts=["Pin lesson began", "Pin lesson not over"]))
add(part("Pin lesson began", AfterTrigger, AfterTrigger="5.8c Pin him"))
add(part("Pin lesson not over", NoneOf, Parts=["Pin lesson taught", "Pin lesson missed"]))
add(part("Pin lesson taught", AfterTrigger, AfterTrigger="5.8f Pinned"))
add(part("Pin lesson missed", AfterTrigger, AfterTrigger="5.8j Pin lesson missed"))
SIGHT_2 = trigger("5.3b Next turn", AllOf, [cam_tile(MOUNTAIN), mark_tile("mountain", MOUNTAIN, "", look="Highlight"), say(
    ("Anna", "Your unit in the forest could see even further from up on that mountain."),
    ("Anna", "Climbing a mountain costs a grunt his whole move, so he has to start his turn right beside it. Take him up.")),
    unmark("mountain"), mark_unit("alpha", "Alpha", "Click me"), *enable("5.3c Alpha again")], enabled=False, Parts=["Sight turn", "Not pinning", "Our turn now"])
add(trigger("5.3c Alpha again", UnitSelected, [unmark("alpha"), unmark("again"), mark_tile("mountain", MOUNTAIN, "Move here"), *enable("5.4 High ground", "5.3 Off the mark")],
    enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="Alpha"))
add(trigger("5.4 High ground", UnitEnters, [unmark("mountain"), *disable("5.3 Off the mark", "5.3 Off the mark again"), say(
    ("Anna", "Notice how you can see further from the high ground. Use the terrain to your advantage.")),
    ], enabled=False, Side=HUMAN, UnitTag="Alpha", **area(MOUNTAIN)))

ALPHA_START, BRAVO_START = (-7, 6), (-7, 7)
def two_strikes(step, who, back_to, lesson_on, lesson_off, then, armed_by):
    """who moved anywhere but the marked tile while lesson_on waits: once put back to try again, then let be (then: what comes next anyway)."""
    first, second = step + " Off the mark", step + " Off the mark again"
    add(trigger(first, UnitMoved, [*disable(*lesson_off), unmark(), say(
        ("Anna", "What are you doing? I said move him to the marked tile! Back where you started. Try again.")),
        {"Type": Place, "UnitSide": HUMAN, "UnitTag": who, "TileX": back_to[0], "TileY": back_to[1], "ReadyToAct": True},
        mark_unit("again", who, "Click me"), *reset(*lesson_on), *enable(*lesson_on, second)],
        enabled=False, Side=HUMAN, UnitTag=who, OutsideArea=True, **armed_by))
    add(trigger(second, UnitMoved, [*disable(*lesson_off, *lesson_on), unmark(), say(
        ("Anna", "Fine. Do it your way.")), *then], enabled=False, Side=HUMAN, UnitTag=who, OutsideArea=True, **armed_by))
    return first

# ---------------------------------------------------------------- the bandits: the one on the mountain (artillery, then a squad)
add(trigger("5.5 Enemy spotted", AllOf, [cam_unit("Mountain Bandit"), say(
    ("Opfor Soldier", "Enemy spotted!"),
    ("Anna", "He's on a mountain, so he's well dug in. Use your artillery to suppress him.")),
    mark_unit("battery", "OPFOR Battery", "Click me"), *enable("5.6 Battery selected", "5.7k Gunned down")], Parts=["Perch bandit spotted", "Perch alive"]))
add(part("Perch alive", NoneOf, Parts=["Perch bandit killed"]))
add(trigger("5.6 Battery selected", UnitSelected, [unmark("battery"), mark_unit("perch", "Mountain Bandit", "Fire"), *enable("5.7 Suppressed")],
    enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="OPFOR Battery"))
add(trigger("5.7 Suppressed", AllOf, [unmark("perch"), say(
    ("Anna", "Now that he's suppressed, attack him with an infantry unit.")),
    mark_unit("bravo", "Bravo", "Click me"), *enable("5.7b Bravo selected")], enabled=False, Parts=["Perch hit", "Perch alive"]))
add(part("Perch hit", UnitDamaged, Side=BLAKIA, UnitTag="Mountain Bandit", Value=6))
add(trigger("5.7b Bravo selected", UnitSelected, [unmark("bravo"), unmark("again"), mark_tile("from", ATTACK_FROM, "Move here"), *enable("5.7c Beside him", "5.7 Off the mark")],
    enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="Bravo"))
add(trigger("5.7c Beside him", MoveProposed, [unmark("from"), mark_unit("perch", "Mountain Bandit", "Attack"), *disable("5.7k Gunned down"), *reset("Perch hit again"), *enable("5.8 Hit while suppressed", "5.7x Moved, no attack")],
    enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="Bravo", **area(ATTACK_FROM)))
add(part("Perch hit again", UnitDamaged, Side=BLAKIA, UnitTag="Mountain Bandit", Value=6))
add(part("Bravo spent", UnitSpent, Side=HUMAN, UnitTag="Bravo"))
add(part("Bravo beside him", UnitsInArea, Side=HUMAN, UnitTag="Bravo", **area(ATTACK_FROM)))
add(part("Our turn now", DayReached, Side=HUMAN, Value=0))
add(part("Perch not hit again", NoneOf, Parts=["Perch hit again", "Perch bandit killed"]))
# The move confirmed beside him without the attack (a second click on the tile ends the squad's turn): he may act again.
add(trigger("5.7x Moved, no attack", AllOf, [{"Type": Ready, "UnitSide": HUMAN, "UnitTag": "Bravo", "Value": 1}, mark_unit("perch", "Mountain Bandit", "Attack"), say(
    ("Anna", "Oops! You confirmed the move instead of attacking. Click him again, then the bandit."))],
    enabled=False, Parts=["Bravo spent", "Bravo beside him", "Perch not hit again", "Our turn now"]))
add(trigger("5.7k Gunned down", UnitKilled, [unmark(), *disable("5.6 Battery selected", "5.7 Suppressed", "5.7b Bravo selected", "5.7 Off the mark", "5.7 Off the mark again"),
    cam_tile(PERCH), mark_tile("perchhl", PERCH, "", look="Highlight"), say(("Anna", "He's down. Now we need to secure the high ground and see what he saw.")), unmark("perchhl"),
    *enable("5.7m Climb: Bravo", "5.7m Climb: Alpha", "5.7m Nobody beside")],
    enabled=False, Side=BLAKIA, UnitTag="Mountain Bandit"))
# (A grunt beside the mountain, on our turn: now, or once one gets there. Bravo first, Alpha if Bravo is not beside it.)
add(part("Bravo by the perch", UnitsInArea, Side=HUMAN, UnitTag="Bravo", **area(PERCH, 1)))
add(part("Alpha by the perch", UnitsInArea, Side=HUMAN, UnitTag="Alpha", **area(PERCH, 1)))
add(part("Bravo not by the perch", NoneOf, Parts=["Bravo by the perch"]))
add(part("Nobody by the perch", NoneOf, Parts=["Bravo by the perch", "Alpha by the perch"]))
add(part("Perch taken", UnitsInArea, Side=HUMAN, **area(PERCH)))
add(part("Perch not taken", NoneOf, Parts=["Perch taken"]))
for who, extra in (("Bravo", []), ("Alpha", ["Bravo not by the perch"])):
    other = "Alpha" if who == "Bravo" else "Bravo"
    add(trigger("5.7m Climb: " + who, AllOf, [*disable("5.7m Climb: " + other, "5.7m Nobody beside"), cam_unit(who), mark_unit("climber", who, "Click me"), say(
        ("Anna", "Select this grunt.")), *enable("5.7n Climber selected: " + who)],
        enabled=False, Parts=[who + " by the perch", "Our turn now", "Perch not taken"] + extra))
    add(trigger("5.7n Climber selected: " + who, UnitSelected, [unmark("climber"), mark_tile("climb", PERCH, "Move here"), say(
        ("Anna", "Now move him up onto the mountain.")), *enable("5.7o On the perch", "5.7o Off the perch: " + who)],
        enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag=who))
    add(trigger("5.7o Off the perch: " + who, UnitMoved, [unmark(), *disable("5.7o On the perch", "5.7n Climber selected: " + who), say(
        ("Anna", "What are you doing? I said the mountain! Fine. We'll do without the high ground.")),
        ], enabled=False, Side=HUMAN, UnitTag=who, OutsideArea=True, **area(PERCH)))
add(trigger("5.7m Nobody beside", AllOf, [cam_tile(PERCH), say(
    ("Anna", "Get a grunt right beside his mountain. Climbing it costs a grunt his whole move, so he has to start his turn next to it."))],
    enabled=False, Parts=["Nobody by the perch", "Our turn now", "Perch not taken"]))
add(trigger("5.7o On the perch", UnitEnters, [unmark("climb"), *disable("5.7o Off the perch: Bravo", "5.7o Off the perch: Alpha"), say(
    ("Anna", "Good. From up there you can see much further."))], enabled=False, Side=HUMAN, **area(PERCH)))
add(trigger("5.8 Hit while suppressed", AnyOf, [unmark("perch"), *disable("5.7 Off the mark", "5.7 Off the mark again", "5.7x Moved, no attack"), say(
    ("Anna", "Because we suppressed him, he could only fire back at half strength: his grey pips can't shoot until his side's next turn.")),
    ], enabled=False, Parts=["Perch hit again", "Perch bandit killed"]))
# (Still standing after the squad's attack: he calls for help, there and then.)
add(trigger("5.8a Big guns called", AllOf, [cam_unit("Mountain Bandit"), say(
    ("Mountain Bandit", "Aw crap, the Blue Sun is here! Get the big guns!"))], Parts=["Perch lesson done", "Perch alive"]))
# Its friends answer with a tank: into the alcove beside the squad that killed it, on their turn.
add(trigger("5.8b The big guns", AllOf, [
    spawn(BLAKIA, "Tank Rebel Variant", CAMP, "Blakian Tank", out_of_sight=True),   # (in the fog by their camp: it drives in)
    dict(order_to(BLAKIA, "Blakian Tank", ALCOVE), Force=True), {"Type": Wait, "Seconds": 0.5, "UntilStill": True},
    cam_tile(ALCOVE),   # (the camera where it fires, once it is there)
    {"Type": Ready, "UnitSide": BLAKIA, "UnitTag": "Blakian Tank", "Value": 1},   # (the drive in was the script's: it still fires this turn)
    {"Type": Order, "UnitSide": BLAKIA, "UnitTag": "Blakian Tank", "TargetSide": HUMAN, "FromTile": True, "TileX": ALCOVE[0], "TileY": ALCOVE[1]},
    {"Type": Wait, "Seconds": 0.5, "UntilStill": True},
    cam_unit("Blakian Tank"), say(("Anna", "An old tank?! It might be obsolete but it's still deadly. I didn't know the bandits had those in the area.")),
    *disable("Perch holds"), {"Type": Ready, "UnitSide": BLAKIA, "UnitTag": "Mountain Bandit", "Value": 1}, *enable("5.8c Pin him")], Parts=["Perch lesson done", BLAKIA_TURN]))
# (The Blakian turn after the squad's attack, or after the bandit fell to the guns first.)
add(part("Perch lesson done", AnyOf, Parts=["Perch lesson taught", "Perch lesson cut short"]))
add(part("Perch lesson taught", AfterTrigger, AfterTrigger="5.8 Hit while suppressed"))
add(part("Perch lesson cut short", AfterTrigger, AfterTrigger="5.7k Gunned down"))
add(trigger("5.8c Pin him", TurnStarted, [
    spawn(HUMAN, "Tank", PIN_TANK_AT, "Pin Tank"), cam_unit("Pin Tank"), say(
    ("Anna", "If a unit cannot retreat, they take extra damage. See those mountains? If you attack from the south, there's nowhere for him to go. That means the enemy is pinned.")),
    mark_unit("pintank", "Pin Tank", "Click me"), *enable("5.8d Pin tank selected", "5.8j Pin lesson missed")], enabled=False, Side=HUMAN))
# (The turn ends without the pin: the lesson is let go, and the company comes all the same.)
add(trigger("5.8j Pin lesson missed", TurnOver, [*disable("5.8d Pin tank selected", "5.8e Pin from", "5.8f Pinned"), unmark(), say(
    ("Anna", "Never mind, then. The rest of your company is here.")), *spawns("ours", HUMAN), cam_tile(OUR_HQ), whole_map()],
    enabled=False, Side=HUMAN))
add(trigger("5.8d Pin tank selected", UnitSelected, [unmark("pintank"), mark_tile("pinfrom", PIN_FROM, "Move here"), *enable("5.8e Pin from")],
    enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="Pin Tank"))
add(trigger("5.8e Pin from", MoveProposed, [unmark("pinfrom"), mark_unit("pinned", "Blakian Tank", "Attack"), *reset("Pin tank hit it"), *enable("5.8f Pinned")],
    enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="Pin Tank", **area(PIN_FROM)))
add(trigger("5.8i Tank destroyed", UnitKilled, [cam_unit("{unit}"), say(("Mountain Bandit", "Drat!"))], Side=BLAKIA, UnitTag="Blakian Tank"))
add(trigger("5.8f Pinned", AnyOf, [unmark("pinned"), say(
    ("Anna", "Excellent. When a unit is prevented from retreating, it takes substantially more damage.")), *disable("5.8j Pin lesson missed"), *enable("5.8h Tank got away"),
    *spawns("ours", HUMAN), cam_tile(OUR_HQ), say(("Anna", "That's the end of the lesson. The rest of your company is here.")), whole_map()],
    enabled=False, Parts=["Pin tank hit it", "Big gun killed"]))
add(part("Big gun killed", UnitKilled, Side=BLAKIA, UnitTag="Blakian Tank"))
add(SIGHT_2)
# (Switched on after the pin: its move into the alcove is not counted. A move of its own after it is a getaway.)
add(trigger("5.8h Tank got away", UnitMoved, [cam_unit("{unit}"), say(
    ("Anna", "Their tank got away. It'll be back once it's healed, so be ready for it."))], enabled=False, Side=BLAKIA, UnitTag="Blakian Tank"))
two_strikes("5.2", "Alpha", ALPHA_START, ["5.2 Alpha selected"], ["5.3 In the woods"],
            [*reset("Sight turn"), *enable("Sight turn", "5.3b Next turn")], area(FOREST))
two_strikes("5.3", "Alpha", FOREST, ["5.3c Alpha again"], ["5.4 High ground"],
            [], area(MOUNTAIN))
two_strikes("5.7", "Bravo", BRAVO_START, ["5.7b Bravo selected"], ["5.7c Beside him", "5.8 Hit while suppressed", "5.7x Moved, no attack"],
            [*disable("5.7k Gunned down"), *reset("Perch hit again"), *enable("5.8 Hit while suppressed")], area(ATTACK_FROM))
add(part("Another bandit seen", UnitSpotted, Side=BLAKIA, UnitKind="Bandit", SeenBy=HUMAN, OutsideArea=True, **area(PERCH)))
add(trigger("5.8g Bandit revealed", AllOf, [cam_unit("{unit}"), mark_unit("bandit", "{unit}", "", look="Highlight"), say(
    ("Opfor Soldier", "We have them in our sights."),
    ("Anna", "There they are. Move up and eliminate them.")), unmark("bandit")], Parts=["Another bandit seen", "Perch lesson done", "Not climbing", "Not pinning", "Sight lesson over", "A fresh unit of ours"]))
# (After the mountain step: taught, or given up on. And with a unit of ours still able to move this turn.)
add(part("Sight lesson over", AnyOf, Parts=["Sight taught", "Sight given up"]))
add(part("Sight taught", AfterTrigger, AfterTrigger="5.4 High ground"))
add(part("Sight given up", AfterTrigger, AfterTrigger="5.3 Off the mark again"))
add(part("A fresh unit of ours", NoneOf, Parts=["All ours spent"]))
add(part("All ours spent", UnitsAtMost, Side=HUMAN, Value=0, ArmedOnly=True, ReadyOnly=True))
# (Not while Anna walks a grunt up the dead bandit's mountain: once he is up, strays, or the tank has come.)
add(part("Not climbing", NoneOf, Parts=["Climbing"]))
add(part("Climbing", AllOf, Parts=["Perch lesson cut short", "Climb not over"]))
add(part("Climb not over", NoneOf, Parts=["Climb over"]))
add(part("Climb over", AnyOf, Parts=["Climbed", "Strayed: Bravo", "Strayed: Alpha", "Tank came"]))
add(part("Climbed", AfterTrigger, AfterTrigger="5.7o On the perch"))
add(part("Strayed: Bravo", AfterTrigger, AfterTrigger="5.7o Off the perch: Bravo"))
add(part("Strayed: Alpha", AfterTrigger, AfterTrigger="5.7o Off the perch: Alpha"))
add(part("Tank came", AfterTrigger, AfterTrigger="5.8b The big guns"))

# ---------------------------------------------------------------- Jori's men at the camp
# (One of his own men seen: his grunt, rockets or supplies. The blue bandit alone is not one of his.)
for k in ("Grunt", "Rocket Artillery", "Supplies"):
    add(part("Jori's %s seen" % k, UnitSpotted, Side=JORI, UnitKind=k, SeenBy=HUMAN))
add(trigger("5.9 Jori's units", AnyOf, [*disable("5.9a The exhibition bandits", "5.9b Jori shown", "5.23 Invaded"), cam_unit("{unit}"), say(
    ("Anna", "Jori's units? What are they doing here?")), *enable("5.10 Rockets")], Parts=["Jori's %s seen" % k for k in ("Grunt", "Rocket Artillery", "Supplies")]))
add(trigger("5.9a The exhibition bandits", UnitSpotted, [*disable("5.9 Jori's units", "5.9b Jori shown", "5.23 Invaded"), cam_unit("{unit}"), say(
    ("Anna", "These are the bandits that attacked the exhibition!")), *enable("5.10 Rockets")], Side=JORI, UnitTag="Camp Bandit", SeenBy=HUMAN))
# (On his turn: his men act in it. Fed and still until then.)
add(trigger("5.10 Rockets", AllOf, [*disable("Jori waits"), reveal("campscene", CAMP, 1), cam_unit("Blue 1"), say(
    ("Federation Soldier", "Yeah, these are the guys."),
    ("Mountain Bandit", "So when are we getting paid, eh, pretty boy? We risked our necks for you!"),
    ("Jori", "Payment? You lot invaded federal territory. Corporal? Eliminate them."),
    ("Federation Soldier", "Yes sir.")),
    {"Type": SetTeam, "Side": JORI, "Value": TEAM_US},
    {"Type": GiveUnits, "UnitSide": JORI, "UnitTag": "Camp Bandit", "Side": BLAKIA},
    cam_tile(ROCKETS_VIEW, zoom=ZOOM_WIDE), reveal("rockets", ROCKETS_AT, 0),   # (between the rockets and the bandit: both in sight)
    {"Type": Ready, "UnitSide": JORI, "UnitTag": "", "Value": 1},
    {"Type": Order, "UnitSide": JORI, "UnitTag": "BLUE Rockets", "Target": "Camp Bandit"}, {"Type": Wait, "Seconds": 0.5, "UntilStill": True},
    {"Type": Order, "UnitSide": JORI, "UnitTag": "Blue 1", "Target": "Camp Bandit"}, {"Type": Wait, "Seconds": 0.5, "UntilStill": True},
    unreveal("campscene"), unreveal("rockets"),
    say(("Anna", "Is he mad? Using rockets this close to the border? He's trying to provoke a war!"),
        ("Jori", "It's time these Blakians were taught a lesson about crossing the Federation border. Lieutenant, full advance!")),
    *enable("5.12 Full advance")], enabled=False, Parts=[JORI_TURN]))
# (Never found by the seventh turn: the camp is shown, so they are.)
add(trigger("5.9b Jori shown", AllOf, [cam_tile(CAMP), mark_tile("camp", CAMP, "", look="Highlight"), say(
    ("Anna", "The Blakians have found us. You've spent too long in the woods chasing ghosts; I had the camp marked since the briefing.")),
    {"Type": Lose, "Side": HUMAN}], Parts=["Our seventh turn", "Jori not found"]))
add(trigger("5.12 Full advance", AfterTrigger, [
    *spawns("jori", JORI), cam_tile(JORI_HQ, zoom=ZOOM_WIDE),
    {"Type": Order, "UnitSide": JORI, "UnitTag": "Blue 3", "Target": "BLUE APC"},
    {"Type": Order, "UnitSide": JORI, "UnitTag": "Blue 5", "Target": "BLUE Truck"},
    {"Type": Order, "UnitSide": JORI, "UnitTag": "BLUE Supplies 2", "Target": "BLUE APC", "Force": True},
    {"Type": Order, "UnitSide": JORI, "UnitTag": "BLUE Supplies 3", "Target": "BLUE Truck", "Force": True},
    {"Type": Wait, "Seconds": 0.5, "UntilStill": True},
    *[order_to(JORI, n, BRIDGE) for n in ("BLUE APC", "BLUE Truck", "BLUE Tank 1", "BLUE Tank 2", "BLUE Recon")],
    {"Type": SetAIObjective, "Side": JORI, "TileX": BRIDGE[0], "TileY": BRIDGE[1], "On": True},
    {"Type": Wait, "Seconds": 0.5, "UntilStill": True},
    cam_tile(BRIDGE, zoom=ZOOM_WIDE), mark_tile("bridge", BRIDGE, "Bridge"), say(
    ("Anna", "Oh crap! He's pushing for the border! You have to beat him to it! Hurry!")),
    say(("", "Objective: Capture the bridge before Jori!")),
    *[spawn(HUMAN, k, OUR_HQ, n) for k, n in (("Grunt", "Delta"), ("Grunt", "Echo"), ("APC", "OPFOR APC"), ("Supplies", "OPFOR Supplies 3"))],
    cam_tile(OUR_HQ), mark_unit("apc", "OPFOR APC", "", look="Highlight"), say(("Anna", "I'm sending you two more squads, supplies, and an APC. It carries a squad like a truck does, but it's armored, so it can drive them right up to the fight. Catch him!")), unmark("apc"), unmark("bridge"), whole_map(),
    ], enabled=False, AfterTrigger="5.10 Rockets"))
# A truck of ours lost: a free APC in its place, every time.
add(trigger("5.24 Truck replaced", UnitKilled, [spawn(HUMAN, "APC", OUR_HQ, "Replacement APC"), cam_tile(OUR_HQ), say(
    ("Anna", "We lost a truck. Here's an APC in its place: it carries a squad like a truck, but it can take a hit."))],
    Side=HUMAN, UnitKind="Truck", Repeat=True))
add(trigger("5.25 Evidence", BuildingCaptured, [cam_tile(CAMP), say(
    ("Anna", "Good, you've captured the bandit town. I'll scour through it to get an understanding of exactly what happened.")),
    stars(1, "Secured evidence")], Side=HUMAN, **area(CAMP)))
add(part("Jori killed bandits", UnitKilled, Side=BLAKIA, KilledBy=JORI, Count=2))
add(trigger("5.13 Rogue", AllOf, [say(
    ("Jori", "We'll see what Father thinks when I've delivered Blakia to him on a silver platter!"),
    ("Anna", "He's gone rogue!"))], Parts=["Jori killed bandits", "Jori advances"]))

# ---------------------------------------------------------------- the border
add(trigger("5.14 The border", AnyOf, [*spawns("north", BLAKIA), cam_tile(BRIDGE), say(
    ("Blakian Elder", "Federation forces! You will halt your advance at once! This is your final warning!"),
    ("Jori", "Silence, you old goat! Full speed ahead!"))], Parts=["Ours near the bridge", "Jori near the bridge"]))
add(trigger("5.15 Anti air", UnitSpotted, [cam_unit("{unit}"), mark_unit("aa", "{unit}", "", look="Highlight"), say(
    ("Anna", "That's an old Anti Air Gun unit! It can move like a tank, and its primary role is AA, but it can also target infantry and soft units - and it's got 2 tile range as well! Watch out!")),
    unmark("aa")], Side=BLAKIA, UnitKind="Gunner Anti Air", SeenBy=HUMAN))
add(trigger("5.16 Anti air down", UnitKilled, [cam_unit("{unit}"), say(
    ("Anna", "I didn't think Blakia had much in the way of this kind of tech anymore."))], Side=BLAKIA, UnitKind="Gunner Anti Air"))
add(trigger("5.17 For Blakia", UnitKilled, [cam_unit("{unit}"), say(("Mountain Bandit", "For Blakia!"))], Side=JORI, KilledBy=BLAKIA))
add(trigger("5.18 No supplies", AnyOf, [cam_unit("{unit}"), say(("Mountain Bandit", "Heh, no supplies for your fancy tanks!"))],
    Parts=["Our supplies killed", "Our truck killed"]))
add(trigger("5.19 Camp ours", AllOf, [cam_tile(CAMP), say(("Anna", "Good, the camp is ours, but the main issue is Jori!"))],
    Parts=["Camp done", "Jori advances"]))
add(part("Camp done", AnyOf, Parts=["Camp taken", "Camp destroyed"]))
d["script"] = {"Version": 1, "Triggers": T}
d.update({"description": "Act 1, mission 5: Border Brawl. Sight and high ground, artillery to suppress, a unit pinned with nowhere to fall back; then a race to the bridge.",
          "winText": "The bridge is held.", "lossText": "An international incident."})
m = Mission.__new__(Mission); m.repo, m.path, m.d, m.T = ROOT, OUT, d, T
m.check()
unity_dat.write(OUT, d, ROOT)
print(len(T), "triggers;", len(d["units"]), "units on the board; spawned later:", {k: len(v) for k, v in later.items()})
