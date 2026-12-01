"""Act 2, mission 4: The Great Game, from the owner's map (Assets/Resources/Campaign/Scenarios/2.4 Proposal.dat, read as it stands):
writes 2.4 The Great Game.dat.

Run: python3 Tools/Missions/build_m24.py <repo root>. The story triggers are in m24_story.yaml; this script sets the sides
(Act 2's kits and profiles) and rules, hides the Rebels' HQ as a village (1.8's Hideout), and writes the Rebel waves, the
"Warlord building captured" parts and the Rebel HQ's reveal. Decisions: the project doc MISSION_2_4.md."""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import scenario as S

ROOT = sys.argv[1]
OUT = os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/2.4 The Great Game.dat")
d = S.load(os.path.join(ROOT, "Assets/Resources/Campaign/Scenarios/2.4 Proposal.dat"))   # (the owner's map as he edits it)
US, REBELS, COALITION, WARLORDS, AN = 0, 113, 114, 115, 116
REBEL_HQ = (-14, 6)   # (owner, 2026-12-01: further north than Claude's (-13,14), in case the player shores up the flank first)
FOBS = [(-7, 6), (-3, 13), (-13, 4)]   # (the waves come on by the Rebels' three FOBs)

def side(pid, name, ai, profile, banned):
    p = next(x for x in d["players"] if x["id"] == pid)
    assert p["personal_name"] == name, (pid, p["personal_name"])
    p.update({"AI": ai, "aiProfile": profile, "eliminable": pid == US, "team": 0, "money": 0, "bannedUnits": banned})
# Act 2's kits. Our navy: gunboats and haulers only (Serge: "We stick to what works for now").
# (Owner, 2026-11-30: no air tankers, cargo planes or marines for the player anywhere in Act 2.)
side(US, "PMC Vyking", False, "", "Heavy Artillery,Conscript,AirTanker,Cargo Plane,Marine,Destroyer,Battleship,Carrier,Submarine")
side(REBELS, "Rebels", True, "Mado Rebels", "")
side(COALITION, "Coalition", True, "Mado Coalition", "")
side(WARLORDS, "Warlords", True, "Mado Warlords", "Grunt,Marine,Hauler,Destroyer,Battleship,Carrier,Submarine")   # (their navy: gunboats only, owner 2026-12-01)
side(AN, "Peacekeepers", True, "Mado Peacekeepers", "*")   # (they build nothing: owner, 2026-12-01)
# (Day 0: the owner's map was saved on day 1, and a file starts on the day it was saved on, which put every
# "day N" trigger a round early.)
d.update({"day": 0, "active": US, "purchases": "on", "allowedUnits": "", "fog": "on", "factionSpecialUnits": "on",
          "allies": "on", "fixedRules": "fog,purchases,factionSpecialUnits,allies", "rules": "sandbox"})   # (only the triggers end it)
d["description"] = ("With the oil fields secured, the last remaining obstacle to total control are the old colonial Warlords who "
                    "still cling to their fiefdoms. We can push them away from the coast and force them into the desert.")
d["winText"], d["lossText"] = "That's a wrap. The coast is clear.", "We got our asses handed to us."   # (Serge's lines)

hqs = {b["owner_id"]: (b["x"], b["y"]) for b in d["buildings"] if S.bkind(b) == "HQ"}
assert hqs == {US: (7, 6), WARLORDS: (-7, -2)}, hqs
T = {(t["x"], t["y"]): t for t in d["tiles"]}
assert T[REBEL_HQ]["terrain"] in ("Sand", "Barrens", "Grassland") and not any((b["x"], b["y"]) == REBEL_HQ for b in d["buildings"])

# ---------------------------------------------------------------- the Rebels' HQ, a village to look at (1.8's Hideout: it supplies)
# (Its fields as the Hideout prefab has them, as 1.8's: an HQ's type, the village's income, supply out to 8.)
hide = {"x": REBEL_HQ[0], "y": REBEL_HQ[1], "z": -REBEL_HQ[0] - REBEL_HQ[1], "gameobject_name": "Hideout(Clone)", "personal_name": "Village",
        "type": 0, "owner_id": REBELS, "income": 500, "producesSupply": True, "supplyRange": 8, "supplies": 0, "suppliesMax": 0,
        "damageLevel": 0, "capturePoints": 0, "capturingPlayerId": -1, "hasHome": True, "home_id": REBELS}
d["buildings"].append(hide)
assert S.bkind(hide) == "Hideout", S.bkind(hide)

# ---------------------------------------------------------------- the Coalition's destroyer: its patrol name
for u in d["units"]:
    if u["owner_id"] == COALITION: assert S.kind(u) == "Destroyer"; u["personalName"] = "Coalition Patrol"; u["Veterancy"] = 3   # (owner, 2026-12-01)

story = S.from_yaml(open(os.path.join(HERE, "m24_story.yaml"), encoding="utf-8").read(), d)
C = S.ENUMS["TriggerCondition"]; A = S.ENUMS["TriggerActionType"]
byname = {t["Name"]: t for t in story}

# "Warlord building captured": one part per building the Warlords hold at the start (a neutral one near their port is not theirs).
wb = [(b["x"], b["y"]) for b in d["buildings"] if b["owner_id"] == WARLORDS and S.bkind(b) != "HQ"]
parts = []
for i, (x, y) in enumerate(wb):
    parts.append({"Name": "Warlord building %d taken" % (i + 1), "Condition": C["BuildingCaptured"], "Enabled": False, "Side": US,
                  "InArea": True, "TileX": x, "TileY": y, "Radius": 0, "Actions": []})
wcap = byname["2.4 Warlord building captured"]
wcap.update({"Condition": C["AnyOf"], "Parts": [p["Name"] for p in parts]})
for k in ("Side", "InArea", "TileX", "TileY", "Radius"): wcap.pop(k, None)

# The Rebel HQ's reveal: the village taken off, the HQ put there with a wave round it, shown, and Anna's line. Each way in
# switches the others off first, so it happens once.
ways = ["2.4 Anna finds the Rebel HQ, ours there", "2.4 Anna finds the Rebel HQ", "2.4 Rebel HQ stumbled on"]
def reveal(own):
    acts = [{"Type": A["DisableTrigger"], "Trigger": w} for w in ways if w != own]
    acts += [{"Type": A["PlaceBuilding"], "BuildingKind": "None", "TileX": REBEL_HQ[0], "TileY": REBEL_HQ[1]},
             {"Type": A["PlaceBuilding"], "Side": REBELS, "BuildingKind": "HQ", "TileX": REBEL_HQ[0], "TileY": REBEL_HQ[1]}]
    for kind, n in (("Rebel", 3), ("Grunt", 2), ("Recon", 1)):
        acts.append({"Type": A["SpawnUnit"], "Side": REBELS, "UnitKind": kind, "TileX": REBEL_HQ[0], "TileY": REBEL_HQ[1], "Count": n,
                     "Value": 6, "UnitTag": "HQ Guard", "ReadyToAct": True})
    acts += [{"Type": A["CameraFocus"], "TileX": REBEL_HQ[0], "TileY": REBEL_HQ[1], "Zoom": 17, "Seconds": 0.8},
             {"Type": A["RevealArea"], "Side": US, "TileX": REBEL_HQ[0], "TileY": REBEL_HQ[1], "Radius": 2, "On": True, "MarkerId": "rebel hq"},
             {"Type": A["Dialogue"], "Lines": [{"Character": "Anna Casual", "Text": "They're coordinating from that location. If we can take it out, their offensive will collapse."}]}]
    return acts
for w in ways:
    t = byname[w]; t["Actions"] = [a for a in t["Actions"] if a["Type"] == A["Dialogue"] or a["Type"] == A["DestroyUnits"]]
    # (the lines and the overrun first, then the reveal; the others switched off before anything waits)
    t["Actions"] = [x for x in reveal(w) if x["Type"] == A["DisableTrigger"]] + t["Actions"] + [x for x in reveal(w) if x["Type"] != A["DisableTrigger"]]

# The Rebels' waves: days 3, 6, 9 on their turn, by each FOB, out of sight; from day 6 an AA missile truck too
# ("advanced missile technology"). First values.
lines = {3: ("Midhat", "The devil whispers of wealth, but the soul of the people is stronger than gold."),
         6: ("Anna Casual", "Commander, I don't think these fanatics are acting on their own. Their weapons are too advanced to be scrounged."),
         9: ("Midhat", "The holy flame burns brightest against the darkness!")}
gen = parts[:]
for day in (3, 6, 9):
    acts = []
    for i, xy in enumerate(FOBS):
        kinds = ["Rebel", "Grunt", "Recon"] + (["Anti Air Missile Truck"] if day >= 6 and i == 0 else [])
        for k in kinds:
            acts.append({"Type": A["SpawnUnit"], "Side": REBELS, "UnitKind": k, "TileX": xy[0], "TileY": xy[1], "Count": 1, "Value": 6,
                         "UnitTag": "Wave", "ReadyToAct": True, "OutOfSight": True})
    who, text = lines[day]
    acts.append({"Type": A["Dialogue"], "Lines": [{"Character": who, "Text": text}]})
    gen.append({"Name": "2.4 Wave, day %d" % day, "Condition": C["AllOf"], "Parts": ["Rebels' day %d" % day], "Actions": acts})

d["script"] = {"Triggers": story + gen}
for p in S.check(d): print("  check:", p)
for b in d["buildings"]:
    if b.get("hasHome") and b["home_id"] != b["owner_id"]: print("  note: %s (%d,%d) is owned by %d, home %d" % (S.bkind(b), b["x"], b["y"], b["owner_id"], b["home_id"]))
S.save(OUT, d)
print("%s: %d triggers, %d units, %d buildings" % (os.path.basename(OUT), len(d["script"]["Triggers"]), len(d["units"]), len(d["buildings"])))
