"""Act 2, mission 2, from the owner's map (2.2Proposal.dat, main e127220; copied to maps/2.2-proposed.dat): writes
2.2 Army Base.dat (the title is a placeholder: the script gives the mission none).

Run: python3 Tools/Missions/build_m22.py <repo root>. The story triggers are in m22_story.yaml; this script sets the
sides (Act 2's kits and profiles) and the rules. Decisions: the project doc MISSION_2_2.md."""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scenario as S

ROOT = sys.argv[1]
OUT = os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/2.2 Army Base.dat")
d = S.load(os.path.join(HERE, "maps", "2.2-proposed.dat"))
US, AN, WARLORDS, REBELS = 0, 112, 113, 114

def side(pid, name, ai, eliminable, profile, banned):
    p = next(x for x in d["players"] if x["id"] == pid)
    assert p["personal_name"] == name, (pid, p["personal_name"])
    p.update({"AI": ai, "aiProfile": profile, "eliminable": eliminable, "team": 0, "money": 0, "bannedUnits": banned})   # (team 0: free-for-all)
# Act 2's kits (owner, 2026-11-29; ACT_2_PLANNING.md).
side(US, "PMC Vyking", False, True, "", "Heavy Artillery,Conscript")
side(AN, "Peacekeepers", True, False, "Mado Peacekeepers", "Conscript")
side(WARLORDS, "Warlords", True, False, "Mado Warlords", "Grunt,Marine")
side(REBELS, "Rebels", True, False, "Mado Rebels", "")
d.update({"active": US, "purchases": "on", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "off",
          "allies": "on", "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})   # (only the triggers end it)
d["description"] = "Secure a former Colonial army base. This will be our new forward operating base, and will be key to securing the region."
d["winText"], d["lossText"] = "Looks like our work here is done.", "There goes our bonus."   # (Serge's lines)

hqs = {b["owner_id"]: (b["x"], b["y"]) for b in d["buildings"] if S.bkind(b) == "HQ"}
assert hqs == {US: (-11, 11), AN: (-5, -3), WARLORDS: (8, 2), REBELS: (11, -11)}, hqs
assert any(S.bkind(b) == "Runway" and (b["x"], b["y"]) == (-10, 1) and b["owner_id"] == -1 for b in d["buildings"])
assert any(S.bkind(b) == "ArmyBase" and (b["x"], b["y"]) == (-6, 9) and b["owner_id"] == -1 for b in d["buildings"])
for u in d["units"]:
    if u["owner_id"] == AN: assert S.dist((u["x"], u["y"]), (-4, -3)) <= 4   # (inside their ground)

d["script"] = {"Triggers": S.from_yaml(open(os.path.join(HERE, "m22_story.yaml"), encoding="utf-8").read(), d)}
for p in S.check(d): print("  check:", p)
S.save(OUT, d)
print("%s: %d triggers, %d units" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"])))
