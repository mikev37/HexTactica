"""Act 1, mission 4: Live Fire, on the owner's map (1.4 Live Fire - Proposed.dat, 2026-11-25): writes 1.4 Live Fire.dat.

Run: python3 build_m4b.py <repo root>. Keeps the owner's map (tiles, buildings, units, sides), names the units the
script uses, and writes the script. North is up the screen (y down): Blakia's hills and forests are the top band, the
river and the range's guns the bottom."""
import sys, json, copy
sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.abspath(__file__)))
from patch import *
import unity_dat

ROOT = sys.argv[1]
SCEN = ROOT + "/Assets/Resources/Campaign/Scenarios/"
SRC, OUT = __import__("os").path.join(__import__("os").path.dirname(__import__("os").path.abspath(__file__)), "maps", "1.4-proposed.dat"), SCEN + "1.4 Live Fire.dat"
d = json.load(open(SRC))
JORI, RANGE = 112, 200
OUR_HQ, JORI_HQ = (-6, 2), (6, -3)
CANNONS = {"Cannon A": (-4, 5), "Cannon B": (0, 5), "Cannon C": (4, 1)}   # A: Anna's (ours at 4.3); C: Jori's grab
SALUTE_UP = 3
GRAB, GRAB_STAGE, GRAB_AT = "Blue 1", (4, -1), (4, 0)      # Jori's grunt for Cannon C: 2 off it after his first turn, then beside it
GUN_RETREAT = (5, -1)                                     # Cannon C, once Jori's, toward his HQ
BANDIT_AT = (-6, -1)                                      # the NW hills (owner): they come out here
BANDIT_SPOTS = {"Alpha Bandit": (-4, 1), "Bravo Bandit": (-5, 2), "Gamma Bandit": (-4, -1)}   # and hike here (owner); Alpha 4 from Cannon A (its range 2-4)
BANDITS_FLEE = (-4, -3)
NAMES = {(-3, 0): "Alpha", (-4, 1): "Bravo", (-4, 0): "Charlie", (-5, 1): "OPFOR Tank", (-6, 1): "OPFOR Truck", (-5, 0): "OPFOR Recon",
         (-7, 2): "OPFOR Supplies 1", (-7, 1): "OPFOR Supplies 2",
         (4, -3): "Blue 1", (5, -4): "Blue 2", (5, -3): "Blue 3", (6, -4): "BLUE Tank", (6, -5): "BLUE Recon", (7, -5): "BLUE Truck",
         (7, -4): "BLUE Supplies 1", (7, -6): "BLUE Supplies 2"}
for n, xy in CANNONS.items(): NAMES[xy] = n

def dist(a, b): return max(abs(a[0] - b[0]), abs(a[1] - b[1]), abs((a[0] + a[1]) - (b[0] + b[1])))
def screen_y(x, y):
    z = -x - y; j = z + (x - (x & 1)) // 2
    return j * 6.5 - (3.25 if x % 2 == 0 else 0)
terrain = {(t["x"], t["y"]): t["terrain"] for t in d["tiles"]}
units_at = {(u["x"], u["y"]): u for u in d["units"]}
for xy, n in NAMES.items(): assert xy in units_at, (xy, n); units_at[xy]["personalName"] = n
for n, xy in CANNONS.items():
    assert units_at[xy]["owner_id"] == RANGE
    up = (xy[0], xy[1] - SALUTE_UP); assert up in terrain and up not in units_at, (n, up)
alpha = BANDIT_SPOTS["Alpha Bandit"]
assert 1 < dist(alpha, CANNONS["Cannon A"]) <= 4, "Alpha Bandit in Cannon A's range"
assert dist(GRAB_AT, CANNONS["Cannon C"]) == 1 and dist(GRAB_STAGE, (4, -3)) <= 3

# Blakian soil: the top band of the map (north), its hills and forests where the bandits come from.
BLAKIA = sorted(xy for xy in terrain if screen_y(*xy) >= 26.0)
def cover(tiles):
    """Hex areas (centre, radius) covering exactly these tiles and nothing else on the map (a trigger's area is one hex)."""
    left, out = set(tiles), []
    while left:
        best = None
        for c in tiles:
            for r in (2, 1, 0):
                area_ = {xy for xy in terrain if dist(xy, c) <= r}
                if not area_ <= set(tiles): continue
                gain = len(area_ & left)
                if best is None or gain > best[0]: best = (gain, c, r)
                break
        out.append((best[1], best[2])); left -= {xy for xy in terrain if dist(xy, best[1]) <= best[2]}
    return out
BLAKIA_AREAS = cover(BLAKIA)

T = []
def add(t): T.append(t); return t

# ---------------------------------------------------------------- named conditions
add(part("Bandits in", AfterTrigger, AfterTrigger="4.2 Hired guns"))
add(part("Half of Jori's gone", UnitsAtMost, Side=JORI, Value=5))
add(part("Two bandits down", UnitKilled, Side=JORI, UnitKind="Bandit", Count=2))
add(part("A bandit at 2 or less", UnitDamaged, Side=JORI, UnitKind="Bandit", Value=2))
add(part("Jori down to one", UnitsAtMost, Side=JORI, Value=1))
add(part("On Jori's HQ", UnitsInArea, Side=HUMAN, **area(JORI_HQ)))
add(part("Jori turn began", TurnStarted, Side=JORI))
add(part("Our turn began", TurnStarted, Side=HUMAN))
# (Troops: what can fight. The truck and the supply units may stay home.)
for kind in ("Grunt", "Tank", "Recon"):
    add(part("%s near the HQ" % kind, UnitsInArea, Side=HUMAN, UnitKind=kind, **area(OUR_HQ, 2)))
add(part("HQ left", NoneOf, Parts=["%s near the HQ" % k for k in ("Grunt", "Tank", "Recon")]))
add(part("Jori's first turn", TurnStarted, Side=JORI, Count=1))
add(part("Jori's second turn", TurnStarted, Side=JORI, Count=2))
add(part("First turn, HQ left", AllOf, Parts=["Jori's first turn", "HQ left"]))
for i, (c, r) in enumerate(BLAKIA_AREAS):
    add(part("On Blakian soil %d" % (i + 1), UnitsInArea, Side=HUMAN, **area(c, r)))
    add(part("Onto Blakian soil %d" % (i + 1), UnitEnters, Side=HUMAN, **area(c, r)))
add(part("In Blakia", AnyOf, Parts=["On Blakian soil %d" % (i + 1) for i in range(len(BLAKIA_AREAS))]))
add(part("Supplies boarded", UnitBoarded, Side=HUMAN, UnitKind="Supplies"))
add(part("Supplies never aboard", NoneOf, Parts=["Supplies boarded"]))
add(part("Our third turn", TurnStarted, Side=HUMAN, Count=3))
add(part("Jori down to two", UnitsAtMost, Side=JORI, Value=2, ArmedOnly=True))
add(part("We have a grunt", UnitsAtLeast, Side=HUMAN, UnitKind="Grunt", Value=1))
add(part("Jori by his HQ", UnitsAtLeast, Side=JORI, Value=1, ArmedOnly=True, **area(JORI_HQ, 2)))
add(part("Jori in sight", UnitsAtLeast, Side=JORI, Value=1, ArmedOnly=True, OnlySeen=True, SeenBy=0))   # (by id: OPFOR)
add(part("Jori away and hidden", NoneOf, Parts=["Jori by his HQ", "Jori in sight"]))
add(part("Bandits retreated", AfterTrigger, AfterTrigger="4.10b Bandits retreat"))
add(part("Bandits fought on", NoneOf, Parts=["Bandits retreated"]))
add(part("Jori out of units", UnitsAtMost, Side=JORI, Value=0))

VICTORY = say(("Anna", "Impressive, Commander. You defeated him, the bandits, and stole his thunder."))
WINS = ["S1 Jori has no units", "S2 Jori's HQ taken"]
# ---------------------------------------------------------------- the wins (one set of lines, whichever comes first)
add(trigger("S1 Jori has no units", AllOf, [*disable("S2 Jori's HQ taken"), say(
    ("Opfor Soldier", "We've defeated the last enemy! Victory is ours!")), VICTORY, {"Type": Win, "Side": HUMAN}],
    Parts=["Jori out of units", "Bandits in"]))
add(trigger("S2 Jori's HQ taken", BuildingCaptured, [*disable("S1 Jori has no units"), cam_tile(JORI_HQ), say(
    ("Opfor Soldier", "We've secured the enemy HQ! Victory is ours!")), VICTORY, {"Type": Win, "Side": HUMAN}],
    Side=HUMAN, BuildingKind="HQ"))
add(trigger("S3 No units left", UnitsAtMost, [{"Type": Lose, "Side": HUMAN}], Side=HUMAN, Value=0))

# ---------------------------------------------------------------- 4.1: the salute (each gun fires twice)
def salute_round():
    out = []
    for name in CANNONS:
        out += [cam_unit(name, 0.6), wait(0.3),
                {"Type": Salute, "UnitSide": RANGE, "UnitTag": name, "Value": SALUTE_UP}, wait(0.6),
                {"Type": Salute, "UnitSide": RANGE, "UnitTag": name, "Value": SALUTE_UP}, wait(0.8)]
    return out
add(trigger("4.1 The salute", LevelStart, [
    {"Type": SetFog, "On": False}, *salute_round(), cam_tile((-2, -4), 0.8), say(
    ("Blakian Elder", "Cease this monstrous noise at once! You shake the very foundations of our homes! Have you no respect?")),
    cam_unit("Cannon B", 0.8), say(("Gena", "Fire again.")),
    *salute_round(), cam_tile((-2, -4), 0.8), say(
    ("Blakian Elder", "Enough! Please, enough!")),
    cam_unit("Cannon B", 0.8), say(
    ("Gena", "Ah, just like old times. Now this I can understand. Artillery shoots far, up to four tiles away, but it cannot move and shoot in the same turn. It is powerful against most targets that get close enough for it to shoot."),
    ("Gena", "But it is weak to anyone who manages to get into its minimum range of one tile, so protect it."),
    ("Jori", "Salutes are for old men. Time for the real battle to begin!")),
    whole_map(), {"Type": SetFog, "On": True}]))

# ---------------------------------------------------------------- Jori's first turn: a grunt toward Cannon C
add(trigger("Jori stages a grunt", TurnStarted, [order_to(JORI, GRAB, GRAB_STAGE)], Side=JORI, Count=1))
# (It waits there, his turns after, until the guns are offered: then it goes for Cannon C.)
add(trigger("Blue 1 waits", TurnStarted, [hold(JORI, GRAB)], Side=JORI, Repeat=True))

# ---------------------------------------------------------------- 4.2: the bandits (Jori's first turn with our HQ left, else his second)
add(trigger("4.2 Hired guns", AnyOf, [
    *[spawn(JORI, "Bandit", BANDIT_AT, n) for n in BANDIT_SPOTS],
    *[dict(order_to(JORI, n, xy), Force=True) for n, xy in BANDIT_SPOTS.items()],   # the whole way, this turn
    cam_unit("Alpha Bandit"), say(
    ("Mountain Bandit", "We better be paid big this time. These guys look tough."),
    ("Anna", "Bandits?! Jori, you're using hired guns?! This is a Federation training ground!"),
    ("Jori", "What a base accusation. Maybe instead of pointing fingers, you should worry about the knife at your throat?")),
    *enable("4.3 The guns", "Bandit killed")], Parts=["First turn, HQ left", "Jori's second turn"]))
add(trigger("4.3 The guns", TurnStarted, [{"Type": GiveUnits, "UnitSide": RANGE, "UnitTag": "Cannon A", "Side": HUMAN},
    {"Type": Ready, "UnitSide": HUMAN, "UnitTag": "Cannon A", "Value": 1},
    reveal("target", alpha, 1), cam_unit("Cannon A"), mark_unit("cannon", "Cannon A", "Click me"), say(
    ("Anna", "The guns! Use the salute cannons against these bandits!")),
    *enable("4.4 Cannon selected", "4.7 More guns")], enabled=False, Side=HUMAN, Count=1))
add(trigger("4.4 Cannon selected", UnitSelected, [unmark("cannon"), mark_unit("target", "Alpha Bandit", "Target"), say(
    ("Anna", "Click the enemy to target them!")), *enable("4.5 Targeted")], enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="Cannon A"))
add(trigger("4.5 Targeted", AttackProposed, [unmark("target"), say(
    ("Opfor Soldier", "Enemy sighted!"),
    ("Anna", "And click again to blast them!")), *enable("4.6 Suppressed")], enabled=False, WaitForAnimations=False, Side=HUMAN, UnitTag="Cannon A"))
add(trigger("4.6 Suppressed", UnitDamaged, [unreveal("target"), cam_unit("{unit}"), say(
    ("Gena", "Ahh, I love the sound of the guns in the morning. Look at their pips and see that they are gray instead of colored. This means the unit is suppressed: If you attack them again before the end of your turn, they will not fight back at full strength."),
    ("Gena", "The unit's effective strength is reduced by half until its next turn. This makes artillery useful on even harder targets, like tanks."))],
    enabled=False, Side=JORI, UnitKind="Bandit", Value=6))

# ---------------------------------------------------------------- 4.7: the range's other guns; Jori takes C
# (Jori's grab switched on after the lines: his turn has begun while they are said, and his grunt goes only once
# they are over, "Great idea!" included. It is still his turn then: the grab is that turn's.)
add(trigger("4.7 More guns", TurnOver, [
    reveal("gunB", CANNONS["Cannon B"], 1), reveal("gunC", CANNONS["Cannon C"], 1),
    cam_unit("Cannon B"), mark_unit("gunB", "Cannon B", "Secure: move next to it"), mark_unit("gunC", "Cannon C", "Secure: move next to it"), say(
    ("Anna", "We can get more cannons from the poligon! Move a unit next to them to secure them!"),
    ("Jori", "Great idea!")), *enable("4.7b Jori grabs one", "Secure B (us)", "Secure C (us)", "Secure C (Jori)")], enabled=False, Side=HUMAN, Count=1))
# (In the Jori turn the player's turn-over hands to: 4.7 fires once that turn has begun.)
add(part("Jori's turn now", DayReached, Side=JORI, Value=0))
add(trigger("4.7b Jori grabs one", AllOf, [*disable("Blue 1 waits"), {"Type": Ready, "UnitSide": JORI, "UnitTag": GRAB, "Value": 1}, order_to(JORI, GRAB, GRAB_AT)],
    enabled=False, Parts=["Jori's turn now"]))
for gun in ("B", "C"):
    xy = CANNONS["Cannon " + gun]
    for who, side in (("us", HUMAN), ("Jori", JORI)) if gun == "C" else (("us", HUMAN),):
        others = ["Secure %s (%s)" % (gun, "Jori" if who == "us" else "us")] if gun == "C" else []
        acts = [*disable(*others, *(["4.7b Jori grabs one", "Blue 1 waits"] if gun == "C" else [])),
                {"Type": GiveUnits, "UnitSide": RANGE, "UnitTag": "Cannon " + gun, "Side": side}, unmark("gun" + gun)]
        if who == "us": acts.append(unreveal("gun" + gun))
        if who == "Jori":   # he takes it, and pulls it back toward his HQ before anything else (then both are his AI's)
            acts += [cam_unit("Cannon C"), {"Type": Ready, "UnitSide": JORI, "UnitTag": "Cannon C", "Value": 1},
                     dict(order_to(JORI, "Cannon C", GUN_RETREAT), Force=True), wait(0.3), {"Type": Wait, "Seconds": 0.2, "UntilStill": True},
                     say(("Jori", "Mine now! Pull it back behind our lines!")), unreveal("gunC")]
        add(trigger("Secure %s (%s)" % (gun, who), UnitsInArea, acts, enabled=False, Side=side, **area(xy, 1)))

# ---------------------------------------------------------------- 4.9 - 4.16: the battle's lines (each where it happens, as it happens)
add(trigger("4.9 Kristoff isn't coming", AllOf, [say(
    ("Gena", "Oh by the way, Kristoff isn't coming. Something more important came up."),
    ("Jori", "What?! He said he'd be here!"))], Parts=["Half of Jori's gone", "Bandits in"]))
add(trigger("Bandit killed", UnitKilled, reset("A bandit at 2 or less"), enabled=False, Repeat=True, Side=JORI, UnitKind="Bandit"))
add(trigger("4.10 Last straw", AllOf, [say(
    ("Mountain Bandit", "That's the last straw! We're not getting paid to take potshots for some spoiled brat!")),
    *enable("4.10b Bandits retreat")], Parts=["Two bandits down", "A bandit at 2 or less", "Bandits in"]))
add(trigger("4.10b Bandits retreat", TurnStarted, [cam_unit("Gamma Bandit"),
    {"Type": Ready, "UnitSide": JORI, "UnitKind": "Bandit", "Value": 1},
    {"Type": Order, "UnitSide": JORI, "UnitKind": "Bandit", "TileX": BANDITS_FLEE[0], "TileY": BANDITS_FLEE[1], "Force": True},
    {"Type": Wait, "Seconds": 0.3, "UntilStill": True}, {"Type": DestroyUnits, "UnitSide": JORI, "UnitKind": "Bandit", "Withdraw": True}], enabled=False, Side=JORI, Count=1))
for tag, lines in (("Alpha Bandit", [("Blakian Elder", "Stop this provocation at once!")]),
                   ("Bravo Bandit", [("Mountain Bandit", "We are betrayed! He promised us victory! Retreat! To Blakia!")]),
                   ("Gamma Bandit", [("Mountain Bandit", "Blue Sun dogs! He betrayed us!")])):
    add(part(tag + " down", UnitKilled, Side=JORI, UnitTag=tag))
    add(trigger("4.11 " + tag + " eliminated", AllOf, [cam_unit("{unit}"), say(*lines)], Parts=[tag + " down", "Bandits fought on"]))
add(trigger("4.12 Our tank lost", UnitKilled, [cam_unit("{unit}"), say(("Jori", "That's how it's done. Smooth. Fast. Decisive. You could learn a lot from me."))], Side=HUMAN, UnitKind="Tank"))
add(trigger("4.13 Our gun lost", UnitKilled, [cam_unit("{unit}"), say(("Jori", "Hah! I hope you enjoyed that salute, because it's the last one you'll hear!"))], Side=HUMAN, UnitKind="Artillery"))
add(trigger("4.14 His tank lost", UnitKilled, [cam_unit("{unit}"), say(("Jori", "Gah! You got lucky!"))], Side=JORI, UnitKind="Tank"))
add(trigger("4.15 His gun lost", UnitKilled, [cam_unit("{unit}"), say(
    ("Jori", "What?! How could you?!"),
    ("Anna", "Maybe you could use some tips from the commander..."))], Side=JORI, UnitKind="Artillery"))
add(trigger("4.17 Tank, pull back", UnitDamaged, [cam_unit("OPFOR Tank"), mark_unit("tank", "OPFOR Tank", "", look="Highlight"), say(
    ("Anna", "Commander, we might want to pull back the tank to friendly supplies.")), unmark("tank")], Side=HUMAN, UnitTag="OPFOR Tank", Value=2))
add(trigger("4.18 Use cover", UnitDamaged, [cam_unit("{unit}"), mark_unit("hit", "{unit}", "", look="Highlight"), say(
    ("Anna", "Commander, we're taking too many losses! We need to use the forests and hills for cover!")), unmark("hit")],
    Side=HUMAN, UnitKind="Grunt", Value=5, CoverBelow=2, LostAtLeast=2))   # (a hit of 2 or more: not a scratch)
add(trigger("4.19 City ours", BuildingCaptured, [cam_unit("{unit}") if False else wait(0), say(
    ("Opfor Soldier", "We've taken the city! Now we can begin healing in it immediately. It's a great foothold."))], Side=HUMAN, BuildingKind="City"))
add(trigger("4.20 Jori's city", BuildingCaptured, [say(
    ("Jori", "Hah! This city is mine! My men will be healing up while yours starve in the dirt."))], Side=JORI, BuildingKind="City"))
add(trigger("4.21 Hills", UnitMoved, [say(
    ("Anna", "Hills provide moderate cover, but they are hard for vehicles to traverse."))], Side=HUMAN, OnTerrain="Hills"))
add(trigger("4.22 Roads", UnitMoved, [say(
    ("Anna", "Roads grant extra movement, but offer no cover. Use them to reinforce the line quickly, but be wary of ambushes."))], Side=HUMAN, OnTerrain="Road"))
add(trigger("4.23 Sovereign soil", AnyOf, [cam_unit("{unit}"), say(
    ("Blakian Elder", "This is sovereign Blakian soil! Leave now, before we are forced to defend our homes!"))],
    Parts=["Onto Blakian soil %d" % (i + 1) for i in range(len(BLAKIA_AREAS))]))
add(trigger("4.24 Reply in kind", AllOf, [say(
    ("Blakian Elder", "Very well! If this is the language you speak, we will reply in kind!"))], Parts=["Our turn began", "In Blakia"]))
add(trigger("4.16 Whatever", AnyOf, [say(("Jori", "Whatever. It's not like the Minister is here to see it."))], Parts=["Jori down to one", "On Jori's HQ"]))
add(trigger("4.25 They are running", AllOf, [say(
    ("Opfor Soldier", "They are running!"),
    ("Anna", "We can capture the enemy HQ to win the mission, or we can defeat the rest of the enemy troops. Your call, Commander."))],
    Parts=["Jori down to two", "We have a grunt", "Jori away and hidden", "Bandits in"]))
add(trigger("4.26 Our HQ under threat", UnitEnters, [cam_tile(OUR_HQ), mark_tile("hq", OUR_HQ, "", look="Highlight"), say(
    ("Anna", "Commander, Jori's men are standing on our HQ! Every turn they end there, they take more of it, and if he captures it, we lose. Hit them: a squad that is hurt captures more slowly.")),
    unmark("hq")], Side=JORI, **area(OUR_HQ)))
# Supply in the truck (Mission 3's lesson), or still walking on the third day.
add(trigger("4.27 Supply in the truck", UnitBoarded, [cam_unit("{unit}"), say(
    ("Anna", "Good thinking, Commander! Supply in the truck keeps up with the squads, and they stay in supply around it. You've learned your lesson."))],
    Side=HUMAN, UnitKind="Supplies"))
add(trigger("4.28 Supply still walking", AllOf, [say(
    ("Anna", "Commander, our supplies are still crawling along on foot! Put them in the truck: it carries them 8 tiles a turn on a road, and the squads around the truck stay in supply."))],
    Parts=["Our third turn", "Supplies never aboard"]))
add(trigger("4.29 Supplies under fire", UnitDamaged, [cam_unit("{unit}"), say(
    ("Opfor Soldier", "Our supplies are under fire!"),
    ("Anna", "Get that supply unit out of there! If we lose it, every squad it feeds goes hungry."))], Side=HUMAN, UnitKind="Supplies", Value=5))
add(trigger("4.30 Supplies lost", UnitKilled, [cam_unit("{unit}"), say(
    ("Anna", "We've lost a supply unit! Every squad it was feeding is out of supply now. Pull them back toward the HQ or the other supply unit."))],
    Side=HUMAN, UnitKind="Supplies"))
add(trigger("4.31 Ambushed", Ambush, [cam_unit("{unit}"), say(
    ("Anna", "Ambush! He was dug into cover, so he fired first. Check the attack preview before you commit: a \"!\" means the defender shoots first."))],
    Side=JORI))
add(trigger("4.32 Guns in the fog", FiredFromFog, [cam_unit("{unit}"), say(
    ("Jori", "Hah! Taste cannon-shell, loser!"),
    ("Anna", "Ugh! That hurt. But at least now we know where his artillery is: a unit that fires gives itself away. We see it until the end of our next turn, wherever it hides."))],
    Side=JORI, UnitKind="Artillery"))
# (After the triggers that read them: a turn's start is counted once.)
add(trigger("Close our start", TurnStarted, reset("Our turn began"), Side=HUMAN, Repeat=True))
add(trigger("Close Jori's start", TurnStarted, reset("Jori turn began"), Side=JORI, Repeat=True))
add(trigger("Briefing: the range", Briefing, [*[reveal("gun" + n[-1], xy, 1) for n, xy in CANNONS.items()],
    mark_unit("guns", "Cannon B", "The range's guns"), cam_unit("Cannon B", 0.6)]))
for t in T:   # (a placeholder in a list above)
    t["Actions"] = [a for a in t["Actions"] if not (a.get("Type") == Wait and a.get("Seconds", 1) == 0)] or [wait(0)]

for p in d["players"]:
    if p["id"] == JORI: p["aiProfile"] = "Jori"
d["script"] = {"Version": 1, "Triggers": T}
d.update({"description": "Act 1, mission 4: Live Fire. Artillery, and units pinned down (suppressed) by its fire; a fair fight until the bandits join Jori.",
          "winText": "Jori's force is beaten, bandits and all.", "lossText": "Federal troops lost to bandits."})
m = Mission.__new__(Mission); m.repo, m.path, m.d, m.T = ROOT, OUT, d, T
m.check()
unity_dat.write(OUT, d, ROOT)
print(len(T), "triggers; Blakia", len(BLAKIA), "tiles in", len(BLAKIA_AREAS), "areas")
