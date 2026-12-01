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
# more from any building: west, south, south-east. Owner, third note: 2 units at each, out of sight: 2 Rebels, or a Rebel
# and a technical at one place a wave, in turn (west on day 3, south on day 6, south-east on day 9, west again on 12 ...).
WAVE_FROM = [(-12, 1), (-3, 11), (1, 9)]
# Oil blooms (owner, 2026-11-30): one every 3 days on our turn (days 2, 5, 8 ...: between the waves), at one of these
# places picked at random among those free (no oil there already, nobody on it); Claude's places, open sand spread over
# the desert, 2 or more from any building. Ours stepping on one: +10000 G; a Rebel or Warlord: +5000 to them. Ground
# units only (owner, 2026-12-01: not aircraft). Either way, or after 6 of our turns, it is sand again.
OIL_AT = [(0, 0), (-12, 4), (-6, 12), (-4, -8), (10, -12), (5, 7), (11, -3), (-7, 6)]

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
for xy in WAVE_FROM: assert T[xy]["terrain"] in ("Sand", "Dune"), (xy, T[xy]["terrain"])
for xy in OIL_AT: assert T[xy]["terrain"] == "Sand", (xy, T[xy]["terrain"])

story = S.from_yaml(open(os.path.join(HERE, "m23_story.yaml"), encoding="utf-8").read(), d)
C = S.ENUMS["TriggerCondition"]; A = S.ENUMS["TriggerActionType"]
def spawn(kind, xy, tag):
    return {"Type": A["SpawnUnit"], "Side": REBELS, "UnitKind": kind, "TileX": xy[0], "TileY": xy[1], "Count": 1, "Value": 6,
            "UnitTag": tag, "ReadyToAct": True, "OutOfSight": True}
gen = []
for i, day in enumerate((3, 6, 9)):   # (each every 9 days: the technical's place goes round)
    acts = [spawn(k, xy, "Wave") for j, xy in enumerate(WAVE_FROM) for k in (("Rebel", "Recon") if j == i else ("Rebel", "Rebel"))]
    gen += [{"Name": "Rebels' day %d (wave)" % day, "Condition": C["DayReached"], "Enabled": False, "Side": REBELS, "Value": day, "Actions": []},
            {"Name": "2.3 Waves, technical %s" % ("west", "south", "south-east")[i], "Condition": C["AllOf"],
             "Parts": ["Rebels' day %d (wave)" % day], "Actions": acts, "Repeat": True, "RepeatEvery": 9, "TurnsOf": REBELS}]

def act(kind, **kw):
    a = {"Type": A[kind]}; a.update(kw); return a
def cond(name, kind, **kw):
    c = {"Name": name, "Condition": C[kind], "Enabled": False, "Actions": []}; c.update(kw); return c
SIDE_NAME = {US: "ours", REBELS: "a Rebel's", WARLORDS: "a Warlord's"}
gen += [cond("Oil places", "AnyOf", Parts=["Oil %d blooms" % (k + 1) for k in range(len(OIL_AT))])]
for k, (x, y) in enumerate(OIL_AT):
    n = k + 1
    gone = ["2.3 Oil %d: %s" % (n, SIDE_NAME[sd]) for sd in (US, REBELS, WARLORDS)] + ["2.3 Oil %d dries up" % n]
    def ends(keep):   # (an end of the bloom: the others' switched off, the place free again, the sight of it gone)
        return [act("SetTerrain", TileX=x, TileY=y, Radius=0, Text="Sand")] + \
               [act("DisableTrigger", Trigger=g) for g in gone if g != keep] + \
               [act("ResetTrigger", Trigger="Oil %d blooms" % n), act("RevealArea", Side=US, On=False, MarkerId="oil %d" % n)]
    gen += [
        cond("Oil %d up" % n, "AfterTrigger", AfterTrigger="Oil %d blooms" % n),
        cond("Someone on oil place %d" % n, "UnitsInArea", Side=-1, InArea=True, TileX=x, TileY=y, Radius=0),
        cond("Oil %d blooms" % n, "NoneOf", Parts=["Oil %d up" % n, "Someone on oil place %d" % n], Actions=
             [act("SetTerrain", TileX=x, TileY=y, Radius=0, Text="OilFields"),
              act("RevealArea", Side=US, On=True, TileX=x, TileY=y, Radius=0, MarkerId="oil %d" % n)] +
             sum([[act("ResetTrigger", Trigger=g), act("EnableTrigger", Trigger=g)] for g in gone], []) +
             [act("CameraFocus", TileX=x, TileY=y, Zoom=17, Seconds=0.8), act("FireRandom", Trigger="Oil news")]),
    ]
    for sd, money in ((US, 10000), (REBELS, 5000), (WARLORDS, 5000)):
        g = "2.3 Oil %d: %s" % (n, SIDE_NAME[sd])
        gen += [{"Name": g, "Condition": C["UnitMoved"], "Enabled": False, "Side": sd, "InArea": True, "TileX": x, "TileY": y, "Radius": 0, "GroundOnly": True,
                 "Actions": [act("GiveMoney", Side=sd, Value=money, Mode=S.ENUMS["ValueMode"]["Add"])] + ends(g)}]
    g = "2.3 Oil %d dries up" % n
    gen += [{"Name": g, "Condition": C["TurnStarted"], "Enabled": False, "Side": US, "Count": 6, "Actions": ends(g)}]
gen += [cond("Ours took oil %d" % (k + 1), "AfterTrigger", AfterTrigger="2.3 Oil %d: ours" % (k + 1)) for k in range(len(OIL_AT))]
next(t for t in story if t["Name"] == "2.3 Oil")["Parts"] = ["Ours took oil %d" % (k + 1) for k in range(len(OIL_AT))]   # (Asiri's "lifeblood")
gen += [{"Name": "2.3 Oil bloom", "Condition": C["DayReached"], "Side": US, "Value": 2, "Repeat": True, "RepeatEvery": 3, "TurnsOf": US,
         "Actions": [act("FireRandom", Trigger="Oil places")]}]   # (our days 2, 5, 8 ...)
d["script"] = {"Triggers": story + gen}
for p in S.check(d): print("  check:", p)
for b in d["buildings"]:   # (a note, not an error: a home other than the owner can be meant)
    if b.get("hasHome") and b["home_id"] != b["owner_id"]: print("  note: %s (%d,%d) is owned by %d, home %d" % (S.bkind(b), b["x"], b["y"], b["owner_id"], b["home_id"]))
S.save(OUT, d)
print("%s: %d triggers, %d units, %d buildings" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"]), len(d["buildings"])))
