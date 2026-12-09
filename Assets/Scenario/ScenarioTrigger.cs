using System;
using System.Collections.Generic;
using UnityEngine;

// The data of a scenario's script (ScenarioScript): triggers, their conditions and their actions. Saved in the
// scenario file ("script", ScenarioJson) and shown in the inspector (Editor/ScenarioTriggerDrawers).
//
// Enums are saved by number: every value has an explicit one, new values go at the end, and a number is never
// reordered, renumbered or reused (scenario files store the integer). To retire a value, delete it and leave a comment
// that its number is unused.

/// <summary>What a trigger waits for. Saved by number: append only (see the top of this file).</summary>
public enum TriggerCondition {
    /// <summary>The first moment of play (once the pre-game screen has gone).</summary>
    LevelStart = 0,
    /// <summary>Units matching the unit filter have moved (or appeared) into the area: Count times.</summary>
    UnitEnters = 1,
    /// <summary>Units matching the unit filter have died: Count of them. Value 0: any way; 1: killed in action (shot, or aboard a transport shot down); 2: lost without a shot (starved out of supply, ditched out of fuel).</summary>
    UnitKilled = 2,
    /// <summary>A building matching the building filter has been taken by Side (captured, or given by a trigger): Count times.</summary>
    BuildingCaptured = 3,
    /// <summary>A building matching the building filter has been destroyed (its health ran out): Count of them.</summary>
    BuildingDestroyed = 4,
    /// <summary>The day shown on screen ("day 3") is Value or later, on Side's turn (Any: whoever's turn it is).</summary>
    DayReached = 5,
    /// <summary>At least Count units matching the unit filter stand within Radius of the tile (now).</summary>
    UnitsInArea = 6,
    /// <summary>Side has at least Value gold (now).</summary>
    MoneyAtLeast = 7,
    /// <summary>Side has at most Value gold (now).</summary>
    MoneyAtMost = 8,
    /// <summary>Units matching the unit filter have been bought at a building: Count of them.</summary>
    UnitBuilt = 9,
    /// <summary>A unit matching the unit filter lost strength and was left at Value strength or less (0: destroyed): Count times.</summary>
    UnitDamaged = 10,
    /// <summary>Side's turn has ended: Count times.</summary>
    TurnOver = 11,
    /// <summary>A unit matching the unit filter gained strength and reached Value strength or more: Count times.</summary>
    UnitHealed = 12,
    /// <summary>At least Count units matching the unit filter are out of supplies (they lose strength every turn).</summary>
    UnitStarving = 13,
    /// <summary>At least Count units matching the unit filter are out of ammunition.</summary>
    UnitOutOfAmmo = 14,
    /// <summary>At least Count units matching the unit filter are out of fuel.</summary>
    UnitOutOfFuel = 15,
    /// <summary>At least Count units matching the unit filter have Value percent of a full tank or less (and some left).</summary>
    UnitLowOnFuel = 16,
    /// <summary>The trigger named After Trigger has fired at least once.</summary>
    AfterTrigger = 17,
    /// <summary>Every trigger named in Parts has its condition met now (AND).</summary>
    AllOf = 18,
    /// <summary>At least one trigger named in Parts has its condition met now (OR).</summary>
    AnyOf = 19,
    /// <summary>None of the triggers named in Parts has its condition met now (NOT / NOR).</summary>
    NoneOf = 20,
    /// <summary>Side's turn has begun (after its upkeep): Count times.</summary>
    TurnStarted = 21,
    /// <summary>At most Value units matching the unit filter are alive (0: all of them are gone).</summary>
    UnitsAtMost = 22,
    /// <summary>At least Count buildings matching the building filter are held by Side (now).</summary>
    BuildingOwned = 23,
    /// <summary>At least Count units matching the unit filter stand outside their side's supply (now).</summary>
    UnitCutOff = 24,
    /// <summary>At least Value units matching the unit filter are alive (now): "when you have 3 tanks".</summary>
    UnitsAtLeast = 25,
    /// <summary>The player has selected a unit matching the unit filter (clicked it): Count times.</summary>
    UnitSelected = 26,
    /// <summary>The player has opened the build list of a building matching the building filter, held by Side (clicked it): Count times.</summary>
    BuildingSelected = 27,
    /// <summary>At least Count units matching the unit filter have used their turn (moved, fired, or waited) (now).</summary>
    UnitSpent = 28,
    /// <summary>A unit matching the unit filter comes into Seen By's sight (it was hidden by the fog, or new): Count times. With no fog, units are in sight as they appear.</summary>
    UnitSpotted = 29,
    /// <summary>A unit matching the unit filter has got into a transport (In Area: the transport's tile within the area): Count times.</summary>
    UnitBoarded = 30,
    /// <summary>A unit matching the unit filter has got out of a transport (In Area: the tile it got out onto within the area): Count times.</summary>
    UnitUnloaded = 31,
    /// <summary>A unit of Side (of Unit Kind) has ordered a strike (Strikes: a missile launched, a barrage fired on ground); In Area: aimed at a tile within the area: Count times.</summary>
    StrikeLaunched = 32,
    /// <summary>A strike by a unit of Side (of Unit Kind) has landed (a missile arriving, a barrage); In Area: on a tile within the area: Count times.</summary>
    StrikeLanded = 33,
    /// <summary>The player has proposed a move for a unit matching the unit filter (clicked a tile it can reach once: the path shows, the move not yet made); In Area: to a tile within the area: Count times. A tutorial's attack step: the move to the tile next to an enemy is proposed, so the enemy can be clicked from there.</summary>
    MoveProposed = 34,
    /// <summary>The player clicks a matching enemy unit, to see where it can go and what it can hit (not an attack on it): Count times. A tutorial's "that is HIS reach, not yours".</summary>
    EnemyInspected = 35,
    /// <summary>The player clicks an enemy to see what an attack on it would do (the numbers over both units; not yet fired), with a unit matching the unit filter; Value 1: only when the defender would fire first (the "!": it is in more cover than the attacker can use): Count times.</summary>
    AttackProposed = 36,
    /// <summary>A unit matching the unit filter, attacked, fired first (an ambush: its cover and veterancy beat the attacker's concealment and veterancy): Count times.</summary>
    Ambush = 37,
    /// <summary>A unit matching the unit filter has moved itself (In Area: onto a tile within the area), however far, wherever from: Count times. Getting into or out of a transport, riding in one, and being lifted by Place Units are not moves.</summary>
    UnitMoved = 38,
    /// <summary>At least Count units matching the unit filter stand on ground with less than Value cover (now): "a squad left out in the open" (Value 2: on grass, a road, sand).</summary>
    UnitsExposed = 39,
    /// <summary>The player has clicked a unit matching the unit filter in its transport's panel, to put it down (the tiles it can get out onto show; not yet out): Count times.</summary>
    UnloadProposed = 40,
    /// <summary>Side's supply line shows a contact ("?"): an enemy it cannot see is cutting, or turning aside, its supply in transit (now).</summary>
    SupplyContact = 41,
    /// <summary>At least Count buildings matching the building filter have lost Value % of their health or more (now; a destroyed one too): "the city is half wrecked" (Value 50).</summary>
    BuildingDamaged = 42,
    /// <summary>The board is shown under a campaign mission's briefing, before it starts: the trigger's markers, camera and revealed ground are shown there (nothing else is done; it never fires in play).</summary>
    Briefing = 43,
    /// <summary>A unit matching the unit filter fired at a side that did not see it before the shot (it gave itself away: artillery firing from the fog): Count times. Seen By: the side fired on (the player, by default; Any: anyone).</summary>
    FiredFromFog = 44,
    /// <summary>A unit matching the unit filter was attacked and held: the attacker lost more strength than it dealt ("you can't beat a dug-in defense head-on"). Killed By: the attacker's side (Any: anyone). Count times.</summary>
    AttackRepulsed = 45,
    /// <summary>A unit matching the unit filter was fired on. Killed By: the attacker's side; Killer Kind: the attacker's kind; Lost At Least: only a shot that took that much strength or more (6 from full: killed in one shot). Count times.</summary>
    UnitAttacked = 46,
    /// <summary>Now: at least *Count* matching units stand within *Value* tiles of an enemy unit (a unit of a side at war with theirs). Ready Only: only units still able to act. "Anna is within 4 of an enemy".</summary>
    NearEnemy = 47,
    /// <summary>Over one turn of the *Killed By* side, at least *Value* units matching the unit filter were destroyed by it, or were in supply when that turn began and are cut off when it ends ("the Blakians cut off a chunk of his front"). Judged at the end of each such turn; Count times.</summary>
    TurnLosses = 48,
    /// <summary>The player asks to end *Side*'s turn (the End turn button, or Space), before it ends: Count times. With a Keep Turn action first in the trigger, the turn is not ended ("you ended your turn without building: have it back").</summary>
    EndTurnAsked = 49,
    /// <summary>Now: at least Count tiles within Radius of the tile are of a terrain named in On Terrain (comma-separated): "the oil is still there", "this place is sand (no oil on it)".</summary>
    TerrainIs = 50,
    /// <summary>At least Count units matching the unit filter are trapped: standing in AI no-go ground (the side's AI No-Go Zone) with no tile they could move to outside it ("we're cut off"). Count times.</summary>
    UnitTrapped = 51,
    /// <summary>The player uses Next unit (the HUD button) on *Side*'s turn: Count times. The unit it selects is the trigger's unit (none when no unit is left to move).</summary>
    NextUnitAsked = 52,
}

/// <summary>What a trigger does. Saved by number: append only (see the top of this file).</summary>
public enum TriggerActionType {
    /// <summary>Show Lines in the dialogue box, one after the other; the game is held until the last is closed.</summary>
    Dialogue = 0,
    /// <summary>Move the camera to the tile (and zoom to Zoom, 0 keeping the zoom) over Seconds.</summary>
    CameraFocus = 1,
    /// <summary>Show the marker prefab Marker on the tile, with Text, known by Marker Id.</summary>
    ShowMarker = 2,
    /// <summary>Remove the marker with Marker Id (empty: every marker).</summary>
    HideMarker = 3,
    /// <summary>Play the music track Track from Resources/Music/Special (empty: one at random), looping if Loop.</summary>
    PlayMusic = 4,
    /// <summary>Back from a special track to the game's own music.</summary>
    StopMusic = 5,
    /// <summary>The game ends: Side wins. Text: the ending's name, for a campaign mission's outro made for it (Mission.endingOutros).</summary>
    Win = 6,
    /// <summary>The game ends: Side loses (the other side wins). Text: the ending's name, as for Win.</summary>
    Lose = 7,
    /// <summary>Make Count units of Unit Kind for Side on the tile (beside it if taken), with Value strength and Veterancy.</summary>
    SpawnUnit = 8,
    /// <summary>The units matching the unit filter change hands to Side.</summary>
    GiveUnits = 9,
    /// <summary>The buildings matching the building filter change hands to Side.</summary>
    GiveBuilding = 10,
    /// <summary>The terrain within Radius of the tile is destroyed (a bridge falls, a forest burns).</summary>
    DestroyTile = 11,
    /// <summary>The terrain within Radius of the tile is put back as it was before it was destroyed, undamaged.</summary>
    RepairTile = 12,
    /// <summary>The buildings matching the building filter are destroyed.</summary>
    DestroyBuilding = 13,
    /// <summary>The buildings matching the building filter are repaired fully.</summary>
    RepairBuilding = 14,
    /// <summary>The units matching the unit filter get Value veterancy (Mode Add: that much more), 0 to 3.</summary>
    SetVeterancy = 15,
    /// <summary>The units matching the unit filter get Value of Stat (Mode Add: that much more), within 0 and the unit's most.</summary>
    SetStat = 16,
    /// <summary>The trigger named Trigger is switched on (its counts start again from now).</summary>
    EnableTrigger = 17,
    /// <summary>The trigger named Trigger is switched off.</summary>
    DisableTrigger = 18,
    /// <summary>Side gets Value gold (Mode Set: has exactly Value).</summary>
    GiveMoney = 19,
    /// <summary>The units matching the unit filter are destroyed.</summary>
    DestroyUnits = 20,
    /// <summary>Play the sound Sound (Resources/Dialogue) once.</summary>
    PlaySound = 21,
    /// <summary>The trigger named Trigger may fire again: its fired count and its counts start again from now.</summary>
    ResetTrigger = 22,
    /// <summary>The units matching the unit filter may act again this turn (or, with Value 0, have used their turn).</summary>
    ReadyUnits = 23,
    /// <summary>The trigger's next action waits Seconds of play: pacing within a scene (a pause after a camera move, before a line). For waiting turns, use a trigger's Delay.</summary>
    Wait = 24,
    /// <summary>The camera shows the whole board.</summary>
    CameraFrameBoard = 25,
    /// <summary>The units matching the unit filter move and attack as ordered: toward the unit named Target (or the nearest unit of Target Side), attacking it if they can reach it this turn; with no target, toward the tile. Each then has used its turn.</summary>
    OrderUnits = 26,
    /// <summary>Buying units at buildings is switched on or off (On) for the rest of the game.</summary>
    SetPurchases = 27,
    /// <summary>Fog of war is switched on or off (On) for the rest of the game.</summary>
    SetFog = 28,
    /// <summary>The units matching the unit filter that strike (they target ground, or their attack lands later: Strikes) strike the tile, if it is in their range: at once, or launched to land when their side's next turn starts. Each then has used its turn.</summary>
    StrikeTile = 29,
    /// <summary>The units matching the unit filter (Unit Side, Unit Kind, Unit Name) are lifted onto the tile, or the nearest free tile they can stand on, at once: no path walked, no fuel, nothing entered on the way, and no one dies (a scenario's "try that again from here"). Ready To Act: they may act again this turn.</summary>
    PlaceUnits = 30,
    /// <summary>Show the marker prefab Marker (no text) on every tile the units matching the unit filter can move to this turn with terrain cover of Value or more, buildings left out: "the forests in reach". The marks are named Marker Id + ":x,y"; Hide Marker with Marker Id + "*" removes them all.</summary>
    MarkReach = 31,
    /// <summary>The units matching the unit filter fire a salute: each plays its fire animation and sound toward the tile Value tiles above it (straight up the screen), and its weapon's impact shows there. Nothing is hit, no turn is used. Pace several with Wait.</summary>
    Salute = 32,
    /// <summary>The mission's stars: Value more (a negative value: fewer), for the reason in Text, shown on its post-game screen. Each fires once; they add up.</summary>
    BonusStars = 33,
    /// <summary>Side sees every tile within Radius of the tile (On) until it is hidden again (On off, the same Marker Id; empty: every one): a point of interest shown through the fog.</summary>
    RevealArea = 34,
    /// <summary>A part of the screen is outlined and flashes to draw the eye (On), or stops (off): Text names it (a panel's object name, or its component, e.g. TransportPanel), Marker Id names the highlight (empty: Text). The look is Resources/UIHighlight.prefab.</summary>
    HighlightUI = 35,
    /// <summary>Side joins team Value (0: no team): with alliances on, sides on one team are allies (they share sight, do not fight, win together). "Jori is on our side now."</summary>
    SetTeam = 36,
    // 37: unused (was Set Objective).
    /// <summary>The ground within Radius of the tile takes no damage and cannot be destroyed (On), or can again (off): "the bridge holds". A save keeps it.</summary>
    ProtectGround = 38,
    /// <summary>A building of Building Kind is put on the tile for Side (Neutral: nobody's). Building Kind "None": the building on the tile is taken away, its own ground showing again. Under a mission's briefing too (Briefing): the briefing's board is thrown away at Start, so it shows only there ("where the city should be", "nothing where it is now").</summary>
    PlaceBuilding = 39,
    /// <summary>Side's AI goes for the tile (On; off: its own plans again): a building there is to be taken, whoever holds it is to be fought. The AI decides who goes where and who pulls back (ScenarioAIGoal). Value: how strongly, 6 normal. As HQ: the building there is worth as much to it as an HQ (a win condition): it plans for it as for an HQ.</summary>
    SetAIObjective = 40,
    /// <summary>Side's AI never moves onto, ends a turn on, unloads onto or captures within Radius of the tile (On; off: the zones named Marker Id, empty: all of them). It may fire into it unless No Fire. A unit inside leaves and does not come back.</summary>
    AINoGoZone = 41,
    /// <summary>Side's AI counts every tile within Radius of the tile against a move that goes in or stops there, by Value (6 normal; negative: it prefers that ground). On off: the zones named Marker Id (empty: all).</summary>
    AIAvoidZone = 42,
    /// <summary>Side's AI acts as if these were not there as targets (no attack, no capture, no worth, no threat), though it still cannot walk through or stop on them: the units matching the unit filter, the buildings matching the building filter, or (neither given, In Area) everything within Radius of the tile; a side named alone (Unit Side) and nothing else: that whole side. On off: those named Marker Id (empty: all).</summary>
    AIIgnore = 43,
    /// <summary>Side's AI sends exactly these units (Unit Kind, Unit Name; Count of them nearest the tile, 0: all) for the tile or the building on it, and nothing else may have them, until it is achieved (taken, destroyed, or reached and held to Side's next turn) or switched off (On off: Marker Id, empty: all). They choose their own way and fights, and keep to no-go zones.</summary>
    AICommit = 44,
    /// <summary>Side's AI leans toward a compass direction (Text: N, NE, E, SE, S, SW, W, NW) or, with no Text, toward the tile, by Value (6 normal): a preference on top of everything else, not an order. Only units named Unit Name or of Unit Kind (empty: the whole side). On off: Marker Id (empty: all).</summary>
    AIBias = 45,
    /// <summary>*Side*'s AI plays with the profile named *Text* from now on (FrontEndSettings.aiProfiles; empty: the default). "Jori's cheat is switched off": a fog-fair profile. A save keeps it.</summary>
    SetAIProfile = 46,
    /// <summary>The end of turn the player has just asked for is called off: the side plays on, as if End turn had not been pressed. Put it before the trigger's lines (End Turn Asked); later, it still calls off an end that is waiting for the board to be still.</summary>
    KeepTurn = 47,
    /// <summary>The tiles within Radius of the tile (or of At Unit's: {unit}, the unit that set the trigger off) become the terrain named Text (as painted: not a destruction, so Repair Tile has nothing to put back): oil welling up in the sand, and the oil taken. Not a building's tile; a unit that can't stand on the new ground is lost; supply and sight are worked out again. A save keeps it.</summary>
    SetTerrain = 48,
    /// <summary>Fire one of the parts of the trigger named Trigger (its Parts list), picked at random among those whose condition is met now: "oil wells up at one of these places". Each part is a trigger with actions (switched off, so it fires only this way). None met: nothing (a warning). The pick comes from the board as it stands (units, money, the day), so a replay or another device in the same game picks the same.</summary>
    FireRandom = 49,
}

/// <summary>SetStat: which of a unit's values. Saved by number: append only.</summary>
public enum UnitStat { Health = 0, Ammo = 1, Fuel = 2, Supplies = 3 }

/// <summary>SetVeterancy, SetStat, GiveMoney: set to the value, or add it (a negative value takes away). Saved by number: append only.</summary>
public enum ValueMode { Set = 0, Add = 1 }

/// <summary>Which side of the dialogue box a speaker's portrait stands. Saved by number: append only.</summary>
public enum PortraitSide { Left = 0, Right = 1 }

/// <summary>
/// A side in a trigger: a player's id (0, 112, ... as the scenario file has them), or one of these.
/// </summary>
public static class TriggerSide {
    public const long Any = -1;
    /// <summary>Any side a person plays (the first one, where one side is meant: a unit given "to the player").</summary>
    public const long Human = -2;
    /// <summary>Any side an AI plays (the first one, where one side is meant).</summary>
    public const long AI = -3;
    /// <summary>Nobody: a neutral building, or none.</summary>
    public const long Neutral = -4;
}

/// <summary>Marks a field that is the script's progress in a game, not part of the scenario as authored: saved in a game, not in the scenario as authored (ScenarioScript.ToJson(false)).</summary>
[AttributeUsage(AttributeTargets.Field)]
public class ScenarioStateAttribute : Attribute { }

/// <summary>One line of a conversation (TriggerActionType.Dialogue).</summary>
[Serializable]
public class DialogueLine {
    [Tooltip("Who speaks: a Dialogue Character asset in Resources/Characters, by its asset name (its portrait, name and colour). Empty: nobody (no portrait, no name).")]
    [ResourceName("Characters", typeof(DialogueCharacter))] public string Character = "";
    [Tooltip("What they say.")]
    [TextArea(2, 6)] public string Text = "";
    [Tooltip("A sound played with the line (drag a clip in): a voice line or a noise. Empty: silent. It stops when the line is closed, so lines never talk over each other.")]
    [ResourceName("Dialogue", typeof(AudioClip))] public string Sound = "";
    [Tooltip("Where the portrait stands. Left or right of the text.")]
    public PortraitSide Portrait = PortraitSide.Left;
}

/// <summary>One thing a trigger does (TriggerActionType). Every parameter is a plain field: each type uses some (see the tooltips; the inspector shows only those).</summary>
[Serializable]
public class TriggerAction {
    public TriggerActionType Type = TriggerActionType.Dialogue;

    [Tooltip("Dialogue: the lines, shown one after the other; the next action of the trigger waits until the last is closed.")]
    public List<DialogueLine> Lines = new List<DialogueLine>();

    [Tooltip("Camera Focus, Show Marker: on this unit instead of a tile (a marker follows it as it moves). Empty: the tile. {unit}: the unit the trigger fired about (Camera Focus only).")]
    [UnitName] public string AtUnit = "";
    [Tooltip("Show Marker on a unit: hidden while the player cannot see the unit (off: shown in the fog too, giving its place away, as a marker on an enemy to hunt down means to).")]
    public bool HideInFog;
    [Tooltip("Set Purchases, Set Fog: on or off.")]
    public bool On = true;

    [Tooltip("Camera Focus, Show Marker, Spawn Unit, Order Units (with no target), Destroy Tile, Repair Tile, and the unit and building filters (with In Area): the tile, x (cube coordinates, as the HUD and the scenario file give them).")]
    [TileField] public int TileX;
    [Tooltip("Camera Focus, Show Marker, Spawn Unit, Destroy Tile, Repair Tile, and the unit and building filters (with In Area): the tile, y (z is -x-y).")]
    public int TileY;
    [Tooltip("Destroy Tile, Repair Tile: tiles within this many steps of the tile (0: the tile only). Unit and building filters with In Area: the area's radius.")]
    public int Radius;

    [Tooltip("Camera Focus: the camera's zoom (orthographic size; smaller is closer). 0: keep the zoom.")]
    public float Zoom;
    [Tooltip("Camera Focus: seconds the camera takes to get there (0: at once). Wait: seconds the next action waits.")]
    public float Seconds = 1f;

    [Tooltip("Show Marker: what the marker looks like: a marker prefab (the default ring-and-arrow is Marker; drag in another to use it).")]
    [ResourceName("ScenarioMarkers", typeof(GameObject), ResourceKind.Marker)] public string Marker = "Marker";
    [Tooltip("Show Marker: a name for this marker, so a Hide Marker action can remove it later (optional: without one, only Hide Marker's 'every marker' removes it). Showing a name again moves that marker. Hide Marker: the marker to remove, or every marker.")]
    [MarkerName] public string MarkerId = "";
    [Tooltip("Show Marker: the text shown with the marker (empty: none). Set Terrain: the terrain's name (OilFields, Sand ...). Set AI Profile: the profile's name.")]
    public string Text = "";

    [Tooltip("Play Music: the track in Resources/Music/Special, by its clip's name (empty: one at random).")]
    [ResourceName("Music/Special", typeof(AudioClip))] public string Track = "";
    [Tooltip("Play Music: play it until Stop Music (else the game's music comes back when it ends).")]
    public bool Loop;

    [Tooltip("Win: the side that wins. Lose: the side that loses. Spawn Unit: whose units. Give Units, Give Building: the new owner. Give Money: who gets it. A player's id, or Any (-1), Human (-2: the first side a person plays), AI (-3), Neutral (-4: nobody; buildings only).")]
    [SideChoice(true)] public long Side = TriggerSide.Human;

    [Header("Which units (Give Units, Destroy Units, Set Veterancy, Set Stat, Ready Units)")]
    [Tooltip("Unit filter: whose units (a player's id, Any -1, Human -2, AI -3).")]
    [SideChoice(false)] public long UnitSide = TriggerSide.Any;
    [Tooltip("Spawn Unit: the unit prefab to make (by name: Grunt, Tank ...; a side with a faction gets its version). Unit filter: only units of this kind (empty: any kind; a faction's version counts as its base unit).")]
    [ResourceName("Units", typeof(Unit), ResourceKind.Unit)] public string UnitKind = "";
    [Tooltip("Spawn Unit: the name the new units go by (their personal name), so later triggers can pick them out. Unit filter: only units of this name (empty: any; {unit}: the unit the trigger fired about: who entered, was selected, was hit ...).")]
    [UnitName] public string UnitTag = "";
    [Tooltip("Unit and building filters: only those within Radius of the tile (off: anywhere on the board).")]
    public bool InArea;

    [Header("Which buildings (Give Building, Destroy Building, Repair Building)")]
    [Tooltip("Building filter: whose buildings (a player's id, Any -1, Human -2, AI -3, Neutral -4).")]
    [SideChoice(true)] public long BuildingSide = TriggerSide.Any;
    [Tooltip("Building filter: only buildings of this kind (the building prefab's name: City, HQ, ...; empty: any). With In Area and Radius 0: the building on the tile.")]
    [ResourceName("Buildings", typeof(Building), ResourceKind.Building)] public string BuildingKind = "";

    [Header("Order Units: what to attack")]
    [Tooltip("Order Units: the unit to go for and attack ({unit}: the unit the trigger fired about). Empty: the nearest unit of Target Side.")]
    [UnitName] public string Target = "";
    [Tooltip("Order Units: with no Target unit (or the one named gone), the nearest unit of this side is attacked (Any side: no target; they head for the tile). Value above 0: the nearest of them standing in at least Value terrain cover, if there is one.")]
    [SideChoice(false)] public long TargetSide = TriggerSide.Any;

    [Tooltip("Order Units, with no Target unit: go for the strongest unit of Target Side it can reach and attack this turn (a fresh squad, not the nearest; ties: one in Value cover or more, then the nearest). None in reach: as without.")]
    public bool TargetFresh;
    [Tooltip("Order Units, with no Target unit: go for the nearest unit of Target Side standing on less than Value cover (a squad left in the open). None: as without.")]
    public bool TargetExposed;
    [Tooltip("Order Units, with no Target unit: go for the unit of Target Side standing on the tile (\"attack whoever holds the city\"); none there: head for the tile.")]
    public bool TargetOnTile;
    /// <summary>Order Units with a target: attack it from the tile (TileX, TileY) if it can get there and fire from it (a scripted ambush from that exact spot); else as usual.</summary>
    public bool FromTile;
    /// <summary>Order Units: a target of this kind if one is in reach this turn, before the one it would pick (1.2: the tank goes for a grunt, not the supplies). Empty: any.</summary>
    public string TargetKind = "";
    /// <summary>Order Units with Target Side: each attacks from where it stands (the nearest of Target Side it can hit from there), without moving; one with nobody in reach holds (has used its turn). A unit in the middle of a formation fires at no one.</summary>
    public bool InPlace;
    /// <summary>Order Units: the whole way, however far, this turn (no movement or fuel limit: the script says where it goes); not only as far as it could go.</summary>
    public bool Force;
    /// <summary>Destroy Units: they leave the board (fled, gone home): no death, nobody's kill, nobody's loss.</summary>
    public bool Withdraw;
    /// <summary>Set AI Objective: the building on the tile is worth an HQ to that side's AI (a mission's win condition).</summary>
    public bool AsHQ;
    /// <summary>AI No-Go Zone: it does not fire into the zone either (off: it may shoot into it, only not go in).</summary>
    public bool NoFire;
    /// <summary>AI No-Go / Avoid Zone: the zone is everything farther than Radius from the tile, so the side keeps inside the circle ("Jori doesn't leave his starting area").</summary>
    public bool Outside;
    /// <summary>Wait: also until nothing on the board is moving or fighting (a scripted move or attack has played out), at most 8 seconds.</summary>
    public bool UntilStill;
    [Tooltip("Spawn Unit: how many to make (each on the nearest free tile it can stand on).")]
    public int Count = 1;
    [Tooltip("Spawn Unit: their strength (1 to 6). Mark Reach: the least terrain cover marked. Order Units: the least cover the target stands in (0: any). Set Veterancy, Set Stat, Give Money: the value (or what is added, Mode Add). Ready Units: 1 may act, 0 has used its turn.")]
    public int Value = 6;
    [Tooltip("Spawn Unit: their veterancy (0 to 3).")]
    public int Veterancy;
    [Tooltip("Spawn Unit: on the nearest free tile to the tile that no enemy of theirs can see (within 8 steps; in sight if there is none): they arrive out of the fog.")]
    public bool OutOfSight;
    [Tooltip("Spawn Unit: they may act at once (off: they have used this turn, as a unit just bought).")]
    public bool ReadyToAct = true;
    [Tooltip("Set Veterancy, Set Stat, Give Money: set to Value, or add Value.")]
    public ValueMode Mode = ValueMode.Set;
    [Tooltip("Set Stat: which value (Health is strength, 0 to 6; 0 destroys the unit).")]
    public UnitStat Stat = UnitStat.Health;

    [Tooltip("Enable Trigger, Disable Trigger, Reset Trigger: the trigger, by name (empty: this one). Fire Random: the trigger whose parts it picks from.")]
    [TriggerName] public string Trigger = "";
    [Tooltip("Play Sound: the sound in Resources/Dialogue, by name.")]
    [ResourceName("Dialogue", typeof(AudioClip))] public string Sound = "";
}

/// <summary>Draws a string field as a choice of this scenario's trigger names (Editor/ScenarioTriggerDrawers).</summary>
public class TriggerNameAttribute : PropertyAttribute { }

/// <summary>What a ResourceName field takes: an asset of its type, or a unit, building or marker prefab (units and buildings: from the board too).</summary>
public enum ResourceKind { Any, Unit, Building, Marker }

/// <summary>
/// Draws a text field as an object field (Editor/ScenarioTriggerDrawers): drag an asset in (a clip, a character, a
/// marker, a unit or building prefab, or a unit or building on the board), and its key is kept as text, which the
/// scenario file can hold (ScenarioAssets.KeyOf). The asset must be in a Resources folder for the game to load it:
/// the inspector offers to move it there.
/// </summary>
public class ResourceNameAttribute : PropertyAttribute {
    public readonly string folder;
    public readonly Type type;
    public readonly ResourceKind kind;
    public ResourceNameAttribute(string folder, Type type, ResourceKind kind = ResourceKind.Any) { this.folder = folder; this.type = type; this.kind = kind; }
}

/// <summary>A marker's name: typed where a Show Marker names it, chosen from those names where a Hide Marker removes one.</summary>
public class MarkerNameAttribute : PropertyAttribute { }

/// <summary>A tile field (x; its y is the next field): drawn with a slot to drag a tile of the board onto, and the last tile clicked.</summary>
public class TileFieldAttribute : PropertyAttribute { }

/// <summary>A unit's name field (a unit filter): drawn with a slot to drag a unit of the board onto (the name is given to that unit if it has none of its own), and a choice of the names in use.</summary>
public class UnitNameAttribute : PropertyAttribute { }

/// <summary>Draws a side field (a player's id, or Any / Human / AI / Neutral) as a choice of the scenario's sides (Editor/ScenarioTriggerDrawers).</summary>
public class SideChoiceAttribute : PropertyAttribute {
    public readonly bool neutral;
    public SideChoiceAttribute(bool neutral) { this.neutral = neutral; }
}

/// <summary>
/// When this happens, do these things: one condition (combine several with All Of / Any Of / None Of, naming other
/// triggers), timing, and an ordered list of actions. Every parameter is a plain field: each condition uses some (see
/// the tooltips; the inspector shows only those).
/// </summary>
[Serializable]
public class ScenarioTrigger {
    [Tooltip("How other triggers name this one (After Trigger, All Of / Any Of / None Of, Enable / Disable / Reset Trigger). Keep it unique.")]
    public string Name = "Trigger";
    [Tooltip("Off: it never fires (until an Enable Trigger action switches it on), but other triggers can still use its condition as a part.")]
    public bool Enabled = true;
    public TriggerCondition Condition = TriggerCondition.LevelStart;

    [Tooltip("All Of, Any Of, None Of: the triggers whose conditions are combined, by name (a trigger switched off works as a named condition).")]
    [TriggerName] public List<string> Parts = new List<string>();
    [Tooltip("After Trigger: the trigger that must have fired, by name.")]
    [TriggerName] public string AfterTrigger = "";

    [Tooltip("Unit conditions: whose units. Building Captured: who took it. Building Owned: who holds it. Money At Least / At Most: whose. Turn Over, Turn Started, Day Reached: whose turn. A player's id, or Any (-1), Human (-2: any side a person plays), AI (-3), Neutral (-4: nobody; Building Owned only).")]
    [SideChoice(true)] public long Side = TriggerSide.Any;
    [Tooltip("Unit conditions: only units of this kind (the unit prefab's name: Grunt, Tank ...; a faction's version counts as its base unit). Empty: any kind.")]
    [ResourceName("Units", typeof(Unit), ResourceKind.Unit)] public string UnitKind = "";
    [Tooltip("Unit Spotted: who spots the unit (the player, by default). Fired From Fog: the side fired on. Only Seen: whose sight.")]
    [SideChoice(false)] public long SeenBy = TriggerSide.Human;
    /// <summary>Units At Most / At Least: only units the Seen By side sees now ("none of them in sight"). Unit Killed, Unit Attacked: only what the Seen By side saw happen (the unit's or the shooter's tile in its sight).</summary>
    public bool OnlySeen;
    /// <summary>Units At Most / At Least: only units that can attack (no supply units, trucks, empty transports' kind).</summary>
    public bool ArmedOnly;
    /// <summary>Unit Damaged: only a hit that took at least this much strength at once (0: any loss). "We're taking too many losses" for a 2-pip hit, not a scratch.</summary>
    public int LostAtLeast;
    /// <summary>Count only units still able to act this turn (not spent): "a unit of ours can still move".</summary>
    public bool ReadyOnly;
    /// <summary>Unit Moved: only units on the ground, not aircraft (jets, helicopters, missiles): "a plane over the oil doesn't pump it".</summary>
    public bool GroundOnly;
    /// <summary>Unit Attacked: only shots at a unit that none of the attacker's side's units had in sight before the shot ("his rockets hit something his men could not see").</summary>
    public bool Unseen;
    /// <summary>Unit Killed: only units killed by a unit of this kind (empty: by any). "Their rockets killed one of ours."</summary>
    [ResourceName("Units", typeof(Unit), ResourceKind.Unit)] public string KillerKind = "";
    /// <summary>Unit Killed: only units killed in a fight by a unit of this side (Any: by anyone, or anything).</summary>
    [SideChoice(false)] public long KilledBy = TriggerSide.Any;
    [Tooltip("Unit conditions: only units of this name (their personal name: a Spawn Unit action can give one). Empty: any.")]
    [UnitName] public string UnitTag = "";
    [Tooltip("Building conditions: only buildings of this kind (the building prefab's name: City, HQ, ...). Empty: any. With In Area and Radius 0: the building on the tile.")]
    [ResourceName("Buildings", typeof(Building), ResourceKind.Building)] public string BuildingKind = "";

    [Tooltip("Unit and building conditions: only within Radius of the tile (off: anywhere). Unit Enters and Units In Area always use the area.")]
    public bool InArea;
    /// <summary>With In Area: only units (or events) outside the area, not within it ("the truck drove anywhere but the marked tile").</summary>
    public bool OutsideArea;
    [Tooltip("Unit conditions: only units on these terrains (names, comma-separated: \"Hills\", \"Pine, Forest, Hills\"), where the event happened (Unit Moved: where it moved to). Empty: any.")]
    public string OnTerrain = "";
    [Tooltip("Unit conditions: only units on ground with less cover than this, where the event happened (2: out in the open: grass, road, sand). 0: any.")]
    public int CoverBelow;
    [Tooltip("Unit Enters, Units In Area, and any condition with In Area: the centre tile, x (cube coordinates, as the HUD and the scenario file give them).")]
    [TileField] public int TileX;
    [Tooltip("Unit Enters, Units In Area, and any condition with In Area: the centre tile, y (z is -x-y).")]
    public int TileY;
    [Tooltip("Unit Enters, Units In Area, and any condition with In Area: tiles within this many steps of the centre (0: the tile only).")]
    public int Radius;

    [Tooltip("How many (at least 1): Unit Enters, Unit Killed, Unit Built, Unit Damaged, Unit Healed, Building Captured, Building Destroyed (times it happened); Turn Started, Turn Over (that side's turn number: 3 is its third turn); Units In Area, Unit Starving, Out Of Ammo, Out Of Fuel, Low On Fuel, Cut Off, Building Owned (at least this many now).")]
    public int Count = 1;
    [Tooltip("Day Reached: the day as the screen shows it (from 1). Money At Least / At Most: gold. Unit Damaged: strength left, at most (0: destroyed). Unit Healed: strength reached, at least. Low On Fuel: percent of a full tank, at most. Units At Most: how many units, at most (0: none left). Units At Least: how many units, at least.")]
    public int Value;

    [Header("Timing")]
    [Tooltip("Turns (of the side in Turns Of) the condition must hold, without a break, before it fires: 'hold the bridge for 2 turns'. It fires as the last of those turns starts. If the condition breaks, the count starts over. 0: at once.")]
    public int Delay;
    [Tooltip("Delay, Repeat Every: whose turns are counted (Any side: every turn, whoever's it is).")]
    [SideChoice(false)] public long TurnsOf = TriggerSide.Human;
    [Tooltip("Off: the trigger fires once, ever. On: it fires again each time its condition is met anew (a counted condition starts counting from 0 after each firing, so 'Unit Killed, Repeat' fires on every kill).")]
    public bool Repeat;
    [Tooltip("Repeat: at most once in this many turns (of the side in Turns Of). 0: no limit.")]
    public int RepeatEvery;
    [Tooltip("Fire only once the board is still: no unit walking, shooting, retreating or boarding (so 'we took damage' comes after the shot has landed). Only for conditions about what happens on the board (attacks, kills, captures, arrivals, sightings): one about clicks or the clock (selected, proposed, a turn, a day, another trigger) always fires at once. Off: at once, mid-animation.")]
    public bool WaitForAnimations = true;

    [Header("Actions (in order)")]
    public List<TriggerAction> Actions = new List<TriggerAction>();

    // ---- Progress in a game (saved in a game, not part of the scenario as authored) ----
    [HideInInspector, ScenarioState] public int TimesFired;
    [HideInInspector, ScenarioState] public int Events;
    /// <summary>The turn count (TurnsOf's) when the condition began to hold without a break; -1: it does not hold.</summary>
    [HideInInspector, ScenarioState] public int ConditionMetTurn = -1;
    /// <summary>The turn count (TurnsOf's) when it last fired.</summary>
    [HideInInspector, ScenarioState] public int LastFiredTurn;
    /// <summary>The unit the last event counted for this trigger was about (who entered, was selected, was hit ...): what "{unit}" names in its actions. Not saved.</summary>
    [NonSerialized] public Unit Subject;
    /// <summary>Where the subject stood when its last event was counted (the camera on a unit that has died since).</summary>
    [NonSerialized] public HexTile SubjectAt;
    /// <summary>Unit Cut Off: the last reading on the real board (kept while a move's preview shows a what-if).</summary>
    [NonSerialized] public bool CutOffMet;
    /// <summary>Turn Losses, during a turn of its Killed By side: the matching units in supply when it began, and those it destroyed so far.</summary>
    [NonSerialized] internal HashSet<Unit> TurnSupplied;   // (not public: kept out of the saved script)
    [NonSerialized] internal int TurnKills;
}

/// <summary>A marker shown on the board by a Show Marker action (kept in a save).</summary>
[Serializable]
public class ShownMarker {
    public string Id = "";
    /// <summary>The unit it follows (its name); empty: it stays on its tile.</summary>
    public string Unit = "";
    /// <summary>Hidden while the unit it follows is out of the player's sight.</summary>
    public bool HideInFog;
    /// <summary>Hidden for now: the unit it follows is out of the player's sight (not saved).</summary>
    internal bool hidden;
    public string Marker = "";
    public string Text = "";
    public int TileX, TileY;
}

/// <summary>A trigger's actions still being carried out: waiting on its dialogue, or on a Wait (kept in a save).</summary>
[Serializable]
public class RunningActions {
    public int Trigger;
    public int Next;
    /// <summary>The dialogue line (ScenarioDialogue serial) that must be closed first; 0: none.</summary>
    public int WaitLine;
    /// <summary>The level clock at which a Wait ends; 0: none.</summary>
    public float WaitUntil;
    /// <summary>A Wait Until Still: the level clock it gives up at (0: none).</summary>
    public float WaitStill;
    /// <summary>The unit the trigger fired about ("{unit}" in its actions: ScenarioTrigger.Subject when it fired). Not saved.</summary>
    [NonSerialized] public Unit Subject;
    /// <summary>Where it stood (the camera on "{unit}" once it has died). Not saved.</summary>
    [NonSerialized] public HexTile SubjectAt;
    /// <summary>Order Units, one unit at a time: those still to be ordered (null: the action has not begun). Not saved.</summary>
    [NonSerialized] internal List<Unit> OrderLeft;
}

/// <summary>How many turns a side has begun in this game (Delay and Repeat Every count them; kept in a save).</summary>
[Serializable]
public class SideTurns { public long Id; public int Count; }

/// <summary>Everything a scenario's script is, as the scenario file keeps it ("script").</summary>
[Serializable]
public class ScenarioScriptData {
    [ScenarioState] public List<SideTurns> TurnStarts = new List<SideTurns>();
    public int Version = 1;
    public List<ScenarioTrigger> Triggers = new List<ScenarioTrigger>();
    [ScenarioState] public bool Started;
    [ScenarioState] public float Clock;
    [ScenarioState] public List<ShownMarker> Markers = new List<ShownMarker>();
    [ScenarioState] public List<RunningActions> Running = new List<RunningActions>();
    [ScenarioState] public List<DialogueLine> PendingLines = new List<DialogueLine>();
    [ScenarioState] public List<StarBonus> Bonuses = new List<StarBonus>();
    [ScenarioState] public List<ShownReveal> Reveals = new List<ShownReveal>();
    [ScenarioState] public List<ShownReveal> Protected = new List<ShownReveal>();
    [ScenarioState] public List<AIGoalData> AIGoals = new List<AIGoalData>();
    [ScenarioState] public List<AIGuideData> AIGuides = new List<AIGuideData>();
}

/// <summary>A mission's guidance for a side's AI (AI No-Go Zone, AI Avoid Zone, AI Ignore, AI Commit, AI Bias): the action as it was done, kept in a save.</summary>
[Serializable]
public class AIGuideData {
    public TriggerAction Action = new TriggerAction();
    /// <summary>AI Commit: achieved (taken, destroyed, or reached and held): it no longer binds its units.</summary>
    public bool Done;
}

/// <summary>A side's AI objective from Set AI Objective (kept in a save).</summary>
[Serializable]
public class AIGoalData { public long Side; public int TileX, TileY; public int Value = 6; public bool On = true; public bool AsHQ; }

/// <summary>Stars a Bonus Stars action gave or took (kept in a save).</summary>
[Serializable]
public class StarBonus { public int Value; public string Text = ""; }

/// <summary>Ground a Reveal Area action shows a side until it is hidden (kept in a save).</summary>
[Serializable]
public class ShownReveal { public string Id = ""; public long Side; public int TileX, TileY, Radius; }
