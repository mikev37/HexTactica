"""Act 1, mission 8: Trial by Combat, from the owner's map (maps/1.8-proposed.dat, main 9bd07b6): writes 1.8 Trial by Combat.dat.

Run: python3 Tools/Missions/build_m8.py <repo root>. The story triggers are in m8_story.yaml (read through scenario.py);
this script sets the sides, takes the reinforcement marks and the later arrivals off the board, puts Gurgen's hideout in
place of the loyalist HQ, and writes the generated triggers: the waves, the reinforcements and the spawns with Anna.
Decisions: the project doc MISSION_1_8.md."""
import copy, json, os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scenario as S

ROOT = sys.argv[1]
OUT = os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/1.8 Trial by Combat.dat")
d = S.load(os.path.join(HERE, "maps", "1.8-proposed.dat"))
US, JORI, LOYAL = 0, 112, 113
OUR_HQ, DECOY, JORI_HQ, INTOPS, HIDEOUT = (12, 0), (2, -1), (-12, 0), (-3, -6), (0, -11)
# (Owner, 2026-11-30: the Int Ops and Anna swap places. On the owner's map the Int Ops is at (8,-12) and Anna's mark at (-3,-6).)
MAP_INTOPS = (8, -12)
FOBS = [(11, -9), (-13, 9), (-5, 10)]
# A wave is 10 units split between the loyalists' four places (owner, 2026-11-29): each place's share comes on at the
# map edge nearest it (away from both Federation HQs), only while the loyalists still hold it.
SOURCES = [  # (name, the place, its kind, where its share comes on, its share)
    ("the hideout", HIDEOUT, "Hideout", (0, -13), ["Supplies", "Truck", "Artillery"]),
    ("FOB 1", FOBS[0], "FOB", (13, -9), ["Recon Union Variant", "Grunt Union Variant", "Bandit"]),
    ("FOB 2", FOBS[1], "FOB", (-13, 10), ["Grunt Union Variant", "Bandit"]),
    ("FOB 3", FOBS[2], "FOB", (-6, 13), ["Bandit", "Bandit"]),
]
assert sum(len(s[4]) for s in SOURCES) == 10
ANNA_AT = MAP_INTOPS
OUR_ROCKETS = (5, 6)                         # the one rocket launcher we start with; the other two come with the reinforcements
BLAKIAN = {"Conscript": "Bandit", "Grunt": "Grunt Union Variant", "Recon": "Recon Union Variant", "IFV": "IFV Union Variant"}

# ---------------------------------------------------------------- sides and rules
def side(pid, name, faction, ai, profile, eliminable, team):
    p = next(x for x in d["players"] if x["id"] == pid)
    p.update({"personal_name": name, "AI": ai, "aiProfile": profile, "eliminable": eliminable, "team": team, "factionName": faction, "money": 0})
side(US, "Army Group Central", "Federation", False, "", True, 1)
side(JORI, "Army Group Blue", "Federation", True, "Jori All In (cheat)", False, 1)   # (sees through the fog until 8.8; team 3 from 8.13)
side(LOYAL, "Blakian Loyalists", "", True, "Blakian Loyalists", False, 2)
d.update({"day": 0, "purchases": "off", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "off", "allies": "on",
          "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})   # (only the triggers end it)
d["description"] = ("With peace tentatively restored, you are sent to oversee a demilitarized zone. The new Blakian government, backed by "
                    "the Blue Sun Federation, is suppressing \"loyalist\" resistance. Your mission is to maintain order, but the real "
                    "objective is to manage a political tinderbox.")
d["winText"], d["lossText"] = "Jori is in custody.", "A total debacle."   # (Claude's)

# ---------------------------------------------------------------- buildings: Gurgen's hideout, full FOBs
for b in d["buildings"]:
    xy = (b["x"], b["y"])
    if xy == HIDEOUT:
        assert S.bkind(b) == "HQ" and b["owner_id"] == LOYAL
        b["gameobject_name"] = "Hideout(Clone)"
    if xy in FOBS: b["supplies"] = 6
    if xy == OUR_HQ: assert S.bkind(b) == "HQ" and b["owner_id"] == US
    if xy in (DECOY, JORI_HQ): assert S.bkind(b) == "HQ" and b["owner_id"] == JORI
    if xy == MAP_INTOPS:
        assert S.bkind(b) == "Int. Ops" and b["owner_id"] == JORI
        b["owner_id"] = -1   # (neutral: owner, 2026-11-29)
        b["x"], b["y"] = INTOPS   # (moved: its tile and the one it leaves are set below)
tiles = {(t["x"], t["y"]): t for t in d["tiles"]}
ops_ground = tiles[MAP_INTOPS]["terrain"]
tiles[MAP_INTOPS]["terrain"], tiles[MAP_INTOPS]["under"] = tiles[MAP_INTOPS]["under"] or "Grassland", ""
tiles[INTOPS]["under"], tiles[INTOPS]["terrain"] = tiles[INTOPS]["terrain"], ops_ground
# His real HQ is not on the board (nor in the briefing) until the decoy is found: 8.13b puts it there (owner, 2026-11-29).
# So are his 3 bunkers round it, and its tile is road, not the HQ's urban ground (owner, 2026-11-29: "a dead giveaway").
hq_bunkers = [(b["x"], b["y"]) for b in d["buildings"] if S.bkind(b) == "Bunker" and b["owner_id"] == JORI and S.dist((b["x"], b["y"]), JORI_HQ) <= 6]
assert len(hq_bunkers) == 3, hq_bunkers
d["buildings"] = [b for b in d["buildings"] if (b["x"], b["y"]) != JORI_HQ and (b["x"], b["y"]) not in hq_bunkers]
for t in d["tiles"]:
    xy = (t["x"], t["y"])
    if xy == JORI_HQ: t["terrain"], t["under"] = "Road", ""
    elif xy in hq_bunkers: t["terrain"], t["under"] = t["under"] or "Grassland", ""

# ---------------------------------------------------------------- units: reinforcement marks and later arrivals off the board
reinforce = {US: [], JORI: []}
with_anna, hq_guard = [], []
units = []
for u in d["units"]:
    u = copy.deepcopy(u); k = S.kind(u); xy = (u["x"], u["y"])
    if u["owner_id"] in reinforce and u.get("personalName"):     # (the owner named every reinforcement mark)
        reinforce[u["owner_id"]].append((k, xy)); continue
    if u["owner_id"] == US and k == "Rocket Artillery" and xy != OUR_ROCKETS:   # (one rocket launcher on the field, two with the reinforcements: owner)
        reinforce[US].append((k, xy)); continue
    if k == "Anna": continue
    if u["owner_id"] == JORI and k.startswith("Conscript"): with_anna.append((k, xy)); continue
    if u["owner_id"] == JORI and S.dist(xy, JORI_HQ) <= 4: hq_guard.append((k, xy)); continue   # (with his reinforcements, 8.17)
    if u["owner_id"] == LOYAL and k in BLAKIAN: u["gameobject_name"] = BLAKIAN[k] + "(Clone)"
    u["transporterIndexPlusOne"] = 0
    units.append(u)
d["units"] = units
print("reinforcements: ours %d, Jori's %d; with Anna: %d conscripts; with his HQ: %s" % (len(reinforce[US]), len(reinforce[JORI]), len(with_anna), hq_guard))

# ---------------------------------------------------------------- the story (YAML) and the generated triggers
story = S.from_yaml(open(os.path.join(HERE, "m8_story.yaml"), encoding="utf-8").read(), d)
C = S.ENUMS["TriggerCondition"]; A = S.ENUMS["TriggerActionType"]
def trig(name, cond, actions, **f):
    t = {"Name": name, "Condition": C[cond], "Actions": actions}; t.update(f); return t
def spawn(side_id, kind, xy, tag, out_of_sight=False):
    return {"Type": A["SpawnUnit"], "Side": side_id, "UnitKind": kind, "TileX": xy[0], "TileY": xy[1], "Count": 1, "Value": 6,
            "UnitTag": tag, "ReadyToAct": True, "OutOfSight": out_of_sight}
def say(*lines): return {"Type": A["Dialogue"], "Lines": [{"Character": c, "Text": t} for c, t in lines]}
gen = []

# 8.4: his rockets hit one of ours his side couldn't see: Anna comes in behind his lines, with his conscripts in the north.
gen.append(trig("Rockets hit us unseen", "UnitAttacked", [], Enabled=False, Side=US, KilledBy=JORI, KillerKind="Rocket Artillery", Unseen=True))
gen.append(trig("8.4 He's cheating", "AnyOf", [
    say(("Anna", "Commander, it looks like Jori has a friend on the comms monitoring your transmissions; he can see the whole map. To put it simply, he's cheating.")),
    spawn(US, "Anna", ANNA_AT, "Anna"), *[spawn(JORI, k, xy, "Jori's Guard") for k, xy in with_anna],
    {"Type": A["CameraFocus"], "AtUnit": "Anna", "Zoom": 17, "Seconds": 0.8},
    say(("Anna", "Commander, I'm behind enemy lines. You'll have to guide me to the Operations room."),
        ("Anna", "Just... try to remember who's in charge here. And don't get any funny ideas.")),
    {"Type": A["ShowMarker"], "Marker": "Highlight", "MarkerId": "ops", "TileX": INTOPS[0], "TileY": INTOPS[1], "Text": "Operations room"},
    {"Type": A["CameraFocus"], "TileX": INTOPS[0], "TileY": INTOPS[1], "Zoom": 17, "Seconds": 0.8},
    say(("", "Objective: Guide Anna to the Operations room.")),
    {"Type": A["HideMarker"], "MarkerId": "ops"}],
    Parts=["Rockets hit us unseen", "Two turns of mutiny"]))   # (the timer: owner, 2026-11-29)

# The waves: every 3 turns from day 3 (the loyalists' turn), each place still the loyalists' sends its share, and an FOB is
# restocked as its share comes; none once the hideout falls.
waves = []
for i, (label, at, bk, entry, share) in enumerate(SOURCES):
    held = "%s theirs" % (label[0].upper() + label[1:])
    gen.append(trig(held, "BuildingOwned", [], Enabled=False, Side=LOYAL, BuildingKind=bk, InArea=True, TileX=at[0], TileY=at[1]))
    for first, day, tag in ((True, 3, "First Wave"), (False, 6, "Wave")):
        name = ("First wave from %s" if first else "Wave from %s") % label
        part = "Loyalists' day %d" % day
        if not any(t["Name"] == part for t in gen):
            gen.append(trig(part, "DayReached", [], Enabled=False, Side=LOYAL, Value=day))
        acts = [spawn(LOYAL, k, entry, tag, out_of_sight=True) for k in share]
        if bk == "FOB":
            acts.append({"Type": A["RepairBuilding"], "BuildingSide": LOYAL, "BuildingKind": "FOB", "InArea": True, "TileX": at[0], "TileY": at[1]})
        gen.append(trig(name, "AllOf", acts, Parts=[part, held], **({} if first else {"Repeat": True, "RepeatEvery": 3, "TurnsOf": LOYAL})))
        waves.append(name)
# (The first wave's trigger the story's "First wave here" waits on is FOB 1's: point it at any of the three.)
for t in story:
    if t["Name"] == "First wave here":
        t.update({"Condition": C["AnyOf"], "Parts": ["First wave out from %s" % src[0] for src in SOURCES]}); t.pop("AfterTrigger", None)
for src in SOURCES:
    gen.append(trig("First wave out from %s" % src[0], "AfterTrigger", [], Enabled=False, AfterTrigger="First wave from %s" % src[0]))
for t in story:
    if t["Name"] in ("8.14 Gurgen brought to justice", "8.14a Gurgen found and brought to justice"):
        t["Actions"] += [{"Type": A["DisableTrigger"], "Trigger": w} for w in waves]

for t in story:
    if t["Name"] == "8.13b The decoy":
        i = next(n for n, a in enumerate(t["Actions"]) if a["Type"] == A["PlaceBuilding"]) + 1
        t["Actions"][i:i] = [{"Type": A["PlaceBuilding"], "Side": JORI, "BuildingKind": "HQ", "TileX": JORI_HQ[0], "TileY": JORI_HQ[1]},
                             *[{"Type": A["PlaceBuilding"], "Side": JORI, "BuildingKind": "Bunker", "TileX": x, "TileY": y} for x, y in hq_bunkers]]
# 8.17 / 8.18: the turn after the decoy is found, Jori's reinforcements by his real HQ, then ours by ours.
gen.append(trig("8.17 Jori's reinforcements", "AllOf", [
    *[spawn(JORI, k, xy, "Jori's Reinforcements") for k, xy in reinforce[JORI]],
    *[spawn(JORI, k, xy, "Jori's HQ Guard") for k, xy in hq_guard],   # (not before: owner, 2026-11-29)
    say(("Jori", "I have reinforcements on the way; you'll never take me!"))], Enabled=False, Parts=["A turn of Jori's since the decoy"]))
gen.append(trig("8.18 Our reinforcements", "AllOf", [
    *[spawn(US, k, xy, "Reinforcements") for k, xy in reinforce[US]],
    {"Type": A["RevealArea"], "MarkerId": "Jori's HQ", "On": False},   # (his HQ shown through his turn only)
    say(("Jori", "Kill them all. Leave no witnesses.")),   # (owner, 2026-11-29)
    {"Type": A["CameraFocus"], "TileX": OUR_HQ[0], "TileY": OUR_HQ[1], "Zoom": 17, "Seconds": 0.8},
    say(("Anna", "We always knew this would be a possibility. I'm sending you extra troops to end this mutiny and bring him in."))],
    Enabled=False, Parts=["A turn of ours since the decoy"]))

# 8.4 after 8.18: when both are met at the same turn start, Anna's cheating line comes after the reinforcements (owner, 2026-11-29).
gen.append(gen.pop(next(i for i, t in enumerate(gen) if t["Name"] == "8.4 He's cheating")))
d["script"] = {"Triggers": story + gen}
problems = S.check(d)
for p in problems: print("  check:", p)
S.save(OUT, d)
print("%s: %d triggers, %d units on the board" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"])))
