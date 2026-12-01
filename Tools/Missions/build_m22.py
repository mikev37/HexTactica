"""Act 2, mission 2: Desert Quartet, from the owner's map (2.2Proposal.dat, main e127220; copied to maps/2.2-proposed.dat):
writes 2.2 Desert Quartet.dat. The Rebels and the Warlords swap places (owner, 2026-11-30: the stealth lessons come
earlier, the Rebels nearer us): the builder swaps their buildings and puts each side's units where the other's stood.

Run: python3 Tools/Missions/build_m22.py <repo root>. The story triggers are in m22_story.yaml; this script sets the
sides (Act 2's kits and profiles) and the rules. Decisions: the project doc MISSION_2_2.md."""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scenario as S

ROOT = sys.argv[1]
OUT = os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/2.2 Desert Quartet.dat")
d = S.load(os.path.join(HERE, "maps", "2.2-proposed.dat"))
US, AN, WARLORDS, REBELS = 0, 112, 113, 114

# ---------------------------------------------------------------- the Rebels and the Warlords swap places (owner, 2026-11-30)
swap = {WARLORDS: REBELS, REBELS: WARLORDS}
for b in d["buildings"]:
    # (Owner and home both: an HQ supplies only its home side, so a swapped owner alone left both HQs supplying nobody.)
    if b["owner_id"] in swap: b["owner_id"] = swap[b["owner_id"]]
    if b.get("hasHome") and b.get("home_id") in swap: b["home_id"] = swap[b["home_id"]]
spots = {sd: sorted([u for u in d["units"] if u["owner_id"] == sd], key=lambda u: (u["x"], u["y"])) for sd in (WARLORDS, REBELS)}
assert len(spots[WARLORDS]) == len(spots[REBELS])
for w, r in zip(spots[WARLORDS], spots[REBELS]):
    (w["x"], w["y"], w["z"]), (r["x"], r["y"], r["z"]) = (r["x"], r["y"], r.get("z", 0)), (w["x"], w["y"], w.get("z", 0))

def side(pid, name, ai, eliminable, profile, banned):
    p = next(x for x in d["players"] if x["id"] == pid)
    assert p["personal_name"] == name, (pid, p["personal_name"])
    p.update({"AI": ai, "aiProfile": profile, "eliminable": eliminable, "team": 0, "money": 0, "bannedUnits": banned})   # (team 0: free-for-all)
# Act 2's kits (owner, 2026-11-29; ACT_2_PLANNING.md).
# (Owner, 2026-11-30: no air tankers, cargo planes or marines for the player anywhere in Act 2.)
side(US, "PMC Vyking", False, True, "", "Heavy Artillery,Conscript,AirTanker,Cargo Plane,Marine")
side(AN, "Peacekeepers", True, False, "Mado Peacekeepers", "Conscript")
side(WARLORDS, "Warlords", True, False, "Mado Warlords", "Grunt,Marine")
side(REBELS, "Rebels", True, False, "Mado Rebels", "")
# (Day 0: the owner's map was saved on day 1, and a file starts on the day it was saved on, which put every
# "day N" trigger a round early.)
d.update({"day": 0, "active": US, "purchases": "on", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "on",
          "allies": "on", "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})   # (only the triggers end it)
d["description"] = "Secure a former Colonial army base. This will be our new forward operating base, and will be key to securing the region."
d["winText"], d["lossText"] = "Looks like our work here is done.", "There goes our bonus."   # (Serge's lines)

hqs = {b["owner_id"]: (b["x"], b["y"]) for b in d["buildings"] if S.bkind(b) == "HQ"}
assert hqs == {US: (-11, 11), AN: (-5, -3), REBELS: (8, 2), WARLORDS: (11, -11)}, hqs
assert any(S.bkind(b) == "Runway" and (b["x"], b["y"]) == (-10, 1) and b["owner_id"] == -1 for b in d["buildings"])
assert any(S.bkind(b) == "ArmyBase" and (b["x"], b["y"]) == (-6, 9) and b["owner_id"] == -1 for b in d["buildings"])
for u in d["units"]:
    if u["owner_id"] == AN: assert S.dist((u["x"], u["y"]), (-4, -3)) <= 4   # (inside their ground)
for b in d["buildings"]:   # (a warning, not an error: a home other than the owner can be meant, as 2.1's palace's is)
    if b.get("hasHome") and b["home_id"] != b["owner_id"]: print("  note: %s (%d,%d) is owned by %d, home %d" % (S.bkind(b), b["x"], b["y"], b["owner_id"], b["home_id"]))

d["script"] = {"Triggers": S.from_yaml(open(os.path.join(HERE, "m22_story.yaml"), encoding="utf-8").read(), d)}
for p in S.check(d): print("  check:", p)
S.save(OUT, d)
print("%s: %d triggers, %d units" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"])))
