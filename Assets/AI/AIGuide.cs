using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexTactica.AI {

    /// <summary>
    /// A mission's guidance for one AI side (the scenario's AI No-Go / Avoid / Ignore / Commit / Bias actions): limits and
    /// leanings laid over the AI's own choices, never moves made for it. Within them the AI picks its own moves, targets
    /// and timing.
    ///
    ///   - No-go: never entered, ended on, unloaded onto or captured; fired into unless <c>noFire</c>. A unit already
    ///     inside may cross it on its way out (every turn it ends inside costs it, the deeper the more) and never comes back.
    ///   - Avoid (weight &gt; 0) / prefer (weight &lt; 0): a cost per tile of the way in and the stop there; within a turn's
    ///     move the way round is taken (AIExecutor walks the quietest path).
    ///   - Ignore: units, buildings, tiles, sides that are not there as targets or threats (left out of the map's enemies,
    ///     never attacked, never captured). They still stand where they stand: no walking through, no stacking.
    ///   - Commit: these units go for this tile until the mission ends it or it is achieved. They are on no other front or
    ///     task force, and every step toward it counts for more than anything but a real fight on the way.
    ///   - Bias: a weighted lean toward a compass direction or a tile, for the side or for some units.
    ///
    /// Built on the main thread (ScenarioScript), never changed after, so any thread may read it. It is in force on a
    /// thread while <see cref="Use"/> is (AIPlayer's thoughts and actions; AIParallel carries it to workers), and only for
    /// the side it is for: the game's own movement (a player's reach, the enemy's) never sees it.
    /// </summary>
    public sealed class AIGuide {

        public sealed class Commit {
            public string name = "";
            public HexTile target;
            public Building building;
            public readonly List<Unit> units = new List<Unit>();
        }

        public sealed class Bias {
            /// <summary>A screen direction (unit length: east, north), or zero: toward <see cref="toward"/>.</summary>
            public float dx, dy;
            public HexTile toward;
            /// <summary>Strength points per tile of progress.</summary>
            public float perTile;
            /// <summary>Only these units (null: the whole side).</summary>
            public HashSet<Unit> units;
        }

        public readonly Player side;
        /// <summary>What movement depends on (no-go ground, buildings not to be taken), summed up: the map's caches are thrown away when it changes (AIMapCache).</summary>
        public long stamp { get; private set; }

        readonly HashSet<HexTile> noGo = new HashSet<HexTile>();
        readonly HashSet<HexTile> noFire = new HashSet<HexTile>();
        readonly Dictionary<HexTile, int> depth = new Dictionary<HexTile, int>();
        readonly Dictionary<HexTile, float> avoid = new Dictionary<HexTile, float>();
        readonly HashSet<HexTile> ignoredTiles = new HashSet<HexTile>();
        readonly HashSet<Unit> ignoredUnits = new HashSet<Unit>();
        readonly HashSet<Building> ignoredBuildings = new HashSet<Building>();
        readonly HashSet<Player> ignoredSides = new HashSet<Player>();
        public readonly List<Commit> commits = new List<Commit>();
        public readonly List<Bias> biases = new List<Bias>();
        readonly Dictionary<Unit, Commit> commitOf = new Dictionary<Unit, Commit>();
        bool sealedUp;

        public AIGuide(Player side) { this.side = side; }

        /// <summary>Everything in it, summed up: two guides with the same content steer alike (ScenarioScript tells the AI only of a change).</summary>
        public long content { get; private set; }

        // ------------------------------------------------------------------ building (main thread, before Seal)

        public void NoGo(HexTile t, bool fire) { if (t == null || sealedUp) return; noGo.Add(t); if (!fire) noFire.Add(t); }
        public void Avoid(HexTile t, float weight) { if (t == null || sealedUp || weight == 0f) return; float w; avoid.TryGetValue(t, out w); avoid[t] = w + weight; }
        public void IgnoreTile(HexTile t) { if (t != null && !sealedUp) ignoredTiles.Add(t); }
        public void IgnoreUnit(Unit u) { if (u != null && !sealedUp) ignoredUnits.Add(u); }
        public void IgnoreBuilding(Building b) { if (b != null && !sealedUp) ignoredBuildings.Add(b); }
        public void IgnoreSide(Player p) { if (p != null && p != side && !sealedUp) ignoredSides.Add(p); }
        public void Add(Commit c) {
            if (c == null || c.target == null || sealedUp) return;
            commits.Add(c);
            foreach (Unit u in c.units) if (u != null && !commitOf.ContainsKey(u)) commitOf[u] = c;
        }
        public void Add(Bias b) { if (b != null && !sealedUp && b.perTile != 0f) biases.Add(b); }

        /// <summary>Done building: works out how deep every no-go tile lies (steps to the nearest tile outside).</summary>
        public AIGuide Seal() {
            sealedUp = true;
            Queue<HexTile> q = new Queue<HexTile>();
            foreach (HexTile t in noGo) {
                if (t.neighbors == null) continue;
                foreach (HexTile n in t.neighbors) if (n != null && !noGo.Contains(n)) { depth[t] = 1; q.Enqueue(t); break; }
            }
            while (q.Count > 0) {
                HexTile t = q.Dequeue();
                foreach (HexTile n in t.neighbors) if (n != null && noGo.Contains(n) && !depth.ContainsKey(n)) { depth[n] = depth[t] + 1; q.Enqueue(n); }
            }
            foreach (HexTile t in noGo) if (!depth.ContainsKey(t)) depth[t] = 99;   // the whole board: nowhere to go
            long h = 1;
            foreach (HexTile t in noGo) h += Hash(t, 1);
            foreach (HexTile t in ignoredTiles) h += Hash(t, 2);
            foreach (Building b in Building.all) if (b != null && b.tile != null && IgnoresBuilding(b)) h += Hash(b.tile, 3);
            stamp = h;
            long c = h * 31;
            foreach (KeyValuePair<HexTile, float> kv in avoid) c += Hash(kv.Key, 4) * (long)Math.Round(kv.Value * 1000f);
            foreach (HexTile t in noFire) c += Hash(t, 5);
            foreach (Unit u in ignoredUnits) c += u.GetHashCode() * 7L;
            foreach (Player p in ignoredSides) c += p.GetHashCode() * 11L;
            foreach (Commit k in commits) { c = c * 31 + Hash(k.target, 6); foreach (Unit u in k.units) c += u.GetHashCode() * 13L; }
            foreach (Bias b in biases) c = c * 31 + (long)Math.Round(b.perTile * 1000f) + (b.toward != null ? Hash(b.toward, 7) : (long)Math.Round(b.dx * 100f) * 1000 + (long)Math.Round(b.dy * 100f)) + (b.units != null ? b.units.Count : -1);
            content = c;
            if (!Empty) anyMade = true;
            return this;
        }

        static long Hash(HexTile t, int kind) { return ((long)t.x * 73856093L) ^ ((long)t.y * 19349663L) ^ (kind * 83492791L); }

        public bool Empty { get { return noGo.Count == 0 && avoid.Count == 0 && ignoredTiles.Count == 0 && ignoredUnits.Count == 0 && ignoredBuildings.Count == 0 && ignoredSides.Count == 0 && commits.Count == 0 && biases.Count == 0; } }
        public bool HasAvoid { get { return avoid.Count > 0; } }
        public bool HasIgnore { get { return ignoredTiles.Count > 0 || ignoredUnits.Count > 0 || ignoredBuildings.Count > 0 || ignoredSides.Count > 0; } }

        // ------------------------------------------------------------------ in force on a thread

        static volatile bool anyMade;
        [ThreadStatic] static AIGuide current;

        /// <summary>The guidance in force on this thread (null: none).</summary>
        public static AIGuide Current { get { return anyMade ? current : null; } }

        /// <summary>The guidance in force on this thread if it is <paramref name="p"/>'s, else null.</summary>
        public static AIGuide Of(Player p) {
            if (!anyMade || p == null) return null;
            AIGuide g = current;
            return g != null && g.side == p ? g : null;
        }

        /// <summary>Put <paramref name="g"/> in force on this thread until disposed (the one before comes back).</summary>
        public static IDisposable Use(AIGuide g) { return new Scope(g != null && !g.Empty ? g : null); }

        /// <summary>A worker thread takes its caller's guidance (AIParallel).</summary>
        internal static void SetCurrent(AIGuide g) { current = g; }

        sealed class Scope : IDisposable {
            readonly AIGuide was; bool done;
            public Scope(AIGuide g) { was = current; current = g; }
            public void Dispose() { if (done) return; done = true; current = was; }
        }

        // ------------------------------------------------------------------ movement (AIPath)

        /// <summary>May <paramref name="mover"/> step onto <paramref name="t"/> on its way? Not into a no-go zone from outside it.</summary>
        public static bool BarsPassage(Unit mover, HexTile t) {
            if (!anyMade || mover == null || t == null) return false;
            AIGuide g = current;
            if (g == null || g.side != mover.owner || g.noGo.Count == 0) return false;
            return g.noGo.Contains(t) && !g.noGo.Contains(mover.tile);
        }

        /// <summary>
        /// May <paramref name="mover"/> end its turn on <paramref name="t"/>? Not in a no-go zone (unless it stands in one now:
        /// its way out may need a night inside, priced by <see cref="StopCost"/>), nor, if it could take it, on a building it ignores.
        /// </summary>
        public static bool BarsStop(Unit mover, HexTile t) {
            if (!anyMade || mover == null || t == null) return false;
            AIGuide g = current;
            if (g == null || g.side != mover.owner) return false;
            if (g.noGo.Contains(t) && !g.noGo.Contains(mover.tile)) return true;
            Building b = t.building;
            return b != null && b.owner != mover.owner && Building.CanCapture(mover) && g.IgnoresBuilding(b);
        }

        public bool InNoGo(HexTile t) { return t != null && noGo.Contains(t); }
        /// <summary>Steps from a no-go tile to the nearest tile outside (0: not in one).</summary>
        public int Depth(HexTile t) { int d; return t != null && depth.TryGetValue(t, out d) ? d : 0; }
        public bool NoFireAt(HexTile t) { return t != null && noFire.Contains(t); }
        public float AvoidAt(HexTile t) { float w; return t != null && avoid.TryGetValue(t, out w) ? w : 0f; }

        // ------------------------------------------------------------------ targets

        public bool Ignores(Unit u) {
            if (u == null) return false;
            if (ignoredUnits.Contains(u) || (u.owner != null && ignoredSides.Contains(u.owner))) return true;
            HexTile t = u.tile;
            if (t == null) return false;
            if (ignoredTiles.Contains(t)) return true;
            // An HQ unit stands for its building.
            return u.Hub != null && u.Hub.producer && t.building != null && IgnoresBuilding(t.building);
        }

        public bool IgnoresBuilding(Building b) {
            if (b == null) return false;
            return ignoredBuildings.Contains(b) || (b.tile != null && ignoredTiles.Contains(b.tile)) || (b.owner != null && ignoredSides.Contains(b.owner));
        }

        /// <summary>Is <paramref name="b"/> left out of <paramref name="p"/>'s plans (its guidance, on this thread, ignores it)?</summary>
        public static bool IgnoredBy(Player p, Building b) { AIGuide g = Of(p); return g != null && g.IgnoresBuilding(b); }
        /// <summary>Is <paramref name="u"/> no target for <paramref name="p"/>?</summary>
        public static bool IgnoredBy(Player p, Unit u) { AIGuide g = Of(p); return g != null && g.Ignores(u); }

        /// <summary>May <paramref name="attacker"/> fire on <paramref name="defender"/>? Not on one it ignores, nor into ground it may not fire into.</summary>
        public static bool BarsFire(Unit attacker, Unit defender) {
            AIGuide g = Of(attacker != null ? attacker.owner : null);
            if (g == null || defender == null) return false;
            return g.Ignores(defender) || g.NoFireAt(defender.tile);
        }

        // ------------------------------------------------------------------ commitments

        public Commit CommitOf(Unit u) { Commit c; return u != null && commitOf.TryGetValue(u, out c) ? c : null; }
        public bool Committed(Unit u) { return u != null && commitOf.ContainsKey(u); }

        /// <summary>
        /// What an attack by a committed unit on whoever holds its target, or stands beside it, adds (a fraction of the
        /// target's worth): as a scenario objective prices "hit whoever holds the city" (ScenarioAIGoal), at full weight.
        /// </summary>
        public float CommitAttack(Unit attacker, Unit defender, CombatOutcome o) {
            Commit c = CommitOf(attacker);
            if (c == null || defender == null || defender.tile == null) return 0f;
            int d = defender.tile.Distance(c.target);
            if (d > 1) return 0f;
            float b = 1f + 0.5f * o.damageToDefender + (o.defenderRetreats ? 1.5f : 0f) + (o.defenderDies ? 2f : 0f);
            return b * (d == 0 ? 2f : 1f);
        }

        // ------------------------------------------------------------------ the move's score (AITactical.ByWorld)

        /// <summary>Strength points per step toward a commitment's target: twice the campaign's lean (AIProfile.campaignStep).</summary>
        public const float CommitStep = 2f;
        /// <summary>Strength points per tile of the way into an avoid zone at weight 1 (the stop there counts double).</summary>
        public const float AvoidPerTile = 0.5f;
        /// <summary>Strength points per tile of progress at bias weight 1.</summary>
        public const float BiasPerTile = 0.5f;

        /// <summary>
        /// What ending on <paramref name="stop"/> is worth to <paramref name="u"/> by this guidance, in gold (as the world
        /// score): the way in to avoid ground (<paramref name="route"/>: its cost to each stop, RouteAvoid), the lean of
        /// every bias, a commitment's pull, and a night spent in a no-go zone it is leaving. <paramref name="lean"/>: the
        /// part of it that pulls (bias, prefer ground, progress toward a commitment), which never turns a move that is worse
        /// than a shot into a better one (AITactical.ByWorld: a lean, not an order; fights on the way are still taken).
        /// </summary>
        public float StopValue(Unit u, HexTile stop, AIMap map, Dictionary<HexTile, float> route, out float lean, out string why) {
            why = null; lean = 0f;
            if (u == null || u.tile == null || stop == null) return 0f;
            float worth = AIScore.Worth(u);
            float v = 0f;
            if (avoid.Count > 0) {
                float r = 0f;
                if (route != null && stop != u.tile) route.TryGetValue(stop, out r);
                float at = AvoidAt(stop);
                float cost = (Mathf.Max(0f, r) + at) * AvoidPerTile * worth;
                if (cost != 0f) { v -= cost; why = Add(why, cost > 0f ? "avoid" : "prefer", -cost); if (cost < 0f) lean -= cost; }
            }
            if (noGo.Count > 0 && noGo.Contains(stop)) {
                int d; depth.TryGetValue(stop, out d);
                float cost = (2f + d) * worth;
                v -= cost; why = Add(why, "noGo", -cost);
            }
            // Standing on a building it ignores and could take (it was there before the guidance came): off it.
            if (stop.building != null && stop.building.owner != u.owner && Building.CanCapture(u) && IgnoresBuilding(stop.building)) {
                float cost = 3f * worth;
                v -= cost; why = Add(why, "ignored building", -cost);
            }
            for (int i = 0; i < biases.Count; i++) {
                Bias b = biases[i];
                if (b.units != null && !b.units.Contains(u)) continue;
                float gained = b.toward != null ? u.tile.Distance(b.toward) - stop.Distance(b.toward) : North(u.tile, stop, b.dx, b.dy);
                float x = gained * b.perTile * worth;
                if (x != 0f) { v += x; why = Add(why, "bias", x); if (x > 0f) lean += x; }
            }
            Commit c = CommitOf(u);
            if (c != null && map != null) {
                int now = map.Travel(u, u.tile, c.target), then = map.Travel(u, stop, c.target);
                float x = (now - then) * CommitStep * worth;
                int d = stop.Distance(c.target);
                bool takes = c.building != null && Building.CanCapture(u) && c.building.owner != u.owner;
                if (stop == c.target) x += (takes || c.building == null ? 4f : -1f) * worth;   // a unit that cannot take it leaves the tile to one that can
                else if (d >= Mathf.Max(1, u.MinRange + 1) && d <= Mathf.Max(1, u.AttackRange)) x += 1f * worth;
                if (x != 0f) { v += x; why = Add(why, "commit", x); if (x > 0f) lean += x; }
            }
            return v;
        }

        static string Add(string why, string name, float x) { return (why == null ? "" : why + " ") + name + " " + (x >= 0f ? "+" : "") + x.ToString("0"); }

        /// <summary>The board's row height, in the units it is drawn in: one tile north.</summary>
        public const float RowHeight = 6.5f;

        /// <summary>
        /// Tiles of progress from <paramref name="a"/> to <paramref name="b"/> along the screen direction (dx east, dy north),
        /// as the board is drawn (HexGenerator: columns of flat-topped hexes, a column 16/3 units across, a row 6.5 high).
        /// </summary>
        public static float North(HexTile a, HexTile b, float dx, float dy) {
            float ex = (b.x - a.x) * 16f / 3f, ny = -((b.y - a.y) + (b.x - a.x) * 0.5f) * RowHeight;
            return (ex * dx + ny * dy) / RowHeight;
        }

        /// <summary>A compass direction (N, NE, E, SE, S, SW, W, NW; or north, south-east...) as a screen direction; false if it is none.</summary>
        public static bool Compass(string s, out float dx, out float dy) {
            dx = 0f; dy = 0f;
            if (string.IsNullOrEmpty(s)) return false;
            string k = s.Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");
            switch (k) {
                case "NORTH": k = "N"; break; case "SOUTH": k = "S"; break; case "EAST": k = "E"; break; case "WEST": k = "W"; break;
                case "NORTHEAST": k = "NE"; break; case "NORTHWEST": k = "NW"; break; case "SOUTHEAST": k = "SE"; break; case "SOUTHWEST": k = "SW"; break;
            }
            if (k.Length == 0 || k.Length > 2) return false;
            foreach (char ch in k) { if (ch == 'N') dy += 1f; else if (ch == 'S') dy -= 1f; else if (ch == 'E') dx += 1f; else if (ch == 'W') dx -= 1f; else return false; }
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len <= 0f) return false;
            dx /= len; dy /= len;
            return true;
        }

        // ------------------------------------------------------------------ the quiet way (avoid zones)

        /// <summary>
        /// For each tile <paramref name="u"/> can reach this turn, the least avoid weight on a way there (the tiles entered,
        /// not the start; prefer ground counts as nothing on the way). One search over (tile, movement used): a way round
        /// that costs more movement but stays in the turn is found. Null when there is no avoid ground.
        /// </summary>
        public Dictionary<HexTile, float> RouteAvoid(Unit u) {
            if (avoid.Count == 0 || u == null || u.tile == null) return null;
            Dictionary<HexTile, float> best = new Dictionary<HexTile, float>();
            foreach (KeyValuePair<HexTile, Node> kv in Quiet(u, null)) best[kv.Key] = kv.Value.cost;
            return best;
        }

        /// <summary>The way <paramref name="u"/> walks to <paramref name="dest"/> this turn through the least avoid ground (its tile first); null: none in reach.</summary>
        public List<HexTile> QuietPath(Unit u, HexTile dest) {
            if (avoid.Count == 0 || u == null || u.tile == null || dest == null || dest == u.tile) return null;
            Node n;
            if (!Quiet(u, dest).TryGetValue(dest, out n)) return null;
            List<HexTile> path = new List<HexTile>();
            for (; n != null && path.Count < 256; n = n.from) path.Add(n.tile);
            path.Reverse();
            return path.Count >= 2 && path[0] == u.tile ? path : null;
        }

        sealed class Node { public HexTile tile; public int used, steps; public float cost; public Node from; }

        /// <summary>Dijkstra over (tile, movement used), by avoid weight, then movement: each tile's best arrival it may stop on.</summary>
        Dictionary<HexTile, Node> Quiet(Unit u, HexTile dest) {
            int range = AIPath.RangeThisTurn(u), budget = AIPath.StepBudget(u);
            Dictionary<HexTile, Node> best = new Dictionary<HexTile, Node>();
            Dictionary<HexTile, Node[]> states = new Dictionary<HexTile, Node[]>();
            AIHeap<Node> open = new AIHeap<Node>();
            Node start = new Node { tile = u.tile };
            states[u.tile] = new Node[range + 1];
            states[u.tile][0] = start;
            open.Push(start, 0);
            HashSet<Node> closed = new HashSet<Node>();
            while (open.Count > 0) {
                Node cur = open.Pop();
                if (!closed.Add(cur)) continue;
                if (cur.tile != u.tile && AIPath.CanFinishTurnOn(u, cur.tile) && !best.ContainsKey(cur.tile)) best[cur.tile] = cur;
                if (dest != null && cur.tile == dest) break;
                if (cur.steps >= budget || cur.tile.neighbors == null) continue;
                List<HexTile> ns = cur.tile.neighbors;
                for (int i = 0; i < ns.Count; i++) {
                    HexTile n = ns[i];
                    if (n == null || !AIPath.CanPassThrough(u, n, false)) continue;
                    int c = AIPath.StepCost(u, cur.tile, n);
                    if (c == int.MaxValue || cur.used + c > range) continue;
                    int used = cur.used + c;
                    float w = cur.cost + Mathf.Max(0f, AvoidAt(n));
                    Node[] at;
                    if (!states.TryGetValue(n, out at)) states[n] = at = new Node[range + 1];
                    Node had = at[used];
                    if (had != null && (closed.Contains(had) || had.cost <= w)) continue;
                    Node nx = new Node { tile = n, used = used, steps = cur.steps + 1, cost = w, from = cur };
                    at[used] = nx;
                    open.Push(nx, (long)Math.Round(w * 1000f) * 4096 + used);
                }
            }
            return best;
        }

        public override string ToString() {
            return "guidance: " + noGo.Count + " no-go tiles, " + avoid.Count + " avoid tiles, ignores " + ignoredUnits.Count + " units, " + ignoredBuildings.Count + " buildings, "
                + ignoredTiles.Count + " tiles, " + ignoredSides.Count + " sides; " + commits.Count + " commitments; " + biases.Count + " biases";
        }
    }
}
