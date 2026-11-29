"""Act 1, mission 6: Into Blakia, on the owner's map (1.6 Into Blakia - Proposed.dat, 2026-11-26): writes 1.6 Into Blakia.dat.

Run: python3 build_m6.py <repo root>. Keeps the owner's map and units; the Green Cog Union's task force (placed at the west
edge for reference) is spawned by the script when it arrives. North is up the screen (y down): we come from the north
(our HQ (0,-9), Jori's (9,-12)); Blakia is south (its HQ (0,14)). The capital is the city cluster with the Int. Ops
at (0,4); the runway is (2,6). "South" is down the
screen: screen row y + x/2 (the map's middle row is 0; the Int. Ops and the mountains by it are at 4)."""
import sys, json, copy, math
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from patch import *
import unity_dat

ROOT = sys.argv[1]
SCEN = ROOT + "/Assets/Resources/Campaign/Scenarios/"
SRC, OUT = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.abspath(__file__)), "maps", "1.6-proposed.dat"), SCEN + "1.6 Into Blakia.dat"
d = json.load(open(SRC))
US, JORI, UNION, BLAKIA = 0, 112, 113, 114
HUMAN = US
OUR_HQ, JORI_HQ, BLAKIA_HQ = (0, -9), (9, -12), (0, 14)
INT_OPS, RUNWAY, CITIES = (0, 4), (2, 6), (-1, 3)
OUR_ROAD, JORI_ROAD = (3, -13), (11, -14)        # where each HQ's road leaves the map: reinforcements come in there
BUNKERS = [(-3, -2), (7, -5), (-4, 10), (5, 6)]
GUARD_ROADS = [(0, 9), (1, 9)]                     # the roads north out of the Blakian HQ
UNION_SEEN = (-13, 0)                                # the middle of the task force the owner placed
SOUTH, EAST = (0, 12), (11, 2)                     # where Blakia's last push comes from

def dist(a, b): return max(abs(a[0] - b[0]), abs(a[1] - b[1]), abs((a[0] + a[1]) - (b[0] + b[1])))
def row(xy): return xy[1] + xy[0] / 2.0          # how far south (down the screen)
terrain = {(t["x"], t["y"]): t["terrain"] for t in d["tiles"]}
for b in BUNKERS: assert terrain[b] == "Bunker", b
buildings = {(b["x"], b["y"]): b for b in d["buildings"]}
assert buildings[INT_OPS]["gameobject_name"].startswith("Int. Ops") and buildings[RUNWAY]["gameobject_name"].startswith("Runway")

# ---------------------------------------------------------------- sides
TEAM_FED, TEAM_RED = 1, 2
def side(name, pid, colour, faction, ai, profile, eliminable, team):
    p = next(x for x in d["players"] if x["id"] == pid)
    p.update({"personal_name": name, "AI": ai, "aiProfile": profile, "eliminable": eliminable, "team": team, "factionName": faction, "money": 0})
side("OPFOR", US, None, "Federation", False, "", True, TEAM_FED)
side("BLUE (Jori)", JORI, None, "Federation", True, "Jori All In", False, TEAM_FED)     # (all in on the runway: no reserve, no spreading)
side("Union Strikeforce", UNION, None, "Union", True, "", False, TEAM_RED)       # (no units until it arrives: never out of the game)
side("Blakia", BLAKIA, None, "", True, "Blakia", False, TEAM_RED)                       # (home ground: plays without the fog.
# No faction, as in 1.5: a faction would swap its kit for that faction's own versions as the map loads.)
d.update({"active": US, "day": 0, "purchases": "off", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "off", "allies": "on",
          "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})

# ---------------------------------------------------------------- units
def kind(u): return u["gameobject_name"].replace("(Clone)", "").strip()
# Blakia's own kit (as in 1.5): bandits, Union-issue grunts, its anti-air and supplies.
KIND = {"Rebel": "Bandit", "Grunt Guerilla Variant": "Grunt Union Variant", "Quad Cannon": "Gunner Anti Air", "Supplies Cache": "Supplies",
        "Recon Technical Variant": "Recon Union Variant"}
BLAKIAN = {"Rebel": "Bandit", "Grunt": "Grunt Union Variant", "Conscript": "Conscript Union Variant", "IFV": "IFV Union Variant",
           "Tank": "Tank Rebel Variant", "Recon": "Recon Union Variant", "Supplies": "Supplies"}
def blakian(k): return BLAKIAN.get(k, k)   # (a spawn's kind: no faction to pick its version)
NAMES = {(1, 1): "Blakian Rockets", (-1, -10): "OPFOR Rockets", (0, -11): "OPFOR IFV 1", (0, -9): "OPFOR IFV 2"}
for i, b in enumerate(BUNKERS): NAMES[b] = "Bunker Guard %d" % (i + 1)
union_force, guard, units = [], [], []
for u in d["units"]:
    u = copy.deepcopy(u)
    xy = (u["x"], u["y"])
    if xy in NAMES: u["personalName"] = NAMES[xy]
    if u["owner_id"] == UNION:
        if kind(u) != "Fighter": union_force.append((kind(u), xy))   # (no air of ours in theatre: no fighter of theirs either)
        continue
    if u["owner_id"] == BLAKIA and kind(u) in KIND: u["gameobject_name"] = KIND[kind(u)] + "(Clone)"
    # (The fighting units the owner placed by the Blakian HQ are the republican guard: off the board until it is called.)
    # (With the grunts, their supplies and their APCs the owner placed west of it.)
    if u["owner_id"] == BLAKIA and (dist(xy, BLAKIA_HQ) <= 4 and kind(u).split()[0] in ("Tank", "Artillery", "Gunner", "APC", "IFV", "Grunt")
                                    or -6 <= xy[0] <= -4 and 12 <= xy[1] <= 14 and kind(u).split()[0] in ("APC", "Grunt", "Supplies")):
        guard.append((kind(u), xy)); continue
    units.append(u)
# The supplies laid beside each Blakian truck ride in it from the start (one each: the owner's pairs).
used = set()
for i, s in enumerate(units):
    if s["owner_id"] != BLAKIA or kind(s) != "Supplies": continue
    near = [j for j, u in enumerate(units) if j not in used and u["owner_id"] == BLAKIA and kind(u) == "Truck" and dist((u["x"], u["y"]), (s["x"], s["y"])) == 1]
    if not near: continue
    j = near[0]; used.add(j)
    s.update({"x": units[j]["x"], "y": units[j]["y"], "z": units[j]["z"], "transporterIndexPlusOne": j + 1})
print("Blakian supplies aboard trucks:", len(used))
d["units"] = units
# Jori's squads ride: his APCs, IFVs and recons filled with infantry, his trucks with supplies (no transport carries
# both: his AI unloads everything from a mixed one), one supply left to walk. Named here, boarded by 6.4 on his first turn.
def room(k): return {"APC": 2, "Truck": 2, "IFV": 1, "Recon": 1}.get(k.replace(" Federation Variant", ""), 0)
def carries(k): return "Supplies" if k.startswith("Truck") else "Grunt"
jori_rides, n_t, n_s = [], 0, 0
for u in units:
    if u["owner_id"] == JORI and room(kind(u)): n_t += 1; u["personalName"] = "BLUE Ride %d" % n_t
squads = [u for u in units if u["owner_id"] == JORI and kind(u).startswith("Grunt")]
for u in squads: n_s += 1; u["personalName"] = "BLUE Squad %d" % n_s
loads = [u for u in units if u["owner_id"] == JORI and kind(u).startswith("Supplies")]
for i, u in enumerate(loads): u["personalName"] = "BLUE Supplies %d" % (i + 1)
free = {"Grunt": list(squads), "Supplies": list(loads)}
walking_load = max(loads, key=lambda s: dist((s["x"], s["y"]), JORI_ROAD)) if loads else None   # (the one that walks: the farthest back)
if walking_load: free["Supplies"].remove(walking_load)
for u in [u for u in units if u["owner_id"] == JORI and room(kind(u))]:
    at, pool = (u["x"], u["y"]), free[carries(kind(u))]
    for _ in range(room(kind(u))):
        if not pool: break
        s = min(pool, key=lambda s: dist((s["x"], s["y"]), at))
        pool.remove(s); jori_rides.append((s["personalName"], u["personalName"]))
free, free_loads = free["Grunt"], free["Supplies"] + ([walking_load] if walking_load else [])
print("Jori's rides:", len(jori_rides), "; squads walking", len(free), ", supplies walking", len(free_loads))
assert len({(u["x"], u["y"]) for u in units if not u["transporterIndexPlusOne"]}) == len([u for u in units if not u["transporterIndexPlusOne"]])

T = []
def add(t): T.append(t); return t
def say_obj(text): return say(("", "Objective: " + text))   # (no speaker: the objective, as it changes)
def near(name, who, xy, r): return part(name, UnitsInArea, Side=who, **area(xy, r))
def band(name, who, south, r=3):
    """A part: a unit of <who> at least as far south as row <south> (disks along the line, each reaching just to it)."""
    names = []
    xs = sorted({x for x, y in terrain})
    for x in xs[::3]:
        c = (x, int(math.ceil(south + r - x / 2.0)))   # (never reaching north of the line)
        if not any(dist(c, xy) <= r for xy in terrain): continue
        n = "%s %d" % (name, x); names.append(n)
        add(part(n, UnitsInArea, Side=who, **area(c, r)))
    add(part(name, AnyOf, Parts=names))
    return name
JORI_TURN, BLAKIA_TURN, UNION_TURN, OUR_TURN = "Jori's turn now", "Blakia's turn now", "The Union's turn now", "Our turn now"

# ---------------------------------------------------------------- named conditions
add(part(JORI_TURN, DayReached, Side=JORI, Value=0))
add(part(BLAKIA_TURN, DayReached, Side=BLAKIA, Value=0))
add(part(UNION_TURN, DayReached, Side=UNION, Value=0))
add(part(OUR_TURN, DayReached, Side=HUMAN, Value=0))
band("Ours pushed south", HUMAN, 0)              # (the middle of the map)
band("Jori pushed south", JORI, row(RUNWAY))   # (Jori: as far as the runway, well into his push)
band("Ours as far as the Int. Ops", HUMAN, row(INT_OPS))   # (the Int. Ops and the mountains by it)
band("Jori as far as the Int. Ops", JORI, row(INT_OPS))
add(near("Ours past the first line", HUMAN, BLAKIA_HQ, 14))   # (3 past the first bunkers' line: by the forests)
add(near("Jori past the first line", JORI, BLAKIA_HQ, 14))
add(near("Ours by the cities", HUMAN, CITIES, 4))
add(near("Ours by the Int. Ops", HUMAN, INT_OPS, 6))
add(near("Ours by the runway", HUMAN, RUNWAY, 3))
add(near("Jori by the runway", JORI, RUNWAY, 3))
for who, nm in ((HUMAN, "Ours"), (JORI, "Jori")):
    for xy, r_ in ((RUNWAY, 4), (BUNKERS[2], 3), (BUNKERS[3], 3)):
        add(near("%s by the second line %d,%d" % ((nm,) + xy), who, xy, r_))
add(part("At the second line", AnyOf, Parts=["%s by the second line %d,%d" % ((nm,) + xy) for nm in ("Ours", "Jori") for xy in (RUNWAY, BUNKERS[2], BUNKERS[3])]))
add(part("Two turns since the call", TurnStarted, Side=HUMAN, Count=2))
add(part("Union warned", AfterTrigger, AfterTrigger="6.15 The Union warns"))
add(part("Jori lost four", UnitKilled, Side=JORI, Count=4))
add(part("We lost three", UnitKilled, Side=HUMAN, Count=3))
add(part("We are out", UnitsAtMost, Side=HUMAN, Value=0))
add(part("Our HQ taken by Blakia", BuildingCaptured, Side=BLAKIA, BuildingKind="HQ", **area(OUR_HQ)))
add(part("Our HQ taken by the Union", BuildingCaptured, Side=UNION, BuildingKind="HQ", **area(OUR_HQ)))
add(part("Their rockets killed", UnitKilled, Side=BLAKIA, UnitKind="Rocket Artillery"))
add(part("Their rockets fire on us", UnitAttacked, Side=HUMAN, KilledBy=BLAKIA, KillerKind="Rocket Artillery"))
add(part("Killed by their rockets", UnitKilled, Side=HUMAN, KilledBy=BLAKIA, KillerKind="Rocket Artillery"))
add(part("A bunker's guard killed", UnitKilled, Side=BLAKIA, OnTerrain="Bunker"))
add(part("A bunker taken", BuildingCaptured, Side=HUMAN, BuildingKind="Bunker"))
add(part("Union killed one of ours", UnitKilled, Side=HUMAN, KilledBy=UNION))
add(part("Union killed one of Jori's", UnitKilled, Side=JORI, KilledBy=UNION))

# ---------------------------------------------------------------- the start
AICommit = 44
COMMIT_JORI = {"Type": AICommit, "Side": JORI, "TileX": RUNWAY[0], "TileY": RUNWAY[1], "UnitKind": "", "UnitTag": "", "Count": 0, "On": True, "MarkerId": "runway"}
add(trigger("Briefing: the runway", Briefing, [mark_tile("runway", RUNWAY, "Objective"), cam_tile(RUNWAY, 0.6)]))
add(trigger("6.1 The capital", LevelStart, [
    say_obj("Capture the Blakian runway."),
    reveal("capital", BUNKERS[3], 2), cam_tile(BUNKERS[3], 1.0), say(   # (the bunker by the runway: what Anna is warning of)
    ("Anna", "Intelligence suggests Gurgen has fortified the capital. Expect bunkers and prepared positions."),
    ("Blakian Elder", "You dare bring this war to my home? You will find Blakia is not a defenseless nation. We will bleed for every inch of ground!")),
    unreveal("capital"), cam_tile(OUR_HQ),
    COMMIT_JORI]))
# (All of Jori's force, the wave too when it comes, is committed to the runway: no detours to the villages, and none
# of his transports kept back for supply runs.)
# The bunkers' guards stay in their bunkers (they fight from there: a bunker's infantry never runs).
add(trigger("Bunkers hold", TurnStarted, [{"Type": Ready, "UnitSide": BLAKIA, "UnitTag": "", "Value": 0, **area(b)} for b in BUNKERS], Side=BLAKIA, Repeat=True))
# The task force has no base here: it is kept fuelled and armed (aircraft would fall out of the sky otherwise).
add(trigger("Union supplied", TurnStarted, [{"Type": SetStat, "UnitSide": UNION, "UnitTag": "", "Stat": s, "Value": 99, "Mode": 0} for s in (1, 2, 3)],
    Side=UNION, Repeat=True))

# ---------------------------------------------------------------- new units, taught as they are first clicked
add(trigger("6.2 The IFV", UnitSelected, [cam_unit("{unit}"), say(
    ("Anna", "The Infantry Fighting Vehicle is your most versatile unit. Like a tank, it has decent armour and can fire with its main cannon. But it can also carry a single supplies or infantry squad, allowing it to deliver troops directly into the fray."))],
    WaitForAnimations=False, Side=HUMAN, UnitKind="IFV"))
add(trigger("6.3 The rockets", UnitSelected, [cam_unit("{unit}", zoom=ZOOM), say(
    ("Gena", "Mmmm, the whistle and glare... Rockets are long range specialists. They have less penetration than artillery, but can strike out to 6 tiles away. Their minimum range is higher too, two tiles, so be careful. They excel at suppressing enemy positions before an assault."))],
    WaitForAnimations=False, Side=HUMAN, UnitKind="Rocket Artillery"))

# ---------------------------------------------------------------- Jori
add(trigger("6.4 Jori charges", AllOf, [cam_tile(JORI_HQ), say(
    ("Jori", "I see their pathetic defenses! They're all mine! Charge!")),
    *[{"Type": Order, "UnitSide": JORI, "UnitTag": sq, "Target": ride, "Force": True} for sq, ride in jori_rides],
    {"Type": Wait, "Seconds": 0.3, "UntilStill": True},
    *[order_at(JORI, "", BLAKIA, UnitKind=k) for k in ("Tank", "IFV", "Recon")],
    {"Type": Wait, "Seconds": 0.5, "UntilStill": True}], Parts=[JORI_TURN]))
add(trigger("6.7 The next wave", AllOf, [cam_tile(JORI_HQ), say(
    ("Jori", "How are they fighting back this hard?! These aren't the same pathetic bandits!"),
    ("Gena", "Send in the next wave...")),
    spawn(JORI, "Tank", JORI_HQ, "BLUE Wave Tank"), spawn(JORI, "APC", JORI_ROAD, "BLUE Wave APC"),
    spawn(JORI, "Grunt", JORI_HQ, "BLUE Wave Grunt"), spawn(JORI, "Grunt", JORI_HQ, "BLUE Wave Grunt"),
    {"Type": Order, "UnitSide": JORI, "UnitTag": "BLUE Wave Grunt", "Target": "BLUE Wave APC", "Force": True},
    *[{**COMMIT_JORI, "UnitTag": t} for t in ("BLUE Wave Tank", "BLUE Wave APC", "BLUE Wave Grunt")],
    {"Type": Wait, "Seconds": 0.5, "UntilStill": True}], Parts=["Jori lost four", JORI_TURN]))
add(trigger("6.12 Jori bogged down", UnitsAtMost, [say(
    ("Jori", "Commander! Get your forces over here, now! I'm being bogged down by these Union-backed fanatics. Are you just going to let me get destroyed while you tiptoe through the countryside?"))],
    Side=JORI, Value=2, ArmedOnly=True))
add(trigger("6.23 Jori is gone", UnitsAtMost, [say(
    ("Jori", "No... I... This can't be happening..."),
    ("Anna", "He is gone. It is all on you now."))], Side=JORI, Value=0))

# ---------------------------------------------------------------- the bunkers
add(trigger("6.5 Bunkers", UnitSpotted, [cam_unit("{unit}"), mark_unit("bunker", "{unit}", "", look="Highlight"), say(
    ("Anna", "Watch out Commander - the bunkers these troops occupy grant them the best cover, and extra attack and defense, and keep them supplied and in ammo as long as they stand on them. In addition, infantry in bunkers never run."),
    ("Gena", "It would be best to suppress them with artillery... but throwing enough bodies at the problem works too.")), unmark("bunker")],
    Side=BLAKIA, OnTerrain="Bunker", SeenBy=HUMAN))
add(trigger("6.6 Held off", AttackRepulsed, [cam_unit("{unit}"), say(
    ("Mountain Bandit", "We're holding them off!"),
    ("Jori", "Hah! Idiot. You can't beat a dedicated defense with a frontal assault. You need to use your brain... or at least have one to begin with."),
    ("Anna", "He's... not wrong, Commander. That bunker is absorbing most of your damage. Let's try a different approach."))],
    Side=BLAKIA, OnTerrain="Bunker", KilledBy=HUMAN))
add(trigger("6.13 A bunker falls", AnyOf, [say(
    ("Blakian Elder", "You burn our homes, but our spirit remains unbroken! Every Blakian will take up a rifle! You will drown in a sea of our defiance!"))],
    Parts=["A bunker's guard killed", "A bunker taken"]))

# ---------------------------------------------------------------- the way in
add(trigger("6.8 The cities", UnitsInArea, [cam_tile(CITIES), say(
    ("Anna", "It would be best to fight outside of these cities, and send in infantry to capture them only after they are encircled. Fighting inside cities can damage and destroy them, and they also give their units a lot of cover."),
    ("Gena", "Back in my day, we would level the city with artillery shells. That way they can't attack us as hard."),
    ("Anna", "What about the civilians?"),
    ("Gena", "Damn the civilians. This is war, not a game."),
    ("Jori", "Hell yeah!"))], Side=HUMAN, **area(CITIES, 4)))
add(trigger("6.31 The Int. Ops", UnitsInArea, [cam_tile(INT_OPS), mark_tile("intops", INT_OPS, "", look="Highlight"), say(
    ("Anna", "That building is an Int. Ops, an intelligence center. It sees 6 tiles out, right over hills and forests, and spots any hidden unit within 5. While Blakia holds it, they'll see you coming.")),
    unmark("intops")], Side=HUMAN, **area(INT_OPS, 6)))
add(trigger("6.32 The Int. Ops taken", BuildingCaptured, [cam_tile(INT_OPS), say(
    ("Anna", "The Int. Ops is ours. Now we see 6 tiles around it over any terrain, and nothing hides from us within 5."))],
    Side=HUMAN, BuildingKind="Int. Ops", **area(INT_OPS)))
add(trigger("6.9 First blood", UnitKilled, [cam_unit("{unit}"), say(
    ("Blakian Elder", "You will be avenged!"),
    ("Mountain Bandit", "Federation! Blue Sun is here! Grab your rifles!")),
    {**spawn(BLAKIA, "Bandit", (0, 0), "", out_of_sight=True), "AtUnit": "{unit}", "Count": 2}], Side=BLAKIA))
city_tiles = [xy for xy, b in buildings.items() if b["owner_id"] == BLAKIA and b["gameobject_name"].startswith("City")]
add(trigger("6.10 First line broken", AnyOf, [cam_tile(INT_OPS), say(
    ("Blakian Elder", "They have broken through our outer defenses... Mobilize the reserves! Call our friends in the Union! We need help now!"))],
    Parts=["Ours past the first line", "Jori past the first line"]))
add(part("First line broken", AfterTrigger, AfterTrigger="6.10 First line broken"))
for xy in city_tiles:   # (each city still Blakian then gets its conscripts)
    add(part("City %d,%d Blakian" % xy, BuildingOwned, Side=BLAKIA, BuildingKind="City", **area(xy)))
    add(trigger("6.10 Conscripts at %d,%d" % xy, AllOf, [spawn(BLAKIA, "Bandit", xy, "Blakian Conscript")],
        Parts=["First line broken", "City %d,%d Blakian" % xy]))
ROCKET_LINES = (("Anna", "This technology is too advanced for Blakia, and it's not one of ours... It's Green Cog Union issue."),
    ("Jori", "What?! The Union is arming our enemies?! This is an act of war! They're trying to encircle the Federation!"),
    ("Gena", "I always suspected those Greenies..."))
# (Zoomed in on the rockets themselves, and kept highlighted until they are destroyed: a priority target.)
add(trigger("6.11 Union rockets", AnyOf, [cam_unit("Blakian Rockets", zoom=ZOOM), mark_unit("rockets", "Blakian Rockets", "", look="Highlight"),
    say(*ROCKET_LINES), *disable("6.11b Union rockets destroyed")], Parts=["Their rockets fire on us", "Killed by their rockets"]))
add(trigger("6.11b Union rockets destroyed", AnyOf, [cam_unit("{unit}", zoom=ZOOM), say(*ROCKET_LINES), *disable("6.11 Union rockets")],
    Parts=["Their rockets killed"]))
add(trigger("6.11c The rockets gone", AnyOf, [unmark("rockets")], Parts=["Their rockets killed"]))

# ---------------------------------------------------------------- Gurgen's call, the Union's warning, the republican guard
add(trigger("6.14 Gurgen calls for help", AnyOf, [say(
    ("Blakian Elder", "Damn my pride! Damn this old man's stubbornness!"),
    ("Blakian Elder", "This is President Gurgen of Blakia, calling any Green Cog Union channel! The Blue Sun Federation has invaded! They are at my capital's gates! We are being slaughtered!")),
    *reset("Two turns since the call"), *enable("Two turns since the call", "6.15 The Union warns")], Parts=["Ours as far as the Int. Ops", "Jori as far as the Int. Ops"]))
# (Two of our turns after his call, wherever anyone is.)
add(trigger("6.15 The Union warns", AllOf, [say(
    ("Amara", "This is President Amara Diallo of the Green Cog Union. Your unprovoked invasion of Blakian sovereignty will not stand. Retreat at once, or face the consequences."),
    ("Gena", "She's all talk. They won't risk a direct confrontation with the Federation over a backwater like this."),
    ("Anna", "I wouldn't be so sure..."))], enabled=False, Parts=["Two turns since the call"]))
# (At the runway or the second line of bunkers.)
add(trigger("6.15b The republican guard", AnyOf, [say(("Blakian Elder", "Bring in the republican guard!")),
    *[spawn(BLAKIA, k, xy, "Republican Guard", out_of_sight=True) for k, xy in guard]],
    Parts=["At the second line"]))

# ---------------------------------------------------------------- the Green Cog Union arrives
def arrival():
    acts, helos = [], 0
    # The aircraft come in over the water where the owner placed them; each helicopter with a squad aboard.
    for k, xy in union_force:
        if k.startswith("Grunt"): continue
        if k == "Transport Helo":
            helos += 1
            acts.append(spawn(UNION, k, xy, "Union Helo %d" % helos, out_of_sight=True))
            acts.append({"Type": Spawn, "Side": UNION, "UnitKind": "Grunt Union Variant", "Target": "Union Helo %d" % helos, "UnitTag": "Union Squad", "Count": 1, "Value": 6, "Veterancy": 0, "ReadyToAct": True})
        else:
            k = "Gunship" if k == "Bomber" else k   # (no bomber in this mission: it has no lines here; a gunship instead)
            acts.append(spawn(UNION, k, xy, {"Gunship": "Union Gunship"}.get(k, "Union " + k), out_of_sight=True))
    # (They stay where the owner placed them, out over the water on our flank: seen only while Fatou speaks.)
    assert helos == sum(1 for k, _ in union_force if k.startswith("Grunt"))
    # Blakia pushes up from the south and the east.
    acts += [spawn(BLAKIA, blakian(k), SOUTH, "Blakian Push", out_of_sight=True) for k in ("Tank", "Grunt")]
    acts += [spawn(BLAKIA, blakian(k), EAST, "Blakian Push", out_of_sight=True) for k in ("Tank", "Grunt")]
    # Our answer to the aircraft: two anti-air units and an artillery, down the road.
    acts += [spawn(HUMAN, k, OUR_ROAD, n) for k, n in (("Gunner Anti Air", "OPFOR Anti Air"), ("Gunner Anti Air", "OPFOR Anti Air"), ("Artillery", "OPFOR Artillery"))]
    acts += [*reset("6.17 Gunships", "6.18 Encircled", "6.19 A day later: Jori", "6.19 A day later: Gurgen", "6.19 A day later: Fatou", "6.19 A day later: Anna", "6.20 Hold out"),
             *enable("6.17 Gunships", "6.18 Encircled", "6.19 A day later: Jori", "6.19 A day later: Gurgen", "6.19 A day later: Fatou", "6.19 A day later: Anna", "6.20 Hold out")]
    return acts
FATOU = ("Fatou", "Colonel Fatou Diop, Green Cog Union Peacekeeping Command. You are in violation of international law. Stand down or be destroyed.")
add(trigger("6.16 The Union arrives", AllOf, [*disable("6.16b The Union arrives (Jori)"), cam_tile(RUNWAY), say(
    ("Anna", "The runway is just ahead, but be careful, we can expect the Union to have-")),
    *arrival(), reveal("union seen", UNION_SEEN, 3), cam_tile(UNION_SEEN, zoom=22), say(FATOU, ("Gena", "Aw, shit. This just got awkward.")),
    unreveal("union seen"), cam_tile(OUR_ROAD), say(("Anna", "Gunships! I'm sending you two anti-air units and an artillery down the road. Keep the anti-air close to your troops."))],
    Parts=["Ours by the runway", "Union warned"]))
add(trigger("6.16b The Union arrives (Jori)", AllOf, [*disable("6.16 The Union arrives"), cam_tile(RUNWAY), say(
    ("Jori", "The runway is almost mine! All this glory for me!")),
    *arrival(), reveal("union seen", UNION_SEEN, 3), cam_tile(UNION_SEEN, zoom=22), say(FATOU, ("Jori", "Peacekeepers?! You dare shoot at Federation troops?! I'll show you!")),
    unreveal("union seen"), cam_tile(OUR_ROAD), say(("Anna", "Gunships! I'm sending you two anti-air units and an artillery down the road. Keep the anti-air close to your troops."))],
    Parts=["Jori by the runway", "Union warned"]))
add(trigger("6.17 Gunships", TurnStarted, [say(("Jori", "Where did they get all those gunships?! I can't fight this!"))], enabled=False, Side=JORI, Count=1))
add(trigger("6.18 Encircled", UnitKilled, [say(
    ("Jori", "This is an ambush! Commander, you're supposed to be covering my flank! Do something!"),
    ("Gena", "Hold your positions! We're not getting embarrassed today!"))], enabled=False, Side=JORI, Count=2))
# A day after they arrive: each side's turn has its line.
add(trigger("6.19 A day later: Jori", TurnStarted, [say(("Jori", "How am I supposed to deal with this!?"))], enabled=False, Side=JORI, Count=2))
add(trigger("6.19 A day later: Gurgen", TurnStarted, [say(("Blakian Elder", "Blood! A green sunrise! Today we drive these invaders from our sacred soil!"))], enabled=False, Side=BLAKIA, Count=2))
add(trigger("6.19 A day later: Fatou", TurnStarted, [say(("Fatou", "Colonel Diop to all units. Engage and destroy all hostile Blue Sun forces."))], enabled=False, Side=UNION, Count=2))
add(trigger("6.19 A day later: Anna", TurnStarted, [say(("Anna", "The GCU brought in a substantial force, commander. You need to hold out... somehow."))], enabled=False, Side=HUMAN, Count=2))
# Two days later: hold out three more.
add(trigger("6.20 Hold out", TurnStarted, [say(
    ("Gena", "The Federation is coming with reinforcements from the Capital. You just have to hold out for 3 more days.")),
    say_obj("Survive for 3 days."), *reset("6.22 Held out"), *enable("6.22 Held out")], enabled=False, Side=HUMAN, Count=3))
add(trigger("6.22 Held out", TurnStarted, [say(
    ("Anna", "It looks like we're safe, for now. You saved what was left of our force from a total rout.")), {"Type": Win, "Side": HUMAN}],
    enabled=False, Side=HUMAN, Count=3))
add(trigger("6.24 Fatou's kill", AnyOf, [cam_unit("{unit}"), say(("Fatou", "I've been waiting for this. My men will not be your toys."))],
    Parts=["Union killed one of ours", "Union killed one of Jori's"]))
add(trigger("6.25 A Union unit down", UnitKilled, [cam_unit("{unit}"), say(("Fatou", "A skilled commander. It's a shame we stand on opposite sides."))],
    Side=UNION, KilledBy=HUMAN))

# ---------------------------------------------------------------- reinforcements (two for each Federation side)
add(trigger("6.28 Supplies come up", AnyOf, [
    *[spawn(HUMAN, k, OUR_ROAD, "OPFOR Reinforcement") for k in ("Supplies", "Supplies", "Truck", "APC", "Recon", "Grunt", "Grunt")],
    cam_tile(OUR_ROAD), say(("Anna", "Good push, Commander. I'm sending supplies, transports, a recon and two more squads down the road to keep your advance moving."))],
    Parts=["Ours pushed south"]))
add(trigger("6.29 Fresh troops", UnitKilled, [
    *[spawn(HUMAN, k, OUR_ROAD, "OPFOR Reinforcement") for k in ("Tank", "Tank", "IFV", "Grunt", "Grunt")],
    cam_tile(OUR_ROAD), say(("Anna", "We've taken losses. Fresh combat units are coming down the road. Put them to work."))],
    Side=HUMAN, Count=3))
add(trigger("6.30 Jori's supplies", AnyOf, [
    *[spawn(JORI, k, JORI_ROAD, "BLUE Reinforcement") for k in ("Supplies", "Supplies", "Truck", "APC", "Recon", "Grunt", "Grunt")],
    say(("Jori", "Supplies and transports, coming up behind me! Keep them coming!"))],
    Parts=["Jori pushed south"]))

# ---------------------------------------------------------------- supply, defeat
add(trigger("6.26 Cut off", UnitCutOff, [say(
    ("Anna", "Supply lines have been cut! Commander, we must retreat, or else restore our lines!"))], Side=HUMAN, Count=2))
add(trigger("6.27 Debacle", AnyOf, [say(
    ("Gena", "This is a total debacle. I'm putting the blame for this squarely on you. This is on you.")), {"Type": Lose, "Side": HUMAN}],
    Parts=["We are out", "Our HQ taken by Blakia", "Our HQ taken by the Union"]))

d["script"] = {"Version": 1, "Triggers": T}
d.update({"description": "With Blue Sun troops now in Blakian territory, we have no choice but to press the attack. The objective is the Blakian capital, and to do that we need to secure the runway inside their country. We expect minimal resistance, but be prepared for anything.",
          "winText": "You held out until the reinforcements came.", "lossText": "A total debacle."})
m = Mission.__new__(Mission); m.repo, m.path, m.d, m.T = ROOT, OUT, d, T
m.check()
unity_dat.write(OUT, d, ROOT)
print(len(T), "triggers;", len(d["units"]), "units on the board; the Union's task force:", len(union_force), "; Blakian cities:", len(city_tiles))
