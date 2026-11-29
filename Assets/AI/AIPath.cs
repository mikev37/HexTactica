using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexTactica.AI {

    /// <summary>
    /// Arrival time as (turns, movement points used within that turn, steps taken).
    /// Compared lexicographically, which makes it a proper metric for Dijkstra:
    /// minimise turns first, then movement spent on the arrival turn, then fuel.
    /// </summary>
    public struct Eta : IComparable<Eta> {

        public int turns;   // 0 == reachable this turn
        public int used;    // movement points consumed during the arrival turn
        public int steps;   // tiles entered, proxy for fuel burned

        public static readonly Eta Unreachable =
            new Eta { turns = int.MaxValue, used = int.MaxValue, steps = int.MaxValue };

        public static readonly Eta Origin = new Eta { turns = 0, used = 0, steps = 0 };

        public bool IsUnreachable { get { return turns == int.MaxValue; } }
        public bool ThisTurn { get { return turns == 0; } }

        public int CompareTo(Eta o) {
            if (turns != o.turns) return turns.CompareTo(o.turns);
            if (used != o.used) return used.CompareTo(o.used);
            return steps.CompareTo(o.steps);
        }

        const long USED_SCALE = 1L << 20;
        const long TURN_SCALE = 1L << 40;

        /// <summary>Packs the tuple into one sortable long for the heap.</summary>
        public long Key {
            get {
                if (IsUnreachable) return long.MaxValue;
                return turns * TURN_SCALE + used * USED_SCALE + steps;
            }
        }

        public override string ToString() {
            return IsUnreachable ? "unreachable" : ("T+" + turns + " (" + used + "mp, " + steps + " steps)");
        }
    }

    /// <summary>
    /// A computed reachability field for one unit from one or more origins.
    /// Holds no references into HexTile.G / HexTile.parent, so evaluating a
    /// hypothetical never disturbs the board the player is looking at. This is
    /// the fix for the thing that made QuickStrat structurally unable to ask
    /// "what if" — its scoring read a shared mutable global.
    /// </summary>
    public class MoveField {

        public Unit unit { get; private set; }
        readonly Dictionary<HexTile, Eta> eta = new Dictionary<HexTile, Eta>();
        readonly Dictionary<HexTile, HexTile> cameFrom = new Dictionary<HexTile, HexTile>();

        public MoveField(Unit unit) { this.unit = unit; }

        /// <summary>Empty it for reuse by another unit (AIPath's pool).</summary>
        internal void Reset(Unit u) { unit = u; eta.Clear(); cameFrom.Clear(); }

        public IEnumerable<HexTile> Tiles { get { return eta.Keys; } }
        public int Count { get { return eta.Count; } }

        /// <summary>Every tile's arrival (AIPath.RepairThisTurn copies a field it starts from).</summary>
        internal Dictionary<HexTile, Eta> Etas { get { return eta; } }

        public bool Reachable(HexTile t) {
            return t != null && eta.ContainsKey(t);
        }

        public bool ReachableThisTurn(HexTile t) {
            Eta e;
            return t != null && eta.TryGetValue(t, out e) && e.ThisTurn;
        }

        public Eta Get(HexTile t) {
            Eta e;
            if (t != null && eta.TryGetValue(t, out e)) return e;
            return Eta.Unreachable;
        }

        public HexTile ParentOf(HexTile t) {
            HexTile p;
            return (t != null && cameFrom.TryGetValue(t, out p)) ? p : null;
        }

        internal void Remove(HexTile t) { eta.Remove(t); cameFrom.Remove(t); }

        internal void Set(HexTile t, Eta e, HexTile from) {
            eta[t] = e;
            if (from != null) cameFrom[t] = from;
            else cameFrom.Remove(t);
        }

        /// <summary>Full tile sequence from origin to destination, inclusive of both.</summary>
        public List<HexTile> PathTo(HexTile dest) {
            List<HexTile> path = new List<HexTile>();
            if (!Reachable(dest)) return path;
            HexTile cur = dest;
            int guard = 0;
            while (cur != null && guard++ < 4096) {
                path.Add(cur);
                cur = ParentOf(cur);
            }
            path.Reverse();
            return path;
        }

        /// <summary>
        /// The furthest tile along the path to <paramref name="dest"/> that this unit
        /// can legally finish its turn on right now. This is how a multi-turn plan
        /// becomes a single legal move — the same trick the old AttackMove used with
        /// FindFirstParentInList, but driven off a field that understands turns
        /// rather than a raw parent chain of unknown length.
        /// </summary>
        public HexTile StepToward(HexTile dest) {
            if (!Reachable(dest)) return null;
            HexTile cur = dest;
            int guard = 0;
            while (cur != null && guard++ < 4096) {
                Eta e = Get(cur);
                if (e.ThisTurn && AIPath.CanFinishTurnOn(unit, cur)) return cur;
                cur = ParentOf(cur);
            }
            return null;
        }
    }

    public static class AIPath {

        /// <summary>Movement point cost of entering <paramref name="to"/> from <paramref name="from"/>.</summary>
        public static int StepCost(Unit mover, HexTile from, HexTile to) {
            if (mover == null || to == null || to.terrain == null) return int.MaxValue;

            Locomotion loco = mover.locomotion;

            if (LocomotionRules.IgnoresTerrain(loco)) return 1;
            // On and off a bridge only by road.
            if (!LocomotionRules.BridgeStep(from, to, loco)) return int.MaxValue;

            if (LocomotionRules.UsesRoads(loco) &&
                from != null && from.terrain != null &&
                from.terrain.road && to.terrain.road) {
                return 1;
            }

            return 1 + Mathf.Max(0, to.EffectiveMoveability - mover.terrainScramble);
        }

        /// <summary>Can this unit legally end its turn on this tile (ignoring who is standing there right now)?</summary>
        public static bool CanFinishTurnOn(Unit mover, HexTile t) {
            if (t == null) return false;
            if (!mover.CanEnter(t)) return false;
            if (AIGuide.BarsStop(mover, t)) return false;   // a mission's no-go ground, or a building it ignores (its AI only)
            if (t.occupier == null) return true;
            return t.occupier == mover;   // its own tile always counts
        }

        /// <summary>Passable for transit purposes: friendlies can be moved through, enemies cannot.</summary>
        public static bool CanPassThrough(Unit mover, HexTile t, bool ignoreEnemies) {
            if (t == null) return false;
            if (!mover.CanEnter(t)) return false;
            if (AIGuide.BarsPassage(mover, t)) return false;   // a mission's no-go ground (its AI only)
            if (t.occupier == null) return true;
            if (t.occupier == mover) return true;
            if (Player.Friendly(t.occupier.owner, mover.owner)) return true;   // our own, or an ally's: passed through
            return ignoreEnemies;
        }

        /// <summary>Movement points available on the current turn, after fuel.</summary>
        /// <summary>
        /// <paramref name="cargo"/> can board <paramref name="transport"/> this turn from <paramref name="n"/>: it reaches
        /// <paramref name="n"/> in <paramref name="walk"/> (its move field), may step in from there
        /// (Transporting.CanBoardFromTile), and the step in fits its move (Transporting.StepInFits) — as the game boards.
        /// </summary>
        public static bool BoardsFrom(MoveField walk, Unit cargo, Unit transport, HexTile n) {
            if (walk == null || n == null || !walk.ReachableThisTurn(n) || !Transporting.CanBoardFromTile(transport, cargo, n)) return false;
            return Transporting.StepInFits(cargo, n, walk.Get(n).used, transport);
        }

        public static int RangeThisTurn(Unit mover) {
            // "Once out of fuel the unit will not be able to move." Partial fuel is
            // enforced per tile by StepBudget, not by shrinking movement points.
            if (mover.fuelMax > 0 && mover.fuel <= 0) return 0;
            if (!LocomotionRules.CanMove(mover.locomotion)) return 0;
            return Mathf.Max(0, mover.moveRange);
        }

        /// <summary>Maximum tiles this unit can enter before running dry.</summary>
        public static int StepBudget(Unit mover) {
            if (mover.minFuelPerTile <= 0) return int.MaxValue;
            if (mover.fuelMax <= 0) return int.MaxValue;
            return Mathf.Max(0, mover.fuel / mover.minFuelPerTile);
        }

        public static MoveField ThisTurn(Unit mover) {
            return Compute(mover, Single(mover.tile), 0, false);
        }

        /// <summary>
        /// Single-turn field from an arbitrary origin with an explicit movement budget.
        /// This is what HexTile.CheckMovementRange delegates to, so the movement the
        /// player is offered and the movement the AI plans with are the same function.
        /// </summary>
        public static MoveField ThisTurnFrom(Unit mover, HexTile origin, int range) {
            return Compute(mover, Single(origin), 0, false, range);
        }

        /// <summary>
        /// As above, never entering a tile <paramref name="avoid"/> says no to (supply carried in transit keeps clear of
        /// enemies that could attack its carrier: SupplyNetwork.TransitField). The origin is not asked.
        /// </summary>
        /// <summary>
        /// Where <paramref name="mover"/> could go from <paramref name="origin"/> this turn with <paramref name="range"/>
        /// movement points if no enemy were on the board (none blocks or turns it): SupplyNetwork.CutRoute, the way a cut-off
        /// carrier would take to its source.
        /// </summary>
        public static MoveField ThisTurnIgnoringEnemies(Unit mover, HexTile origin, int range) {
            long __p = AIPerf.Begin();
            try { return ComputeField(mover, Single(origin), 0, true, range, null); }
            finally { AIPerf.End("path: AIPath.Compute (maxTurns 0)" + AIPerf.Caller(), __p); }
        }

        public static MoveField ThisTurnFrom(Unit mover, HexTile origin, int range, Func<HexTile, bool> avoid) {
            return ThisTurnFrom(mover, origin, range, avoid, null);
        }

        /// <summary>
        /// As above, passing through a tile an enemy holds where <paramref name="passEnemy"/> says yes (supply in transit
        /// is not stopped by an enemy that could not attack its carrier: SupplyNetwork.TransitField). Such a tile is
        /// reached like any other; whoever reads the field decides whether it may end there.
        /// </summary>
        public static MoveField ThisTurnFrom(Unit mover, HexTile origin, int range, Func<HexTile, bool> avoid, Func<HexTile, bool> passEnemy) {
            long __p = AIPerf.Begin();
            try { return ComputeField(mover, Single(origin), 0, false, range, avoid, passEnemy); }
            finally { AIPerf.End("path: AIPath.Compute (maxTurns 0)" + AIPerf.Caller(), __p); }
        }

        public static MoveField MultiTurn(Unit mover, int maxTurns) {
            return Compute(mover, Single(mover.tile), maxTurns, false);
        }

        static IEnumerable<KeyValuePair<HexTile, Eta>> Single(HexTile origin) {
            yield return new KeyValuePair<HexTile, Eta>(origin, Eta.Origin);
        }

        /// <summary>
        /// Multi-source Dijkstra over (tile) with lexicographic (turns, used, steps) cost.
        ///
        /// The multi-source form is what makes the transport planner tractable: seeding
        /// every candidate rendezvous tile at its own arrival time collapses what would
        /// be one search per rendezvous into a single search.
        /// </summary>
        public static MoveField Compute(Unit mover,
                                        IEnumerable<KeyValuePair<HexTile, Eta>> sources,
                                        int maxTurns,
                                        bool ignoreEnemies) {
            return Compute(mover, sources, maxTurns, ignoreEnemies, -1);
        }

        public static MoveField Compute(Unit mover,
                                        IEnumerable<KeyValuePair<HexTile, Eta>> sources,
                                        int maxTurns,
                                        bool ignoreEnemies,
                                        int rangeOverride) {
            long __p = AIPerf.Begin();
            try { return ComputeField(mover, sources, maxTurns, ignoreEnemies, rangeOverride, null); }
            finally { AIPerf.End("path: AIPath.Compute (maxTurns " + (maxTurns <= 0 ? "0" : maxTurns <= 1 ? "1" : "2+") + ")" + AIPerf.Caller(), __p); }
        }

        // Garbage: these were made afresh for every search, and the AI runs thousands of searches a
        // turn. The heap and the closed set are scratch (a search never starts another); fields used
        // only for a moment come back through Release and are handed out again.
        // One set per thread: the AI searches on its own thread while the game searches on the main one
        // (move ranges, sight).
        [System.ThreadStatic] static AIHeap<HexTile> scratchOpenT;
        [System.ThreadStatic] static HashSet<HexTile> scratchClosedT;
        [System.ThreadStatic] static Stack<MoveField> poolT;
        static AIHeap<HexTile> scratchOpen { get { return scratchOpenT ?? (scratchOpenT = new AIHeap<HexTile>()); } }
        static HashSet<HexTile> scratchClosed { get { return scratchClosedT ?? (scratchClosedT = new HashSet<HexTile>()); } }
        static Stack<MoveField> pool { get { return poolT ?? (poolT = new Stack<MoveField>()); } }

        /// <summary>
        /// Give back a field nothing will read again (the AI's throwaway reach checks), so the next
        /// search reuses its storage. Never release a field that is cached or handed on.
        /// </summary>
        public static void Release(MoveField f) {
            if (f == null || pool.Count >= 64) return;
            f.Reset(null);
            pool.Push(f);
        }

        static MoveField ComputeField(Unit mover,
                                        IEnumerable<KeyValuePair<HexTile, Eta>> sources,
                                        int maxTurns,
                                        bool ignoreEnemies,
                                        int rangeOverride,
                                        Func<HexTile, bool> avoid,
                                        Func<HexTile, bool> passEnemy = null) {

            MoveField field;
            if (pool.Count > 0) { field = pool.Pop(); field.Reset(mover); } else field = new MoveField(mover);
            if (mover == null) return field;

            int range = rangeOverride >= 0 ? rangeOverride : RangeThisTurn(mover);
            int futureRange = LocomotionRules.CanMove(mover.locomotion) ? Mathf.Max(0, mover.moveRange) : 0;
            int stepBudget = StepBudget(mover);

            // A unit with no movement at all still occupies its own tile.
            AIHeap<HexTile> open = scratchOpen;
            open.Clear();
            foreach (KeyValuePair<HexTile, Eta> src in sources) {
                if (src.Key == null) continue;
                Eta existing = field.Get(src.Key);
                if (src.Value.CompareTo(existing) < 0) {
                    field.Set(src.Key, src.Value, null);
                    open.Push(src.Key, src.Value.Key);
                }
            }

            HashSet<HexTile> closed = scratchClosed;
            closed.Clear();

            while (open.Count > 0) {
                HexTile current = open.Pop();
                if (closed.Contains(current)) continue;
                closed.Add(current);

                Eta here = field.Get(current);
                if (here.IsUnreachable) continue;
                if (here.turns > maxTurns) continue;

                List<HexTile> neighbors = current.neighbors;
                for (int i = 0; i < neighbors.Count; i++) {
                    HexTile next = neighbors[i];
                    if (next == null || closed.Contains(next)) continue;
                    if (!CanPassThrough(mover, next, ignoreEnemies) && !(passEnemy != null && mover.CanEnter(next) && passEnemy(next))) continue;
                    if (avoid != null && avoid(next)) continue;

                    int cost = StepCost(mover, current, next);
                    if (cost == int.MaxValue) continue;

                    int allowance = here.turns == 0 ? range : futureRange;

                    Eta candidate;
                    if (here.used + cost <= allowance) {
                        candidate = new Eta {
                            turns = here.turns,
                            used = here.used + cost,
                            steps = here.steps + 1
                        };
                    } else {
                        // Rolling into a new turn requires actually stopping here.
                        if (!CanFinishTurnOn(mover, current)) continue;
                        if (cost > futureRange) continue;          // unreachable at any budget
                        candidate = new Eta {
                            turns = here.turns + 1,
                            used = cost,
                            steps = here.steps + 1
                        };
                    }

                    if (candidate.turns > maxTurns) continue;
                    if (candidate.steps > stepBudget) continue;    // out of fuel

                    if (candidate.CompareTo(field.Get(next)) < 0) {
                        field.Set(next, candidate, current);
                        open.Push(next, candidate.Key);
                    }
                }
            }

            return field;
        }

        /// <summary>
        /// ThisTurn(<paramref name="mover"/>) on the board as it is now, from <paramref name="before"/>: the same field
        /// worked out on a board that differed only in who stands on <paramref name="changed"/> (a single-turn field
        /// depends on occupants only through which tiles it may pass). A tile it can no longer pass loses its arrival,
        /// and so does every tile its field reached through it; those, and tiles it may now pass, are searched again
        /// from the arrivals that stand (Dijkstra from there: the same arrivals as a search from scratch).
        /// </summary>
        public static MoveField RepairThisTurn(MoveField before, Unit mover, ICollection<HexTile> changed) {
            long __p = AIPerf.Begin();
            try { return Repair(before, mover, changed); }
            finally { AIPerf.End("path: AIPath.RepairThisTurn", __p); }
        }

        static MoveField Repair(MoveField before, Unit mover, ICollection<HexTile> changed) {
            MoveField field;
            if (pool.Count > 0) { field = pool.Pop(); field.Reset(mover); } else field = new MoveField(mover);
            foreach (KeyValuePair<HexTile, Eta> kv in before.Etas) field.Set(kv.Key, kv.Value, before.ParentOf(kv.Key));
            int range = RangeThisTurn(mover);
            int stepBudget = StepBudget(mover);
            List<HexTile> again = new List<HexTile>();
            Dictionary<HexTile, List<HexTile>> children = null;
            foreach (HexTile c in changed) {
                if (c == null || c == mover.tile) continue;
                bool pass = CanPassThrough(mover, c, false);
                if (pass) { if (!before.Reachable(c)) again.Add(c); continue; }
                if (!field.Reachable(c)) continue;
                if (children == null) {
                    children = new Dictionary<HexTile, List<HexTile>>();
                    foreach (HexTile t in before.Etas.Keys) {
                        HexTile p = before.ParentOf(t);
                        if (p == null) continue;
                        List<HexTile> l; if (!children.TryGetValue(p, out l)) children[p] = l = new List<HexTile>();
                        l.Add(t);
                    }
                }
                Stack<HexTile> todo = new Stack<HexTile>();
                todo.Push(c);
                while (todo.Count > 0) {
                    HexTile t = todo.Pop();
                    if (!field.Reachable(t)) continue;
                    field.Remove(t);
                    again.Add(t);
                    List<HexTile> l; if (children.TryGetValue(t, out l)) foreach (HexTile x in l) todo.Push(x);
                }
            }
            if (again.Count == 0) return field;
            AIHeap<HexTile> open = scratchOpen;
            open.Clear();
            HashSet<HexTile> closed = scratchClosed;
            closed.Clear();
            // Each tile to search again starts from its best neighbour whose arrival stands.
            foreach (HexTile t in again) {
                if (field.Reachable(t) || !CanPassThrough(mover, t, false)) continue;
                Eta best = Eta.Unreachable; HexTile from = null;
                List<HexTile> ns = t.neighbors;
                for (int i = 0; i < ns.Count; i++) {
                    HexTile n = ns[i];
                    if (n == null) continue;
                    Eta here = field.Get(n);
                    if (here.IsUnreachable) continue;
                    Eta cand;
                    if (!Step(mover, n, t, here, range, stepBudget, out cand)) continue;
                    if (cand.CompareTo(best) < 0) { best = cand; from = n; }
                }
                if (from == null) continue;
                field.Set(t, best, from);
                open.Push(t, best.Key);
            }
            // Newly passable tiles also improve on what stands: they are sources like the others.
            while (open.Count > 0) {
                HexTile current = open.Pop();
                if (closed.Contains(current)) continue;
                closed.Add(current);
                Eta here = field.Get(current);
                List<HexTile> neighbors = current.neighbors;
                for (int i = 0; i < neighbors.Count; i++) {
                    HexTile next = neighbors[i];
                    if (next == null || closed.Contains(next) || !CanPassThrough(mover, next, false)) continue;
                    Eta cand;
                    if (!Step(mover, current, next, here, range, stepBudget, out cand)) continue;
                    if (cand.CompareTo(field.Get(next)) < 0) {
                        field.Set(next, cand, current);
                        open.Push(next, cand.Key);
                    }
                }
            }
            return field;
        }

        /// <summary>One step of a single-turn search (ComputeField's rule with no turn after this one).</summary>
        static bool Step(Unit mover, HexTile from, HexTile to, Eta here, int range, int stepBudget, out Eta cand) {
            cand = Eta.Unreachable;
            if (here.turns > 0) return false;
            int cost = StepCost(mover, from, to);
            if (cost == int.MaxValue || here.used + cost > range) return false;
            cand = new Eta { turns = 0, used = here.used + cost, steps = here.steps + 1 };
            return cand.steps <= stepBudget;
        }

        /// <summary>
        /// Exact movement cost, for <paramref name="mover"/>, from any tile to the nearest of
        /// <paramref name="goals"/>, within <paramref name="budget"/> movement points — with
        /// the goal each tile reaches recorded in <paramref name="goalOf"/>.
        ///
        /// Dijkstra run backwards from the goals: stepping from a neighbour n onto tile c
        /// costs StepCost(mover, n, c), the price of entering c. This answers "can this unit,
        /// standing on X, get to a firing position against Y next turn" for every X at once,
        /// with real terrain, roads and blocking — where a hex-distance estimate sent a tank
        /// to starve in a corner chasing a target it could never actually reach.
        /// </summary>
        public static Dictionary<HexTile, int> CostToReach(Unit mover, IEnumerable<HexTile> goals, int budget,
                                                          out Dictionary<HexTile, HexTile> goalOf) {
            Dictionary<HexTile, int> cost = new Dictionary<HexTile, int>();
            goalOf = new Dictionary<HexTile, HexTile>();
            AIHeap<HexTile> open = new AIHeap<HexTile>();
            foreach (HexTile g in goals) {
                if (g == null || cost.ContainsKey(g)) continue;
                cost[g] = 0;
                goalOf[g] = g;
                open.Push(g, 0);
            }
            HashSet<HexTile> closed = new HashSet<HexTile>();
            while (open.Count > 0) {
                HexTile c = open.Pop();
                if (!closed.Add(c)) continue;
                int here = cost[c];
                List<HexTile> neighbors = c.neighbors;
                for (int i = 0; i < neighbors.Count; i++) {
                    HexTile n = neighbors[i];
                    if (n == null || closed.Contains(n)) continue;
                    if (!CanPassThrough(mover, n, false)) continue;
                    int step = StepCost(mover, n, c);
                    if (step == int.MaxValue) continue;
                    int next = here + step;
                    if (next > budget) continue;
                    int prev;
                    if (cost.TryGetValue(n, out prev) && prev <= next) continue;
                    cost[n] = next;
                    goalOf[n] = goalOf[c];
                    open.Push(n, next);
                }
            }
            return cost;
        }

        /// <summary>
        /// Tiles within attack range of <paramref name="origin"/>.
        ///
        /// The original HexTile.AllInAttackRange iterated dx/dy/dz independently,
        /// which is O(n^3) over a coordinate space where x+y+z is fixed. Deriving
        /// the third axis makes it O(n^2): at range 10 that is ~331 lookups instead
        /// of 9,261, and this runs per candidate tile per unit.
        /// </summary>
        public static List<HexTile> TilesInRange(HexTile origin, int minRange, int maxRange) {
            return new List<HexTile>(TilesInRangeShared(origin, minRange, maxRange));
        }

        // The tiles within a range never change: worked out once per tile and range, not for every
        // shot the AI weighs. Keyed by the tile itself (a new board is new tiles).
        static readonly Dictionary<HexTile, Dictionary<int, List<HexTile>>> rings = new Dictionary<HexTile, Dictionary<int, List<HexTile>>>();
        static readonly Dictionary<HexTile, Dictionary<int, List<HexTile>>> sortedRings = new Dictionary<HexTile, Dictionary<int, List<HexTile>>>();
        static HexGenerator ringsFor;

        /// <summary>As TilesInRange, but one shared list per tile and range, never to be changed by the caller.</summary>
        public static List<HexTile> TilesInRangeShared(HexTile origin, int minRange, int maxRange) {
            return Ring(rings, origin, minRange, maxRange, false);
        }

        /// <summary>As TilesInRangeShared, sorted by CombatMath.CompareTiles (the order the firing-tile choices use).</summary>
        public static List<HexTile> TilesInRangeSorted(HexTile origin, int minRange, int maxRange) {
            return Ring(sortedRings, origin, minRange, maxRange, true);
        }

        static readonly object ringLock = new object();

        /// <summary>Forget the cached rings of tiles (the board changed size: neighbours are new).</summary>
        public static void ClearCaches() {
            lock (ringLock) { rings.Clear(); sortedRings.Clear(); }
        }

        static List<HexTile> Ring(Dictionary<HexTile, Dictionary<int, List<HexTile>>> cache, HexTile origin, int minRange, int maxRange, bool sorted) {
            if (origin == null || maxRange < 0) return new List<HexTile>();
            // Shared by the AI's thread and the main one: a list, once made, is never changed.
            lock (ringLock) return RingLocked(cache, origin, minRange, maxRange, sorted);
        }

        static List<HexTile> RingLocked(Dictionary<HexTile, Dictionary<int, List<HexTile>>> cache, HexTile origin, int minRange, int maxRange, bool sorted) {
            if (ringsFor != HexGenerator.hg) { rings.Clear(); sortedRings.Clear(); ringsFor = HexGenerator.hg; }
            Dictionary<int, List<HexTile>> byRange;
            if (!cache.TryGetValue(origin, out byRange)) { byRange = new Dictionary<int, List<HexTile>>(); cache[origin] = byRange; }
            int key = (minRange + 2) * 1024 + maxRange;
            List<HexTile> r;
            if (byRange.TryGetValue(key, out r)) return r;
            r = ComputeRing(origin, minRange, maxRange);
            if (sorted) r.Sort(CombatMath.CompareTiles);
            byRange[key] = r;
            return r;
        }

        static List<HexTile> ComputeRing(HexTile origin, int minRange, int maxRange) {
            List<HexTile> result = new List<HexTile>();
            if (origin == null || maxRange < 0) return result;

            for (int dx = -maxRange; dx <= maxRange; dx++) {
                int lo = Mathf.Max(-maxRange, -dx - maxRange);
                int hi = Mathf.Min(maxRange, -dx + maxRange);
                for (int dy = lo; dy <= hi; dy++) {
                    int dz = -dx - dy;
                    HexTile t = HexGenerator.hg.get(origin.x + dx, origin.y + dy, origin.z + dz);
                    if (t == null) continue;
                    int d = origin.Distance(t);
                    if (d > minRange && d <= maxRange) result.Add(t);
                }
            }
            return result;
        }

        /// <summary>Hex distance without needing a HexTile instance on both ends.</summary>
        public static int Distance(HexTile a, HexTile b) {
            if (a == null || b == null) return int.MaxValue;
            return a.Distance(b);
        }
    }
}
