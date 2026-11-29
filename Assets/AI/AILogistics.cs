using System.Collections.Generic;
using UnityEngine;

namespace HexTactica.AI {

    /// <summary>
    /// Supply for the campaign's fronts, planned at the start of each turn.
    ///
    /// The fronts (task forces with units) in order of their size, largest first. For each, the
    /// logistics chain comes first: from the static network (HQ and our buildings) toward the front
    /// (its staging ground while it gathers, its objective once it has gone in), of the supply units
    /// not yet given to an earlier front's chain, and never ahead of that front's units (AISupplyChain).
    /// The chain takes only the supply units that bring supply nearer the front — none when the front
    /// is already on or beside supplied ground; its links are the front's link nodes, the only supply
    /// units the chain keeps connected. Its links ride trucks where it has them, each at the farthest
    /// tile its truck keeps it linked from (a few walk), as a player builds a supply line.
    ///
    /// The supply units left over after every chain are the fronts' own, shared out by the number of
    /// units in each front (the largest first takes any remainder). Each heads to its front — on a free
    /// truck if one can take it (claimed now, before any fighting unit picks a ride: the first supply
    /// unit aboard a vehicle gains more from it than anyone; a second gains nothing, so one each) — and,
    /// once near it, is placed by the ordinary tactical supply placement (AISupplyPlanner) to serve the
    /// units around it.
    /// </summary>
    public class AILogistics {

        public class Task {
            public CampaignObjective front;
            public HexTile goal;
            /// <summary>An ordinary front's (AIStrategic): the fallback, served after the campaign's.</summary>
            public bool ordinary;
            /// <summary>An owned FOB (or other supply building) the chain makes for first, cut off now, that brings supply nearer the front once joined.</summary>
            public Building fob;
            public int size;
            public readonly List<SupplyPoint> chain = new List<SupplyPoint>();
            public readonly List<SupplyPoint> tactical = new List<SupplyPoint>();
            /// <summary>The chain does not bring supply to the front this turn (spare supply goes to its head).</summary>
            public bool gap;
            /// <summary>... and there is no spare supply unit to send it either (buying pressure: AIProduction).</summary>
            public bool short_;
            /// <summary>Power (worth times strength, the scale AIProduction values fighting units on) of the front's fighting units standing outside supply.</summary>
            public float unsupplied;
            /// <summary>Its goal's land holds no ground our supply buildings reach (AIMap.SupplyAcrossWater): its supply goes by ship.</summary>
            public bool acrossWater;
            /// <summary>... and none of our supply reaches that land now: troop ships bound there carry a supply unit along.</summary>
            public bool bare;
            /// <summary>The naval yard its supply embarks from (acrossWater): ours, nearest its goal.</summary>
            public Building yard;
        }

        /// <summary>A truck claimed for one of a front's own supply units, and where it takes it.</summary>
        public class Ride { public Unit truck; public HexTile to; public Task task; }

        public readonly List<Task> tasks = new List<Task>();
        public readonly Dictionary<SupplyPoint, Task> chainOf = new Dictionary<SupplyPoint, Task>();
        public readonly Dictionary<SupplyPoint, Task> tacticalOf = new Dictionary<SupplyPoint, Task>();
        public readonly Dictionary<SupplyPoint, Ride> rides = new Dictionary<SupplyPoint, Ride>();
        /// <summary>
        /// A front's own supply unit riding along in a troop ship bound for land without our supply (the
        /// ship at the front's naval yard, taking on troops or about to): it gets in; once the troops are ashore it is a
        /// chain link aboard, and the ship holds off that shore for it (the chain places it, linked).
        /// </summary>
        public readonly Dictionary<SupplyPoint, Unit> alongs = new Dictionary<SupplyPoint, Unit>();
        /// <summary>Where each supply unit on foot in <see cref="alongs"/> meets its ship (RideAlong).</summary>
        public readonly Dictionary<SupplyPoint, Meet> alongMeet = new Dictionary<SupplyPoint, Meet>();
        /// <summary>Free ships: empty transport ships claimed by no one.</summary>
        public int freeShips;
        /// <summary>
        /// Each chain link's own truck (claimed before any front's supply unit gets a ride): the truck it is
        /// aboard, or the one coming for it. Aboard, a link's supply reaches as far as its truck can move, so a
        /// chain link is the first supply unit to ride; and once aboard it stays aboard
        /// (AITransportPlanner.KeepsAboard). A truck claimed for a link stays with it from turn to turn while both are there
        /// (<see cref="PreviousChainTrucks"/>).
        /// </summary>
        public readonly Dictionary<SupplyPoint, Unit> chainTrucks = new Dictionary<SupplyPoint, Unit>();
        /// <summary>Where each chain link is planned to stand this turn (as the chains were chosen): where its truck takes it, for infantry riding along.</summary>
        public readonly Dictionary<SupplyPoint, HexTile> linkTiles = new Dictionary<SupplyPoint, HexTile>();
        /// <summary>Last turn's <see cref="chainTrucks"/> (set by AIPlayer): a truck keeps the link it was coming for.</summary>
        [System.ThreadStatic] public static Dictionary<SupplyPoint, Unit> PreviousChainTrucks;
        /// <summary>
        /// What each supply unit joined to the network is doing for the war: the fighting units supplied
        /// only through it — in contact (front-line combat) counting most, then on a campaign front — and
        /// a campaign front's chain links. The ordinary fronts' units count for nothing: they are not left
        /// behind on purpose, but nothing is kept for them. Only supply units with a duty are protected from
        /// being cut off (AISupplyChain.Harm, AIPlayer.KeepLinks).
        /// </summary>
        public readonly Dictionary<SupplyPoint, float> duty = new Dictionary<SupplyPoint, float>();
        public readonly HashSet<SupplyPoint> dutied = new HashSet<SupplyPoint>();
        /// <summary>The protected supply units this turn (dutied), for AISupplyChain.Harm and AIPlayer.KeepLinks.</summary>
        [System.ThreadStatic] public static HashSet<SupplyPoint> Protect;
        /// <summary>Fighting units on a campaign front or in contact: kept in supply where they are (AISupplyChain.Harm).</summary>
        public readonly HashSet<Unit> protectUnits = new HashSet<Unit>();
        [System.ThreadStatic] public static HashSet<Unit> ProtectUnitsNow;
        /// <summary>The campaign's demand for one more supply unit (AICampaign.supplyDemand) and what for.</summary>
        public float supplyDemand;
        public string supplyDemandFor;
        public float supplyDemandNeed;
        /// <summary>Free trucks after the claims.</summary>
        public int freeTrucks;

        /// <summary>Where a front's supply goes: its staging ground while it gathers, its objective once it has gone in.</summary>
        public static HexTile Goal(CampaignObjective o) { return o.went || o.staging == null ? o.target : o.staging; }

        /// <summary>
        /// Where the front tells its chain it needs supply: its unit out of our
        /// supply nearest its target, else its unit nearest its target — where its units are, not where it is
        /// going; the chain works out its own links. Off (or no units): Goal(o).
        /// </summary>
        public static HexTile Goal(CampaignObjective o, AIMap map) {
            if (o.target == null) return Goal(o);
            Unit need = null, lead = null; int nd = int.MaxValue, ld = int.MaxValue;
            foreach (Unit u in o.units) {
                if (u == null || u.tile == null || u.Firepower <= 0 || u.Hub != null || u.trasnporter != null) continue;
                int d = u.tile.Distance(o.target);
                if (d < ld || (d == ld && lead != null && AIMap.CompareUnits(u, lead) < 0)) { ld = d; lead = u; }
                if (map.SupplyDepth(u.tile) <= 0 && (d < nd || (d == nd && need != null && AIMap.CompareUnits(u, need) < 0))) { nd = d; need = u; }
            }
            Unit at = need ?? lead;
            return at != null ? at.tile : Goal(o);
        }

        static int Size(CampaignObjective o) {
            int n = 0;
            foreach (Unit u in o.units) if (u != null && u.tile != null && u.Firepower > 0 && u.Hub == null) n++;
            return n;
        }

        public static bool IsCarrier(Unit t) {
            return t != null && t.tile != null && t.trasnporter == null && Transporting.IsTransport(t) && t.Firepower <= 1 && !LocomotionRules.IsAirborne(t.locomotion) && !LocomotionRules.IsNaval(t.locomotion);
        }

        /// <summary>
        /// A transport that can carry supply for <paramref name="t"/>: on its land, a ground one; across water
        ///, a ship too, or an aircraft that holds where it stops (not one that must go back to a runway).
        /// </summary>
        public static bool IsCarrierFor(Unit c, Task t) {
            if (c != null && c.trasnporter != null) return false;   // aboard another transport: it goes where that one goes
            if (IsCarrier(c)) return true;
            if (t == null || !t.acrossWater || c == null || c.tile == null || !Transporting.IsTransport(c) || c.Firepower > 1 || c.Hub != null) return false;
            if (LocomotionRules.IsNaval(c.locomotion)) return true;
            return LocomotionRules.IsAirborne(c.locomotion) && (!LocomotionRules.NeedsBase(c.locomotion) || LocomotionRules.ResuppliedInSupply(c.locomotion));
        }

        static bool ServesShips(Building b) {
            if (b == null) return false;
            foreach (Unit t in b.Purchasable()) if (t != null && LocomotionRules.IsNaval(t.locomotion)) return true;
            return false;
        }

        public static AILogistics Make(AIMap map, AICampaign campaign, ICollection<Unit> reservedTrucks) { return Make(map, campaign, reservedTrucks, null); }

        /// <param name="ordinary">The ordinary fronts (AIStrategic) of the units on no task force: each is a
        /// front for supply too, toward its objective (or where it stands).</param>
        public static AILogistics Make(AIMap map, AICampaign campaign, ICollection<Unit> reservedTrucks, List<Front> ordinary) {
            AILogistics l = new AILogistics();
            if (campaign == null) return l;
            l.supplyDemand = campaign.supplyDemand; l.supplyDemandFor = campaign.supplyDemandFor; l.supplyDemandNeed = campaign.supplyDemandNeed;
            List<CampaignObjective> fronts = new List<CampaignObjective>(campaign.objectives);
            if (ordinary != null)
                foreach (Front f in ordinary) {
                    if (f.campaign) continue;
                    HexTile at = f.objectiveTile ?? f.center;
                    if (at == null) continue;
                    CampaignObjective o = new CampaignObjective { kind = CampaignKind.Clear, target = at, went = true, priority = f.priority, ordinaryFront = true };
                    foreach (Unit u in f.assigned) if (u != null && u.Hub == null) o.units.Add(u);
                    fronts.Add(o);
                }
            foreach (CampaignObjective o in fronts) {
                if (o.kind == CampaignKind.Scout || o.target == null) continue;
                int n = Size(o);
                if (n > 0) l.tasks.Add(new Task { front = o, goal = Goal(o, map), size = n, ordinary = o.ordinaryFront });
            }
            foreach (Task t in l.tasks)
                foreach (Unit u in t.front.units) if (u != null && u.tile != null && u.Firepower > 0 && u.Hub == null && map.SupplyDepth(u.tile) <= 0) t.unsupplied += AIScore.Worth(u) * u.Strength;
            foreach (Task t in l.tasks) {
                t.acrossWater = map.SupplyAcrossWater(t.front.target);
                if (!t.acrossWater) continue;
                t.bare = true;
                foreach (KeyValuePair<HexTile, int> kv in map.LandSteps(t.front.target)) if (map.SupplyDepth(kv.Key) > 0) { t.bare = false; break; }
                int yd = int.MaxValue;
                foreach (Building b in Building.all) {
                    if (b == null || b.tile == null || b.owner != map.player || !b.Functioning || !ServesShips(b)) continue;
                    if (map.SupplyDepth(b.tile) <= 0) continue;   // embarks inside our supply
                    int d = b.tile.Distance(t.front.target);
                    if (d < yd || (d == yd && t.yard != null && CombatMath.CompareTiles(b.tile, t.yard.tile) < 0)) { yd = d; t.yard = b; }
                }
            }
            // Which front's chain is chosen first (AIFixes.FrontsBySize): a front across water with none of our supply there
            // (it needs supply carried over: AISupplyChain links at sea), then the one with the most out of supply, then the
            // largest, the campaign's and the ordinary ones together (the campaign's first only between equals). (Campaign
            // fronts first whatever their size: a one-unit Secure took the chain links, and Jori's fourteen-unit army, an
            // ordinary front, was left "chain short, nothing spare" and starved.) Between equals, the campaign's priority,
            // then the board. Off: the campaign's fronts first, largest first, then the ordinary ones.
            if (AIFixes.FrontsBySize)
                l.tasks.Sort((a, b) => {
                    bool ab = a.acrossWater && a.bare, bb = b.acrossWater && b.bare;
                    if (ab != bb) return ab ? -1 : 1;
                    int c = b.unsupplied.CompareTo(a.unsupplied); if (c != 0) return c;
                    c = b.size.CompareTo(a.size); if (c != 0) return c;
                    if (a.ordinary != b.ordinary) return a.ordinary ? 1 : -1;
                    c = b.front.priority.CompareTo(a.front.priority); if (c != 0) return c;
                    return CombatMath.CompareTiles(a.front.target, b.front.target);
                });
            else
                l.tasks.Sort((a, b) => {
                    if (a.ordinary != b.ordinary) return a.ordinary ? 1 : -1;
                    int c = b.size.CompareTo(a.size); if (c != 0) return c;
                    c = b.front.priority.CompareTo(a.front.priority); if (c != 0) return c;
                    return CombatMath.CompareTiles(a.front.target, b.front.target);
                });
            // Only supply units joined to the network now: one cut off moves as a unit (AISupplyPlanner),
            // which brings it back to our supply first.
            SupplyNetwork.Result now = SupplyNetwork.SolveAll(map.player, new Dictionary<SupplyPoint, HexTile>());
            List<SupplyPoint> pool = new List<SupplyPoint>();
            foreach (SupplyPoint h in map.ownHubs)
                if (h != null && !h.producer && h.myUnit != null && h.myUnit.tile != null && !LocomotionRules.IsNaval(h.myUnit.locomotion) && !LocomotionRules.IsAirborne(h.myUnit.locomotion) && (now.connectedHubs.Contains(h) || (h.myUnit.trasnporter != null && LocomotionRules.IsNaval(h.myUnit.trasnporter.locomotion)))) pool.Add(h);
            if (l.tasks.Count == 0) return l;

            // A supply building of ours cut off from the network — a FOB — that would carry supply nearer
            // the front once joined: the chain makes for it first (joined, it supplies like the HQ).
            foreach (Task t in l.tasks) {
                Dictionary<HexTile, int> toGoal = map.LandSteps(t.goal);
                int reachNow = int.MaxValue;
                foreach (KeyValuePair<HexTile, int> kv in toGoal) if (map.SupplyDepth(kv.Key) > 0 && kv.Value < reachNow) reachNow = kv.Value;
                if (reachNow == 0) continue;
                Building best = null; int bestGap = int.MaxValue;
                foreach (Building b in Building.all) {
                    if (b == null || b.owner != map.player || !b.producesSupply || b.IsHQ || b.tile == null || !b.Functioning) continue;
                    bool joined = b.tile != null && map.SupplyDepth(b.tile) > 0;
                    if (joined) continue;
                    int there; if (!toGoal.TryGetValue(b.tile, out there) || there >= reachNow - 2) continue;   // not nearer the front by much
                    // The one nearest our supply now: the least chain to join it.
                    Dictionary<HexTile, int> toB = map.LandSteps(b.tile);
                    int gap = int.MaxValue; foreach (KeyValuePair<HexTile, int> kv in toB) if (map.SupplyDepth(kv.Key) > 0 && kv.Value < gap) gap = kv.Value;
                    if (gap < bestGap || (gap == bestGap && best != null && CombatMath.CompareTiles(b.tile, best.tile) < 0)) { bestGap = gap; best = b; }
                }
                if (best != null) { t.fob = best; t.goal = best.tile; }
            }

            // The logistics chains first, largest front first. Choosing them, the chain connects no one
            // (it is choosing who its links are).
            // A link one front's chain released for crowding is not another front's link this turn, and the links the fronts
            // before it kept are kept for spacing (AIFixes.NoRetake: released beside the HQ by one front, the same supply unit
            // was the next front's only link, and held there).
            HashSet<SupplyPoint> released = new HashSet<SupplyPoint>();
            List<HexTile> wasKept = AISupplyChain.KeptElsewhere;
            try {
            foreach (Task t in l.tasks) {
                if (pool.Count == 0) { t.gap = t.short_ = t.unsupplied > 0f; continue; }
                List<SupplyPoint> offer = pool;
                if (AIFixes.NoRetake) { offer = new List<SupplyPoint>(); foreach (SupplyPoint h in pool) if (!released.Contains(h)) offer.Add(h); AISupplyChain.KeptElsewhere = new List<HexTile>(l.linkTiles.Values); }
                AISupplyChain.Plan p = Chain(map, t, offer, null, reservedTrucks, new HashSet<SupplyPoint>());
                foreach (KeyValuePair<SupplyPoint, HexTile> lk in p.links) { if (!pool.Contains(lk.Key)) continue; t.chain.Add(lk.Key); l.chainOf[lk.Key] = t; l.linkTiles[lk.Key] = lk.Value; }
                foreach (SupplyPoint h in t.chain) pool.Remove(h);
                foreach (SupplyPoint h in p.released) released.Add(h);
                t.gap = p.reachSteps > 0 && t.unsupplied > 0f;
            }
            } finally { AISupplyChain.KeptElsewhere = wasKept; }

            // A supply unit aboard a ship is a link at sea, never a front's own to be put ashore: the chain of
            // the front across water nearest it keeps it (aboard, linked where the ship can be: AISupplyChain).
            foreach (SupplyPoint h in new List<SupplyPoint>(pool)) {
                Unit c = h.myUnit.trasnporter;
                if (c == null || !LocomotionRules.IsNaval(c.locomotion)) continue;
                Task near = null; int nd = int.MaxValue;
                foreach (Task t in l.tasks) { if (!t.acrossWater) continue; int d = c.tile.Distance(t.front.target); if (d < nd) { nd = d; near = t; } }
                if (near == null) continue;
                near.chain.Add(h); l.chainOf[h] = near; l.linkTiles[h] = c.tile; pool.Remove(h);
            }

            // The rest: the fronts' own, by their number of units, the largest first taking any remainder.
            // First what each needs — one for every campaignUnitsPerSupply of its units, the largest front
            // first — then any left over by their number of units.
            int total = 0; foreach (Task t in l.tasks) total += t.size;
            int left = pool.Count;
            Dictionary<Task, int> share = new Dictionary<Task, int>();
            int given = 0;
            int per = Mathf.Max(1, map.profile.campaignUnitsPerSupply);
            foreach (Task t in l.tasks) { int want = Mathf.Min(Mathf.CeilToInt(t.size / (float)per), left - given); share[t] = want; given += want; }
            int extra = left - given, extraGiven = 0;
            foreach (Task t in l.tasks) { int e = Mathf.FloorToInt(extra * t.size / (float)Mathf.Max(1, total)); share[t] += e; extraGiven += e; }
            for (int i = 0; extraGiven < extra; i = (i + 1) % l.tasks.Count) { share[l.tasks[i]]++; extraGiven++; }
            foreach (Task t in l.tasks) {
                for (int k = 0; k < share[t] && pool.Count > 0; k++) {
                    // The nearest to the front's units.
                    SupplyPoint best = null; int bd = int.MaxValue;
                    foreach (SupplyPoint h in pool) {
                        int d = NearestOf(t, h.myUnit, map);
                        if (d < bd || (d == bd && best != null && AIMap.CompareUnits(h.myUnit, best.myUnit) < 0)) { bd = d; best = h; }
                    }
                    if (best == null) break;
                    t.tactical.Add(best); l.tacticalOf[best] = t; pool.Remove(best);
                }
            }

            // Duty (see duty): who each supply unit keeps supplied.
            // Only where the enemy is (front line: in contact, or within reach of an enemy the fog may hide that
            // we remember): a front with none of its units threatened is no priority, and its supply and
            // transports are free to move. (With no enemy anywhere, every front's units were protected and
            // trucks were held four turns at a time in the corner of the map.)
            HashSet<Unit> onFront = new HashSet<Unit>();
            HashSet<Task> engaged = new HashSet<Task>();
            foreach (Task t in l.tasks) if (!t.ordinary && t.front.units.Exists(u => Threatened(u, map))) { engaged.Add(t); foreach (Unit u in t.front.units) if (u != null) onFront.Add(u); }
            foreach (Unit u in map.ownUnits) if (u != null && u.tile != null && u.Firepower > 0 && u.Hub == null && (onFront.Contains(u) || Threatened(u, map))) l.protectUnits.Add(u);
            // A campaign front beyond our supply with no supply of its own — no chain link, none of its own —
            // does not go beyond our supply (AITactical.CampaignStep): it scouts and presses near it.
            // All out (AIKnowledge): it goes anyway.
            foreach (Task t in l.tasks) if (!t.ordinary) t.front.noSupply = t.gap && t.chain.Count == 0 && t.tactical.Count == 0 && !map.AllOut;
            SupplyNetwork.Result all = SupplyNetwork.SolveAll(map.player, new Dictionary<SupplyPoint, HexTile>());
            foreach (SupplyPoint h in all.connectedHubs) {
                if (h == null || h.producer || h.myUnit == null) continue;
                SupplyNetwork.Result w = SupplyNetwork.SolveWithout(map.player, h);
                float d = 0f;
                foreach (Unit u in map.ownUnits) {
                    if (u == null || u.tile == null || u.Firepower <= 0 || u.Hub != null) continue;
                    if (all.DepthAt(u.tile) <= 0 || w.DepthAt(u.tile) > 0) continue;   // not supplied, or supplied without it
                    if (Threatened(u, map)) d += 3f;
                    else if (onFront.Contains(u)) d += 1f;
                }
                Task ct;
                if (l.chainOf.TryGetValue(h, out ct) && !ct.ordinary && engaged.Contains(ct)) d += 1f;
                l.duty[h] = d;
                if (d > 0f) l.dutied.Add(h);
            }
            // Those a dutied one hangs from have a duty too (cut them and it is cut).
            foreach (SupplyPoint h in new List<SupplyPoint>(l.duty.Keys)) {
                if (l.dutied.Contains(h)) continue;
                SupplyNetwork.Result w = SupplyNetwork.SolveWithout(map.player, h);
                foreach (SupplyPoint x in l.dutied) if (x != h && !w.connectedHubs.Contains(x)) { l.dutied.Add(h); break; }
            }

            // Buying pressure: a gap with no spare supply unit going to it.
            foreach (Task t in l.tasks) t.short_ = t.gap && t.tactical.Count == 0;

            // Rides for the fronts' own that are far from their front: the nearest free truck that can
            // take it, one supply unit to a truck, the largest front's first, the farthest first.
            List<Unit> trucks = new List<Unit>();
            bool anyAcross = l.tasks.Exists(x => x.acrossWater);
            foreach (Unit u in map.ownUnits) if ((IsCarrier(u) || (anyAcross && IsCarrierFor(u, l.tasks.Find(x => x.acrossWater)))) && u.active && (reservedTrucks == null || !reservedTrucks.Contains(u))) trucks.Add(u);
            trucks.Sort(AIMap.CompareUnits);
            ClaimChainTrucks(l, map, trucks);
            foreach (Task t in l.tasks) {
                // Far: more than two of its moves from where a truck would set it down.
                List<SupplyPoint> far = new List<SupplyPoint>();
                Dictionary<SupplyPoint, HexTile> drops = new Dictionary<SupplyPoint, HexTile>();
                HexTile dropFor = null;
                foreach (SupplyPoint h in t.tactical) {
                    HexTile from = h.myUnit.trasnporter != null ? h.myUnit.trasnporter.tile : h.myUnit.tile;
                    HexTile drop = DropNear(t, h.myUnit, map);
                    if (drop != null && map.Travel(h.myUnit, from, drop) > 2 * Mathf.Max(1, h.myUnit.moveRange)) { far.Add(h); drops[h] = drop; }
                    dropFor = drop;
                }
                far.Sort((a, b) => { int c = NearestOf(t, b.myUnit, map).CompareTo(NearestOf(t, a.myUnit, map)); return c != 0 ? c : AIMap.CompareUnits(a.myUnit, b.myUnit); });
                foreach (SupplyPoint h in far) {
                    Unit u = h.myUnit;
                    if (u.trasnporter != null && IsCarrierFor(u.trasnporter, t)) { trucks.Remove(u.trasnporter); l.rides[h] = new Ride { truck = u.trasnporter, to = drops[h], task = t }; continue; }
                    int walk = Mathf.CeilToInt(map.Travel(u, u.tile, drops[h]) / (float)Mathf.Max(1, u.moveRange));
                    Unit pick = null; int pd = int.MaxValue;
                    foreach (Unit tr in trucks) {
                        if (tr.transported.Count > 0 || !Transporting.CanCarry(tr, u) || !IsCarrierFor(tr, t)) continue;
                        // To beside it (its own tile is taken by it: the truck that had arrived beside it
                        // read as unable to reach it, lost its claim, and drove off).
                        int d = 99;
                        if (Transporting.CanBoardFrom(tr, u)) d = 0;
                        else foreach (HexTile n in u.tile.neighbors) if (n != null && (n.occupier == null || n.occupier == tr) && tr.CanEnter(n)) d = Mathf.Min(d, map.Travel(tr, tr.tile, n));
                        if (d >= 99) continue;
                        // Only if fetching it and driving it there beats walking.
                        int byTruck = Mathf.CeilToInt(d / (float)Mathf.Max(1, tr.moveRange)) + Mathf.CeilToInt(map.Travel(tr, u.tile, drops[h]) / (float)Mathf.Max(1, tr.moveRange));
                        if (byTruck >= walk) continue;
                        if (d < pd || (d == pd && pick != null && AIMap.CompareUnits(tr, pick) < 0)) { pd = d; pick = tr; }
                    }
                    if (pick == null) continue;
                    trucks.Remove(pick);
                    l.rides[h] = new Ride { truck = pick, to = drops[h], task = t };
                }
            }
            // Free: empty and claimed by no one (a loaded truck, or one claimed for a link, is not).
            l.freeTrucks = 0; foreach (Unit tr in trucks) if (tr.transported.Count == 0 && IsCarrier(tr)) l.freeTrucks++;
            l.freeShips = 0; foreach (Unit tr in trucks) if (tr.transported.Count == 0 && LocomotionRules.IsNaval(tr.locomotion)) l.freeShips++;
            RideAlong(l, map, reservedTrucks);
            return l;
        }

        /// <summary>
        /// The chain links' trucks (<see cref="chainTrucks"/>): a link aboard keeps its truck; a link on foot gets
        /// one only when it has work to do — a fighting unit supplied only through it, a duty, or its front with
        /// units out of supply (Task.unsupplied, Task.gap); while everyone is supplied without it, it needs no truck, and the truck is free for
        /// other work. Of those, a truck that was coming for a link last turn keeps coming; then each gets the free
        /// truck nearest it (by the truck's travel to a tile beside it), the nearest pairs first. Claimed trucks
        /// leave <paramref name="trucks"/>.
        /// </summary>
        static void ClaimChainTrucks(AILogistics l, AIMap map, List<Unit> trucks) {
            List<SupplyPoint> onFoot = new List<SupplyPoint>();
            foreach (KeyValuePair<SupplyPoint, Task> kv in l.chainOf) {
                SupplyPoint h = kv.Key;
                if (h == null || h.producer || h.myUnit == null || h.myUnit.tile == null) continue;
                Unit carrier = h.myUnit.trasnporter;
                if (carrier != null) {
                    if (IsCarrierFor(carrier, kv.Value)) { l.chainTrucks[h] = carrier; trucks.Remove(carrier); }
                    continue;
                }
                if (l.dutied.Contains(h) || kv.Value.gap || kv.Value.unsupplied > 0f || SuppliesSomeone(h, map)) onFoot.Add(h);
            }
            onFoot.Sort((a, b) => AIMap.CompareUnits(a.myUnit, b.myUnit));
            Dictionary<SupplyPoint, Unit> was = PreviousChainTrucks;
            if (was != null)
                foreach (SupplyPoint h in new List<SupplyPoint>(onFoot)) {
                    Unit tr;
                    if (!was.TryGetValue(h, out tr) || tr == null || !trucks.Contains(tr) || tr.transported.Count > 0 || !Transporting.CanCarry(tr, h.myUnit) || !IsCarrierFor(tr, l.chainOf[h])) continue;
                    l.chainTrucks[h] = tr; trucks.Remove(tr); onFoot.Remove(h);
                }
            while (onFoot.Count > 0) {
                SupplyPoint bestH = null; Unit bestT = null; int bestD = int.MaxValue;
                foreach (SupplyPoint h in onFoot)
                    foreach (Unit tr in trucks) {
                        if (tr.transported.Count > 0 || !Transporting.CanCarry(tr, h.myUnit) || !IsCarrierFor(tr, l.chainOf[h])) continue;
                        int d = TruckTo(tr, h.myUnit, map);
                        if (d >= int.MaxValue) continue;
                        if (d < bestD || (d == bestD && (AIMap.CompareUnits(h.myUnit, bestH.myUnit) < 0 || (h == bestH && AIMap.CompareUnits(tr, bestT) < 0)))) { bestD = d; bestH = h; bestT = tr; }
                    }
                if (bestH == null) break;
                l.chainTrucks[bestH] = bestT; trucks.Remove(bestT); onFoot.Remove(bestH);
            }
        }

        /// <summary>Where a ship and its ride-along supply unit meet: the ship off the shore, the supply unit on it.</summary>
        public struct Meet { public HexTile water, shore; }

        /// <summary>The land a laden ship is crossing to (AIPlayer: the ground of its riders), to match it with a front.</summary>
        public static System.Func<Unit, HexTile> LandingOf;

        /// <summary>A side's ride-along pairs kept from turn to turn: on foot, the ship and where they meet; aboard,
        /// whether its troops have got in yet (once they have and are put down, it is the shore's link).</summary>
        sealed class AlongState {
            public readonly Dictionary<Unit, KeyValuePair<Unit, Meet>> onFoot = new Dictionary<Unit, KeyValuePair<Unit, Meet>>();
            /// <summary>Aboard: turns it has waited for troops (Crossing once they are aboard).</summary>
            public readonly Dictionary<Unit, int> aboard = new Dictionary<Unit, int>();
        }
        const int Crossing = -1;
        /// <summary>Turns a ship with its ride-along supply aboard waits for troops before the supply is free for other work.</summary>
        const int WaitForTroops = 3;
        static readonly Dictionary<Player, AlongState> alongState = new Dictionary<Player, AlongState>();
        static AlongState StateOf(Player p) {
            AlongState st;
            lock (alongState) if (!alongState.TryGetValue(p, out st)) alongState[p] = st = new AlongState();
            return st;
        }

        /// <summary>A supply unit gets into its ride-along ship (AIPlayer, when it orders it): the ship waits for troops with it.</summary>
        public static void NoteAboard(Player p, Unit supply) { StateOf(p).aboard[supply] = 0; }

        /// <summary>A supply unit on foot and its ship meet elsewhere from now on (the way to the old shore was blocked).</summary>
        public void MoveMeet(SupplyPoint h, Meet m) {
            alongMeet[h] = m;
            Unit sh;
            if (h.myUnit != null && alongs.TryGetValue(h, out sh)) StateOf(sh.owner).onFoot[h.myUnit] = new KeyValuePair<Unit, Meet>(sh, m);
        }

        /// <summary>A supply unit that rides along: aboard, waiting for its troops or crossing with them, not yet put down with them.</summary>
        public static bool RidesAlong(Player p, Unit supply) { return p != null && supply != null && StateOf(p).aboard.ContainsKey(supply); }

        /// <summary>
        /// Where <paramref name="ship"/> and the supply unit <paramref name="u"/> meet, and in how many turns: off the shore
        /// the ship lies at now if the supply unit can walk to a tile beside it (a laden ship stays at the shore its troops got
        /// in from), else where both get soonest (AIMap.Meeting).
        /// </summary>
        public static bool Rendezvous(Unit ship, Unit u, AIMap map, out Meet m, out int turns) { return Rendezvous(ship, u, map, out m, out turns, null); }

        /// <param name="claimed">Shores and waters other pairs meet at this turn: not shared.</param>
        public static bool Rendezvous(Unit ship, Unit u, AIMap map, out Meet m, out int turns, HashSet<HexTile> claimed) {
            m = default(Meet); turns = int.MaxValue;
            if (ship == null || u == null || ship.tile == null || u.tile == null) return false;
            int mv = Mathf.Max(1, u.moveRange);
            Dictionary<HexTile, int> walk = map.LandSteps(u.tile);
            if (ship.tile.terrain != null && ship.tile.terrain.elevation < 0) {
                HexTile best = null; int bs = int.MaxValue;
                foreach (HexTile n in ship.tile.neighbors) {
                    int steps;
                    if (n == null || n.terrain == null || n.terrain.elevation < 0 || !u.CanEnter(n) || (n.occupier != null && n.occupier != u) || !walk.TryGetValue(n, out steps)) continue;
                    if (claimed != null && claimed.Contains(n)) continue;
                    if (steps < bs || (steps == bs && CombatMath.Precedes(n, best))) { bs = steps; best = n; }
                }
                if (best != null && (claimed == null || !claimed.Contains(ship.tile))) { m = new Meet { water = ship.tile, shore = best }; turns = (bs + mv - 1) / mv; }
            }
            HexTile w, l;
            if (map.Meeting(ship, u, out w, out l, claimed)) {
                int steps; walk.TryGetValue(l, out steps);
                int sail = w == ship.tile ? 0 : map.ReachHorizon(ship).Get(w).turns;
                int when = Mathf.Max(sail, (steps + mv - 1) / mv);
                // (Staying put wins a tie: the troops that got in there, or are walking there, are not left behind.)
                if (when < turns) { m = new Meet { water = w, shore = l }; turns = when; }
            }
            return m.water != null;
        }

        static bool StillMeets(Meet m, Unit ship, Unit u, AIMap map) {
            if (m.water == null || m.shore == null) return false;
            if (m.water != ship.tile && (m.water.occupier != null || !AIPath.CanFinishTurnOn(ship, m.water))) return false;
            if (m.shore.occupier != null && m.shore.occupier != u) return false;
            return map.LandSteps(u.tile).ContainsKey(m.shore);
        }

        /// <summary>
        /// Troop ships bound for land without our supply (Task.bare) carry a supply unit along: a rule of landing. Each
        /// transport ship with room and no supply aboard is paired with one of that front's own supply units on our side:
        /// a laden one (troops aboard for that land) with one it can meet within three turns, an empty one with the nearest
        /// (it sails to fetch it, then fetches troops with it aboard). Both go to where they meet (Rendezvous, kept from turn
        /// to turn while it holds); the laden ship does not cross before the supply unit is in. A supply unit that got in
        /// stays paired until its troops are put down: then it is that shore's link (a cut-off supply unit supplies nothing:
        /// aboard the ship off the shore, linked, it supplies the beach). Not a second wave: a front our supply reaches.
        /// </summary>
        static void RideAlong(AILogistics l, AIMap map, ICollection<Unit> reserved) {
            AlongState st = StateOf(map.player);
            HashSet<Unit> taken = new HashSet<Unit>();
            HashSet<HexTile> claimed = new HashSet<HexTile>();
            Dictionary<SupplyPoint, Task> taskOf = new Dictionary<SupplyPoint, Task>();
            foreach (Task t in l.tasks) foreach (SupplyPoint h in t.tactical) taskOf[h] = t;
            // Aboard: paired with its ship until its troops have got in and been put down.
            // (Waiting longer than WaitForTroops with no troops: the supply unit is free for the chain again.)
            foreach (Unit u in new List<Unit>(st.aboard.Keys)) {
                Unit sh = u != null ? u.trasnporter : null;
                if (sh == null || u.Hub == null || u.tile == null) { st.aboard.Remove(u); continue; }
                if (AIAssault.Riders(sh).Count > 0) st.aboard[u] = Crossing;
                else if (st.aboard[u] == Crossing || st.aboard[u] >= WaitForTroops) { st.aboard.Remove(u); continue; }
                else st.aboard[u]++;
                l.alongs[u.Hub] = sh; taken.Add(sh); l.rides.Remove(u.Hub);
            }
            // On foot: last turn's pairs while they still hold (re-paired each turn, ship and supply chased each other).
            Dictionary<Unit, KeyValuePair<Unit, Meet>> was = new Dictionary<Unit, KeyValuePair<Unit, Meet>>(st.onFoot);
            st.onFoot.Clear();
            foreach (KeyValuePair<Unit, KeyValuePair<Unit, Meet>> kv in was) {
                Unit u = kv.Key, sh = kv.Value.Key;
                SupplyPoint h = u != null ? u.Hub : null;
                Task t;
                if (h == null || u.tile == null || u.trasnporter != null || l.alongs.ContainsKey(h) || !taskOf.TryGetValue(h, out t) || !t.bare) continue;
                if (!Pairable(sh, u, map, taken) || !map.AcrossWater(u.tile, t.front.target) || !BoundFor(sh, t, map)) continue;
                Meet m = kv.Value.Value; int turns = 0;
                if ((!StillMeets(m, sh, u, map) || claimed.Contains(m.shore) || claimed.Contains(m.water)) && !Rendezvous(sh, u, map, out m, out turns, claimed)) continue;
                if (AIAssault.Riders(sh).Count > 0 && turns > 3) continue;
                Pair(l, st, h, sh, m, taken, claimed);
            }
            // New pairs: laden ships first (troops waiting to cross), each with the supply unit it meets soonest.
            List<Unit> ships = new List<Unit>();
            foreach (Unit sh in map.ownUnits) if (sh != null && sh.tile != null && !taken.Contains(sh) && AIAssault.SeaLiftShip(sh, map) && sh.Firepower <= 1) ships.Add(sh);
            ships.Sort((x, y) => { int c = AIAssault.Riders(y).Count.CompareTo(AIAssault.Riders(x).Count); return c != 0 ? c : AIMap.CompareUnits(x, y); });
            foreach (Unit sh in ships) {
                bool laden = AIAssault.Riders(sh).Count > 0;
                SupplyPoint pick = null; Meet pm = default(Meet); int pt = int.MaxValue;
                foreach (Task t in l.tasks) {
                    if (!t.bare || t.front == null || !BoundFor(sh, t, map)) continue;
                    foreach (SupplyPoint h in t.tactical) {
                        Unit u = h.myUnit;
                        if (u == null || u.tile == null || u.trasnporter != null || l.alongs.ContainsKey(h) || !Pairable(sh, u, map, taken)) continue;
                        if (!map.AcrossWater(u.tile, t.front.target)) continue;
                        Meet m; int turns;
                        if (!Rendezvous(sh, u, map, out m, out turns, claimed)) continue;
                        if (laden && turns > 3) continue;
                        if (turns < pt || (turns == pt && AIMap.CompareUnits(u, pick.myUnit) < 0)) { pt = turns; pick = h; pm = m; }
                    }
                }
                if (pick != null) Pair(l, st, pick, sh, pm, taken, claimed);
            }
        }

        static bool Pairable(Unit sh, Unit u, AIMap map, HashSet<Unit> taken) {
            if (sh == null || sh.tile == null || taken.Contains(sh) || !AIAssault.SeaLiftShip(sh, map) || !Transporting.CanCarry(sh, u)) return false;
            return !sh.transported.Exists(c => c != null && c.Hub != null && !c.Hub.producer);
        }

        /// <summary>An empty ship goes for any front; a laden one only for the land its troops cross to.</summary>
        static bool BoundFor(Unit sh, Task t, AIMap map) {
            if (AIAssault.Riders(sh).Count == 0 || LandingOf == null) return true;
            HexTile landing = LandingOf(sh);
            return landing == null || t.front == null || t.front.target == null || !map.AcrossWater(landing, t.front.target);
        }

        static void Pair(AILogistics l, AlongState st, SupplyPoint h, Unit sh, Meet m, HashSet<Unit> taken, HashSet<HexTile> claimed) {
            l.alongs[h] = sh; l.alongMeet[h] = m; taken.Add(sh); l.rides.Remove(h);
            claimed.Add(m.water); claimed.Add(m.shore);
            st.onFoot[h.myUnit] = new KeyValuePair<Unit, Meet>(sh, m);
        }

        /// <summary>A fighting unit of ours is supplied now only through <paramref name="h"/>.</summary>
        static bool SuppliesSomeone(SupplyPoint h, AIMap map) {
            SupplyNetwork.Result all = SupplyNetwork.SolveAll(map.player, new Dictionary<SupplyPoint, HexTile>());
            if (!all.connectedHubs.Contains(h)) return false;
            SupplyNetwork.Result w = SupplyNetwork.SolveWithout(map.player, h);
            foreach (Unit u in map.ownUnits)
                if (u != null && u.tile != null && u.Firepower > 0 && u.Hub == null && all.DepthAt(u.tile) > 0 && w.DepthAt(u.tile) <= 0) return true;
            return false;
        }

        /// <summary>The truck's travel to a free tile beside <paramref name="u"/> (0: it can board from where it stands); int.MaxValue: none.</summary>
        static int TruckTo(Unit tr, Unit u, AIMap map) {
            if (Transporting.CanBoardFrom(tr, u)) return 0;
            int d = int.MaxValue;
            foreach (HexTile n in u.tile.neighbors) {
                if (n == null || (n.occupier != null && n.occupier != tr) || !tr.CanEnter(n)) continue;
                int t = map.Travel(tr, tr.tile, n);
                if (t < d) d = t;
            }
            return d;
        }

        /// <summary>More than two of its moves from the nearest of the front's units.</summary>
        /// <summary>Front line: in contact next turn, or where an enemy we remember under the fog could strike tonight; or capturing a building.</summary>
        public static bool Threatened(Unit u, AIMap map) {
            if (u == null || u.tile == null) return false;
            // Capturing a building (standing on one not ours): kept in supply as if in contact.
            if (Building.CanCapture(u) && u.tile.building != null && Player.Hostile(u.tile.building.owner, map.player)) return true;
            if (map.TurnsToContact(u) <= 1) return true;
            return map.sigint != null && map.sigint.Loss(u, u.tile, false) > 0f;
        }

        public static bool Far(Task t, Unit u, AIMap map) { return NearestOf(t, u, map) > 2 * Mathf.Max(1, u.moveRange); }

        /// <summary>
        /// Where a front's spare supply unit goes (on a truck, or walking). The front's chain short: to
        /// the back of the chain — the tile at the edge of the supply our HQ and buildings give out (no
        /// supply units), nearest the front's goal — where the next turn's chain takes it as its rear link
        /// and every link ahead of it moves up: backfilling the nearest, rather than carrying the new one
        /// all the way to the front. Otherwise the tile nearest the front's leading unit (the one nearest
        /// its goal) not ahead of it. Either way, one the enemy we know of cannot hit tonight.
        /// </summary>
        public static HexTile DropNear(Task t, Unit truck, AIMap map) {
            // Across water: a supply unit still on our side waits at the naval yard the front embarks from.
            HexTile standsOn = truck != null ? (truck.trasnporter != null ? truck.trasnporter.tile : truck.tile) : null;
            if (t.acrossWater && t.yard != null && standsOn != null && standsOn.terrain != null && standsOn.terrain.elevation >= 0 && !map.SupplyAcrossWater(standsOn)) {
                HexTile atYard = null; int yd = int.MaxValue;
                foreach (HexTile x in t.yard.tile.neighbors) {
                    if (x == null || !truck.CanEnter(x) || !AIPath.CanFinishTurnOn(truck, x) || (x.occupier != null && x.occupier != truck)) continue;
                    int d = map.Travel(truck, truck.tile, x);
                    if (d < yd || (d == yd && CombatMath.Precedes(x, atYard))) { yd = d; atYard = x; }
                }
                return atYard ?? t.yard.tile;
            }
            Dictionary<HexTile, int> toGoal = map.LandSteps(t.goal);
            System.Func<HexTile, int> steps = x => { int v; return x != null && toGoal.TryGetValue(x, out v) ? v : int.MaxValue; };
            if (t.gap) {
                // The back (the fixed network's edge) and the head (the whole network's edge, the chain
                // included), each the tile nearest the goal; the one nearer the supply unit itself.
                SupplyNetwork.Result fixedNet = SupplyNetwork.SolvePlanned(map.player, new Dictionary<SupplyPoint, HexTile>());
                HexTile back = Edge(toGoal, x => fixedNet.DepthAt(x) > 0, truck, map);
                HexTile head = Edge(toGoal, x => map.SupplyDepth(x) > 0, truck, map);
                Unit who = truck;
                HexTile from = who.trasnporter != null ? who.trasnporter.tile : who.tile;
                if (back != null && head != null) return map.Travel(who, from, head) < map.Travel(who, from, back) ? head : back;
                if (back != null || head != null) return back ?? head;
            }
            int front = int.MaxValue; HexTile lead = null;
            foreach (Unit v in t.front.units) if (v != null && v.tile != null && v.Firepower > 0 && v.Hub == null) { int s = steps(v.tile); if (s < front) { front = s; lead = v.tile; } }
            if (lead == null) return t.goal;
            Dictionary<HexTile, int> toLead = map.LandSteps(lead);
            HexTile best = null; int bd = int.MaxValue;
            foreach (KeyValuePair<HexTile, int> kv in toLead) {
                HexTile x = kv.Key;
                if (kv.Value > 6 || steps(x) < front || !truck.CanEnter(x) || !AIPath.CanFinishTurnOn(truck, x)) continue;
                if (x.occupier != null && x.occupier != truck) continue;
                if (map.KnownLoss(truck, x) > 0f) continue;
                if (kv.Value < bd || (kv.Value == bd && CombatMath.Precedes(x, best))) { bd = kv.Value; best = x; }
            }
            return best ?? lead;
        }

        /// <summary>Of the tiles where <paramref name="ours"/> holds, the one nearest the goal that <paramref name="u"/> may end on, empty and safe from the enemy we know of.</summary>
        static HexTile Edge(Dictionary<HexTile, int> toGoal, System.Func<HexTile, bool> ours, Unit u, AIMap map) {
            HexTile best = null; int bs = int.MaxValue;
            foreach (KeyValuePair<HexTile, int> kv in toGoal) {
                HexTile x = kv.Key;
                if (!ours(x) || !u.CanEnter(x) || !AIPath.CanFinishTurnOn(u, x)) continue;
                if (x.occupier != null && x.occupier != u && !(u.trasnporter != null && x.occupier == u.trasnporter)) continue;
                if (map.KnownLoss(u, x) > 0f) continue;
                if (kv.Value < bs || (kv.Value == bs && CombatMath.Precedes(x, best))) { bs = kv.Value; best = x; }
            }
            return best;
        }

        /// <summary>
        /// The chain toward <paramref name="t"/>'s goal of <paramref name="hubs"/>, those in
        /// <paramref name="moved"/> where they now stand; it keeps connected only <paramref name="connect"/>
        /// (its link nodes); its links ride trucks where that reaches further.
        /// </summary>
        public static AISupplyChain.Plan Chain(AIMap map, Task t, ICollection<SupplyPoint> hubs, ICollection<Unit> moved, ICollection<Unit> reservedTrucks, HashSet<SupplyPoint> connect) {
            HashSet<Unit> was = AISupplyChain.ReservedTrucks;
            HashSet<SupplyPoint> wasConnect = AISupplyChain.ConnectOnly;
            bool wasNoLeaps = AISupplyChain.NoLeaps;
            AISupplyChain.ReservedTrucks = reservedTrucks != null ? new HashSet<Unit>(reservedTrucks) : null;
            HashSet<SupplyPoint> wasProtect = AISupplyChain.ProtectOnly;
            HashSet<Unit> wasUnits = AISupplyChain.ProtectUnits;
            if (Protect != null) AISupplyChain.ProtectOnly = Protect;
            if (ProtectUnitsNow != null) AISupplyChain.ProtectUnits = ProtectUnitsNow;
            AISupplyChain.ConnectOnly = connect;
            AISupplyChain.NoLeaps = false;   // its links ride trucks at the farthest range they stay linked from
            try { return AISupplyChain.Make(map, moved, t.goal, hubs, t.front.units); }
            finally { AISupplyChain.ReservedTrucks = was; AISupplyChain.ConnectOnly = wasConnect; AISupplyChain.NoLeaps = wasNoLeaps; AISupplyChain.ProtectOnly = wasProtect; AISupplyChain.ProtectUnits = wasUnits; }
        }

        /// <summary>Travel from <paramref name="u"/> to the nearest of the front's units (and the tile it is nearest).</summary>
        public static int NearestOf(Task t, Unit u, AIMap map) { HexTile at; return NearestOf(t, u, map, out at); }

        public static int NearestOf(Task t, Unit u, AIMap map, out HexTile at) {
            at = null; int bd = int.MaxValue;
            HexTile from = u.trasnporter != null ? u.trasnporter.tile : u.tile;
            foreach (Unit v in t.front.units) {
                if (v == null || v.tile == null || v.Firepower <= 0 || v.Hub != null) continue;
                int d = map.Travel(u, from, v.tile);
                if (d < bd || (d == bd && at != null && CombatMath.Precedes(v.tile, at))) { bd = d; at = v.tile; }
            }
            return bd;
        }

        public override string ToString() {
            List<string> s = new List<string>();
            foreach (Task t in tasks) {
                int rode = 0; foreach (Ride r in rides.Values) if (r.task == t) rode++;
                s.Add(t.front.Id + " (" + t.size + " units, to (" + t.goal.x + "," + t.goal.y + ")" + (t.fob != null ? " joining its " + t.fob.name.Replace("(Clone)", "") : "") + "): chain " + t.chain.Count + ", its own " + t.tactical.Count + (rode > 0 ? " (" + rode + " on trucks)" : "") + (t.gap ? ", chain short" : "") + (t.short_ ? ", nothing spare" : "") + (t.acrossWater ? ", across water" + (t.bare ? " (no supply there)" : "") + (t.yard != null ? " from the yard (" + t.yard.tile.x + "," + t.yard.tile.y + ")" : " (no yard)") : ""));
            }
            List<string> rs = new List<string>();
            foreach (KeyValuePair<SupplyPoint, Ride> kv in rides) rs.Add("(" + kv.Key.myUnit.tile.x + "," + kv.Key.myUnit.tile.y + ") on the truck at (" + kv.Value.truck.tile.x + "," + kv.Value.truck.tile.y + ") to (" + kv.Value.to.x + "," + kv.Value.to.y + ")");
            foreach (KeyValuePair<SupplyPoint, Unit> kv in alongs) rs.Add("(" + kv.Key.myUnit.tile.x + "," + kv.Key.myUnit.tile.y + ") rides along in the troop ship at (" + kv.Value.tile.x + "," + kv.Value.tile.y + ")");
            return "logistics: " + (s.Count > 0 ? string.Join("; ", s.ToArray()) : "no fronts") + "; free trucks " + freeTrucks + (freeShips > 0 ? ", ships " + freeShips : "") + "; supply units with a duty " + dutied.Count + " of " + duty.Count + (rs.Count > 0 ? "; rides " + string.Join(", ", rs.ToArray()) : "");
        }
    }
}
