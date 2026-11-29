using System.Collections.Generic;
using UnityEngine;

namespace HexTactica.AI {

    /// <summary>
    /// The routes our transports mean to take this turn, published before anyone boards (AIFixes.Routes).
    ///
    /// Step 1, at the start of the turn: each land transport plans where it would end tonight. One the supply network has
    /// claimed (a chain link's truck, a front's supply on its way, a transport a supply unit is aboard on duty) goes where
    /// the supply goes: supply always wins. Any other plans for everyone who could be aboard tonight — those aboard and those
    /// who could get in this turn — the stop that takes them, together, furthest toward their ground (within what it can
    /// carry, safe tonight).
    /// Step 2, as each unit decides: a rider gets in only if the published route ends nearer its ground than its own walk
    /// would take it (AIAssault.Board).
    /// Step 3, when the transport acts: it chooses again with what is actually aboard (AIPlayer: AIFixes.Replan).
    ///
    /// The value of a route is in time saved: for each rider, the tiles nearer its ground than walking would leave it,
    /// in its own moves, times its worth (a strength) — roughly what a turn of that unit is worth, the scale a supply unit's
    /// gain is measured on (AISupplyPlanner: a unit supplied is worth about a strength a turn).
    /// </summary>
    public static class AITransportRoutes {

        public class Route {
            public Unit transport;
            /// <summary>Where it ends tonight (its own tile: it holds).</summary>
            public HexTile end;
            /// <summary>Claimed by the supply network: it goes where the supply goes.</summary>
            public bool supply;
            /// <summary>For riders: what the route is worth to those who would ride it.</summary>
            public float value;
            /// <summary>The riders it was planned for.</summary>
            public readonly List<Unit> riders = new List<Unit>();
            public override string ToString() {
                string e = end == null ? "-" : "(" + end.x + "," + end.y + ")";
                string at = transport.tile == null ? "-" : "(" + transport.tile.x + "," + transport.tile.y + ")";
                return transport.name.Replace("(Clone)", "") + at + (supply ? " for supply to " + e : end == transport.tile ? " holds" : " to " + e + " for " + riders.Count + " rider(s), worth " + value.ToString("0"));
            }
        }

        /// <summary>Diagnostic: each route as it is published.</summary>
        public static System.Action<string> DebugLog;

        /// <summary>Can <paramref name="t"/> take a route of its own: a ground transport (not a ship, not an aircraft)?</summary>
        public static bool Plans(Unit t) {
            if (t == null || t.tile == null || t.trasnporter != null || !Transporting.IsTransport(t)) return false;
            // Ground transports only: ships cross by the sea lift, and aircraft by their fuel (AIAir) — routed by the riders
            // alone, two transport VTOLs flew their supply west and ditched out of fuel two turns later.
            if (LocomotionRules.IsNaval(t.locomotion) || LocomotionRules.IsAirborne(t.locomotion)) return false;
            return true;
        }

        /// <summary>
        /// Step 1. <paramref name="claims"/>: transports the supply network has claimed, and where they take their supply.
        /// <paramref name="groundOf"/>: where a fighting unit is going (its front's ground). <paramref name="riding"/>: may a
        /// unit ride to the fight now (far enough from it, not taking a building, not mending)?
        /// </summary>
        public static Dictionary<Unit, Route> Plan(AIMap map, Dictionary<Unit, HexTile> claims, System.Func<Unit, HexTile> groundOf, System.Func<Unit, bool> riding) {
            Dictionary<Unit, Route> routes = new Dictionary<Unit, Route>();
            List<Unit> transports = new List<Unit>();
            foreach (Unit t in map.ownUnits) if (Plans(t) && t.active) transports.Add(t);
            transports.Sort(AIMap.CompareUnits);
            foreach (Unit t in transports) {
                HexTile claim;
                if (claims != null && claims.TryGetValue(t, out claim) && claim != null) {
                    routes[t] = new Route { transport = t, end = claim, supply = true };
                    continue;
                }
                Route r = ForRiders(t, map, groundOf, riding, null);
                if (r != null) routes[t] = r;
            }
            if (DebugLog != null) foreach (Route r in routes.Values) DebugLog("   route: " + r);
            return routes;
        }

        /// <summary>
        /// The best stop tonight for the riders <paramref name="t"/> could carry: <paramref name="only"/> (those actually aboard,
        /// step 3), else those aboard and those who could get in this turn. Null: nobody it could carry gains from a ride.
        /// </summary>
        public static Route ForRiders(Unit t, AIMap map, System.Func<Unit, HexTile> groundOf, System.Func<Unit, bool> riding, List<Unit> only) {
            if (t == null || t.tile == null) return null;
            List<Unit> could = new List<Unit>();
            if (only != null) could.AddRange(only);
            else {
                foreach (Unit c in t.transported) if (c != null && c.Hub == null && c.Firepower > 0) could.Add(c);
                foreach (Unit u in map.ownUnits) {
                    if (u == null || u.tile == null || u == t || u.trasnporter != null || u.Hub != null || u.Firepower <= 0) continue;
                    if (LocomotionRules.IsAirborne(u.locomotion) || LocomotionRules.IsNaval(u.locomotion) || Transporting.IsTransport(u)) continue;
                    if (!Transporting.CanCarry(t, u) || u.tile.Distance(t.tile) > Mathf.Max(1, u.moveRange) + 1) continue;
                    if (riding != null && !riding(u)) continue;
                    could.Add(u);
                }
            }
            if (could.Count == 0) return null;
            // Each one's ground, and how far it is from it now.
            Dictionary<Unit, HexTile> ground = new Dictionary<Unit, HexTile>();
            foreach (Unit c in could) {
                HexTile g = groundOf != null ? groundOf(c) : null;
                if (g == null) continue;
                HexTile from = c.trasnporter != null ? c.trasnporter.tile : c.tile;
                if (map.AcrossWater(from, g)) continue;   // only a ship gets it there
                ground[c] = g;
            }
            if (ground.Count == 0) return null;
            MoveField drive = map.ReachThisTurn(t);
            bool spent = !t.active;
            float caution = Mathf.Max(1f, map.profile.loadedTransportRisk);
            Route best = null;
            List<KeyValuePair<Unit, float>> gains = new List<KeyValuePair<Unit, float>>();
            foreach (HexTile x in drive.Tiles) {
                if (x != t.tile && (spent || !drive.ReachableThisTurn(x) || !AIPath.CanFinishTurnOn(t, x) || (x.occupier != null && x.occupier != t))) continue;
                if (x != t.tile && (AIAir.BlocksBuildSlot(t, x, map) || !AIAir.MayEndOn(t, x, map))) continue;
                // Riders aboard go down with it: as safe tonight as a loaded transport moves (SafeStepToward: what it could
                // lose, unseen ground counted, times loadedTransportRisk, short of its strength), and what it could lose is
                // a cost below. (Judged on the enemy we know of only, a recon took a rider deep into the fog and both were
                // destroyed by recons it had not seen.)
                float loss = map.ExpectedLoss(t, x);
                if (loss * caution >= t.Strength) continue;
                gains.Clear();
                foreach (KeyValuePair<Unit, HexTile> kv in ground) {
                    Unit c = kv.Key;
                    int move = Mathf.Max(1, c.moveRange);
                    HexTile from = c.trasnporter != null ? c.trasnporter.tile : c.tile;
                    // Walking, it would be a move nearer tonight; riding, it is where the transport stops.
                    int walk = Mathf.Max(0, map.Travel(c, from, kv.Value) - move), ride = map.Travel(c, x, kv.Value);
                    float g = (walk - ride) / (float)move;
                    if (g > 0f) gains.Add(new KeyValuePair<Unit, float>(c, g * AIScore.Worth(c)));
                }
                if (gains.Count == 0) continue;
                gains.Sort((a, b) => { int c = b.Value.CompareTo(a.Value); return c != 0 ? c : AIMap.CompareUnits(a.Key, b.Key); });
                // What it can carry: the riders who gain most, as many as fit (those aboard are in already).
                int room = t.transportSlots;
                foreach (Unit c in t.transported) if (c != null && !ground.ContainsKey(c)) room -= Mathf.Max(1, c.weight);   // a supply unit aboard keeps its seat
                float value = 0f; List<Unit> took = new List<Unit>();
                foreach (KeyValuePair<Unit, float> kv in gains) {
                    int w = Mathf.Max(1, kv.Key.weight);
                    if (w > room) continue;
                    room -= w; value += kv.Value; took.Add(kv.Key);
                }
                if (loss > 0f) {
                    float aboard = 0f; foreach (Unit c in took) aboard += AIScore.Worth(c) * c.Strength;
                    value -= loss * AIScore.Worth(t) + loss / Mathf.Max(1f, t.Strength) * aboard;
                }
                if (value <= 0f) continue;
                if (best == null || value > best.value + 0.01f || (Mathf.Abs(value - best.value) <= 0.01f && CombatMath.Precedes(x, best.end))) {
                    best = new Route { transport = t, end = x, value = value };
                    best.riders.Clear(); best.riders.AddRange(took);
                }
            }
            return best;
        }
    }
}
