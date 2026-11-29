using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using HexTactica.AI;

/// <summary>
/// Orchestrates one AI player's turn.
///
/// Each decision is thought on a copy of the board (BoardView: as this side knows it under fog of
/// war), on a worker thread in the game (ThinkOnThread), and carried out on the real board on the
/// main thread when it is ready: the game keeps drawing while the AI thinks.
///
/// The structure is: build a read of the board once, segment it into fronts, order
/// the units by how constrained they are, then ask each one's role-specific decider
/// for an action and execute it. The timer only paces *visibility* — every decision
/// is made by DecideNext(), which is pure with respect to frames and can therefore
/// be driven flat out by the batch harness.
/// </summary>
public class AIPlayer : MonoBehaviour, IAIController {

    public Player player;
    public AIMissionObjective objective;
    /// <summary>The mission's guidance for this side (ScenarioScript: AI No-Go, Avoid, Ignore, Commit, Bias); null: none. Read-only once set (AIGuide).</summary>
    public AIGuide guidance;
    public HexTactica.AI.AIProfile profile;

    [Tooltip("Seconds between visible actions. Ignored in headless mode.")]
    public float actionInterval = 0.5f;
    [Tooltip("Longest the AI holds an action that follows up on a retreat (a shot at the retreating unit, a move onto the tile it left) for the retreat to play, in seconds. Other actions only wait actionInterval.")]
    public float maxAnimationWait = 3f;
    [Tooltip("Hold the AI's next action while a retreat it follows up on is still playing. Off: the action goes ahead and the units' own animations wait instead (a shot is fired only once its target's sprite has reached its retreat tile; a move onto a tile being vacated starts once the retreating sprite has left it).")]
    public bool holdForRetreats = false;
    float animationWait;

    float timer;

    /// <summary>
    /// Called with every decision the AI makes, executed or not. Hook it to log or
    /// visualise reasoning; the batch harness and the headless tests use it to explain
    /// why a game went the way it did.
    /// </summary>
    public System.Action<Unit, AIAction, bool> onDecision;

    /// <summary>Text trace of every AI player's turn (board read, objectives, decisions). Set by GameLog.</summary>
    public static System.Action<string> Trace;

    AIMap map;
    List<Front> fronts = new List<Front>();
    /// <summary>This turn's campaign, kept for the next turn's.</summary>
    AICampaign campaign;
    List<Unit> queue = new List<Unit>();
    readonly Dictionary<Unit, TransportPlan> transportAssignments = new Dictionary<Unit, TransportPlan>();
    readonly HashSet<Unit> reservedTransports = new HashSet<Unit>();
    /// <summary>This turn's supply for the campaign's fronts: each front's chain, then its own supply units.</summary>
    HexTactica.AI.AILogistics logistics;

    /// <summary>Each unit's destination from its last decision. Persists across turns.</summary>
    readonly Dictionary<Unit, HexTile> intents = new Dictionary<Unit, HexTile>();

    /// <summary>Last posture of each objective's front. Persists across turns for hysteresis.</summary>
    readonly Dictionary<HexTile, Posture> postureMemory = new Dictionary<HexTile, Posture>();
    readonly Dictionary<HexTile, Posture> releasedMemory = new Dictionary<HexTile, Posture>();
    List<Front> releasedFronts;

    /// <summary>Is <paramref name="u"/> in the fight (within campaignReleaseTurns of contact), and so off its task force?</summary>
    bool Released(Unit u) {
        return campaign != null && releasedFronts != null && Profile.campaignReleaseTurns > 0 && u != null && u.tile != null && map != null && map.TurnsToContact(u) <= Profile.campaignReleaseTurns;
    }

    /// <summary>The front <paramref name="u"/> fights on: its task force's, or, in the fight, the ordinary front it falls in.</summary>
    Front FrontOf(Unit u) {
        Front cf;
        if (u != null && commitFront.TryGetValue(u, out cf)) return cf;   // committed by the mission: its target's front, in the fight or not
        if (Released(u)) { Front r = AIStrategic.FrontFor(u, releasedFronts); if (r != null) return r; }
        return AIStrategic.FrontFor(u, fronts);
    }
    readonly HashSet<HexTile> assaultMemory = new HashSet<HexTile>();

    /// <summary>This turn's front for each unit the mission's guidance commits (AIGuide.Commit).</summary>
    readonly Dictionary<Unit, Front> commitFront = new Dictionary<Unit, Front>();

    /// <summary>
    /// The mission's commitments (AIGuide.Commit): exactly the units given go for the target, and nothing else has them.
    /// They are taken off every task force and front the campaign made, and each commitment gets a front of its own, on the
    /// offensive, aimed at its target (worth an HQ if the mission makes it one). The units still choose their way and
    /// their fights: the front only says where they are going (and AIGuide.StopValue makes every step there count).
    /// </summary>
    void ApplyCommitments() {
        commitFront.Clear();
        AIGuide g = AIGuide.Of(player);
        if (g == null || g.commits.Count == 0) return;
        HashSet<Unit> mine = new HashSet<Unit>();
        foreach (AIGuide.Commit c in g.commits) foreach (Unit u in c.units) if (u != null && u.owner == player && u.Strength > 0) mine.Add(u);
        if (mine.Count == 0) return;
        if (campaign != null) foreach (CampaignObjective o in campaign.objectives) o.units.RemoveAll(mine.Contains);
        foreach (Front f in fronts) f.assigned.RemoveAll(mine.Contains);
        if (releasedFronts != null) foreach (Front f in releasedFronts) f.assigned.RemoveAll(mine.Contains);
        foreach (AIGuide.Commit c in g.commits) {
            Front f = new Front { center = c.target, objectiveTile = c.target, posture = Posture.Aggressive, priority = 1e6f };
            f.objective = c.building != null && c.building.owner != player ? c.building : null;
            f.objectiveIsHQ = f.objective != null && map.WorthAnHQ(f.objective);
            f.objectiveValue = map.BoardStake;
            foreach (Unit u in c.units) if (mine.Contains(u) && !commitFront.ContainsKey(u)) { f.assigned.Add(u); commitFront[u] = f; }
            if (f.assigned.Count == 0) continue;
            fronts.Add(f);
            if (Trace != null) Trace("   commitment '" + c.name + "': " + f.assigned.Count + " units go for (" + c.target.x + "," + c.target.y + ")");
        }
    }
    List<Objective> objectives = new List<Objective>();
    /// <summary>This turn's group-plan steps (AIPlan), by unit, consumed as each unit acts.</summary>
    readonly Dictionary<Unit, PlanStep> planned = new Dictionary<Unit, PlanStep>();
    readonly HashSet<Unit> noAssist = new HashSet<Unit>();
    readonly List<PlanStep> planOrder = new List<PlanStep>();
    Dictionary<Unit, Objective> assignments = new Dictionary<Unit, Objective>();
    bool turnPrepared;

    /// <summary>Unit-turns that got a strategic-objective pull, and turns played. For the harness.</summary>
    public int objectivePulls, turnsPlayed;

    public HexTactica.AI.AIProfile Profile {
        get { return profile != null ? profile : HexTactica.AI.AIProfile.Default; }
    }

    void Start() {
        if (player == null) player = GetComponent<Player>();
    }

    /// <summary>
    /// Think on another thread (in the game; the headless harness always thinks in line). The AI
    /// plans on its own copy of the board (BoardView), so it never touches the real one while it
    /// thinks: the game keeps drawing, animating and answering clicks, and each decision is carried
    /// out on the main thread once it is ready. Off: every thought happens in the frame that asks.
    /// </summary>
#if UNITY_WEBGL && !UNITY_EDITOR
    public static bool ThinkOnThread = false;   // WebGL has no threads
#else
    public static bool ThinkOnThread = true;
#endif

    /// <summary>The headless harness: think each thought on a worker thread too, and run this on the calling thread while waiting (to check that thinking elsewhere changes nothing).</summary>
    public static bool HarnessThreads;
    public static System.Action WhileThinking;

    /// <summary>What one thought decided: the next unit to act and how, or that the turn is over.</summary>
    struct Thought { public Unit unit; public AIAction action; public bool endTurn; }

    enum Outcome { Did, NotDone, Held, TurnOver }

    Task<Thought> thinking;
    float thinkingSince;
    bool thinkingPrepares;

    /// <summary>Seconds the thought under way has been running, or -1 when none is (the AI is acting, or it is not its turn). For the screen (TurnBanner).</summary>
    public bool IsPlaying { get { return enabled; } }
    public bool FogFair { get { return Profile != null && Profile.fogFair; } }
    public float ThinkingFor { get { return thinking != null && !thinking.IsCompleted ? Time.unscaledTime - thinkingSince : -1f; } }
    int thinkingGeneration, generation;
    /// <summary>The last action changed the board: the next thought reads it again first (AIMap.RefreshAfterAction).</summary>
    bool refreshPending;

    void Update() {
        if (GameController.gc == null || GameController.gc.headless) return;
        if (GameController.gc.gameOver) return;
        if (GameController.Paused) return;   // a menu is open over the game
        if (ScenarioScript.HoldsPlay) return;   // a scenario's scene set off by the last action plays first
        if (LevelEditor.singleton != null &&
            (LevelEditor.singleton.editing || LevelEditor.singleton.unit_placement)) return;
        if (!GameController.gc.activePlayer.Equals(player)) { turnPrepared = false; Abandon(); MaybeSpeculate(); return; }
        // Our turn is over and waits for what is still playing on screen (GameController.EndTurnWhenStill).
        if (GameController.gc.EndTurnPending) return;
        // Strikes coming down on screen: nobody acts until the last has exploded (as the player at the screen waits).
        if (Strikes.Landing) return;

        // A thought under way: act on it once it is ready (the frame is free meanwhile).
        if (thinking != null) {
            if (!thinking.IsCompleted) return;
            Thought t;
            if (!Collect(out t)) return;
            // A scenario's script changed the board while it was being made: think again on the board as it is.
            if (TakeScriptChange(t.unit)) { Dispatch(); return; }
            Outcome o = Act(t, false);
            if (o == Outcome.NotDone) { Dispatch(); return; }   // nothing was done: the next unit thinks at once
            // Done all in fog (FogSettings.hiddenAiActionsAtOnce): nothing to watch, so the next unit thinks at once.
            if (o == Outcome.Did && !HexTactica.AI.AIExecutor.LastActionSeen) { Dispatch(); return; }
            timer = actionInterval;
            return;
        }

        // An action held back until a retreat it follows up on has played (see WaitsOnRetreat).
        if (holding) {
            if (WaitsOnRetreat(held) && animationWait < maxAnimationWait) { animationWait += Time.deltaTime; return; }
            animationWait = 0f;
            AIAction a = held; holding = false;
            if (TakeScriptChange(a.unit)) { Dispatch(); return; }
            Run(a.unit, a, false);
            timer = HexTactica.AI.AIExecutor.LastActionSeen ? actionInterval : 0f;
            return;
        }

        timer -= Time.deltaTime;
        if (timer > 0) return;
        timer = actionInterval;
        if (player == null || player.eliminated) return;
        TakeScriptChange();
        Dispatch();
    }

    /// <summary>Start the next thought (preparing the turn first, if it is new), on its own thread when ThinkOnThread.</summary>
    void Dispatch() {
        bool prepare = !turnPrepared;
        if (prepare) FogOfWar.Changed();
        bool refresh = refreshPending;
        refreshPending = false;
        BoardView v = NewView();   // made here, on the main thread: it reads the real board
        AIAssault.LoadShipKinds();  // likewise: it loads prefabs, which only the main thread may
        thinkingPrepares = prepare;
        thinkingGeneration = generation;
        thinkingSince = Time.unscaledTime;
        if (ThinkOnThread) thinking = Task.Run(() => Think(v, prepare, refresh));
        else thinking = Task.FromResult(Think(v, prepare, refresh));
    }

    /// <summary>
    /// Take a finished thought. False if it belongs to a turn that is gone (a board was loaded).
    /// A thought that failed is logged and thought again here, on the main thread, on a fresh copy
    /// of the board; if that fails too, the turn ends rather than the game hanging.
    /// </summary>
    bool Collect(out Thought t) {
        Task<Thought> job = thinking;
        thinking = null;
        t = default(Thought);
        if (thinkingGeneration != generation) return false;
        if (job.IsFaulted || job.IsCanceled) {
            Debug.LogException(job.Exception != null ? job.Exception.GetBaseException() : new System.Exception("AI thought cancelled"));
            try { t = Think(NewView(), !turnPrepared || thinkingPrepares, true); }
            catch (System.Exception e) { Debug.LogException(e); t = new Thought { endTurn = true }; }
        } else t = job.Result;
        if (thinkingPrepares) { turnPrepared = true; if (map != null) map.ClearAnnotations(); }
        return true;
    }

    /// <summary>Drop any thought under way (it is not this AI's turn any more, or a board was loaded).</summary>
    void Abandon() {
        if (thinking == null) return;
        thinking = null;
        generation++;
    }

    /// <summary>
    /// Advance the AI by one action. Returns false when the turn is finished. The harness drives it
    /// flat out (each thought in line, on a copy of the board, exactly as the game's thread does).
    /// </summary>
    public bool StepOnce(bool headless) {
        if (player == null || player.eliminated) return false;
        TakeScriptChange();
        while (true) {
            bool prepare = !turnPrepared;
            if (prepare) FogOfWar.Changed();
            bool refresh = refreshPending;
            refreshPending = false;
            BoardView v = NewView();
            Thought t;
            if (HarnessThreads) {
                Task<Thought> job = Task.Run(() => Think(v, prepare, refresh));
                while (!job.IsCompleted) { if (WhileThinking != null) WhileThinking(); }
                t = job.Result;
            } else t = Think(v, prepare, refresh);
            if (prepare) { turnPrepared = true; if (map != null) map.ClearAnnotations(); }
            Outcome o = Act(t, headless);
            if (o == Outcome.NotDone) continue;
            return o != Outcome.TurnOver && !GameController.gc.gameOver;
        }
    }

    /// <summary>
    /// One thought, on the copy of the board <paramref name="v"/> (any thread): prepare the turn if it
    /// is new, read the board again after the last action, then let the units in order decide until
    /// one has something to do.
    /// </summary>
    Thought Think(BoardView v, bool prepare, bool refresh) {
        // The supply solver's per-thread what-if settings are this thought's only (put back after: a thought redone on
        // the main thread must not leave them there).
        using (SupplyNetwork.AsPlayed())
        using (AIGuide.Use(guidance)) return ThinkInner(v, prepare, refresh);
    }

    Thought ThinkInner(BoardView v, bool prepare, bool refresh) {
        using (v.Enter()) {
            if (prepare) PrepareTurnOnBoard();
            // Each thought may run on another thread: the turn's thread-static settings go with it.
            ApplyTurnStatics();
            if (refresh && map != null) {
                long __f = AIPerf.Begin();
                map.RefreshAfterAction();
                AIPerf.End("act: board re-read (RefreshAfterAction)", __f);
            }
            decide:
            while (queue.Count > 0) {
                Unit unit = queue[0];
                queue.RemoveAt(0);
                if (unit == null || unit.Strength <= 0 || unit.tile == null) continue;
                if (!unit.active) continue;
                long __d = AIPerf.Begin();
                AIAction action = DecideFor(unit);
                AIPerf.End("decide: " + (unit.Hub != null ? "supply unit" : Transporting.IsTransport(unit) && unit.Firepower <= 1 ? "transport"
                    : unit.locomotion == Locomotion.Jet ? "jet" : unit.locomotion == Locomotion.Rotor ? "helicopter" : "fighting unit"), __d);
                action = KeepLinks(action);
                action = SupplyStaysAboard(unit, action);
                action = OffFacilities(action);
                action = Guided(action);
                // Never an attack that deals nothing: move to the tile it would fire from, or hold.
                if ((action.kind == AIActionKind.Attack || action.kind == AIActionKind.MoveAndAttack) && action.target != null && action.target.tile != null) {
                    HexTile from = action.kind == AIActionKind.MoveAndAttack && action.destination != null ? action.destination : unit.tile;
                    if (Unit.calculateDamage(unit, action.target, action.target.tile, 0) <= 0)
                        action = from != unit.tile ? AIAction.Move(unit, from, action.score, "no damage to " + action.target.name.Replace("(Clone)", "") + ": moves, does not attack")
                                                    : AIAction.Wait(unit, "no damage to " + action.target.name.Replace("(Clone)", "") + ": holds");
                }
                // No hopping on and off: a transport that has not moved this turn does not put down a rider that got
                // in this turn (a Grunt walked into a Recon and was put down beside it: a tile more than it could walk).
                if (action.kind == AIActionKind.Unload && action.unit != null && action.unit != action.target && action.target != null && boardedThisTurn.Contains(action.target) && !transportMoved.Contains(action.unit) && turnStart.ContainsKey(action.unit) && turnStart[action.unit] == action.unit.tile && (action.destination == null || action.destination == action.unit.tile))
                    action = AIAction.Wait(action.unit, "no hop off: " + action.target.name.Replace("(Clone)", "") + " got in this turn and the transport has not moved");
                // Aboard and nothing to do but ride: the turn is not spent. The unit is set aside,
                // still fresh, and decides again if its transport puts it down this turn (Run).
                if (unit.trasnporter != null && action.kind == AIActionKind.Wait) {
                    if (onDecision != null) onDecision(unit, action, false);
                    if (Trace != null) Trace("   " + player.personal_name + " " + unit.name.Replace("(Clone)", "") + ": aboard, decides again if put down — " + action.reason);
                    continue;
                }
                // Waiting: the first time, set aside to decide again once everything else has moved (what it
                // waits on — a supply unit, a rider, a gap — may have come about); waiting again, it skips its turn.
                if (action.kind == AIActionKind.Wait && unit.trasnporter == null && !waitedOnce.Contains(unit)) {
                    waitedOnce.Add(unit); SetAside(unit);
                    if (Trace != null) Trace("   " + player.personal_name + " " + unit.name.Replace("(Clone)", "") + D(unit.tile) + ": would wait (" + action.reason + "): decides again after the rest");
                    continue;
                }
                // Artillery placed first to fire that would do anything else: set aside, it decides
                // again after the line has moved (it moved ahead of the line, onto ground the line had not yet taken).
                if (firesFirst.Contains(unit) && action.kind != AIActionKind.Attack && action.kind != AIActionKind.MoveAndAttack && unit.trasnporter == null && !waitedOnce.Contains(unit)) {
                    waitedOnce.Add(unit); SetAside(unit);
                    if (Trace != null) Trace("   " + player.personal_name + " " + unit.name.Replace("(Clone)", "") + D(unit.tile) + ": artillery first to fire would " + action.kind + " (" + action.reason + "): decides again after the rest");
                    continue;
                }
                return new Thought { unit = unit, action = action };
            }
            // Everything else has moved: those that would have waited decide again.
            if (waitLater.Count > 0) {
                queue.AddRange(waitLater); waitLater.Clear();
                goto decide;
            }
            return new Thought { endTurn = true };
        }
    }

    /// <summary>
    /// A transport carrying supply units (profile.hubLinkPenalty) does not move, or put one down,
    /// where fewer of our supply units would be connected than now: it is kept where it is.
    /// Aboard, a supply unit links while its transport is within a move of supplied ground, so the
    /// root of a whole network could ride in a truck — and a truck that put it down one tile off
    /// supplied ground, or drove off with it, cut off every supply unit beyond it.
    /// Worked out on the thinking copy of the board (the transport moved there and put back).
    /// </summary>
    /// <summary>
    /// A move that would end on one of our facilities that can build (a walking supply unit's step, any
    /// planner's) ends instead on the tile it can reach this turn nearest that one; if there is none, it stands as it was.
    /// </summary>
    AIAction OffFacilities(AIAction a) {
        if (a.kind != AIActionKind.Move || a.unit == null || a.unit.tile == null || a.destination == null) return a;
        Unit u = a.unit;
        if (!AIAir.BlocksBuildSlot(u, a.destination, map)) return a;
        MoveField f = AIPath.ThisTurn(u);
        HexTile best = null; int bd = int.MaxValue;
        foreach (HexTile t in f.Tiles) {
            if (t == a.destination || !f.ReachableThisTurn(t) || !AIPath.CanFinishTurnOn(u, t) || !AIAir.MayEndOn(u, t, map)) continue;
            int d = t.Distance(a.destination);
            if (d < bd || (d == bd && best != null && CombatMath.CompareTiles(t, best) < 0)) { bd = d; best = t; }
        }
        AIPath.Release(f);
        if (best == null) return a;
        if (best == u.tile) return AIAction.Wait(u, a.reason + "; not onto our facility at " + a.destination.x + "," + a.destination.y);
        return AIAction.Move(u, best, a.score, a.reason + "; not onto our facility at " + a.destination.x + "," + a.destination.y);
    }

    /// <summary>
    /// The mission's guidance has the last word on a decision, whichever planner made it (AIGuide; the tactical choice
    /// already keeps to it, but a transport's ride, a supply run or a group plan may not): no shot at what it ignores or
    /// into ground it may not fire into, no move, unload or boarding onto no-go ground, nor onto a building it ignores
    /// that it could take; and a unit left standing in a no-go zone, or on such a building, steps out of it instead.
    /// </summary>
    AIAction Guided(AIAction a) {
        AIGuide g = AIGuide.Of(player);
        if (g == null || a.unit == null || a.unit.tile == null) return a;
        Unit u = a.unit;
        string tag = " (the mission's guidance)";
        switch (a.kind) {
            case AIActionKind.Attack:
                if (AIGuide.BarsFire(u, a.target)) a = AIAction.Wait(u, a.reason + "; no shot at " + Name(a.target) + tag);
                break;
            case AIActionKind.MoveAndAttack:
                if (AIGuide.BarsFire(u, a.target)) a = a.destination != null && a.destination != u.tile ? AIAction.Move(u, a.destination, a.score, a.reason + "; no shot at " + Name(a.target) + tag) : AIAction.Wait(u, a.reason + "; no shot at " + Name(a.target) + tag);
                break;
            case AIActionKind.StrikeTile:
                if (a.destination != null && (g.NoFireAt(a.destination) || (g.HasIgnore && StrikeHitsIgnored(u, a.destination, g)))) a = AIAction.Wait(u, a.reason + "; no strike there" + tag);
                break;
            case AIActionKind.Unload: {
                HexTile anchor = a.via ?? u.tile;
                if (g.InNoGo(a.destination) || (anchor != u.tile && AIGuide.BarsStop(u, anchor)) || (a.target != null && a.destination != null && AIGuide.BarsStop(a.target, a.destination)))
                    a = AIAction.Wait(u, a.reason + "; not onto no-go ground" + tag);
                break;
            }
            case AIActionKind.Load:
                if (a.transport != null && a.transport.tile != null && g.InNoGo(a.transport.tile) && !g.InNoGo(u.tile)) a = AIAction.Wait(u, a.reason + "; its transport is on no-go ground" + tag);
                break;
        }
        if ((a.kind == AIActionKind.Move || a.kind == AIActionKind.MoveAndAttack) && a.destination != null && a.destination != u.tile && AIGuide.BarsStop(u, a.destination)) {
            HexTile to = Nearest(u, a.destination, g);
            a = to == null || to == u.tile ? AIAction.Wait(u, a.reason + "; not onto (" + a.destination.x + "," + a.destination.y + ")" + tag)
                                           : AIAction.Move(u, to, a.score, a.reason + "; not onto (" + a.destination.x + "," + a.destination.y + "), as near as it may" + tag);
        }
        // Left where it may not stay: inside a no-go zone, or on a building it ignores and would go on taking.
        bool stuckIn = g.InNoGo(u.tile) || (u.tile.building != null && u.tile.building.owner != player && Building.CanCapture(u) && g.IgnoresBuilding(u.tile.building));
        if (stuckIn && u.trasnporter == null && (a.kind == AIActionKind.Wait || a.kind == AIActionKind.Capture || a.kind == AIActionKind.Attack)) {
            HexTile to = Nearest(u, null, g);
            if (to != null && to != u.tile) a = a.kind == AIActionKind.Attack && u.moveAndAttack && CanFireFrom(u, to, a.target)
                ? AIAction.MoveStrike(u, to, a.target, a.score, a.reason + "; steps out first" + tag)
                : AIAction.Move(u, to, a.score, a.reason + "; steps out" + tag);
        }
        return a;
    }

    static string Name(Unit u) { return u == null ? "-" : u.name.Replace("(Clone)", ""); }

    static bool CanFireFrom(Unit u, HexTile from, Unit target) {
        return target != null && target.tile != null && CombatMath.InFireRange(u, from, target.tile, target) && u.CanAttack(from);
    }

    static bool StrikeHitsIgnored(Unit u, HexTile aim, AIGuide g) {
        foreach (StrikeHit h in Strikes.Preview(u, u.tile, aim, u.owner)) if (g.Ignores(h.unit)) return true;
        return aim.building != null && g.IgnoresBuilding(aim.building);
    }

    /// <summary>
    /// The tile <paramref name="u"/> can end on this turn nearest <paramref name="near"/> (null: nearest where it stands)
    /// that the guidance allows, the shallowest in a no-go zone it is leaving first; null if none.
    /// </summary>
    HexTile Nearest(Unit u, HexTile near, AIGuide g) {
        MoveField f = map.ReachThisTurn(u);
        HexTile best = null; int bd = int.MaxValue;
        HexTile from = near ?? u.tile;
        foreach (HexTile t in f.Tiles) {
            if (!f.ReachableThisTurn(t) || (t != u.tile && !AIPath.CanFinishTurnOn(u, t)) || !AIAir.MayEndOn(u, t, map)) continue;
            if (t.building != null && t.building.owner != player && Building.CanCapture(u) && g.IgnoresBuilding(t.building)) continue;
            int d = g.Depth(t) * 1000 + t.Distance(from);
            if (d < bd || (d == bd && best != null && CombatMath.Precedes(t, best))) { bd = d; best = t; }
        }
        return best;
    }

    AIAction KeepLinks(AIAction a) {
        if (Profile.hubLinkPenalty <= 0f || a.unit == null || a.unit.tile == null) return a;
        if (a.kind != AIActionKind.Unload && a.kind != AIActionKind.Move && a.kind != AIActionKind.MoveAndAttack) return a;
        Unit tr = a.unit;
        bool carriesHub = false;
        foreach (Unit c in tr.transported) if (c != null && c.Hub != null && !c.Hub.producer) carriesHub = true;
        if (!carriesHub) return a;
        // Under the logistics only supply units with a duty are kept connected (AILogistics.duty): a tail
        // supplying nothing held a loaded truck where it stood for eight turns.
        if (logistics != null) {
            Dictionary<SupplyPoint, HexTile> mv = new Dictionary<SupplyPoint, HexTile>();
            HexTile dest = a.kind == AIActionKind.Unload ? (a.via ?? tr.tile) : a.destination;
            foreach (Unit c in tr.transported) if (c != null && c.Hub != null && dest != null) mv[c.Hub] = dest;
            if (a.kind == AIActionKind.Unload && a.target != null && a.target.Hub != null && a.destination != null) mv[a.target.Hub] = a.destination;
            // Those still aboard at the destination are linked as cargo is (within the truck's move of supplied
            // ground), not as if set down there: the chain's leap was planned that way.
            Dictionary<SupplyPoint, Unit> aboard = new Dictionary<SupplyPoint, Unit>();
            foreach (Unit c in tr.transported) if (c != null && c.Hub != null && !(a.kind == AIActionKind.Unload && a.target == c)) aboard[c.Hub] = tr;
            Dictionary<SupplyPoint, Unit> wasAboard = SupplyNetwork.PlannedAboard;
            SupplyNetwork.PlannedAboard = aboard;
            int lost;
            try { lost = AISupplyChain.Harm(mv, map); }
            finally { SupplyNetwork.PlannedAboard = wasAboard; }
            return lost <= 0 ? a : AIAction.Wait(tr, a.reason + "; held: that would cut off " + lost + " supply units with a duty");
        }
        int before = Connected(SupplyNetwork.SolveMoved(player, new Dictionary<SupplyPoint, HexTile>()));
        HexTile from = tr.tile;
        HexTile to = a.kind == AIActionKind.Unload ? (a.via ?? from) : a.destination;
        Dictionary<SupplyPoint, HexTile> moved = new Dictionary<SupplyPoint, HexTile>();
        if (a.kind == AIActionKind.Unload && a.target != null && a.target.Hub != null && a.destination != null) moved[a.target.Hub] = a.destination;
        int after;
        bool shift = to != null && to != from && to.occupier == null;
        if (shift) { from.occupier = null; to.occupier = tr; tr.tile = to; foreach (Unit c in tr.transported) if (c != null) c.tile = to; }
        try { after = Connected(SupplyNetwork.SolveMoved(player, moved)); }
        finally { if (shift) { to.occupier = null; tr.tile = from; from.occupier = tr; foreach (Unit c in tr.transported) if (c != null) c.tile = from; } }
        if (after >= before) return a;
        return AIAction.Wait(tr, a.reason + "; held: that would cut off " + (before - after) + " supply units");
    }

    int Connected(SupplyNetwork.Result r) {
        int n = 0;
        foreach (Unit u in player.units) if (u != null && u.Hub != null && !u.Hub.producer && u.tile != null && r.connectedHubs.Contains(u.Hub)) n++;
        return n;
    }

    /// <summary>Carry out a thought on the real board (main thread).</summary>
    Outcome Act(Thought t, bool headless) {
        using (AIGuide.Use(guidance)) return ActInner(t, headless);
    }

    Outcome ActInner(Thought t, bool headless) {
        if (t.endTurn) {
            using (NewView().Enter()) {
                // With the campaign's logistics, supply and transports are bought on the fronts' pressure (AIProduction).
                long __p = HexTactica.AI.AIPerf.Begin();
                if (logistics == null) BuySupply();
                if (map != null) {
                    SetReserveDemand();
                    AIProduction.GroundOf = (System.Func<Unit, HexTile>)GroundOf;
                    List<Unit> bought = AIProduction.Buy(player, map, Profile, Trace, logistics);
                    AIProduction.ReserveRally = null; AIProduction.ReserveShort = 0f; AIProduction.GroundOf = null;
                    if (AIProduction.ReserveBought != null) { foreach (Unit u in AIProduction.ReserveBought) if (u != null) HexTactica.AI.AICampaign.ReserveHeld.Add(u); AIProduction.ReserveBought.Clear(); }
                    if (onBuy != null) foreach (Unit u in bought) onBuy(u);
                }
                HexTactica.AI.AIPerf.End("production (main thread, end of turn)", __p);
            }
            EndTurn();
            return Outcome.TurnOver;
        }
        Unit unit = t.unit;
        if (unit == null || unit.Strength <= 0 || unit.tile == null) return Outcome.NotDone;
        GameController.gc.activeUnit = unit;
        // Following up on a unit still sliding back from a retreat (shooting it, or moving onto
        // the tile it is leaving): wait for the slide to show first. Anything else goes ahead.
        if (!headless && holdForRetreats && WaitsOnRetreat(t.action)) { held = t.action; held.unit = unit; holding = true; animationWait = 0f; return Outcome.Held; }
        bool did = Run(unit, t.action, headless);
        if (GameController.gc.gameOver) return Outcome.TurnOver;
        return did ? Outcome.Did : Outcome.NotDone;
    }

    /// <summary>An action decided but held until a retreat it follows up on has played.</summary>
    AIAction held;
    bool holding;

    /// <summary>
    /// Does <paramref name="a"/> follow up on a retreat still playing on screen: fire at a unit
    /// that is sliding back, or move onto (or through the end of) the tile it is leaving?
    /// </summary>
    static bool WaitsOnRetreat(AIAction a) {
        if (a.target != null && a.target.RetreatPlaying) return true;
        if (a.destination != null && UnitController.uc != null)
            foreach (Unit x in UnitController.uc.units)
                if (x != null && x.RetreatPlaying && (x.retreatFrom == a.destination || x.tile == a.destination)) return true;
        return false;
    }

    /// <summary>Carry out one decided action, with the bookkeeping after it. True if it did something.</summary>
    bool Run(Unit unit, AIAction action, bool headless) {
        using (AIGuide.Use(guidance)) return RunInner(unit, action, headless);
    }

    bool RunInner(Unit unit, AIAction action, bool headless) {
        {
            long __x = AIPerf.Begin();
            HexTile wasAt = unit.tile;
            bool did = HexTactica.AI.AIExecutor.Execute(action, map, headless);
            // A fighting unit's turn, for what its kind is worth to buy — held up for want of a lift or supply,
            // or did something for the front.
            if (action.unit == unit && unit.Hub == null && unit.Firepower > 0 && !(Transporting.IsTransport(unit) && unit.Firepower <= 1) && !LocomotionRules.IsAirborne(unit.locomotion) && !LocomotionRules.IsNaval(unit.locomotion) && unit.tile != null && moraleNoted.Add(unit)) {
                bool helped = did && (action.kind == AIActionKind.Attack || action.kind == AIActionKind.MoveAndAttack || action.kind == AIActionKind.Capture);
                bool stuck = false;
                if (!helped && unit.trasnporter == null) {
                    HexTile g = GroundOf(unit);
                    stuck = (g != null && map.AcrossWater(unit.tile, g)) || map.SupplyDepth(unit.tile) <= 0;
                }
                HexTactica.AI.AIProduction.NoteTurn(player, unit, stuck, helped);
            }
            // A rider that got off by itself (its transport had already moved): getting off costs nothing, it still acts.
            bool selfDrop = did && action.kind == AIActionKind.Unload && action.target == unit && action.unit != unit;
            AIPerf.End("act: execute", __x);
            // Cargo put down that has not acted this turn: it decides next, from where it landed
            // (getting off costs nothing: it moves, attacks or captures as any fresh unit would).
            // Put down this turn: it does not get back in this turn (it was put down to strike).
            if (did && action.kind == AIActionKind.Unload && action.target != null) putDownThisTurn.Add(action.target);
            if (did && action.kind == AIActionKind.Load && action.unit != null) {
                boardedThisTurn.Add(action.unit);
                // Into a supply transport's spare seat: the ride it got in for, as planned now (kept for its supply unit later).
                Unit into = action.transport;
                if (into != null && action.unit.Hub == null && into.transported.Exists(c => c != null && c.Hub != null)) {
                    HexTile to; bool has = SupplyGoing().TryGetValue(into, out to) && to != null;
                    if (has) riderRide[into] = to;
                    if (Trace != null) Trace("   rider into supply transport at (" + into.tile.x + "," + into.tile.y + "): planned ride " + (has ? "(" + to.x + "," + to.y + ")" : "none"));
                }
            }
            if (did && (action.kind == AIActionKind.Move || action.kind == AIActionKind.MoveAndAttack || action.kind == AIActionKind.Unload) && action.unit != null && Transporting.IsTransport(action.unit) && action.unit.tile != null && turnStart.ContainsKey(action.unit) && turnStart[action.unit] != action.unit.tile) transportMoved.Add(action.unit);
            // A transport with riders has acted: its riders decide next (they get off to strike, at the front line, or ride on).
            if (did && action.unit != null && Transporting.IsTransport(action.unit) && action.unit.tile != null) {
                List<Unit> still = AIAssault.Riders(action.unit);
                for (int i = still.Count - 1; i >= 0; i--) {
                    Unit r = still[i];
                    if (r == null || !r.active || r == action.target) continue;
                    queue.Remove(r); queue.Insert(0, r);
                }
            }
            if (did && action.kind == AIActionKind.Unload && action.target != null && action.target.active && action.target.trasnporter == null && action.target.tile != null) {
                // (Already further down the queue, as riders are: it is moved up, so nothing acts between its landing and its move.)
                queue.Remove(action.target);
                queue.Insert(0, action.target);
            }
            if (did) {
                // Any action can change what every other unit can reach, where supply
                // flows, and who the enemy can fire on: a tile was vacated or filled, a unit
                // died in a corridor, a hub moved. Conflict and distress are recomputed too.
                long __f = AIPerf.Begin();
                if (selfDrop) { GameController.gc.activeUnit = null; FogOfWar.Refresh(); GameController.RecalculateThreat(); }
                else unit.FinishActive();
                AIPerf.End("act: FinishActive (threat, resupply)", __f);
                // The next thought reads the board again first (on its own copy).
                refreshPending = true;
                // The game's supply borders and alarms read the published supply: the AI's thoughts
                // publish only into their copies, so publish the real fields after its action.
                // (FinishActive already does so in play; a rider that got off by itself did not go through it.)
                if (!headless && selfDrop && GameController.gc != null) foreach (Player p in GameController.gc.players) if (p != null) p.Resupply();
            }

            Annotate(unit, action);
            if (onDecision != null) onDecision(unit, action, did);
            if (Trace != null)
                Trace("   " + player.personal_name + " " + unit.name.Replace("(Clone)", "") + (wasAt != null ? " (" + wasAt.x + "," + wasAt.y + ")" + (unit.tile != null && unit.tile != wasAt ? "->(" + unit.tile.x + "," + unit.tile.y + ")" : "") : "") + ": " + action.kind + (did ? "" : " (not executed)") + " — " + action.reason);

            // A unit that waited changed nothing, so there is nothing to recalculate.
            // (A rider that got off by itself has not spent its turn: getting off costs nothing, and it acts next.)
            if (!selfDrop) unit.active = false;
            if (!did) GameController.gc.activeUnit = null;
            return did;
        }
    }

    /// <summary>The supply chain as planned at the start of this turn.</summary>
    AISupplyChain.Plan chainPlan;
    public AISupplyChain.Plan CurrentChain { get { return chainPlan; } }
    /// <summary>Called when the AI buys a unit: the unit and where.</summary>
    public System.Action<Unit> onBuy;

    /// <summary>
    /// At the end of the turn, if supply was stretched this turn (the tree: every
    /// supply unit has a link and fighting units are still out of supply; the chain: no link could
    /// move up, and none was waiting on the army), buy a supply unit at our HQ when we can afford
    /// one — never on a tile reserved for a landing.
    /// </summary>
    void BuySupply() {
        bool stretched = chainPlan != null && chainPlan.short_;
        if (!stretched || map == null) return;
        Building hq = GameController.HQOf(player);
        if (hq == null || BuildingController.bc == null || hq.buildable == null) return;
        Unit pick = null;
        foreach (Unit b in hq.Offered(player)) {
            if (b == null) continue;
            SupplyPoint sp = b.Hub;
            if (sp == null || sp.producer || LocomotionRules.NeedsBase(b.locomotion) || !hq.CanBuild(b)) continue;
            if (pick == null || b.cost < pick.cost) pick = b;
        }
        if (pick == null || player.money < pick.cost) { if (Trace != null) Trace("   no supply bought: " + (pick == null ? "the HQ builds none" : "money " + player.money + " of " + pick.cost)); return; }
        AIMap m = map;
        Unit made;
        using (BoardView.Outside()) made = BuildingController.bc.Produce(hq, pick, t => AIAir.MayBuildOn(t, m));
        if (made != null && made.tile != null) made.tile.occupier = made;
        if (made == null) { if (Trace != null) Trace("   no supply bought: no free tile at the HQ"); return; }
        if (onBuy != null) onBuy(made);
        if (Trace != null) Trace("   " + player.personal_name + " buys " + pick.name.Replace("(Clone)", "") + " at the HQ: the supply chain is stretched (" + (chainPlan.ToString()) + ")");
    }

    /// <summary>
    /// A scenario's script changed the board outside any side's action (units made, given or taken away, destroyed,
    /// ground or buildings changed). Taken in between thoughts (<see cref="TakeScriptChange"/>): a thought under way
    /// runs on (it may be using this turn's queue on its thread) and, made on the board as it was, is set aside when it
    /// comes in: its unit goes back to the front of the queue and decides again on the board as it is now.
    /// </summary>
    public void BoardChangedByScript() { scriptChanged = true; }

    bool scriptChanged;

    /// <summary>
    /// The board changed under this turn (BoardChangedByScript): read again before the next thought; units no longer
    /// ours leave the queue, and units that became ours and can still act this turn (given or made by the script) join
    /// it at the end, so they play this turn. Main thread, no thought under way. True if there was a change.
    /// </summary>
    bool TakeScriptChange(Unit putBack = null) {
        if (!scriptChanged) return false;
        scriptChanged = false;
        if (!turnPrepared) return true;   // the turn is not prepared yet: it will read the board as it is
        refreshPending = true;
        // (Units the script ordered, or marked as having used their turn, are done too.)
        queue.RemoveAll(u => u == null || u.owner != player || !u.active);
        if (putBack != null && putBack.owner == player && putBack.active && putBack.tile != null && putBack.Strength > 0 && !queue.Contains(putBack)) queue.Insert(0, putBack);
        foreach (Unit u in player.units) {
            if (u == null || !u.active || u.tile == null || u.Strength <= 0 || queue.Contains(u)) continue;
            queue.Add(u);
            if (!turnStart.ContainsKey(u)) turnStart[u] = u.tile;
        }
        return true;
    }

    /// <summary>Forget the turn in progress and everything remembered between turns: a new board was loaded.</summary>
    public void ResetTurn() {
        Abandon();
        scriptChanged = false;
        refreshPending = false;
        turnPrepared = false;
        holding = false;
        queue.Clear();
        intents.Clear();
        postureMemory.Clear();
        assaultMemory.Clear();
        timer = actionInterval;
    }

    /// <summary>Run the whole turn without pacing. Used by the harness.</summary>
    public void PlayWholeTurn() {
        int guard = 0;
        while (StepOnce(true) && guard++ < 4096) { }
        if (guard >= 4096) UnityEngine.Debug.LogWarning("AIPlayer: turn guard tripped");
    }

    /// <summary>
    /// Fog of war, playing by it: every decision is made on the board as this
    /// side knows it — enemies it does not see are off the board, those seen lately stand where they
    /// were last seen (FogOfWar.Conceal). Actions are carried out on the real board, outside it.
    /// </summary>
    /// <summary>
    /// The board this AI thinks on, copied now (main thread): as this side knows it under fog of war
    ///, else as it is. Its simulations change only the copy.
    /// </summary>
    /// <summary>Fighting units an empty transport has set out to fetch this turn (AIAssault.Fetch): one transport each.</summary>
    readonly HashSet<Unit> soughtRiders = new HashSet<Unit>();
    /// <summary>This turn's transports earmarked for supply (AIAssault.SupplyTransports).</summary>
    HashSet<Unit> supplyTransports = new HashSet<Unit>();
    /// <summary>Units that would have waited this turn, and those set aside to decide again after the rest.</summary>
    readonly HashSet<Unit> waitedOnce = new HashSet<Unit>();
    readonly List<Unit> waitLater = new List<Unit>();
    /// <summary>Artillery with a target in range when the turn's order was made.</summary>
    readonly HashSet<Unit> firesFirst = new HashSet<Unit>();
    /// <summary>Units put down from a transport this turn: they do not get back in until next turn.</summary>
    readonly HashSet<Unit> putDownThisTurn = new HashSet<Unit>();
    /// <summary>Riders that got in this turn, transports that have moved this turn, and where each unit began it.</summary>
    readonly HashSet<Unit> boardedThisTurn = new HashSet<Unit>(), transportMoved = new HashSet<Unit>(), moraleNoted = new HashSet<Unit>();
    /// <summary>Where each supply transport was to go when a rider got into its spare seat this turn.</summary>
    readonly Dictionary<Unit, HexTile> riderRide = new Dictionary<Unit, HexTile>();
    /// <summary>Where a supply unit that got into a transport instead of walking was walking to (SupplyBoards): its transport takes it that way.</summary>
    readonly Dictionary<Unit, HexTile> boardIntent = new Dictionary<Unit, HexTile>();
    /// <summary>The routes the transports published this turn (AITransportRoutes, AIFixes.Routes); empty: none.</summary>
    readonly Dictionary<Unit, AITransportRoutes.Route> routes = new Dictionary<Unit, AITransportRoutes.Route>();
    /// <summary>The ghost plan of each supply unit that planned a ride this turn (PlanGhosts): where, and what it is worth to the supply.</summary>
    readonly Dictionary<Unit, TransportPlan> ghostPlans = new Dictionary<Unit, TransportPlan>();
    /// <summary>The goal each rider got in for this turn (AIAssault.Board's ground): judged against it when let out.</summary>
    readonly Dictionary<Unit, HexTile> riderGoal = new Dictionary<Unit, HexTile>();
    readonly Dictionary<Unit, HexTile> turnStart = new Dictionary<Unit, HexTile>();

    /// <summary>Where each ship crossing with troops is taking them (sea lift), kept from turn to turn until they are ashore.</summary>
    readonly Dictionary<Unit, HexTile> crossing = new Dictionary<Unit, HexTile>();

    /// <summary>The units that move after everyone on foot this turn (TurnOrder steps 4 to 7): a unit set aside to decide again goes back in before them.</summary>
    readonly HashSet<Unit> afterFoot = new HashSet<Unit>();

    /// <summary>
    /// The turn order, each step keeping the order the units already had (coordinated plans
    /// first, the supply chain's order):
    ///   1. artillery that can fire (one that then would not is put back in at the end of 3);
    ///   2. full transports;
    ///   3. the riders of those, every other unit on foot, artillery with nothing in range, and supply units that are not
    ///      links of the logistics chain;
    ///   4. transports with room that carry someone: everyone who gets in this turn is in before they go;
    ///   5. the chain's supply units; then the transports chosen for supply (one a supply unit rides, its chain truck, the
    ///      ride its plan takes, the ship it is to cross in), empty or not, once every supply unit has decided;
    ///   then empty transports nobody chose: after 5, whose supply units choose their transport only as they decide;
    ///   6. the riders of the transports that moved in 4: out if they can strike, reach their goal, or are safer off;
    ///   7. aircraft landing this turn.
    /// (8, buying, is at the end of the turn.)
    /// </summary>
    void TurnOrder() {
        List<Unit> landing = new List<Unit>();
        foreach (AIAir.Landing l in map.landings.Values) if (l.turn == 1 && queue.Contains(l.unit)) landing.Add(l.unit);
        landing.Sort(AIMap.CompareUnits);
        HashSet<SupplyPoint> chain = new HashSet<SupplyPoint>();
        if (logistics != null) foreach (SupplyPoint h in logistics.chainOf.Keys) chain.Add(h);
        if (chainPlan != null) foreach (SupplyPoint h in chainPlan.links.Keys) chain.Add(h);
        // The transport each supply unit has chosen: the one it is aboard, its chain truck, the ship it is to cross in.
        Dictionary<Unit, Unit> truckOf = new Dictionary<Unit, Unit>();   // supply unit -> transport
        HashSet<Unit> forSupply = new HashSet<Unit>();
        foreach (Unit u in queue) {
            SupplyPoint h = u.Hub;
            if (h == null || h.producer) continue;
            Unit t = null;
            HexTactica.AI.AILogistics.Ride ride;
            Unit alongShip;
            if (u.trasnporter != null) t = u.trasnporter;
            else if (u.trasnporter == null && logistics != null && logistics.alongs.TryGetValue(h, out alongShip) && alongShip != null) t = alongShip;
            else if (logistics != null && logistics.chainTrucks.TryGetValue(h, out t) && t != null) { }
            else if (logistics != null && logistics.rides.TryGetValue(h, out ride) && ride.truck != null) t = ride.truck;
            else if (u.trasnporter == null && ghostRides.TryGetValue(u, out t) && t != null) { }

            // (One with troops aboard is on their ride: the supply unit may take a spare seat, but it does not make it its own.)
            if (t != null && queue.Contains(t) && !forSupply.Contains(t)) { truckOf[u] = t; forSupply.Add(t); }
        }
        // Chosen for supply: riders may take only a seat the supply unit leaves free (AIAssault.Board, SpareSlot).
        foreach (Unit t in forSupply) if (!AIAssault.SeaLiftShip(t, map)) supplyTransports.Add(t);
        // Others chosen for supply this turn without a supply unit matched to them yet: with the chain, at the end of 5.
        List<Unit> supplyTrucks = new List<Unit>();
        foreach (Unit t in queue)
            if (Transporting.IsTransport(t) && t.Firepower <= 1 && !forSupply.Contains(t) && !AIAssault.SeaLiftShip(t, map) && (supplyTransports.Contains(t) || IsLogisticsTruck(t) || AIAssault.CarriesHub(t))) supplyTrucks.Add(t);

        List<Unit> s1 = new List<Unit>(), s2 = new List<Unit>(), s3 = new List<Unit>(), s4 = new List<Unit>(), s5 = new List<Unit>(), s6 = new List<Unit>();
        HashSet<Unit> placed = new HashSet<Unit>(landing);
        foreach (Unit t in supplyTrucks) placed.Add(t);
        foreach (Unit t in forSupply) placed.Add(t);
        System.Func<Unit, bool> carrier = t => Transporting.IsTransport(t) && t.Firepower <= 1;
        // 2 and 4: transports not chosen for supply, by whether they are full.
        foreach (Unit t in queue) {
            if (placed.Contains(t) || !carrier(t) || t.trasnporter != null) continue;
            (Transporting.FreeWeight(t) <= 0 ? s2 : s4).Add(t); placed.Add(t);
        }
        // Riders: of a full transport in 3 (first), of one with room in 6, of a supply transport straight after it.
        List<Unit> riders3 = new List<Unit>();
        foreach (Unit u in queue) {
            if (placed.Contains(u) || u.trasnporter == null) continue;
            if (s2.Contains(u.trasnporter)) { riders3.Add(u); placed.Add(u); }
            else if (s4.Contains(u.trasnporter)) { s6.Add(u); placed.Add(u); }
        }
        // 1: artillery that can fire, on foot.
        foreach (Unit u in queue) if (!placed.Contains(u) && u.trasnporter == null && firesFirst.Contains(u)) { s1.Add(u); placed.Add(u); }
        // 3 and 5: the rest. Supply units: in 3 if they are not links of the chain, else in 5; the transports chosen for
        // supply (and their riders) after every supply unit has decided — after its own, and while another may still take
        // one (a supply unit's choice is made only as it decides: the plan at the start of the turn is a guess).
        List<Unit> s5t = new List<Unit>();
        System.Action<Unit> truckAfter = t => {
            if (s5t.Contains(t)) return;
            s5t.Add(t);
            foreach (Unit r in queue) if (r.trasnporter == t && !placed.Contains(r)) { s5t.Add(r); placed.Add(r); }
        };
        s3.AddRange(riders3);
        foreach (Unit u in queue) {
            if (placed.Contains(u)) continue;
            SupplyPoint h = u.Hub;
            if (h != null && !h.producer && chain.Contains(h)) continue;   // 5
            s3.Add(u); placed.Add(u);
        }
        foreach (Unit u in queue) if (!placed.Contains(u) && u.Hub != null && !u.Hub.producer) { s5.Add(u); placed.Add(u); }
        foreach (Unit u in queue) { Unit t; if (truckOf.TryGetValue(u, out t)) truckAfter(t); }
        foreach (Unit t in supplyTrucks) truckAfter(t);
        s5.AddRange(s5t);
        foreach (Unit u in queue) if (!placed.Contains(u)) { s3.Add(u); placed.Add(u); }   // anything left over: with everyone
        // Supply ships first among those in 3: ships coming to them to be restocked go to where they end up (AIAir.Refit).
        List<Unit> tenders = s3.FindAll(Player.IsSupplyShip);
        foreach (Unit t in tenders) s3.Remove(t);
        s3.InsertRange(0, tenders);

        // Empty transports nobody has chosen yet: after the chain's supply units (5), which choose their transport only when
        // they decide (one gone at 4 could not carry them). Anyone who gets into one in 3 rides it from there.
        List<Unit> empties = s4.FindAll(t => t.transported.Count == 0);
        foreach (Unit t in empties) s4.Remove(t);
        List<Unit> order = new List<Unit>();
        order.AddRange(s1); order.AddRange(s2); order.AddRange(s3); order.AddRange(s4); order.AddRange(s5); order.AddRange(empties); order.AddRange(s6); order.AddRange(landing);
        afterFoot.Clear();
        foreach (Unit u in s4) afterFoot.Add(u); foreach (Unit u in s5) afterFoot.Add(u); foreach (Unit u in empties) afterFoot.Add(u); foreach (Unit u in s6) afterFoot.Add(u); foreach (Unit u in landing) afterFoot.Add(u);
        queue.Clear(); queue.AddRange(order);
        if (Trace != null) Trace("   turn order by steps: 1 [" + Names(s1) + "] 2 [" + Names(s2) + "] 3 [" + Names(s3) + "] 4 [" + Names(s4) + "] 5 [" + Names(s5) + "] empty [" + Names(empties) + "] 6 [" + Names(s6) + "] 7 [" + Names(landing) + "]");
    }

    static string Names(List<Unit> l) { return string.Join(", ", l.Select(u => u.name.Replace("(Clone)", "")).ToArray()); }

    /// <summary>A unit set aside to decide again: under the turn order, back in before the transports with room (step 4), else after everyone.</summary>
    void SetAside(Unit unit) {
        int at = queue.FindIndex(x => afterFoot.Contains(x));
        if (at >= 0) { queue.Insert(at, unit); return; }
        waitLater.Add(unit);
    }

    /// <summary>An enemy within <paramref name="u"/>'s move and fire, as the crow flies.</summary>
    bool InReach(Unit u) {
        int reach = (u.moveAndAttack ? u.moveRange : 0) + Mathf.Max(1, u.AttackRange);
        foreach (Unit e in map.enemyUnits) if (e != null && e.tile != null && u.tile.Distance(e.tile) <= reach && u.CanTarget(e)) return true;
        return false;
    }

    /// <summary>
    /// Step 1 of the transports' routes (AITransportRoutes, AIFixes.Routes): those the supply network has claimed go where the
    /// supply goes — a front's supply on its way (the logistics' rides), a chain link's truck (to the link's place), one
    /// carrying a chain link; a spare supply unit's planned ride (its ghost plan) is a claim only if it is worth more to the
    /// supply than the route is to the riders it could take instead. Every other one plans for its riders.
    /// </summary>
    void PlanRoutes() {
        routes.Clear();
        if (!HexTactica.AI.AIFixes.Routes || map == null) return;
        Dictionary<Unit, HexTile> claims = SupplyGoing();
        if (logistics != null) {
            foreach (KeyValuePair<SupplyPoint, Unit> kv in logistics.chainTrucks) {
                HexTile to;
                if (kv.Value == null || claims.ContainsKey(kv.Value)) continue;
                claims[kv.Value] = logistics.linkTiles.TryGetValue(kv.Key, out to) && to != null ? to : kv.Value.tile;
            }
            foreach (Unit t in map.ownUnits) {
                if (t == null || t.tile == null || claims.ContainsKey(t) || !Transporting.IsTransport(t)) continue;
                foreach (Unit c in t.transported) {
                    HexTile to;
                    if (c == null || c.Hub == null || c.Hub.producer || !logistics.chainOf.ContainsKey(c.Hub)) continue;
                    claims[t] = logistics.linkTiles.TryGetValue(c.Hub, out to) && to != null ? to : t.tile;
                    break;
                }
            }
        }
        // Held for a supply unit on foot (AIAssault.SupplyTransports): the supply's — it waits for it (AIFixes.SupplyBoards).
        if (HexTactica.AI.AIFixes.SupplyBoards) foreach (Unit t in supplyTransports) if (t != null && t.tile != null && !claims.ContainsKey(t) && !ghostPlans.Values.Any(gp => gp.transport == t)) claims[t] = t.tile;
        System.Func<Unit, bool> riding = u => !AIAssault.Capturing(u) && !AIAssault.Wounded(u, Profile, map) && map.TurnsToContact(u) > Profile.assaultBoardTurns && !(u.Strength < 6 && Building.ServicingUnder(u) != null);
        // A spare supply unit's ride against the riders': the one worth more takes the transport.
        foreach (KeyValuePair<Unit, TransportPlan> kv in ghostPlans) {
            TransportPlan gp = kv.Value; Unit t = gp.transport;
            if (t == null || claims.ContainsKey(t) || !AITransportRoutes.Plans(t)) continue;
            AITransportRoutes.Route forRiders = AITransportRoutes.ForRiders(t, map, GroundOf, riding, null);
            HexTile end = gp.dropoff ?? gp.destination;
            if (forRiders != null && forRiders.value > gp.gain) {
                if (Trace != null) Trace("   route: " + t.name.Replace("(Clone)", "") + D(t.tile) + " goes for its riders (worth " + forRiders.value.ToString("0") + "), not the supply unit " + D(kv.Key.tile) + "'s ride to " + D(end) + " (worth " + gp.gain.ToString("0") + " to the supply)");
                ghostRides.Remove(kv.Key);
                if (kv.Key.trasnporter != t) supplyTransports.Remove(t);
                continue;
            }
            if (end != null) claims[t] = end;
        }
        AITransportRoutes.DebugLog = Trace;
        try {
            foreach (KeyValuePair<Unit, AITransportRoutes.Route> kv in AITransportRoutes.Plan(map, claims, GroundOf, riding)) routes[kv.Key] = kv.Value;
        } finally { AITransportRoutes.DebugLog = null; }
    }

    /// <summary>
    /// A supply unit on foot that would hold or walk gets into a transport it can board this turn instead (AIFixes.SupplyBoards):
    /// the one held for it, else the nearest free one (no other supply unit aboard or coming, room for it) — as long as aboard
    /// there it is linked and nobody it keeps supplied loses supply. Its transport places it over its drive the same turn
    /// (CarriesSupply). Otherwise its own move stands.
    /// </summary>
    AIAction SupplyBoards(Unit unit, AIAction a) {
        SupplyPoint hub = unit.Hub;
        if (hub == null || hub.producer || unit.trasnporter != null || unit.tile == null || map == null) return a;
        if (a.kind != AIActionKind.Wait && a.kind != AIActionKind.Move) return a;
        if (LocomotionRules.IsNaval(unit.locomotion) || LocomotionRules.IsAirborne(unit.locomotion)) return a;
        if (logistics != null && logistics.alongs.ContainsKey(hub)) return a;   // riding along with troops: its ship
        MoveField walk = map.ReachThisTurn(unit);
        Unit best = null; HexTile bestAt = null; int bestD = int.MaxValue; bool bestHeld = false;
        foreach (Unit t in map.ownUnits) {
            if (!AITransportRoutes.Plans(t) || !t.active || t.Firepower > 1 || !Transporting.CanCarry(t, unit)) continue;
            if (t.transported.Exists(c => c != null && c.Hub != null)) continue;
            TransportPlan other;
            if (transportAssignments.TryGetValue(t, out other) && other != null && other.cargo != null && other.cargo != unit && other.cargo.Hub != null) continue;   // another supply unit's
            if (Transporting.FreeWeight(t) < Mathf.Max(1, unit.weight)) continue;
            HexTile at = null;
            if (Transporting.CanBoardFrom(t, unit)) at = unit.tile;
            else foreach (HexTile n in t.tile.neighbors) {
                if (n == null || !AIPath.BoardsFrom(walk, unit, t, n)) continue;
                if (at == null || CombatMath.Precedes(n, at)) at = n;
            }
            if (at == null) continue;
            bool held = supplyTransports.Contains(t);
            int d = unit.tile.Distance(t.tile);
            if (best == null || (held && !bestHeld) || (held == bestHeld && (d < bestD || (d == bestD && AIMap.CompareUnits(t, best) < 0)))) { best = t; bestAt = at; bestD = d; bestHeld = held; }
        }
        if (best == null) return a;
        // Aboard there: linked, and nobody it keeps supplied cut off.
        SupplyNetwork.Result without = SupplyNetwork.SolveWithout(player, hub);
        if (!SupplyNetwork.WithinMoveOfSupply(best, best.tile, without)) return a;
        Dictionary<SupplyPoint, Unit> was = SupplyNetwork.PlannedAboard;
        int harm, harmHere;
        SupplyNetwork.PlannedAboard = new Dictionary<SupplyPoint, Unit> { { hub, best } };
        try { harm = AISupplyChain.Harm(new Dictionary<SupplyPoint, HexTile> { { hub, best.tile } }, map); }
        finally { SupplyNetwork.PlannedAboard = was; }
        harmHere = AISupplyChain.Harm(new Dictionary<SupplyPoint, HexTile> { { hub, a.kind == AIActionKind.Move && a.destination != null ? a.destination : unit.tile } }, map);
        if (harm > harmHere) return a;
        transportAssignments[best] = new TransportPlan { cargo = unit, transport = best, rendezvous = best.tile, dropoff = best.tile, destination = best.tile, stayAboard = true };
        reservedTransports.Add(best); supplyTransports.Add(best);
        if (a.kind == AIActionKind.Move && a.destination != null) boardIntent[unit] = a.destination; else boardIntent.Remove(unit);
        return AIAction.Board(unit, best, bestAt, "supply goes in a transport: gets into the " + best.name.Replace("(Clone)", "") + " at " + D(best.tile) + " (was: " + a.reason + ")");
    }

    /// <summary>Where each transport means to end this turn, for riders deciding whether to get in: the supply's rides, and (AIFixes.Routes) every published route.</summary>
    Dictionary<Unit, HexTile> RouteEnds() {
        Dictionary<Unit, HexTile> d = SupplyGoing();
        foreach (KeyValuePair<Unit, AITransportRoutes.Route> kv in routes) if (kv.Value.end != null && !d.ContainsKey(kv.Key)) d[kv.Key] = kv.Value.end;
        return d;
    }

    /// <summary>Where each transport on a supply ride this turn is taking its supply unit (the logistics' rides and the chain links' places).</summary>
    Dictionary<Unit, HexTile> SupplyGoing() {
        Dictionary<Unit, HexTile> d = new Dictionary<Unit, HexTile>();
        if (logistics == null) return d;
        foreach (KeyValuePair<SupplyPoint, HexTactica.AI.AILogistics.Ride> kv in RidesAlong()) if (kv.Value.truck != null && kv.Value.to != null) d[kv.Value.truck] = kv.Value.to;
        return d;
    }

    bool IsLogisticsTruck(Unit t) {
        if (logistics == null || t == null) return false;
        foreach (Unit x in logistics.chainTrucks.Values) if (x == t) return true;
        foreach (HexTactica.AI.AILogistics.Ride r in logistics.rides.Values) if (r.truck == t) return true;
        return false;
    }

    /// <summary>The nearest enemy unit we know of, from <paramref name="u"/>.</summary>
    HexTile NearestEnemyTile(Unit u) {
        HexTile best = null; int bd = int.MaxValue;
        foreach (Unit e in map.enemyUnits) if (e != null && e.tile != null) { int d = u.tile.Distance(e.tile); if (d < bd) { bd = d; best = e.tile; } }
        return best;
    }

    /// <summary>
    /// A supply unit aboard a transport is put down only where that leaves none of our units out of supply (aboard, its
    /// supply reaches as far as its transport can move; put down it reaches only as far as it can walk, and on land only
    /// from supplied ground): otherwise the unloading becomes the transport's move without it (or a wait). Always when
    /// the transport would be destroyed where it stops. A transport carried by another (with a supply unit inside) may
    /// still be put down: only supply units themselves stay in. (It had kept every supply unit aboard: none was ever put
    /// down, not the second one off an island that would have carried supply inland.)
    /// </summary>
    AIAction SupplyStaysAboard(Unit deciding, AIAction a) {
        if (a.kind != AIActionKind.Unload || a.target == null || a.target.Hub == null || a.target.Hub.producer) return a;
        Unit transport = a.unit;
        if (transport == null || transport.tile == null) return a;
        HexTile stop = a.via ?? transport.tile;
        if (map != null && map.ExpectedLoss(transport, stop) >= transport.Strength - 0.01f) return a;   // it would go down with its transport
        if (a.destination != null && a.via == null && NobodyLosesSupply(a.target.Hub, a.destination)) return a;
        string why = "supply stays aboard (was: " + a.reason + ")";
        if (a.via != null && a.via != transport.tile && deciding == transport) return AIAction.Move(transport, a.via, a.score, why);
        return AIAction.Wait(deciding, why);
    }

    /// <summary>Our land units ashore in supply now are all still in supply with <paramref name="hub"/> standing on <paramref name="at"/>.</summary>
    bool NobodyLosesSupply(SupplyPoint hub, HexTile at) {
        SupplyNetwork.Result now = SupplyNetwork.SolveMoved(player, new Dictionary<SupplyPoint, HexTile>());
        SupplyNetwork.Result then = SupplyNetwork.SolveMoved(player, new Dictionary<SupplyPoint, HexTile> { { hub, at } });
        foreach (Unit u in player.units)
            if (u != null && u.tile != null && u.trasnporter == null && u.Hub == null && now.IsSupplied(u.tile) && !then.IsSupplied(u.tile)) return false;
        return true;
    }

    BoardView NewView() {
        long __v = AIPerf.Begin();
        // What it knows, but its supply as it truly is (as its screen would show it): Knowledge.supplyAsItIs.
        BoardView v = FogOfWar.Conceal(player, true, Profile.fogMemoryTurns, true) ?? BoardView.Snapshot();
        AIPerf.End("main thread: copy the board", __v);
        return v;
    }

    // ------------------------------------------------------------------ speculation

    /// <summary>
    /// Speculation: while the opponent plays, once it has moved most of its units
    /// (speculateAfterShare) and the board has stood still a moment (speculateQuietFrames), the AI reads the board as it
    /// stands on a worker thread at low priority and warms its map's caches (every enemy's reach, every unit's move field
    /// and space, the supply networks). Its turn's map takes them over and keeps only what still stands once its turn
    /// has started (AIMapCache: the same answers as working everything out then). The real board is never written; the
    /// main thread only copies the board (as a thought does, well under a millisecond); a speculation still running when
    /// the turn comes is dropped, nothing waits for it; a newer still board starts a newer one.
    /// </summary>
    void MaybeSpeculate() {
        GameController gc = GameController.gc;
        Player opponent = gc != null ? gc.activePlayer : null;
        if (opponent == null || opponent == player) return;
        // The board as it stands: if anything moved, wait for it to be still.
        long mark = 17; int units = 0, acted = 0;
        foreach (Unit u in UnitController.uc.units) {
            if (u == null || u.Strength <= 0) continue;
            mark = mark * 31 + ((u.tile != null ? u.tile.GetHashCode() : 7) ^ (u.Strength * 131));
            if (u.owner == opponent && u.tile != null) { units++; if (!u.active) acted++; }
        }
        if (mark != stillMark) { stillMark = mark; stillSince = Time.frameCount; return; }
        if (Time.frameCount - stillSince < Profile.speculateQuietFrames) return;
        if (units > 0 && acted < Profile.speculateAfterShare * units) return;
        if (speculating != null && !speculating.IsCompleted) return;
        if (speculatedMark == mark) return;
        StartSpeculation(mark, false);
    }

    void StartSpeculation(long mark, bool inLine) {
        BoardView v = NewView();
        AIMap carry = map;
        int generation = ++speculationGeneration;
        AIGuide g = guidance;
        Action work = () => {
            using (AIGuide.Use(g))
            using (v.Enter()) {
                AIMap m = new AIMap(player, Profile, carry, true);
                m.objective = objective;
                m.Warm();
                lock (speculationLock) if (generation == speculationGeneration) { speculation = m; speculatedMark = mark; }
            }
        };
        if (inLine) { work(); return; }
        speculating = Task.Run(() => {
            System.Threading.Thread t = System.Threading.Thread.CurrentThread;
            System.Threading.ThreadPriority was = t.Priority;
            try { t.Priority = System.Threading.ThreadPriority.BelowNormal; work(); }
            catch (Exception e) { UnityEngine.Debug.LogWarning("AI speculation dropped: " + e.Message); }
            finally { t.Priority = was; }
        });
    }

    /// <summary>The finished speculation for this turn, if any (taken once); one still running is dropped.</summary>
    AIMap TakeSpeculation() {
        lock (speculationLock) {
            AIMap m = speculation;
            speculation = null;
            speculationGeneration++;   // a speculation still running finds itself out of date and is not kept
            speculatedMark = 0;
            if (m != null) speculationsUsed++;
            return m;
        }
    }

    /// <summary>Harness: speculate now, in line, on the board as it stands (the opponent's turn is ending).</summary>
    public void SpeculateNow() { StartSpeculation(1, true); }

    readonly object speculationLock = new object();
    AIMap speculation;
    Task speculating;
    int speculationGeneration, stillSince;
    long stillMark, speculatedMark;
    /// <summary>For the harness: speculations taken over by a turn.</summary>
    public static int speculationsUsed;

    void PrepareTurnOnBoard() {
        { long __p = AIPerf.Begin();
        map = new AIMap(player, Profile, TakeSpeculation() ?? map);
        map.objective = objective;
        AIPerf.End("prepare: board read (AIMap)", __p); }
        // What the fog may hide, as this turn prices it (AISigint): every enemy unit lost from sight, where it could be.
        if (Trace != null && map.sigint != null) foreach (string line in map.sigint.Describe()) Trace("   fog: " + line);
        // How well we know the enemy, and how bold that lets us be.
        knowledge.Update(map, Profile);
        map.knowledge = knowledge;
        // How much of the enemy we cannot place: the fog's unknown ground is feared by that share (AISigint).
        map.fogUncertainty = knowledge.estimate > 0f ? Mathf.Clamp01(1f - knowledge.known / knowledge.estimate) : 0f;
        map.fogUnplacedPower = Mathf.Max(0f, knowledge.estimate - knowledge.known);
        map.fogKnownAtStart = new HashSet<Unit>(map.enemyUnits);
        if (map.sigint != null) { string note = map.sigint.Prime(); if (Trace != null && note != null) Trace("   fog: " + note); }
        if (Trace != null) Trace("   " + knowledge + ("; unknown ground feared at " + map.fogUncertainty.ToString("0.00")));
        // What each unit does for its side, for this turn's forecasts.
        roleWorth = null;
        AIWorld.Roles = roleWorth;

        // Forget the intentions of units that no longer exist.
        List<Unit> stale = new List<Unit>();
        foreach (KeyValuePair<Unit, HexTile> kv in intents) {
            if (kv.Key == null || kv.Key.Strength <= 0 || kv.Key.tile == null) stale.Add(kv.Key);
        }
        for (int i = 0; i < stale.Count; i++) intents.Remove(stale[i]);
        { long __p = AIPerf.Begin();
        campaign = AICampaign.Plan(map, Profile, campaign);
        fronts = campaign.Fronts(map, Profile, postureMemory, assaultMemory);
        if (Trace != null) foreach (string line in campaign.Describe()) Trace("   " + line);
        // In the fight (AIProfile.campaignReleaseTurns): a unit that close to the enemy is on no task force — it
        // fights as the ordinary AI would, on the ordinary front it falls in, whatever front it was given.
        releasedFronts = null;
        if (campaign != null && Profile.campaignReleaseTurns > 0) {
            HashSet<Unit> was = AIStrategic.Exclude;
            AIStrategic.Exclude = null;
            try { releasedFronts = AIStrategic.BuildFronts(map, Profile, releasedMemory, assaultMemory); } finally { AIStrategic.Exclude = was; }
        }
        ApplyCommitments();
        AIPerf.End("prepare: fronts", __p); }
        if (Trace != null) foreach (Front f in fronts)
            Trace("   front " + f + (f.objectiveTile != null ? " objective (" + f.objectiveTile.x + "," + f.objectiveTile.y + ") value " + f.objectiveValue.ToString("0") : "")
                  + (f.staging && f.stagingTile != null ? " staging at (" + f.stagingTile.x + "," + f.stagingTile.y + ")" : "") + ", " + f.assigned.Count + " units");
        HexTactica.AI.AILogistics.PreviousChainTrucks = lastChainTrucks;
        // (A laden ship's landing: the one it set out for, else the ground of its first rider across the water.)
        HexTactica.AI.AILogistics.LandingOf = sh => {
            HexTile g;
            if (crossing.TryGetValue(sh, out g) && g != null) return g;
            foreach (Unit r in AIAssault.Riders(sh)) { g = GroundOf(r); if (g != null && map.AcrossWater(sh.tile, g)) return g; }
            return null;
        };
        logistics = campaign != null ? HexTactica.AI.AILogistics.Make(map, campaign, null, fronts) : null;
        HexTactica.AI.AILogistics.PreviousChainTrucks = null;
        lastChainTrucks = logistics != null ? new Dictionary<SupplyPoint, Unit>(logistics.chainTrucks) : null;
        AITransportPlanner.ChainLinks = logistics != null ? new HashSet<SupplyPoint>(logistics.chainOf.Keys) : null;
        relieved.Clear(); sought.Clear();
        if (logistics != null && Trace != null) Trace("   " + logistics);
        if (campaign != null && campaign.reserveNote != null && Trace != null) Trace("   " + campaign.reserveNote);
        HexTactica.AI.AILogistics.Protect = logistics != null ? logistics.dutied : null;
        AISupplyChain.ProtectOnly = HexTactica.AI.AILogistics.Protect;
        HexTactica.AI.AILogistics.ProtectUnitsNow = logistics != null ? logistics.protectUnits : null;
        AISupplyChain.ProtectUnits = HexTactica.AI.AILogistics.ProtectUnitsNow;
        { long __p = AIPerf.Begin();
        objectives = AIObjectives.Build(map, Profile);
        AIPerf.End("prepare: objectives", __p); }
        // A unit on a campaign task force is its front's: the ordinary objectives do not take it.
        HashSet<Unit> onTaskForce = new HashSet<Unit>();
        if (campaign != null) foreach (CampaignObjective o in campaign.objectives) foreach (Unit u in o.units) if (u != null && !Released(u)) onTaskForce.Add(u);
        foreach (Unit u in commitFront.Keys) onTaskForce.Add(u);   // committed by the mission (ApplyCommitments)
        AIObjectives.Exclude = onTaskForce;
        try { assignments = AIObjectives.Assign(objectives, map, Profile); }
        finally { AIObjectives.Exclude = null; }
        if (campaign != null) {
            // The campaign's scouts are pulled to the ground they are to look at.
            foreach (CampaignObjective o in campaign.objectives)
                if (o.kind == CampaignKind.Scout) foreach (Unit u in o.units) assignments[u] = new Objective { kind = ObjectiveKind.Scout, tile = o.target, value = o.value, committed = true };
        }
        if (Trace != null) foreach (KeyValuePair<Unit, Objective> kv in assignments)
            if (kv.Value.kind == ObjectiveKind.Scout) Trace("   scout " + kv.Key.name.Replace("(Clone)", "") + " (" + kv.Key.tile.x + "," + kv.Key.tile.y + ") -> (" + kv.Value.tile.x + "," + kv.Value.tile.y + ") sees " + kv.Value.value.ToString("0.0"));
        objectivePulls += assignments.Count;
        turnsPlayed++;
        // Objectives are structure: they add a pull to units out of contact and nothing else.
        map.SetCommitted(AIStrategic.AssaultUnits(fronts));
        map.SetAssaultObjectives(AIStrategic.AssaultObjectives(fronts));
        map.intents = intents;
        transportAssignments.Clear();
        reservedTransports.Clear();
        soughtRiders.Clear();
        putDownThisTurn.Clear();
        boardedThisTurn.Clear(); boardIntent.Clear(); transportMoved.Clear(); turnStart.Clear(); riderRide.Clear(); riderGoal.Clear(); moraleNoted.Clear();
        foreach (Unit u in player.units) if (u != null && u.tile != null) turnStart[u] = u.tile;
        waitedOnce.Clear(); waitLater.Clear();
        foreach (Unit t in new List<Unit>(crossing.Keys)) if (t == null || t.tile == null || AIAssault.Riders(t).Count == 0) crossing.Remove(t);
        AIAssault.Planned.Clear();
        AIAssault.FellBack.Clear();
        // The trucks the logistics claimed for the fronts' own supply units: theirs before any fighting
        // unit picks a ride (a fighting unit may ride along, below).
        if (logistics != null) foreach (HexTactica.AI.AILogistics.Ride r in logistics.rides.Values) reservedTransports.Add(r.truck);
        // And the chain links' trucks: each kept for its link (AILogistics.chainTrucks).
        if (logistics != null) foreach (Unit tr in logistics.chainTrucks.Values) reservedTransports.Add(tr);
        // Transports earmarked for supply this turn (by what they carry, AIAssault.SupplyTransports): supply first, troops after.
        supplyTransports = AIAssault.SupplyTransports(player, map, reservedTransports);
        // Riding along: the troop ship keeps a seat for its supply unit (AIAssault.SpareSlot).
        if (logistics != null) foreach (Unit sh in logistics.alongs.Values) if (sh != null) supplyTransports.Add(sh);
        if (Trace != null) {
            List<string> names = new List<string>(); foreach (Unit t in supplyTransports) names.Add(t.name.Replace("(Clone)", "") + D(t.tile));
            names.Sort(string.CompareOrdinal);
            Trace("   transports for supply: " + (names.Count == 0 ? "none" : string.Join(", ", names.ToArray())) + (AIAssault.NoBuildMap() ? " (nothing is built on this map: every one that can carry supply)" : ""));
        }

        // Units riding a transport stay in the queue: a hub aboard is the one that tells
        // its transport where to go. Excluding them meant a loaded hub was never planned
        // for, so its transport had no orders and the cargo was never delivered.
        List<Unit> actionable = new List<Unit>();
        for (int i = 0; i < map.ownUnits.Count; i++) {
            Unit u = map.ownUnits[i];
            if (u != null && u.active) actionable.Add(u);
        }

        { long __p = AIPerf.Begin();
        queue = AIRoles.Order(actionable, map, Profile);
        firesFirst.Clear();
        foreach (Unit u in queue) if (AIRoles.Classify(u, Profile) == AIRole.Artillery && AIRoles.HasTargetInRange(u)) firesFirst.Add(u);
        AIPerf.End("prepare: roles", __p); }
        // Supply under the logistics moves tails first: those no other supply unit hangs on before those
        // others hang on, so a chain whose front has gone draws in from its far end without cutting itself.
        if (logistics != null) {
            List<int> slots = new List<int>();
            List<Unit> hubs = new List<Unit>();
            for (int i = 0; i < queue.Count; i++) if (queue[i] != null && queue[i].Hub != null && !queue[i].Hub.producer) { slots.Add(i); hubs.Add(queue[i]); }
            SupplyNetwork.Result all = SupplyNetwork.SolveAll(player, new Dictionary<SupplyPoint, HexTile>());
            Dictionary<Unit, int> hanging = new Dictionary<Unit, int>();
            foreach (Unit h in hubs) {
                SupplyNetwork.Result w = SupplyNetwork.SolveWithout(player, h.Hub);
                int n = 0; foreach (SupplyPoint x in all.connectedHubs) if (x != h.Hub && !x.producer && !w.connectedHubs.Contains(x)) n++;
                hanging[h] = n;
            }
            hubs.Sort((a, b) => { int c = hanging[a].CompareTo(hanging[b]); return c != 0 ? c : AIMap.CompareUnits(a, b); });
            for (int i = 0; i < slots.Count; i++) queue[slots[i]] = hubs[i];
        }
        // (Clearing last turn's notes off the tiles is done on the main thread once this is done: Collect / StepOnce.)
        chainPlan = null;
        { long __p = AIPerf.Begin();
        chainPlan = AISupplyChain.Make(map, null);
        AIPerf.End("prepare: supply chain", __p); }
        if (Trace != null) Trace("   " + chainPlan);
        map.chainTiles.Clear();
        foreach (KeyValuePair<SupplyPoint, HexTile> kv in chainPlan.links) if (kv.Value != kv.Key.myUnit.tile) map.chainTiles[kv.Value] = kv.Key.myUnit;
        // Supply units move after everyone else, rearmost first: the army clears the road and
        // goes ahead, and each link moves up into the supply of the links behind it.
        Dictionary<HexTile, int> toObj = chainPlan.objective != null ? map.SupplySteps(chainPlan.objective) : null;
        List<Unit> hubsLast = new List<Unit>();
        foreach (Unit u in queue) { SupplyPoint sp = u.Hub; if (sp != null && !sp.producer) hubsLast.Add(u); }
        System.Func<Unit, int> st = u => { int s; return toObj != null && u.tile != null && toObj.TryGetValue(u.tile, out s) ? s : int.MaxValue; };
        hubsLast.Sort((a, b) => { int c = st(b).CompareTo(st(a)); return c != 0 ? c : AIMap.CompareUnits(a, b); });
        foreach (Unit u in hubsLast) { queue.Remove(u); queue.Add(u); }
        // Transports act after everyone else, so the units they carry (or are to pick up) have
        // decided first and handed them their plans: only when some fighting unit could ride this
        // turn, so with nobody to carry the turn order (and the game) is what it was without rides.
        // Riding to the assault: a transport with troops aboard goes before what it carries (they get off where it
        // stops); an empty one after everyone else, so all who get in this turn are in before it leaves.
        List<Unit> loaded = new List<Unit>(), empty = new List<Unit>();
        foreach (Unit u in queue) {
            if (!Transporting.IsTransport(u)) continue;
            if (AIAssault.Riders(u).Count > 0) loaded.Add(u);
            else if (u.transported.Count == 0 && u.Firepower <= 1 && !supplyTransports.Contains(u)) empty.Add(u);   // (supply's trucks keep the supply's order)
        }
        foreach (Unit u in empty) { queue.Remove(u); queue.Add(u); }
        // A chain link's truck acts after its link: the link boards (or says where to meet it) first.
        if (logistics != null)
            foreach (KeyValuePair<SupplyPoint, Unit> kv in logistics.chainTrucks) {
                int ti = queue.IndexOf(kv.Value), hi = kv.Key.myUnit != null ? queue.IndexOf(kv.Key.myUnit) : -1;
                if (ti < 0 || hi < 0 || ti > hi) continue;
                queue.RemoveAt(ti);
                queue.Insert(queue.IndexOf(kv.Key.myUnit) + 1, kv.Value);
            }
        { long __p = AIPerf.Begin();
        PlanGhosts();
        AIPerf.End("prepare: ghosts", __p); }
        // Aircraft reserve their landings before anyone moves.
        { long __p = AIPerf.Begin();
        map.landings = AIAir.PlanLandings(map);
        AIPerf.End("prepare: landings", __p); }
        if (Trace != null) foreach (AIAir.Landing l in map.landings.Values) Trace("   landing reserved: " + l);
        planned.Clear();
        noAssist.Clear();
        firstLook.Clear(); firstLookLog.Clear(); firstBoard = null;
        long __c = AIPerf.Begin();
        Action<string> realLog = AITactical.DecisionLog;
        List<PlanStep> steps = AICoordinator.Plan(map, Profile, u => {
                  AIWorld.NoAssist = null;
                  AITactical.Assignments = assignments;
                  Front f = FrontOf(u);
                  // Kept (with its reasoning, when logging) for when the unit's turn comes.
                  System.Text.StringBuilder said = realLog != null ? new System.Text.StringBuilder() : null;
                  Action<string> was = AITactical.DecisionLog;
                  if (said != null) AITactical.DecisionLog = x => said.AppendLine(x);
                  AIAction act;
                  try { act = AITactical.Decide(u, map, Profile, f != null ? f.posture : Posture.Defensive, f, objective); }
                  finally { AITactical.DecisionLog = was; }
                  firstLook[u] = act;
                  if (said != null) firstLookLog[u] = said.ToString().TrimEnd();
                  return act;
              }, noAssist, Trace);
        if (firstLook.Count > 0) firstBoard = BoardMarks();
        // Planned units act first, in plan order; everyone else keeps the usual order after them.
        List<Unit> first = new List<Unit>();
        planOrder.Clear();
        planOrder.AddRange(steps);
        foreach (PlanStep s in steps) if (s.unit != null && queue.Contains(s.unit) && !planned.ContainsKey(s.unit)) { planned[s.unit] = s; first.Add(s.unit); }
        foreach (Unit u in first) queue.Remove(u);
        queue.InsertRange(0, first);
        AIPerf.End("prepare: coordinated plans", __c);
        TurnOrder();
        { long __r = AIPerf.Begin();
        PlanRoutes();
        AIPerf.End("prepare: transport routes", __r); }
        if (Trace != null) {
            Trace("   " + player.personal_name + " (this AI) reads the board: " + map.SupplyReport());
            string contact = "";
            foreach (Unit u in map.ownUnits) contact += " " + u.name.Replace("(Clone)", "").Substring(0, 2) + "(" + u.tile.x + "," + u.tile.y + ")=" + map.TurnsToContact(u);
            Trace("   turns to contact:" + contact);
            foreach (Objective o in objectives) Trace("   objective " + o);
            Trace("   objective pulls: " + assignments.Count + "; turn order: " + string.Join(", ", queue.Select(q => q.name.Replace("(Clone)", "")).ToArray()));
        }
    }

    /// <summary>
    /// Supply goes first in thought and last in deed: each supply unit plans its move now,
    /// before the line, and the board read treats it as made, so the line can attack into
    /// supply that is coming. The supply unit still acts last, re-planning on the real board,
    /// so it can follow whatever the line actually did.
    /// </summary>
    /// <summary>The transport each supply unit's ghost plan rides this turn (PlanGhosts): chosen for supply, it goes with it (TurnOrder).</summary>
    readonly Dictionary<Unit, Unit> ghostRides = new Dictionary<Unit, Unit>();

    void PlanGhosts() {
        ghostRides.Clear(); ghostPlans.Clear();
        for (int i = 0; i < map.ownHubs.Count; i++) {
            SupplyPoint hub = map.ownHubs[i];
            if (hub == null || hub.producer || hub.myUnit == null || !hub.myUnit.active) continue;
            HexTile link;
            if (chainPlan != null && chainPlan.links.TryGetValue(hub, out link)) {
                map.SetGhost(hub, link);
                if (onGhost != null) onGhost(hub.myUnit, link == hub.myUnit.tile ? null : link);
                continue;
            }
            AISupplyPlanner.Ghost = true;
            TransportPlan plan;
            try { plan = AISupplyPlanner.PlanHub(hub, map, Profile, new HashSet<Unit>(reservedTransports)); }
            finally { AISupplyPlanner.Ghost = false; }
            HexTile at = GhostTile(plan);
            if (plan != null && plan.usesTransport && plan.transport != null) { ghostRides[hub.myUnit] = plan.transport; ghostPlans[hub.myUnit] = plan; }
            if (at != null) map.SetGhost(hub, at);
            if (AISupplyPlanner.DebugLog != null) AISupplyPlanner.DebugLog("   ghost plan: " + (plan != null ? plan.ToString() : "none"));
            if (onGhost != null) onGhost(hub.myUnit, at);
            if (Trace != null) Trace("   ghost: " + hub.myUnit.name.Replace("(Clone)", "") + (at == null ? " stays" : " will move to (" + at.x + "," + at.y + ")") + "; the line plans with that supply");
        }
    }

    /// <summary>Where a plan would leave the supply unit at the end of this turn, if it can tell.</summary>
    HexTile GhostTile(TransportPlan plan) {
        if (plan == null || plan.cargo == null || plan.destination == null) return null;
        Unit cargo = plan.cargo;
        // A ride lands it there tonight only if it arrives this turn (eta 0). (This said eta 1,
        // a turn early: the line planned with supply that was not there yet and over-reached.)
        if (plan.usesTransport) return plan.eta <= 0 ? plan.destination : null;
        if (cargo.trasnporter != null) return null;
        HexTile step = map.ReachHorizon(cargo).StepToward(plan.destination);
        return step != null && step != cargo.tile ? step : null;
    }

    /// <summary>Called with each supply unit's planned (ghost) tile at the start of a turn; null = stays.</summary>
    public System.Action<Unit, HexTile> onGhost;

    /// <summary>
    /// Pick an action for one unit. Supply hubs and transports get the joint planner;
    /// everything else goes to its role-specific tactical decider.
    /// </summary>
    public AIAction DecideFor(Unit unit) {
        // A supply unit cut off from the network first heads back toward supplied ground or a transport.
        if (map != null && unit.Hub != null && !unit.Hub.producer && unit.trasnporter == null && unit.tile != null) {
            AIAction? back = SeekSupply(unit);
            if (back.HasValue) return back.Value;
        }
        // A transport with a supply unit aboard is that supply unit's: the supply logic drives it.
        AIAction carried;
        if (CarriesSupply(unit, out carried)) {
            // Ending on a building slot of ours: off it, to the nearest free tile beside it.
            if (map != null && AIAir.BlocksBuildSlot(unit, AIAir.EndOf(unit, carried), map)) {
                HexTile off = null; float ol = float.MaxValue;
                MoveField near = map.ReachThisTurn(unit);
                foreach (HexTile x in near.Tiles) {
                    if (x == unit.tile || !near.ReachableThisTurn(x) || x.occupier != null || !unit.CanEnter(x) || !AIAir.MayEndOn(unit, x, map)) continue;
                    float l = map.ExpectedLoss(unit, x) + 0.01f * unit.tile.Distance(x);
                    if (l < ol || (Mathf.Abs(l - ol) <= 0.001f && CombatMath.Precedes(x, off))) { ol = l; off = x; }
                }
                if (off != null) {
                    if (Trace != null) Trace("   " + unit.name.Replace("(Clone)", "") + D(unit.tile) + ": " + carried.reason + " would end on a building slot of ours: moves off to " + D(off));
                    carried = AIAction.Move(unit, off, 0f, "keeps the building slot clear (" + carried.reason + ")");
                }
            }
            return map != null ? AIAir.Guard(unit, carried, map) : carried;
        }
        // Put down this turn to strike: it makes the strike its transport planned for it.
        AIAction? done = AIAssault.CarryOut(unit, map); if (done.HasValue) return done.Value;
        AIAction a = DecideForUnit(unit);
        if (HexTactica.AI.AIFixes.SupplyBoards && unit.Hub != null) a = SupplyBoards(unit, a);
        // A unit spent by its strike is never spent on an ordinary attack the tactical choice made (AIStrike weighs its strikes).
        if (unit.StrikesArea && unit.selfDestructs && (a.kind == AIActionKind.Attack || a.kind == AIActionKind.MoveAndAttack))
            a = a.kind == AIActionKind.MoveAndAttack && a.destination != null && a.destination != unit.tile
                ? AIAction.Move(unit, a.destination, a.score, a.reason + " (holds its strike)") : AIAction.Wait(unit, "holds its strike");
        // Riding to the assault: getting in a transport is weighed against what the unit would do on foot.
        a = BoardOrNot(unit, a);
        // A decision path that does not go through the tactical choice (which already leaves out tiles
        // reserved for a landing this turn) chose one: the unit decides again the ordinary way, so an
        // aircraft parked there lifts off to whatever mission it would pick anyway.
        // (Getting into a transport ends the turn aboard it, not on its tile: nothing to check.)
        if (map != null && unit != null && unit.tile != null && a.kind != AIActionKind.Load && !AIAir.MayEndOn(unit, AIAir.EndOf(unit, a), map)) {
            Front f = FrontOf(unit);
            AIWorld.NoAssist = noAssist.Count > 0 ? noAssist : null;
            a = AITactical.Decide(unit, map, Profile, f != null ? f.posture : Posture.Defensive, f, objective);
        }
        // Aircraft and ships never end a turn where they cannot get home from.
        a = map != null && unit != null ? AIAir.Guard(unit, a, map) : a;
        // A transport with riders whose assault move was set aside for the ordinary one (a tile held for a supply link or a
        // landing; the guard): that is a fallback, and its riders decide for themselves.
        if (unit != null && Transporting.IsTransport(unit) && AIAssault.Riders(unit).Count > 0 && !a.forRiders) {
            AIAssault.FellBack.Add(unit);
            if (Trace != null) Trace("   " + unit.name.Replace("(Clone)", "") + D(unit.tile) + ": its move is not its assault ride (" + a.reason + "): its riders decide for themselves");
        }
        return a;
    }

    /// <summary>
    /// Boarding weighed against the unit's own move: it gets in only when what it would do on foot
    /// is a walk (no strike, no capture, no hold on a building), the ride is for it (its front attacks, its ground a long
    /// walk off, or it is wounded and a transport can take it to mend), and the transport takes it nearer its ground
    /// than its walk would. Otherwise its own move stands.
    /// </summary>
    AIAction BoardOrNot(Unit unit, AIAction onFoot) {
        if (unit == null || unit.tile == null || unit.trasnporter != null || unit.Hub != null || unit.Firepower <= 0) return onFoot;
        if (putDownThisTurn.Contains(unit) || AIAssault.Capturing(unit)) return onFoot;
        bool hurt = AIAssault.Wounded(unit, Profile, map);
        // Its own move is worth more than any ride: a strike, a capture, a load it already chose.
        if (onFoot.kind == AIActionKind.Attack || onFoot.kind == AIActionKind.MoveAndAttack || onFoot.kind == AIActionKind.Capture || onFoot.kind == AIActionKind.Load || onFoot.kind == AIActionKind.Unload) return onFoot;
        Front bf = FrontOf(unit);
        HexTile ground = bf == null ? null : bf.staging && bf.stagingTile != null ? bf.stagingTile : bf.objectiveTile;
        // Its ground across water from it: no walk gets it there, so holding where it is is no task (a ship takes it).
        HexTile wants = ground ?? GroundOf(unit);
        bool overWater = wants != null && !LocomotionRules.IsAirborne(unit.locomotion) && !LocomotionRules.IsNaval(unit.locomotion) && map.AcrossWater(unit.tile, wants);
        if (overWater && ground == null) ground = wants;
        if (!hurt && onFoot.kind != AIActionKind.Move && !overWater) return onFoot;   // holding where it is (its objective, its line) is its task
        // Walking onto a building to take: its task, if it lives to take it (else a wounded one rides to mend).
        if (onFoot.kind == AIActionKind.Move && onFoot.destination != null && onFoot.destination.building != null && Player.Hostile(onFoot.destination.building.owner, player) && Building.CanCapture(unit)) {
            int take = AIAssault.TurnsToTake(unit, onFoot.destination.building, map);
            if (take >= 0 || !hurt) return onFoot;
            if (Trace != null) Trace("   " + unit.name.Replace("(Clone)", "") + D(unit.tile) + ": would go to take " + onFoot.destination.building.name.Replace("(Clone)", "") + D(onFoot.destination) + " but would be gone before it fell: rides to mend instead");
        }
        bool goes = bf == null || (bf.posture == Posture.Aggressive && !bf.staging) || overWater
                 || (ground != null && map.Travel(unit, unit.tile, ground) > Profile.assaultBoardTurns * Mathf.Max(1, unit.moveRange));
        if (!goes && !hurt) return onFoot;
        HashSet<Unit> busy = new HashSet<Unit>(reservedTransports);
        foreach (Unit t in transportAssignments.Keys) busy.Add(t);
        if (logistics != null) foreach (Unit t in Transporting.AvailableFor(player, unit)) if (IsLogisticsTruck(t)) busy.Add(t);
        long __ab = AIPerf.Begin();
        Dictionary<Unit, HexTile> going = HexTactica.AI.AIFixes.Routes ? RouteEnds() : SupplyGoing();
        AIAction? ba = AIAssault.Board(unit, map, Profile, busy, supplyTransports, going, ground);
        if (ba.HasValue && ground != null) riderGoal[unit] = ground;
        AIPerf.End("assault: boarding", __ab);
        // Across water and no ship to get into here: to the naval yard, where ships take troops on (while we have a ship).
        if (!ba.HasValue && overWater) {
            AIAction? walk = SeaLiftWalk(unit);
            if (walk.HasValue) return walk.Value;
        }
        if (!ba.HasValue) return onFoot;
        // A ride for the fight: only if the walk does not already get it there (its ground, else the nearest enemy).
        if (!hurt) {
            HexTile goal = ground ?? NearestEnemyTile(unit);
            HexTile walkTo = onFoot.destination ?? unit.tile;
            if (goal != null && ba.Value.transport != null && ba.Value.transport.tile != null) {
                int walked = map.Travel(unit, walkTo, goal);
                // Aboard it goes as the transport goes: a move of the transport from where it is now — where its route ends,
                // when it published one (AIFixes.Routes).
                HexTile routeEnd;
                int rode = HexTactica.AI.AIFixes.Routes && going.TryGetValue(ba.Value.transport, out routeEnd) && routeEnd != null
                    ? map.Travel(unit, routeEnd, goal)
                    : Mathf.Max(0, map.Travel(ba.Value.transport, ba.Value.transport.tile, goal) - Mathf.Max(1, ba.Value.transport.moveRange));
                if (rode >= walked) { if (Trace != null) Trace("   " + unit.name.Replace("(Clone)", "") + D(unit.tile) + ": would board, but its walk (" + onFoot.reason + ") gets it as near"); return onFoot; }
            }
        }
        if (Trace != null) Trace("   " + unit.name.Replace("(Clone)", "") + D(unit.tile) + ": boards rather than " + onFoot.kind + " (" + onFoot.reason + ")");
        return ba.Value;
    }

    /// <summary>
    /// A transport that has a supply unit aboard belongs to it: its move is the supply
    /// logic's. The ride the supply unit planned (a chain leap, a ride to its front) if it has one; else,
    /// one of a front's own moves with its front (toward the front's nearest unit), and a link of a chain
    /// holds where it is (the chain's network moves it, by a leap). A rider that would not get nearer its
    /// goal is let out first.
    /// </summary>
    /// <summary>
    /// The trucks a fighting unit may ride along on with a supply unit this turn: those taking a front's own
    /// supply unit to its front (AILogistics.rides), and each chain link's truck, going where its link is
    /// planned to stand (AILogistics.linkTiles).
    /// </summary>
    List<KeyValuePair<SupplyPoint, HexTactica.AI.AILogistics.Ride>> RidesAlong() {
        List<KeyValuePair<SupplyPoint, HexTactica.AI.AILogistics.Ride>> all = new List<KeyValuePair<SupplyPoint, HexTactica.AI.AILogistics.Ride>>(logistics.rides);
        foreach (KeyValuePair<SupplyPoint, Unit> kv in logistics.chainTrucks) {
            HexTile to;
            if (kv.Value == null || !logistics.linkTiles.TryGetValue(kv.Key, out to) || to == null) continue;
            all.Add(new KeyValuePair<SupplyPoint, HexTactica.AI.AILogistics.Ride>(kv.Key, new HexTactica.AI.AILogistics.Ride { truck = kv.Value, to = to, task = null }));
        }
        return all;
    }

    /// <summary>What we know of the enemy's forces, kept from turn to turn (AIKnowledge).</summary>
    readonly AIKnowledge knowledge = new AIKnowledge();

    /// <summary>Last turn's chain trucks (AILogistics.chainTrucks): a truck keeps the link it was coming for.</summary>
    Dictionary<SupplyPoint, Unit> lastChainTrucks;

    // ------------------------------------------------------------------ sea lift

    /// <summary>Where <paramref name="u"/> wants to be: its front's ground (its staging tile while it gathers, else its objective), else the campaign's objective.</summary>
    HexTile GroundOf(Unit u) {
        Front f = FrontOf(u);
        if (f != null) { HexTile g = f.staging && f.stagingTile != null ? f.stagingTile : f.objectiveTile; if (g != null) return g; }
        return AISupplyChain.Objective(map);
    }

    /// <summary>
    /// A land unit whose ground is across water, with no ship to get into where it stands: a step toward the naval yard it
    /// walks to soonest, while we have a ship to take it over (or one being built). Null: beside the yard already, or no ship.
    /// </summary>
    AIAction? SeaLiftWalk(Unit unit) {
        // The ship coming for it: of ours with room for it, the one it meets soonest (AIMap.Meeting, as the ship reckons it).
        Unit ship = null; HexTile shore = null; int best = int.MaxValue;
        foreach (Unit t in map.ownUnits) {
            if (!AIAssault.SeaLiftShip(t, map) || !Transporting.CanCarry(t, unit)) continue;
            HexTile w, l;
            if (!map.Meeting(t, unit, out w, out l)) continue;
            int d = map.Travel(unit, unit.tile, l) + t.tile.Distance(w);
            if (d < best || (d == best && CombatMath.Precedes(t.tile, ship.tile))) { best = d; ship = t; shore = l; }
        }
        if (ship == null || shore == null || unit.tile == shore || unit.tile.Distance(ship.tile) <= 1) return null;
        HexTile step = AITransportPlanner.SafeStepToward(unit, shore, map.ReachHorizon(unit), map, false);
        if (step == null || step == unit.tile) return null;
        return AIAction.Move(unit, step, 0f, "sea lift: walks to the shore (" + shore.x + "," + shore.y + ") to meet " + ship.name.Replace("(Clone)", "") + " (" + ship.tile.x + "," + ship.tile.y + ")");
    }

    /// <summary>
    /// A ship carrying supply puts a supply unit down on the shore beside it when that leaves none of our units out of
    /// supply and supplies more: units of ours that were out of it, or more land. On land a supply unit relays supply
    /// only standing on supplied ground, so the one that keeps a beach supplied from the water stays aboard (moved ashore,
    /// it and the beach would be cut off: no gain); a second or third, or one beside a shore supplied otherwise, goes
    /// ashore to carry supply inland. Not while troops are aboard (they land first), nor one riding along with troops.
    /// </summary>
    AIAction? SupplyAshore(Unit ship) {
        if (ship == null || ship.tile == null || !LocomotionRules.IsNaval(ship.locomotion) || AIAssault.Riders(ship).Count > 0) return null;
        List<Unit> hubs = new List<Unit>();
        foreach (Unit x in ship.transported) if (x != null && x.Hub != null && !x.Hub.producer && !HexTactica.AI.AILogistics.RidesAlong(player, x)) hubs.Add(x);
        if (hubs.Count == 0) return null;
        bool shore = false;
        foreach (HexTile n in ship.tile.neighbors) if (n != null && n.terrain != null && n.terrain.elevation >= 0) { shore = true; break; }
        if (!shore) return null;
        List<Unit> ours = new List<Unit>();
        foreach (Unit u in player.units) if (u != null && u.tile != null && u.trasnporter == null && u.Hub == null && !LocomotionRules.IsNaval(u.locomotion) && !LocomotionRules.IsAirborne(u.locomotion)) ours.Add(u);
        SupplyNetwork.Result now = SupplyNetwork.SolveMoved(player, new Dictionary<SupplyPoint, HexTile>());
        // (Land gained counts across the water from home: more of our own shore supplied is no reason.)
        HexTile home = null;
        foreach (Unit u in player.units) if (u != null && u.tile != null && u.Hub != null && u.Hub.producer) { home = u.tile; break; }
        int landNow = SuppliedLand(now, home);
        Unit bestHub = null; HexTile bestAt = null; int bestUnits = 0, bestLand = 0;
        foreach (Unit h in hubs) {
            foreach (HexTile n in Transporting.UnloadOptions(ship, h)) {
                if (n == null || n.terrain == null || n.terrain.elevation < 0 || n.occupier != null) continue;
                SupplyNetwork.Result r = SupplyNetwork.SolveMoved(player, new Dictionary<SupplyPoint, HexTile> { { h.Hub, n } });
                if (!r.IsSupplied(n)) continue;   // cut off there: it would supply nothing
                int gained = 0; bool loses = false;
                foreach (Unit u in ours) {
                    bool before = now.IsSupplied(u.tile), after = r.IsSupplied(u.tile);
                    if (before && !after) { loses = true; break; }
                    if (!before && after) gained++;
                }
                if (loses) continue;
                int land = SuppliedLand(r, home) - landNow;
                if (gained == 0 && land < 3) continue;
                if (gained > bestUnits || (gained == bestUnits && land > bestLand) || (gained == bestUnits && land == bestLand && bestAt != null && CombatMath.Precedes(n, bestAt))) {
                    bestHub = h; bestAt = n; bestUnits = gained; bestLand = land;
                }
            }
        }
        if (bestHub == null) return null;
        return AIAction.Disembark(ship, bestHub, bestAt, "supply ashore: puts " + bestHub.name.Replace("(Clone)", "") + " down at (" + bestAt.x + "," + bestAt.y + "): " + bestUnits + " more of our units and " + bestLand + " more tiles of land in supply, none of ours left out");
    }

    int SuppliedLand(SupplyNetwork.Result r, HexTile home) {
        int n = 0;
        foreach (KeyValuePair<HexTile, int> kv in r.depth)
            if (kv.Value > 0 && kv.Key.terrain != null && kv.Key.terrain.elevation >= 0 && (home == null || map.AcrossWater(home, kv.Key))) n++;
        return n;
    }

    bool CarriesSupply(Unit truck, out AIAction action) {
        action = default(AIAction);
        if (logistics == null || truck == null || truck.tile == null || !Transporting.IsTransport(truck)) return false;
        // Aboard another transport (a helicopter landed on a ship): it cannot drive anywhere; it decides as cargo.
        if (truck.trasnporter != null) return false;
        Unit cargo = null;
        foreach (Unit c in truck.transported) if (c != null && c.Hub != null && !c.Hub.producer) { cargo = c; break; }
        if (cargo == null) return false;
        SupplyPoint hub = cargo.Hub;
        // A ship with troops aboard too (a convoy) and no ride booked by its supply unit: it goes as their ride goes (the
        // assault ride, which takes only a transport with no supply booking), its supply aboard throughout. With a ride
        // booked (troops that got in to cross with the supply), the supply drives it and lets them out where it lands;
        // the two rules agree, so one of them always drives the ship. (Both declined it: it held for turns.)
        if (LocomotionRules.IsNaval(truck.locomotion) && AIAssault.Riders(truck).Count > 0 && !transportAssignments.ContainsKey(truck)) return false;
        // Its supply unit got in to ride along with troops (AILogistics.RideAlong) and none are aboard yet: it goes for
        // them as an empty ship would (AIAssault.Fetch), the supply aboard; with none to fetch, the supply decides.
        if (AIAssault.SeaLiftShip(truck, map) && AIAssault.Riders(truck).Count == 0 && HexTactica.AI.AILogistics.RidesAlong(player, cargo)) {
            AIAction? fa = AIAssault.Fetch(truck, map, Profile, soughtRiders, (System.Func<Unit, HexTile>)GroundOf);
            if (fa.HasValue) { action = fa.Value; return true; }
        }
        // Relieved (Relieve): the step it was relieved to make.
        HexTile upTo;
        if (relieved.TryGetValue(hub, out upTo) && upTo.occupier == null && !CutsOff(hub, upTo)) {
            action = AIAction.Move(truck, upTo, 0f, "carries its supply unit: relieved, moves up");
            return true;
        }
        TransportPlan plan;
        if (!transportAssignments.TryGetValue(truck, out plan) || plan == null || plan.cargo != cargo) {
            plan = null;
            // Its supply unit has not decided yet this turn: it decides now (the plan it hands the truck).
            AIAction ignored;
            if (cargo.active && LogisticsAction(hub, out ignored)) transportAssignments.TryGetValue(truck, out plan);
            if (plan != null && plan.cargo != cargo) plan = null;
        }
        // Got in this turn to be carried (AIFixes.SupplyBoards): placed now over the transport's drive (AISupplyPlanner, aboard).
        // Where it was walking to (a link's post, its front): as far that way as its transport takes it tonight, linked and
        // safe; else wherever the supply planner, aboard, puts it.
        HexTile intent;
        if (HexTactica.AI.AIFixes.SupplyBoards && boardedThisTurn.Contains(cargo) && AITransportRoutes.Plans(truck) && (plan == null || (plan.dropoff == truck.tile && plan.rendezvous == truck.tile))) {
            TransportPlan placed = null;
            if (boardIntent.TryGetValue(cargo, out intent) && intent != null) {
                SupplyNetwork.Result without = SupplyNetwork.SolveWithout(player, hub);
                MoveField drive = map.ReachThisTurn(truck);
                HexTile go = null; int gd = map.Travel(cargo, truck.tile, intent);
                foreach (HexTile x in drive.Tiles) {
                    if (x == truck.tile || !drive.ReachableThisTurn(x) || !AIPath.CanFinishTurnOn(truck, x) || x.occupier != null || !AIAir.MayEndOn(truck, x, map) || AIAir.BlocksBuildSlot(truck, x, map)) continue;
                    int d = map.Travel(cargo, x, intent);
                    if (d > gd || (d == gd && go != null && !CombatMath.Precedes(x, go))) continue;
                    if (map.KnownLoss(truck, x) > Mathf.Max(0f, Profile.chainRiskTolerance) || !SupplyNetwork.WithinMoveOfSupply(truck, x, without)) continue;
                    go = x; gd = d;
                }
                if (go != null) placed = new TransportPlan { cargo = cargo, transport = truck, rendezvous = truck.tile, dropoff = go, destination = go, stayAboard = true };
            } else placed = AISupplyPlanner.PlanHub(hub, map, Profile, reservedTransports);
            if (placed != null && placed.transport == truck && placed.dropoff != null) { plan = placed; transportAssignments[truck] = plan; }
        }
        // Holding off a shore (no ride elsewhere this turn): a supply unit goes ashore when that supplies more and leaves
        // none of ours out (SupplyAshore).
        if (plan == null || plan.dropoff == null || plan.dropoff == truck.tile) {
            AIAction? ashore = SupplyAshore(truck);
            if (ashore.HasValue) { action = ashore.Value; return true; }
        }
        HexTile to = null;
        string why;
        if (plan != null) { to = plan.dropoff; why = "carries its supply unit: "; }
        else {
            HexTactica.AI.AILogistics.Task t;
            if (logistics.tacticalOf.TryGetValue(hub, out t)) {
                HexTile near; HexTactica.AI.AILogistics.NearestOf(t, cargo, map, out near);
                if (near != null) {
                    HexTile step = AITransportPlanner.SafeStepToward(truck, near, map.ReachHorizon(truck), map, true);
                    if (step != null && step != truck.tile && !CutsOff(hub, step)) to = step;
                }
                why = "carries its front's supply unit with the front";
            } else why = "carries a link of the chain: holds with the chain";
            plan = new TransportPlan { cargo = cargo, transport = truck, rendezvous = truck.tile, dropoff = to ?? truck.tile, destination = to ?? truck.tile, stayAboard = true };
            transportAssignments[truck] = plan;
        }
        // Step 3 (AIFixes.Replan): a spare supply unit aboard — not a link, not on its way to its front — and riders aboard
        // too: the transport goes where it is worth more, for the supply or for the riders (the supply rides along either way).
        if (HexTactica.AI.AIFixes.Replan && !AITransportPlanner.KeepsAboard(cargo) && !logistics.chainOf.ContainsKey(hub) && !logistics.rides.ContainsKey(hub)) {
            List<Unit> aboard = new List<Unit>();
            foreach (Unit r in truck.transported) if (r != null && r != cargo && r.Hub == null && r.Firepower > 0) aboard.Add(r);
            if (aboard.Count > 0) {
                AITransportRoutes.Route rr = AITransportRoutes.ForRiders(truck, map, GroundOf, null, aboard);
                if (rr != null && rr.end != null && rr.value > plan.gain && rr.end != plan.dropoff) {
                    if (Trace != null) Trace("   " + truck.name.Replace("(Clone)", "") + D(truck.tile) + ": its riders' ride to " + D(rr.end) + " (worth " + rr.value.ToString("0") + ") over its spare supply unit's to " + D(plan.dropoff) + " (worth " + plan.gain.ToString("0") + ")");
                    plan = new TransportPlan { cargo = cargo, transport = truck, rendezvous = truck.tile, dropoff = rr.end, destination = rr.end, stayAboard = true, gain = rr.value };
                    transportAssignments[truck] = plan;
                    why = "carries its riders, its supply unit aboard: ";
                }
            }
        }
        // Riders who would not get nearer their goal get out here — before it moves. One that holds keeps them (AIFixes.HoldKeepsRiders):
        // they get off themselves if they would rather walk (AIFixes.RidersLeave).
        HexTile end = plan.dropoff ?? truck.tile;
        if (!(HexTactica.AI.AIFixes.HoldKeepsRiders && end == truck.tile && AITransportRoutes.Plans(truck)))
        foreach (Unit r in truck.transported) {
            if (r == null || r == cargo || r.Hub != null) continue;
            // It got in this turn for this ride (judged then, from where it stood): not judged again from the truck's tile.
            if (boardedThisTurn.Contains(r) && riderGoal.ContainsKey(r)) continue;
            Front f = FrontOf(r);
            // The same goal it got in for (AIAssault.Board's ground): its staging tile while its front gathers, else the objective.
            HexTile goal;
            if (!riderGoal.TryGetValue(r, out goal) || goal == null)
                goal = f != null && f.staging && f.stagingTile != null ? f.stagingTile : f != null && f.objectiveTile != null ? f.objectiveTile : AISupplyChain.Objective(map);
            if (goal == null) continue;
            Dictionary<HexTile, int> steps = map.LandSteps(goal);
            int now, then;
            if (steps == null || !steps.TryGetValue(truck.tile, out now)) continue;
            if (!steps.TryGetValue(end, out then)) then = int.MaxValue;
            if (then < now) continue;
            List<HexTile> off = Transporting.UnloadOptions(truck, r);
            if (off.Count == 0) continue;
            off.Sort((x, y) => { int a = (steps.ContainsKey(x) ? steps[x] : int.MaxValue).CompareTo(steps.ContainsKey(y) ? steps[y] : int.MaxValue); return a != 0 ? a : CombatMath.CompareTiles(x, y); });
            action = AIAction.Disembark(truck, r, off[0], "lets out a rider the supply's ride takes no nearer its goal");
            return true;
        }
        action = AITransportPlanner.TransportAction(truck, plan, map);
        // Others hang from it: it holds as a link where it is until another supply unit relieves it (Relieve).
        // (Others hang from it: KeepLinks holds it where it is, as a link, until another supply unit relieves it.)
        if (!string.IsNullOrEmpty(why) && action.reason != null && !action.reason.StartsWith(why)) action.reason = why + " — " + action.reason;
        return true;
    }

    AIAction DecideForUnit(Unit unit) {
        if (unit == null) return AIAction.Wait(null, "null");
        // A carrier: it holds for the aircraft landing on it, or (empty) sails toward ours (AIAir.DecideCarrier).
        if (AIAir.IsCarrier(unit)) { AIAction? ca = AIAir.DecideCarrier(unit, map); if (ca.HasValue) return ca.Value; }
        // A unit that strikes ground or from afar (Strikes): the best tile to strike, if one is worth it (AIStrike).
        if (unit.StrikesArea && map != null) {
            AIAction? strike = AIStrike.Decide(unit, map);
            if (strike.HasValue) return strike.Value;
            // A unit spent by its strike that sees nothing worth it holds rather than strike at whatever is near
            // (a unit that cannot move has nothing else to do).
            if (unit.selfDestructs && unit.moveRange <= 0) return AIAction.Wait(unit, "holds its strike: nothing worth " + AIStrike.SpendShare.ToString("0%") + " of it in range");
        }
        AIWorld.NoAssist = noAssist.Count > 0 ? noAssist : null;
        AITactical.Intents = intents;
        AITactical.Assignments = assignments;

        Front front = FrontOf(unit);
        Posture posture = front != null ? front.posture : Posture.Defensive;


        // Riding along: a fighting unit out of contact beside a truck carrying one of
        // a front's own supply units to its front, or a chain link to its place (RidesAlong), with room for
        // both, gets in if the truck sets down nearer its own goal than it could walk; the truck lets it out
        // where it stops.
        if (logistics != null && unit.Firepower > 0 && unit.Hub == null && unit.trasnporter == null
            && unit.locomotion == Locomotion.Boots && map.TurnsToContact(unit) > Profile.objectiveContactTurns) {
            HexTile goal = front != null && front.objectiveTile != null ? front.objectiveTile : AISupplyChain.Objective(map);
            Dictionary<HexTile, int> toGoal = goal != null ? map.LandSteps(goal) : null;
            int mine;
            if (toGoal != null && toGoal.TryGetValue(unit.tile, out mine))
                foreach (KeyValuePair<SupplyPoint, HexTactica.AI.AILogistics.Ride> kv in RidesAlong()) {
                    Unit truck = kv.Value.truck; Unit cargo = kv.Key.myUnit;
                    int there;
                    if (truck == null || truck.tile == null || cargo == null || !toGoal.TryGetValue(kv.Value.to, out there) || there > mine - Mathf.Max(1, unit.moveRange)) continue;
                    if (!Transporting.CanBoardFrom(truck, unit)) continue;
                    // Only if its supply unit gets in this turn too (already aboard, or beside it).
                    bool cargoAboard = cargo.trasnporter == truck;
                    if (!cargoAboard && !Transporting.CanBoardFrom(truck, cargo)) continue;
                    int need = Mathf.Max(1, unit.weight) + (cargoAboard ? 0 : Mathf.Max(1, cargo.weight));
                    if (Transporting.FreeWeight(truck) < need || truck.transported.Count + (cargoAboard ? 1 : 2) > truck.transportSlots) continue;
                    return AIAction.Board(unit, truck, unit.tile, "rides along with the supply to (" + kv.Value.to.x + "," + kv.Value.to.y + ")");
                }
        }

        // A rider whose transport has acted and held where it stood (AIFixes.RidersLeave): it would rather walk — it gets off on
        // its own, onto the tile beside nearest its ground, and decides from there. (Not the wounded riding to mend.)
        if (HexTactica.AI.AIFixes.RidersLeave && unit.Hub == null && unit.Firepower > 0 && unit.trasnporter != null && unit.trasnporter.trasnporter == null
            && !unit.trasnporter.active && unit.trasnporter.tile != null && AITransportRoutes.Plans(unit.trasnporter)
            && turnStart.ContainsKey(unit.trasnporter) && turnStart[unit.trasnporter] == unit.trasnporter.tile && !AIAssault.Wounded(unit, Profile, map)) {
            HexTile g = GroundOf(unit);
            if (g != null && !map.AcrossWater(unit.trasnporter.tile, g)) {
                int here = map.Travel(unit, unit.trasnporter.tile, g);
                HexTile best = null; int bd = here;
                foreach (HexTile n in Transporting.UnloadOptions(unit.trasnporter, unit)) {
                    int d = map.Travel(unit, n, g);
                    if (d < bd || (d == bd && best != null && CombatMath.Precedes(n, best))) { bd = d; best = n; }
                }
                if (best == null && here > 0) foreach (HexTile n in Transporting.UnloadOptions(unit.trasnporter, unit)) { int d = map.Travel(unit, n, g); if (d <= here && (best == null || CombatMath.Precedes(n, best))) best = n; }
                if (best != null && here > 0) return AIAction.Disembark(unit.trasnporter, unit, best, "its transport held: gets off at " + D(best) + " to walk toward " + D(g));
            }
        }
        // Riding to the assault: aboard, it stays in until it is put down to strike; far from the fight,
        // it gets in a transport.
        if (unit.Hub == null) {
            if (unit.trasnporter != null && !AIAssault.CarriesHub(unit.trasnporter)) {
                Front rf = FrontOf(unit);
                AIAssault.HasFront = rf != null;
                HexTile rground = rf == null ? null : rf.staging && rf.stagingTile != null ? rf.stagingTile : rf.objectiveTile;
                AIAction? ra = AIAssault.RiderAction(unit, rf != null && rf.posture == Posture.Aggressive && !rf.staging, map, Profile, rf != null && (rf.posture != Posture.Aggressive || rf.staging) ? rground : null, GroundOf(unit));
                if (ra.HasValue) return ra.Value;
            }
        }

        // Mission objectives narrow the possibility space rather than commanding units,
        // which is what lets them compose with tactics instead of overriding them.
        if (objective != null && objective.OverridesTactics(unit, map)) {
            AIAction directed = objective.Decide(unit, map, Profile, posture);
            if (!directed.IsNothing) return directed;
        }

        SupplyPoint hub = unit.Hub;
        if (hub != null) {
            if (hub.producer) return AIAction.Wait(unit, "HQ holds");
            // The real move is planned on the real board: the ghost has served its purpose.
            map.ClearGhost(hub);

            // A link of the supply chain: planned again now, with the supply units that have
            // already moved where they are and the army where it went.
            if (logistics != null) {
                AIAction la;
                if (LogisticsAction(hub, out la)) {
                    float dty; logistics.duty.TryGetValue(hub, out dty);
                    string role = logistics.chainOf.ContainsKey(hub) ? "chain" : logistics.tacticalOf.ContainsKey(hub) ? "own" : "none";
                    if (Trace != null) Trace("   supply at (" + unit.tile.x + "," + unit.tile.y + ")" + (unit.trasnporter != null ? " aboard" : "") + " [" + role + ", duty " + dty.ToString("0") + (logistics.dutied.Contains(hub) ? "+" : "") + "]: " + la.kind + (la.destination != null ? " to (" + la.destination.x + "," + la.destination.y + ")" : "") + " - " + la.reason);
                    return la;
                }
            }
            CampaignObjective job = campaign != null && logistics == null ? campaign.ObjectiveOf(hub) : null;
            if (job != null && unit.trasnporter == null) {
                // A task force's supply: its own chain toward where it gathers, and once it has gone in, on
                // toward its objective — never ahead of its army either way. (Aimed at the staging ground
                // for good, the supply stopped there, the army would not leave its supply, and a task force
                // on an undefended HQ stood 10 tiles short of it for 11 turns.)
                List<Unit> moved = new List<Unit>();
                foreach (SupplyPoint h in job.hubs) if (h != null && h.myUnit != null && !h.myUnit.active) moved.Add(h.myUnit);
                AISupplyChain.Plan now = AISupplyChain.Make(map, moved, job.went || job.staging == null ? job.target : job.staging, job.hubs, job.units);
                HexTile link;
                if (now.links.TryGetValue(hub, out link)) {
                    if (link == unit.tile) return AIAction.Wait(unit, "supply for " + job.Id + ": holds this link");
                    return AIAction.Move(unit, link, 0f, "supply for " + job.Id + ": link moves up (" + now.reachSteps + " steps short)");
                }
            }
            if (job == null && logistics == null) {
                List<Unit> moved = new List<Unit>();
                foreach (SupplyPoint h in map.ownHubs) if (h != null && h.myUnit != null && !h.myUnit.active) moved.Add(h.myUnit);
                List<SupplyPoint> free = null;
                if (campaign != null) { free = new List<SupplyPoint>(); foreach (SupplyPoint h in map.ownHubs) if (campaign.ObjectiveOf(h) == null) free.Add(h); }
                AISupplyChain.ReservedTrucks = new HashSet<Unit>(reservedTransports);
                foreach (Unit t in transportAssignments.Keys) AISupplyChain.ReservedTrucks.Add(t);
                AISupplyChain.Plan now;
                try { now = AISupplyChain.Make(map, moved, null, free, null); } finally { AISupplyChain.ReservedTrucks = null; }
                AISupplyChain.Leap ride;
                if (now.leaps.TryGetValue(hub, out ride)) {
                    // A supply leap: into the truck (or staying in it), and the truck takes it to the far edge of supply.
                    transportAssignments[ride.truck] = new TransportPlan { cargo = unit, transport = ride.truck, rendezvous = ride.truck.tile, dropoff = ride.tile, destination = ride.tile, stayAboard = true };
                    reservedTransports.Add(ride.truck);
                    if (Trace != null) Trace("   supply leap: " + unit.name.Replace("(Clone)", "") + " with the truck at (" + ride.truck.tile.x + "," + ride.truck.tile.y + ") to (" + ride.tile.x + "," + ride.tile.y + "); supply " + now.reachSteps + " steps from the objective");
                    if (unit.trasnporter == ride.truck) return AIAction.Wait(unit, "supply chain: rides its truck to (" + ride.tile.x + "," + ride.tile.y + ")");
                    return AIAction.Board(unit, ride.truck, ride.board, "supply chain: boards a truck for a leap");
                }
                HexTile link;
                if (unit.trasnporter == null && now.links.TryGetValue(hub, out link)) {
                    if (link == unit.tile) return AIAction.Wait(unit, "supply chain: holds this link");
                    return AIAction.Move(unit, link, 0f, "supply chain: link moves up (supply " + now.reachSteps + " steps from the objective)");
                }
            }

            // (Aboard, the supply planner places it over its transport's drive — AIFixes.CarriedCandidates — by what it
            // supplies and what it risks, not by the leap's reach alone: two trucks leapt to the edge of supply and were
            // destroyed there the next turn.)
            AIAction leap;
            if (!(HexTactica.AI.AIFixes.CarriedCandidates && unit.trasnporter != null && AITransportRoutes.Plans(unit.trasnporter)) && SupplyLeap(hub, out leap)) return leap;

            TransportPlan plan = KeepAboard(AISupplyPlanner.PlanHub(hub, map, Profile, reservedTransports), unit);
            if (plan == null && unit.trasnporter != null) plan = UnloadHere(unit);
            if (plan != null) {
                if (plan.transport != null) {
                    transportAssignments[plan.transport] = plan;
                    reservedTransports.Add(plan.transport);
                }
                return AITransportPlanner.NextAction(plan, map, Profile);
            }
            return AIAction.Wait(unit, "hub: no better position");
        }

        if (unit.trasnporter != null) {
            // Aboard with nowhere better to be carried: get off here.
            TransportPlan off = UnloadHere(unit);
            if (off != null) { transportAssignments[off.transport] = off; reservedTransports.Add(off.transport); }
            return AIAction.Wait(unit, "aboard transport");
        }

        PlanStep step;
        if (planned.TryGetValue(unit, out step) && step.group > 0 && step.kind != null && step.kind.StartsWith("battle")) {
            // A battle plan runs only while it can still make its kill: earlier blows may have
            // driven the target out of reach or done less than forecast. Then the rest of the plan
            // is dropped and those units decide alone.
            List<PlanStep> rest = new List<PlanStep>();
            foreach (PlanStep s in planned.Values) if (s.group == step.group) rest.Add(s);
            rest.Sort((a, b) => planOrder.IndexOf(a).CompareTo(planOrder.IndexOf(b)));
            if (!AICoordinator.StillKills(rest, map)) {
                foreach (PlanStep s in rest) planned.Remove(s.unit);
                if (Trace != null) Trace("   battle plan on " + step.target.name.Replace("(Clone)", "") + " can no longer kill; " + rest.Count + " units decide alone");
            }
        }
        if (planned.TryGetValue(unit, out step)) {
            planned.Remove(unit);
            if (!AIPlan.StillValid(step, map)) {
                PlanStep fresh = AICoordinator.Refresh(step, map);
                if (fresh != null && AIPlan.StillValid(fresh, map)) step = fresh;
            }
            if (AIPlan.StillValid(step, map)) {
                string why = "group " + step.kind + ": " + step;
                if (step.target != null && (step.stop == null || step.stop == unit.tile)) return AIAction.Strike(unit, step.target, 0f, why);
                if (step.target != null) return AIAction.MoveStrike(unit, step.stop, step.target, 0f, why);
                if (step.stop != null && step.stop != unit.tile) return AIAction.Move(unit, step.stop, 0f, why);
                return AIAction.Wait(unit, why + " (hold)");
            }
            if (Trace != null) Trace("   " + unit.name.Replace("(Clone)", "") + ": planned step no longer possible (" + step + "); deciding alone");
        }

        // A rider that can take a building beside its transport: put down onto it (the enemy HQ first).
        if (Transporting.IsTransport(unit) && unit.transported.Count > 0 && unit.tile != null) {
            foreach (Unit r in unit.transported) {
                if (r == null || r.Hub != null || !Building.CanCapture(r)) continue;
                HexTile best = null; bool bestHQ = false;
                foreach (HexTile n in Transporting.UnloadOptions(unit, r)) {
                    Building b = n.building;
                    if (b == null || !Player.Hostile(b.owner, player) || !b.Capturable) continue;
                    if (best == null || (b.IsHQ && !bestHQ) || (b.IsHQ == bestHQ && CombatMath.Precedes(n, best))) { best = n; bestHQ = b.IsHQ; }
                }
                if (best != null) return AIAction.Disembark(unit, r, best, "lets its rider off onto " + best.building.name.Replace("(Clone)", "") + " (" + best.x + "," + best.y + ") to take it");
            }
        }
        // Step 3 (AIFixes.Replan): planned for a supply unit that has decided and did not get in — the plan is dropped; the
        // transport chooses with what is actually aboard (riders, or nobody).
        TransportPlan stale;
        if (HexTactica.AI.AIFixes.Replan && Transporting.IsTransport(unit) && transportAssignments.TryGetValue(unit, out stale) && stale != null && stale.stayAboard
            && stale.cargo != null && stale.cargo.Hub != null && stale.cargo.trasnporter != unit && !stale.cargo.active
            && !(stale.rendezvous != null && stale.cargo.tile != null && stale.cargo.tile.Distance(stale.rendezvous) <= Mathf.Max(1, stale.cargo.moveRange) + 1 && stale.rendezvous != unit.tile)) {
            // (One walking to meet it, to board next turn, keeps it: the transport closes on the meeting.)
            if (Trace != null) Trace("   " + unit.name.Replace("(Clone)", "") + D(unit.tile) + ": planned for the supply unit " + D(stale.cargo.tile) + ", which did not get in: chooses again");
            transportAssignments.Remove(unit);
            supplyTransports.Remove(unit);
        }
        // An armed transport (a recon carrying a marine) whose rider asked to be put down here: it lets it off
        // first, then fights as it will. (A marine rode beside the enemy HQ for four turns, never let off.)
        // Riding to the assault: a transport with fighting units aboard and no supply duty.
        if (Transporting.IsTransport(unit) && !transportAssignments.ContainsKey(unit)) {
            List<Unit> riders = AIAssault.Riders(unit);
            if (riders.Count > 0) {
                Front rf = FrontOf(riders[0]);
                AIAssault.HasFront = rf != null;
                if (Trace != null) Trace("   assault ride: " + unit.name.Replace("(Clone)", "") + " with " + riders.Count + " aboard, front " + (rf != null ? rf.posture + " objective " + D(rf.objectiveTile) : "none"));
                // Toward the fight when their front attacks (the nearest enemy we know of); a front holding its ground
                // (or gathering): to its ground (its staging tile, else its objective), not out to the enemy.
                bool attacking = rf == null || (rf.posture == Posture.Aggressive && !rf.staging);
                HexTile goal = attacking ? (NearestEnemyTile(unit) ?? (rf != null ? rf.objectiveTile : null))
                                         : (rf.staging && rf.stagingTile != null ? rf.stagingTile : rf.objectiveTile);
                // A ship crossing with troops keeps the landing it set out for until they are ashore (their ground can change
                // from turn to turn; the ship turned back mid-crossing each time it did). It sets out for the ground of the
                // first rider whose ground is across the water.
                if (AIAssault.SeaLiftShip(unit, map)) {
                    HexTile landing;
                    if (!crossing.TryGetValue(unit, out landing) || landing == null) {
                        landing = null;
                        foreach (Unit r in riders) { HexTile g = GroundOf(r); HexTile from = turnStart.ContainsKey(r) && turnStart[r] != null ? turnStart[r] : unit.tile; if (g != null && map.AcrossWater(from, g)) { landing = g; break; } }
                        if (landing == null) foreach (Unit r in riders) { HexTile g = GroundOf(r); if (g != null && g.terrain != null && g.terrain.elevation >= 0) { landing = g; break; } }
                        if (landing != null) crossing[unit] = landing;
                    }
                    if (landing != null) goal = landing;
                }
                // Landing on ground without our supply: it does not cross before its supply unit is aboard (AILogistics.RideAlong).
                if (AIAssault.SeaLiftShip(unit, map) && !AIAssault.CarriesHub(unit)) {
                    AIAction? meet = ToMeetSupply(unit, "before crossing to land without our supply");
                    if (meet.HasValue) return meet.Value;
                }
                long __as = AIPerf.Begin();
                AIAction? ra = AIAssault.TransportAction(unit, goal, rf != null && rf.posture == Posture.Aggressive, map, Profile, !attacking);
                AIPerf.End("assault: transport with riders", __as);
                if (Trace != null) Trace("   assault ride: " + unit.name.Replace("(Clone)", "") + " goal " + D(goal) + (ra.HasValue ? " -> " + ra.Value.kind + " (" + ra.Value.reason + ")" : " -> nothing: decides as it would empty"));
                // Step 3 (AIFixes.Replan): no strike to put them down for — it ends where the ride is worth most to those
                // aboard (each toward its own ground), as its route was planned, rather than a step toward the first one's.
                if (HexTactica.AI.AIFixes.Replan && ra.HasValue && !LocomotionRules.IsNaval(unit.locomotion) && AITransportRoutes.Plans(unit)
                    && (ra.Value.kind == AIActionKind.Wait || (ra.Value.kind == AIActionKind.Move && ra.Value.reason != null && ra.Value.reason.StartsWith("assault ride: moves up")))) {
                    AITransportRoutes.Route rr = AITransportRoutes.ForRiders(unit, map, GroundOf, null, riders);
                    if (rr != null && rr.end != null && rr.end != unit.tile && rr.value > 0f) {
                        if (Trace != null) Trace("   assault ride: " + unit.name.Replace("(Clone)", "") + " takes its " + riders.Count + " to " + D(rr.end) + " (worth " + rr.value.ToString("0") + "), was: " + ra.Value.reason);
                        AIAction mv = AIAction.Move(unit, rr.end, 0f, "ride: takes its " + riders.Count + " aboard to " + D(rr.end) + ", nearest their ground");
                        mv.forRiders = true; return mv;
                    }
                }
                if (ra.HasValue) { AIAction r = ra.Value; r.forRiders = true; return r; }
            }
        }
        if (Transporting.IsTransport(unit) && unit.Firepower > 1) {
            TransportPlan off;
            if (transportAssignments.TryGetValue(unit, out off) && off != null && off.cargo != null && off.cargo.trasnporter == unit && off.dropoff == unit.tile && !off.stayAboard)
                return AITransportPlanner.TransportAction(unit, off, map);
        }
        if (Transporting.IsTransport(unit) && unit.Firepower <= 1) {
            TransportPlan assignment;
            // A chain link's truck (AILogistics.chainTrucks) that comes before its link this turn: its link
            // decides now, which tells the truck where to meet it.
            if (!transportAssignments.ContainsKey(unit) && logistics != null && unit.transported.Count == 0)
                foreach (KeyValuePair<SupplyPoint, Unit> kv in logistics.chainTrucks) {
                    if (kv.Value != unit || kv.Key.myUnit == null || !kv.Key.myUnit.active || kv.Key.myUnit.tile == null) continue;
                    AIAction ignored;
                    LogisticsAction(kv.Key, out ignored);
                    break;
                }
            if (transportAssignments.TryGetValue(unit, out assignment)) {
                return AITransportPlanner.TransportAction(unit, assignment, map);
            }
            if (unit.transported.Count > 0) {
                // Carrying someone nobody planned for: put them down.
                TransportPlan drop = UnloadHere(unit.transported[0]);
                if (drop != null) return AITransportPlanner.TransportAction(unit, drop, map);
            }
            // An empty ship paired with a supply unit for a crossing (AILogistics.RideAlong) fetches it, as it fetches troops.
            if (unit.transported.Count == 0 && AIAssault.SeaLiftShip(unit, map)) {
                AIAction? meet = ToMeetSupply(unit, "for a crossing to land without our supply");
                if (meet.HasValue) return meet.Value;
            }
            // An empty transport not held for supply goes back for more riders.
            if (unit.transported.Count == 0 && !supplyTransports.Contains(unit) && (logistics == null || !IsLogisticsTruck(unit))) {
                long __af = AIPerf.Begin();
                AIAction? fa = AIAssault.Fetch(unit, map, Profile, soughtRiders, (System.Func<Unit, HexTile>)GroundOf);
                AIPerf.End("assault: empty transport fetches", __af);
                if (fa.HasValue) return fa.Value;
            }
            // Held for supply with no ride planned: it keeps within a move of the supply units it could carry.
            if (unit.transported.Count == 0 && supplyTransports.Contains(unit)) {
                AIAction? keep = AIAssault.StayWithSupply(unit, map);
                if (keep.HasValue) return keep.Value;
            }
            return AITactical.DecideIdleTransport(unit, map, Profile);
        }

        // Its decision from the coordination pass, if nothing near it has changed since.
        AIAction early;
        if (firstLook.TryGetValue(unit, out early)) {
            firstLook.Remove(unit);
            string why = noAssist.Contains(unit) ? "deciding again without assist credit" : planned.ContainsKey(unit) ? "in a battle plan" : null;
            if (!noAssist.Contains(unit) && !planned.ContainsKey(unit) && NothingNearChanged(unit, early, out why)) {
                if (VerifyReuse) {
                    AIAction fresh = AITactical.Decide(unit, map, Profile, posture, front, objective);
                    bool same = fresh.kind == early.kind && fresh.destination == early.destination && fresh.target == early.target;
                    reuseChecked++; if (!same) reuseDiffered++;
                    if (Trace != null && !same) Trace("   reuse check: " + unit.name.Replace("(Clone)", "") + D(unit.tile) + " pass 1 " + early.kind + " " + D(early.destination) + " vs now " + fresh.kind + " " + D(fresh.destination));
                }
                reused++;
                string said;
                if (AITactical.DecisionLog != null && firstLookLog.TryGetValue(unit, out said)) AITactical.DecisionLog(said + "\n      (reused from the coordination pass: nothing within its reach or the enemy's changed since)");
                if (early.destination != null && early.destination != unit.tile) intents[unit] = early.destination; else intents.Remove(unit);
                return early;
            }
            notReused++;
            string kind = why == null ? "?" : why.Contains(" near it changed") ? "a unit within reach changed" : why;
            int nk; notReusedWhy.TryGetValue(kind, out nk); notReusedWhy[kind] = nk + 1;
            if (Trace != null) Trace("   " + unit.name.Replace("(Clone)", "") + D(unit.tile) + " decides again: " + why);
        }
        return AITactical.Decide(unit, map, Profile, posture, front, objective);
    }

    /// <summary>
    /// The per-turn settings the AI's helpers read from thread-static fields (who the logistics protects, the chain's
    /// links), set again at the start of every thought: in the game each thought is a task of its own, and the thread
    /// that prepared the turn need not be the one that thinks next. (With the campaign on, a threaded game differed
    /// from an unthreaded one from turn 3: the later thoughts had none of these.)
    /// </summary>
    void ApplyTurnStatics() {
        HexTactica.AI.AILogistics.Protect = logistics != null ? logistics.dutied : null;
        AISupplyChain.ProtectOnly = HexTactica.AI.AILogistics.Protect;
        HexTactica.AI.AILogistics.ProtectUnitsNow = logistics != null ? logistics.protectUnits : null;
        AISupplyChain.ProtectUnits = HexTactica.AI.AILogistics.ProtectUnitsNow;
        AITransportPlanner.ChainLinks = logistics != null ? new HashSet<SupplyPoint>(logistics.chainOf.Keys) : null;
        AIWorld.Roles = roleWorth;
    }
    Dictionary<Unit, float> roleWorth;

    /// <summary>Decisions made in the coordination pass (AICoordinator), kept for the unit's turn, and their logged reasoning.</summary>
    readonly Dictionary<Unit, AIAction> firstLook = new Dictionary<Unit, AIAction>();
    readonly Dictionary<Unit, string> firstLookLog = new Dictionary<Unit, string>();
    /// <summary>Where every unit on the board stood, and its strength, when those decisions were made.</summary>
    Dictionary<Unit, KeyValuePair<HexTile, int>> firstBoard;
    /// <summary>Counts for the harness: decisions reused, made again, and (VerifyReuse) checked against a fresh one and found different.</summary>
    public static int reused, notReused, reuseChecked, reuseDiffered;
    public static readonly Dictionary<string, int> notReusedWhy = new Dictionary<string, int>();
    /// <summary>Harness: each reused decision is also made afresh and compared (costs the time reuse saves).</summary>
    public static bool VerifyReuse;

    static string D(HexTile t) { return t == null ? "-" : "(" + t.x + "," + t.y + ")"; }

    Dictionary<Unit, KeyValuePair<HexTile, int>> BoardMarks() {
        Dictionary<Unit, KeyValuePair<HexTile, int>> d = new Dictionary<Unit, KeyValuePair<HexTile, int>>();
        foreach (Unit u in map.ownUnits) if (u != null) d[u] = new KeyValuePair<HexTile, int>(u.tile, u.Strength);
        foreach (Unit u in map.enemyUnits) if (u != null) d[u] = new KeyValuePair<HexTile, int>(u.tile, u.Strength);
        return d;
    }

    /// <summary>
    /// Has nothing changed, since the coordination pass, within reach of <paramref name="unit"/>'s decision — its
    /// own move and fire, plus the farthest any enemy can move and fire — and is that decision still open (its
    /// tile free, its target where it was)?
    /// </summary>
    bool NothingNearChanged(Unit unit, AIAction early, out string why) {
        why = null;
        if (firstBoard == null) { why = "no record of the board"; return false; }
        KeyValuePair<HexTile, int> me;
        if (!firstBoard.TryGetValue(unit, out me) || me.Key != unit.tile || me.Value != unit.Strength) { why = "it has moved or been hurt"; return false; }
        int enemyReach = 0;
        foreach (Unit e in map.enemyUnits) if (e != null && e.tile != null) enemyReach = Mathf.Max(enemyReach, (e.moveAndAttack ? e.moveRange : 0) + e.AttackRange);
        int r = unit.moveRange + Mathf.Max(1, unit.AttackRange) + enemyReach + 1;
        // reuseRadiusCap: only changes this close count (the unit's own reach plus one, at most the cap). Not the same
        // answers: a change farther off that the full radius would have caught is missed (VERIFYREUSE counts those).
        HexTile at = unit.tile;
        Func<HexTile, bool> near = t => t != null && t.Distance(at) <= r;
        foreach (KeyValuePair<Unit, KeyValuePair<HexTile, int>> kv in firstBoard) {
            Unit u = kv.Key;
            HexTile now = u != null && u.Strength > 0 ? u.tile : null;
            int str = u != null ? u.Strength : 0;
            if (now == kv.Value.Key && str == kv.Value.Value) continue;
            if (near(kv.Value.Key) || near(now)) { why = (u != null ? u.name.Replace("(Clone)", "") : "a unit") + " near it changed (" + D(kv.Value.Key) + " -> " + D(now) + ")"; return false; }
        }
        foreach (Unit u in map.enemyUnits) if (u != null && u.tile != null && !firstBoard.ContainsKey(u) && near(u.tile)) { why = "an enemy appeared near it at " + D(u.tile); return false; }
        foreach (Unit u in map.ownUnits) if (u != null && u.tile != null && !firstBoard.ContainsKey(u) && near(u.tile)) { why = "a new unit of ours near it at " + D(u.tile); return false; }
        if (early.destination != null && early.destination != unit.tile && early.destination.occupier != null) { why = "its tile is taken"; return false; }
        if (early.target != null && (early.target.Strength <= 0 || early.target.tile == null)) { why = "its target is gone"; return false; }
        return true;
    }

    /// <summary>
    /// A supply leap: a supply unit the chain has no place for crosses the
    /// edge of supply in a truck and stays aboard, linked as long as the truck could drive back
    /// onto supplied ground in one move. Its own supply then spreads from the truck, and the chain's
    /// next links are put down at its edge. On the zigzag, five supply units on foot reached 54 steps
    /// short of the enemy HQ and stopped; a truck carries the network a truck's move further each time.
    ///
    /// Aboard already: the truck goes to the tile furthest toward the chain's objective that keeps it
    /// linked, safe tonight (loadedTransportRisk), and not ahead of the army. On foot: if a free truck is where it can
    /// board this turn, and such a tile adds to the chain's reach, it boards and the truck drives.
    /// </summary>
    bool SupplyLeap(SupplyPoint hub, out AIAction action) {
        action = default(AIAction);
        Unit unit = hub.myUnit;
        if (unit == null || unit.tile == null || hub.producer) return false;
        HexTile objective = AISupplyChain.Objective(map);
        if (objective == null) return false;
        Dictionary<HexTile, int> toObj = map.LandSteps(objective);
        System.Func<HexTile, int> steps = t => { int v; return t != null && toObj.TryGetValue(t, out v) ? v : int.MaxValue; };
        SupplyNetwork.Result without = SupplyNetwork.SolveWithout(player, hub);
        int reach = int.MaxValue;
        foreach (KeyValuePair<HexTile, int> kv in without.depth) if (kv.Value > 0) { int v = steps(kv.Key); if (v < reach) reach = v; }
        if (reach == 0 || reach == int.MaxValue) return false;
        int front = int.MaxValue;
        foreach (Unit u in map.ownUnits) if (u != null && u.tile != null && u.Firepower > 0 && u.Hub == null && !LocomotionRules.NeedsBase(u.locomotion)) front = Mathf.Min(front, steps(u.tile));

        Unit truck = unit.trasnporter;
        HexTile beside = null;
        if (truck == null) {
            // A free truck it can reach and board this turn.
            MoveField walk = map.ReachThisTurn(unit);
            int bestD = int.MaxValue;
            foreach (Unit t in map.ownUnits) {
                if (t == null || t.tile == null || !Transporting.IsTransport(t) || t.Firepower > 1 || t.transported.Count > 0 || !t.active) continue;
                if (reservedTransports.Contains(t) || transportAssignments.ContainsKey(t) || !Transporting.CanCarry(t, unit)) continue;
                HexTile b = null;
                if (Transporting.CanBoardFrom(t, unit)) b = unit.tile;
                else foreach (HexTile n in t.tile.neighbors) {
                    if (n == null || !AIPath.BoardsFrom(walk, unit, t, n)) continue;
                    if (b == null || CombatMath.Precedes(n, b)) b = n;
                }
                if (b == null) continue;
                int d = unit.tile.Distance(t.tile);
                if (d < bestD) { bestD = d; truck = t; beside = b; }
            }
            if (truck == null) return false;
        } else if (!Transporting.IsTransport(truck) || truck.Firepower > 1 || truck.transported.Count > 1) return false;

        // Where the truck can be tonight with the supply unit aboard and still linked.
        MoveField drive = map.ReachThisTurn(truck);
        float caution = Mathf.Max(1f, Profile.loadedTransportRisk);
        HexTile best = null; int bestSteps = int.MaxValue;
        foreach (HexTile x in drive.Tiles) {
            if (x != truck.tile && (!drive.ReachableThisTurn(x) || !AIPath.CanFinishTurnOn(truck, x))) continue;
            if (x != truck.tile && x.occupier != null) continue;
            int sx = steps(x);
            if (sx == int.MaxValue || sx >= bestSteps) continue;
            // Supply serves the army: never ahead of it.
            if (sx < front) continue;
            if (map.ExpectedLoss(truck, x) * caution >= truck.Strength || map.ExpectedLoss(truck, x) > Mathf.Max(0f, Profile.chainRiskTolerance)) continue;
            // Linked: the truck could reach supplied ground from there in one move.
            bool linked = false;
            foreach (HexTile s in AIPath.TilesInRangeShared(x, 0, Mathf.Max(0, truck.moveRange))) {
                if (without.DepthAt(s) <= 0) continue;
                if (map.Travel(truck, x, s) <= truck.moveRange) { linked = true; break; }
            }
            if (!linked) continue;
            best = x; bestSteps = sx;
        }
        // Worth it only if its supply from there reaches further than the network does without it.
        if (best == null || bestSteps - Mathf.Max(0, hub.range - 1) >= reach) return false;
        if (unit.trasnporter == truck && best == truck.tile) {
            transportAssignments[truck] = new TransportPlan { cargo = unit, transport = truck, dropoff = best, rendezvous = truck.tile, stayAboard = true };
            reservedTransports.Add(truck);
            action = AIAction.Wait(unit, "supply leap: aboard at the far edge of supply");
            return true;
        }
        TransportPlan plan = new TransportPlan { cargo = unit, transport = truck, rendezvous = truck.tile, dropoff = best, destination = best, stayAboard = true, eta = 0 };
        transportAssignments[truck] = plan;
        reservedTransports.Add(truck);
        if (Trace != null) Trace("   supply leap: " + unit.name.Replace("(Clone)", "") + " in the truck at (" + truck.tile.x + "," + truck.tile.y + ") to (" + best.x + "," + best.y + "), " + bestSteps + " steps from the objective (supply reaches " + reach + " without it)");
        if (unit.trasnporter == truck) { action = AIAction.Wait(unit, "supply leap: riding"); return true; }
        action = AIAction.Board(unit, truck, beside, "supply leap: board");
        return true;
    }

    /// <summary>
    /// A chain link aboard a transport is not set down (AITransportPlanner.KeepsAboard): whatever
    /// <paramref name="plan"/> wanted for it, its transport drives it there and it stays aboard (the transport
    /// stops on the destination, or the free tile beside it nearest its way). Other cargo: the plan as it was.
    /// </summary>
    TransportPlan KeepAboard(TransportPlan plan, Unit cargo) {
        if (!AITransportPlanner.KeepsAboard(cargo)) return plan;
        Unit truck = cargo.trasnporter;
        HexTile want = plan != null ? (plan.transport == truck && plan.dropoff != null ? plan.dropoff : plan.destination) : null;
        HexTile stop = truck.tile;
        if (want != null && want != truck.tile) {
            if (truck.CanEnter(want) && (want.occupier == null || want.occupier == truck)) stop = want;
            else {
                HexTile best = null;
                foreach (HexTile n in want.neighbors) {
                    if (n == null || (n.occupier != null && n.occupier != truck) || !truck.CanEnter(n)) continue;
                    if (best == null || map.Travel(truck, truck.tile, n) < map.Travel(truck, truck.tile, best) || (map.Travel(truck, truck.tile, n) == map.Travel(truck, truck.tile, best) && CombatMath.Precedes(n, best))) best = n;
                }
                if (best != null) stop = best;
            }
        }
        return new TransportPlan { cargo = cargo, transport = truck, rendezvous = truck.tile, dropoff = stop, destination = stop, stayAboard = true, value = plan != null ? plan.value : 0f, score = plan != null ? plan.score : 0f };
    }

    /// <summary>A plan that drops cargo next to wherever its transport is now (never a chain link: AITransportPlanner.KeepsAboard).</summary>
    TransportPlan UnloadHere(Unit cargo) {
        Unit transport = cargo != null ? cargo.trasnporter : null;
        if (transport == null || transport.tile == null) return null;
        if (AITransportPlanner.KeepsAboard(cargo)) return null;
        List<HexTile> options = Transporting.UnloadOptions(transport, cargo);
        if (options.Count == 0) return null;
        options.Sort(CombatMath.CompareTiles);
        return new TransportPlan {
            cargo = cargo, transport = transport,
            destination = options[0], dropoff = transport.tile, rendezvous = transport.tile
        };
    }

    void Annotate(Unit unit, AIAction action) {
        if (!Profile.annotateBoard || unit == null) return;
        HexTile where = action.destination != null ? action.destination : unit.tile;
        if (where != null && !string.IsNullOrEmpty(action.reason)) {
            map.Annotate(where, action.reason);
        }
    }

    void EndTurn() {
        turnPrepared = false;
        GameController.gc.activeUnit = null;
        if (objective != null && objective.MissionFinished()) {
            UnityEngine.Debug.Log("AIPlayer: objective complete for " + player.personal_name);
        }
        // In play, the next side starts once our last moves and shots have played (headless: at once).
        GameController.gc.EndTurnWhenStill();
    }

    /// <summary>Exposed for tests and the harness: the AI's current read of the board.</summary>
    public AIMap CurrentMap { get { return map; } }
    public List<Front> CurrentFronts { get { return fronts; } }
    public List<Objective> CurrentObjectives { get { return objectives; } }
    public AICampaign CurrentCampaign { get { return campaign; } }
    public HexTactica.AI.AILogistics CurrentLogistics { get { return logistics; } }

    /// <summary>
    /// A supply unit's move under the campaign's logistics (AILogistics): a link of a front's chain
    /// goes to its link (walking, or by truck on a leap), planned again with the links that have
    /// already moved where they are; one of a front's own heads to the front, and once within two of
    /// its moves of the front's units is placed as any supply unit is, to serve the units around it.
    /// False: not one of the logistics' (spare, or no fronts).
    /// </summary>
    /// <summary>
    /// A supply unit on foot not joined to the network: into an empty transport beside it that can carry it,
    /// else to the tile it can reach this turn nearest supplied ground (on it, if one is in reach), avoiding known fire. Null:
    /// joined, or no tile gets it nearer. (Cut-off supply units were marked spare and sent toward their front; nothing walked
    /// them back first, and they stayed cut off.)
    /// </summary>
    AIAction? SeekSupply(Unit unit) {
        SupplyNetwork.Result r = SupplyNetwork.SolveAll(player, new Dictionary<SupplyPoint, HexTile>());
        if (r.connectedHubs.Contains(unit.Hub)) return null;
        // Into any transport with room it can reach this turn: aboard, a supply unit counts as linked within a move of
        // supplied ground, two to four times its reach on foot. (ChanceMeeting: every supply unit starts cut off; walked
        // back toward the HQ, none got into the trucks waiting a move away.)
        MoveField reach = map.ReachThisTurn(unit);
        Unit ride = null; HexTile from = null; int rideD = int.MaxValue;
        foreach (Unit t in player.units) {
            if (t == null || t.tile == null || t == unit || !Transporting.IsTransport(t)) continue;
            if (!Transporting.CarriesKind(t, unit) || Transporting.FreeWeight(t) < Mathf.Max(1, unit.weight)) continue;
            HexTile at = null;
            if (Transporting.CanBoardFrom(t, unit)) at = unit.tile;
            else foreach (HexTile n in t.tile.neighbors) {
                if (n == null || !AIPath.BoardsFrom(reach, unit, t, n)) continue;
                if (at == null || CombatMath.Precedes(n, at)) at = n;
            }
            if (at == null) continue;
            int d = unit.tile.Distance(t.tile);
            if (d < rideD || (d == rideD && ride != null && AIMap.CompareUnits(t, ride) < 0)) { rideD = d; ride = t; from = at; }
        }
        if (ride != null) return AIAction.Board(unit, ride, from, "cut off: boards " + ride.name.Replace("(Clone)", "") + " (" + ride.tile.x + "," + ride.tile.y + ") to get back to supply");
        List<HexTile> supplied = new List<HexTile>();
        foreach (HexTile x in HexGenerator.hg.tiles) if (x != null && map.SupplyDepth(x) > 0) supplied.Add(x);
        if (supplied.Count == 0) return null;
        System.Func<HexTile, int> gap = x => { if (map.SupplyDepth(x) > 0) return 0; int m = int.MaxValue; foreach (HexTile y in supplied) m = Mathf.Min(m, x.Distance(y)); return m; };
        int now = gap(unit.tile);
        MoveField field = reach;
        HexTile best = null; int bg = now;
        foreach (HexTile x in field.Tiles) {
            if (x == unit.tile || !field.ReachableThisTurn(x) || (x.occupier != null && x.occupier != unit) || !unit.CanEnter(x) || !AIAir.MayEndOn(unit, x, map)) continue;
            if (map.KnownLoss(unit, x) > Mathf.Max(0f, Profile.chainRiskTolerance)) continue;
            int g = gap(x);
            if (g < bg || (g == bg && best != null && CombatMath.Precedes(x, best))) { bg = g; best = x; }
        }
        if (best == null) return null;
        return AIAction.Move(unit, best, 0f, "cut off: back toward supplied ground (" + now + " tiles away, now " + bg + ")");
    }

    /// <summary>Would <paramref name="hub"/> moving to <paramref name="to"/> cut off another supply unit joined to the network now?</summary>
    bool CutsOff(SupplyPoint hub, HexTile to) {
        if (to == null || to == hub.myUnit.tile) return false;
        return AISupplyChain.Harm(new Dictionary<SupplyPoint, HexTile> { { hub, to } }, map) > 0;
    }

    /// <summary>Supply units relieved this turn by an idle one that took over their job (AIPlayer.Relieve): where each moves up to.</summary>
    readonly Dictionary<SupplyPoint, HexTile> relieved = new Dictionary<SupplyPoint, HexTile>();
    /// <summary>Chain links another supply unit is on its way to relieve this turn (one each).</summary>
    readonly HashSet<SupplyPoint> sought = new HashSet<SupplyPoint>();

    /// <summary>
    /// An idle supply unit (no duty) beside a busy one takes over its job: a tile it can reach this turn
    /// from which, with the busy one stepping toward its front, nobody is cut off (AISupplyChain.Harm);
    /// the busy one is then relieved to make that step. False: no such relay.
    /// </summary>
    bool Relieve(SupplyPoint hub, out AIAction action) {
        List<SupplyPoint> busy = new List<SupplyPoint>();
        foreach (SupplyPoint x in logistics.dutied) if (!logistics.chainOf.ContainsKey(x) && logistics.tacticalOf.ContainsKey(x)) busy.Add(x);
        return Relieve(hub, busy, out action);
    }

    /// <summary>
    /// Relieve one of <paramref name="busy"/> (the nearest that can be): a tile <paramref name="hub"/> can reach this
    /// turn from which, with that one making its next step up, nobody is cut off (AISupplyChain.Harm). A front's
    /// own supply unit is then told to make that step (relieved); a link of a chain moves up when the chain is
    /// planned again with this one in place.
    /// </summary>
    bool Relieve(SupplyPoint hub, List<SupplyPoint> busy, out AIAction action) {
        action = default(AIAction);
        Unit unit = hub.myUnit;
        List<SupplyPoint> near = new List<SupplyPoint>();
        foreach (SupplyPoint x in busy)
            if (x != hub && x.myUnit != null && x.myUnit.tile != null && x.myUnit.active && !relieved.ContainsKey(x)
                && x.myUnit.tile.Distance(unit.tile) <= 2 * Mathf.Max(1, unit.moveRange)) near.Add(x);
        near.Sort((a, b) => { int c = a.myUnit.tile.Distance(unit.tile).CompareTo(b.myUnit.tile.Distance(unit.tile)); return c != 0 ? c : AIMap.CompareUnits(a.myUnit, b.myUnit); });
        MoveField walk = map.ReachThisTurn(unit);
        foreach (SupplyPoint x in near) {
            HexTile up = NextStepUp(x);
            if (up == null) continue;
            HexTile from = x.myUnit.trasnporter != null ? x.myUnit.trasnporter.tile : x.myUnit.tile;
            List<HexTile> spots = new List<HexTile>();
            foreach (HexTile s in AIPath.TilesInRangeShared(from, 0, Mathf.Max(1, hub.range)))
                if (s != null && (s == unit.tile || (s.occupier == null && s != up && walk.ReachableThisTurn(s)))) spots.Add(s);
            spots.Sort((a, b) => { int c = a.Distance(from).CompareTo(b.Distance(from)); return c != 0 ? c : CombatMath.CompareTiles(a, b); });
            foreach (HexTile s in spots) {
                if (AISupplyChain.Harm(new Dictionary<SupplyPoint, HexTile> { { hub, s }, { x, up } }, map) > 0) continue;
                relieved[x] = up;   // one relief each; it makes that step when it moves
                string why = "logistics: takes over from the supply unit at (" + from.x + "," + from.y + "), which moves up";
                action = s == unit.tile ? AIAction.Wait(unit, why) : AIAction.Move(unit, s, 0f, why);
                return true;
            }
        }
        return false;
    }

    /// <summary>The next step up for supply unit <paramref name="x"/>: toward its front's goal; by its truck if aboard.</summary>
    HexTile NextStepUp(SupplyPoint x) {
        HexTactica.AI.AILogistics.Task t;
        HexTile goal = null;
        // Up: toward where its front is going (its nearest unit may be behind it: one relieved walked home).
        if (logistics.chainOf.TryGetValue(x, out t) || logistics.tacticalOf.TryGetValue(x, out t)) goal = t.goal;
        if (goal == null) return null;
        Unit truck = x.myUnit.trasnporter;
        if (truck != null) {
            HexTile step = AITransportPlanner.SafeStepToward(truck, goal, map.ReachHorizon(truck), map, true);
            return step != null && step != truck.tile ? step : null;
        }
        AIAction a = AISupplyTree.Step(x.myUnit, goal, map);
        return a.destination != null && a.destination != x.myUnit.tile ? a.destination : null;
    }

    /// <summary>
    /// Some enemy could come to <paramref name="home"/>'s land: a unit of theirs we know of on it, one that flies or sails,
    /// or a building of theirs that makes one (it could be built). Not an army of theirs that only walks, across the water
    /// with nothing to cross in: there is no holding against it. (The reserve's demand bought a destroyer to guard an HQ
    /// that one grunt across a channel could never reach, and the troop ship the crossing needed waited five turns.)
    /// </summary>
    bool EnemyCanReach(HexTile home) {
        foreach (Unit e in map.enemyUnits) {
            if (e == null || e.tile == null) continue;
            if (LocomotionRules.IsAirborne(e.locomotion) || LocomotionRules.IsNaval(e.locomotion) || !map.AcrossWater(e.tile, home)) return true;
        }
        foreach (Building b in Building.all) {
            if (b == null || b.tile == null || !Player.Hostile(b.owner, player) || !b.CanProduce) continue;
            foreach (Unit t in b.Purchasable()) if (t != null && (LocomotionRules.IsAirborne(t.locomotion) || LocomotionRules.IsNaval(t.locomotion) || !map.AcrossWater(b.tile, home))) return true;
        }
        return false;
    }

    /// <summary>How short the central reserve is of campaignReserveShare of the army, when no task force has engaged units.</summary>
    void SetReserveDemand() {
        AIProduction.ReserveRally = null; AIProduction.ReserveShort = 0f;
        if (campaign == null) return;
        foreach (HexTactica.AI.CampaignObjective o in campaign.objectives)
            if (o.kind != HexTactica.AI.CampaignKind.Scout && o.kind != HexTactica.AI.CampaignKind.DefendHQ && o.engaged.Count > 0) return;   // active opposition: the fronts come first
        if (logistics != null && logistics.tasks.Exists(x => x.short_)) return;   // a front short of supply comes first
        Building hq = GameController.HQOf(player);
        if (hq != null && hq.tile != null && !EnemyCanReach(hq.tile)) return;   // nobody to hold it against
        float army = 0f, reserve = 0f;
        foreach (Unit u in map.ownUnits) if (u != null && u.tile != null && u.Hub == null && u.Firepower > 0) army += HexTactica.AI.AIScore.Worth(u) * u.Strength;
        Front r = campaign.reserveFront;
        if (r != null) foreach (Unit u in r.assigned) if (u != null && u.tile != null && u.Hub == null && u.Firepower > 0) reserve += HexTactica.AI.AIScore.Worth(u) * u.Strength;
        float want = army * Mathf.Clamp01(Profile.campaignReserveShare);
        if (want <= 0f || reserve >= want) return;
        AIProduction.ReserveRally = r != null && r.objectiveTile != null ? r.objectiveTile : hq != null ? hq.tile : null;
        AIProduction.ReserveShort = (want - reserve) / want;
    }

    /// <summary>
    /// A ship paired with a supply unit on foot (AILogistics.RideAlong): to where they meet (off the shore the supply unit
    /// walks to), and there it waits for it to get in. Null: not paired, or nothing to do for it.
    /// </summary>
    AIAction? ToMeetSupply(Unit ship, string why) {
        if (logistics == null) return null;
        foreach (KeyValuePair<SupplyPoint, Unit> kv in logistics.alongs) {
            Unit su = kv.Key.myUnit;
            HexTactica.AI.AILogistics.Meet m;
            if (kv.Value != ship || su == null || su.tile == null || su.trasnporter != null || !logistics.alongMeet.TryGetValue(kv.Key, out m)) continue;
            string who = su.name.Replace("(Clone)", "") + " (" + su.tile.x + "," + su.tile.y + ")";
            if (ship.tile == m.water || Transporting.CanBoardFrom(ship, su)) return AIAction.Wait(ship, "sea lift: waits off (" + m.shore.x + "," + m.shore.y + ") for its supply unit " + who + " " + why);
            HexTile step = AITransportPlanner.SafeStepToward(ship, m.water, map.ReachHorizon(ship), map, true);
            if (step != null && step != ship.tile && AIAir.MayEndOn(ship, step, map) && (step.occupier == null || step.occupier == ship))
                return AIAction.Move(ship, step, 0f, "sea lift: sails to meet its supply unit " + who + " off (" + m.shore.x + "," + m.shore.y + ") " + why);
            return AIAction.Wait(ship, "sea lift: waits for its supply unit " + who + " " + why + " (no way to where they meet)");
        }
        return null;
    }

    bool LogisticsAction(SupplyPoint hub, out AIAction action) {
        action = default(AIAction);
        Unit unit = hub.myUnit;
        // Riding along: the troop ship bound for land without our supply that it is paired with (AILogistics.RideAlong).
        Unit along;
        if (logistics != null && logistics.alongs.TryGetValue(hub, out along) && along != null && along.tile != null) {
            if (unit.trasnporter == along) { action = AIAction.Wait(unit, "logistics: rides along with the troops to land without our supply"); return true; }
            if (unit.trasnporter == null && Transporting.CanCarry(along, unit)) {
                const string why = "logistics: gets into the troop ship to ride along to land without our supply";
                if (Transporting.CanBoardFrom(along, unit)) { HexTactica.AI.AILogistics.NoteAboard(player, unit); action = AIAction.Board(unit, along, unit.tile, why); return true; }
                MoveField walk = map.ReachThisTurn(unit);
                HexTile beside = null;
                foreach (HexTile n in along.tile.neighbors) {
                    if (n == null || !AIPath.BoardsFrom(walk, unit, along, n) || (n.occupier != null && n.occupier != unit)) continue;
                    if (beside == null || CombatMath.Precedes(n, beside)) beside = n;
                }
                if (beside != null) { HexTactica.AI.AILogistics.NoteAboard(player, unit); action = AIAction.Board(unit, along, beside, why); return true; }
                HexTactica.AI.AILogistics.Meet m;
                if (logistics.alongMeet.TryGetValue(hub, out m) && m.shore != null) {
                    string ship = "(" + along.tile.x + "," + along.tile.y + ")";
                    if (unit.tile == m.shore) { action = AIAction.Wait(unit, "logistics: waits on the shore (" + m.shore.x + "," + m.shore.y + ") for the troop ship " + ship + " to ride along to land without our supply"); return true; }
                    HexTile step = AITransportPlanner.SafeStepToward(unit, m.shore, map.ReachHorizon(unit), map, false);
                    // Blocked (someone came to stand on it, or in the way): where they meet now, for both.
                    HexTactica.AI.AILogistics.Meet again; int t2;
                    if ((step == null || step == unit.tile) && HexTactica.AI.AILogistics.Rendezvous(along, unit, map, out again, out t2) && again.shore != m.shore) {
                        logistics.MoveMeet(hub, again); m = again;
                        if (unit.tile == m.shore) { action = AIAction.Wait(unit, "logistics: waits on the shore (" + m.shore.x + "," + m.shore.y + ") for the troop ship " + ship + " to ride along to land without our supply"); return true; }
                        step = AITransportPlanner.SafeStepToward(unit, m.shore, map.ReachHorizon(unit), map, false);
                    }
                    if (step != null && step != unit.tile) { action = AIAction.Move(unit, step, 0f, "logistics: walks to (" + m.shore.x + "," + m.shore.y + ") to meet the troop ship " + ship + " and ride along to land without our supply"); return true; }
                    // The way is blocked this turn: it waits for its ship rather than leave on other business.
                    action = AIAction.Wait(unit, "logistics: waits for the troop ship " + ship + " (the way to (" + m.shore.x + "," + m.shore.y + ") is blocked) to ride along to land without our supply"); return true;
                }
            }
        }
        // A rider got in this turn for the ride planned when the turn began: that ride is kept, not re-planned
        // into a hold (the rider was let out again having gone nowhere).
        if (unit.trasnporter != null && unit.trasnporter.transported.Exists(c => c != null && c.Hub == null && boardedThisTurn.Contains(c))) {
            HexTile to;
            Unit truck = unit.trasnporter;
            if ((riderRide.TryGetValue(truck, out to) || SupplyGoing().TryGetValue(truck, out to)) && to != null && to != truck.tile) {
                transportAssignments[truck] = new TransportPlan { cargo = unit, transport = truck, rendezvous = truck.tile, dropoff = to, destination = to, stayAboard = true };
                reservedTransports.Add(truck);
                action = AIAction.Wait(unit, "logistics: rides its truck to (" + to.x + "," + to.y + ") as planned, with the rider that got in for it");
                return true;
            }
        }
        // Relieved by an idle one that took over its job: it moves up toward its front.
        HexTile upTo;
        if (unit.trasnporter == null && relieved.TryGetValue(hub, out upTo) && upTo.occupier == null && !CutsOff(hub, upTo)) {
            action = AIAction.Move(unit, upTo, 0f, "logistics: relieved, moves up toward its front");
            return true;
        }
        HexTactica.AI.AILogistics.Task t;
        if (logistics.chainOf.TryGetValue(hub, out t)) {
            List<Unit> moved = new List<Unit>();
            foreach (SupplyPoint h in t.chain) if (h != null && h.myUnit != null && !h.myUnit.active) moved.Add(h.myUnit);
            HashSet<Unit> busy = new HashSet<Unit>(reservedTransports);
            foreach (Unit tr in transportAssignments.Keys) busy.Add(tr);
            // (Its own ship is not busy for it — it gets in and the ship sails this turn, as the chain planned,
            // rather than getting in and holding at the yard a turn.)
            Unit ownShip;
            if (unit.trasnporter == null && logistics.chainTrucks.TryGetValue(hub, out ownShip) && ownShip != null && LocomotionRules.IsNaval(ownShip.locomotion) && !transportAssignments.ContainsKey(ownShip)) busy.Remove(ownShip);
            // Other fronts' links where they are planned, and other supply units' posts this turn (AIFixes.NoRetake).
            List<HexTile> keptWas = AISupplyChain.KeptElsewhere;
            if (HexTactica.AI.AIFixes.NoRetake) {
                List<HexTile> elsewhere = new List<HexTile>();
                foreach (KeyValuePair<SupplyPoint, HexTile> lk in logistics.linkTiles) if (!t.chain.Contains(lk.Key) && lk.Value != null) elsewhere.Add(lk.Key.myUnit != null && !lk.Key.myUnit.active ? (lk.Key.myUnit.trasnporter != null ? lk.Key.myUnit.trasnporter.tile : lk.Key.myUnit.tile) : lk.Value);
                foreach (KeyValuePair<Unit, TransportPlan> ta in transportAssignments) if (ta.Value != null && ta.Value.cargo != null && ta.Value.cargo != unit && ta.Value.cargo.Hub != null && ta.Value.stayAboard && ta.Value.dropoff != null && !t.chain.Contains(ta.Value.cargo.Hub)) elsewhere.Add(ta.Value.dropoff);
                AISupplyChain.KeptElsewhere = elsewhere;
            }
            AISupplyChain.Plan now;
            try { now = HexTactica.AI.AILogistics.Chain(map, t, t.chain, moved, busy, new HashSet<SupplyPoint>(t.chain)); }
            finally { AISupplyChain.KeptElsewhere = keptWas; }
            AISupplyChain.Leap ride;
            // A rider took this transport's spare seat this turn: it is not used to hold where it stands
            // (the rider was let out again having gone nowhere).
            if (now.leaps.TryGetValue(hub, out ride) && ride.truck != null && ride.tile == ride.truck.tile
                && ride.truck.transported.Exists(c => c != null && c.Hub == null && boardedThisTurn.Contains(c))) ride = null;
            if (ride != null) {
                transportAssignments[ride.truck] = new TransportPlan { cargo = unit, transport = ride.truck, rendezvous = ride.truck.tile, dropoff = ride.tile, destination = ride.tile, stayAboard = true };
                reservedTransports.Add(ride.truck);
                if (unit.trasnporter == ride.truck) { action = AIAction.Wait(unit, "logistics for " + t.front.Id + ": rides its truck to (" + ride.tile.x + "," + ride.tile.y + ")"); return true; }
                action = AIAction.Board(unit, ride.truck, ride.board, "logistics for " + t.front.Id + ": boards a truck to (" + ride.tile.x + "," + ride.tile.y + ")");
                return true;
            }
            HexTile link;
            bool isLink = now.links.TryGetValue(hub, out link);
            // Its own truck (AILogistics.chainTrucks): on board as soon as it can reach it, the truck taking it
            // where it would have walked (further next turn, as a leap); else the truck comes to meet it.
            Unit mine;
            if (unit.trasnporter == null && logistics.chainTrucks.TryGetValue(hub, out mine) && mine != null && mine.tile != null && !mine.transported.Exists(c => c != null && c.Hub != null)) {
                reservedTransports.Add(mine);
                MoveField walk = map.ReachThisTurn(unit);
                HexTile beside = null;
                if (Transporting.CanBoardFrom(mine, unit)) beside = unit.tile;
                else foreach (HexTile n in mine.tile.neighbors) {
                    if (n == null || !AIPath.BoardsFrom(walk, unit, mine, n)) continue;
                    if (beside == null || CombatMath.Precedes(n, beside)) beside = n;
                }
                HexTile drop0 = isLink && link != unit.tile && mine.CanEnter(link) && link.occupier == null ? link : mine.tile;
                // A rider took its spare seat this turn: not boarded to hold where it stands (the rider would be let out again).
                if (beside != null && drop0 == mine.tile && mine.transported.Exists(c => c != null && c.Hub == null && boardedThisTurn.Contains(c))) beside = null;
                if (beside != null) {
                    HexTile drop = drop0;
                    transportAssignments[mine] = new TransportPlan { cargo = unit, transport = mine, rendezvous = mine.tile, dropoff = drop, destination = drop, stayAboard = true };
                    action = AIAction.Board(unit, mine, beside, "logistics for " + t.front.Id + ": chain link boards its truck (to (" + drop.x + "," + drop.y + "))");
                    return true;
                }
                HexTile end = isLink ? link : unit.tile;
                HexTile meet = null;
                foreach (HexTile n in end.neighbors) {
                    if (n == null || (n.occupier != null && n.occupier != mine) || !mine.CanEnter(n)) continue;
                    if (meet == null || map.Travel(mine, mine.tile, n) < map.Travel(mine, mine.tile, meet) || (map.Travel(mine, mine.tile, n) == map.Travel(mine, mine.tile, meet) && CombatMath.Precedes(n, meet))) meet = n;
                }
                if (meet != null) transportAssignments[mine] = new TransportPlan { cargo = unit, transport = mine, rendezvous = meet, dropoff = meet, destination = meet, stayAboard = true };
                if (Trace != null) Trace("   chain link at (" + unit.tile.x + "," + unit.tile.y + "): its truck at (" + mine.tile.x + "," + mine.tile.y + ") comes to meet it" + (meet != null ? " at (" + meet.x + "," + meet.y + ")" : " (no tile beside it)"));
            }
            if (unit.trasnporter == null && isLink) {
                action = link == unit.tile ? AIAction.Wait(unit, "logistics for " + t.front.Id + ": holds this link")
                                           : AIAction.Move(unit, link, 0f, "logistics for " + t.front.Id + ": link moves up (" + now.reachSteps + " steps short)");
                return true;
            }
            // Aboard its truck, the chain gave it no leap: it holds aboard, as a link where its truck stands.
            // (Spare this turn, with nothing to add and no duty: the supply planner places it, below — AIFixes.IdleCarriedSpare.)
            if (unit.trasnporter != null && HexTactica.AI.AITransportPlanner.KeepsAboard(unit) && !(HexTactica.AI.AIFixes.IdleCarriedSpare && now.spare.Contains(hub))) {
                transportAssignments[unit.trasnporter] = new TransportPlan { cargo = unit, transport = unit.trasnporter, rendezvous = unit.trasnporter.tile, dropoff = unit.trasnporter.tile, destination = unit.trasnporter.tile, stayAboard = true };
                reservedTransports.Add(unit.trasnporter);
                action = AIAction.Wait(unit, "logistics for " + t.front.Id + ": chain link holds aboard its truck");
                return true;
            }
            // Not a link after all this turn (the others moved first): one of the front's own instead.
        }
        if (t == null) logistics.tacticalOf.TryGetValue(hub, out t);
        if (t == null) return false;
        // A front's own supply unit with its front in the fight (campaignReleaseTurns): it moves as it will —
        // placed by what it would keep supplied (AISupplyPlanner) — not by the logistics. The chain keeps its
        // own logic; the front only tells it where its units need supply (AILogistics.Goal).
        if (!logistics.chainOf.ContainsKey(hub) && Profile.campaignReleaseTurns > 0 && t.front.units.Exists(u => u != null && u.tile != null && map.TurnsToContact(u) <= Profile.campaignReleaseTurns)) return false;
        // Far from its front with a truck claimed for it: on board, and the truck takes it there.
        HexTactica.AI.AILogistics.Ride claim;
        if (logistics.rides.TryGetValue(hub, out claim) && claim.truck != null && claim.truck.tile != null && claim.truck.tile != claim.to) {
            Unit truck = claim.truck;
            TransportPlan go = new TransportPlan { cargo = unit, transport = truck, rendezvous = truck.tile, dropoff = claim.to, destination = claim.to, stayAboard = true };
            if (unit.trasnporter == truck) { transportAssignments[truck] = go; action = AIAction.Wait(unit, "logistics for " + t.front.Id + ": rides its truck to (" + claim.to.x + "," + claim.to.y + ")"); return true; }
            if (unit.trasnporter == null) {
                MoveField walk = map.ReachThisTurn(unit);
                HexTile beside = null;
                if (Transporting.CanBoardFrom(truck, unit)) beside = unit.tile;
                else foreach (HexTile n in truck.tile.neighbors) {
                    if (n == null || !AIPath.BoardsFrom(walk, unit, truck, n)) continue;
                    if (beside == null || CombatMath.Precedes(n, beside)) beside = n;
                }
                if (beside != null) { transportAssignments[truck] = go; action = AIAction.Board(unit, truck, beside, "logistics for " + t.front.Id + ": boards a truck to (" + claim.to.x + "," + claim.to.y + ")"); return true; }
                // The truck comes to it; meanwhile it does not wait, it walks that way (the truck meets it).
                HexTile meet = null;
                foreach (HexTile n in unit.tile.neighbors) if (n != null && (n.occupier == null || n.occupier == truck) && truck.CanEnter(n) && (meet == null || map.Travel(truck, truck.tile, n) < map.Travel(truck, truck.tile, meet))) meet = n;
                if (meet != null) transportAssignments[truck] = new TransportPlan { cargo = unit, transport = truck, rendezvous = meet, dropoff = claim.to, destination = claim.to, stayAboard = true };
                AIAction toward = AISupplyTree.Step(unit, claim.to, map);
                if (!toward.IsNothing && !CutsOff(hub, toward.destination)) { toward.reason = "logistics for " + t.front.Id + ": walks toward (" + claim.to.x + "," + claim.to.y + "), its truck coming"; action = toward; return true; }
            }
        }
        // The front's chain short: to the chain's supply unit nearest it, to relieve that one of its place so it
        // can move up. (Sent to "the back of the chain", supply units went to whichever end that was that turn.)
        if (t.gap && unit.trasnporter == null && t.chain.Count > 0) {
            // Only a middle link is relieved (one with a link nearer the front beyond it: HQ > link > link > end):
            // the chain's end is joined, by going on past it to supply the front's units as the new end.
            Dictionary<HexTile, int> toGoal = t.goal != null ? map.SupplySteps(t.goal) : null;
            System.Func<SupplyPoint, HexTile> at = x => x.myUnit.trasnporter != null ? x.myUnit.trasnporter.tile : x.myUnit.tile;
            System.Func<SupplyPoint, int> ahead = x => { int v; return toGoal != null && toGoal.TryGetValue(at(x), out v) ? v : int.MaxValue; };
            List<SupplyPoint> links = new List<SupplyPoint>();
            foreach (SupplyPoint x in t.chain) if (x != hub && x.myUnit != null && x.myUnit.tile != null) links.Add(x);
            SupplyPoint end = null;
            foreach (SupplyPoint x in links) if (end == null || ahead(x) < ahead(end) || (ahead(x) == ahead(end) && AIMap.CompareUnits(x.myUnit, end.myUnit) < 0)) end = x;
            List<SupplyPoint> middle = links.FindAll(x => x != end);
            SupplyPoint closest = null; int cd = int.MaxValue;
            foreach (SupplyPoint x in links) {
                if (x != end && (sought.Contains(x) || relieved.ContainsKey(x))) continue;   // one on its way to relieve it already
                int dd = map.Travel(unit, unit.tile, at(x));
                if (dd < cd || (dd == cd && closest != null && AIMap.CompareUnits(x.myUnit, closest.myUnit) < 0)) { cd = dd; closest = x; }
            }
            if (closest != null && closest == end) {
                HexTile lead;
                int fd = HexTactica.AI.AILogistics.NearestOf(t, unit, map, out lead);
                if (lead != null && fd > Mathf.Max(1, hub.range)) {
                    AIAction go = AISupplyTree.Step(unit, lead, map);
                    if (go.destination != null && go.destination != unit.tile && !CutsOff(hub, go.destination)) { go.reason = "logistics for " + t.front.Id + ": past the chain's end at (" + at(end).x + "," + at(end).y + ") to supply the front's units, its new end"; action = go; return true; }
                }
            } else if (closest != null) {
                if (Relieve(hub, middle, out action)) { action.reason += " (" + t.front.Id + "'s chain)"; return true; }
                if (cd > Mathf.Max(1, hub.range)) {
                    AIAction go = AISupplyTree.Step(unit, at(closest), map);
                    if (go.destination != null && go.destination != unit.tile && !CutsOff(hub, go.destination)) { sought.Add(closest); go.reason = "logistics for " + t.front.Id + ": to relieve the chain's supply unit at (" + at(closest).x + "," + at(closest).y + ")"; action = go; return true; }
                }
            }
        }
        // A tail: near its front but supplying nothing of any front's or in contact (no duty) — it pulls back
        // toward the nearest supply unit that does, where the chain takes it in next turn and that one is
        // free to move up.
        float myDuty;
        logistics.duty.TryGetValue(hub, out myDuty);
        if (myDuty <= 0f && unit.trasnporter == null && !logistics.dutied.Contains(hub) && !HexTactica.AI.AILogistics.Far(t, unit, map)) {
            HexTile to = null; int td = int.MaxValue;
            foreach (SupplyPoint x in logistics.dutied) {
                if (x == hub || x.myUnit == null || x.myUnit.tile == null) continue;
                int dd = map.Travel(unit, unit.tile, x.myUnit.tile);
                if (dd < td || (dd == td && to != null && CombatMath.Precedes(x.myUnit.tile, to))) { td = dd; to = x.myUnit.tile; }
            }
            if (to != null && td > Mathf.Max(1, hub.range)) {
                AIAction back = AISupplyTree.Step(unit, to, map);
                if (!back.IsNothing && !CutsOff(hub, back.destination)) { back.reason = "logistics for " + t.front.Id + ": supplies no one, pulls back to the supply unit at (" + to.x + "," + to.y + ")"; action = back; return true; }
            }
            // Beside a busy one: it takes over that one's job and the busy one moves up.
            if (Relieve(hub, out action)) return true;
            // None to take over from: up to its front's units, as front-line supply.
            HexTile front;
            int fd = HexTactica.AI.AILogistics.NearestOf(t, unit, map, out front);
            if (front != null && fd > Mathf.Max(1, hub.range)) {
                AIAction up = AISupplyTree.Step(unit, front, map);
                if (up.destination != null && up.destination != unit.tile && !CutsOff(hub, up.destination)) { up.reason = "logistics for " + t.front.Id + ": supplies no one, up to the front as its supply (" + fd + " away)"; action = up; return true; }
            }
        }
        HexTile near;
        int d = HexTactica.AI.AILogistics.NearestOf(t, unit, map, out near);
        if (near != null && d > 2 * Mathf.Max(1, unit.moveRange)) {
            if (unit.trasnporter != null) {
                if (AITransportPlanner.KeepsAboard(unit)) {
                    // A chain link aboard: its truck takes it toward the front.
                    TransportPlan go = KeepAboard(new TransportPlan { cargo = unit, destination = near }, unit);
                    transportAssignments[go.transport] = go; reservedTransports.Add(go.transport);
                    action = AIAction.Wait(unit, "logistics for " + t.front.Id + ": its truck takes it to the front (" + d + " away)");
                    return true;
                }
                TransportPlan off = UnloadHere(unit);
                if (off != null) { transportAssignments[off.transport] = off; reservedTransports.Add(off.transport); }
                action = AIAction.Wait(unit, "logistics for " + t.front.Id + ": off the truck to walk to the front");
                return true;
            }
            action = AISupplyTree.Step(unit, near, map);
            if (!action.IsNothing && !CutsOff(hub, action.destination)) { action.reason = "logistics for " + t.front.Id + ": heads to the front (" + d + " away)"; return true; }
        }
        TransportPlan plan = KeepAboard(AISupplyPlanner.PlanHub(hub, map, Profile, reservedTransports), unit);
        if (plan == null && unit.trasnporter != null) plan = UnloadHere(unit);
        if (plan != null) {
            if (plan.transport != null) { transportAssignments[plan.transport] = plan; reservedTransports.Add(plan.transport); }
            action = AITransportPlanner.NextAction(plan, map, Profile);
            return true;
        }
        action = AIAction.Wait(unit, "logistics for " + t.front.Id + ": its own supply, no better position");
        return true;
    }
    public Dictionary<Unit, Objective> CurrentAssignments { get { return assignments; } }
}
