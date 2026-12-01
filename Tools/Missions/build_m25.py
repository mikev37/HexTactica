"""Act 2, mission 5: Evacuation, from the owner's map (2.5 Proposal.dat, main 9f2bea0; copied to maps/2.5-proposed.dat):
writes 2.5 Evacuation.dat.

Run: python3 Tools/Missions/build_m25.py <repo root>. The story triggers are in m25_story.yaml; this script sets the sides
(Act 2's kits and profiles) and rules. Decisions: the project doc MISSION_2_5.md."""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scenario as S

ROOT = sys.argv[1]
OUT = os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/2.5 Evacuation.dat")
d = S.load(os.path.join(HERE, "maps", "2.5-proposed.dat"))
US, AN, REBELS = 0, 112, 113
EXTRACTION = (10, -13)   # (the road's end at the north-east edge: owner, "they follow the road")

def side(pid, name, ai, profile, banned):
    p = next(x for x in d["players"] if x["id"] == pid)
    assert p["personal_name"] == name, (pid, p["personal_name"])
    p.update({"AI": ai, "aiProfile": profile, "eliminable": pid == US, "team": 0, "money": 0, "bannedUnits": banned})
# (Owner, 2026-11-30: no air tankers, cargo planes or marines for the player anywhere in Act 2.)
side(US, "PMC Vyking", False, "", "Heavy Artillery,Conscript,AirTanker,Cargo Plane,Marine")
side(AN, "Peacekeepers", True, "Mado Peacekeepers", "Conscript")   # (owner: low aggression)
side(REBELS, "Rebels", True, "Mado Rebels", "")
# Turns run down the list from the active side: us, Rebels, Peacekeepers.
# (Day 0: the owner's map was saved on day 1, and a file starts on the day it was saved on, which put every
# "day N" trigger a round early.)
d.update({"day": 0, "active": US, "purchases": "on", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "on",
          "allies": "on", "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})   # (only the triggers end it)
d["description"] = ("With the warlords defeated and Mado united, the remnants of the Allied Nations peacekeeping force are finally "
                    "withdrawing. We have a mandate from the president to secure the interior of the country and replace them before "
                    "the rebels can seize their equipment.")
d["winText"], d["lossText"] = "The rebellion is broken!", "We got our asses kicked. That's how."   # (Asiri's and Serge's lines)

hqs = {b["owner_id"]: (b["x"], b["y"]) for b in d["buildings"] if S.bkind(b) == "HQ"}
assert hqs == {US: (8, 1), REBELS: (-6, -7)}, hqs
T = {(t["x"], t["y"]): t for t in d["tiles"]}
assert "Road" in T[EXTRACTION]["terrain"], T[EXTRACTION]

d["script"] = {"Triggers": S.from_yaml(open(os.path.join(HERE, "m25_story.yaml"), encoding="utf-8").read(), d)}
for p in S.check(d): print("  check:", p)
for b in d["buildings"]:
    if b.get("hasHome") and b["home_id"] != b["owner_id"]: print("  note: %s (%d,%d) is owned by %d, home %d" % (S.bkind(b), b["x"], b["y"], b["owner_id"], b["home_id"]))
S.save(OUT, d)
print("%s: %d triggers, %d units, %d buildings" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"]), len(d["buildings"])))
