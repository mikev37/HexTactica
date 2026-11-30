"""Act 1, mission 7: No Fly Zone, on the owner's map (1.7 No Fly Zone Proposal.dat, 2026-11-27): writes 1.7 No Fly Zone.dat.

Run: python3 build_m7.py <repo root>. North is up the screen: our HQ (0,-9). We start cut off in the west by our FOB
(-11,5); Jori is holed up in the south-east by his FOB (8,3), ringed by Blakians; the Union's airport is (2,6), with its
bunker (5,6). The Union's units the owner placed round the airport mark where they appear (the script spawns them when
it is called in); the 1.6 triggers that came with the map are dropped (this script replaces them all)."""
import sys, json, copy
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from patch import *
import unity_dat
UnitOutOfAmmo, UnitAttacked, NearEnemy, GiveBuilding = 14, 46, 47, 10

ROOT = sys.argv[1]
SCEN = ROOT + "/Assets/Resources/Campaign/Scenarios/"
SRC, OUT = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.abspath(__file__)), "maps", "1.7-proposed.dat"), SCEN + "1.7 No Fly Zone.dat"
d = json.load(open(SRC))
US, JORI, UNION, BLAKIA = 0, 112, 113, 114
HUMAN = US
OUR_HQ, OUR_FOB, JORI_FOB, AIRPORT = (0, -9), (-11, 5), (8, 3), (2, 6)
JORI_AT = (8, 3)                   # Jori's central squad: Jori himself
BLAKIA_HQ = (0, 14)
JORIS_BUNKER, SOUTH_BUNKER, SOUTH_BRIDGE = (7, -5), (-4, 10), (-8, 8)   # the three pushes that bring us more (owner, 2026-11-29)
def dist(a, b): return max(abs(a[0] - b[0]), abs(a[1] - b[1]), abs((a[0] + a[1]) - (b[0] + b[1])))
terrain = {(t["x"], t["y"]): t["terrain"] for t in d["tiles"]}
def _nb(x, y): return [(x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1), (x + 1, y - 1), (x - 1, y + 1)]
EDGE = [xy for xy in terrain if any(n not in terrain for n in _nb(*xy)) and terrain[xy] not in ("Water", "Shallows", "Mountains")]
SOUTH_EDGE = sorted(EDGE, key=lambda xy: -(2 * xy[1] + xy[0]))      # (the bottom of the screen first)
def south_tiles(n, avoid=()): return [xy for xy in SOUTH_EDGE if xy not in avoid][:n]
buildings = {(b["x"], b["y"]): b for b in d["buildings"]}
assert buildings[OUR_HQ]["gameobject_name"] == "HQ(Clone)" and buildings[OUR_HQ]["owner_id"] == US
assert buildings[AIRPORT]["gameobject_name"] == "Airport(Clone)"
for xy in (OUR_FOB, JORI_FOB):
    assert buildings[xy]["gameobject_name"] == "FOB(Clone)"
    buildings[xy]["supplies"] = buildings[xy]["suppliesMax"]   # (both start full: 6)

# ---------------------------------------------------------------- sides
TEAM_FED, TEAM_RED = 1, 2
def side(pid, name, faction, ai, profile, eliminable, team):
    p = next(x for x in d["players"] if x["id"] == pid)
    p.update({"personal_name": name, "AI": ai, "aiProfile": profile, "eliminable": eliminable, "team": team, "factionName": faction, "money": 0})
side(US, "Blue Sun Federation", "Federation", False, "", True, TEAM_FED)
side(JORI, "BLUE (Jori)", "Federation", True, "", False, TEAM_FED)      # (held every turn: he does not fight until we reach him)
side(UNION, "Union Strikeforce", "Union", True, "", False, TEAM_RED)     # (no units until it is called in)
side(BLAKIA, "Blakia", "", True, "Blakia", False, TEAM_RED)               # (no faction, as in 1.5 and 1.6: its kit is its own)
d.update({"active": US, "day": 0, "purchases": "off", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "off", "allies": "on",
          "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})
d["description"] = ("The Green Cog Union has enforced a \"no-fly zone\" over Blakia. Jori's remaining forces are trapped behind enemy lines, "
                    "cut off from supply and on the verge of collapse. Break through the Union lines, extract Jori, and pull back to the Federation border.")
d["winText"] = "Jori is home."                   # (Claude's)
d["lossText"] = "A total debacle."

# ---------------------------------------------------------------- units
def kind(u): return u["gameobject_name"].replace("(Clone)", "").strip()
# Blakia's own kit (as in 1.5 and 1.6): bandits for conscripts, Union-issue grunts, recons and IFVs.
BLAKIAN = {"Conscript": "Bandit", "Grunt": "Grunt Union Variant", "IFV": "IFV Union Variant", "Recon": "Recon Union Variant"}
union_force, units = [], []
for u in d["units"]:
    u = copy.deepcopy(u)
    xy = (u["x"], u["y"])
    if u["owner_id"] == UNION: union_force.append((kind(u), xy)); continue   # (where they appear when called in)
    if u["owner_id"] == BLAKIA and kind(u) in BLAKIAN: u["gameobject_name"] = BLAKIAN[kind(u)] + "(Clone)"
    # Our force cut off in the west (not the supplies left by the HQ): the one that has to link up with the HQ.
    if u["owner_id"] == US and xy[0] <= -5: u["personalName"] = "Task Force"
    if u["owner_id"] == JORI and xy == JORI_AT:
        assert kind(u).startswith("Grunt")
        u["gameobject_name"] = "Jori(Clone)"; u["personalName"] = "Jori"
    # The ring round Jori (the bunker by the airport keeps its own guard): held until we reach him.
    if u["owner_id"] == BLAKIA and dist(xy, JORI_AT) <= 3 and terrain[xy] != "Bunker": u["personalName"] = "Jori's Cordon"
    if u["owner_id"] == BLAKIA and terrain[xy] == "Bunker": u["personalName"] = "Airport Bunker Guard"
    units.append(u)
# The supplies laid beside each Blakian truck ride in it from the start (as in 1.6).
used = set()
for s in units:
    if s["owner_id"] != BLAKIA or kind(s) != "Supplies": continue
    near = [j for j, u in enumerate(units) if j not in used and u["owner_id"] == BLAKIA and kind(u) == "Truck" and dist((u["x"], u["y"]), (s["x"], s["y"])) == 1]
    if not near: continue
    j = near[0]; used.add(j)
    s.update({"x": units[j]["x"], "y": units[j]["y"], "z": units[j]["z"], "transporterIndexPlusOne": j + 1})
# Six of the ring (the nearest Jori) go at his men in the first turns (owner, 2026-11-29), then hold with the rest.
ring = sorted([u for u in units if u.get("personalName") == "Jori's Cordon"], key=lambda u: dist((u["x"], u["y"]), JORI_AT))
print("Blakian supplies aboard trucks:", len(used), "; the cordon:", sum(1 for u in units if u.get("personalName", "").startswith("Jori's Cordon")))
assert sum(1 for u in units if u.get("personalName") == "Jori") == 1
d["units"] = units

T = []
def add(t): T.append(t); return t
def say_obj(text): return say(("", "Objective: " + text))   # (no speaker: the objective, as it changes)
def near(name, who, xy, r, **kw): return part(name, UnitsInArea, Side=who, **area(xy, r), **kw)
SOLDIER = "Federation Soldier"

# ---------------------------------------------------------------- named conditions
add(near("Ours at Jori", HUMAN, JORI_AT, 3))
add(part("Jori joined", AfterTrigger, AfterTrigger="7.22 Jori reached"))
add(part("Jori near the enemy", NearEnemy, Side=HUMAN, UnitTag="Jori", Value=6))
add(part("Jori not near the enemy", NoneOf, Parts=["Jori near the enemy"]))
# The win: Jori ours and more than 6 tiles from any enemy (owner, 2026-11-29: no dragging him all the way home).
# (Units In Area always looks in its area: the whole board here.)
add(part("Jori is ours", UnitsInArea, Side=HUMAN, UnitTag="Jori", **area((0, 0), 99)))
add(part("Jori clear", AllOf, Parts=["Jori joined", "Jori is ours", "Jori not near the enemy"]))
add(near("Jori at our HQ", HUMAN, OUR_HQ, 3, UnitTag="Jori"))   # (a win too, near enemies or not: owner, 2026-11-29)
add(part("Jori at our HQ, ours", AllOf, Parts=["Jori joined", "Jori at our HQ"]))
add(part("Jori home", AnyOf, Parts=["Jori clear", "Jori at our HQ, ours"]))
add(part("A turn since the HQ", TurnStarted, Side=HUMAN, Count=1))
add(part("Union here", AfterTrigger, AfterTrigger="7.4 The Union is called in"))
add(part("Airport theirs", BuildingOwned, Side=UNION, BuildingKind="Airport", **area(AIRPORT)))
add(part("Airport taken", BuildingCaptured, Side=HUMAN, BuildingKind="Airport", **area(AIRPORT)))
add(part("Airport destroyed", BuildingDestroyed, BuildingKind="Airport", **area(AIRPORT)))
add(part("Union withdrew", AfterTrigger, AfterTrigger="7.21 The Union withdraws"))
add(part("Runway out", AnyOf, Parts=["Airport taken", "Airport destroyed"]))
add(part("Union beaten", AnyOf, Parts=["Union withdrew", "Runway out"]))
add(part("Union not beaten", NoneOf, Parts=["Union beaten"]))
add(part("Union not withdrawn", NoneOf, Parts=["Union withdrew"]))

# ---------------------------------------------------------------- the start
add(trigger("Briefing: Jori", Briefing, [mark_tile("jori", JORI_AT, "Jori"), cam_tile(JORI_AT, 0.6)]))
add(trigger("7.1 Cut off", LevelStart, [
    say(("Anna", "Commander, we're cut off, behind enemy lines. We only have a limited time to restore supplies before our units begin starving.")),
    cam_tile(OUR_FOB, zoom=17), say(
    ("Anna", "This is a Forward Operating Base, an FOB. It's a portable HQ that will spread supply for 6 turns."),
        ("Anna", "That's all the supply it carries. After that, you're on your own.")),
    cam_tile(OUR_HQ, zoom=30), say(
    ("Anna", "If you can get it supplied by your main HQ, it will resupply completely. But it's a long way. Make every day count.")),
    cam_tile(OUR_FOB)]))
# Jori does not fight until we reach him, nor the ring round him; the bunker's guard holds the bunker.
# Blakia never goes for our HQ; the Union leaves Jori alone (once he is ours, his units are ours to defend).
AIIgnore = 43
add(trigger("Who they leave alone", LevelStart, [
    {"Type": AIIgnore, "Side": BLAKIA, "BuildingSide": HUMAN, "BuildingKind": "HQ", "On": True, "MarkerId": "our HQ"},
    {"Type": AIIgnore, "Side": UNION, "UnitSide": JORI, "UnitKind": "", "UnitTag": "", "On": True, "MarkerId": "Jori"}]))
add(trigger("Jori holds", AllOf, [hold(JORI, "")], Parts=["Jori's turn", "Day 4"], Repeat=True, RepeatEvery=1, TurnsOf=JORI))
add(trigger("The cordon holds", TurnStarted, [hold(BLAKIA, "Jori's Cordon")], Side=BLAKIA, Repeat=True))
add(trigger("Bunker guard holds", TurnStarted, [hold(BLAKIA, "Airport Bunker Guard")], Side=BLAKIA, Repeat=True))
add(part("Day 4", DayReached, Value=4))
add(part("Before day 4", NoneOf, Parts=["Day 4"]))
# (In place: each of his units fires at a Blakian beside it and none moves; Jori, in the middle, fires at no one.)
# Jori fights the cordon for his first 3 turns and takes its return fire; the cordon itself does not act until he joins us
# (owner, 2026-11-29). He is held from day 4 on.
add(part("Jori's turn", DayReached, Side=JORI))
add(trigger("Jori attacks the cordon", AllOf, [order_at(JORI, "", BLAKIA, InPlace=True)], Parts=["Jori's turn", "Before day 4"], Repeat=True, RepeatEvery=1, TurnsOf=JORI))
# (No feeding for the Union: it is Blakia's ally, so it lives on Blakia's supply. Owner, 2026-11-29.)

# ---------------------------------------------------------------- Jori, holed up
add(trigger("7.10 Jori's first turn", TurnStarted, [say(("Jori", "We will never surrender! Death before dishonor!"))], Side=JORI, Count=1))
add(trigger("7.11 Jori's second turn", TurnStarted, [say(("Jori", "Bring it on!"))], Side=JORI, Count=2))
add(trigger("7.12 Jori surrounded", UnitKilled, [say(("Jori", "They've got us surrounded? No! We won't surrender to you!"))], Side=JORI, Count=2))
add(trigger("7.13 Jori's base runs dry", UnitCutOff, [say(("Jori", "We... we're looking out of options..."))], Side=JORI))
add(trigger("7.14 Jori starving", UnitStarving, [say(("Jori", "Where are those reinforcements? Commander!"))], Side=JORI))
add(trigger("7.15 Jori's men starve", UnitKilled, [say(("Jori", "We are dying! I need food!"))], Side=JORI, Value=2))

# ---------------------------------------------------------------- the Blakians, and the Union called in
add(trigger("7.2 They broke the truce", UnitKilled, [say(
    ("Blakian Elder", "They're attacking! They broke the truce! To arms! Drive the Blue Sun dogs from our land!"))], Side=BLAKIA))
g = next(xy for k, xy in union_force if k == "Gunship")   # (owner, 2026-11-29: one more gunship)
taken = {xy for _, xy in union_force}
union_force.append(("Gunship", next(t for t in sorted(terrain) if dist(t, g) == 1 and t not in taken)))
def called_in():
    acts, n = [], {}
    for k, xy in union_force:
        if k == "Bomber": continue   # (fixed-wing: only while the airport is theirs: 7.4b)
        n[k] = n.get(k, 0) + 1
        acts.append(spawn(UNION, k, xy, "Union " + k, out_of_sight=True))
    return acts
add(trigger("7.4 The Union is called in", UnitKilled, [say(
    ("Amara", "You're breaking the ceasefire! Fatou, why are they attacking? I ordered you to hold the line!"),
    ("Fatou", "Mrs. President, allow me to repel this incursion."),
    ("Amara", "Argh! Fine. You are authorized for a limited engagement. But don't let this escalate.")),
    *called_in(), say(("Fatou", "At last, a real fight."))], Side=BLAKIA, Count=3))
add(trigger("7.4b The Union's bombers", AllOf, [spawn(UNION, k, xy, "Union " + k, out_of_sight=True) for k, xy in union_force if k == "Bomber"],
    Parts=["Union here", "Airport theirs"]))

# ---------------------------------------------------------------- the Union's aircraft
add(trigger("7.5 A bomber", UnitSpotted, [cam_unit("{unit}"), say(
    ("Anna", "Commander, look! A bomber! This is a new kind of threat. These machines can hit targets from far away, and can travel over any terrain."),
        ("Anna", "But they do have weaknesses: they require frequent trips to airfields to refuel and re-arm."),
        ("Anna", "If we capture the enemy runways, their air force will be forced to withdraw."))],
    Side=UNION, UnitKind="Bomber", SeenBy=HUMAN))
add(trigger("7.6 The bomber on station", UnitAttacked, [say(("Fatou", "The bomber is on station. You can run, but you cannot hide."))],
    Side=HUMAN, KillerKind="Bomber"))
add(trigger("7.7 Target eliminated", UnitKilled, [cam_unit("{unit}"), say(
    ("Fatou", "Target eliminated."),
    ("Anna", "We have to find better cover! Forests and cities will help reduce the damage from bombers!"))], Side=HUMAN, KillerKind="Bomber"))
add(trigger("7.8 The bomber turns back", UnitOutOfAmmo, [cam_unit("{unit}"), say(
    ("Anna", "Look! The bomber has to return to base! That's our window!"))], Side=UNION, UnitKind="Bomber"))
add(trigger("7.9 Gunships", UnitAttacked, [say(
    ("Fatou", "Gunships are more nimble than bombers. They can linger to finish off the job, but their attacks are weaker."))],
    Side=HUMAN, KillerKind="Gunship"))

# ---------------------------------------------------------------- the HQ, and anti-air
add(trigger("7.16 A line home", UnitsInArea, [say(
    (SOLDIER, "We've secured the road back to the Federation! We have a line!")),
    say_obj("Hold the line to the Federation border and rescue Jori."),
    *reset("A turn since the HQ"), *enable("A turn since the HQ", "7.17 Anti-air")], Side=HUMAN, UnitTag="Task Force", **area(OUR_HQ, 3)))
add(trigger("7.17 Anti-air", AllOf, [cam_tile(OUR_HQ),
    spawn(HUMAN, "Anti Air Missile Truck", OUR_HQ, "AA Missiles"), spawn(HUMAN, "Gunner Anti Air", OUR_HQ, "AA Gunner"),
    spawn(HUMAN, "Gunner Anti Air", OUR_HQ, "AA Gunner"), say(
    # (Claude's adjustment of the owner's line: only the missile truck can't move and shoot.)
    ("Gena", "Good news. Command has authorized some AA assets to help you. The missile truck can't move and shoot, but the gunners can."),
        ("Gena", "They will make the Union think twice before sending their toys over our heads."))],
    enabled=False, Parts=["A turn since the HQ"]))
# (Owner, 2026-11-29: on a kill by the missile truck only; gunners we have had since 1.6.)
add(trigger("7.18 Anti-air!", UnitKilled, [say(("Fatou", "What is this?! Where did they get anti-air?!"))],
    Side=UNION, KilledBy=HUMAN, KillerKind="Anti Air Missile Truck"))
add(trigger("7.19 A gunship down", UnitKilled, [say(("Fatou", "A skilled foe. You win this round, Commander. But this is not over."))],
    Side=UNION, UnitKind="Gunship"))

# ---------------------------------------------------------------- the runway; the Union pulls back
def pull_back(kinds):
    """They head south (forced: the whole way) and leave the board there (a withdrawal: no deaths, no kills)."""
    acts = []
    for i, k in enumerate(kinds):
        acts.append({"Type": Order, "UnitSide": UNION, "UnitKind": k, "UnitTag": "", "TileX": SOUTH_EDGE[i][0], "TileY": SOUTH_EDGE[i][1], "Force": True})
    acts.append({"Type": Wait, "Seconds": 0.5, "UntilStill": True})
    acts += [{"Type": DestroyUnits, "UnitSide": UNION, "UnitKind": k, "UnitTag": "", "Withdraw": True} for k in kinds]
    return acts
FIXED_WING = pull_back(["Bomber"])   # (gunships stay)
add(trigger("7.20 Runway captured", AllOf, [cam_tile(AIRPORT), say(
    ("Anna", "Runway captured! Now their air superiority is crumbling!"),
    ("Fatou", "They've taken a runway! All air units, return to base immediately! We cannot afford to lose any more aircraft. We are pulling back to union lands.")),
    *FIXED_WING, *disable("7.20b Runway destroyed")], Parts=["Union here", "Airport taken", "Union not withdrawn"]))
add(trigger("7.20b Runway destroyed", AllOf, [cam_tile(AIRPORT), say(
    ("Anna", "Captured would be better, but destroying the runway works too. This will ground their air force for weeks.")),
    *FIXED_WING, *disable("7.20 Runway captured")], Parts=["Union here", "Airport destroyed", "Union not withdrawn"]))
add(trigger("7.21 The Union withdraws", UnitKilled, [say(
    ("Amara", "This is a disaster! Fatou, you were authorized for a LIMITED engagement. You have jeopardized the entire peace process! Pull your forces back, now!")),
    *pull_back(sorted({k for k, _ in union_force})), *disable("7.20 Runway captured", "7.20b Runway destroyed")], Side=UNION, Count=6))
add(trigger("7.21a The first Union loss", UnitKilled, [say(
    ("Amara", "Fatou! We can't sustain casualties like this, we'll be made fools of in the press!"))], Side=UNION, Count=1))
# The bonus star: the Union's air power broken (its runway taken or wrecked), or the Union sent home.
add(trigger("Star: the runway", AllOf, [stars(1, "For destroying the Union's air capabilities by capturing their runways."), *disable("Star: the withdrawal")],
    Parts=["Runway out"]))
add(trigger("Star: the withdrawal", AllOf, [stars(1, "For forcing the Union to withdraw."), *disable("Star: the runway")],   # (Claude's text)
    Parts=["Union withdrew"]))

# ---------------------------------------------------------------- Jori reached, and brought home
add(trigger("7.22 Jori reached", UnitsInArea, [cam_unit("Jori"), say(
    (SOLDIER, "We've reached Jori's position!"),
    ("Jori", "About damn time! Get me out of this hellhole!")),
    {"Type": GiveUnits, "UnitSide": JORI, "UnitTag": "", "Side": HUMAN},   # (all his units join us)
    {"Type": GiveBuilding, "Side": HUMAN, "BuildingKind": "FOB", **area(JORI_FOB)},   # (and his FOB)
    *disable("Jori holds", "Jori attacks the cordon", "The cordon holds"),
    say_obj("Get Jori's unit clear: more than 6 tiles from any enemy, or back to our HQ.")], Side=HUMAN, **area(JORI_AT, 3)))   # (Claude's objective text)
# Once he is ours, the Blakians send a chase from the south edge every 3rd day: 2 recons, 2 grunts, 2 artillery (owner).
# Once Blakia's reinforcements come in, it fights without regard for its losses (owner, 2026-11-29).
FANATICS = {"Type": 46, "Side": BLAKIA, "Text": "Blakian Fanatics"}   # SetAIProfile
CHASE = ["Recon Union Variant", "Recon Union Variant", "Grunt Union Variant", "Grunt Union Variant", "Artillery", "Bandit", "Bandit", "Bandit"]
add(trigger("7.23 The chase", AfterTrigger, [spawn(BLAKIA, k, xy, "Blakian Chase", out_of_sight=True) for k, xy in zip(CHASE, south_tiles(len(CHASE)))] + [FANATICS],
    AfterTrigger="7.22 Jori reached", Delay=3, TurnsOf=BLAKIA, Repeat=True, RepeatEvery=3))
KRISTOFF = ("Kristoff", "I have been briefed on the situation, and will take it from here. There will be no more incursions across the border.")
add(trigger("7.30 Jori home", AllOf, [*disable("7.31 Jori home, the Union beaten"), cam_unit("Jori"), say(
    KRISTOFF,
    ("Anna", "Kristoff. I wasn't expecting you."),
    ("Kristoff", "Amara was... insistent on a high-level presence to guarantee the Federation's 'good faith'. A diplomatic formality, nothing more."),
    ("Jori", "What about the Blakians?"),
    ("Gena", "That's enough out of you. Your part in this is over.")),
    {"Type": Win, "Side": HUMAN}], Parts=["Jori home", "Union not beaten"]))
add(trigger("7.31 Jori home, the Union beaten", AllOf, [*disable("7.30 Jori home"), cam_unit("Jori"), say(
    KRISTOFF,
    ("Anna", "Kristoff. I wasn't expecting you."),
    ("Kristoff", "I insisted to meet with Amara myself. A diplomatic formality, nothing more."),
    ("Jori", "What about the Blakians?"),
    ("Gena", "We showed the Union they can't push us around. That's a victory in my book."),
    ("Anna", "Hmph. A show of force indeed.")),
    {"Type": Win, "Side": HUMAN}], Parts=["Jori home", "Union beaten"]))

# ---------------------------------------------------------------- our reinforcements; Blakia defends its capital
# (Owner, 2026-11-29: more when we lose 4, and for each push with extra supplies. The units and these lines are Claude's.)
# If our FOB is contested (an enemy within 2 tiles of it, or not ours), they arrive at the HQ instead (owner, 2026-11-29).
add(part("Blakians near our FOB", UnitsInArea, Side=BLAKIA, **area(OUR_FOB, 2)))
add(part("Union near our FOB", UnitsInArea, Side=UNION, **area(OUR_FOB, 2)))
add(part("Our FOB ours", BuildingOwned, Side=HUMAN, BuildingKind="FOB", **area(OUR_FOB)))
add(part("Our FOB lost", NoneOf, Parts=["Our FOB ours"]))
add(part("Our FOB contested", AnyOf, Parts=["Blakians near our FOB", "Union near our FOB", "Our FOB lost"]))
add(part("Our FOB clear", NoneOf, Parts=["Our FOB contested"]))
def reinforce(name, cond, kinds, line, **f):
    """Two triggers off one event: at the FOB while it is clear, else at the HQ. Whichever fires disables the other."""
    add(part(name + " (event)", cond, **f))
    for at, when, other in ((OUR_FOB, "Our FOB clear", " (at the HQ)"), (OUR_HQ, "Our FOB contested", "")):
        me = name + ("" if at == OUR_FOB else " (at the HQ)")
        add(trigger(me, AllOf, [cam_tile(at), *[spawn(HUMAN, k, at, "Reinforcements") for k in kinds], say(line), *disable(name + other)],
            Parts=[name + " (event)", when]))
reinforce("7.24 Four of ours lost", UnitKilled, ["Grunt Federation Variant", "Grunt Federation Variant", "APC", "Rocket Artillery", "Tank Federation Variant"],
    ("Gena", "Four units down. Command is sending two squads, an APC, a rocket battery and a tank. Make them count."), Side=HUMAN, Count=4)
for name, at, who, line in (
        ("7.25 Jori's old bunker", JORIS_BUNKER, "Anna", "Good, you've reached Jori's old bunker. I've got an IFV, a squad and supplies coming up behind you."),
        ("7.26 The southern bunker", SOUTH_BUNKER, "Gena", "That bunker anchors the southern road. Reinforcements and supplies are on their way."),
        ("7.27 The southern bridge", SOUTH_BRIDGE, "Anna", "The bridge is ours. An IFV, a squad and fresh supplies are crossing now.")):
    reinforce(name, UnitsInArea, ["Grunt Federation Variant", "Supplies", "Supplies", "IFV", "Truck"], (who, line), Side=HUMAN, **area(at, 1))
add(trigger("7.28 On their capital", UnitsInArea, [
    *[spawn(BLAKIA, k, BLAKIA_HQ, "Capital Guard", out_of_sight=True) for k in ("Grunt Union Variant", "Grunt Union Variant", "Bandit", "Bandit", "Tank Rebel Variant", "Artillery")],
    say(("Blakian Elder", "They dare march on our capital? Every Blakian who can hold a rifle, to me!"), ("Blakian Elder", "Blakia will never fall!")), FANATICS], Side=HUMAN, **area(BLAKIA_HQ, 3)))

# ---------------------------------------------------------------- defeat
add(trigger("7.40 Jori starves", UnitKilled, [say(
    ("Jori", "I can't go on like this..."),
    ("Anna", "Orlov has surrendered. This is an unmitigated catastrophe and national embarrassment.")),
    {"Type": Lose, "Side": HUMAN}], Side=ANY, UnitTag="Jori", Value=2))
add(trigger("7.41 Jori killed", UnitKilled, [cam_unit("{unit}"), say(
    ("Jori", "I... I can't... My fa... th..."),
    ("Anna", "Orlov is dead. Kristoff is going to have your head for this. And mine.")),
    {"Type": Lose, "Side": HUMAN}], Side=ANY, UnitTag="Jori", Value=1))
add(trigger("7.42 Wiped out", UnitsAtMost, [say(("Gena", "The force is wiped out. A total, useless sacrifice.")),
    {"Type": Lose, "Side": HUMAN}], Side=HUMAN, Value=0))

# ---------------------------------------------------------------- write
names = [t["Name"] for t in T]
assert len(names) == len(set(names)), [n for n in names if names.count(n) > 1]
for t in T:
    for p in t.get("Parts", []): assert p in names, (t["Name"], p)
    if t.get("Condition") == AfterTrigger: assert t.get("AfterTrigger") in names, t["Name"]
    for a in t["Actions"]:
        if a["Type"] in (Enable, Disable, Reset) and a.get("Trigger"): assert a["Trigger"] in names, (t["Name"], a["Trigger"])
d["script"] = {"Triggers": T}
unity_dat.write(OUT, d, ROOT)
print(len(T), "triggers;", len(units), "units on the board; the Union's force:", len(union_force))
