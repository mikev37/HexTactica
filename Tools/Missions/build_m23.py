"""Act 2, mission 3: The Deep Desert, from the owner's map (2.3Proposal.dat, main e127220; copied to maps/2.3-proposed.dat):
writes 2.3 The Deep Desert.dat.

Run: python3 Tools/Missions/build_m23.py <repo root>. The story triggers are in m23_story.yaml; this script sets the
sides (Act 2's kits and profiles), the rules, and writes the Rebel waves. Decisions: the project doc MISSION_2_3.md."""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scenario as S

ROOT = sys.argv[1]
OUT = os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/2.3 The Deep Desert.dat")
d = S.load(os.path.join(HERE, "maps", "2.3-proposed.dat"))
US, REBELS, WARLORDS = 0, 112, 113
# The Rebels' waves (owner, 2026-11-30: from the desert, places improvised; second note: they were fighting the Warlords
# more than us): open sand on our side of the map, 11 or more from every Warlord building, 9 to 13 from our HQ and 3 or
# more from any building: west, south, south-east. At each, out of sight, 2 Rebels and a technical (first values).
WAVE_FROM = [(-12, 1), (-3, 11), (1, 9)]
WAVE = ["Rebel", "Rebel", "Recon"]

def side(pid, name, ai, eliminable, profile, banned):
    p = next(x for x in d["players"] if x["id"] == pid)
    assert p["personal_name"] == name, (pid, p["personal_name"])
    p.update({"AI": ai, "aiProfile": profile, "eliminable": eliminable, "team": 0, "money": 0, "bannedUnits": banned})   # (team 0: free-for-all)
# (Owner, 2026-11-30: no air tankers or cargo planes for the player anywhere in Act 2, and no fighters in this mission.)
side(US, "PMC Vyking", False, True, "", "Heavy Artillery,Conscript,AirTanker,Cargo Plane,Fighter")
side(REBELS, "Rebels", True, False, "Mado Rebels", "")
side(WARLORDS, "Warlords", True, False, "Mado Warlords", "Grunt,Marine")
# (Day 0: the owner's map was saved on day 1, and a file starts on the day it was saved on, which put every
# "day N" trigger a round early.)
d.update({"day": 0, "active": US, "purchases": "on", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "on",
          "allies": "on", "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})   # (only the triggers end it)
d["description"] = "The desert holds many secrets, and many resources. We need the oil fields to fund our operations."
d["winText"], d["lossText"] = "Midhat's command is gone, and the oil is ours.", "The desert has reclaimed its own."   # (Serge's and Midhat's lines)

hqs = {b["owner_id"]: (b["x"], b["y"]) for b in d["buildings"] if S.bkind(b) == "HQ"}
assert hqs == {US: (-12, 12), WARLORDS: (4, -5)}, hqs
T = {(t["x"], t["y"]): t for t in d["tiles"]}
for xy in WAVE_FROM: assert T[xy]["terrain"] in ("Sand", "Dune"), (xy, T[xy]["terrain"])
# The villages (owner, 2026-11-30: the player gets little cash to try things with; make them grant a bunch). A building's
# income is its prefab's: the file's "income" isn't read back. So each is a Rich Village (Resources/CampaignBuildings): a
# Village earning 2000 a turn (first value; a plain one earns 500).
for b in d["buildings"]:
    if S.bkind(b) == "Village":
        b["gameobject_name"], b["income"] = "Rich Village(Clone)", 2000
assert sum(1 for b in d["buildings"] if b["gameobject_name"] == "Rich Village(Clone)") == 8

story = S.from_yaml(open(os.path.join(HERE, "m23_story.yaml"), encoding="utf-8").read(), d)
C = S.ENUMS["TriggerCondition"]; A = S.ENUMS["TriggerActionType"]
def spawn(kind, xy, tag):
    return {"Type": A["SpawnUnit"], "Side": REBELS, "UnitKind": kind, "TileX": xy[0], "TileY": xy[1], "Count": 1, "Value": 6,
            "UnitTag": tag, "ReadyToAct": True, "OutOfSight": True}
acts = [spawn(k, xy, "Wave") for xy in WAVE_FROM for k in WAVE]
gen = [
    {"Name": "Rebels' day 3 (wave)", "Condition": C["DayReached"], "Enabled": False, "Side": REBELS, "Value": 3, "Actions": []},
    {"Name": "Rebels' day 6 (wave)", "Condition": C["DayReached"], "Enabled": False, "Side": REBELS, "Value": 6, "Actions": []},
    {"Name": "2.3 First wave", "Condition": C["AllOf"], "Parts": ["Rebels' day 3 (wave)"], "Actions": acts},
    {"Name": "2.3 Waves", "Condition": C["AllOf"], "Parts": ["Rebels' day 6 (wave)"], "Actions": acts,
     "Repeat": True, "RepeatEvery": 3, "TurnsOf": REBELS},   # (days 6, 9, 12 ...)
]
d["script"] = {"Triggers": story + gen}
for p in S.check(d): print("  check:", p)
for b in d["buildings"]:   # (a note, not an error: a home other than the owner can be meant)
    if b.get("hasHome") and b["home_id"] != b["owner_id"]: print("  note: %s (%d,%d) is owned by %d, home %d" % (S.bkind(b), b["x"], b["y"], b["owner_id"], b["home_id"]))
S.save(OUT, d)
print("%s: %d triggers, %d units, %d buildings" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"]), len(d["buildings"])))
