"""Act 2, mission 6: Heat Haze, from the owner's map (2.6 Proposal.dat; copied to maps/2.6-proposed.dat): writes 2.6 Heat Haze.dat.

Run: python3 Tools/Missions/build_m26.py <repo root>. The story triggers are in m26_story.yaml; this script sets the sides
(Act 2's kits and profiles) and rules, hides the Empire's base and the Rebels' bases, and writes the reveals into the story's
triggers. Decisions: the project doc MISSION_2_6.md."""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scenario as S

ROOT = sys.argv[1]
OUT = os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/2.6 Heat Haze.dat")
d = S.load(os.path.join(HERE, "maps", "2.6-proposed.dat"))
US, EMPIRE, REBELS, COALITION = 0, 112, 113, 114
FOB_EAST, FOB_WEST, REBEL_HQ, EMPIRE_HQ = (11, -8), (-11, -3), (9, -13), (0, -14)

def side(pid, name, ai, profile, banned, team=0, faction=None):
    p = next(x for x in d["players"] if x["id"] == pid)
    assert p["personal_name"] == name, (pid, p["personal_name"])
    p.update({"AI": ai, "aiProfile": profile, "eliminable": pid == US, "team": team, "money": 0, "bannedUnits": banned})
    if faction: p["factionName"] = faction
# (Owner, 2026-11-30: no air tankers, cargo planes or marines for the player anywhere in Act 2.)
side(US, "PMC Vyking", False, "", "Heavy Artillery,Conscript,AirTanker,Cargo Plane,Marine")
side(EMPIRE, "Empire", True, "Mado Empire", "", team=1)       # (the script: the Rebels are allied to the Empire)
side(REBELS, "Rebels", True, "Mado Rebels", "", team=1)
side(COALITION, "Coalition", True, "Mado Coalition", "", faction="Coalition")   # (the map had it as Empire: owner, Coalition is Coalition)
# Turns run down the list from the active side: us, Coalition, Rebels, Empire.
# (Day 0: the owner's map was saved on day 1, and a file starts on the day it was saved on, which put every
# "day N" trigger a round early.)
d.update({"day": 0, "active": US, "purchases": "on", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "on",
          "allies": "on", "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})   # (only the triggers end it)
d["description"] = ("The rebellion is more resilient than we thought. They're still getting advanced weapons from somewhere. "
                    "Anna is tracking the source, while we secure the territory from their desperate attacks.")
d["winText"], d["lossText"] = "This is a total clusterfuck.", "We lost the trail. Finja is too careful."   # (Serge's and Anna's lines)

hqs = {b["owner_id"]: (b["x"], b["y"]) for b in d["buildings"] if S.bkind(b) == "HQ"}
assert hqs == {US: (-10, 13), REBELS: REBEL_HQ, EMPIRE: EMPIRE_HQ}, hqs
T = {(t["x"], t["y"]): t for t in d["tiles"]}

# ---------------------------------------------------------------- the Empire's base: off the board until Anna finds it
# (Owner, 2026-11-30: its base and units do not exist until Anna enters one of the mountains of the ring; every building
# brown mountains till then.) The tiles keep no ground under them, so the buildings put back show their own.
base = [b for b in d["buildings"] if b["owner_id"] == EMPIRE]
army = [u for u in d["units"] if u["owner_id"] == EMPIRE]
d["buildings"] = [b for b in d["buildings"] if b["owner_id"] != EMPIRE]
d["units"] = [u for u in d["units"] if u["owner_id"] not in (EMPIRE, COALITION)]   # (the destroyer comes on day 3)
for b in base:
    t = T[(b["x"], b["y"])]; t["terrain"], t["under"] = "Brown Mountains", ""
assert len(base) == 11 and len(army) == 22, (len(base), len(army))

# ---------------------------------------------------------------- the Rebels' bases, disguised (1.8's Hideout way: they supply)
# Camouflaged FOB / HQ (Resources/CampaignBuildings): an FOB or HQ that draws nothing and gives its tile mesa or forest
# ground; the file keeps the ground shown and the ground under it, as a save does.
for xy, kind, ground in ((FOB_EAST, "Camouflaged FOB", "Mesa"), (FOB_WEST, "Camouflaged FOB", "Mesa"), (REBEL_HQ, "Camouflaged HQ", "Forest")):
    b = next(b for b in d["buildings"] if (b["x"], b["y"]) == xy)
    assert b["owner_id"] == REBELS and S.bkind(b) == kind.split()[-1], b
    b["gameobject_name"], b["personal_name"] = kind + "(Clone)", ground
    if kind.endswith("FOB"): b["supplies"] = b["suppliesMax"]   # (stocked: they supply the Rebels from the start)
    t = T[xy]; assert t["terrain"] == "Urban" and t["under"] in ("Barrens", "Grassland"), t
    t["terrain"] = ground

story = S.from_yaml(open(os.path.join(HERE, "m26_story.yaml"), encoding="utf-8").read(), d)
C = S.ENUMS["TriggerCondition"]; A = S.ENUMS["TriggerActionType"]
byname = {t["Name"]: t for t in story}

def reveal(xy, kind):
    return [{"Type": A["PlaceBuilding"], "BuildingKind": "None", "TileX": xy[0], "TileY": xy[1]},
            {"Type": A["PlaceBuilding"], "Side": REBELS, "BuildingKind": kind, "TileX": xy[0], "TileY": xy[1]},
            {"Type": A["CameraFocus"], "TileX": xy[0], "TileY": xy[1], "Zoom": 17, "Seconds": 0.8}]
for name, xy, kind in (("2.6 FOB east found first", FOB_EAST, "FOB"), ("2.6 FOB east found second", FOB_EAST, "FOB"),
                       ("2.6 FOB west found first", FOB_WEST, "FOB"), ("2.6 FOB west found second", FOB_WEST, "FOB"),
                       ("2.6 Rebel HQ found", REBEL_HQ, "HQ")):
    byname[name]["Actions"] = reveal(xy, kind) + byname[name]["Actions"]

# The base's reveal: after "This is Empire tech!", the buildings and the ground army where the map has them (the bomber
# with them: "aircraft"; the fighters come on its second turn, by the script).
t = byname["2.6 The Empire's base"]
at = next(i for i, a in enumerate(t["Actions"]) if a["Type"] == A["Dialogue"]) + 1
put = [{"Type": A["PlaceBuilding"], "Side": EMPIRE, "BuildingKind": S.bkind(b), "TileX": b["x"], "TileY": b["y"]} for b in base]
put += [{"Type": A["SpawnUnit"], "Side": EMPIRE, "UnitKind": S.kind(u), "TileX": u["x"], "TileY": u["y"], "Count": 1, "Value": 6,
         "UnitTag": "Empire Base", "ReadyToAct": True} for u in army if S.kind(u) != "Fighter"]
t["Actions"][at:at] = put

d["script"] = {"Triggers": story}
for p in S.check(d): print("  check:", p)
for b in d["buildings"]:
    if b.get("hasHome") and b["home_id"] != b["owner_id"]: print("  note: %s (%d,%d) is owned by %d, home %d" % (S.bkind(b), b["x"], b["y"], b["owner_id"], b["home_id"]))
S.save(OUT, d)
print("%s: %d triggers, %d units, %d buildings" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"]), len(d["buildings"])))
