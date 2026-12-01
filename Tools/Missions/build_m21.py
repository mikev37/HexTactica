"""Act 2, mission 1: Savannah Sunrise, from the owner's map (2.1 Proposal.dat, main 4cb58a9; copied to maps/2.1-proposed.dat):
writes 2.1 Savannah Sunrise.dat.

Run: python3 Tools/Missions/build_m21.py <repo root>. The story triggers are in m21_story.yaml (read through scenario.py);
this script sets the sides and rules, orders the turns, tags the units the story names and takes the two ambushers' marks
off the board (they come out of the fog by trigger). Decisions: the project doc MISSION_2_1.md."""
import copy, os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scenario as S

ROOT = sys.argv[1]
OUT = os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/2.1 Savannah Sunrise.dat")
d = S.load(os.path.join(HERE, "maps", "2.1-proposed.dat"))
US, REBELS, AN, WARLORDS = 0, 112, 113, 114
PALACE, REBEL_VILLAGE, WARLORD_VILLAGE = (3, 4), (-3, -3), (4, -7)
PATROL, REBEL_MARK, WARLORD_MARK = (-1, 2), (-2, 2), (0, 1)   # (the ambushers' marks: m21_story.yaml spawns them there)

# ---------------------------------------------------------------- sides and rules
def side(pid, ai, eliminable, profile, banned):
    p = next(x for x in d["players"] if x["id"] == pid)
    p.update({"AI": ai, "aiProfile": profile, "eliminable": eliminable, "team": 0, "money": 0, "bannedUnits": banned})   # (team 0: a free-for-all)
# Act 2's kits (owner, 2026-11-29; ACT_2_PLANNING.md): each side's profile and the units it may never buy.
# (Owner, 2026-11-30: no air tankers, cargo planes or marines for the player anywhere in Act 2.)
side(US, False, True, "", "Heavy Artillery,Conscript,AirTanker,Cargo Plane,Marine")
side(REBELS, True, False, "Mado Rebels", "")
side(AN, True, False, "Mado Peacekeepers", "Conscript")
side(WARLORDS, True, False, "Mado Warlords", "Grunt,Marine")
# Turns run down the list from the active side, so this order plays us, then the Rebels, the Peacekeepers, the Warlords:
# the Rebels' ambush comes straight after the turn we find Patrol 7, and the Warlords' before our next.
order = [US, WARLORDS, AN, REBELS]
d["players"] = [next(x for x in d["players"] if x["id"] == i) for i in order]
# (Day 0: the owner's map was saved on day 1, and a file starts on the day it was saved on, which put every
# "day N" trigger a round early.)
d.update({"day": 0, "active": US, "purchases": "on", "allowedUnits": "Grunt,Supplies", "fog": "on", "factionSpecialUnits": "on",
          "allies": "on", "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})   # (only the triggers end it)
d["description"] = "Welcome to Mado, Commander. Or should I say ex-Commander? Don't worry, the FCI takes care of their own."
d["winText"], d["lossText"] = "The mines are ours!", "You disappoint me."   # (Asiri's and Serge's lines)

# ---------------------------------------------------------------- buildings
for b in d["buildings"]:
    xy = (b["x"], b["y"])
    # (Owner, 2026-11-30: the palace is neutral, then ours. An HQ supplies only its home side while that side holds it, so
    # its home is us from the start and it is given to us at the arrival: neutral until then, our natural HQ after.)
    if xy == PALACE: assert S.bkind(b) == "HQ" and b["owner_id"] == -1; b.update({"hasHome": True, "home_id": US})
    if xy == REBEL_VILLAGE: assert S.bkind(b) == "Village" and b["owner_id"] == REBELS
    if xy == WARLORD_VILLAGE: assert S.bkind(b) == "Village" and b["owner_id"] == WARLORDS

# ---------------------------------------------------------------- units: the guards tagged, the ambushers' marks taken off
units, tags = [], {}
for u in d["units"]:
    u = copy.deepcopy(u); k = S.kind(u); xy = (u["x"], u["y"])
    if xy in (REBEL_MARK, WARLORD_MARK): continue
    if u["owner_id"] == AN and xy == PATROL: u["personalName"] = "Patrol 7"
    elif u["owner_id"] == REBELS and S.dist(xy, REBEL_VILLAGE) <= 4: u["personalName"] = "Rebel Guard"
    elif u["owner_id"] == WARLORDS and S.dist(xy, WARLORD_VILLAGE) <= 4: u["personalName"] = "Warlord Guard"
    tags[u.get("personalName") or "-"] = tags.get(u.get("personalName") or "-", 0) + 1
    units.append(u)
assert len(units) == len(d["units"]) - 2, "the two ambushers' marks"
d["units"] = units
print("units:", tags)

# ---------------------------------------------------------------- the story
d["script"] = {"Triggers": S.from_yaml(open(os.path.join(HERE, "m21_story.yaml"), encoding="utf-8").read(), d)}
for p in S.check(d): print("  check:", p)
for b in d["buildings"]:   # (a warning, not an error: a home other than the owner can be meant, as the palace's is)
    if b.get("hasHome") and b["home_id"] != b["owner_id"]: print("  note: %s (%d,%d) is owned by %d, home %d" % (S.bkind(b), b["x"], b["y"], b["owner_id"], b["home_id"]))
S.save(OUT, d)
print("%s: %d triggers, %d units on the board" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"])))
