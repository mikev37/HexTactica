using System;
using System.Collections.Generic;
using UnityEngine;

namespace HexTactica.AI {

    /// <summary>A complete plan for getting one unit somewhere, on foot or by transport.</summary>
    public class TransportPlan {
        public Unit cargo;
        public Unit transport;          // null if walking
        public HexTile destination;     // where the cargo ultimately wants to stand
        public HexTile rendezvous;      // transport's tile at the moment of boarding
        public HexTile dropoff;         // transport's tile at the moment of unloading
        public int eta;                 // turns until the cargo is standing on destination
        public int walkEta;             // turns on foot, for comparison
        public float value;             // destination value, before the time penalty
        public float score;             // value after the time penalty
        /// <summary>A supply leap (AIPlayer.SupplyLeap): the cargo, a supply unit, stays aboard at the drop-off — aboard, it is linked while its transport could reach supplied ground in one move.</summary>
        public bool stayAboard;
        /// <summary>A supply unit's plan (AISupplyPlanner.PlanHub): what the destination is worth over standing where it is — what a
        /// ride is worth to the supply, for its transport to weigh against riders (AIFixes.Replan).</summary>
        public float gain;
        public bool usesTransport { get { return transport != null; } }

        public override string ToString() {
            return usesTransport
                ? string.Format("ride to {0} via {1} (T+{2}, walk was T+{3})",
                                Name(destination), Name(rendezvous), eta, walkEta)
                : string.Format("walk to {0} (T+{1})", Name(destination), eta);
        }
        static string Name(HexTile t) { return t == null ? "-" : "(" + t.x + "," + t.y + "," + t.z + ")"; }
    }

    /// <summary>
    /// Joint planning over (rendezvous, route, dropoff) for a cargo unit and the
    /// transports available to carry it.
    ///
    /// The naive formulation is a triple loop — for every destination, for every load
    /// tile, for every unload tile — which is O(n^3) and hopeless. The decomposition
    /// used here is:
    ///
    ///   1. Multi-turn field for the cargo walking.                        (one search)
    ///   2. Multi-turn field for the transport driving empty.              (one search)
    ///   3. For each tile r, boarding happens on the first turn both parties can act
    ///      from position: loadTurn(r) = max(ready(cargo beside r), ready(transport on r)),
    ///      where ready(eta) is the turn a unit can first act from a tile — the same turn
    ///      if it started there, otherwise the turn after it arrives. The cargo acts
    ///      before the transport in the turn order, so the transport drives off with it
    ///      in that same turn.
    ///   4. Seed a *multi-source* search with every r at cost loadTurn(r), using the
    ///      transport's movement rules. Because Dijkstra from many sources yields the
    ///      minimum over sources, this collapses the entire rendezvous loop into one
    ///      search rather than one search per candidate.                   (one search)
    ///   5. The transport unloads on the first turn it can act from a neighbour n of the
    ///      destination: rideEta(x) = min over neighbours n of ready(rideField(n)).
    ///   6. Compare walkEta(x) against rideEta(x) per destination and take the better,
    ///      then score value(x) - turnPenalty * eta(x).
    ///
    /// Three searches total, and the answer is jointly optimal in arrival time rather
    /// than being a greedy "walk to the truck, then drive" heuristic. The winning
    /// rendezvous is recovered by walking the ride field's parent chain back to its
    /// seed, which is why MoveField keeps parents for multi-source searches.
    ///
    /// The same machinery serves a supply hub looking for the best place to project
    /// supply from and an infantry unit looking for an assault landing — the caller
    /// supplies the destination value function, so the planner never needs to know
    /// which it is doing.
    /// </summary>
    public static class AITransportPlanner {

        /// <summary>The supply chain's links this turn (AIPlayer, from AILogistics.chainOf); null: none.</summary>
        [ThreadStatic] public static HashSet<SupplyPoint> ChainLinks;

        /// <summary>
        /// A link of the supply chain aboard a transport, the first supply unit aboard it, stays aboard: aboard,
        /// its supply reaches as far as its transport can move, set down only as far as it can walk, and for the
        /// chain that reach is what matters most. Other supply units may be set down when that is worth more
        /// (the transport's other uses: taxiing units, bringing assault infantry up).
        /// </summary>
        public static bool KeepsAboard(Unit cargo) {
            if (cargo == null || cargo.Hub == null || cargo.Hub.producer || cargo.trasnporter == null || cargo.trasnporter.tile == null) return false;
            if (ChainLinks == null || !ChainLinks.Contains(cargo.Hub)) return false;
            foreach (Unit c in cargo.trasnporter.transported) {
                if (c == cargo) return true;
                if (c != null && c.Hub != null && !c.Hub.producer) return false;   // another supply unit is the first
            }
            return true;
        }

        /// <summary>
        /// First turn a unit can act from a tile, given when it gets there. Arriving during
        /// turn k (by moving) means acting from it on k+1; starting the turn there means now.
        /// Timing must mirror execution exactly or ride-versus-walk comparisons are off by one.
        /// </summary>
        static int Ready(Eta e) {
            if (e.IsUnreachable) return int.MaxValue;
            return e.used == 0 ? e.turns : e.turns + 1;
        }

        /// <summary>
        /// Best plan to move <paramref name="cargo"/> somewhere valuable.
        /// <paramref name="valueOf"/> scores a candidate destination tile.
        /// </summary>
        public static TransportPlan Plan(Unit cargo,
                                         AIMap map,
                                         AIProfile profile,
                                         Func<HexTile, float> valueOf,
                                         IEnumerable<HexTile> candidates) {
            return Plan(cargo, map, profile, valueOf, candidates, null);
        }

        /// <param name="reserved">Transports already promised to another cargo this turn.
        /// Two hubs planning around the same one-slot helicopter would otherwise both wait
        /// at their rendezvous for a ride that can only take one of them.</param>
        public static TransportPlan Plan(Unit cargo,
                                         AIMap map,
                                         AIProfile profile,
                                         Func<HexTile, float> valueOf,
                                         IEnumerable<HexTile> candidates,
                                         HashSet<Unit> reserved) {

            if (cargo == null || cargo.tile == null) return null;

            int horizon = profile.planningHorizon;

            // ---- 1. On foot.
            // (The board's cached horizon fields: the same searches, done once per board.)
            MoveField walk = cargo.trasnporter != null
                ? null                                    // already aboard: no walking option
                : horizon == map.profile.planningHorizon ? map.ReachHorizon(cargo) : AIPath.MultiTurn(cargo, horizon);

            // ---- 2/3/4. By transport.
            List<Unit> transports = CandidateTransports(cargo, map);
            if (reserved != null && cargo.trasnporter == null) transports.RemoveAll(t => reserved.Contains(t));
            RideSolution bestRide = null;

            for (int i = 0; i < transports.Count; i++) {
                RideSolution ride = BuildRide(cargo, transports[i], walk, horizon, profile, map);
                if (ride != null) { ride.freshUnload = true; ride.walkAfterDrop = true; }
                if (ride == null) continue;
                if (bestRide == null || ride.IsBetterThan(bestRide)) bestRide = ride;
            }

            // ---- 5/6. Score every candidate destination under both options.
            TransportPlan best = null;

            foreach (HexTile dest in candidates) {
                if (dest == null) continue;
                if (!AIPath.CanFinishTurnOn(cargo, dest)) continue;

                // Negative values are not skipped. Staying put has a value too, and when every
                // option is bad the right move is the least bad one: a hub bleeding at -694
                // per turn one tile outside the network should step back to -229, not sit
                // there because both numbers are below zero. Skipping them returned no plan
                // and the hub bled to death in place.
                float value = valueOf(dest);

                int walkEta = walk != null && walk.Reachable(dest)
                            ? walk.Get(dest).turns
                            : int.MaxValue;

                int rideEta = int.MaxValue;
                HexTile dropoff = null;
                if (bestRide != null) {
                    rideEta = bestRide.EtaTo(dest, out dropoff);
                }

                bool ride = rideEta < int.MaxValue
                         && (walkEta == int.MaxValue
                             || rideEta + (cargo.Hub != null ? 0 : profile.transportWorthwhileSaving) <= walkEta)
                         // In combat (a fighting unit within a turn of the enemy) it fights on foot.
                         && !(cargo.trasnporter == null && cargo.Hub == null && cargo.Firepower > 0 && map.TurnsToContact(cargo) <= 1);

                int eta = ride ? rideEta : walkEta;
                if (eta == int.MaxValue) continue;

                float score = value - profile.turnPenalty * eta * Mathf.Abs(value);

                if (best == null || score > best.score) {
                    best = new TransportPlan {
                        cargo = cargo,
                        destination = dest,
                        value = value,
                        score = score,
                        eta = eta,
                        walkEta = walkEta == int.MaxValue ? -1 : walkEta
                    };
                    if (ride) {
                        best.transport = bestRide.transport;
                        best.dropoff = dropoff;
                        best.rendezvous = bestRide.RendezvousFor(dropoff);
                    }
                }
            }

            return best;
        }

        static List<Unit> CandidateTransports(Unit cargo, AIMap map) {
            List<Unit> result = new List<Unit>();
            if (cargo.trasnporter != null) {
                result.Add(cargo.trasnporter);       // already aboard: that is the only ride
                return result;
            }
            List<Unit> available = Transporting.AvailableFor(cargo.owner, cargo);
            AIMap.SortStable(available);
            return available;
        }

        // ------------------------------------------------------------------ ride

        class RideSolution {
            public Unit transport;
            public Unit cargoUnit;
            public MoveField rideField;                      // multi-source: min arrival over all rendezvous
            public Dictionary<HexTile, HexTile> seedOf;      // ride tile -> rendezvous that reached it
            public Dictionary<HexTile, int> loadTurnOf;      // rendezvous -> turn the cargo is aboard there
            public bool freshAboard;                         // aboard already, and has not acted this turn
            public bool freshUnload = true;                  
            public bool walkAfterDrop = true;                
            public int bestLoadTurn = int.MaxValue;

            /// <summary>
            /// Turns until the cargo is standing on <paramref name="dest"/>, having been
            /// dropped off by this transport. Disembarking costs one turn and lands the
            /// cargo on a neighbour of the transport's tile.
            /// </summary>
            public int EtaTo(HexTile dest, out HexTile dropoff) {
                dropoff = null;
                if (dest == null) return int.MaxValue;

                // The transport drives to a tile and puts the cargo down beside it in the same
                // turn (getting off costs nothing). A passenger that boarded on an earlier turn,
                // or is aboard and has not acted yet, still has its whole move when it lands, so
                // it can be dropped anywhere within one disembark step and one move of dest (as
                // the crow flies: its own path is found when it moves). One that boarded this
                // turn has used its turn and must be put down beside dest.
                int reachFresh = walkAfterDrop && cargoUnit != null ? 1 + Mathf.Max(0, cargoUnit.moveRange) : 1;
                int best = int.MaxValue, bestDist = int.MaxValue;
                foreach (HexTile n in rideField.Tiles) {
                    if (n == null || n == dest || !rideField.Reachable(n)) continue;
                    if (n != transport.tile && !AIPath.CanFinishTurnOn(transport, n)) continue;
                    int d = n.Distance(dest);
                    if (d > reachFresh) continue;
                    Eta e = rideField.Get(n);
                    int arrive = freshUnload ? e.turns : Ready(e);   // off: put down the turn after it stops
                    int loadTurn = 0;
                    HexTile seed = RendezvousFor(n);
                    if (seed != null && loadTurnOf != null) loadTurnOf.TryGetValue(seed, out loadTurn);
                    bool fresh = loadTurnOf == null ? freshAboard || arrive > 0 : arrive > loadTurn;
                    if (d > 1 && !fresh) continue;
                    if (d == 1) {
                        if (cargoUnit != null && !cargoUnit.CanEnter(dest)) continue;
                        if (cargoUnit != null && !LocomotionRules.BridgeStep(n, dest, cargoUnit.locomotion)) continue;   // off a bridge only by road
                    }
                    if (arrive < best || (arrive == best && (d < bestDist || (d == bestDist && dropoff != null && CombatMath.Precedes(n, dropoff))))) {
                        best = arrive; bestDist = d; dropoff = n;
                    }
                }
                return best;
            }

            public HexTile RendezvousFor(HexTile dropoff) {
                if (dropoff == null) return null;
                HexTile seed;
                if (seedOf.TryGetValue(dropoff, out seed)) return seed;
                // Walk the parent chain back to a seed.
                HexTile cur = dropoff;
                int guard = 0;
                while (cur != null && guard++ < 4096) {
                    HexTile parent = rideField.ParentOf(cur);
                    if (parent == null) return cur;
                    cur = parent;
                }
                return null;
            }

            public bool IsBetterThan(RideSolution other) {
                if (other == null) return true;
                if (bestLoadTurn != other.bestLoadTurn) return bestLoadTurn < other.bestLoadTurn;
                return rideField.Count > other.rideField.Count;
            }
        }

        /// <summary>
        /// Steps 2-4: compute when boarding could happen at every tile, then run one
        /// multi-source search over the transport's movement seeded with those times.
        /// </summary>
        static RideSolution BuildRide(Unit cargo, Unit transport, MoveField cargoWalk, int horizon, AIProfile profile, AIMap map) {
            if (transport == null || transport.tile == null) return null;
            if (!Transporting.IsTransport(transport)) return null;

            bool alreadyAboard = cargo.trasnporter == transport;

            List<KeyValuePair<HexTile, Eta>> seeds = new List<KeyValuePair<HexTile, Eta>>();
            Dictionary<HexTile, HexTile> seedOf = new Dictionary<HexTile, HexTile>();
            int bestLoadTurn = int.MaxValue;

            Dictionary<HexTile, int> loadTurnOf = new Dictionary<HexTile, int>();
            if (alreadyAboard) {
                // The rendezvous already happened; the ride starts here and now.
                // (A transport that has already had its turn drives on the next.)
                seeds.Add(new KeyValuePair<HexTile, Eta>(transport.tile, transport.active ? Eta.Origin : new Eta { turns = 1, used = 0, steps = 0 }));
                seedOf[transport.tile] = transport.tile;
                bestLoadTurn = transport.active ? 0 : 1;
                loadTurnOf = null;   // aboard already: fresh if it has not acted this turn
            } else {
                if (cargoWalk == null) return null;
                MoveField drive = horizon == map.profile.planningHorizon ? map.ReachHorizon(transport) : AIPath.MultiTurn(transport, horizon);

                foreach (HexTile r in drive.Tiles) {
                    if (!AIPath.CanFinishTurnOn(transport, r)) continue;

                    int transportReady = Ready(drive.Get(r));
                    // Already had its turn: it is where it is until the next, and takes on riders now to carry them then.
                    if (!transport.active) transportReady = r == transport.tile ? 1 : transportReady + 1;

                    // The cargo boards from a neighbour of r.
                    int cargoReady = int.MaxValue;
                    List<HexTile> neighbors = r.neighbors;
                    for (int i = 0; i < neighbors.Count; i++) {
                        HexTile n = neighbors[i];
                        if (n == null || !cargoWalk.Reachable(n)) continue;
                        if (n != cargo.tile && !AIPath.CanFinishTurnOn(cargo, n)) continue;
                        if (!Transporting.CanBoardOnto(cargo, n, r, transport)) continue;   // able to step aboard there (or at a dock)
                        if (!Transporting.StepInFits(cargo, n, cargoWalk.Get(n).used, r)) continue;   // and the step in fits that turn's move
                        cargoReady = Mathf.Min(cargoReady, Ready(cargoWalk.Get(n)));
                    }
                    if (cargoReady == int.MaxValue) continue;

                    int loadTurn = Mathf.Max(transportReady, cargoReady);
                    if (loadTurn > horizon) continue;

                    seeds.Add(new KeyValuePair<HexTile, Eta>(
                        r, new Eta { turns = loadTurn, used = 0, steps = 0 }));
                    seedOf[r] = r;
                    loadTurnOf[r] = loadTurn;
                    if (loadTurn < bestLoadTurn) bestLoadTurn = loadTurn;
                }
            }

            if (seeds.Count == 0) return null;

            // One multi-source search stands in for one search per rendezvous.
            MoveField rideField = AIPath.Compute(transport, seeds, horizon, false);

            return new RideSolution {
                transport = transport,
                cargoUnit = cargo,
                rideField = rideField,
                seedOf = seedOf,
                loadTurnOf = loadTurnOf,
                freshAboard = alreadyAboard && cargo.active,
                bestLoadTurn = bestLoadTurn
            };
        }

        // -------------------------------------------------------------- execution

        /// <summary>
        /// Turn a multi-turn plan into the single legal action to take right now.
        /// This is where a plan becomes a move.
        /// </summary>
        public static AIAction NextAction(TransportPlan plan, AIMap map, AIProfile profile) {
            if (plan == null || plan.cargo == null) return AIAction.Wait(null, "no plan");

            Unit cargo = plan.cargo;

            // --- Walking plan: just step along it.
            if (!plan.usesTransport) {
                if (KeepsAboard(cargo)) return AIAction.Wait(cargo, "supply stays aboard its transport");
                if (cargo.trasnporter != null) {
                    // Aboard but the plan says walk: get off.
                    List<HexTile> options = Transporting.UnloadOptions(cargo.trasnporter, cargo);
                    HexTile best = PickClosest(options, plan.destination);
                    if (best != null) {
                        return AIAction.Disembark(cargo.trasnporter, cargo, best, "disembark to walk");
                    }
                    return AIAction.Wait(cargo, "aboard, nowhere to disembark");
                }
                MoveField field = map.ReachHorizon(cargo);
                HexTile step = field.StepToward(plan.destination);
                if (step == null || step == cargo.tile) return AIAction.Wait(cargo, "already positioned");
                return AIAction.Move(cargo, step, plan.score, "walk: " + plan.ToString());
            }

            Unit transport = plan.transport;

            // --- Aboard already: the transport drives and disembarks in its own slot.
            if (cargo.trasnporter == transport) {
                return AIAction.Wait(cargo, "riding: " + plan.ToString());
            }

            // --- Not aboard yet: converge on the rendezvous, and board when adjacent.
            if (Transporting.CanBoardFrom(transport, cargo) && Transporting.StepInFits(cargo, cargo.tile, 0, transport)) {
                return AIAction.Board(cargo, transport, transport.tile, "board: " + plan.ToString());
            }

            // In reach of a tile beside the transport this turn: walk there and board (as a
            // player can: move next to it — a friend's tile too, passed through — then get in).
            if (Transporting.CanCarry(transport, cargo) && transport.tile != null) {
                MoveField now = map.ReachThisTurn(cargo);
                HexTile beside = null;
                foreach (HexTile n in transport.tile.neighbors) {
                    if (n == null || n == cargo.tile || !AIPath.BoardsFrom(now, cargo, transport, n)) continue;
                    if (beside == null || CombatMath.Precedes(n, beside)) beside = n;
                }
                if (beside != null) return AIAction.Board(cargo, transport, beside, "walk and board: " + plan.ToString());
            }

            MoveField cargoField = map.ReachHorizon(cargo);
            HexTile toward = cargoField.StepToward(plan.rendezvous);
            if (toward != null && toward != cargo.tile) {
                return AIAction.Move(cargo, toward, plan.score, "to rendezvous: " + plan.ToString());
            }

            // Cargo is in position; the transport is the one that has to close.
            return AIAction.Wait(cargo, "waiting for transport at rendezvous");
        }

        /// <summary>
        /// The transport's own action, given that it has agreed to carry someone.
        /// Called when the transport's turn comes up in the ordering — after its
        /// cargo, so the destination is already settled.
        /// </summary>
        public static AIAction TransportAction(Unit transport, TransportPlan plan, AIMap map) {
            if (transport == null || plan == null || plan.cargo == null) return AIAction.Wait(transport, "no assignment");

            Unit cargo = plan.cargo;
            bool aboard = cargo.trasnporter == transport;

            // A chain link stays aboard its transport (AITransportPlanner.KeepsAboard): aboard, a supply unit's
            // supply reaches as far as its transport can move; set down it reaches only as far as it can walk.
            if (plan.stayAboard || (aboard && KeepsAboard(cargo))) {
                // A supply leap: drive to the drop-off and stay there with the supply unit aboard.
                // A passenger riding along with the supply (infantry): let out where the link stops.
                Unit rider = null;
                foreach (Unit c in transport.transported) if (c != null && c != cargo && c.Hub == null) { rider = c; break; }
                if (!aboard) {
                    if (plan.rendezvous == null || transport.tile == plan.rendezvous) return AIAction.Wait(transport, "supply leap: waiting for its supply unit");
                } else {
                    if (plan.dropoff == null || transport.tile == plan.dropoff) {
                        // Holding: it keeps its riders unless it would be destroyed here (AIFixes.HoldKeepsRiders); they get off
                        // themselves if they would rather walk (AIFixes.RidersLeave). (Not a ship: it holds off the shore to land them.)
                        bool keep = AIFixes.HoldKeepsRiders && !LocomotionRules.IsNaval(transport.locomotion) && map.ExpectedLoss(transport, transport.tile) < transport.Strength - 0.01f;
                        HexTile off = rider != null && !keep ? DropTile(transport, rider, transport.tile, null) : null;
                        if (off != null) return AIAction.Disembark(transport, rider, off, "supply link: lets its rider out");
                        return AIAction.Wait(transport, "supply leap: holds, carrying supply");
                    }
                    MoveField reach = map.ReachThisTurn(transport);
                    // (Free to stop on, too: a friend's tile is within its move, as it can pass through, but another
                    // carrier sent to the same drop-off may have taken it this turn. The order was then refused and the
                    // carrier lost its move; it now goes as far along the way as it can, below.)
                    if (reach.ReachableThisTurn(plan.dropoff) && plan.dropoff.CanEndTurnHere(transport)) {
                        HexTile off = rider != null ? DropTile(transport, rider, plan.dropoff, null) : null;
                        if (off != null) return AIAction.MoveAndDisembark(transport, plan.dropoff, rider, off, "supply link: arrives and lets its rider out");
                        return AIAction.Move(transport, plan.dropoff, plan.score, "supply leap: " + plan.ToString());
                    }
                    // Further than a move: as far along the way as is safe tonight.
                    HexTile toward = SafeStepToward(transport, plan.dropoff, map.ReachHorizon(transport), map, true);
                    if (toward != null && toward != transport.tile) return AIAction.Move(transport, toward, plan.score, "supply link on its way: " + plan.ToString());
                    return AIAction.Wait(transport, "supply leap: drop-off out of reach");
                }
            }
            if (aboard && transport.tile == plan.dropoff) {
                // Arrived: put the cargo on the destination, or the nearest free tile to it.
                HexTile onto = DropTile(transport, cargo, transport.tile, plan.destination);
                if (onto != null) return AIAction.Disembark(transport, cargo, onto, "drop off: " + plan.ToString());
                return AIAction.Wait(transport, "dropoff blocked");
            }

            HexTile goal = aboard ? plan.dropoff : plan.rendezvous;
            if (goal == null) return AIAction.Wait(transport, "no goal");
            if (transport.tile == goal) return AIAction.Wait(transport, aboard ? "in position" : "waiting at rendezvous");

            MoveField field = map.ReachHorizon(transport);
            HexTile step = SafeStepToward(transport, goal, field, map, aboard);
            if (step == null || step == transport.tile) return AIAction.Wait(transport, "holding: route unsafe or blocked");
            // The drop-off is in reach this turn: drive there and put the cargo down in the same
            // action. Getting off costs nothing, so a passenger that has not acted yet this turn
            // still moves and fights from where it lands (it decides again once it is down).
            if (aboard && step == goal) {
                HexTile onto = DropTile(transport, cargo, goal, plan.destination);
                if (onto != null) return AIAction.MoveAndDisembark(transport, goal, cargo, onto, "carry and drop off: " + plan.ToString());
            }
            return AIAction.Move(transport, step, plan.score, (aboard ? "carry: " : "to rendezvous: ") + plan.ToString());
        }

        /// <summary>
        /// The furthest tile along the route the transport can stop on tonight without
        /// expecting to be destroyed. A transport carries no guns of its own and, loaded, it
        /// carries its cargo's fate too, so the bar is raised by loadedTransportRisk. (It used
        /// to take the furthest reachable tile regardless, and would park a loaded helicopter
        /// wherever the route happened to end that turn.)
        /// </summary>
        public static HexTile SafeStepToward(Unit transport, HexTile goal, MoveField field, AIMap map, bool loaded) {
            List<HexTile> path = field.PathTo(goal);
            float caution = loaded ? Mathf.Max(1f, map.profile.loadedTransportRisk) : 1f;
            HexTile best = null;
            for (int i = 0; i < path.Count; i++) {
                HexTile t = path[i];
                if (!field.ReachableThisTurn(t)) break;
                if (!AIPath.CanFinishTurnOn(transport, t)) continue;
                if (map.ExpectedLoss(transport, t) * caution >= transport.Strength) continue;
                best = t;
            }
            return best;
        }

        /// <summary>Where to put <paramref name="cargo"/> down from <paramref name="at"/>: the destination if it is a legal drop, else the legal drop nearest it.</summary>
        static HexTile DropTile(Unit transport, Unit cargo, HexTile at, HexTile destination) {
            List<HexTile> options = Transporting.UnloadOptions(transport, cargo, at);
            if (destination != null && options.Contains(destination)) return destination;
            return PickClosest(options, destination);
        }

        static HexTile PickClosest(List<HexTile> options, HexTile to) {
            HexTile best = null;
            int bestDistance = int.MaxValue;
            for (int i = 0; i < options.Count; i++) {
                HexTile t = options[i];
                if (t == null) continue;
                int d = to != null ? t.Distance(to) : 0;
                if (d < bestDistance || (d == bestDistance && best != null && CombatMath.Precedes(t, best))) {
                    best = t;
                    bestDistance = d;
                }
            }
            return best;
        }
    }
}
