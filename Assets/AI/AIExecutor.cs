using System.Collections.Generic;
using UnityEngine;

namespace HexTactica.AI {

    /// <summary>
    /// Applies a decided action to the board.
    ///
    /// Splitting this from the deciders is what lets the same AI run at half-second
    /// pacing for a watching human and at full speed in a batch of ten thousand
    /// headless scenarios. Previously the decision lived inside an Update() timer, so
    /// "what would it do" could not be asked without a frame passing and the thing
    /// actually happening.
    /// </summary>
    public static class AIExecutor {

        /// <summary>
        /// Told of every action the AI is about to carry out that a player could not order (the reason, in words).
        /// Null: no check. The test harness counts these; an AI that does what a human cannot has a bug.
        /// </summary>
        public static System.Action<AIAction, string> OnIllegal;

        /// <summary>
        /// Why a player could not order <paramref name="a"/> on the board as it stands, by the checks the click flow
        /// itself makes (HexTile.OnClick, TransportMenu); null if a player could.
        /// </summary>
        public static string WhyIllegal(AIAction a) {
            Unit u = a.unit;
            if (u == null || a.kind == AIActionKind.Wait || a.kind == AIActionKind.Capture) return null;
            GameController gc = GameController.gc;
            if (gc != null && gc.activePlayer != null && u.owner != gc.activePlayer) return "it is not its side's turn";
            if (u.tile == null || (u.trasnporter != null && u.trasnporter != u)) return "it is aboard a transport";
            if (a.kind == AIActionKind.Unload) {
                Unit cargo = a.target;
                if (cargo == null || !u.transported.Contains(cargo)) return "the unit to put down is not aboard";
                HexTile anchor = u.tile;
                if (a.via != null && a.via != u.tile) {
                    if (!u.active) return "the transport has already acted and cannot move first";
                    string m = WhyCannotMove(u, a.via);
                    if (m != null) return "the transport's move first: " + m;
                    anchor = a.via;
                }
                if (a.destination == null || !Transporting.UnloadOptions(u, cargo, anchor).Contains(a.destination)) return "the tile is not one the cargo can be put down on from there";
                return null;
            }
            if (!u.active) return "it has already acted this turn";
            switch (a.kind) {
                case AIActionKind.Move:
                    return WhyCannotMove(u, a.destination);
                case AIActionKind.Attack:
                    return WhyCannotFire(u, u.tile, a.target);
                case AIActionKind.MoveAndAttack: {
                    if (a.destination == null || a.destination == u.tile) return WhyCannotFire(u, u.tile, a.target);
                    if (!u.moveAndAttack) return "it cannot move and fire in one turn";
                    return WhyCannotMove(u, a.destination) ?? WhyCannotFire(u, a.destination, a.target);
                }
                case AIActionKind.StrikeTile:
                    if (a.destination == null) return "no tile to strike";
                    if (!u.StrikesArea) return "it does not strike ground or from afar";
                    return Strikes.CanOrder(u, u.tile, a.destination) ? null : "(" + a.destination.x + "," + a.destination.y + ") is out of its range or line of fire, or it cannot fire";
                case AIActionKind.Load:
                    if (a.transport == null) return "no transport";
                    return HexTile.BoardingPath(u, a.transport) == null ? "it cannot get aboard that transport this turn" : null;
            }
            return null;
        }
        static string WhyCannotMove(Unit u, HexTile dest) {
            if (dest == null) return "no destination";
            if (dest == u.tile) return null;
            if (!u.tile.ReachableThisTurn(u).Contains(dest)) return "(" + dest.x + "," + dest.y + ") is not within its move";
            if (!dest.CanEndTurnHere(u)) return "(" + dest.x + "," + dest.y + ") is taken";
            return null;
        }
        static string WhyCannotFire(Unit u, HexTile from, Unit target) {
            if (target == null || target.tile == null) return "no target";
            if (target.tile.occupier != target) return target.name + " is not what stands on its tile (aboard a transport?)";
            if (!from.AllInAttackRange(u).Contains(target.tile)) return target.name + " is out of range or line of fire from (" + from.x + "," + from.y + ")";
            if (!u.validTarget(target.tile)) return target.name + " is not a valid target (own side, unseen, protected, or a kind it cannot fire on)";
            return null;
        }

        /// <summary>
        /// Whether the last action Execute carried out could be seen by the player watching (FogOfWar.Viewer): some
        /// tile it touched was in their sight, or nothing was checked. False: it was all in fog, done at once (no
        /// animation), and the AI need not pause after it (FogSettings.hiddenAiActionsAtOnce).
        /// </summary>
        public static bool LastActionSeen { get; private set; } = true;
        static bool actionSeen, actionChecked;

        /// <summary>Whether the watching player sees any of these tiles (always, with fog off, nobody watching, or the setting off).</summary>
        public static bool Watched(IEnumerable<HexTile> tiles) {
            if (!FogSettings.Instance.hiddenAiActionsAtOnce || !FogOfWar.On) return true;
            Player viewer = FogOfWar.Judge;
            if (viewer == null) return true;
            foreach (HexTile t in tiles) if (t != null && FogOfWar.TileVisible(viewer, t)) return true;
            return false;
        }

        /// <summary>Whether to animate what happens on these tiles (they can be seen), noting it for LastActionSeen.</summary>
        static bool Shown(IEnumerable<HexTile> tiles) {
            actionChecked = true;
            bool seen = Watched(tiles);
            if (seen) actionSeen = true;
            return seen;
        }

        public static bool Execute(AIAction action, AIMap map, bool headless) {
            actionSeen = false; actionChecked = false;
            try { return Carry(action, map, headless); }
            finally { LastActionSeen = actionSeen || !actionChecked; }
        }

        static bool Carry(AIAction action, AIMap map, bool headless) {
            if (action.unit == null) return false;
            if (OnIllegal != null) { string why = WhyIllegal(action); if (why != null) OnIllegal(action, why); }

            switch (action.kind) {

                case AIActionKind.Wait:
                    return false;

                case AIActionKind.Move:
                    return DoMove(action.unit, action.destination, headless, map);

                case AIActionKind.Attack:
                    return DoAttack(action.unit, action.target, map);

                case AIActionKind.MoveAndAttack: {
                    bool moved = DoMove(action.unit, action.destination, headless, map, true);
                    // Stopped on the way by an enemy it did not see (fog of war): no attack.
                    if (moved && action.unit.tile != action.destination) return true;
                    bool fired = DoAttack(action.unit, action.target, map);
                    return moved || fired;
                }

                case AIActionKind.Load: {
                    // A destination beside the transport (perhaps a friend's tile, passed through on the way in): walk there
                    // and board, as a player does (Unit.WalkAndBoard).
                    Unit cargo = action.unit;
                    HexTile start = cargo.tile;
                    List<HexTile> steps = new List<HexTile> { start };
                    if (action.destination != null && start != action.destination && action.transport != null && action.destination != action.transport.tile) {
                        steps = PathFor(cargo, action.destination, headless, map);
                        if (steps == null) return false;
                    }
                    bool boarded = cargo.WalkAndBoard(steps, action.transport, !headless && Shown(new List<HexTile>(steps) { action.transport != null ? action.transport.tile : null }));
                    if (boarded || cargo.tile != start) {
                        map.Invalidate(cargo);
                        if (action.transport != null) map.Invalidate(action.transport);
                        return true;
                    }
                    return false;
                }

                case AIActionKind.Unload: {
                    // Drive there first, then put the cargo down (same turn: getting off costs nothing).
                    bool drove = false;
                    if (action.via != null && action.via != action.unit.tile) {
                        if (!DoMove(action.unit, action.via, headless, map)) return false;
                        if (action.unit.tile != action.via) return true;
                        drove = true;
                    }
                    Shown(new[] { action.unit.tile, action.destination });
                    // Never onto ground the mission's guidance closes to this side.
                    { AIGuide g = AIGuide.Of(action.unit.owner); if (g != null && g.InNoGo(action.destination)) return drove; }
                    if (Transporting.Unload(action.unit, action.target, action.destination)) {
                        map.Invalidate(action.unit);
                        map.Invalidate(action.target);
                        return true;
                    }
                    return false;
                }

                case AIActionKind.StrikeTile: {
                    Unit striker = action.unit;
                    HexTile aim = action.destination;
                    if (aim == null || striker.tile == null) return false;
                    // Units under the blast now (hit, perhaps destroyed): their caches go.
                    List<Unit> under = new List<Unit>();
                    foreach (HexTile t in Strikes.Blast(aim, striker.blastRadius)) if (t.occupier != null) under.Add(t.occupier);
                    Shown(new[] { striker.tile, aim });
                    if (!Strikes.Order(striker, aim)) return false;
                    map.Invalidate(striker);
                    foreach (Unit x in under) map.Invalidate(x);
                    return true;
                }

                case AIActionKind.Capture:
                    // Capture is implicit (infantry ending its turn on a building without attacking):
                    // holding the tile is all there is to do.
                    return false;
            }
            return false;
        }

        /// <summary>
        /// The path <paramref name="unit"/> walks to <paramref name="dest"/> this turn, its own tile first: in play the
        /// game's own search from where it stands (what a player's click follows), else the plan's field (and headless,
        /// the plan's field, as the harness moves). Never one that does not start on its tile — CompleteMove on a tile the
        /// search did not reach built the one-tile "path" [dest], and the sprite slid there in a straight line across
        /// whatever stood in between. Null if neither reaches it.
        /// </summary>
        static List<HexTile> PathFor(Unit unit, HexTile dest, bool headless, AIMap map) {
            List<HexTile> steps = null;
            if (!headless) {
                HexGenerator.forAllTiles(t => { t.G = 0; t.parent = null; return 0; });
                List<HexTile> reach = unit.tile.CheckMovementRange(unit);
                steps = reach.Contains(dest) ? dest.buildpath() : null;
                HexGenerator.forAllTiles(t => { t.Reset(); return 0; });
            }
            if (steps == null || steps.Count < 2 || steps[0] != unit.tile) {
                MoveField field;
                using (FogOfWar.Concealing(unit.owner)) field = map.ReachThisTurn(unit);
                steps = unit.PathIn(field, dest);
            }
            return steps != null && steps.Count >= 2 ? steps : null;
        }

        static bool DoMove(Unit unit, HexTile dest, bool headless, AIMap map, bool thenAttacks = false) {
            if (unit == null || dest == null || dest == unit.tile) return false;
            if (unit.trasnporter != null) { Debug.LogWarning("AI: " + unit.name + " is aboard " + unit.trasnporter.name + ": a move for it is not carried out"); return false; }
            // (An enemy its side does not see is not in the way as far as it knows: under fog of war
            // the move goes ahead, and running into it ends it — Unit.MoveAlong.)
            if (FogOfWar.ApparentOccupier(dest, unit.owner) != null) return false;
            if (!unit.CanEnter(dest)) return false;

            if (headless && FogOfWar.On) {
                // The path the plan used (its field's parent chain), walked through MoveAlong.
                MoveField field;
                using (FogOfWar.Concealing(unit.owner)) field = map.ReachThisTurn(unit);
                List<HexTile> steps = new List<HexTile>();
                AIGuide g = AIGuide.Of(unit.owner);
                List<HexTile> quiet = g != null && g.HasAvoid ? g.QuietPath(unit, dest) : null;
                if (quiet != null) steps.AddRange(quiet);
                else if (field.Reachable(dest))
                    for (HexTile t = dest; t != null && steps.Count < 256; t = t == unit.tile ? null : field.ParentOf(t)) steps.Insert(0, t);
                if (steps.Count == 0 || steps[0] != unit.tile) { steps.Clear(); steps.Add(unit.tile); steps.Add(dest); }
                Shown(steps);   // (nothing animates headless: noted for LastActionSeen all the same)
                unit.MoveAlong(steps, thenAttacks, false);
            } else if (headless) {
                // Reconstruct step count from the planner's own field so fuel is
                // charged identically to the animated path.
                MoveField field = map.ReachThisTurn(unit);
                int steps = field.Reachable(dest) ? field.Get(dest).steps : unit.tile.Distance(dest);
                unit.TeleportTo(dest, steps, thenAttacks);
            } else {
                // Avoid ground on the way (the mission's guidance): the quietest way there this turn, if there is one.
                AIGuide g = AIGuide.Of(unit.owner);
                List<HexTile> steps = g != null && g.HasAvoid ? g.QuietPath(unit, dest) : null;
                if (steps == null) steps = PathFor(unit, dest, false, map);
                if (steps == null) {
                    Debug.LogWarning("AI: " + unit.name + " cannot reach (" + dest.x + "," + dest.y + ") on the board as it stands: it stays put");
                    return false;
                }
                unit.MoveAlong(steps, thenAttacks, Shown(steps));
            }

            map.Invalidate(unit);
            return true;
        }

        static bool DoAttack(Unit attacker, Unit defender, AIMap map) {
            if (attacker == null || defender == null || defender.tile == null) return false;
            // Aboard a transport since the plan was made (it boarded, or under fog of war it was last seen on foot):
            // cargo cannot be fired on — its tile is its transport's, so the range check below would let the shot through.
            if (defender.trasnporter != null && defender.trasnporter != defender) return false;
            if (attacker.tile == null) return false;
            if (!attacker.CanAttack(attacker.tile)) return false;

            // Under fog of war only what its side sees (it may have planned on where it believed an enemy was).
            if (!FogOfWar.CanTarget(attacker.owner, defender)) return false;
            if (!CombatMath.InFireRange(attacker, attacker.tile, defender.tile, defender)) return false;   // range, and line of fire
            if (AIGuide.BarsFire(attacker, defender)) return false;   // the mission's guidance: never on what it ignores, nor into ground it may not fire into

            Shown(new[] { attacker.tile, defender.tile });
            attacker.OrderAttack(defender);

            map.Invalidate(attacker);
            map.Invalidate(defender);
            return true;
        }
    }
}
