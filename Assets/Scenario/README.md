# Scenario triggers and dialogue (campaign scripting)

A campaign map is a scenario file with a **script**: a list of triggers, *when this happens, do these things*. The
script is saved in the scenario file (its `"script"` block), so a level is still a scenario file and nothing else.
Triggers are not in the map editor. You edit them in the Unity inspector.


**When triggers are checked.** Not every frame: only when something has happened. A unit moved, was hit, healed,
appeared, died, boarded, came into sight, or its supplies, fuel, ammo or spent state changed; an event was counted
(a click, a capture, a strike); one of the script's actions ran; or the turn, the day, a side's money, a building's
owner or damage, or a trigger's switch changed. Also while a trigger waits for the board to be still. Between those
moments a turn-based board is idle, so nothing is looked at.

## Editing triggers

**The easiest way is the map editor.** Open the scenario in the map editor and select **Scenario Script** in the
Hierarchy. Edit its triggers in the inspector, then save with the map editor's Save. The units, buildings and tiles
of the map are on the board, so you can drag them straight into the trigger fields.

You never type a key:
- **Assets:** drag the asset into its field: a music clip, a sound, a character, a marker prefab, or a unit or
  building prefab.
- **A specific unit:** drag the unit from the Hierarchy or the Scene view into Unit Name. If it has no name of its
  own, it gets one, such as "Grunt 2", which is saved with the map. The ▾ beside the field lists the names in use,
  including the ones your Spawn Unit actions give.
- **A specific building:** drag it into the kind field. That sets its kind, and its tile with radius 0.
- **A tile:** drag a tile, a unit or a building into the Tile slot, or press **Last clicked**.

An asset dragged from outside a Resources folder can't be loaded by the game. The inspector offers to move it into
the right folder for you, such as `Resources/Music/Special` for music. An asset can also live in a subfolder of any
Resources folder: the file then keeps its path.

Every normal save writes a scenario's triggers, and every load reads them: the map editor's Save, the S key, and
the in-game Save. Like any change made in play, an edit you don't save is lost when play stops.

- While a game is playing, the triggers are live: a change applies at once, and each folded trigger shows how often
  it has fired, which is handy for trying things out.
- The inspector shows only the fields a trigger's condition, or an action's type, uses. A folded trigger reads as one
  sentence: `Ambush: when the player's Tank enters (3,-3) r1, 2 actions`. Other triggers and sides are picked from
  lists. Everything else is dragged in (see above).
- Problems show above the list: a part or an After Trigger naming a trigger that isn't there, two triggers with one
  name, a Dialogue action with no lines. They are also logged when the scenario loads. A trigger whose condition can
  never be met warns once, in play.
- **Areas on the board:** with the Scenario Script selected, the Scene view outlines every area a trigger or action
  uses (yellow for trigger areas, blue for action tiles), with the trigger's name. Drag the dot in an area's centre
  to move it to another tile.
- Tiles are given as cube coordinates `x, y` (z is −x−y): the same ones the scenario file uses.

## Sides

Pick a side from the list, which names the scenario's players, or drag a player (its object in the Hierarchy) onto
the slot beside the list. The list also has:

- **Any side**.
- **The player**: a side a person plays. Where one side is meant, such as "give this unit to the player", it is the
  first side a person plays.
- **The AI**: a side an AI plays.
- **Nobody**: neutral; for buildings only.

## Conditions

Each trigger has one condition. To combine conditions, use **All Of**, **Any Of** and **None Of**. For counted
conditions, *Count* is how many times it must have happened (at least 1). For "now" conditions, *Count* is how many
units or buildings must match at least.

| Condition | Fires when | Fields |
|---|---|---|
| Level Start (0) | the first moment of play, after the pre-game screen | |
| Unit Enters (1) | a matching unit moves, rides, or appears (bought, spawned) into the area: *Count* times | side, kind, name, area |
| Unit Killed (2) | matching units die: *Count* of them. *How*: 0 any way; 1 killed in action (shot, or aboard a transport shot down); 2 lost without a shot (starved, ditched). *Killed By*: only those a unit of that side killed in a fight. *Killer Kind*: only those a unit of that kind killed. *Only Seen*: only deaths *Seen By* saw (the unit's or the killer's tile in its sight; its own and its allies' always): a fight between two enemies across the map, in the fog, doesn't count | side, kind, name, in area, how, killed by, killer kind, only seen |
| Building Captured (3) | a matching building is taken by *Side*, by capture or by a Give Building action: *Count* times | taken by, kind, in area |
| Building Destroyed (4) | a matching building's health runs out (any owner) | kind, in area |
| Day Reached (5) | the day on screen is *Value* or later (day 1 is the first), on *Side*'s turn (any side: whoever's turn it is) | day, on whose turn |
| Units In Area (6) | now: at least *Count* matching units within the area | side, kind, name, area |
| Money At Least (7) / At Most (8) | now: *Side* has at least / at most *Value* gold | whose, gold |
| Unit Built (9) | matching units are bought at a building: *Count* of them | side, kind, name, in area |
| Unit Damaged (10) | a matching unit loses strength and is left at *Value* or less (0 is destroyed); *Lost At Least*: only a hit that took that much strength or more at once (0: any) | side, kind, name, in area, strength |
| Turn Over (11) | *Side*'s turn number *Count* ends (2: the end of its second turn) | on whose turn, turn number |
| Unit Healed (12) | a matching unit gains strength and reaches *Value* or more | side, kind, name, in area, strength |
| Unit Starving (13) | now: matching units out of supplies (they lose a strength each turn) | side, kind, name, in area |
| Unit Out Of Ammo (14) / Out Of Fuel (15) | now: matching units with none left | side, kind, name, in area |
| Unit Low On Fuel (16) | now: matching units with *Value* % of a full tank or less, but some left | side, kind, name, in area, % |
| After Trigger (17) | the named trigger has fired at least once (sequencing) | trigger |
| All Of (18) / Any Of (19) / None Of (20) | the named triggers' conditions hold now: all of them / at least one / none | parts |
| Turn Started (21) | *Side*'s turn number *Count* begins (3: its third turn), after its upkeep | on whose turn, turn number |
| Units At Most (22) | now: at most *Value* matching units are alive (0: all gone, as in "destroy every enemy tank"); *Only Seen*: counting only those *Seen By* has in sight ("none of them in sight"). *Ready Only* (also Units At Least, Units In Area): counting only those still able to act this turn ("none of ours can move"). Units At Least (25) likewise | side, kind, name, in area, only seen |
| Building Owned (23) | now: at least *Count* matching buildings are held by *Side* | held by, kind, in area |
| Unit Cut Off (24) | now: matching units stand outside their side's supply (a move being previewed does not count: its what-if supply shows on the board, the condition keeps its real reading) | side, kind, name, in area |
| Unit Selected (26) | the player selects (clicks) a matching unit: *Count* times | side, kind, name, in area |
| Enemy Inspected (35) | the player clicks a matching enemy unit to see where it can go and what it can hit (not an attack on it): *Count* times | side, kind, name, in area |
| Move Proposed (34) | the player proposes a move for a matching unit: a first click on a tile it can reach, so the path shows and nothing has moved yet (*In area*: to a tile within the area): *Count* times. An attack is select, propose the move next to the enemy, click the enemy: a second click on the tile makes the move and ends the unit's turn, so a tutorial's attack step waits for this, not for Unit Enters | side, kind, name, in area |
| Attack Proposed (36) | the player clicks an enemy to see what an attack by a matching unit would do (the numbers show; nothing fired yet). *Value* 1: only when the defender would fire first (the "!") | side, kind, name, in area, value |
| Ambush (37) | a matching unit, attacked, fired first (its cover and veterancy beat the attacker's concealment and veterancy): *Count* times | side, kind, name, in area |
| Unit Moved (38) | a matching unit moves itself, however far and from wherever (*In area*: onto a tile within the area): *Count* times. Getting in or out of a transport, riding in one, and being lifted by Place Units are not moves. *Ground Only*: not aircraft (jets, helicopters, missiles): "a plane over the oil doesn't pump it" | side, kind, name, in area, ground only |
| Units Exposed (39) | now: at least *Count* matching units stand on ground with less than *Value* cover (a squad left in the open) | side, kind, name, in area, value |
| Unload Proposed (40) | the player clicks a matching unit in its transport's panel, to put it down (the tiles it can get out onto show; it is not out yet): *Count* times | side, kind, name, in area |
| Supply Contact (41) | now: *Side*'s supply line shows a "?": an enemy it cannot see is cutting, or turning aside, its supply in transit | whose supply |
| Building Damaged (42) | now: at least *Count* matching buildings have lost *Value* % of their health or more (a destroyed one too): "the city is half wrecked" | kind, in area, % |
| Attack Repulsed (45) | a matching unit is attacked and holds: the attacker loses more strength than it deals. *Killed By*: the attacker's side (Any: anyone). *Count* times | side, kind, name, in area, terrain |
| Unit Attacked (46) | a matching unit is fired on. *Killed By*: the attacker's side; *Killer Kind*: the attacker's kind; *Unseen*: only shots at a unit none of the attacker's side had in sight; *Lost At Least*: only a shot that took that much strength or more (6 from full strength: killed in one shot). *Only Seen*: only shots *Seen By* saw, as Unit Killed. *Count* times | side, kind, name, in area, terrain, attacker's side, attacker's kind, lost, only seen |
| Near Enemy (47) | now: at least *Count* matching units stand within *Value* tiles of an enemy unit (a side at war with theirs). *Ready Only*: only units still able to act. *Killed By* / *Killer Kind*, if set: only an enemy of that side / kind (2.4: a Warlord gunboat within reach of the Coalition ship) | side, kind, name, in area, ready only |
| Turn Losses (48) | over one turn of the *Killed By* side: at least *Value* matching units destroyed by it, or in supply when that turn began and cut off when it ends; judged as that turn ends, *Count* times | side, kind, name, in area, killed by |
| End Turn Asked (49) | the player asks to end *Side*'s turn (End turn, or Space), before it ends: *Count* times. Looked at there and then, so a *Keep Turn* first in the trigger's actions gives the turn back ("you ended your turn without building") | on whose turn |
| Terrain Is (50) | now: at least *Count* tiles within *Radius* of the tile are of a terrain named in *On Terrain* (comma-separated): "the oil is still there", "this place is sand" | tile, radius, terrain |
| Fired From Fog (44) | a matching unit fired at a side that did not have it in sight before the shot (it gave itself away: artillery firing from the fog): *Count* times. *Seen By*: the side fired on (the player by default; Any: anyone) | side, kind, name, in area, seen by |
| Briefing (43) | the board is shown under a campaign mission's briefing, before Start: the trigger's markers, camera and revealed ground show there (its other actions are not done, and it never fires in play) | |
| Building Selected (27) | the player opens (clicks) a matching building's build list, held by *Side* | held by, kind, in area |
| Unit Spotted (29) | a matching unit comes into *Seen By*'s sight: it was hidden in the fog, or has just appeared where they can see it (*Count* times; with no fog, units are in sight as they appear) | seen by, side, kind, name, in area |
| Unit Spent (28) | now: matching units have used their turn (moved, fired or waited) | side, kind, name, in area |
| Unit Boarded (30) | a matching unit gets into a transport (*In area*: where the transport stands): *Count* times | side, kind, name, in area |
| Unit Unloaded (31) | a matching unit gets out of a transport (*In area*: the tile it gets out onto): *Count* times | side, kind, name, in area |
| Strike Launched (32) | a matching unit orders a strike (a missile launched, a barrage on ground; *In area*: aimed within the area): *Count* times | side, kind, in area |
| Strike Landed (33) | a strike by a matching unit lands (a missile arriving at its side's next turn, a barrage at once; *In area*: on a tile within the area): *Count* times | side, kind, in area |
| Units At Least (25) | now: at least *Value* matching units are alive (as in "when you have 3 tanks"; with no kind, any units) | side, kind, name, in area |

A **kind** is a unit or building prefab's name (Grunt, Tank, City, HQ…). A faction's version of a unit counts as its
base unit. A **name** is a unit's personal name, which Spawn Unit can give its units, so that later triggers can pick
them out. **In area** limits a condition to units or buildings within *Radius* of the tile. With Radius 0, it is the
tile itself, for example *that* city.

**A trigger switched off** never fires, but it can still be a part of All Of / Any Of / None Of. This makes it a
named condition you can reuse. Its counts still go up while it is off.

## Timing

Timing is counted in **turns**:

- **Delay (turns)** is how many turns the condition must keep holding, without a break, before the trigger fires.
  For example, "hold the bridge for 2 turns" is Units In Area with Delay 2. It fires as the last of those turns
  starts. If the condition breaks, even for a moment (the unit is shot off the bridge), the count starts over.
- **Turns Of** says whose turns are counted. The default is the player's; Any side counts every turn, whoever's it
  is.
- **Repeat** off: the trigger fires once, ever. Repeat on: it fires again each time its condition is met anew. A
  counted condition starts counting from 0 after each firing, so *Unit Killed* with Repeat fires on every kill.
  **Repeat Every (turns)** limits it to at most once in that many turns; 0 means no limit.
- For a specific turn or day, use the conditions: *Turn Started* (a side's 3rd turn), *Day Reached* (day 5, on a
  given side's turn), or *After Trigger* to chain triggers in order.
- The only thing measured in seconds is the **Wait** action. It paces a scene within one moment, for example a pause
  after the camera pans before the next line.
- **Wait For Animations** (on by default): a trigger whose condition is met fires only once no unit is walking,
  shooting, retreating or boarding, so "we took damage" comes after the shot has landed. It waits at most a few
  seconds. Only conditions about what happens on the board wait (attacks, kills, captures, arrivals, sightings).
  Conditions about clicks or the clock (Unit Selected, Move/Attack/Unload Proposed, Enemy Inspected, Turn Started,
  Day Reached, After Trigger, Briefing) fire at once, even while another unit is still walking. All Of / Any Of
  wait if any of their parts would.
- Turn numbers count the first turn too: the side that plays first is on its turn 1 when the level starts.
- A trigger that fires once keeps its count, so another trigger can still use it as a part (None Of ["Opened the HQ"]
  stays false once the HQ was opened). A repeating trigger starts counting from 0 each time it fires.
- **Fire** (on each trigger, while playing) runs its actions at once, whatever its condition: try a scene without
  playing up to it.
- Triggers are checked continuously, in list order, while the game plays. They are not checked during the pre-game
  screen, the map editor, the in-game menu, or a replay.
- An **Enable Trigger** action switches a trigger on. Its counts start from then, so "after the briefing, the next
  kill…" counts only kills after the briefing. **Reset Trigger** lets a trigger fire again.

## Actions (in order)

| Action | Does |
|---|---|
| Dialogue (0) | shows its lines one after another. The game is held until the last line is closed, and the trigger's next action waits until then. |
| Camera Focus (1) / Camera Frame Board (25) | glides the camera to the tile, or to *On Unit* (*Zoom* sets the orthographic size; 0 keeps the zoom) / shows the whole board |
| Show Marker (2) / Hide Marker (3) | puts a marker on the tile, or on *On Unit*: then it follows the unit, in the fog too unless *Hide In Fog* is on / removes it (or every marker; a name ending in `*`: every marker whose name starts so) |
| Salute (32) | the matching units fire a salute: the fire animation and sound toward the tile *Value* tiles above each, and the weapon's impact there; nothing is hit, no turn used (pace several with Wait) |
| Bonus Stars (33) | the mission's stars: *Value* more (negative: fewer), for the reason in *Text*, which the post-game screen shows ("-1: the city was destroyed"). A star more fills the first missing one (speed, aggression, defense); a star less takes the last earned |
| Set AI Objective (40) | *Side*'s AI goes for the tile (*On*; off: back to its own plans): a building there is to be taken, whoever holds it fought. It is a pull on the AI's own scoring (every step closer counts, the ring round the tile most), so the AI still decides who goes where, who attacks whom and who pulls back to heal; several squads take different tiles of their own accord. *Value*: how strongly, 6 normal. *As HQ*: the building on the tile is worth as much to that AI as an HQ (a win condition): its campaign and fronts price it as one. A save keeps it |
| AI No-Go Zone (41) | *Side*'s AI never moves onto, ends a turn on, unloads onto or captures within *Radius* of the tile. It may still fire into the zone unless *No Fire*. *Outside*: the zone is everything farther than *Radius*, so the side keeps inside the circle (also on AI Avoid Zone). A unit already inside walks out and doesn't come back. *Name* (Marker Id) lets a later action switch it off: the same action with *On* off and that name (empty name: all of that side's no-go zones). Several actions with one name make one zone of many shapes. A save keeps it |
| AI Avoid Zone (42) | *Side*'s AI may go within *Radius* of the tile, but every tile of the way in, and the stop there, count against the move by *Value* (6 normal). Within a turn's move it takes the way round. A negative *Value* makes it a prefer zone ("prefer the south"). *Name* and *On* as for No-Go. A save keeps it |
| AI Ignore (43) | *Side*'s AI acts as if these weren't there as targets: it never attacks or captures them, and they count for nothing in its plans, neither value nor threat. It still can't walk through them or stop on them. What: the units the unit filter picks (*Ignore Units Of*, *Unit Kind*, *Unit Name*, *In Area*), the buildings the building filter picks (*Ignore Buildings Of*, *Building Kind*), or, with neither, everything within *Radius* of the tile (*In Area* on). A side given alone in *Ignore Units Of*, with nothing else: that whole side, its units and buildings, now and later. "Blakia ignores our HQ": *Whose AI* Blakia, *Ignore Buildings Of* the player, *Building Kind* HQ. *Name* and *On* as for No-Go. A save keeps it |
| AI Commit (44) | *Side*'s AI sends exactly these units for the tile, or the building on it: its units of *Unit Kind* and *Unit Name*, the *Count* nearest the tile (0: all of them), chosen when the action runs. The AI can't weigh it against its own plans, drop it or give those units anything else to do. They still pick their own way and their fights on the way, and keep out of no-go zones. It ends when the mission switches it off (*On* off, by *Name*) or it is achieved: the building taken by *Side* or destroyed, or, with no building, one of the units on the tile when *Side*'s turn starts (it got there and held it). A save keeps it (its units are chosen again on a load) |
| AI Bias (45) | *Side*'s AI leans toward a compass direction (*Text*: N, NE, E, SE, S, SW, W, NW) or, with no *Text*, toward the tile, by *Value* (6 normal: half a strength point a tile). It is a weight on top of everything else, not an order: a clearly better move still wins. Only units of *Unit Kind* or named *Unit Name* (empty: the whole side). *Name* and *On* as for No-Go. A save keeps it |
| Place Building (39) | a building of *Building Kind* on the tile for *Side* (Neutral: nobody's). *Building Kind* `None`: the building on the tile is taken away instead, and the ground under it shows again. Under a mission's briefing too: the briefing's board is thrown away at Start, so it shows only there ("where the city should be") |
| Set AI Profile (46) | *Side*'s AI plays with the profile named *Text* from now on (FrontEndSettings.aiProfiles; empty: the default). A save keeps it. A profile with fog-fair off sees the whole board; switching to a fog-fair one takes the cheat away |
| Set Team (36) | *Side* joins team *Value* (0: none): with alliances on (the scenario's "allies"), sides on one team are allies: they share sight, do not fight, and win together ("Jori is on our side now"). A save keeps it |
| Protect Ground (38) | the ground within *Radius* of the tile takes no damage and is never destroyed, nor the building on it (*On*), or can be again (off): "the bridge holds". A save keeps it |
| Reveal Area (34) | *Side* sees every tile within *Radius* of the tile (or of the unit named in *At Unit*, `{unit}` too, where it stands as the action runs) through the fog until it is hidden again (*On* off, the same *Marker Id*; empty: every one): a point of interest. A save keeps it |
| Highlight UI (35) | a part of the screen is outlined and flashes (*On*), or stops (off): *Text* names it, by its object's name or a component on it (`TransportPanel`); it appears when that element does, if it is not on screen yet. The look is `Resources/UIHighlight.prefab` (made the first time; edit it freely; its offsets are its margin) |
| Mark Reach (31) | puts the marker prefab (no text) on every tile the matching units can move to this turn with terrain cover *Value* or more, buildings left out ("the forests in reach"), named *Marker Id*`:x,y`; Hide Marker *Marker Id*`*` removes them all |
| Set Purchases (27) / Set Fog (28) | switches buying units, or fog of war, on or off for the rest of the game (a save keeps it) |
| Play Music (4) / Stop Music (5) | plays a track from `Resources/Music/Special` (empty: one at random), optionally looping / returns to the game's own music |
| Win (6) / Lose (7) | ends the game now: *Side* wins / loses (the side left wins). *Text*: the ending's name: a campaign mission with an outro made for that ending (Mission's Ending Outros) says it in place of its won or lost outro |
| Spawn Unit (8) | makes *Count* units of a kind for *Side* on the tile, each on the nearest free tile it can stand on if the tile is taken. Sets their strength, veterancy and name, and whether they can act this turn. *Out of sight*: on the nearest free tile no enemy can see (within 8 steps), so they come out of the fog. *At Unit*: by that unit instead of the tile (`{unit}`: the unit the trigger fired about, where it fell if it has died). *Target*: a transport's name: they are made aboard it, wherever it is (a squad in a helicopter over the water), as many as it has room for. |
| Give Units (9) / Give Building (10) | the matching units / buildings change hands to *Side* (units with their cargo; an HQ given away counts as taken) |
| Destroy Tile (11) / Repair Tile (12) | destroys the terrain within *Radius* (a bridge falls, a forest burns) / puts it back as it was, undamaged |
| Destroy Building (13) / Repair Building (14) | the matching buildings. Repair also fills a store (an FOB's supplies) to the brim |
| Set Veterancy (15) | the matching units' veterancy, 0 to 3: set it, or add to it (Mode) |
| Set Stat (16) | the matching units' health (strength 0 to 6; 0 destroys the unit), ammunition, fuel or supplies: set it, or add to it |
| Enable / Disable / Reset Trigger (17, 18, 22) | switch a trigger on or off, or let it fire again (empty: this trigger) |
| Give Money (19) | *Side* gets gold, or has exactly that much |
| Destroy Units (20) | the matching units die |
| Play Sound (21) | plays a sound from `Resources/Dialogue` once |
| Ready Units (23) | the matching units can act again this turn (Value 1), or have used their turn (Value 0) |
| Place Units (30) | the matching units are lifted onto the tile, or the nearest free tile, at once: nothing walked, nobody dies (unlike Destroy Units then Spawn Unit, which counts a loss against the mission's par); *Ready to act*: they may act again this turn. Unit Name `{unit}`: the unit the trigger fired about ("the car that parked on the HQ moves over") |
| Order Units (26) | the matching units move and attack as if ordered: toward the unit in *Attack Unit*, or the nearest unit of *Or Nearest Of* (with *Value* above 0: the nearest standing in that much cover or more, if any is; *Target Fresh*: the strongest it can reach and attack this turn, ties going to one in that cover, then the nearest; *Target Exposed*: the nearest on less than *Value* cover; *Target On Tile*: whoever of *Or Nearest Of* stands on the tile, else head for the tile), attacking it if they reach it this turn; with no target, toward the tile. *Force*: the whole way this turn, however far (no movement or fuel limit: "you WILL move here"); boarding a transport (*Attack Unit* a friendly transport), it is put aboard even where the rules give no way in (over water, no room to walk); several units ordered by one action never pick the same tile. *From Tile*: attack from the tile (*Tile X*, *Tile Y*) if it can get there and fire from it (with *Or Nearest Of*: whoever of that side it can fire on from there). *In Place* (with *Or Nearest Of*): each fires from where it stands at the nearest of that side it can hit from there, without moving; one with nobody in reach holds. A target of its own side that can carry it: it gets in. They have then used their turn. They go one at a time, *Seconds* apart (0.3 if not set), as the AI paces its moves; Spawn Unit actions in a row appear 0.1 s apart. (For scripted ambushes: "the raider goes for our grunt".) |
| Strike Tile (29) | the matching units that strike ground or from afar (a Missile; see *Strikes* in the main README) strike the tile, if it is in their range and they have their turn: at once, or launched to land when their side's next turn starts. They have then used their turn. ("The enemy launches at the bridge.") |
| Keep Turn (47) | the end of turn the player has just asked for is called off: the side plays on, as if End turn had not been pressed. Put it before the lines (End Turn Asked); later on it still calls off an end waiting for the board to be still |
| Set Terrain (48) | the tiles within *Radius* of the tile (or of *At Unit*'s: `{unit}`, the unit that set it off, where it stands as this runs) become the terrain named in *Text* (OilFields, Sand ...), as painted: not a destruction, so Repair Tile has nothing to put back. Not a building's tile; a unit that can't stand on the new ground is lost; tiles already of that terrain are left alone. A save keeps it |
| Fire Random (49) | fires one of the parts of the trigger named in *Trigger* (its *Parts*), picked at random among those met now: "oil wells up at one of these places". Each part is a switched-off trigger with actions (it fires only this way, whatever its own Repeat). None met: nothing (a warning). The pick comes from the board as it stands (units, money, the day), so a replay or another device in the same game picks the same |
| Wait (24) | the trigger's next action waits *Seconds* (for pacing a scene; to wait turns, use a trigger's Delay) |

**On terrain / Cover below** (unit conditions): only units on those terrains (comma-separated names), or on less cover
than the number, where the event happened (Unit Moved: where it went; Unit Damaged: where it was hit). "A squad hit out
in the open": Unit Damaged, Cover Below 2. "Someone walks onto a hill": Unit Moved, On Terrain Hills.

**{unit}**: a unit name of `{unit}` in an action (Unit Name, Attack Unit, Camera Focus's On Unit) means the unit the
trigger fired about: who entered the area, was selected, was hit, fired first. For All Of / Any Of, the first part that
is met and has one. A unit's state (Unit Starving, Out Of Ammo, Out Of Fuel, Cut Off) names the first matching unit in that
state. ("When a grunt comes near the city, the tank attacks *that* grunt.")

If an action matches nothing, it says so once in the console: no unit to give, no side by that name, no such marker
prefab. It never fails silently.

## Campaign buildings
A building prefab in `Resources/CampaignBuildings` loads by name like any other but isn't in the map editor's palette. A building's *Becomes On Capture* (a building kind) replaces it, once captured, with that kind for the side that took it. `Hideout` is an HQ (supply, range 8) that looks and is named like a village and becomes a plain Village when captured (1.8, Gurgen's hideout). Place it from a scenario file or with Place Building.

## Dialogue

- `Assets/Resources/Dialogue.prefab` is the dialogue box (`DialogueBox`): a dark, see-through panel with the
  speaker's name and their line, and a **Next** button (Return also works, Space does not, because Space ends the
  turn). The speaker's full-body portrait stands beside the panel, on the side the line asks for. The last speaker on
  the other side stays there, dimmed. The box is made once by HexTactica ▸ Scenario Triggers ▸ Recreate Dialogue
  Prefab. After that it is yours to restyle in Unity: the component finds its parts through its fields. Its settings
  are on the component: button labels, keys, how fast the text is written out, a sound as it opens, voice volume.
- While a line is up, the game is held (`GameController.ScriptHold`). No side plays, the AI waits, the board takes no
  clicks, and the turn can't be ended. The box's full-screen shade catches clicks too.
- **Sounds never overlap.** Each line's sound plays on the box's own audio source and stops when the line closes. If
  two triggers speak at once, their lines are queued and shown one after the other.
- A line names a **character**: a `DialogueCharacter` asset in `Assets/Resources/Characters`, with a display name, a
  portrait and a name colour. It also records which way the person in the portrait looks as drawn, so the box can
  mirror the picture to look toward the text whichever side it stands on. Three placeholders are there for now (`Placeholder Officer`,
  `Placeholder Scout`, `Placeholder Commander`, from `Assets/Sprites/Portraits`). Replace their portraits, or add new
  characters, when the real art exists.
- With no dialogue box (headless tests, or a missing prefab), each line goes to the log and nothing waits. A missing
  prefab is reported once.

## Markers

A marker is a "go here" sign on a tile: a ring round the tile, an arrow bobbing over it, and the action's text
("Take the bridge"). You don't need to make one. `Assets/Resources/ScenarioMarkers/Marker.prefab` is made for you
the first time Unity opens the project, and every Show Marker action uses it unless you drag another prefab into
*Looks Like*.

- *Name (to hide it later)* is optional. Give the marker a name, such as `bridge`, if a later Hide Marker action
  should remove just this one; Hide Marker then offers it in a list. Without a name, only Hide Marker's
  "every marker" removes it.
- For other looks (a skull for "destroy this", a flag), add more marker prefabs beside it. Each needs a
  `ScenarioMarker` component on its root. A marker's particle systems and animators restart each time it is shown.

## Saving

- A scenario file keeps the triggers as authored.
- A saved game (the in-game menu, the S key) also keeps how far they have got:
  - each trigger's fired count, its counts, how many turns it has been held, and whether it is on;
  - how many turns each side has begun;
  - the level clock;
  - the markers shown;
  - actions still waiting;
  - the conversation that was on screen, which is shown again on load.

  A save loads exactly as it was saved.
- Conditions, actions and every other enum are saved **by number** (shown in the tables above). New values always go
  at the end. A number is never reordered, renumbered or reused (see `ScenarioTrigger.cs`). Renaming a field drops
  its value from existing files, so keep field names.

## The tutorial missions

The tutorials are campaign missions (see `Assets/FrontEnd/README.md`, *Campaign*), so their files are in
`Assets/Resources/Campaign/Scenarios`, not with the scenarios. `Tutorial.dat` is a complete example, and the test `tutorial-playthrough` plays it
through:
- **Turn 1:** the scout introduces the grunt, with a marker on him. Selecting him moves the marker to a target tile
  and explains the two-click move. The lesson goes on only once he stands on that tile: "Good job!", then the
  end-turn hint, and only then is the ambush armed.
- **Raiders' turn:** a raider spawns in the fog and is ordered to attack the grunt. "Enemy spotted!" as it comes into
  sight. Taking damage (after the shot has landed) brings "move into supply to heal", with a marker on a tile in
  supply, and arriving there brings "Good, now end your turn". After that the raider holds its ground, resupplied
  every turn so it never starves, until it is killed.
- **Turn 3:** if the HQ was never opened, a hint points at it. Buying a grunt and a supply truck are each explained.
  A bought grunt is pointed at the neutral city to capture.
- **The end:** the attack hint comes once the truck is bought (or on turn 4), and killing the raider wins.

`Tutorial 2.dat` (test `tutorial2-playthrough`) teaches transports and supply, on Tutorial 1's ground with a short
road east from the HQ to a raider-held village:
- **Turn 1:** load the grunt into the truck (*Unit Boarded*), then the supply unit; only then is the drive asked for.
  The marked tile is beyond the HQ's supply: the supply unit aboard the truck is what supplies it. Unloading the grunt
  (*Unit Unloaded*) ends the lesson's first part.
- **Turn 2:** a recon car and a second squad arrive; the squad boards the car. The lookout on the village is held
  and fed every turn. Destroying it, then standing a grunt on the village, wins. Losing every grunt loses.
- A unit out of supply brings a reminder to get back near the HQ or the truck.

The raiders' side starts with nothing. It isn't knocked out because it isn't *eliminable* (below). Losing every unit is
the tutorial's own loss trigger.

## The scenario's words

At the top of the Scenario Script's inspector:
- **Description** is shown with the scenario when it is picked in the menus.
- **Win Text** and **Loss Text** are shown on the post-game screen, above the game's findings.

They are saved at the top of the scenario file (`"description"`, `"winText"`, `"lossText"`).

## What can be bought

The units a scenario lets the sides buy are the GameController's **Allowed Units** (`"allowedUnits"` in the file; empty
means every unit). The map editor's "All units" list is what you can place on the map, not what can be bought. With
purchases off, the HUD doesn't show gold.

A side can also be barred from units of its own: the player's **Banned Units** (`"bannedUnits"` in its `players` entry:
comma-separated unit names, a base name covering its faction's versions: "Grunt, Marine"; `*` for every unit). Its buildings never offer them,
to the player or the AI (Building.CanBuild). Act 2's warlords buy no grunts or marines and its peacekeepers no
conscripts, though both field the Union's kit; in 2.4 the warlords' navy is gunboats only and the peacekeepers build nothing.

## Sides that can't be knocked out

Each Player has **Eliminable**, on by default. Switch it off in the Player's inspector for a side the scenario keeps in
the game whatever happens: losing its HQ or its last unit doesn't knock it out, as for an enemy that starts with
nothing and is sent in by triggers. The scenario file saves the setting with the side (`"eliminable": false`). A side
that can't be knocked out never loses on its own, so end such a game with a Win or Lose action.

## Worked example: a tutorial beat

1. **Briefing**: Level Start → Camera Focus on the bridge (3,-1), zoom 25 → Dialogue (Placeholder Officer: "Take
   the bridge before nightfall.") → Show Marker `Marker`, id `bridge`, text "Take the bridge", at (3,-1).
2. **Across**: Units In Area, the player's units, (3,-1) radius 0, held for 1 of the player's turns (Delay 1) → Hide Marker `bridge` →
   Dialogue (Placeholder Scout, right: "We're over!") → Spawn Unit 2 Tank for the AI at (7,-4), named "Counterattack".
3. **Counterattack beaten**: Units At Most, the AI's units named "Counterattack", 0 → Play Music (a track you have put in
   `Resources/Music/Special`; that folder is empty for now) → Win for the player.
4. **Out of time**: Day Reached 8 → Dialogue ("Too late.") → Lose for the player.

## For programmers: adding a condition or action

1. Append the enum value with a new, never-used number (`ScenarioTrigger.cs`).
2. A fact that happens and is gone: count it in the one place it happens (an event the game already raises, or
   `ScenarioScript.Observe`, which compares each unit with the last frame). A state: a query on `ScenarioGame`.
3. A `case` in `ScenarioScript.IsMet` (or `Do`) that calls only `ScenarioGame`, which calls the game's own methods
   (`Unit.ChangeOwner`, `Building.ChangeOwner`, `HexTile.RepairFully`, `GameController.EndGame`, …).
4. Reuse a field if its meaning fits. Otherwise add one, with a tooltip that starts with the type's name.
5. Add it to the field tables and the summary text in `Editor/ScenarioTriggerDrawers.cs`.
6. Save: fields are saved by name automatically (`ScenarioJson`). Progress fields get `[ScenarioState]`.
7. Add a row to the tables above, and a check in `Tests/ScenarioTriggerChecks.cs`
   (`PROBE=export-rules bash Tests/run.sh Assets` writes its file; `ONLY=rules NAME=script- bash Tests/run.sh Assets`
   runs the checks).


## Timing notes

- An AI starts nothing new while a trigger is about to fire or its actions are running (a camera move, a wait, a line): a
  scene set off by its last action (a unit dying) plays before its next one.
- A trigger switched on after the click it waits for (the unit is already selected, its move already proposed, its cargo
  already picked) counts that click: a quick player is not ignored.
- *Turn Started* counts only turns that begin after a trigger is switched on. A trigger switched on by one that fires
  at a turn's end (Turn Over) misses the turn that end hands to: use *Day Reached* with *On Whose Turn* (it's that
  side's turn now) for "in his next turn".
- *Camera Focus* on `{unit}` that has died goes where it fell.
- The dialogue box's button says Next while the trigger under way (or one it sets off) has more lines to come, and
  Close at the last.
- *Outside Area* (a trigger's, with *In Area* on): only units or events outside the area, not within it ("the truck
  drove anywhere but the marked tile").
- *Destroy Units* with *Withdraw*: they leave the board (fled, gone home): no death played, nobody's kill or loss.
- *Wait* with *Until Still*: also until nothing on the board moves or fights (a scripted move or attack has played out), at most 8 s.
- *Units At Most / At Least* with *Armed Only*: only units that can attack (supply units and trucks left out).
- *Highlight UI* names: an object (`TransportPanel`), a path inside one (`TransportPanel/Panel`), or a component's field (`Hud.detailsButton`: the More button).
  The HUD's panels keep their visible box in a child called `Panel`: name that (`ProductionPanel/Panel` for the build list,
  `TransportPanel/Panel` for a transport's cargo), not the panel's root, which spans the screen and lights up nothing
  useful. (Both were missed once: the transport panel in Act 1, the build list in 2.1.)
