"""1.2 Combat Trials, playtest amends (2026-11-25)."""
import sys; sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__))))
from patch import *
m = Mission(sys.argv[1], "1.2 Combat Trials")
JORI, TANK = 112, "Jori's Tank"
CITY, JORI_HQ = (0, 0), (6, -3)
CITY_AREA = area(CITY)

# The briefing shows the city: 1 tile round it seen through the fog, and marked.
m.put(trigger("Briefing: the city", Briefing, [reveal("city", CITY, 1), mark_tile("city", CITY, "Objective"), cam_tile(CITY, 0.6)]), before="S1 Jori has no units")
# The intro shows it the same way, and the fog closes over it again after.
t = m.get("2.1 The city")
t["Actions"] = [reveal("city", CITY, 1), cam_tile(CITY, 1.0), mark_tile("city", CITY, "", look="Highlight"), say(
    ("Anna", "That's the city you want to seize, but be careful; he's got something up his sleeve.")), unmark("city"), unreveal("city"), whole_map()]

# The win's lines once: whichever win comes first switches the other off before its lines.
s1 = m.get("S1 Jori has no units"); held = m.get("2.13 Held")
for a, other in ((s1, "2.13 Held"), (held, "S1 Jori has no units")):
    a["Actions"] = [x for x in a["Actions"] if not (x["Type"] == Disable)]
    a["Actions"] = disable(other, "2.18 City destroyed") + a["Actions"]

# The tank always comes out of Jori's HQ (the tile itself, beside it if taken), and drives from there.
t = m.get("2.2 The tank rides in")
for a in t["Actions"]:
    if a["Type"] == Spawn: a.update({"TileX": JORI_HQ[0], "TileY": JORI_HQ[1], "OutOfSight": False})

# "We're taking heavy fire!" only for a hit in the player's turn (his tank pulls out in his next): a hit he took in his own
# turn (our squads firing back) is forgotten when the player's turn starts.
m.put(part("Tank badly hit", UnitDamaged, Side=JORI, UnitTag=TANK, Value=3), before="S1 Jori has no units")
m.put(trigger("Clear tank badly hit", TurnStarted, reset("Tank badly hit"), Side=HUMAN, Repeat=True), before="2.8 Heavy fire")
t = m.get("2.8 Heavy fire")
t.update({"Condition": AllOf, "Parts": ["Tank badly hit", "Player's turn"], "Side": -1, "UnitTag": "", "Value": 0})

# The supply unit off the lit ground, the first time.
m.put(trigger("2.11c Supply cut off", UnitCutOff, [cam_unit("{unit}"), mark_unit("cut", "{unit}", "", look="Highlight"), say(
    ("Anna", "Stop! You've moved the supply unit off the lit ground. A supply unit only passes supply on while it stands on lit ground: ground the HQ, or another supply unit, already supplies."),
    ("Anna", "Out there it supplies nobody, and every unit counting on it is cut off with it. Move it back onto the lit ground; from there it lights up 2 more tiles around it.")),
    unmark("cut")], Side=HUMAN, UnitKind="Supplies"), after="2.11b Supplies moved")

# The city fought over: half wrecked, then destroyed (a win, a star less).
m.put(trigger("2.18 City damaged", BuildingDamaged, [cam_tile(CITY), mark_tile("wreck", CITY, "", look="Highlight"), say(
    ("Anna", "Fighting over the same tile damages it or the building on it! This city is now halfway to being destroyed - if it's destroyed, nobody can capture it!")),
    unmark("wreck")], Value=50, **CITY_AREA))
m.put(trigger("2.18 City destroyed", BuildingDestroyed, [*disable("S1 Jori has no units", "2.13 Held"), cam_tile(CITY), say(
    ("Jori", "The city's destroyed!? What are we going to do now?"),
    ("Gena", "Ugh... This is embarrassing. Let's just call it and move on.")),
    stars(-1, "The city was destroyed."), {"Type": Win, "Side": HUMAN}], **CITY_AREA))
m.save()

# ---------------------------------------------------------------- playtest 2 (2026-11-25, later)
m = Mission(sys.argv[1], "1.2 Combat Trials")
# The tank drives all the way to the squad that came near (a scripted drive: not limited to one turn's move), and the
# lines come once it has fired.
t = m.get("2.2 The tank rides in")
acts = []
for a in t["Actions"]:
    if a["Type"] == Order: a["Force"] = True
    if a["Type"] == Wait and a.get("UntilStill"): continue
    acts.append(a)
    if a["Type"] == Order: acts.append({"Type": Wait, "Seconds": 0.3, "UntilStill": True})
t["Actions"] = acts
# The More button flashes while Anna talks about it, until the player's turn ends.
t = m.get("2.7 Six numbers")
t["Actions"] = [x for x in t["Actions"] if x["Type"] != Highlight]
t["Actions"].insert(0, highlight("Hud.detailsButton", "more"))
m.put(trigger("More highlight off", TurnOver, [unhighlight("more")], enabled=False, Side=HUMAN), after="2.7 Six numbers")
t["Actions"] = [x for x in t["Actions"] if not (x["Type"] == Enable and x.get("Trigger") == "More highlight off")] + enable("More highlight off")
# Jori plays as Jori.
for p in m.d["players"]:
    if p["id"] == 112: p["aiProfile"] = "Jori"
m.save()
# The supply lesson only once a supply unit has moved (out of the HQ's lit ground), never for where it starts.
m = Mission(sys.argv[1], "1.2 Combat Trials")
m.put(part("A supply unit moved", UnitMoved, Side=HUMAN, UnitKind="Supplies"), before="S1 Jori has no units")
m.put(part("A supply unit cut off", UnitCutOff, Side=HUMAN, UnitKind="Supplies"), before="S1 Jori has no units")
t = m.get("2.11c Supply cut off")
t.update({"Condition": AllOf, "Parts": ["A supply unit moved", "A supply unit cut off"], "Side": -1, "UnitKind": ""})
m.save()
# Jori's AI goes for the city itself (its own world score picks who goes where): no scripted orders at the city.
m = Mission(sys.argv[1], "1.2 Combat Trials")
m.remove("Jori attacks the city", "Jori retakes the city")
t = m.get("2.1 The city")
t["Actions"] = [x for x in t["Actions"] if x["Type"] != 40] + [{"Type": 40, "Side": 112, "TileX": 0, "TileY": 0, "On": True}]
m.save()

# ---------------------------------------------------------------- playtest 3 (2026-11-25, evening)
m = Mission(sys.argv[1], "1.2 Combat Trials")
OUR_HQ = (-6, 3)
def lines(name, *texts):
    t = m.get(name)
    for a in t["Actions"]:
        if a["Type"] == Dialogue:
            for l, new in zip(a["Lines"], texts):
                if new is not None: l["Text"] = new
# Supply reach is however far the supply unit could move: no fixed count of tiles.
lines("2.11 Supplies", "You know how supplies near your HQ heal your units? A supply unit spreads supply as far as it could move in one turn, but only while it stands on lit ground: off it, it supplies nothing.")
lines("2.11b Supplies moved", "The lit ground reaches further now. Amateurs talk strategy - real professionals talk logistics.")
lines("2.11c Supply cut off", None, "Out there it supplies nobody, and every unit counting on it is cut off with it. Move it back onto the lit ground; from there it lights up the ground around it.")
# The ambush: the camera on it as it happens, the lines once the shots and the retreat are over.
t = m.get("2.5 Ambushed")
t["WaitForAnimations"] = False
t["Actions"] = [cam_unit("{unit}"), {"Type": Wait, "Seconds": 0.3, "UntilStill": True}] + [a for a in t["Actions"] if a["Type"] == Dialogue]
# The tank comes into view a few tiles out of his HQ toward the city (it came from there), not on the HQ itself.
t = m.get("2.2 The tank rides in")
for a in t["Actions"]:
    if a["Type"] == Spawn: a.update({"TileX": 4, "TileY": -2, "OutOfSight": True})
# An enemy on our HQ cuts the network off at its source: said as that, not as a supply unit gone astray.
m.put(part("Enemy on our HQ", UnitsInArea, Side=JORI, **area(OUR_HQ)), before="S1 Jori has no units")
m.put(part("Enemy infantry on our HQ", UnitsInArea, Side=JORI, UnitKind="Grunt", **area(OUR_HQ)), before="S1 Jori has no units")
m.put(part("No enemy infantry on our HQ", NoneOf, Parts=["Enemy infantry on our HQ"]), before="S1 Jori has no units")
m.put(part("Our HQ clear", NoneOf, Parts=["Enemy on our HQ"]), before="S1 Jori has no units")
t = m.get("2.11c Supply cut off")
t["Parts"] = ["A supply unit moved", "A supply unit cut off", "Our HQ clear"]
m.put(trigger("2.19 HQ held by infantry", AllOf, [cam_tile(OUR_HQ), mark_tile("hq", OUR_HQ, "", look="Highlight"), say(
    ("Anna", "Jori's infantry is standing on our HQ! While an enemy is on it, the HQ supplies nobody, and every unit counting on it is cut off."),
    ("Anna", "And infantry can capture it. Get him off there before he does!")), unmark("hq")],
    Parts=["Enemy infantry on our HQ"]), after="2.11c Supply cut off")
m.put(trigger("2.19 HQ held by a vehicle", AllOf, [cam_tile(OUR_HQ), mark_tile("hq", OUR_HQ, "", look="Highlight"), say(
    ("Anna", "Jori's parked his tank on our HQ! While an enemy is on it, the HQ supplies nobody, and every unit counting on it is cut off."),
    ("Anna", "Tanks can't capture buildings, but you'll have to drive it off to get your supply back.")), unmark("hq")],
    Parts=["Enemy on our HQ", "No enemy infantry on our HQ"]), after="2.19 HQ held by infantry")
m.save()

# ---------------------------------------------------------------- 2026-11-26: the city is a win condition: worth an HQ to Jori
m = Mission(sys.argv[1], "1.2 Combat Trials")
for t in m.d["script"]["Triggers"]:
    for a in t["Actions"]:
        if a["Type"] == SetAIObjective and a.get("Side") == JORI and a.get("On", True): a["AsHQ"] = True
m.save()
