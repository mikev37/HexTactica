using System;
using System.Collections.Generic;
using Defective.JSON;
using UnityEngine;
using HexTactica.AI;

/// <summary>
/// A scenario's script: its triggers (when this happens, do these things), run while the game is played. One per game
/// scene (made when the scene opens). Its triggers are part of the scenario file ("script"): loading a scenario or a
/// save replaces them, and saving writes them (a save with their progress). Edit them in the inspector: open the
/// scenario in the map editor, select "Scenario Script" in the Hierarchy, and save the scenario as usual.
///
/// How it runs (every frame of play, after the pre-game screen, never while a menu is open):
/// <list type="bullet">
/// <item>Facts that happen and are gone (a unit killed, a building taken, a turn over, a unit damaged) are counted, as
///   they happen, on every trigger that asks about them (its Events), including triggers switched off (parts).</item>
/// <item>Then every trigger switched on is evaluated in order: by default it fires once; Delay is how many turns (of
///   TurnsOf) its condition must hold without a break; Repeat fires it again each time it is met anew, at most once in
///   RepeatEvery turns.</item>
/// <item>A trigger that fires runs its actions in order. A Dialogue action's lines are queued (ScenarioDialogue) and
///   the next action waits until they are closed; a Wait action waits that long. Win or Lose ends the game, and
///   evaluation stops for the frame.</item>
/// </list>
/// Everything it reads of the game and does to it goes through ScenarioGame.
/// </summary>
public class ScenarioScript : MonoBehaviour {

    [Tooltip("The scenario's triggers, evaluated in this order.")]
    public List<ScenarioTrigger> triggers = new List<ScenarioTrigger>();

    [Header("The scenario's words")]
    [Tooltip("What the scenario is about: shown when it is picked in the menus (saved in the file as \"description\").")]
    [TextArea(2, 6)] public string description = "";
    [Tooltip("Shown on the post-game screen, above the game's findings, when the player wins.")]
    [TextArea(2, 6)] public string winText = "";
    [Tooltip("Shown on the post-game screen, above the game's findings, when the player loses.")]
    [TextArea(2, 6)] public string lossText = "";

    [HideInInspector, Tooltip("The scenario file these triggers were loaded from (for the log).")]
    public string scenarioPath = "";

    /// <summary>A side of the scenario, for the inspector's side choices (from the file's players, or the game's).</summary>
    [Serializable] public class KnownSide { public long id; public string name; }
    [HideInInspector] public List<KnownSide> sides = new List<KnownSide>();

    // ---- progress in a game (saved in a game: ScenarioScriptData) ----
    [HideInInspector] public bool started;
    [HideInInspector] public float clock;
    [HideInInspector] public List<ShownMarker> markers = new List<ShownMarker>();
    [HideInInspector] public List<RunningActions> running = new List<RunningActions>();

    public static ScenarioScript Instance { get; private set; }

    /// <summary>The scene's script, made if there is none yet.</summary>
    public static ScenarioScript Current {
        get {
            if (Instance == null) {
                ScenarioScript found = FindAnyObjectByType<ScenarioScript>();
                if (found != null) found.Register();
                else new GameObject("Scenario Script").AddComponent<ScenarioScript>().Register();
            }
            return Instance;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook() { GameScene.WhenLoaded(() => { ScenarioScript s = Current; }); }

    bool registered;

    void Awake() { Register(); }

    void Register() {
        if (Instance != null && Instance != this) return;
        Instance = this;
        ScenarioDialogue.MoreComing = () => Instance != null && Instance.MoreLinesComing();
        if (registered) return;
        registered = true;
        Unit.Died += OnDied;
        Building.OwnerChanged += OnOwnerChanged;
        Building.BuildingDestroyed += OnBuildingDestroyed;
        BuildingController.Produced += OnProduced;
        GameController.TurnEnding += OnTurnEnding;
        GameController.TurnStarted += OnTurnStarted;
        GameController.EndTurnAsked += OnEndTurnAsked;
        GameController.NextUnitAsked += OnNextUnitAsked;
        HexTile.UnitSelected += OnUnitSelected;
        HexTile.BuildingOpened += OnBuildingOpened;
        HexTile.MoveProposed += OnMoveProposed;
        HexTile.EnemyInspected += OnEnemyInspected;
        HexTile.AttackProposed += OnAttackProposed;
        Unit.Attacked += OnAttacked;
        Transporting.Boarded += OnBoarded;
        Transporting.Unloaded += OnUnloaded;
        TransportMenu.CargoPicked += OnCargoPicked;
        Strikes.Fired += OnStrikeFired;
        Strikes.Landed += OnStrikeLanded;
    }

    void OnDestroy() {
        if (registered) {
            Unit.Died -= OnDied;
            Building.OwnerChanged -= OnOwnerChanged;
            Building.BuildingDestroyed -= OnBuildingDestroyed;
            BuildingController.Produced -= OnProduced;
            GameController.TurnEnding -= OnTurnEnding;
            GameController.EndTurnAsked -= OnEndTurnAsked;
            GameController.NextUnitAsked -= OnNextUnitAsked;
            GameController.TurnStarted -= OnTurnStarted;
            HexTile.UnitSelected -= OnUnitSelected;
            HexTile.BuildingOpened -= OnBuildingOpened;
            HexTile.MoveProposed -= OnMoveProposed;
            HexTile.EnemyInspected -= OnEnemyInspected;
            HexTile.AttackProposed -= OnAttackProposed;
            Unit.Attacked -= OnAttacked;
            Transporting.Boarded -= OnBoarded;
            Transporting.Unloaded -= OnUnloaded;
            TransportMenu.CargoPicked -= OnCargoPicked;
            Strikes.Fired -= OnStrikeFired;
            Strikes.Landed -= OnStrikeLanded;
            registered = false;
        }
        if (Instance == this) Instance = null;
    }

    // ------------------------------------------------------------------ every frame

    void Update() {
        GameController gc = GameController.gc;
        if (gc == null || gc.headless) return;   // the headless harness calls Tick itself
        Tick(Time.unscaledDeltaTime);
    }

    /// <summary>The script plays: a game is on, no menu is open over it (the pre-game screen, the map editor, the in-game menu), and it is not a replay.</summary>
    public static bool Playing {
        get {
            GameController gc = GameController.gc;
            return gc != null && !GameController.MenuHeld && !HexTactica.Harness.Replay.Active;
        }
    }

    /// <summary>One frame of play: <paramref name="dt"/> seconds more on the level clock, what happened since, the actions under way, then every trigger.</summary>
    public void Tick(float dt) {
        if (!Playing) return;
        GameController gc = GameController.gc;
        if (!started) {
            started = true; clock = 0f;
            // The game opens in the first side's turn without a turn start: it is counted here, so turn numbers
            // (Turn Started, Delay) count that first turn too.
            if (gc.activePlayer != null) OnTurnStarted(gc.activePlayer);
        }
        else clock += Mathf.Max(0f, dt);
        ReapplyReveals();
        if (aiGoals.Count > 0) ApplyAIGoals();   // (an AI given to a side after it was set, a load: it gets it too)
        if (guidesDirty) ApplyAIGuides();
        if (!snapshotTaken) Snapshot(); else Observe();
        FollowMarkers();
        RunActions();
        if (gc.gameOver) return;
        // The triggers are looked at again only when something has happened: a unit moved, was hit, appeared, died,
        // came into sight; an event was counted (a click, a capture, a strike); an action ran; the turn or the day,
        // money, a building's owner or a trigger's switch changed. Or while one waits for the board to be still.
        // Otherwise nothing a condition reads can have changed: the game is turn based, the frames between are idle.
        int sig = StateSignature();
        if (changed || waitingOnBoard || sig != stateSignature) { changed = false; stateSignature = sig; Evaluate(); }
    }

    // Something a condition reads has changed since the triggers were last looked at (see Tick).
    bool changed = true;
    int stateSignature;

    /// <summary>Whose turn, the day, each side's money, each building's owner, each trigger's switch and its count: changed by a move of play or a script's action alike (cheap, no allocation).</summary>
    int StateSignature() {
        GameController gc = GameController.gc;
        unchecked {
            int h = gc.activePlayer != null ? (int)gc.activePlayer.id * 31 + 7 : 0;
            h = h * 31 + gc.days;
            h = h * 31 + FogOfWar.Resets;
            if (gc.players != null) for (int i = 0; i < gc.players.Count; i++) if (gc.players[i] != null) h = h * 31 + gc.players[i].money + gc.players[i].team * 7919;
            List<Building> bs = Building.all;
            if (bs != null) for (int i = 0; i < bs.Count; i++) if (bs[i] != null) h = h * 31 + (bs[i].RealOwner != null ? (int)bs[i].RealOwner.id + 1 : 0) + bs[i].damage * 1009;
            h = h * 31 + (bs != null ? bs.Count : 0);
            for (int i = 0; i < triggers.Count; i++) { ScenarioTrigger x = triggers[i]; if (x != null) h = h * 31 + (x.Enabled ? 1 : 2) + x.Events * 3 + x.TimesFired * 5; }
            return h;
        }
    }

    // A trigger's condition is met and it waits for the board to be still before it fires (Wait For Animations).
    bool waitingOnBoard;

    /// <summary>
    /// The script has the floor: a trigger is about to fire once what is playing ends, or a trigger's actions are under way
    /// (a camera move, a wait, a line). An AI starts nothing new meanwhile, so a scene set off by its last action (a
    /// unit dying: the camera on it, its line) plays before its next one, not after the whole turn.
    /// </summary>
    public static bool HoldsPlay {
        get {
            ScenarioScript s = Instance;
            return s != null && Playing && (s.waitingOnBoard || s.running.Count > 0);
        }
    }

    /// <summary>The level clock: seconds of play since the scenario started (not while a menu is open).</summary>
    public float Clock { get { return clock; } }

    // The board has been animating since (level clock); -1: it is still.
    float busySince = -1f;
    bool busy;
    int busySignature;

    /// <summary>Which units are animating, and what each is doing (its reason's first word): changes as an exchange goes on.</summary>
    static int AnimatingSignature() {
        int h = Strikes.Showing ? 17 : 0;
        if (UnitController.uc == null) return h;
        foreach (Unit u in UnitController.uc.units) {
            if (u == null) continue;
            string r = u.AnimatingReason;
            if (r == null) continue;
            int sp = r.IndexOf(' ');
            h = h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(u) * 7 + (sp < 0 ? r : r.Substring(0, sp)).GetHashCode();
        }
        return h;
    }

    void Evaluate() {
        GameController gc = GameController.gc;
        // Still animating? (Never for more than a few seconds: an animation that never ends must not hold the script.)
        // (Headless, nothing plays: a unit's animation flags are never cleared, so they are not waited for.)
        // The cap counts from the last change in what is playing (a walk, then the shots, then a retreat is one long
        // exchange, not a stuck animation): only the same thing playing for 6 s is given up on.
        if (!gc.headless && Unit.AnyAnimating()) {
            int now = AnimatingSignature();
            if (busySince < 0f || now != busySignature) { busySince = clock; busySignature = now; }
            busy = clock - busySince < 6f;
        }
        else { busySince = -1f; busy = false; }
        waitingOnBoard = false;
        for (int i = 0; i < triggers.Count; i++) {
            ScenarioTrigger t = triggers[i];
            if (t == null || !t.Enabled) continue;
            if (!t.Repeat && t.TimesFired > 0) continue;                                          // once by default
            int turns = TurnsOf(t.TurnsOf);
            if (t.Repeat && t.TimesFired > 0 && turns - t.LastFiredTurn < t.RepeatEvery) continue;
            if (!IsMet(t, 0)) { t.ConditionMetTurn = -1; continue; }                               // Delay counts unbroken holding
            if (t.ConditionMetTurn < 0) t.ConditionMetTurn = turns;
            if (turns - t.ConditionMetTurn < t.Delay) continue;
            if (busy && WaitsForBoard(t, 0)) { waitingOnBoard = true; continue; }                  // after the shot lands, the retreat ends ...
            Fire(i);
            if (gc.gameOver) return;                                                              // a Win / Lose ends evaluation
        }
    }

    /// <summary>
    /// Does <paramref name="t"/> wait for the board to be still before it fires? Only when Wait For Animations is on and
    /// its condition is about what play does on the board (a shot, a death, a capture, a unit arriving or seen): the
    /// line should come once that has played out. A condition about the player's clicks or the clock (selected,
    /// proposed, inspected, a turn, a day, another trigger) fires at once, whatever else is walking.
    /// </summary>
    public bool WaitsForBoard(ScenarioTrigger t, int depth = 0) {
        if (t == null || !t.WaitForAnimations || depth > MaxDepth) return false;
        switch (t.Condition) {
            case TriggerCondition.LevelStart:
            case TriggerCondition.DayReached:
            case TriggerCondition.TurnStarted:
            case TriggerCondition.TurnOver:
            case TriggerCondition.MoneyAtLeast:
            case TriggerCondition.MoneyAtMost:
            case TriggerCondition.UnitBuilt:
            case TriggerCondition.AfterTrigger:
            case TriggerCondition.UnitSelected:
            case TriggerCondition.BuildingSelected:
            case TriggerCondition.MoveProposed:
            case TriggerCondition.AttackProposed:
            case TriggerCondition.UnloadProposed:
            case TriggerCondition.EnemyInspected:
            case TriggerCondition.StrikeLaunched:
            case TriggerCondition.Briefing:
            case TriggerCondition.EndTurnAsked:
            case TriggerCondition.NextUnitAsked:
                return false;
            case TriggerCondition.AllOf:
            case TriggerCondition.AnyOf:
            case TriggerCondition.NoneOf:
                if (t.Parts != null) foreach (string name in t.Parts) if (WaitsForBoard(Find(name), depth + 1)) return true;
                return false;
            default:
                return true;
        }
    }

    // ------------------------------------------------------------------ conditions

    /// <summary>Only Seen and Armed Only together (null: every unit).</summary>
    static Func<Unit, bool> CountFilter(ScenarioTrigger t) {
        Func<Unit, bool> seen = SeenFilter(t);
        if (!t.ArmedOnly) return seen;
        return u => (seen == null || seen(u)) && u.AttackRange > 0 && u.Firepower > 0;
    }

    /// <summary>Only Seen: units the Seen By side has in sight now; else every unit (null).</summary>
    static Func<Unit, bool> SeenFilter(ScenarioTrigger t) {
        if (!t.OnlySeen) return null;
        long by = t.SeenBy;
        return u => {
            foreach (Player p in ScenarioGame.Players)
                if (p != null && !p.eliminated && ScenarioGame.SideIs(p, by) && (Player.Friendly(p, u.owner) || FogOfWar.Sees(p, u))) return true;
            return false;
        };
    }

    /// <summary>
    /// Only Seen, on Unit Killed and Unit Attacked: the Seen By side saw it happen, the unit's tile (<paramref name="at"/>)
    /// or the shooter's (<paramref name="from"/>) in its sight, or the unit its own or an ally's ("a fight in the player's
    /// sight", not one across the map in the fog). Off: always.
    /// </summary>
    static bool Witnessed(ScenarioTrigger t, Unit u, HexTile at, HexTile from) {
        if (!t.OnlySeen) return true;
        foreach (Player p in ScenarioGame.Players)
            if (p != null && !p.eliminated && ScenarioGame.SideIs(p, t.SeenBy)
                && (Player.Friendly(p, u.owner) || FogOfWar.TileVisible(p, at) || (from != null && FogOfWar.TileVisible(p, from)))) return true;
        return false;
    }

    // Supply Contact: worked out once per change of sight and turn (it solves the network), per side asked.
    readonly Dictionary<long, int> contacts = new Dictionary<long, int>();
    int contactsVersion = -1, contactsDay = -1;
    Player contactsTurn;

    int SupplyContacts(long side) {
        GameController gc = GameController.gc;
        if (gc == null) return 0;
        if (contactsVersion != FogOfWar.Version || contactsDay != gc.days || contactsTurn != gc.activePlayer || SupplyNetwork.Previewing) {
            if (SupplyNetwork.Previewing) { int kept; return contacts.TryGetValue(side, out kept) ? kept : 0; }
            contacts.Clear(); contactsVersion = FogOfWar.Version; contactsDay = gc.days; contactsTurn = gc.activePlayer;
        }
        int n;
        if (contacts.TryGetValue(side, out n)) return n;
        n = 0;
        foreach (Player p in ScenarioGame.Players)
            if (p != null && !p.eliminated && ScenarioGame.SideIs(p, side)) n += SupplyNetwork.UnseenContacts(p).Count;
        contacts[side] = n;
        return n;
    }

    const int MaxDepth = 8;

    /// <summary>Is <paramref name="t"/>'s condition met now? (Parts naming each other in a loop are not met, past <see cref="MaxDepth"/>.)</summary>
    public bool IsMet(ScenarioTrigger t, int depth) {
        if (t == null) return false;
        int count = Mathf.Max(1, t.Count);
        UnitFilter uf = UnitFilter.Of(t);
        switch (t.Condition) {
            case TriggerCondition.LevelStart: return started;
            case TriggerCondition.UnitEnters:
            case TriggerCondition.UnitKilled:
            case TriggerCondition.BuildingCaptured:
            case TriggerCondition.BuildingDestroyed:
            case TriggerCondition.UnitBuilt:
            case TriggerCondition.UnitSelected:
            case TriggerCondition.MoveProposed:
            case TriggerCondition.UnloadProposed:
            case TriggerCondition.FiredFromFog:
            case TriggerCondition.AttackRepulsed:
            case TriggerCondition.UnitAttacked:
            case TriggerCondition.EnemyInspected:
            case TriggerCondition.AttackProposed:
            case TriggerCondition.Ambush:
            case TriggerCondition.UnitMoved:
            case TriggerCondition.BuildingSelected:
            case TriggerCondition.UnitSpotted:
            case TriggerCondition.UnitBoarded:
            case TriggerCondition.UnitUnloaded:
            case TriggerCondition.StrikeLaunched:
            case TriggerCondition.StrikeLanded:
            case TriggerCondition.UnitDamaged:
            case TriggerCondition.UnitHealed:
            case TriggerCondition.TurnOver:
            case TriggerCondition.TurnStarted:
            case TriggerCondition.TurnLosses:
            case TriggerCondition.EndTurnAsked:
            case TriggerCondition.NextUnitAsked:
                return t.Events >= count;
            case TriggerCondition.DayReached:
                return ScenarioGame.Day >= t.Value && (t.Side == TriggerSide.Any || (GameController.gc != null && ScenarioGame.SideIs(GameController.gc.activePlayer, t.Side)));
            case TriggerCondition.UnitsInArea: return ScenarioGame.CountUnits(uf) >= count;
            case TriggerCondition.TerrainIs: return ScenarioGame.CountTerrain(t.TileX, t.TileY, t.Radius, t.OnTerrain) >= count;
            case TriggerCondition.MoneyAtLeast:
                foreach (Player p in ScenarioGame.Players) if (ScenarioGame.SideIs(p, t.Side) && !p.eliminated && p.money >= t.Value) return true;
                return false;
            case TriggerCondition.MoneyAtMost:
                foreach (Player p in ScenarioGame.Players) if (ScenarioGame.SideIs(p, t.Side) && !p.eliminated && p.money <= t.Value) return true;
                return false;
            case TriggerCondition.UnitStarving: return ScenarioGame.CountUnits(uf, ScenarioGame.Starving) >= count;
            case TriggerCondition.UnitOutOfAmmo: return ScenarioGame.CountUnits(uf, u => u.OutOfAmmo) >= count;
            case TriggerCondition.UnitOutOfFuel: return ScenarioGame.CountUnits(uf, u => u.OutOfFuel) >= count;
            case TriggerCondition.UnitLowOnFuel: { int pc = t.Value; return ScenarioGame.CountUnits(uf, u => ScenarioGame.LowOnFuel(u, pc)) >= count; }
            case TriggerCondition.UnitTrapped: return ScenarioGame.CountUnits(uf, ScenarioGame.Trapped) >= count;
            case TriggerCondition.UnitCutOff: {
                // A move previewed on the board publishes its what-if supply: the real reading is kept until it is gone.
                if (SupplyNetwork.Previewing) return t.CutOffMet;
                return t.CutOffMet = ScenarioGame.CountUnits(uf, ScenarioGame.CutOff) >= count;
            }
            case TriggerCondition.NearEnemy: { int r = t.Value; return ScenarioGame.CountUnits(uf, u => ScenarioGame.NearEnemy(u, r, t.KilledBy, t.KillerKind)) >= count; }
            case TriggerCondition.UnitsExposed: { int c = t.Value; return ScenarioGame.CountUnits(uf, u => u.RealTile != null && u.RealTile.terrain != null && u.RealTile.terrain.cover < c) >= count; }
            case TriggerCondition.UnitsAtMost: return ScenarioGame.CountUnits(uf, CountFilter(t)) <= t.Value;
            case TriggerCondition.UnitsAtLeast: return ScenarioGame.CountUnits(uf, CountFilter(t)) >= t.Value;
            case TriggerCondition.SupplyContact: return SupplyContacts(t.Side) > 0;
            case TriggerCondition.BuildingDamaged: {
                BuildingFilter bf = BuildingFilter.Of(t);
                int n = 0;
                foreach (Building b in Building.all)
                    if (ScenarioGame.Matches(b, bf, false) && b.health > 0 && b.damage * 100 >= t.Value * b.health) n++;
                return n >= count;
            }
            case TriggerCondition.Briefing: return false;   // shown under the briefing (Brief), never in play
            case TriggerCondition.UnitSpent: return ScenarioGame.CountUnits(uf, u => !u.active) >= count;
            case TriggerCondition.BuildingOwned: {
                BuildingFilter bf = BuildingFilter.Of(t);
                int n = 0;
                foreach (Building b in Building.all) if (ScenarioGame.Matches(b, bf, false) && !b.Destroyed && ScenarioGame.SideIs(b.RealOwner, t.Side)) n++;
                return n >= count;
            }
            case TriggerCondition.AfterTrigger: {
                ScenarioTrigger other = Find(t.AfterTrigger);
                if (other == null) { Warn(t, "After Trigger names '" + t.AfterTrigger + "', which this scenario does not have: it is never met."); return false; }
                return other.TimesFired > 0;
            }
            case TriggerCondition.AllOf:
            case TriggerCondition.AnyOf:
            case TriggerCondition.NoneOf: {
                if (depth >= MaxDepth) { Warn(t, "its parts name each other in a loop (or nest deeper than " + MaxDepth + "): not met."); return false; }
                if (t.Parts == null || t.Parts.Count == 0) { Warn(t, "it has no parts: never met."); return false; }
                bool any = false, all = true;
                foreach (string name in t.Parts) {
                    ScenarioTrigger part = Find(name);
                    if (part == null) { Warn(t, "its part '" + name + "' is not a trigger of this scenario: counted as not met."); all = false; continue; }
                    if (part == t) { Warn(t, "it names itself as a part: counted as not met."); all = false; continue; }
                    bool met = IsMet(part, depth + 1);
                    any |= met; all &= met;
                }
                return t.Condition == TriggerCondition.AllOf ? all : t.Condition == TriggerCondition.AnyOf ? any : !any;
            }
        }
        return false;
    }

    /// <summary>The trigger named <paramref name="name"/> (the first of that name), or null.</summary>
    public ScenarioTrigger Find(string name) {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (ScenarioTrigger t in triggers) if (t != null && t.Name == name) return t;
        return null;
    }

    readonly HashSet<string> warned = new HashSet<string>();

    /// <summary>Say once (per trigger and message) why a trigger does not do what it looks like it should: a trigger that silently never fires is the worst failure.</summary>
    void Warn(ScenarioTrigger t, string why) {
        string key = (t != null ? t.Name : "") + "|" + why;
        if (!warned.Add(key)) return;
        Debug.LogWarning("Scenario trigger '" + (t != null ? t.Name : "?") + "': " + why);
    }

    // ------------------------------------------------------------------ facts as they happen (latched on each trigger)

    /// <summary>A unit as the last frame saw it; <c>seenBy</c>: which players (by their place in GameController.players) had it in sight.</summary>
    struct Seen { public int strength; public HexTile tile; public int pass; public long seenBy; public bool aboard; public int stats; }

    /// <summary>What else a condition reads of a unit (spent, supplies, fuel, ammo): a change in it is a change on the board.</summary>
    static int Stats(Unit u) { unchecked { return (u.active ? 1 : 0) + u.supplies * 3 + u.fuel * 97 + u.ammo * 7919; } }
    readonly Dictionary<Unit, Seen> seen = new Dictionary<Unit, Seen>();
    readonly List<Unit> gone = new List<Unit>();
    bool snapshotTaken;
    int pass;

    /// <summary>Facts are counted only in play (not while loading, previewing or editing).</summary>
    bool Counting { get { return started && Playing; } }

    void Count(TriggerCondition kind, Func<ScenarioTrigger, bool> matches) { Count(kind, matches, null); }

    /// <summary>One more event of <paramref name="kind"/> for every trigger it matches, about <paramref name="subject"/> (what "{unit}" names in their actions; null: no unit).</summary>
    void Count(TriggerCondition kind, Func<ScenarioTrigger, bool> matches, Unit subject) {
        changed = true;
        for (int i = 0; i < triggers.Count; i++) {
            ScenarioTrigger t = triggers[i];
            if (t != null && t.Condition == kind && matches(t)) { t.Events++; if (subject != null) { t.Subject = subject; t.SubjectAt = subject.RealTile; } }
        }
    }

    /// <summary>
    /// The unit <paramref name="t"/> is about: the subject of its last counted event, or (All Of / Any Of) of the first
    /// of its parts that is met and has one. Null: none, or it has died.
    /// </summary>
    Unit SubjectOf(ScenarioTrigger t, int depth) {
        if (t == null || depth > MaxDepth) return null;
        if (t.Subject != null && t.Subject.RealStrength > 0) return t.Subject;
        // A unit's state (no event to name it): the first matching unit in that state, so {unit} works on these too
        // (owner, 2026-12-01: 2.4's "Steam off" had no destroyer to send away).
        System.Func<Unit, bool> state = t.Condition == TriggerCondition.UnitStarving ? (System.Func<Unit, bool>)ScenarioGame.Starving
            : t.Condition == TriggerCondition.UnitOutOfAmmo ? (u => u.OutOfAmmo)
            : t.Condition == TriggerCondition.UnitOutOfFuel ? (u => u.OutOfFuel)
            : t.Condition == TriggerCondition.UnitCutOff ? (System.Func<Unit, bool>)ScenarioGame.CutOff : null;
        if (state != null)
            foreach (Unit u in ScenarioGame.Units(UnitFilter.Of(t))) if (u != null && u.RealStrength > 0 && state(u)) return u;
        if ((t.Condition == TriggerCondition.AllOf || t.Condition == TriggerCondition.AnyOf) && t.Parts != null)
            foreach (string name in t.Parts) {
                ScenarioTrigger part = Find(name);
                if (part == null || part == t || !IsMet(part, depth + 1)) continue;
                Unit u = SubjectOf(part, depth + 1);
                if (u != null) return u;
            }
        return null;
    }

    /// <summary>The unit trigger <paramref name="name"/> is about now (as {unit} would be), for checks.</summary>
    internal Unit SubjectFor(string name) { return SubjectOf(Find(name), 0); }

    /// <summary>Where the unit <paramref name="t"/> is about stood at its last event (as SubjectOf; a unit that has died since too).</summary>
    HexTile SubjectTileOf(ScenarioTrigger t, int depth) {
        if (t == null || depth > MaxDepth) return null;
        if (t.Subject != null) return t.Subject.RealStrength > 0 && t.Subject.RealTile != null ? t.Subject.RealTile : t.SubjectAt;
        if ((t.Condition == TriggerCondition.AllOf || t.Condition == TriggerCondition.AnyOf) && t.Parts != null)
            foreach (string name in t.Parts) {
                ScenarioTrigger part = Find(name);
                if (part == null || part == t || !IsMet(part, depth + 1)) continue;
                HexTile at = SubjectTileOf(part, depth + 1);
                if (at != null) return at;
            }
        return null;
    }

    /// <summary>What a unit name in an action means: "{unit}" is the unit the trigger fired about (null if none); any other name, that unit.</summary>
    public const string SubjectName = "{unit}";
    static bool IsSubject(string name) { return name != null && name.Trim() == SubjectName; }
    static Unit NamedFor(string name, RunningActions r) { return IsSubject(name) ? (r != null && r.Subject != null && r.Subject.RealStrength > 0 ? r.Subject : null) : ScenarioGame.Named(name); }

    /// <summary>Every unit as it stands, without counting anything: the start of play, or just after a load.</summary>
    void Snapshot() {
        seen.Clear();
        pass++;
        if (UnitController.uc != null && UnitController.uc.units != null)
            foreach (Unit u in UnitController.uc.units) if (u != null) seen[u] = new Seen { strength = u.RealStrength, tile = u.RealTile, pass = pass, seenBy = SeenBy(u, u.RealTile), aboard = u.trasnporter != null, stats = Stats(u) };
        snapshotTaken = true;
    }

    /// <summary>
    /// What changed on the board since the last frame: units that lost or gained strength (Unit Damaged, Unit Healed),
    /// and units that moved or appeared into a trigger's area (Unit Enters). Compared with what was seen, so every way
    /// it can happen counts (a shot, starving, a heal at a city, a move, a ride, a purchase, a spawn).
    /// </summary>
    void Observe() {
        if (UnitController.uc == null || UnitController.uc.units == null) return;
        pass++;
        List<Unit> all = UnitController.uc.units;
        bool spotting = Uses(TriggerCondition.UnitSpotted) || Uses(TriggerCondition.FiredFromFog) || UsesUnseen();
        for (int i = 0; i < all.Count; i++) {
            Unit u = all[i];
            if (u == null) continue;
            int s = u.RealStrength;
            HexTile at = u.RealTile;
            long sight = spotting ? SeenBy(u, at) : 0;
            Seen was;
            int stats = Stats(u);
            if (seen.TryGetValue(u, out was)) {
                if (s != was.strength || at != was.tile || sight != was.seenBy || (u.trasnporter != null) != was.aboard || stats != was.stats) changed = true;
                // Where it was hit: a defender driven back is counted where it stood (an attacker, where it attacked from).
                if (s < was.strength) Damaged(u, s, was.strength - s, at != was.tile && was.tile != null && GameController.gc != null && u.owner != GameController.gc.activePlayer ? was.tile : at);
                else if (s > was.strength) Healed(u, s, at);
                if (at != was.tile && at != null) Entered(u, was.tile, at, !was.aboard && u.trasnporter == null && !ScenarioGame.Lifted.Contains(u));
                if (spotting) Spotted(u, at, sight & ~was.seenBy);
            } else { changed = true; if (at != null) { Entered(u, null, at, false); if (spotting) Spotted(u, at, sight); } }
            seen[u] = new Seen { strength = s, tile = at, pass = pass, seenBy = sight, aboard = u.trasnporter != null, stats = stats };
        }
        ScenarioGame.Lifted.Clear();
        gone.Clear();
        foreach (KeyValuePair<Unit, Seen> kv in seen) if (kv.Value.pass != pass) gone.Add(kv.Key);
        for (int i = 0; i < gone.Count; i++) seen.Remove(gone[i]);
        if (gone.Count > 0) changed = true;
    }

    bool UsesUnseen() { for (int i = 0; i < triggers.Count; i++) if (triggers[i] != null && triggers[i].Condition == TriggerCondition.UnitAttacked && triggers[i].Unseen) return true; return false; }
    bool Uses(TriggerCondition c) { for (int i = 0; i < triggers.Count; i++) if (triggers[i] != null && triggers[i].Condition == c) return true; return false; }

    /// <summary>Which players (bits by their place in GameController.players; not its own side) have <paramref name="u"/> in sight on <paramref name="at"/>.</summary>
    static long SeenBy(Unit u, HexTile at) {
        GameController gc = GameController.gc;
        if (gc == null || gc.players == null || at == null || u.RealStrength <= 0) return 0;
        long bits = 0;
        for (int i = 0; i < gc.players.Count && i < 63; i++) {
            Player p = gc.players[i];
            if (p == null || !Player.Hostile(p, u.owner)) continue;   // spotted by its enemies (allies always see it)
            if (FogOfWar.SeesAt(p, u, at)) bits |= 1L << i;
        }
        return bits;
    }

    /// <summary><paramref name="u"/> has come into sight of the players in <paramref name="newly"/> (Unit Spotted).</summary>
    void Spotted(Unit u, HexTile at, long newly) {
        if (newly == 0) return;
        GameController gc = GameController.gc;
        for (int i = 0; i < gc.players.Count && i < 63; i++) {
            if ((newly & (1L << i)) == 0) continue;
            Player p = gc.players[i];
            Count(TriggerCondition.UnitSpotted, t => ScenarioGame.SideIs(p, t.SeenBy) && ScenarioGame.MatchesAt(u, at, UnitFilter.Of(t)), u);
        }
    }

    void Damaged(Unit u, int strength, int lost, HexTile at) {
        Count(TriggerCondition.UnitDamaged, t => strength <= t.Value && lost >= t.LostAtLeast && ScenarioGame.MatchesAt(u, at, UnitFilter.Of(t)), u);
    }

    void Healed(Unit u, int strength, HexTile at) {
        Count(TriggerCondition.UnitHealed, t => strength >= t.Value && ScenarioGame.MatchesAt(u, at, UnitFilter.Of(t)), u);
    }

    /// <summary><paramref name="self"/>: it moved itself (not getting in or out of a transport, not carried in one: Unit Boarded and Unit Unloaded count those).</summary>
    void Entered(Unit u, HexTile from, HexTile to, bool self) {
        Count(TriggerCondition.UnitEnters, t => {
            UnitFilter f = UnitFilter.Of(t);
            return ScenarioGame.MatchesAt(u, to, f) && (from == null || !ScenarioGame.MatchesAt(u, from, f));
        }, u);
        if (from != null && self) Count(TriggerCondition.UnitMoved, t => ScenarioGame.MatchesAt(u, to, UnitFilter.Of(t)), u);
    }

    void OnDied(Unit u) {
        if (!Counting || u == null) return;
        // Expended by its own attack (a missile launched): gone from the board, not killed.
        if (Unit.Expending) { seen.Remove(u); return; }
        HexTile at = u.RealTile;
        // Value 1: killed in action (by a shot); 2: lost without one (starved, ditched); 0: either.
        int how = Unit.Perishing ? 2 : 1;
        Player by = Unit.KilledBy;
        Unit killer = Unit.KilledByUnit;
        Count(TriggerCondition.UnitKilled, t => (t.Value == 0 || t.Value == how) && (t.KilledBy == TriggerSide.Any || (by != null && ScenarioGame.SideIs(by, t.KilledBy)))
                                               && (string.IsNullOrEmpty(t.KillerKind) || (killer != null && ScenarioGame.IsKind(killer, t.KillerKind)))
                                               && Witnessed(t, u, at, killer != null ? killer.RealTile : null)
                                               && ScenarioGame.MatchesAt(u, at, UnitFilter.Of(t)), u);
        // Dying is being damaged down to nothing (unless the frame already saw it at 0).
        Seen was;
        bool known = seen.TryGetValue(u, out was);
        if (!known || was.strength > 0) Damaged(u, 0, known ? was.strength : 6, at);
        foreach (ScenarioTrigger t in triggers)
            if (t != null && t.Condition == TriggerCondition.TurnLosses && t.TurnSupplied != null && by != null && ScenarioGame.SideIs(by, t.KilledBy)
                && ScenarioGame.MatchesAt(u, at, UnitFilter.Of(t))) { t.TurnKills++; t.TurnSupplied.Remove(u); }
        seen[u] = new Seen { strength = 0, tile = at, pass = pass };
    }

    void OnOwnerChanged(Building b, Player previous) {
        if (!Counting || b == null || b.RealOwner == null) return;   // gone neutral (destroyed, decayed) is not taken
        Count(TriggerCondition.BuildingCaptured, t => ScenarioGame.SideIs(b.RealOwner, t.Side) && ScenarioGame.Matches(b, BuildingFilter.Of(t), false));
    }

    void OnBuildingDestroyed(Building b) {
        if (!Counting || b == null) return;
        Count(TriggerCondition.BuildingDestroyed, t => ScenarioGame.Matches(b, BuildingFilter.Of(t), false));
    }

    void OnProduced(Building b, Unit u) {
        if (!Counting || u == null) return;
        Count(TriggerCondition.UnitBuilt, t => ScenarioGame.MatchesAt(u, u.RealTile, UnitFilter.Of(t)), u);
    }

    void OnUnitSelected(Unit u) {
        if (!Counting || u == null) return;
        Count(TriggerCondition.UnitSelected, t => ScenarioGame.MatchesAt(u, u.RealTile, UnitFilter.Of(t)), u);
    }

    void OnCargoPicked(Unit u) {
        if (!Counting || u == null) return;
        Count(TriggerCondition.UnloadProposed, t => ScenarioGame.MatchesAt(u, u.trasnporter != null ? u.trasnporter.RealTile : u.RealTile, UnitFilter.Of(t)), u);
    }

    void OnMoveProposed(Unit u, HexTile to) {
        if (!Counting || u == null || to == null) return;
        Count(TriggerCondition.MoveProposed, t => ScenarioGame.MatchesAt(u, to, UnitFilter.Of(t)), u);
    }

    void OnEnemyInspected(Unit u) {
        if (!Counting || u == null) return;
        Count(TriggerCondition.EnemyInspected, t => ScenarioGame.MatchesAt(u, u.RealTile, UnitFilter.Of(t)), u);
    }

    void OnAttackProposed(Unit attacker, Unit defender, bool defenderFirst) {
        if (!Counting || attacker == null) return;
        Count(TriggerCondition.AttackProposed, t => (t.Value != 1 || defenderFirst) && ScenarioGame.MatchesAt(attacker, attacker.RealTile, UnitFilter.Of(t)), attacker);
    }

    void OnAttacked(Unit attacker, Unit defender, HexTile from, HexTile fought, CombatOutcome o) {
        if (!Counting || defender == null || BoardView.current != null) return;
        // Fired from the fog: the defender's side did not have the attacker in sight as of the last frame.
        if (attacker != null && defender.owner != null && GameController.gc != null) {
            int i = GameController.gc.players.IndexOf(defender.owner);
            Seen was;
            if (i >= 0 && i < 63 && seen.TryGetValue(attacker, out was) && (was.seenBy & (1L << i)) == 0 && Player.Hostile(attacker.owner, defender.owner))
                Count(TriggerCondition.FiredFromFog, t => ScenarioGame.SideIs(defender.owner, t.SeenBy) && ScenarioGame.MatchesAt(attacker, from ?? attacker.RealTile, UnitFilter.Of(t)), attacker);
        }
        // Fired on (counted where the defender stood, by the attacker's side and kind, and the strength the shot took;
        // Unseen: none of the attacker's side had the defender in sight as of the last frame).
        bool unseen = false;
        if (attacker != null && attacker.owner != null && GameController.gc != null) {
            int ai = GameController.gc.players.IndexOf(attacker.owner);
            Seen d;
            unseen = ai >= 0 && ai < 63 && seen.TryGetValue(defender, out d) && (d.seenBy & (1L << ai)) == 0;
        }
        if (attacker != null)
            Count(TriggerCondition.UnitAttacked, t => (!t.Unseen || unseen) && (t.KilledBy == TriggerSide.Any || ScenarioGame.SideIs(attacker.owner, t.KilledBy))
                                                     && (string.IsNullOrEmpty(t.KillerKind) || ScenarioGame.IsKind(attacker, t.KillerKind))
                                                     && o.damageToDefender >= t.LostAtLeast && Witnessed(t, defender, fought, from ?? attacker.RealTile)
                                                     && ScenarioGame.MatchesAt(defender, fought, UnitFilter.Of(t)), defender);
        // Held: the attacker came off worse than the defender (counted where the defender stood).
        if (attacker != null && o.damageToAttacker > o.damageToDefender)
            Count(TriggerCondition.AttackRepulsed, t => (t.KilledBy == TriggerSide.Any || ScenarioGame.SideIs(attacker.owner, t.KilledBy)) && ScenarioGame.MatchesAt(defender, fought, UnitFilter.Of(t)), defender);
        if (!o.defenderFiresFirst) return;
        Count(TriggerCondition.Ambush, t => ScenarioGame.MatchesAt(defender, fought, UnitFilter.Of(t)), defender);
    }

    void OnBoarded(Unit transport, Unit cargo, HexTile from) {
        if (!Counting || cargo == null || transport == null) return;
        Count(TriggerCondition.UnitBoarded, t => ScenarioGame.MatchesAt(cargo, transport.RealTile, UnitFilter.Of(t)), cargo);
    }

    void OnUnloaded(Unit transport, Unit cargo, HexTile onto) {
        if (!Counting || cargo == null) return;
        Count(TriggerCondition.UnitUnloaded, t => ScenarioGame.MatchesAt(cargo, onto, UnitFilter.Of(t)), cargo);
    }

    void OnStrikeFired(Unit u, Strike s, bool delayed) {
        if (!Counting || s == null) return;
        Count(TriggerCondition.StrikeLaunched, t => ScenarioGame.MatchesStrike(s, UnitFilter.Of(t)));
    }

    void OnStrikeLanded(StrikeResult r) {
        if (!Counting || r == null || r.strike == null || r.strike.splash) return;   // (the splash of a shot is that shot's)
        Count(TriggerCondition.StrikeLanded, t => ScenarioGame.MatchesStrike(r.strike, UnitFilter.Of(t)));
    }

    void OnBuildingOpened(Building b) {
        if (!Counting || b == null) return;
        Count(TriggerCondition.BuildingSelected, t => ScenarioGame.SideIs(b.RealOwner, t.Side) && ScenarioGame.Matches(b, BuildingFilter.Of(t), false));
    }

    void OnTurnEnding(Player p) {
        if (!Counting) return;
        Count(TriggerCondition.TurnOver, t => ScenarioGame.SideIs(p, t.Side));
        // Turn Losses: what the side's turn cost the units watched (destroyed by it, or cut off since it began).
        foreach (ScenarioTrigger t in triggers) {
            if (t == null || t.Condition != TriggerCondition.TurnLosses || t.TurnSupplied == null || !ScenarioGame.SideIs(p, t.KilledBy)) continue;
            int n = t.TurnKills;
            foreach (Unit u in t.TurnSupplied) if (u != null && u.RealStrength > 0 && ScenarioGame.CutOff(u)) n++;
            t.TurnSupplied = null;
            if (n >= Mathf.Max(1, t.Value)) { t.Events++; changed = true; }
        }
    }

    /// <summary>The player asked to end their turn: counted, and the triggers looked at at once, so a Keep Turn among them calls it off before it ends.</summary>
    void OnNextUnitAsked(Player p, Unit u) {
        if (!Counting) return;
        Count(TriggerCondition.NextUnitAsked, t => ScenarioGame.SideIs(p, t.Side), u);
    }

    void OnEndTurnAsked(Player p) {
        if (!Counting) return;
        Count(TriggerCondition.EndTurnAsked, t => ScenarioGame.SideIs(p, t.Side));
        changed = false;
        Evaluate();
    }

    void OnTurnStarted(Player p) {
        changed = true;
        if (aiGuides.Count > 0) { if (p != null) CheckCommitments(p); guidesDirty = true; }
        if (!Counting || GameController.gc == null || GameController.gc.gameOver) return;
        if (p != null) {
            SideTurns st = turnStarts.Find(x => x.Id == p.id);
            if (st == null) turnStarts.Add(st = new SideTurns { Id = p.id });
            st.Count++;
        }
        Count(TriggerCondition.TurnStarted, t => ScenarioGame.SideIs(p, t.Side));
        foreach (ScenarioTrigger t in triggers) {
            if (t == null || t.Condition != TriggerCondition.TurnLosses || p == null || !ScenarioGame.SideIs(p, t.KilledBy)) { if (t != null && t.Condition == TriggerCondition.TurnLosses) t.TurnSupplied = null; continue; }
            t.TurnKills = 0;
            t.TurnSupplied = new HashSet<Unit>();
            foreach (Unit u in ScenarioGame.Units(UnitFilter.Of(t))) if (u.RealStrength > 0 && !ScenarioGame.CutOff(u)) t.TurnSupplied.Add(u);
        }
    }

    /// <summary>Markers on units: moved with them; hidden while the player cannot see the unit (it would give it away), and gone with it.</summary>
    void FollowMarkers() {
        for (int i = 0; i < markers.Count; i++) {
            ShownMarker m = markers[i];
            if (string.IsNullOrEmpty(m.Unit)) continue;
            Unit u = ScenarioGame.Named(m.Unit);
            if (u == null || u.RealTile == null) {
                markers.RemoveAt(i--);
                ScenarioGame.HideMarker(m.Id);
                continue;
            }
            bool seen = !m.HideInFog || FogOfWar.ShownToViewer(u);
            if (!seen) { if (!m.hidden) { m.hidden = true; ScenarioGame.HideMarker(m.Id); } continue; }
            if (m.hidden || m.TileX != u.RealTile.x || m.TileY != u.RealTile.y) {
                m.hidden = false; m.TileX = u.RealTile.x; m.TileY = u.RealTile.y;
                ScenarioGame.ShowMarker(m);
            }
        }
    }

    /// <summary>Turns begun in this game by every side; Delay and Repeat Every count them (TurnsOf).</summary>
    [HideInInspector] public List<SideTurns> turnStarts = new List<SideTurns>();

    /// <summary>How many turns the sides <paramref name="side"/> means have begun since play started (Any: every turn).</summary>
    public int TurnsOf(long side) {
        int n = 0;
        foreach (SideTurns st in turnStarts) {
            if (side == TriggerSide.Any) { n += st.Count; continue; }
            Player p = null;
            foreach (Player q in ScenarioGame.Players) if (q.id == st.Id) p = q;
            if (p != null ? ScenarioGame.SideIs(p, side) : st.Id == side) n += st.Count;
        }
        return n;
    }

    // ------------------------------------------------------------------ actions

    /// <summary>
    /// Fire trigger <paramref name="index"/>: counted as fired, and its actions run (as far as the first that waits). A
    /// repeating trigger's counts start again (so it fires on the next one); a trigger that fires once keeps its count, so
    /// it still reads as met where another trigger uses it as a part ("None Of: the HQ was opened").
    /// </summary>
    public void Fire(int index) {
        changed = true;
        ScenarioTrigger t = triggers[index];
        t.TimesFired++;
        t.LastFiredTurn = TurnsOf(t.TurnsOf);
        if (t.Repeat) t.Events = 0;
        t.ConditionMetTurn = -1;
        if (t.Actions == null || t.Actions.Count == 0) { Warn(t, "it fired, but it has no actions."); return; }
        RunningActions r = new RunningActions { Trigger = index, Next = 0, Subject = SubjectOf(t, 0), SubjectAt = SubjectTileOf(t, 0) };
        if (!Run(r, running.Count)) running.Add(r);
    }

    void RunActions() {
        for (int i = 0; i < running.Count; i++) {
            if (Run(running[i], i)) { running.RemoveAt(i); i--; }
            if (GameController.gc.gameOver) { running.Clear(); return; }
        }
    }

    /// <summary>Is this a scene's action: a line or the camera? (Waits, markers, spawns, orders and the rest are not: a trigger of those alone never waits for the floor.)</summary>
    static bool SceneAction(TriggerAction a) {
        return a != null && (a.Type == TriggerActionType.Dialogue || a.Type == TriggerActionType.CameraFocus
                             || a.Type == TriggerActionType.CameraFrameBoard);
    }

    /// <summary>Has the trigger a scene still to play (from its next action on)?</summary>
    bool SceneAhead(RunningActions r) {
        if (r.Trigger < 0 || r.Trigger >= triggers.Count || triggers[r.Trigger] == null) return false;
        List<TriggerAction> acts = triggers[r.Trigger].Actions;
        if (acts == null) return false;
        if (r.WaitLine > 0) return true;   // a line of its own still open
        for (int i = r.Next; i < acts.Count; i++) if (SceneAction(acts[i])) return true;
        return false;
    }

    /// <summary>
    /// One scene at a time: a trigger about to play its first line or camera move waits until the triggers fired before
    /// it (those before <paramref name="before"/> in the running list) have played theirs. So two scenes set off at
    /// once play one after the other, never a line of one between two lines of the other. The actions before its
    /// first line (enables, disables, markers, spawns) go ahead at once; once its scene has begun it keeps the floor.
    /// </summary>
    bool SceneQueued(RunningActions r, int before) {
        List<TriggerAction> acts = triggers[r.Trigger].Actions;
        if (r.Next >= acts.Count || !SceneAction(acts[r.Next])) return false;
        for (int i = 0; i < r.Next; i++) if (SceneAction(acts[i])) return false;      // its scene has begun
        for (int i = 0; i < before && i < running.Count; i++) if (running[i] != r && SceneAhead(running[i])) return true;
        return false;
    }

    /// <summary>Carry on with a trigger's actions until one must wait. True when they are all done.</summary>
    bool Run(RunningActions r, int index) {
        if (r.Trigger < 0 || r.Trigger >= triggers.Count || triggers[r.Trigger] == null) return true;
        ScenarioTrigger t = triggers[r.Trigger];
        while (true) {
            if (r.WaitLine > 0 && !ScenarioDialogue.Closed(r.WaitLine)) return false;
            r.WaitLine = 0;
            if (r.WaitUntil > 0f && clock < r.WaitUntil) return false;
            r.WaitUntil = 0f;
            if (r.WaitStill > 0f && clock < r.WaitStill && GameController.gc != null && !GameController.gc.headless && (Unit.AnyAnimating() || Strikes.Showing)) return false;
            r.WaitStill = 0f;
            if (t.Actions == null || r.Next >= t.Actions.Count) return true;
            if (SceneQueued(r, index)) return false;
            TriggerAction a = t.Actions[r.Next++];
            changed = true;
            if (a == null) continue;
            Do(t, a, r);
            // Units appearing one after another, a beat apart (owner, 2026-11-29), not all in the same instant.
            if (a.Type == TriggerActionType.SpawnUnit && r.Next < t.Actions.Count && t.Actions[r.Next] != null && t.Actions[r.Next].Type == TriggerActionType.SpawnUnit
                && GameController.gc != null && !GameController.gc.headless && r.WaitUntil <= 0f) r.WaitUntil = clock + SpawnGap;
            if (GameController.gc != null && GameController.gc.gameOver) return true;
        }
    }

    int markerSerial;

    /// <summary>Order Units: seconds between the units it orders (an action's Seconds overrides it), as the AI paces its own moves.</summary>
    public const float OrderGap = 0.3f;
    /// <summary>Spawn Unit actions one after another: seconds between them.</summary>
    public const float SpawnGap = 0.1f;

    /// <summary>Stars the script gave (Bonus Stars), and the ground it shows a side (Reveal Area): kept in a save.</summary>
    List<StarBonus> bonuses = new List<StarBonus>();
    List<ShownReveal> reveals = new List<ShownReveal>();
    int revealsApplied = -1;
    /// <summary>The ground made safe from damage or not (Protect Ground, in order): kept in a save.</summary>
    List<ShownReveal> protectedGround = new List<ShownReveal>();
    List<AIGoalData> aiGoals = new List<AIGoalData>();
    /// <summary>The AI guidance done (AI No-Go Zone, Avoid Zone, Ignore, Commit, Bias), in order: kept in a save.</summary>
    List<AIGuideData> aiGuides = new List<AIGuideData>();
    /// <summary>Each commitment's units, chosen when it was set (chosen again after a load).</summary>
    readonly Dictionary<AIGuideData, List<Unit>> committed = new Dictionary<AIGuideData, List<Unit>>();
    /// <summary>The AIs' guides are to be made again (guidance changed, a turn started, units came or went, a load).</summary>
    bool guidesDirty;

    /// <summary>
    /// Each AI side's guide from the guidance kept (ScenarioAIGuide), on its AIPlayer; an AI whose guide changed thinks
    /// again on it. Made again whenever it may have changed: its units named or of a kind are those of the moment.
    /// </summary>
    void ApplyAIGuides() {
        guidesDirty = false;
        List<AIGuideData> gone = new List<AIGuideData>();
        foreach (AIGuideData k in committed.Keys) if (!aiGuides.Contains(k)) gone.Add(k);
        foreach (AIGuideData k in gone) committed.Remove(k);
        foreach (Player p in ScenarioGame.Players) {
            if (p == null) continue;
            AIPlayer ai = p.GetComponent<AIPlayer>();
            if (ai == null) continue;
            AIGuide g = aiGuides.Count > 0 ? ScenarioAIGuide.Build(p, aiGuides, committed) : null;
            if (g != null && g.Empty) g = null;
            AIGuide was = ai.guidance;
            ai.guidance = g;
            if ((was == null) != (g == null) || (g != null && g.content != was.content)) ai.BoardChangedByScript();
        }
    }

    /// <summary>At <paramref name="p"/>'s turn start: its commitments achieved since (taken, destroyed, reached and held) are done.</summary>
    void CheckCommitments(Player p) {
        foreach (AIGuideData d in aiGuides) {
            if (d.Done || d.Action == null || d.Action.Type != TriggerActionType.AICommit || !ScenarioGame.SideIs(p, d.Action.Side)) continue;
            List<Unit> us; committed.TryGetValue(d, out us);
            if (ScenarioAIGuide.Achieved(d, us)) d.Done = true;
        }
    }

    /// <summary>Each side's AI objective as set (Set AI Objective): on its AI as its mission objective, or off it again.</summary>
    void ApplyAIGoals() {
        foreach (AIGoalData g in aiGoals)
            foreach (Player p in ScenarioGame.Players) {
                if (p == null || !ScenarioGame.SideIs(p, g.Side)) continue;
                AIPlayer ai = p.GetComponent<AIPlayer>();
                ScenarioAIGoal goal = p.GetComponent<ScenarioAIGoal>();
                if (!g.On) { if (ai != null && ai.objective == goal && goal != null) ai.objective = null; continue; }
                if (goal == null) goal = p.gameObject.AddComponent<ScenarioAIGoal>();
                goal.target = ScenarioGame.Tile(g.TileX, g.TileY);
                goal.weight = Mathf.Max(0, g.Value) / 6f;
                goal.asHQ = g.AsHQ;
                if (ai != null && ai.objective != goal) ai.objective = goal;
            }
    }

    static void Protect(ShownReveal g) {
        HexTile c = ScenarioGame.Tile(g.TileX, g.TileY);
        if (c == null) return;
        HexGenerator.forAllTiles(x => { if (x.Distance(c) <= g.Radius) x.indestructible = g.Id == "on"; return 0; });
    }

    /// <summary>The mission's bonus stars (negative: a penalty), all Bonus Stars actions fired added up.</summary>
    public int BonusStars { get { int n = 0; foreach (StarBonus b in bonuses) n += b.Value; return n; } }

    /// <summary>The reasons for the stars given (not those taken), in the order they were given.</summary>
    public List<string> BonusGiven {
        get {
            List<string> r = new List<string>();
            foreach (StarBonus b in bonuses) if (b.Value > 0) for (int i = 0; i < b.Value; i++) r.Add((b.Text ?? "").Trim());
            return r;
        }
    }

    /// <summary>Why: their texts, one after the other.</summary>
    public string BonusNotes {
        get {
            List<string> r = new List<string>();
            foreach (StarBonus b in bonuses) if (!string.IsNullOrEmpty(b.Text)) r.Add(b.Text.Trim());
            return string.Join(" ", r.ToArray());
        }
    }

    static void Reveal(ShownReveal rv) {
        HexTile at = ScenarioGame.Tile(rv.TileX, rv.TileY);
        if (at == null) return;
        foreach (Player p in ScenarioGame.Players) if (p != null && ScenarioGame.SideIs(p, rv.Side)) FogOfWar.RevealLasting(p, at, rv.Radius, rv.Id);
    }

    /// <summary>The revealed ground, put back on the board after the fog was reset (a board loaded: the fog starts afresh).</summary>
    void ReapplyReveals() {
        if (revealsApplied == FogOfWar.Resets) return;
        revealsApplied = FogOfWar.Resets;
        if (reveals.Count == 0) return;
        foreach (ShownReveal rv in reveals) Reveal(rv);
        FogOfWar.Changed();
    }

    /// <summary>
    /// The board shown under a campaign mission's briefing (GameSession, before Start): the Briefing triggers' markers,
    /// camera and revealed ground (their other actions are not done: nothing plays under a briefing).
    /// </summary>
    public void Brief() {
        for (int i = 0; i < triggers.Count; i++) {
            ScenarioTrigger t = triggers[i];
            if (t == null || !t.Enabled || t.Condition != TriggerCondition.Briefing || t.Actions == null) continue;
            RunningActions r = new RunningActions { Trigger = i };
            foreach (TriggerAction a in t.Actions) {
                if (a == null) continue;
                switch (a.Type) {
                    case TriggerActionType.ShowMarker: case TriggerActionType.HideMarker: case TriggerActionType.RevealArea:
                    case TriggerActionType.CameraFocus: case TriggerActionType.CameraFrameBoard: case TriggerActionType.MarkReach:
                    case TriggerActionType.PlaceBuilding:
                        Do(t, a, r); break;
                }
            }
        }
        FogOfWar.Changed(); FogOfWar.Refresh();
    }

    /// <summary>
    /// A line still to come from the script once the ones queued are closed: a Dialogue later in a trigger under way, in a
    /// trigger one of them enables, or in a trigger set off by one of them (After Trigger). The dialogue box's Next or Close.
    /// </summary>
    public bool MoreLinesComing() {
        foreach (RunningActions r in running) {
            if (r.Trigger < 0 || r.Trigger >= triggers.Count || triggers[r.Trigger] == null) continue;
            ScenarioTrigger t = triggers[r.Trigger];
            if (t.Actions == null) continue;
            for (int i = r.Next; i < t.Actions.Count; i++) {
                TriggerAction a = t.Actions[i];
                if (a == null) continue;
                if (a.Type == TriggerActionType.Dialogue && a.Lines != null && a.Lines.Count > 0) return true;
                if (a.Type == TriggerActionType.EnableTrigger && Speaks(Find(a.Trigger))) return true;
            }
            foreach (ScenarioTrigger o in triggers)
                if (o != null && o.Enabled && o.TimesFired == 0 && o.Condition == TriggerCondition.AfterTrigger && o.AfterTrigger == t.Name && Speaks(o)) return true;
        }
        return false;
    }

    static bool Speaks(ScenarioTrigger t) {
        if (t == null || t.Actions == null) return false;
        foreach (TriggerAction a in t.Actions) if (a != null && a.Type == TriggerActionType.Dialogue && a.Lines != null && a.Lines.Count > 0) return true;
        return false;
    }

    void Do(ScenarioTrigger t, TriggerAction a, RunningActions r) {
        if (aiGuides.Count > 0) guidesDirty = true;   // (any action may bring units a guide names, or take them away)
        if (ScenarioAIGuide.IsGuide(a.Type)) {
            if (a.On && a.Type != TriggerActionType.AIIgnore && a.Type != TriggerActionType.AIBias && ScenarioGame.Tile(a.TileX, a.TileY) == null) { Warn(t, a.Type + ": no tile at (" + a.TileX + "," + a.TileY + ")."); return; }
            ScenarioAIGuide.Apply(aiGuides, a, committed);
            if (a.On && a.Type == TriggerActionType.AICommit && committed.Count > 0 && committed[aiGuides[aiGuides.Count - 1]].Count == 0) Warn(t, "AI Commit: no unit of that side matches.");
            guidesDirty = true;
            return;
        }
        switch (a.Type) {
            case TriggerActionType.Dialogue:
                if (a.Lines == null || a.Lines.Count == 0) { Warn(t, "a Dialogue action has no lines."); return; }
                r.WaitLine = ScenarioDialogue.Enqueue(a.Lines);
                return;
            case TriggerActionType.Wait:
                if (a.Seconds > 0f) r.WaitUntil = clock + a.Seconds;
                if (a.UntilStill) r.WaitStill = clock + Mathf.Max(a.Seconds, 0f) + 8f;
                return;
            case TriggerActionType.CameraFocus: {
                int x = a.TileX, y = a.TileY;
                if (!string.IsNullOrEmpty(a.AtUnit)) {
                    Unit u = NamedFor(a.AtUnit, r);
                    HexTile at = u != null && u.RealTile != null ? u.RealTile : u != null && u.trasnporter != null ? u.trasnporter.RealTile : null;
                    // "{unit}" that has died: where it fell.
                    if (at == null && IsSubject(a.AtUnit)) at = r.SubjectAt;
                    if (at == null) { Warn(t, "Camera Focus: no unit named '" + a.AtUnit + "' on the board."); return; }
                    x = at.x; y = at.y;
                }
                ScenarioGame.FocusCamera(x, y, a.Zoom, a.Seconds);
                return;
            }
            case TriggerActionType.OrderUnits: {
                // One unit at a time, as the AI plays its moves (owner, 2026-11-29: not all at once, their sounds over
                // each other): Seconds apart (default 0.3); in a headless game, all at once.
                bool first = r.OrderLeft == null;
                List<Unit> movers = first ? UnitsFor(t, a, r) : r.OrderLeft;
                if (first) ScenarioGame.Claimed.Clear();   // (each unit ordered goes to a tile of its own)
                float gap = GameController.gc != null && GameController.gc.headless ? 0f : a.Seconds > 0f ? a.Seconds : OrderGap;
                int take = gap > 0f ? 0 : movers.Count;
                for (int k = 0; k < movers.Count; k++) {
                    Unit u = movers[k];
                    if (u == null || u.RealStrength <= 0) continue;
                    if (take == 0 && gap > 0f) {
                        // This one now; the rest after the gap (the action runs again).
                        List<Unit> rest = movers.GetRange(k + 1, movers.Count - k - 1);
                        rest.RemoveAll(x => x == null || x.RealStrength <= 0);
                        r.OrderLeft = rest.Count > 0 ? rest : null;
                        if (r.OrderLeft != null) { r.Next--; r.WaitUntil = clock + gap; }
                        take = -1;
                    } else if (take == -1) break;
                    Unit target = null;
                    if (!string.IsNullOrEmpty(a.Target)) target = NamedFor(a.Target, r);
                    HexTile from = a.FromTile ? ScenarioGame.Tile(a.TileX, a.TileY) : a.InPlace ? u.RealTile : null;
                    // From a set tile: whoever of Target Side it could fire on from there (the nearest to it).
                    if (target == null && from != null && a.TargetSide != TriggerSide.Any) {
                        int best = int.MaxValue;
                        foreach (Unit x in UnitController.uc.units)
                            if (x != null && x.RealStrength > 0 && x.tile != null && ScenarioGame.SideIs(x.owner, a.TargetSide) && Player.Hostile(x.owner, u.owner)
                                && u.CanAttack(x) && u.CanAttackFrom(from, x) && from.Distance(x.tile) < best) { best = from.Distance(x.tile); target = x; }
                    }
                    if (target == null && a.TargetSide != TriggerSide.Any && !a.FromTile && !a.InPlace) {
                        // The strongest it can reach (a fresh squad), or the nearest of Target Side (in Value cover or more, if any is: the squad in the trees).
                        if (a.TargetOnTile) {
                            HexTile on = ScenarioGame.Tile(a.TileX, a.TileY);
                            Unit there = on != null ? on.occupier : null;
                            if (there != null && there.RealStrength > 0 && ScenarioGame.SideIs(there.owner, a.TargetSide) && there.owner != u.owner) target = there;
                        }
                        if (target == null && a.TargetExposed) target = ScenarioGame.NearestExposed(u, a.TargetSide, a.Value);
                        if (target == null && a.TargetFresh) target = ScenarioGame.StrongestInReach(u, a.TargetSide, a.Value);
                        if (target == null && !a.TargetOnTile && a.Value > 0 && !a.TargetExposed) target = ScenarioGame.NearestOf(u, a.TargetSide, a.Value);
                        if (target == null && !a.TargetOnTile) target = ScenarioGame.NearestOf(u, a.TargetSide);
                    }
                    // A target of Target Kind first, if one is in reach (1.2: not the supplies while a grunt is there).
                    if (target != null && !string.IsNullOrEmpty(a.TargetKind) && !ScenarioGame.IsKind(target, a.TargetKind) && !a.InPlace) {
                        Unit pick = ScenarioGame.StrongestInReach(u, a.TargetSide != TriggerSide.Any ? a.TargetSide : target.owner.id, 0, a.TargetKind);
                        if (pick != null) target = pick;
                    }
                    if (target == null && !string.IsNullOrEmpty(a.Target)) { Warn(t, "Order Units: no unit named '" + a.Target + "' to attack."); continue; }
                    if (a.InPlace && target == null) { ScenarioGame.ReadyUnits(new List<Unit> { u }, false); continue; }   // (nobody beside it: it holds)
                    if (!ScenarioGame.Order(u, target, ScenarioGame.Tile(a.TileX, a.TileY), from, a.Force))
                        Warn(t, "Order Units: " + u.name + " could not move or attack (it has used its turn, or nothing is in reach).");
                }
                if (take != -1) r.OrderLeft = null;
                BoardChanged();
                return;
            }
            case TriggerActionType.StrikeTile: {
                // (The tile is the target here, not an area the units must be in.)
                UnitFilter who = UnitFilter.Of(a); who.inArea = false;
                List<Unit> strikers = ScenarioGame.Units(who);
                HexTile aim = ScenarioGame.Tile(a.TileX, a.TileY);
                if (aim == null) { Warn(t, "Strike Tile: no tile (" + a.TileX + "," + a.TileY + ")."); return; }
                int struck = 0;
                foreach (Unit u in strikers) if (u.StrikesArea && ScenarioGame.Strike(u, aim)) struck++;
                if (struck == 0) Warn(t, "Strike Tile: no unit of " + ScenarioGame.SideName(a.UnitSide) + (string.IsNullOrEmpty(a.UnitKind) ? "" : " (" + a.UnitKind + ")")
                    + " could strike (" + a.TileX + "," + a.TileY + "): none that strikes ground or from afar has the tile in range and its turn left.");
                BoardChanged();
                return;
            }
            case TriggerActionType.CameraFrameBoard: ScenarioGame.FrameBoard(); return;
            case TriggerActionType.ShowMarker: {
                if (string.IsNullOrEmpty(a.Marker)) { Warn(t, "a Show Marker action names no marker prefab."); return; }
                string id = string.IsNullOrEmpty(a.MarkerId) ? "#" + (++markerSerial) : a.MarkerId;
                markers.RemoveAll(m => m.Id == id);
                ShownMarker shown = new ShownMarker { Id = id, Marker = a.Marker, Text = a.Text, TileX = a.TileX, TileY = a.TileY, Unit = a.AtUnit ?? "", HideInFog = a.HideInFog };
                if (!string.IsNullOrEmpty(shown.Unit) && ScenarioGame.Named(shown.Unit) == null) { Warn(t, "Show Marker: no unit named '" + shown.Unit + "' to put it on."); return; }
                markers.Add(shown);
                shown.hidden = true;   // (FollowMarkers puts it on its unit, if the player can see it)
                if (string.IsNullOrEmpty(shown.Unit)) { shown.hidden = false; ScenarioGame.ShowMarker(shown); }
                else FollowMarkers();
                return;
            }
            case TriggerActionType.HideMarker:
                if (!string.IsNullOrEmpty(a.MarkerId) && a.MarkerId.EndsWith("*")) {
                    // Every marker whose name starts so (Mark Reach's marks).
                    string prefix = a.MarkerId.Substring(0, a.MarkerId.Length - 1);
                    for (int i = 0; i < markers.Count; i++)
                        if (markers[i].Id.StartsWith(prefix, StringComparison.Ordinal)) { ScenarioGame.HideMarker(markers[i].Id); markers.RemoveAt(i--); }
                    return;
                }
                if (string.IsNullOrEmpty(a.MarkerId)) markers.Clear(); else markers.RemoveAll(m => m.Id == a.MarkerId);
                ScenarioGame.HideMarker(a.MarkerId);
                return;
            case TriggerActionType.Salute: {
                foreach (Unit u in UnitsFor(t, a, r)) {
                    HexTile from = u.RealTile;
                    // Straight up the screen: y down, z up (ScenarioGame.TilePosition).
                    if (from != null) u.Salute(ScenarioGame.Tile(from.x, from.y - a.Value));
                }
                return;
            }
            case TriggerActionType.MarkReach: {
                if (string.IsNullOrEmpty(a.Marker)) { Warn(t, "a Mark Reach action names no marker prefab."); return; }
                string id = string.IsNullOrEmpty(a.MarkerId) ? "reach" : a.MarkerId;
                foreach (Unit u in UnitsFor(t, a, r))
                    foreach (HexTile tile in ScenarioGame.Reach(u, a.Value)) {
                        string mid = id + ":" + tile.x + "," + tile.y;
                        markers.RemoveAll(m => m.Id == mid);
                        ShownMarker shown = new ShownMarker { Id = mid, Marker = a.Marker, Text = "", TileX = tile.x, TileY = tile.y };
                        markers.Add(shown);
                        ScenarioGame.ShowMarker(shown);
                    }
                return;
            }
            case TriggerActionType.PlayMusic:
                if (!ScenarioGame.PlayMusic(a.Track, a.Loop)) Warn(t, "Play Music: no track " + (string.IsNullOrEmpty(a.Track) ? "at all" : "'" + a.Track + "'") + " in Resources/Music/Special.");
                return;
            case TriggerActionType.StopMusic: ScenarioGame.StopMusic(); return;
            case TriggerActionType.SetPurchases: ScenarioGame.SetPurchases(a.On); return;
            case TriggerActionType.SetFog: ScenarioGame.SetFog(a.On); return;
            case TriggerActionType.PlaySound: ScenarioGame.PlaySound(a.Sound); return;
            case TriggerActionType.Win: {
                Player p = ScenarioGame.Resolve(a.Side);
                if (p == null) Warn(t, "Win: no side is " + ScenarioGame.SideName(a.Side) + ": the game ends in a draw.");
                ending = a.Text ?? "";
                ScenarioGame.Win(p);
                return;
            }
            case TriggerActionType.Lose: {
                Player p = ScenarioGame.Resolve(a.Side);
                if (p == null) Warn(t, "Lose: no side is " + ScenarioGame.SideName(a.Side) + ".");
                ending = a.Text ?? "";
                ScenarioGame.Lose(p);
                return;
            }
            case TriggerActionType.SpawnUnit: {
                Player p = ScenarioGame.Resolve(a.Side);
                if (p == null) { Warn(t, "Spawn Unit: no side is " + ScenarioGame.SideName(a.Side) + ": nothing made."); return; }
                int sx = a.TileX, sy = a.TileY;
                // At a unit: where it stands (where it fell, for "{unit}" that has just died).
                if (!string.IsNullOrEmpty(a.AtUnit)) {
                    Unit near = NamedFor(a.AtUnit, r);
                    HexTile there = near != null && near.RealTile != null ? near.RealTile : IsSubject(a.AtUnit) && r != null ? r.SubjectAt : null;
                    if (there == null) { Warn(t, "Spawn Unit: no unit named '" + a.AtUnit + "' to spawn by: nothing made."); return; }
                    sx = there.x; sy = there.y;
                }
                // Aboard a transport (Target): made inside it, wherever it is.
                if (!string.IsNullOrEmpty(a.Target)) {
                    Unit carrier = NamedFor(a.Target, r);
                    if (carrier == null) { Warn(t, "Spawn Unit: no transport named '" + a.Target + "' to put them aboard: nothing made."); return; }
                    ScenarioGame.SpawnAboard(p, a.UnitKind, carrier, a.Count, a.Value, a.Veterancy, a.UnitTag, a.ReadyToAct);
                    return;
                }
                ScenarioGame.Spawn(p, a.UnitKind, sx, sy, a.Count, a.Value, a.Veterancy, a.UnitTag, a.ReadyToAct, a.OutOfSight);
                BoardChanged();
                return;
            }
            case TriggerActionType.GiveUnits: {
                Player p = ScenarioGame.Resolve(a.Side);
                if (p == null) { Warn(t, "Give Units: no side is " + ScenarioGame.SideName(a.Side) + ": nothing given."); return; }
                ScenarioGame.GiveUnits(UnitsFor(t, a, r), p);
                BoardChanged();
                return;
            }
            case TriggerActionType.GiveBuilding: {
                Player p = ScenarioGame.Resolve(a.Side);
                if (p == null && a.Side != TriggerSide.Neutral) { Warn(t, "Give Building: no side is " + ScenarioGame.SideName(a.Side) + ": nothing given."); return; }
                ScenarioGame.GiveBuildings(BuildingsFor(t, a), p);
                BoardChanged();
                return;
            }
            case TriggerActionType.DestroyBuilding: ScenarioGame.DestroyBuildings(BuildingsFor(t, a)); BoardChanged(); return;
            case TriggerActionType.RepairBuilding: ScenarioGame.RepairBuildings(BuildingsFor(t, a)); BoardChanged(); return;
            case TriggerActionType.DestroyTile:
                if (ScenarioGame.DestroyTiles(a.TileX, a.TileY, a.Radius) == 0) Warn(t, "Destroy Tile: nothing within " + a.Radius + " of (" + a.TileX + "," + a.TileY + ") can be destroyed.");
                BoardChanged();
                return;
            case TriggerActionType.RepairTile: ScenarioGame.RepairTiles(a.TileX, a.TileY, a.Radius); BoardChanged(); return;
            case TriggerActionType.SetVeterancy: ScenarioGame.SetVeterancy(UnitsFor(t, a, r), a.Value, a.Mode); return;
            case TriggerActionType.SetStat: ScenarioGame.SetStat(UnitsFor(t, a, r), a.Stat, a.Value, a.Mode); BoardChanged(); return;
            case TriggerActionType.DestroyUnits:
                if (a.Withdraw) ScenarioGame.WithdrawUnits(UnitsFor(t, a, r)); else ScenarioGame.DestroyUnits(UnitsFor(t, a, r));
                BoardChanged(); return;
            case TriggerActionType.PlaceBuilding: {
                Player owner = a.Side == TriggerSide.Neutral ? null : ScenarioGame.Resolve(a.Side);
                bool removing = a.BuildingKind != null && a.BuildingKind.Trim() == ScenarioGame.RemoveKind;
                HexTile on = ScenarioGame.Tile(a.TileX, a.TileY);
                if (removing) { if (on == null || on.building == null) Warn(t, "Place Building None: no building on (" + a.TileX + "," + a.TileY + ") to take away."); ScenarioGame.PlaceBuilding(a.BuildingKind, a.TileX, a.TileY, null); }
                else if (ScenarioGame.PlaceBuilding(a.BuildingKind, a.TileX, a.TileY, owner) == null) Warn(t, "Place Building: no " + a.BuildingKind + " put on (" + a.TileX + "," + a.TileY + ").");
                FogOfWar.Changed();
                return;
            }
            case TriggerActionType.ReadyUnits: ScenarioGame.ReadyUnits(UnitsFor(t, a, r), a.Value != 0); return;
            case TriggerActionType.PlaceUnits: {
                // (The tile is where they go, not an area they must be in.)
                UnitFilter who = UnitFilter.Of(a); who.inArea = false;
                List<Unit> placed = IsSubject(a.UnitTag) ? UnitsFor(t, a, r) : ScenarioGame.Units(who);   // ({unit}: the unit the trigger fired about)
                if (placed.Count == 0) { Warn(t, "Place Units: no unit matches."); return; }
                if (ScenarioGame.Tile(a.TileX, a.TileY) == null) { Warn(t, "Place Units: no tile (" + a.TileX + "," + a.TileY + ")."); return; }
                int n = ScenarioGame.Place(placed, a.TileX, a.TileY, a.ReadyToAct);
                if (n < placed.Count) Warn(t, "Place Units: no room near (" + a.TileX + "," + a.TileY + ") for " + (placed.Count - n) + " of them.");
                BoardChanged();
                return;
            }
            case TriggerActionType.GiveMoney: {
                Player p = ScenarioGame.Resolve(a.Side);
                if (p == null) { Warn(t, "Give Money: no side is " + ScenarioGame.SideName(a.Side) + "."); return; }
                ScenarioGame.GiveMoney(p, a.Value, a.Mode);
                return;
            }
            case TriggerActionType.BonusStars:
                bonuses.Add(new StarBonus { Value = a.Value, Text = a.Text ?? "" });
                return;
            case TriggerActionType.RevealArea: {
                if (a.On) {
                    int rx = a.TileX, ry = a.TileY;
                    if (!string.IsNullOrEmpty(a.AtUnit)) {   // (round a unit, where it stands as the action runs: the reveal stays there)
                        Unit u = NamedFor(a.AtUnit, r);
                        HexTile at = u != null && u.RealTile != null ? u.RealTile : u != null && u.trasnporter != null ? u.trasnporter.RealTile : null;
                        if (at == null && IsSubject(a.AtUnit) && r != null) at = r.SubjectAt;
                        if (at == null) { Warn(t, "Reveal Area: no unit named '" + a.AtUnit + "' on the board."); return; }
                        rx = at.x; ry = at.y;
                    }
                    string id = string.IsNullOrEmpty(a.MarkerId) ? "reveal:" + rx + "," + ry : a.MarkerId;
                    ShownReveal rv = new ShownReveal { Id = id, Side = a.Side, TileX = rx, TileY = ry, Radius = Mathf.Max(0, a.Radius) };
                    reveals.Add(rv);
                    Reveal(rv);
                } else {
                    string id = a.MarkerId ?? "";
                    reveals.RemoveAll(x => id.Length == 0 || x.Id == id);
                    FogOfWar.Unreveal(id);
                }
                BoardChanged();
                return;
            }
            case TriggerActionType.HighlightUI: {
                string id = string.IsNullOrEmpty(a.MarkerId) ? a.Text ?? "" : a.MarkerId;
                if (a.On && string.IsNullOrEmpty(a.Text)) { Warn(t, "a Highlight UI action names nothing to highlight (Text)."); return; }
                ScenarioGame.HighlightUI(a.Text ?? "", id, a.On);
                return;
            }
            case TriggerActionType.KeepTurn: if (GameController.gc != null) GameController.gc.KeepTurn(); return;
            case TriggerActionType.SetTerrain: {
                TerrainData td = GameAssets.Terrain(a.Text);
                if (td == null) { Warn(t, "Set Terrain: no terrain named '" + a.Text + "'."); return; }
                int sx = a.TileX, sy = a.TileY;
                if (!string.IsNullOrEmpty(a.AtUnit)) {   // (round a unit: where it stands as this runs; {unit}: the subject's tile if it is gone)
                    Unit u = NamedFor(a.AtUnit, r);
                    HexTile at = u != null && u.RealTile != null ? u.RealTile : u != null && u.trasnporter != null ? u.trasnporter.RealTile : null;
                    if (at == null && IsSubject(a.AtUnit) && r != null) at = r.SubjectAt;
                    if (at == null) { Warn(t, "Set Terrain: no unit '" + a.AtUnit + "' on the board."); return; }
                    sx = at.x; sy = at.y;
                }
                // (Tiles already of that terrain are left as they are: "dry up" after the oil was taken does nothing.)
                if (ScenarioGame.SetTerrain(sx, sy, a.Radius, td) == 0 && ScenarioGame.CountTerrain(sx, sy, a.Radius, a.Text) == 0)
                    Warn(t, "Set Terrain: nothing within " + a.Radius + " of (" + sx + "," + sy + ") could become " + a.Text + " (buildings' tiles, or off the board).");
                BoardChanged();
                return;
            }
            case TriggerActionType.FireRandom: {
                ScenarioTrigger from = Find(a.Trigger);
                if (from == null || from.Parts == null || from.Parts.Count == 0) { Warn(t, "Fire Random: no trigger named '" + a.Trigger + "' with parts to pick from."); return; }
                List<int> can = new List<int>();
                foreach (string name in from.Parts) {
                    ScenarioTrigger part = Find(name);
                    if (part != null && part != t && IsMet(part, 1)) can.Add(triggers.IndexOf(part));
                }
                if (can.Count == 0) { Warn(t, "Fire Random: none of the parts of '" + a.Trigger + "' is met now: nothing fired."); return; }
                Fire(can[ScenarioGame.RandomPick(can.Count, t.Name + "|" + t.TimesFired)]);
                return;
            }
            case TriggerActionType.SetAIProfile:
                foreach (Player p in ScenarioGame.Players) if (p != null && ScenarioGame.SideIs(p, a.Side)) ScenarioGame.SetAIProfile(p, a.Text);
                return;
            case TriggerActionType.SetTeam: {
                foreach (Player p in ScenarioGame.Players) if (p != null && ScenarioGame.SideIs(p, a.Side)) p.team = Mathf.Max(0, a.Value);
                FogOfWar.Changed();
                BoardChanged();
                return;
            }
            case TriggerActionType.SetAIObjective:
                aiGoals.RemoveAll(g => g.Side == a.Side);
                aiGoals.Add(new AIGoalData { Side = a.Side, TileX = a.TileX, TileY = a.TileY, Value = a.Value, On = a.On, AsHQ = a.AsHQ });
                ApplyAIGoals();
                return;
            case TriggerActionType.ProtectGround: {
                ShownReveal g = new ShownReveal { Id = a.On ? "on" : "off", TileX = a.TileX, TileY = a.TileY, Radius = Mathf.Max(0, a.Radius) };
                protectedGround.Add(g);
                Protect(g);
                return;
            }
            case TriggerActionType.EnableTrigger:
            case TriggerActionType.DisableTrigger:
            case TriggerActionType.ResetTrigger: {
                ScenarioTrigger other = string.IsNullOrEmpty(a.Trigger) ? t : Find(a.Trigger);
                if (other == null) { Warn(t, a.Type + ": no trigger named '" + a.Trigger + "'."); return; }
                other.ConditionMetTurn = -1;
                if (a.Type == TriggerActionType.DisableTrigger) { other.Enabled = false; return; }
                other.Events = 0;   // counts start from now
                if (a.Type == TriggerActionType.EnableTrigger) { other.Enabled = true; CatchUp(other); }
                else other.TimesFired = 0;
                return;
            }
        }
    }

    /// <summary>
    /// A trigger just switched on whose click the player has already made (the unit it waits for is selected, its move
    /// already proposed, its cargo already picked): counted now, as if made after. A quick player is not ignored
    /// because the scene before was still playing when they clicked.
    /// </summary>
    void CatchUp(ScenarioTrigger o) {
        GameController gc = GameController.gc;
        Unit sel = gc != null ? gc.activeUnit : null;
        UnitFilter f = UnitFilter.Of(o);
        switch (o.Condition) {
            case TriggerCondition.UnitSelected:
                if (sel != null && sel.RealStrength > 0 && ScenarioGame.MatchesAt(sel, sel.RealTile, f)) { o.Events++; o.Subject = sel; o.SubjectAt = sel.RealTile; }
                return;
            case TriggerCondition.MoveProposed: {
                if (sel == null || sel.RealStrength <= 0) return;
                HexTile to = null;
                HexGenerator.forAllTiles(x => { if (x.state == UIState.MOVE_CONFIRM) to = x; return 0; });
                if (to != null && ScenarioGame.MatchesAt(sel, to, f)) { o.Events++; o.Subject = sel; o.SubjectAt = to; }
                return;
            }
            case TriggerCondition.UnloadProposed: {
                Unit c = TransportMenu.pendingCargo;
                if (c != null && c.trasnporter != null && ScenarioGame.MatchesAt(c, c.trasnporter.RealTile, f)) { o.Events++; o.Subject = c; o.SubjectAt = c.trasnporter.RealTile; }
                return;
            }
        }
    }

    List<Unit> UnitsFor(ScenarioTrigger t, TriggerAction a) { return UnitsFor(t, a, null); }

    /// <summary>The units an action's filter means; Unit Name "{unit}": the unit the trigger fired about (if it is alive, and of the side and kind asked).</summary>
    List<Unit> UnitsFor(ScenarioTrigger t, TriggerAction a, RunningActions run) {
        if (IsSubject(a.UnitTag)) {
            UnitFilter f = UnitFilter.Of(a); f.tag = "";
            Unit s = NamedFor(a.UnitTag, run);
            List<Unit> one = new List<Unit>();
            if (s != null && ScenarioGame.MatchesAt(s, s.RealTile, f)) one.Add(s);
            else Warn(t, a.Type + ": the unit it fired about is gone (or not of the side and kind asked).");
            return one;
        }
        List<Unit> r = ScenarioGame.Units(UnitFilter.Of(a));
        if (r.Count == 0) Warn(t, a.Type + ": no unit matches (" + ScenarioGame.SideName(a.UnitSide) + (string.IsNullOrEmpty(a.UnitKind) ? "" : ", " + a.UnitKind)
            + (string.IsNullOrEmpty(a.UnitTag) ? "" : ", named " + a.UnitTag) + (a.InArea ? ", within " + a.Radius + " of (" + a.TileX + "," + a.TileY + ")" : "") + ").");
        return r;
    }

    List<Building> BuildingsFor(ScenarioTrigger t, TriggerAction a) {
        List<Building> r = ScenarioGame.Buildings(BuildingFilter.Of(a));
        if (r.Count == 0) Warn(t, a.Type + ": no building matches (" + ScenarioGame.SideName(a.BuildingSide) + (string.IsNullOrEmpty(a.BuildingKind) ? "" : ", " + a.BuildingKind)
            + (a.InArea ? ", within " + a.Radius + " of (" + a.TileX + "," + a.TileY + ")" : "") + ").");
        return r;
    }

    /// <summary>The board changed outside any side's action: sight, and any AI's thought under way (made on the board as it was).</summary>
    static void BoardChanged() {
        FogOfWar.Changed();
        foreach (Player p in ScenarioGame.Players) {
            AIPlayer ai = p.GetComponent<AIPlayer>();
            if (ai != null) ai.BoardChangedByScript();
        }
    }

    // ------------------------------------------------------------------ save and load

    /// <summary>The script as the scenario file keeps it ("script"); with its progress in this game when <paramref name="withState"/> (a save).</summary>
    public JSONObject ToJson(bool withState) {
        ScenarioScriptData d = new ScenarioScriptData { Triggers = triggers };
        if (withState) {
            d.Started = started;
            d.Clock = clock;
            d.Markers = markers;
            d.Running = running;
            d.TurnStarts = turnStarts;
            d.PendingLines = ScenarioDialogue.Pending();
            d.Bonuses = bonuses;
            d.Reveals = reveals;
            d.AIGoals = aiGoals;
            d.AIGuides = aiGuides;
            d.Protected = protectedGround;
        }
        return ScenarioJson.Write(d, withState);
    }

    /// <summary>Anything to write? (A scenario with no triggers writes no "script".)</summary>
    public bool HasContent { get { return triggers.Count > 0 || markers.Count > 0 || Words; } }

    /// <summary>Has a description, win or loss text (written at the top of the file: WordsJson).</summary>
    public bool Words { get { return !string.IsNullOrEmpty(description) || !string.IsNullOrEmpty(winText) || !string.IsNullOrEmpty(lossText); } }

    /// <summary>The scenario's words as top-level fields of its file (",\n"key": "text"" each), for LevelEditor.BoardJson.</summary>
    public string WordsJson() {
        string s = "";
        if (!string.IsNullOrEmpty(description)) s += ",\n\"description\":" + JSONObject.CreateStringObject(description).Print();
        if (!string.IsNullOrEmpty(winText)) s += ",\n\"winText\":" + JSONObject.CreateStringObject(winText).Print();
        if (!string.IsNullOrEmpty(lossText)) s += ",\n\"lossText\":" + JSONObject.CreateStringObject(lossText).Print();
        return s;
    }

    /// <summary>The text the post-game screen shows above the findings for <paramref name="viewerWon"/>: the win or the loss text ("" if none).</summary>
    /// <summary>The ending the game ended on: the Win or Lose action's Text ("" for none, or a game not ended by the script).</summary>
    public string Ending { get { return ending; } }
    string ending = "";

    public static string EndText(bool viewerWon) {
        ScenarioScript s = Instance;
        return s == null ? "" : viewerWon ? s.winText ?? "" : s.lossText ?? "";
    }

    /// <summary>
    /// The script of a scenario file or save just loaded: <paramref name="script"/> is its "script" (null: none, and
    /// the scenario has no triggers). Its progress comes with it (a save goes on where it was; a scenario starts from
    /// nothing), the dialogue and markers of the last board are cleared, and the next frame looks at the board afresh.
    /// </summary>
    public void Load(JSONObject script, string path) {
        ScenarioScriptData d = script != null && script.isObject ? ScenarioJson.Read<ScenarioScriptData>(script) : new ScenarioScriptData();
        triggers = d.Triggers ?? new List<ScenarioTrigger>();
        scenarioPath = path ?? "";
        started = d.Started;
        clock = d.Clock;
        changed = true;
        running = d.Running ?? new List<RunningActions>();
        turnStarts = d.TurnStarts ?? new List<SideTurns>();
        bonuses = d.Bonuses ?? new List<StarBonus>();
        reveals = d.Reveals ?? new List<ShownReveal>();
        revealsApplied = -1;
        aiGoals = d.AIGoals ?? new List<AIGoalData>();
        aiGuides = d.AIGuides ?? new List<AIGuideData>();
        committed.Clear();
        guidesDirty = true;
        protectedGround = d.Protected ?? new List<ShownReveal>();
        HexGenerator.forAllTiles(x => { x.indestructible = false; return 0; });
        foreach (ShownReveal g in protectedGround) Protect(g);
        ScenarioGame.HighlightUI("", "", false);
        warned.Clear();
        seen.Clear();
        snapshotTaken = false;
        ScenarioDialogue.Clear();
        ScenarioGame.HideMarker("");
        markers = d.Markers ?? new List<ShownMarker>();
        foreach (ShownMarker m in markers) { m.hidden = !string.IsNullOrEmpty(m.Unit); if (!m.hidden) ScenarioGame.ShowMarker(m); }
        // A conversation that was on screen when the game was saved: shown again, and what was waiting on it waits on it.
        int last = ScenarioDialogue.Enqueue(d.PendingLines);
        foreach (RunningActions r in running) if (r.WaitLine > 0) r.WaitLine = last;
        sides.Clear();
        foreach (Player p in ScenarioGame.Players) sides.Add(new KnownSide { id = p.id, name = p.personal_name });
        Validate();
    }

    /// <summary>Load the script of the board just loaded from <paramref name="obj"/> (ScenarioLoader).</summary>
    public static void LoadFromBoard(JSONObject obj, string path) {
        ScenarioScript s = Current;
        s.Load(obj != null ? obj.GetField(FileKey) : null, path);
        s.description = Text(obj, "description");
        s.winText = Text(obj, "winText");
        s.ending = "";
        s.lossText = Text(obj, "lossText");
    }

    static string Text(JSONObject obj, string key) {
        JSONObject f = obj != null ? obj.GetField(key) : null;
        return f != null && f.isString ? f.stringValue : "";
    }

    /// <summary>The key a scenario file keeps its script under.</summary>
    public const string FileKey = "script";

    /// <summary>Problems a designer should hear about at once (logged): names that point nowhere.</summary>
    public List<string> Validate(bool log = true) {
        List<string> problems = ScenarioValidation.Check(triggers);
        if (log) foreach (string p in problems) Debug.LogWarning("Scenario script" + (string.IsNullOrEmpty(scenarioPath) ? "" : " (" + scenarioPath + ")") + ": " + p);
        return problems;
    }
}

/// <summary>What is wrong with a list of triggers, said in words (the inspector shows it; loading logs it).</summary>
public static class ScenarioValidation {
    public static List<string> Check(List<ScenarioTrigger> triggers) {
        List<string> r = new List<string>();
        if (triggers == null) return r;
        HashSet<string> names = new HashSet<string>(), twice = new HashSet<string>();
        foreach (ScenarioTrigger t in triggers) if (t != null && !names.Add(t.Name ?? "")) twice.Add(t.Name ?? "");
        foreach (string n in twice) r.Add("two triggers are named '" + n + "': other triggers find only the first.");
        foreach (ScenarioTrigger t in triggers) {
            if (t == null) continue;
            string who = "'" + t.Name + "': ";
            if (t.Condition == TriggerCondition.AfterTrigger && !names.Contains(t.AfterTrigger ?? "")) r.Add(who + "After Trigger names '" + t.AfterTrigger + "', which is not a trigger here.");
            if (t.Condition == TriggerCondition.AllOf || t.Condition == TriggerCondition.AnyOf || t.Condition == TriggerCondition.NoneOf) {
                if (t.Parts == null || t.Parts.Count == 0) r.Add(who + "it combines no parts.");
                else foreach (string p in t.Parts) if (!names.Contains(p ?? "")) r.Add(who + "part '" + p + "' is not a trigger here.");
            }
            if (t.Actions != null) foreach (TriggerAction a in t.Actions) {
                if (a == null) continue;
                if ((a.Type == TriggerActionType.EnableTrigger || a.Type == TriggerActionType.DisableTrigger || a.Type == TriggerActionType.ResetTrigger)
                    && !string.IsNullOrEmpty(a.Trigger) && !names.Contains(a.Trigger)) r.Add(who + a.Type + " names '" + a.Trigger + "', which is not a trigger here.");
                if (a.Type == TriggerActionType.Dialogue && (a.Lines == null || a.Lines.Count == 0)) r.Add(who + "a Dialogue action has no lines.");
                if (a.Type == TriggerActionType.SpawnUnit && string.IsNullOrEmpty(a.UnitKind)) r.Add(who + "a Spawn Unit action names no unit kind.");
                if (a.Type == TriggerActionType.ShowMarker && string.IsNullOrEmpty(a.Marker)) r.Add(who + "a Show Marker action names no marker prefab.");
            }
        }
        return r;
    }
}
