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
# The Rebels' waves (owner, 2026-11-30, 2026-12-01): every 3 days from the Rebels' day 3, 2 units at each of 3 places
# picked at random from 12 spread evenly over the map ("right now it's easy to predict rebels"), among those with nobody
# within 3 (so the three are apart, and not on top of us; and out of sight anyway: Spawn Unit's Out Of Sight). The first
# place picked gets a Rebel and a technical, the other two 2 Rebels each.
# Oil blooms (owner, 2026-11-30, 2026-12-01): one every 3 days on our turn (days 2, 5, 8 ...: between the waves), at one
# of 32 places spread evenly over the sand ("it's easy to camp oil blooms"), picked at random among those free (no oil
# there, nobody on it). A ground unit of ours ending its move on one: +10000 G; a Rebel or Warlord's: +5000 to them
# (owner: not aircraft). Either way, or after 6 of our turns, it is sand again.
# The places are worked out below from the map (Claude's rule): each next one as far as can be from those already chosen.
WAVE_PLACES, OIL_PLACES = 12, 32

def side(pid, name, ai, eliminable, profile, banned):
    p = next(x for x in d["players"] if x["id"] == pid)
    assert p["personal_name"] == name, (pid, p["personal_name"])
    p.update({"AI": ai, "aiProfile": profile, "eliminable": eliminable, "team": 0, "money": 0, "bannedUnits": banned})   # (team 0: free-for-all)
# (Owner, 2026-11-30: no air tankers, cargo planes or marines for the player anywhere in Act 2. Fighters allowed here, second note.)
side(US, "PMC Vyking", False, True, "", "Heavy Artillery,Conscript,AirTanker,Cargo Plane,Marine")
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
def spread(n, ok):
    """n tiles from those where ok(tile) holds, spread evenly: the most central first, then each the farthest from all
    those already chosen (ties: the first in x, y order, so the build is the same every time)."""
    cand = sorted((t["x"], t["y"]) for t in d["tiles"] if ok(t))
    assert len(cand) >= n, (n, len(cand))
    cx, cy = sum(x for x, _ in cand) / len(cand), sum(y for _, y in cand) / len(cand)
    out = [min(cand, key=lambda c: (abs(c[0] - cx) + abs(c[1] - cy), c))]
    while len(out) < n:
        out.append(max(cand, key=lambda c: (min(S.dist(c, o) for o in out), -cand.index(c))))
    return out
BUILT = [(b["x"], b["y"]) for b in d["buildings"]]
STARTS = {(u["x"], u["y"]) for u in d["units"]}
OUR_HQ = next((b["x"], b["y"]) for b in d["buildings"] if b["owner_id"] == US and S.bkind(b) == "HQ")
far = lambda t, r: min(S.dist((t["x"], t["y"]), b) for b in BUILT) >= r
WAVE_AT = spread(WAVE_PLACES, lambda t: t["terrain"] in ("Sand", "Dune", "Barrens", "Cactus", "Grassland") and far(t, 3)
                 and S.dist((t["x"], t["y"]), OUR_HQ) >= 6 and (t["x"], t["y"]) not in STARTS)
OIL_AT = spread(OIL_PLACES, lambda t: t["terrain"] == "Sand" and far(t, 2) and (t["x"], t["y"]) not in STARTS)
print("  wave places:", WAVE_AT)
print("  oil places:", OIL_AT)

story = S.from_yaml(open(os.path.join(HERE, "m23_story.yaml"), encoding="utf-8").read(), d)
C = S.ENUMS["TriggerCondition"]; A = S.ENUMS["TriggerActionType"]
def spawn(kind, xy, tag):
    return {"Type": A["SpawnUnit"], "Side": REBELS, "UnitKind": kind, "TileX": xy[0], "TileY": xy[1], "Count": 1, "Value": 6,
            "UnitTag": tag, "ReadyToAct": True, "OutOfSight": True}
gen = []
def act(kind, **kw):
    a = {"Type": A[kind]}; a.update(kw); return a
def cond(name, kind, **kw):
    c = {"Name": name, "Condition": C[kind], "Enabled": False, "Actions": []}; c.update(kw); return c

# The waves: per place, "anyone near" and the two ways a wave can use it; the wave picks one lead place and two others.
for j, (x, y) in enumerate(WAVE_AT):
    n = j + 1
    gen += [cond("Anyone near wave place %d" % n, "UnitsInArea", Side=-1, TileX=x, TileY=y, Radius=3),
            cond("Wave lead at place %d" % n, "NoneOf", Parts=["Anyone near wave place %d" % n],
                 Actions=[spawn("Rebel", (x, y), "Wave"), spawn("Recon", (x, y), "Wave")]),
            cond("Wave at place %d" % n, "NoneOf", Parts=["Anyone near wave place %d" % n],
                 Actions=[spawn("Rebel", (x, y), "Wave"), spawn("Rebel", (x, y), "Wave")])]
gen += [cond("Wave lead places", "AnyOf", Parts=["Wave lead at place %d" % (j + 1) for j in range(len(WAVE_AT))]),
        cond("Wave places", "AnyOf", Parts=["Wave at place %d" % (j + 1) for j in range(len(WAVE_AT))]),
        cond("Rebels' day 3 (wave)", "DayReached", Side=REBELS, Value=3),
        {"Name": "2.3 Waves", "Condition": C["AllOf"], "Parts": ["Rebels' day 3 (wave)"], "Repeat": True, "RepeatEvery": 3, "TurnsOf": REBELS,
         "Actions": [act("FireRandom", Trigger="Wave lead places"), act("FireRandom", Trigger="Wave places"), act("FireRandom", Trigger="Wave places")]}]

# The oil: per place, "oil there", "someone on it", its bloom and its drying up; taking one is one trigger per side.
for k, (x, y) in enumerate(OIL_AT):
    n = k + 1
    gen += [cond("Oil at place %d" % n, "TerrainIs", TileX=x, TileY=y, Radius=0, OnTerrain="OilFields"),
            cond("Someone on oil place %d" % n, "UnitsInArea", Side=-1, TileX=x, TileY=y, Radius=0),
            cond("Oil %d blooms" % n, "NoneOf", Parts=["Oil at place %d" % n, "Someone on oil place %d" % n], Actions=[
                act("SetTerrain", TileX=x, TileY=y, Radius=0, Text="OilFields"),
                act("ResetTrigger", Trigger="2.3 Oil %d dries up" % n), act("EnableTrigger", Trigger="2.3 Oil %d dries up" % n),
                act("CameraFocus", TileX=x, TileY=y, Zoom=17, Seconds=0.8), act("FireRandom", Trigger="Oil news")]),
            {"Name": "2.3 Oil %d dries up" % n, "Condition": C["TurnStarted"], "Enabled": False, "Side": US, "Count": 6,
             "Actions": [act("SetTerrain", TileX=x, TileY=y, Radius=0, Text="Sand")]}]   # (taken already: sand, nothing to do)
gen += [cond("Oil places", "AnyOf", Parts=["Oil %d blooms" % (k + 1) for k in range(len(OIL_AT))])]
for sd, money, who in ((US, 10000, "ours"), (REBELS, 5000, "a Rebel's"), (WARLORDS, 5000, "a Warlord's")):
    gen += [{"Name": "2.3 Oil: %s" % who, "Condition": C["UnitMoved"], "Side": sd, "OnTerrain": "OilFields", "GroundOnly": True, "Repeat": True,
             "Actions": [act("GiveMoney", Side=sd, Value=money, Mode=S.ENUMS["ValueMode"]["Add"]), act("SetTerrain", AtUnit="{unit}", Radius=0, Text="Sand")]}]
gen += [{"Name": "2.3 Oil bloom", "Condition": C["DayReached"], "Side": US, "Value": 2, "Repeat": True, "RepeatEvery": 3, "TurnsOf": US,
         "Actions": [act("FireRandom", Trigger="Oil places")]}]   # (our days 2, 5, 8 ...)
d["script"] = {"Triggers": story + gen}
for p in S.check(d): print("  check:", p)
for b in d["buildings"]:   # (a note, not an error: a home other than the owner can be meant)
    if b.get("hasHome") and b["home_id"] != b["owner_id"]: print("  note: %s (%d,%d) is owned by %d, home %d" % (S.bkind(b), b["x"], b["y"], b["owner_id"], b["home_id"]))
S.save(OUT, d)
print("%s: %d triggers, %d units, %d buildings" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"]), len(d["buildings"])))
