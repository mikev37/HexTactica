"""1.3 Transit Trouble, playtest amends (2026-11-25)."""
import sys; sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__))))
from patch import *
m = Mission(sys.argv[1], "1.3 Transit Trouble")
JORI = 112
OUR_HQ, JORI_HQ, CITY, BARRENS = (-6, 0), (5, 0), (3, 0), (0, 0)
TRUCK_AT, FRONT = (-3, 1), (2, 1)
BANDIT_AT = (-1, 1)                       # the owner's tile: cuts the truck's way back, out of the grunt's reach
RECON_AT, SCOUTS_AT = (-7, 3), (-7, 2)    # 6 from the bandit: the recon (sight 5) does not see it on arrival
RIFLES, TRUCK, SUPPLY, RECON, SCOUTS, BANDIT, BLUE = "Rifles", "Truck", "Supply", "Recon", "Scouts", "Bandit", "Blue Squad"
CITY_AREA = area(CITY)
TUTORIAL = ["3.2b Rifles selected", "3.2c Supply first", "3.2d Truck first", "3.3 Rifles aboard", "3.3b Supply selected", "3.4 Supply aboard",
            "3.4b Rifles next", "3.5 Both aboard", "3.5b Drive", "3.6 At the front", "3.7 On the city", "3.7b Unload the supply"]

# The bandit is not on the board at the start: it comes when the truck is at the front (Jori's turn), on its tile.
m.d["units"] = [u for u in m.d["units"] if u["personalName"] != BANDIT]

# ---------------------------------------------------------------- the briefing and the opening
m.put(trigger("Briefing: the city", Briefing, [reveal("city", CITY, 1), mark_tile("city", CITY, "Objective"), cam_tile(CITY, 0.6)]), before="S1 Jori has no units")
t = m.get("3.1 Where's the objective")
t["Actions"] = [
    reveal("barrens", BARRENS, 1), cam_tile(BARRENS, 1.0), mark_tile("barrens", BARRENS, "", look="Highlight"),
    say(("Anna", "Wait, where's the objective?")), unmark("barrens"),
    reveal("city", CITY, 1), cam_tile(CITY, 1.0), mark_tile("city", CITY, "", look="Highlight"), say(
    ("Jori", "Hah! While you were busy training, I had my troops move the city closer plank by plank! Now there's no way I can be out of supply!"),
    ("Anna", "Did you STEAL the village?! There's no way this is by the rules."),
    ("Gena", "Sigh... I'm not running this exercise a third time. There's no rule against it, war's not fair, figure it out.")),
    unmark("city"), unreveal("barrens"), unreveal("city"),
    cam_tile(OUR_HQ, 1.0), say(("Anna", "All right, if he won't play fair, we'll bring the fight to him.")),
    whole_map(), *enable("3.2 The truck")]

# ---------------------------------------------------------------- boarding, in either order
# 3.2: the grunt marked. Clicking the supply unit first, or the truck first, is answered.
t = m.get("3.2 The truck")
t["Actions"] = [x for x in t["Actions"] if x["Type"] != Enable] + enable("3.2c Supply first", "3.2d Truck first")
part_names = []
m.put(part("Rifles are aboard", AfterTrigger, AfterTrigger="3.3 Rifles aboard"), before="S1 Jori has no units")
m.put(part("Supply is aboard", AfterTrigger, AfterTrigger="3.4 Supply aboard"), before="S1 Jori has no units")
m.put(part("Supply not aboard", NoneOf, Parts=["Supply is aboard"]), before="S1 Jori has no units")
m.put(part("Rifles not aboard", NoneOf, Parts=["Rifles are aboard"]), before="S1 Jori has no units")
m.get("3.2b Rifles selected")["Actions"] = [unmark("rifles"), mark_unit("truck", TRUCK, "Board"), *disable("3.2c Supply first", "3.2d Truck first"),
                                           say(("Anna", "Now click the truck: he climbs aboard."))]
m.put(trigger("3.2c Supply first", UnitSelected, [unmark("rifles"), mark_unit("truck", TRUCK, "Board"),
    *disable("3.2b Rifles selected", "3.2d Truck first"), say(("Anna", "Alright, don't listen to me I guess...")),
    say(("Anna", "Click the truck: the supply climbs aboard."))], enabled=False, Side=HUMAN, UnitTag=SUPPLY), after="3.2b Rifles selected")
m.put(trigger("3.2d Truck first", UnitSelected, [say(
    ("Anna", "What are you doing? I said click on the GRUNT! It's marked! Whatever. Click on the truck again to cancel the order, then select the grunt."))],
    enabled=False, Side=HUMAN, UnitTag=TRUCK), after="3.2c Supply first")
# The grunt aboard: the supply next, unless it is aboard already.
m.get("3.3 Rifles aboard").update({"Condition": UnitBoarded, "Side": HUMAN, "UnitTag": RIFLES})
m.get("3.3 Rifles aboard")["Actions"] = [unmark("truck"), unmark("rifles"), *disable("3.2b Rifles selected", "3.2d Truck first")]
m.put(trigger("3.3a Supply next", AllOf, [mark_unit("supply", SUPPLY, "Click me"), say(
    ("Anna", "He's aboard. Boarding used his turn, but not the truck's. Away from the HQ our units run out of supplies, so we take supply along. Click the supply unit, then the truck.")),
    *enable("3.3b Supply selected")], Parts=["Rifles are aboard", "Supply not aboard"]), after="3.3 Rifles aboard")
m.get("3.4 Supply aboard")["Actions"] = [unmark("truck"), unmark("supply"), *disable("3.3b Supply selected", "3.2c Supply first"), say(
    ("Anna", "Supply aboard. While the truck stays within one drive of supplied ground, everyone around the truck is in supply."))]
m.put(trigger("3.4b Rifles next", AllOf, [mark_unit("rifles", RIFLES, "Click me"), say(("Anna", "Now the grunt: click him, then the truck.")),
    *enable("3.2b Rifles selected")], Parts=["Supply is aboard", "Rifles not aboard"]), after="3.4 Supply aboard")
m.get("3.5 Both aboard")["Actions"] = [mark_unit("truck", TRUCK, "Click me"), say(("Anna", "Now click on the truck.")), *disable("3.2d Truck first"), *enable("3.5b Drive")]
m.remove("3.5a Wheels")
m.get("3.5b Drive")["Actions"] = [unmark("truck"), mark_tile("front", FRONT, "Drive here"), say(
    ("Anna", "Wheels fly on roads, but a road gives no cover, so be careful."),
    ("Anna", "Drive up the road to the marked tile, beside the city."))]
m.get("3.6 At the front")["Actions"] = [unmark("front"), unmark("truck"), mark_tile("city", CITY, "Put him here"), say(
    ("Anna", "Here we are. The lit ground around the truck is in supply, thanks to the supply unit aboard: leave it in the truck."),
    ("Anna", "Now put the grunt down on the city: click the truck, then the grunt in its panel, then the city.")),
    highlight("TransportPanel", "panel"), *enable("3.7 On the city", "3.7b Unload the supply")]
m.get("3.7 On the city")["Actions"] = [unmark("city"), unhighlight("panel"), *disable("3.7b Unload the supply"), say(
    ("Anna", "On foot again. Getting out costs nothing, but he boarded this turn, so he is done for now."),
    ("Anna", "Keep him there: each turn he ends on the city adds his strength to the flag, and 10 takes it. End your turn."))]
m.get("3.7 On the city").update({"InArea": True, "TileX": CITY[0], "TileY": CITY[1], "Radius": 0})
# The supply picked in the panel instead of the grunt.
m.put(trigger("3.7b Unload the supply", UnloadProposed, [highlight("TransportPanel", "panel"), say(
    ("Anna", "No, click on the GRUNT! The supplies need to stay in the truck to get its movement benefit!"),
    ("Anna", "Supply in a truck reaches the squads around it only while the truck could drive back to lit ground in one move, 8 tiles for a truck. On foot, a supply unit moves 2 and supplies nothing off the lit ground.")),
    *enable("3.19b Unloaded after the warning")], enabled=False, Side=HUMAN, UnitTag=SUPPLY), after="3.7 On the city")

# ---------------------------------------------------------------- off the plan (Act 1: assume the player experiments)
# (Unit Moved: a unit moving itself; getting in or out of the truck, and riding in it, are not moves.)
m.put(part("Rifles walked off", UnitMoved, Side=HUMAN, UnitTag=RIFLES), before="S1 Jori has no units")
m.put(part("Supply walked off", UnitMoved, Side=HUMAN, UnitTag=SUPPLY), before="S1 Jori has no units")
m.put(part("Truck strayed", UnitMoved, Side=HUMAN, UnitTag=TRUCK, OutsideArea=True, **area(FRONT)), before="S1 Jori has no units")
m.put(part("Rifles put down elsewhere", UnitUnloaded, Side=HUMAN, UnitTag=RIFLES, OutsideArea=True, **CITY_AREA), before="S1 Jori has no units")
m.put(part("First turn over", TurnOver, Side=HUMAN), before="S1 Jori has no units")
m.put(part("Rifles on the city", UnitsInArea, Side=HUMAN, UnitTag=RIFLES, **CITY_AREA), before="S1 Jori has no units")
m.put(part("Truck at its tile", UnitsInArea, Side=HUMAN, UnitTag=TRUCK, **area(FRONT)), before="S1 Jori has no units")
m.put(part("Both in place", AllOf, Parts=["Rifles on the city", "Truck at its tile"]), before="S1 Jori has no units")
m.put(part("Not in place", NoneOf, Parts=["Both in place"]), before="S1 Jori has no units")
m.put(part("Turn ended off the plan", AllOf, Parts=["First turn over", "Not in place"]), before="S1 Jori has no units")
OFF = ["Rifles walked off", "Supply walked off", "Truck strayed", "Rifles put down elsewhere", "Turn ended off the plan"]
m.put(trigger("3.22 Off the plan", AnyOf, [*reset(*OFF, "First turn over"), say(("Anna", "What are you doing? You're handing the win to Jori!")),
    *enable("3.23 Off the plan again")], Parts=OFF), after="3.7b Unload the supply")
m.put(trigger("3.23 Off the plan again", AnyOf, [*disable(*TUTORIAL, "3.22 Off the plan"), unmark(), unhighlight(""),
    say(("Anna", "You're not listening! I'm done talking with you."))], enabled=False, Parts=OFF), after="3.22 Off the plan")
# The tutorial done (the grunt on the city): nothing more is off the plan.
m.get("3.7 On the city")["Actions"] += disable("3.22 Off the plan", "3.23 Off the plan again")

# ---------------------------------------------------------------- Jori: the bandit, the open city, his squad
t = m.get("3.8 The bandit moves")
t["Actions"] = [spawn(JORI, "Bandit", BANDIT_AT, BANDIT, ready=False), hold(JORI, BANDIT), {"Type": SetStat, "UnitSide": JORI, "UnitTag": BANDIT, "Stat": 3, "Mode": 0, "Value": 99},
                order_at(JORI, BLUE, HUMAN), *enable("3.9 Cut off", "Bandit holds")]
m.get("Bandit holds").update({"Enabled": False})
m.get("Bandit holds")["Actions"] = [hold(JORI, BANDIT), {"Type": SetStat, "UnitSide": JORI, "UnitTag": BANDIT, "Stat": 3, "Mode": 0, "Value": 99}]
# The city left open at the end of the player's turn: Jori's squad walks in.
m.put(part("Ours on the city", UnitsInArea, Side=HUMAN, **CITY_AREA), before="S1 Jori has no units")
m.put(part("City open", NoneOf, Parts=["Ours on the city", "City ours"]), before="S1 Jori has no units")
m.put(part("City Jori's", BuildingOwned, Side=JORI, **CITY_AREA), before="S1 Jori has no units")
m.put(part("City not Jori's", NoneOf, Parts=["City Jori's"]), before="S1 Jori has no units")
m.put(part("Jori turn began", TurnStarted, Side=JORI), before="S1 Jori has no units")
m.remove("3.8b Jori goes for the city")   # "Jori walks into the city" does it, whenever the city is left open
m.put(trigger("Jori attacks the city", AllOf, [{"Type": Order, "UnitSide": JORI, "UnitTag": BLUE, "TargetSide": HUMAN, "TargetOnTile": True, "TileX": CITY[0], "TileY": CITY[1]}],
    Repeat=True, Parts=["Jori turn began", "Ours on the city"]), after="Bandit holds")
m.put(trigger("Jori walks into the city", AllOf, [order_to(JORI, BLUE, CITY)],
    Repeat=True, Parts=["Jori turn began", "City open", "City not Jori's"]), after="Jori attacks the city")
m.put(trigger("Close Jori's start", TurnStarted, reset("Jori turn began"), Side=JORI, Repeat=True), after="Jori walks into the city")
m.put(trigger("3.21 Jori capturing", UnitEnters, [cam_unit("{unit}"), say(
    ("Federation Soldier", "We've begun capturing the city!"),
    ("Jori", "This is going to be easier than I thought!"))], Side=JORI, **CITY_AREA), after="Close Jori's start")

# ---------------------------------------------------------------- cut off: the "?" first, the loan a turn later
t = m.get("3.9 Cut off")
t["Actions"] = [*disable("3.18 Out of supply"), *reset("Truck clicked"), cam_unit(TRUCK), say(
    ("Opfor Soldier", "Our supply is cut off! We're surrounded!"),
    ("Anna", "What?! How did this happen? Commander, we need to pull back and figure out who's interdicting our supply."),
    ("Anna", "Supply in a truck reaches the squads around it only while the truck could drive back to lit ground in one move, 8 tiles for a truck, without passing on or beside an enemy that could attack it."),
    ("Anna", "Click the truck: its line back to the HQ shows dashed where it is cut, and a \"?\" in the fog marks an enemy you cannot see that is doing the cutting.")),
    mark_unit("truck", TRUCK, "Click me"), *enable("3.9b Something out there", "3.9c The loan", "3.15 Line open")]
m.put(part("Contact shown", SupplyContact, Side=HUMAN), before="S1 Jori has no units")
m.put(part("Bandit seen", UnitsAtLeast, Side=JORI, UnitTag=BANDIT, Value=1, OnlySeen=True, SeenBy=HUMAN), before="S1 Jori has no units")
m.put(part("Bandit unseen", NoneOf, Parts=["Bandit seen"]), before="S1 Jori has no units")
m.put(part("Truck clicked", UnitSelected, Side=HUMAN, UnitTag=TRUCK), before="S1 Jori has no units")
m.put(trigger("3.9b Something out there", AllOf, [unmark("truck"), say(
    ("Anna", "See the \"?\"? We know SOMETHING is cutting our supply there, but we can't attack what we can't see."),
    ("Anna", "One of our units has to get eyes on it first."))], enabled=False, Parts=["Truck clicked", "Contact shown", "Bandit unseen"]), after="3.9 Cut off")
m.put(trigger("3.9c The loan", TurnStarted, [unmark("truck"), *disable("3.9b Something out there"),
    spawn(HUMAN, "Recon", RECON_AT, RECON), spawn(HUMAN, "Grunt", SCOUTS_AT, SCOUTS),
    cam_unit(RECON), mark_unit("scouts", SCOUTS, "Click me"), say(
    ("Anna", "These are on loan, so make sure you get them back to me. A recon moves 9 on wheels and sees 5 tiles, the farthest of any land unit, so it finds what hides in the fog. It fires with 4, and carries one squad."),
    ("Anna", "Put the squad in the recon: click the squad, then the recon.")),
    *enable("3.10 Scouts selected")], enabled=False, Side=HUMAN), after="3.9b Something out there")

# ---------------------------------------------------------------- the bandit: seen (then on its own), gone
t = m.get("3.12 Bandit spotted")
t["Actions"] = [cam_unit(BANDIT), say(
    ("Mountain Bandit", "Grr, Federation scum."),
    ("Opfor Soldier", "Mountain Bandits! These are the ones stealing our supplies!"),
    ("Anna", "Blakians? Bandits? How did they get here?")), *disable("Bandit holds")]
m.put(trigger("Bandit done", LevelStart, enabled=False), before="S1 Jori has no units")
t = m.get("3.13 Bandit retreats")
t["Actions"] = [x for x in t["Actions"] if not (x["Type"] == Enable and x.get("Trigger") == "Bandit done")] + enable("Bandit done")
t = m.get("3.14 Bandit killed")
t["Actions"] = [cam_unit("{unit}"), say(("Mountain Bandit", "We weren't paid enough to deal with this much firepower. Pull back! To Blakia! Aargh!")), *enable("Bandit done")]
# The win (owner, 2026-11-25): the city held for two days (the player's second turn start with it ours since taking it),
# bandit or not. A bandit dying on the same turn has its line first (3.14 switches the win off while it is said).
m.remove("Bandit lines said")
m.put(part("Held two days", TurnStarted, Side=HUMAN, Count=2), before="S1 Jori has no units")
m.put(trigger("Capture clock", BuildingCaptured, reset("Held two days"), Side=HUMAN, Repeat=True, **CITY_AREA), before="3.16 Bandit still on the road")
m.get("3.17 Village taken")["Parts"] = ["City ours", "Held two days"]
t = m.get("3.14 Bandit killed")
t["Actions"] = [*disable("3.17 Village taken")] + [x for x in t["Actions"] if not (x["Type"] in (Enable, Disable) and x.get("Trigger") == "3.17 Village taken")] + enable("3.17 Village taken")
t = m.get("3.16 Bandit still on the road")
t["Parts"] = ["City ours"]
t["Actions"] = [say(("Anna", "The city's ours! Hold it for two days and the exercise is won."))]
# Jori's men on our HQ: losing it loses the mission, whatever else we hold.
OUR_HQ_AREA = area(OUR_HQ)
m.put(trigger("3.24 Our HQ under threat", UnitEnters, [cam_tile(OUR_HQ), mark_tile("hq", OUR_HQ, "", look="Highlight"), say(
    ("Anna", "Commander, Jori's men are standing on our HQ! Every turn they end there, they take more of it, and if he captures it, we lose. Hit them: a squad that is hurt captures more slowly.")),
    unmark("hq")], Side=JORI, **OUR_HQ_AREA), after="3.23 Off the plan again")

# ---------------------------------------------------------------- the supply put down after the warning
m.put(trigger("3.19b Unloaded after the warning", UnitUnloaded, [*disable("3.19 Supply put down out there"), cam_unit(SUPPLY), unhighlight("panel"), say(
    ("Anna", "Ugh! What have you done now!? Look, the supplies can't reach the HQ on their own. Now you're cut off."))],
    enabled=False, Side=HUMAN, UnitTag=SUPPLY), after="3.19 Supply put down out there")
m.save()

# ---------------------------------------------------------------- playtest 2 (2026-11-25, later)
m = Mission(sys.argv[1], "1.3 Transit Trouble")
FLEE = (0, -6)
# The briefing shows the city where it should be: in the middle, on the barrens (the briefing's board is thrown away at
# Start, so the mission opens with it moved, as Jori says).
m.put(trigger("Briefing: the city", Briefing, [
    {"Type": PlaceBuilding, "BuildingKind": "City", "Side": -4, "TileX": BARRENS[0], "TileY": BARRENS[1]},
    reveal("city", BARRENS, 1), mark_tile("city", BARRENS, "Objective"), cam_tile(BARRENS, 0.6)]))
# The truck shown with the ring while Anna talks about it; then the marker on the squad she asks for.
t = m.get("3.2 The truck")
t["Actions"] = [cam_unit(TRUCK), mark_unit("truckring", TRUCK, "", look="Highlight"), say(
    ("Anna", "This is a truck. It can't fight, but it carries two squads on foot, and it moves 8 on a road.")), unmark("truckring"),
    cam_unit(RIFLES), mark_unit("rifles", RIFLES, "Click me"), say(("Anna", "Click the marked squad.")),
    *enable("3.2c Supply first", "3.2d Truck first")]
# "Now the grunt": he can move again, whatever he did before.
t = m.get("3.4b Rifles next")
t["Actions"] = [{"Type": Ready, "UnitSide": HUMAN, "UnitTag": RIFLES, "Value": 1}] + [x for x in t["Actions"] if x["Type"] != Ready]
# The panel's frame, not the whole screen.
for t in m.T:
    for a in t["Actions"]:
        if a["Type"] == Highlight and a.get("Text") == "TransportPanel": a["Text"] = "TransportPanel/Panel"
# The bandit comes whatever the player did: with the tutorial off (or the truck never at the front), when Jori's squad
# starts on the city, in the fog on Jori's side of the barrens.
m.put(part("Bandit spawned", AnyOf, Parts=["Bandit came", "Bandit came late"]), before="S1 Jori has no units")
m.put(part("Bandit came", AfterTrigger, AfterTrigger="3.8 The bandit moves"), before="S1 Jori has no units")
m.put(part("Bandit came late", AfterTrigger, AfterTrigger="3.8c Bandit anyway"), before="S1 Jori has no units")
m.put(part("No bandit yet", NoneOf, Parts=["Bandit spawned"]), before="S1 Jori has no units")
m.get("3.8 The bandit moves")["Parts"] = ["Jori's turn", "Truck at the front", "No bandit yet"]
m.put(trigger("3.8c Bandit anyway", AllOf, [spawn(JORI, "Bandit", (1, -1), BANDIT, out_of_sight=True, ready=False), hold(JORI, BANDIT),
    {"Type": SetStat, "UnitSide": JORI, "UnitTag": BANDIT, "Stat": 3, "Mode": 0, "Value": 99}, *enable("Bandit holds")],
    Parts=["Jori capturing said", "No bandit yet"]), after="3.21 Jori capturing")
m.put(part("Jori capturing said", AfterTrigger, AfterTrigger="3.21 Jori capturing"), before="S1 Jori has no units")
# The bandit's retreat: it goes (the whole way, toward Blakia), then leaves the board (no death, nobody's kill).
t = m.get("3.13 Bandit retreats")
acts = []
for a in t["Actions"]:
    if a["Type"] == Ready: continue
    if a["Type"] == Order:
        acts.append({"Type": Ready, "UnitSide": JORI, "UnitTag": BANDIT, "Value": 1})   # (held until now: spent)
        a.update({"Force": True, "TileX": FLEE[0], "TileY": FLEE[1]})
    if a["Type"] == DestroyUnits: a["Withdraw"] = True
    if a["Type"] == Wait: a.update({"Seconds": 0.3, "UntilStill": True})
    acts.append(a)
t["Actions"] = acts
for p in m.d["players"]:
    if p["id"] == JORI: p["aiProfile"] = "Jori"
m.save()
# Jori's AI goes for the city itself, after his squad's scripted first move: no scripted orders at the city.
m = Mission(sys.argv[1], "1.3 Transit Trouble")
m.remove("Jori attacks the city", "Jori walks into the city")
t = m.get("3.1 Where's the objective")
t["Actions"] = [x for x in t["Actions"] if x["Type"] != 40] + [{"Type": 40, "Side": JORI, "TileX": CITY[0], "TileY": CITY[1], "On": True}]
m.save()

# ---------------------------------------------------------------- playtest 3 (2026-11-25, evening)
m = Mission(sys.argv[1], "1.3 Transit Trouble")
# The briefing: the city where it was (the barrens) and grass where it is now, so it looks moved.
t = m.get("Briefing: the city")
t["Actions"] = [a for a in t["Actions"] if not (a["Type"] == PlaceBuilding and a.get("BuildingKind") == "None")]
t["Actions"].insert(0, {"Type": PlaceBuilding, "BuildingKind": "None", "Side": -4, "TileX": 3, "TileY": 0})
# The supply unit clicked as asked: a line for it.
t = m.get("3.3b Supply selected")
t["Actions"] = [a for a in t["Actions"] if a["Type"] != Dialogue] + [say(("Anna", "Good. Now click the truck: the supply climbs aboard."))]
# The loan: what it is, first.
t = m.get("3.9c The loan")
for a in t["Actions"]:
    if a["Type"] == Dialogue:
        l = a["Lines"][0]
        if not l["Text"].startswith("Got you another grunt and a recon."):
            l["Text"] = "Got you another grunt and a recon. " + l["Text"]
m.save()
