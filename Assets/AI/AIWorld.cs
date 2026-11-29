using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace HexTactica.AI {

    /// <summary>
    /// Score a candidate action by the world it leaves after the enemy's reply.
    ///
    /// The tiers judged an action by parts — damage dealt, damage expected tonight, ground denied
    /// — and the parts disagreed in the cases that matter most. A grunt that could hit the enemy
    /// tank beside our HQ for one point, or stand on the tile that tank needs, could not compare
    /// the two: one is "attack", the other "denial". Here both are the same question: after we do
    /// this and they answer, what is left?
    ///
    /// The candidate is applied to a copy of the strengths (and the board's occupancy, for
    /// movement): our unit on its tile, its target damaged or dead, its retaliation taken. Then
    /// the enemy replies, one unit at a time, strongest first, each taking the attack a sensible
    /// opponent would — the most material it can destroy, kills counted double — from a tile it
    /// can actually reach this turn and nobody else has taken; damaged units hit for less;
    /// retaliation applies. What remains is valued in material on both sides, with the HQs at
    /// their cost — 100,000, which is "arbitrarily high" against a 7,000 tank — and a destroyed HQ
    /// worth the game.
    ///
    /// So an enemy tank that can reach our HQ for 5 of its 6 strength carries 5/6 of the HQ's
    /// value in the score until something stops it — hitting it hard enough that its blow is
    /// small, or standing where it would have to fire from. A tank that can strike ours first is
    /// what makes a forward tile cost the tank, because the reply is simulated, not averaged.
    /// </summary>
    public static class AIWorld {

        /// <summary>The world after an action and the enemy's reply.</summary>
        public class Outcome {
            public float score;
            public float own, enemy;
            public bool ourHQFalls, theirHQFalls, assist;
            /// <summary>Supply-unit deaths priced at their dependents (+ theirs, - ours).</summary>
            public float hubs;
            /// <summary>Death premiums: + for theirs destroyed, - for ours.</summary>
            public float deaths;
            /// <summary>Self-preservation: weighted exposure of the acting unit beyond what the reply took.</summary>
            /// <summary>Best next blows: ours (we act first), theirs after.</summary>
            public float ownStrike, enemyStrike;
            /// <summary>Strength value given back for damage that will heal (ours, theirs).</summary>
            public float healOwn, healEnemy;
            /// <summary>Space: move+strike tiles (ours, theirs), enemy supply tiles cut, and the gold it adds.</summary>
            public int ourSpace, theirSpace, supplyCut, enemyUnsupplied;
            /// <summary>Artillery only: enemy-reachable tiles under this gun next turn.</summary>
            public int gunCover;
            /// <summary>Tiles next to our units the enemy could step onto: covered by another of ours, or not.</summary>
            public int covered, exposed;
            /// <summary>Enemy units our action puts out of supply (supplyForecastValue).</summary>
            public int forcedOut;
            public float space;
            /// <summary>Buildings: what our capture this turn is worth, less what the enemy's infantry could take from ours next turn.</summary>
            public float buildings;
            /// <summary>The part of buildings from HQs (the game-winning captures, which the fight-before-capture rule leaves alone).</summary>
            public float buildingsHQ;
            public string buildingNote;
            public readonly List<string> replies = new List<string>();
            /// <summary>Strength each of our units loses in the reply.</summary>
            public readonly Dictionary<Unit, float> lost = new Dictionary<Unit, float>();
            public string Summary() {
                StringBuilder sb = new StringBuilder();
                sb.Append(score.ToString("0"));
                if (ourHQFalls) sb.Append(" OUR HQ FALLS");
                if (assist) sb.Append(" assist");
                if (deaths != 0f) sb.Append(" deaths ").Append(deaths.ToString("+0;-0"));
                if (hubs != 0f) sb.Append(" hubs ").Append(hubs.ToString("+0;-0"));
                if (space != 0f) sb.Append(" space ").Append(space.ToString("+0;-0")).Append(" (").Append(ourSpace).Append('/').Append(theirSpace).Append(supplyCut > 0 ? " cut " + supplyCut : "").Append(enemyUnsupplied > 0 ? " unsupplied " + enemyUnsupplied : "").Append(')');
                if (gunCover > 0) sb.Append(" covers ").Append(gunCover);
                if (forcedOut > 0) sb.Append(" forced out of supply ").Append(forcedOut);
                if (buildings != 0f) sb.Append(" buildings ").Append(buildings.ToString("+0;-0")).Append(buildingNote != null ? " (" + buildingNote + ")" : "");
                if (covered > 0 || exposed > 0) sb.Append(" mutual ").Append(covered).Append('/').Append(exposed);
                if (healOwn != 0f || healEnemy != 0f) sb.Append(" heals +").Append(healOwn.ToString("0")).Append("/-").Append(healEnemy.ToString("0"));
                if (ownStrike != 0f || enemyStrike != 0f) sb.Append(" strike +").Append(ownStrike.ToString("0")).Append("/-").Append(enemyStrike.ToString("0"));
                if (replies.Count > 0) sb.Append(" [").Append(string.Join("; ", replies.ToArray())).Append(']');
                return sb.ToString();
            }
        }

        /// <summary>Per-board cache of each enemy's reachable firing positions with nothing moved.</summary>
        public class Cache {
            public readonly Dictionary<Unit, HashSet<HexTile>> positions = new Dictionary<Unit, HashSet<HexTile>>();
        }

        /// <summary>Units that get no assist credit this turn (AICoordinator: no one has committed to finish their target).</summary>
        public static HashSet<Unit> NoAssist;

        public static Outcome Evaluate(Unit u, HexTile stop, AttackAppraisal shot, AIMap map, Cache cache, bool narrate) {
            return Evaluate(u, stop, shot, map, cache, narrate, false);
        }

        /// <summary>The enemy unit our shot is forecast to drive back, while Evaluate runs.</summary>
        [ThreadStatic] static Unit knocked;
        [ThreadStatic] static HexTile knockedFrom;

        /// <param name="space">Also score space (AIProfile.spaceTileValue / spaceSupplyValue): used when choosing a move.</param>
        public static Outcome Evaluate(Unit u, HexTile stop, AttackAppraisal shot, AIMap map, Cache cache, bool narrate, bool space) {
            // Knockback: a target that survives our shot and falls back is forecast from its retreat
            // tile — the reply it fires from there, the tile it frees (for our reach and cover), the
            // supply and space around where it ends up. Done by moving it on the board for the
            // duration of the forecast.
            Unit t = shot.valid ? shot.target : null;
            HexTile rt = null, was = null;
            if (t != null && t.tile != null && t.moveRange > 0 && knocked == null && shot.outcome.defenderRetreats && !shot.outcome.defenderPinned && !shot.outcome.defenderDies && t.Strength - shot.outcome.damageToDefender > 0) {
                Dictionary<Unit, float> alive = new Dictionary<Unit, float>();
                foreach (Unit x in map.ownUnits) if (x != null && x.tile != null) alive[x] = x.Strength;
                foreach (Unit x in map.enemyUnits) if (x != null && x.tile != null) alive[x] = x.Strength;
                HashSet<HexTile> taken = new HashSet<HexTile>();
                if (stop != null) taken.Add(stop);
                rt = AIPlan.RetreatTile(t, t.tile, stop ?? u.tile, alive, taken);
                if (rt != null && rt.occupier == null) {
                    // Our units' reach is cached per board read: fill it before the board changes.
                    foreach (Unit x in map.ownUnits) if (x != null && x.tile != null && x.active && x.moveAndAttack && x.Firepower > 0) map.ReachThisTurn(x);
                    was = t.tile;
                    was.occupier = null; rt.occupier = t; t.tile = rt;
                    knocked = t; knockedFrom = was;
                } else rt = null;
            }
            HashSet<Unit> wasTheater = Theater;
            Theater = map.TheaterOf(u);
            try {
                long __p = AIPerf.Begin();
                Outcome w = EvaluateOnBoard(u, stop, shot, map, cache, narrate, space);
                AIPerf.End("forecast: AIWorld.Evaluate", __p);
                if (rt != null && narrate) w.replies.Insert(0, t.name + " driven back to (" + rt.x + "," + rt.y + ")");
                return w;
            } finally {
                Theater = wasTheater;
                if (rt != null) { t.tile = was; rt.occupier = null; was.occupier = t; knocked = null; knockedFrom = null; }
            }
        }

        /// <summary>
        /// The units the forecast plays out (null: every unit). Units outside
        /// stand and score as they are, the same for every option of the unit deciding.
        /// </summary>
        [ThreadStatic] static HashSet<Unit> Theater;
        static bool In(Unit x) { return Theater == null || Theater.Contains(x); }

        static Outcome EvaluateOnBoard(Unit u, HexTile stop, AttackAppraisal shot, AIMap map, Cache cache, bool narrate, bool space) {
            Outcome w = new Outcome();
            Dictionary<Unit, float> hp = new Dictionary<Unit, float>();
            foreach (Unit x in map.ownUnits) if (x != null && x.tile != null) hp[x] = x.Strength;
            foreach (Unit x in map.enemyUnits) if (x != null && x.tile != null) hp[x] = x.Strength;

            HexTile from = u.tile;
            HexTile uAt = stop ?? from;
            bool moving = stop != null && stop != from && from.occupier == u && (stop.occupier == null || stop.occupier == u);
            Unit stopWas = stop != null ? stop.occupier : null;

            // Our action.
            if (shot.valid && shot.target != null && hp.ContainsKey(shot.target)) {
                hp[shot.target] = Mathf.Max(0f, hp[shot.target] - shot.outcome.damageToDefender);
                hp[u] = Mathf.Max(0f, hp[u] - shot.outcome.damageToAttacker);
                // An assist: the target survives, but units of ours still to act this turn have a
                // real attack on it (a free firing tile they can reach this turn) that finishes it.
                // Counted as assistWeight of a kill — its reply and its material go in that
                // proportion — so a hit that sets up a kill beats a hit that does not.
                if (hp[shot.target] > 0f && map.profile.assistWeight > 0f && (NoAssist == null || !NoAssist.Contains(u))) {
                    string by;
                    bool can = CanFinish(shot.target, hp[shot.target], u, uAt, map, out by);
                    if (can) {
                        w.assist = true;
                        hp[shot.target] *= 1f - map.profile.assistWeight;
                        if (narrate) w.replies.Add("assist: " + by + " can finish " + shot.target.name);
                    }
                }
            }

            // Their reply, strongest first, on the board with our unit moved.
            //   - Their own units never block them: they pass through each other (the game's rule)
            //     and may finish on a tile another of theirs is standing on, since it can move off.
            //   - A unit of ours destroyed during the reply stops blocking at once: reachability is
            //     re-run around it for every enemy still to act. (A grunt on the one bridge held it
            //     in the forecast after the artillery had killed it, so the tanks behind never
            //     appeared, and our artillery beyond the bridge looked safe.)
            //   - A defender driven back with nowhere to go takes the extra point (pinned), and an
            //     HQ cannot move, so it is always pinned.
            List<Unit> enemies = new List<Unit>(map.enemyUnits);
            if (Theater != null) enemies.RemoveAll(e => !Theater.Contains(e));
            enemies.Sort((a, b) => {
                int c = (b.Firepower * b.Strength).CompareTo(a.Firepower * a.Strength);
                return c != 0 ? c : AIMap.CompareUnits(a, b);
            });
            HashSet<Unit> gone = new HashSet<Unit>();
            foreach (KeyValuePair<Unit, float> kv in hp) if (kv.Value <= 0f && kv.Key.owner == u.owner) gone.Add(kv.Key);

            long __t = AIPerf.Begin();
            Dictionary<Unit, HashSet<HexTile>> positions = new Dictionary<Unit, HashSet<HexTile>>();
            foreach (Unit e in enemies) {
                if (e == null || e.tile == null || !hp.ContainsKey(e) || hp[e] <= 0f) continue;
                if (e.Firepower <= 0 || !e.CanAttack(e.tile)) continue;
                bool near = e.moveAndAttack && (e.tile.Distance(uAt) <= e.moveRange + 1 || e.tile.Distance(from) <= e.moveRange + 1 || NearAny(e, gone, uAt));
                HashSet<HexTile> p = null;
                if (e == knocked) near = true;   // it stands somewhere else in this forecast
                // Near a unit driven back (it left one tile and took another for this option): worked out here, not
                // read from the board's cache. And nothing worked out while one is driven back goes into the cache:
                // the next option would read this one's board (and, forecast on several threads, whichever got there first).
                bool knockedNear = knocked != null && e.moveAndAttack && (e.tile.Distance(knockedFrom) <= e.moveRange + 1 || e.tile.Distance(knocked.tile) <= e.moveRange + 1);
                if (knockedNear) near = true;
                bool mayCache = knocked == null;
                bool cached;
                lock (map.cacheLock) cached = !near && cache.positions.TryGetValue(e, out p);
                if (cached) { positions[e] = p; continue; }
                HashSet<Unit> goneHere = gone;
                // Near, but nothing this option changes on the board (the tile our unit leaves, the
                // one it takes, units it kills) lies in or beside where the enemy could go: that is
                // exactly where it could go on the board as it stands, worked out once per board.
                if (knocked == null) {
                    HashSet<HexTile> b = map.BaseReach(e, false);
                    if (Unaffected(b, e, moving ? from : null, moving ? uAt : null, goneHere, u, uAt)) { positions[e] = b; if (!near) lock (map.cacheLock) cache.positions[e] = b; continue; }
                }
                // Our unit leaving its tile is the same for every option of this decision: where the enemy could go with
                // that tile free is worked out once (per board read, unit and tile). Our unit standing on its new tile
                // changes it only if that tile is one of them (it would block it). (AIVERIFY checks it.)
                if (moving && knocked == null && goneHere.Count == 0) {
                    HashSet<HexTile> r1 = VacatedReach(e, u, from, map);
                    if (!r1.Contains(uAt) && uAt != e.tile) {
                        if (AIMap.Verify) {
                            HashSet<HexTile> full = PositionsOnBoard(e, u, from, uAt, moving, stopWas, goneHere, ownSideBlocks: false);
                            AIMap.CountCheck("vacated reach", !full.SetEquals(r1));
                        }
                        positions[e] = r1;
                        if (!near && mayCache) lock (map.cacheLock) cache.positions[e] = r1;
                        continue;
                    }
                }
                p = ReachAfter(e, u, from, uAt, moving, stopWas, goneHere, map);
                positions[e] = p;
                if (!near && mayCache) lock (map.cacheLock) cache.positions[e] = p;
            }

            AIPerf.End("forecast: enemy positions", __t); __t = AIPerf.Begin();

            Dictionary<Unit, HexTile> endsAt = new Dictionary<Unit, HexTile>();
            HashSet<HexTile> taken = new HashSet<HexTile>();
            foreach (Unit x in map.ownUnits) if (x != null && x.tile != null && x != u && hp.ContainsKey(x) && hp[x] > 0f) taken.Add(x.tile);
            if (hp[u] > 0f) taken.Add(uAt);
            // Only units that fire from where they stand (artillery able to fire this turn) or
            // cannot move at all keep their tiles. Everything else on their side — supply units,
            // units with nothing to shoot — can step aside for a unit that wants the tile.
            foreach (Unit e in enemies) {
                if (e == null || e.tile == null) continue;
                bool firesInPlace = !e.moveAndAttack && e.Firepower > 0 && positions.ContainsKey(e);
                if (firesInPlace || e.moveRange <= 0) taken.Add(e.tile);
            }

            // The reply is played at full damage (kills where they really
            // happen) and the discount is applied afterwards to what it cost us; unanswered ranged
            // fire (artillery) is certain and not discounted, so it is also tracked on its own.
            Dictionary<Unit, float> hpCertain = new Dictionary<Unit, float>(hp);
            // Where each of ours stands as the reply plays out.
            Dictionary<Unit, HexTile> displaced = new Dictionary<Unit, HexTile>();
            // Our pips their indirect fire suppresses as the reply plays out: they do not fire back at
            // the blows that follow. (Everything of ours starts their turn unsuppressed: suppression
            // only ever comes from their fire, and ours came back at the start of our turn.)
            Dictionary<Unit, int> sup = new Dictionary<Unit, int>();
            Func<Unit, int> supOf = x => { int v; return sup.TryGetValue(x, out v) ? v : 0; };
            string chainNote = null;
            // Enemy units whose reach has not been worked out again for a tile one of ours freed (see the end of the loop).
            HashSet<Unit> behind = null;
            Func<Unit, HexTile> ourPos = x => { HexTile t; return displaced.TryGetValue(x, out t) ? t : x == u ? uAt : x.tile; };
            Dictionary<ExposureKey, float> exposureAt = new Dictionary<ExposureKey, float>();
            for (int ei = 0; ei < enemies.Count; ei++) {
                Unit e = enemies[ei];
                HashSet<HexTile> pos;
                if (!positions.TryGetValue(e, out pos) || hp[e] <= 0f) continue;
                Unit bestTarget = null; HexTile bestTile = null; float bestValue = 0f; int bestDamage = 0, bestBack = 0;
                bool bestPinned = false;
                List<Striker> strikers = Strikers(map, hp, ourPos, scratchStrikers ?? (scratchStrikers = new List<Striker>()));
                float home = Exposure(e, hp[e], e.tile, map, strikers);
                // Nothing of ours beyond the furthest tile it could fire from, plus its range, can be its target:
                // skipped before looking for a firing tile (the same answer: FiringTile finds none there).
                int outOfReach = (e.moveAndAttack ? FarthestFrom(e.tile, pos) : 0) + e.AttackRange;
                exposureAt.Clear();
                foreach (Unit d in map.ownUnits) {
                    if (d == null || d.tile == null || !hp.ContainsKey(d) || hp[d] <= 0f || !GameController.Targetable(d) || (d != u && !In(d))) continue;
                    HexTile dAt = ourPos(d);
                    if (dAt.Distance(e.tile) > outOfReach) continue;
                    HexTile fire = FiringTile(e, dAt, pos, taken);
                    if (fire == null) continue;
                    // The game's own exchange: cover on the defender's tile, retaliation without
                    // cover, an ambush when the defender's usable concealment allows it.
                    int dmg, back;
                    CombatMath.Exchange(e, Hp(hp[e]), fire, d, Hp(hp[d]), dAt, supOf(d), out dmg, out back);
                    if (dmg <= 0) continue;
                    bool pinned = false;
                    // (Indirect fire never pins: it suppresses.)
                    if (!CombatMath.Suppresses(e) && dmg < hp[d] && dmg - d.Veterancy > back - e.Veterancy && !CanFallBack(d, dAt, fire, u, uAt, hp, taken)) {
                        dmg += 1;
                        pinned = true;
                    }
                    float value = (dmg * Value(d) - back * Value(e)) * (dmg >= hp[d] ? 2f : 1f);
                    // Focus fire: the enemy counts assists as we do. A hit that leaves the target for
                    // its units still to act to finish is worth assistWeight of the kill.
                    float aw = map.profile.assistWeight;
                    bool mayAssist = dmg < hp[d] && aw > 0f;
                    float assisted = mayAssist ? ((dmg + aw * (hp[d] - dmg)) * Value(d) - back * Value(e)) * (1f + aw) : value;
                    // What it costs below can only lower either: a blow that cannot beat the best so far even
                    // without it is not looked at further (the same choice).
                    bool lowers = map.profile.enemyCaution >= 0f;
                    if (lowers && !Beats(Mathf.Max(value, assisted), bestValue, d, bestTarget)) continue;
                    // Would it rather? The attack must be worth more than the extra our next turn
                    // could cost it on the tile it fires from (the counterattack it invites).
                    // (The same tile at the same strength costs the same: nothing of ours moves or loses strength until it has chosen.)
                    float there;
                    ExposureKey xk = new ExposureKey { t = fire, hp = hp[e] - back };
                    if (!exposureAt.TryGetValue(xk, out there)) exposureAt[xk] = there = Exposure(e, xk.hp, fire, map, strikers);
                    float plain = value, helped = assisted;
                    plain -= Mathf.Max(0f, there - home) * map.profile.enemyCaution;
                    helped -= Mathf.Max(0f, there - home) * map.profile.enemyCaution;
                    if (lowers && !Beats(Mathf.Max(plain, helped), bestValue, d, bestTarget)) continue;
                    value = mayAssist && EnemyCanFinish(d, dAt, hp[d] - dmg, enemies, ei, positions, taken, fire, hp) ? helped : plain;
                    if (value > bestValue || (value == bestValue && bestTarget != null && AIMap.CompareUnits(d, bestTarget) < 0)) {
                        bestValue = value; bestTarget = d; bestTile = fire; bestDamage = dmg; bestBack = back; bestPinned = pinned;
                    }
                }
                if (bestTarget == null) continue;
                taken.Add(bestTile);
                endsAt[e] = bestTile;
                float dealt = Mathf.Min(hp[bestTarget], bestDamage * (1f));
                bool certain = false;
                HexTile tAt = ourPos(bestTarget);
                certain = bestBack == 0 && bestTile.Distance(tAt) > 1;
                if (certain) {
                    hpCertain[bestTarget] = Mathf.Max(0f, hpCertain[bestTarget] - dealt);
                }
                bool pushed = CombatMath.Pushes(e, bestBack, bestTarget, bestDamage, hp[bestTarget]);
                hp[bestTarget] -= dealt;
                // Suppressed by indirect fire: half its unsuppressed pips do not answer the blows to come.
                if (pushed && CombatMath.Suppresses(e) && hp[bestTarget] > 0f) {
                    sup[bestTarget] = supOf(bestTarget) + CombatMath.SuppressionFrom(Hp(hp[bestTarget]), supOf(bestTarget));
                    if (narrate) chainNote = bestTarget.name + " suppressed " + sup[bestTarget];
                }
                // Driven back: for the blows still to come it stands on its retreat tile, and the tile
                // it left is open to anyone who could step into it. (A tank knocked back by artillery,
                // followed into the tile it left by a tank that knocks it back again, then finished.)
                float sofar;
                w.lost[bestTarget] = (w.lost.TryGetValue(bestTarget, out sofar) ? sofar : 0f) + dealt;
                hp[e] = Mathf.Max(0f, hp[e] - bestBack);
                if (narrate) w.replies.Add(e.name + "->" + bestTarget.name + " " + dealt.ToString("0.#") + (bestPinned ? " pinned" : "") + (bestBack > 0 ? "/" + bestBack : "")
                                           + (certain ? " certain" : "") + (hp[bestTarget] <= 0f ? " kill" : ""));
                if (narrate && chainNote != null) w.replies.Add(chainNote);
                chainNote = null;
                if (hp[bestTarget] <= 0f) {
                    // Destroyed: it no longer holds its tile or blocks anyone still to act.
                    HexTile freed = ourPos(bestTarget);
                    taken.Remove(freed);
                    gone.Add(bestTarget);
                    if (e.moveAndAttack && Touches(positions[e], e, freed)) (behind ?? (behind = new HashSet<Unit>())).Add(e);
                    foreach (Unit later in enemies) {
                        if (later == e || !positions.ContainsKey(later) || hp[later] <= 0f || !later.moveAndAttack) continue;
                        if (later.tile.Distance(freed) > later.moveRange + 1) continue;
                        // The freed tile neither in nor beside where it could already go: it cannot step into it, so
                        // where it could go is as it was (the rule Unaffected uses; AIVERIFY checks it). Only for a unit
                        // whose reach is up to date with every tile freed before (the unit that made a kill is not
                        // worked out again for its own kill, so it is behind until the next one near it).
                        if ((behind == null || !behind.Contains(later)) && !Touches(positions[later], later, freed)) {
                            if (AIMap.Verify) AIMap.CountCheck("freed tile out of reach", !PositionsOnBoard(later, u, from, uAt, moving, stopWas, gone, ownSideBlocks: false).SetEquals(positions[later]));
                            continue;
                        }
                        positions[later] = ReachAfter(later, u, from, uAt, moving, stopWas, gone, map);
                        if (behind != null) behind.Remove(later);
                    }
                }
            }

            AIPerf.End("forecast: reply", __t); __t = AIPerf.Begin();
            // What is left. Valued at full damage and with only the certain
            // fire, and the uncertain part of the difference discounted.
            float valued = Valuate(hp, u, uAt, endsAt, map, w);
            Outcome sure = new Outcome();
            float vc = Valuate(hpCertain, u, uAt, endsAt, map, sure);
            float k = 1f - map.profile.replyDiscount;
            valued = vc + k * (valued - vc);
            w.own = sure.own + k * (w.own - sure.own);
            w.enemy = sure.enemy + k * (w.enemy - sure.enemy);
            w.deaths = sure.deaths + k * (w.deaths - sure.deaths);
            w.hubs = sure.hubs + k * (w.hubs - sure.hubs);
            w.healOwn = sure.healOwn + k * (w.healOwn - sure.healOwn);
            w.healEnemy = sure.healEnemy + k * (w.healEnemy - sure.healEnemy);
            w.score = valued;
            AIProfile prof = map.profile;

            // Each unit's point of view: what it can hit next. Ours strike first.
            //
            // HQs are not targets here: a blow on an HQ is already in the reply above, and in the
            // HQ danger terms. Counting the enemy's *second* blow on our HQ (worth 16,667 a point)
            // made any option that drew the enemy's reply away from the HQ look good — a tank
            // charged into a 1-for-4 exchange because the enemy then fired from tiles too far from
            // our HQ to hit it the turn after.
            //
            // And the enemy's next blow comes after our next turn: whatever we can destroy first
            // never lands, so each enemy's blow is discounted by the share of it our units can kill.
            AIPerf.End("forecast: valuate", __t); __t = AIPerf.Begin();
            Dictionary<Unit, float> ourFire = new Dictionary<Unit, float>();
            if (prof.ownStrikeWeight > 0f || prof.enemyStrikeWeight > 0f) {
                // Both sides' units still standing (not HQs), where they stand, in board order.
                List<Striker> ours = scratchOurs ?? (scratchOurs = new List<Striker>()), theirs = scratchTheirs ?? (scratchTheirs = new List<Striker>());
                ours.Clear(); theirs.Clear();
                foreach (KeyValuePair<Unit, float> kv in hp) {
                    Unit x = kv.Key;
                    if (kv.Value <= 0f || IsHQ(x)) continue;
                    if (x.owner == u.owner) { if (x == u || In(x)) ours.Add(new Striker { x = x, at = ourPos(x), hp = Hp(kv.Value) }); }
                    else if (In(x)) theirs.Add(new Striker { x = x, at = endsAt.ContainsKey(x) ? endsAt[x] : x.tile, hp = Hp(kv.Value) });
                }
                foreach (Striker a in ours) {
                    if (a.x.Firepower <= 0) continue;
                    float best = 0f;
                    Unit bestD = null; int bestDmg = 0;
                    foreach (Striker t in theirs) {
                        Unit d = t.x;
                        int dmg, back;
                        if (!InReach(a.x, a.at, t.at, out dmg, out back, a.hp, d, t.hp)) continue;
                        float v = dmg * Value(d) - back * Value(a.x) + (dmg >= hp[d] ? prof.deathPremium * Value(d) : 0f);
                        if (bestD == null || v > best) { best = v; bestD = d; bestDmg = dmg; }
                    }
                    // Each of our units fires once: it counts against the one enemy it would pick.
                    // (Summing every unit's reach on every enemy declared most enemies dead before
                    // they could fire, and hid the threat to our HQ.)
                    if (bestD != null) { float f; ourFire[bestD] = (ourFire.TryGetValue(bestD, out f) ? f : 0f) + bestDmg; }
                    best = Mathf.Max(0f, best);
                    w.ownStrike += best * prof.ownStrikeWeight;
                }
                if (prof.enemyStrikeWeight > 0f) {
                    foreach (Striker a in theirs) {
                        Unit x = a.x;
                        if (x.Firepower <= 0) continue;
                        float survives = 1f;
                        float ours1;
                        if (ourFire.TryGetValue(x, out ours1)) survives = Mathf.Clamp01(1f - ours1 / hp[x]);
                        if (survives <= 0f) continue;
                        float best = 0f;
                        foreach (Striker t in ours) {
                            Unit d = t.x;
                            int dmg, back;
                            if (!InReach(x, a.at, t.at, out dmg, out back, a.hp, d, t.hp)) continue;
                            best = Mathf.Max(best, dmg * Value(d) - back * Value(x) + (dmg >= hp[d] ? prof.deathPremium * Value(d) : 0f));
                        }
                        w.enemyStrike += best * survives * prof.enemyStrikeWeight;
                    }
                }
                w.score += w.ownStrike - w.enemyStrike;
            }

            AIPerf.End("forecast: next-turn strikes", __t); __t = AIPerf.Begin();
            if (space && (prof.spaceTileValue > 0f || prof.spaceSupplyValue > 0f || prof.enemyUnsuppliedValue > 0f || prof.artilleryCoverValue > 0f || prof.coverTileValue > 0f)) Space(w, u, uAt, from, moving, map, positions, hp);
            AIPerf.End("forecast: space", __t); __t = AIPerf.Begin();
            if (Building.all.Count > 0) Buildings(w, u, uAt, from, shot, map, positions, hp, endsAt, narrate);
            AIPerf.End("forecast: buildings", __t);
            return w;
        }

        /// <summary>What is left on <paramref name="hp"/>: material both sides (heal-back counted), death
        /// premiums, HQ stakes and supply-unit dependents. Fills <paramref name="w"/>'s parts; returns the sum.</summary>
        static float Valuate(Dictionary<Unit, float> hp, Unit u, HexTile uAt, Dictionary<Unit, HexTile> endsAt, AIMap map, Outcome w) {
            return Valuate(hp, u.owner, x => x == u ? uAt : (endsAt.ContainsKey(x) ? endsAt[x] : x.tile), map, w);
        }

        /// <param name="where">Where each unit ends up (for healing).</param>
        internal static float Valuate(Dictionary<Unit, float> hp, Player us, Func<Unit, HexTile> where, AIMap map, Outcome w) {
            float stake = map.BoardStake;
            w.own = 0f; w.enemy = 0f; w.deaths = 0f; w.hubs = 0f; w.healOwn = 0f; w.healEnemy = 0f;
            foreach (KeyValuePair<Unit, float> kv in hp) {
                float left = Mathf.Max(0f, kv.Value);
                // The strength a supplied unit heals back by its next turn (one, by the game's rule)
                // doesn't count; kills, damage beyond that, and damage to units that won't heal
                // (out of supply, or a cut-off supply unit) count in full. (It was half of all the
                // damage, which made a 5-point hit on our HQ look like 2.5 when only 1 comes back.)
                if (left >= map.profile.healMinStrength && left < kv.Key.Strength) {
                    HexTile at = where(kv.Key);
                    float heal = map.HealAt(kv.Key, at);
                    if (heal > 0f) {
                        // As the game heals it there: a city or base that heals more counts more (Building.healPerTurn).
                        float healed = Mathf.Min(kv.Key.Strength - left, heal);
                        left += healed;
                        if (kv.Key.owner == us) w.healOwn += healed * Value(kv.Key); else w.healEnemy += healed * Value(kv.Key);
                    }
                }
                float v = left * Value(kv.Key);
                bool hq = IsHQ(kv.Key);
                // A unit destroyed is worth more than its last strength point: alive, it heals
                // back, holds ground and fires again. deathPremium more points of its worth.
                if (kv.Value <= 0f && !hq) {
                    float extra = map.profile.deathPremium * Value(kv.Key);
                    if (kv.Key.owner == us) w.deaths -= extra; else w.deaths += extra;
                }
                if (kv.Key.owner == us) {
                    w.own += v;
                    if (hq && kv.Value <= 0f) w.ourHQFalls = true;
                } else {
                    w.enemy += v;
                    if (hq && kv.Value <= 0f) w.theirHQFalls = true;
                }
            }
            float score = w.own - w.enemy + w.deaths;
            if (w.ourHQFalls) score -= stake;
            if (w.theirHQFalls) score += stake;

            // A supply unit's death also costs a strength of everyone only it kept supplied.
            AIProfile prof = map.profile;
            if (prof.hubDependentsWeight > 0f) {
                foreach (KeyValuePair<Unit, float> kv in hp) {
                    if (kv.Value > 0f || IsHQ(kv.Key) || kv.Key.Hub == null) continue;
                    // With supplyForecastValue the enemy's loss is the supply forecast's (Space).
                    float dep = map.HubStake(kv.Key) * prof.hubDependentsWeight;
                    if (kv.Key.owner == us) w.hubs -= dep; else w.hubs += dep;
                }
                score += w.hubs;
            }
            return score;
        }

        /// <summary>
        /// Can the enemies after index <paramref name="ei"/> (those still to act in the reply) finish
        /// <paramref name="d"/> on <paramref name="dAt"/> at <paramref name="left"/>? Each from a free firing
        /// tile it can reach (not <paramref name="fire"/>, which the first attacker takes); strongest first.
        /// </summary>
        /// <summary>The reply's choice rule: more value, or as much and first in board order.</summary>
        static bool Beats(float value, float best, Unit d, Unit bestTarget) {
            return value > best || (value == best && bestTarget != null && AIMap.CompareUnits(d, bestTarget) < 0);
        }

        internal static bool EnemyCanFinish(Unit d, HexTile dAt, float left, List<Unit> enemies, int ei,
                                   Dictionary<Unit, HashSet<HexTile>> positions, HashSet<HexTile> taken, HexTile fire, Dictionary<Unit, float> hp) {
            // The tiles it claims go into taken for the look and come out again after.
            List<HexTile> claimed = scratchClaimed ?? (scratchClaimed = new List<HexTile>());
            claimed.Clear();
            if (taken.Add(fire)) claimed.Add(fire);
            try {
                float sum = 0f;
                for (int j = ei + 1; j < enemies.Count; j++) {
                    Unit x = enemies[j];
                    HashSet<HexTile> pos;
                    if (x == null || !positions.TryGetValue(x, out pos) || !hp.ContainsKey(x) || hp[x] <= 0f) continue;
                    HexTile f = FiringTile(x, dAt, pos, taken);
                    if (f == null) continue;
                    int dmg, back;
                    CombatMath.Exchange(x, Hp(hp[x]), f, d, Hp(left), dAt, out dmg, out back);
                    if (dmg <= 0) continue;
                    if (f != x.tile && taken.Add(f)) claimed.Add(f);
                    sum += dmg;
                    if (sum >= left) return true;
                }
                return false;
            } finally { foreach (HexTile t in claimed) taken.Remove(t); }
        }
        [ThreadStatic] static List<HexTile> scratchClaimed;

        /// <summary>A building's worth to whoever holds it, in gold (AIProfile building values; an HQ that can change hands: the game).</summary>
        public static float BuildingWorth(Building b, AIMap map) {
            if (b == null || !b.Capturable) return 0f;
            if (map.guide != null && map.guide.IgnoresBuilding(b)) return 0f;   // the mission's guidance ignores it: nothing to take or lose there
            if (b.IsHQ) return map.BoardStake * Mathf.Max(0f, map.profile.hqCaptureWeight);
            AIProfile p = map.profile;
            // A destroyed building earns, supplies and builds nothing (until it is repaired).
            if (!b.Functioning) return p.buildingValue;
            return p.buildingValue + b.income * p.buildingIncomeTurns + (b.producesSupply ? p.buildingSupplyValue : 0f) + (b.CanProduce ? p.buildingProductionValue : 0f)
                 + RoleWorth(b, map);
        }

        /// <summary>
        /// What a building does besides earning, supplying and building, in gold (each a building's base value):
        ///   - one that watches (detects hidden units, or sees over terrain: Int. Ops): a region kept in sight, as a scout
        ///     would; twice that against an enemy that hides (StealthMatters);
        ///   - one that shelters its garrison (holds its ground, or adds to its attack or defence: a bunker).
        /// </summary>
        public static float RoleWorth(Building b, AIMap map) {
            if (b == null || map == null) return 0f;
            float v = 0f, one = map.profile.buildingValue;
            if (b.detectRange > 0 || b.visionOverTerrain) v += one * (StealthMatters(map) ? 2f : 1f);
            if (b.holdsGround || b.attackBonus > 0 || b.defenseBonus > 0) v += one;
            return v;
        }

        /// <summary>
        /// Does the enemy hide: a unit of its that hides has been seen this game (by this side), or one of its buildings
        /// can build one. Worked out once per board read.
        /// </summary>
        public static bool StealthMatters(AIMap map) {
            if (stealthMap == map && stealthVersion == map.SpaceVersion) return stealthAnswer;
            Player us = map.player;
            bool any;
            lock (stealthSeen) any = stealthSeen.Contains(us);
            if (!any) foreach (Unit e in map.enemyUnits) if (e != null && e.stealthRange > 0) { any = true; lock (stealthSeen) stealthSeen.Add(us); break; }
            if (!any) foreach (Building x in Building.all) {
                if (x == null || x.owner == null || !Player.Hostile(x.owner, us) || !x.CanProduce) continue;
                foreach (Unit t in x.Purchasable()) if (t != null && t.stealthRange > 0) { any = true; break; }
                if (any) break;
            }
            stealthMap = map; stealthVersion = map.SpaceVersion; stealthAnswer = any;
            return any;
        }
        /// <summary>The sides that have seen an enemy unit that hides, this game (players are made anew each game).</summary>
        static readonly HashSet<Player> stealthSeen = new HashSet<Player>();
        [ThreadStatic] static AIMap stealthMap;
        [ThreadStatic] static int stealthVersion;
        [ThreadStatic] static bool stealthAnswer;

        /// <summary>
        /// Control of a building for <paramref name="side"/>, -1..1: 1 held by it with nobody taking it, -1 held by
        /// another with no progress of ours (-0.5 a point short of taking it), neutral in between by whose progress
        /// it carries. <paramref name="signed"/> is Building.Signed: + for <paramref name="side"/>, - for anyone else.
        /// </summary>
        static float Control(Building b, Player side, Player owner, int signed) {
            float th = b.CaptureThreshold;
            // Held: its points count too (an HQ worn down to 4 of 10 by enemy infantry is nearer lost than one at 10).
            if (owner == side) return 0.5f + 0.5f * Mathf.Clamp01(Mathf.Abs(signed) / th);
            if (owner != null) return -(0.5f + 0.5f * Mathf.Abs(signed) / th);
            return 0.5f * signed / th;
        }

        /// <summary>
        /// Buildings, in gold:
        ///   - Our capture this turn: infantry ending on a building without having attacked captures it,
        ///     adding its strength (Building.CaptureStep, the game's rule; once a turn per building).
        ///     For the building the acting unit ends on (and the one it leaves): its worth times the
        ///     change in our control, with every other unit of ours where it stands.
        ///   - Their capture next turn: on each building we hold (or are taking), the infantry the
        ///     enemy could get onto it after the reply — those that did not attack in it — and the
        ///     control that would cost us. Standing on our own building keeps them off it.
        /// </summary>
        /// <summary>Buildings' per-option working sets (one per thread: every Think may run on its own).</summary>
        sealed class BuildingScratch {
            public readonly Dictionary<HexTile, List<Unit>> ourInfantry = new Dictionary<HexTile, List<Unit>>();
            public readonly HashSet<HexTile> enemyEnds = new HashSet<HexTile>(), claimed = new HashSet<HexTile>(), claimedHere = new HashSet<HexTile>();
            public readonly List<KeyValuePair<Unit, HashSet<HexTile>>> capturers = new List<KeyValuePair<Unit, HashSet<HexTile>>>();
            public void Clear() { ourInfantry.Clear(); enemyEnds.Clear(); claimed.Clear(); claimedHere.Clear(); capturers.Clear(); }
        }
        [ThreadStatic] static BuildingScratch buildingScratch;

        static void Buildings(Outcome w, Unit u, HexTile uAt, HexTile from, AttackAppraisal shot, AIMap map,
                              Dictionary<Unit, HashSet<HexTile>> positions, Dictionary<Unit, float> hp, Dictionary<Unit, HexTile> endsAt, bool narrate) {
            Player us = u.owner;
            Func<Unit, HexTile> ourAt = x => x == u ? uAt : x.tile;
            float total = 0f, hqPart = 0f;
            StringBuilder note = narrate ? new StringBuilder() : null;
            int radius = Theater != null ? map.TheaterRadius(u) : int.MaxValue;
            // Worked out once for this option, not once per building (it was every unit of both sides
            // for each of the board's buildings — 68 on Korea — and a set of all our tiles for each one
            // we hold, for every option of every unit). The same answers, building by building:
            //   - our infantry by the tile it ends on (alive after the reply), the acting unit apart;
            BuildingScratch bs = buildingScratch ?? (buildingScratch = new BuildingScratch());
            bs.Clear();
            bool uCaptures = hp.ContainsKey(u) && hp[u] > 0f && Building.CanCapture(u);
            foreach (Unit x in map.ownUnits) {
                if (x == null || x.tile == null || !hp.ContainsKey(x) || hp[x] <= 0f) continue;
                bs.claimed.Add(ourAt(x));
                if (x == u || !Building.CanCapture(x)) continue;
                List<Unit> l; if (!bs.ourInfantry.TryGetValue(x.tile, out l)) bs.ourInfantry[x.tile] = l = new List<Unit>();
                l.Add(x);
            }
            //   - their infantry where it stands now, and where every enemy still alive ends the reply;
            foreach (Unit e in map.enemyUnits) {
                if (e == null || e.tile == null) continue;
                float ehp; if (hp.TryGetValue(e, out ehp) && ehp <= 0f) continue;
                bs.enemyEnds.Add(endsAt.ContainsKey(e) ? endsAt[e] : e.tile);
            }
            //   - their infantry free to capture next turn (alive, not having attacked in the reply), in the reply's order.
            foreach (KeyValuePair<Unit, HashSet<HexTile>> kv in positions)
                if (Building.CanCapture(kv.Key) && hp[kv.Key] > 0f && !endsAt.ContainsKey(kv.Key)) bs.capturers.Add(kv);
            foreach (Building b in Building.all) {
                if (b == null || b.tile == null || !b.Capturable) continue;
                // Outside the theatre: nothing this unit does reaches it (the same for every option).
                if (radius != int.MaxValue && b.tile.Distance(from) > radius) continue;
                float worth = BuildingWorth(b, map);
                if (worth <= 0f) continue;
                HexTile bt = b.tile;
                int th = b.CaptureThreshold;
                // Already captured by us this turn (a unit ended its action there): what stands there has added its strength.
                bool doneHere = b.capturedThisTurnBy == us;
                // Ours on it at the end of our turn (capturing).
                int ourStrength = 0; bool ourInfantry = false, touched = false;
                {
                    List<Unit> l;
                    if (bs.ourInfantry.TryGetValue(bt, out l)) foreach (Unit x in l) {
                        ourInfantry = true;
                        if (x.attackedThisTurn || doneHere) continue;
                        ourStrength += Mathf.Max(1, Hp(hp[x]));
                    }
                }
                if (uCaptures) {
                    if (bt == uAt) {
                        ourInfantry = true; touched = true;
                        if (!shot.valid && !doneHere && !u.attackedThisTurn) ourStrength += Mathf.Max(1, Hp(hp[u]));
                    } else if (bt == from) touched = true;
                }
                int signedNow = b.SignedFor(us);
                float now = Control(b, us, b.owner, signedNow);
                Player ownerAfter = b.owner, capAfter = b.capturingPlayer;
                int ptsAfter = b.capturingPlayer != null ? b.capturePoints : 0;
                int signedAfter = signedNow;
                if (touched) {
                    Building.CaptureStep(th, b.owner, b.capturingPlayer, b.capturePoints, us, ourStrength, out ownerAfter, out capAfter, out ptsAfter);
                    signedAfter = Building.Signed(th, us, ownerAfter, capAfter, ptsAfter);
                    float gain = (Control(b, us, ownerAfter, signedAfter) - now) * worth;
                    total += gain;
                    if (b.IsHQ) hqPart += gain;
                    if (note != null && gain != 0f) note.Append(b.name.Replace("(Clone)", "")).Append(" capture ").Append(gain.ToString("+0;-0")).Append(' ');
                }
                // Not ours: a world where the enemy is not standing on it (after their reply) is worth a little
                // (buildingVacantShare of it), one where our infantry stands on it more (buildingOccupyShare), and
                // twice that where it is capturing (on it without having attacked). The enemy HQ, worth the board,
                // counts most. (A grunt had to be told to stay on the enemy HQ; the world did not say so.)
                if (Player.Hostile(b.owner, us) && (map.profile.buildingVacantShare > 0f || map.profile.buildingOccupyShare > 0f)) {
                    bool enemyOn = bs.enemyEnds.Contains(bt);
                    bool capturing = ourStrength > 0 || (ourInfantry && !touched);
                    float hold = (enemyOn ? 0f : map.profile.buildingVacantShare) + (ourInfantry ? map.profile.buildingOccupyShare * (capturing ? 2f : 1f) : 0f);
                    if (hold > 0f) {
                        total += hold * worth;
                        if (b.IsHQ) hqPart += hold * worth;
                        if (note != null) note.Append(b.name.Replace("(Clone)", "")).Append(ourInfantry ? (capturing ? " ours, capturing " : " ours ") : " clear ").Append((hold * worth).ToString("+0")).Append(' ');
                    }
                }
                // Their infantry next turn, on ours (or on what we are taking).
                bool ours = ownerAfter == us || capAfter == us;
                if (!ours) continue;
                int threat = 0;
                Player enemy = null;
                bs.claimedHere.Clear();
                foreach (KeyValuePair<Unit, HashSet<HexTile>> kv in bs.capturers) {
                    Unit e = kv.Key;
                    HexTile onto = !bs.claimed.Contains(bt) && !bs.claimedHere.Contains(bt) && (kv.Value.Contains(bt) || e.tile == bt) ? bt : null;
                    if (onto == null) continue;
                    bs.claimedHere.Add(onto);
                    threat += Mathf.Max(1, Hp(hp[e]));
                    enemy = e.owner;
                }
                if (threat <= 0 || enemy == null) continue;
                // Their capture, from where ours leaves it (the game's rule: Building.CaptureStep).
                Player ownerTheirs, capTheirs; int ptsTheirs;
                Building.CaptureStep(th, ownerAfter, capAfter, ptsAfter, enemy, threat, out ownerTheirs, out capTheirs, out ptsTheirs);
                float loss = (Control(b, us, ownerAfter, signedAfter) - Control(b, us, ownerTheirs, Building.Signed(th, us, ownerTheirs, capTheirs, ptsTheirs))) * worth;
                if (loss > 0f) {
                    total -= loss;
                    if (note != null) note.Append(b.name.Replace("(Clone)", "")).Append(" at risk ").Append((-loss).ToString("+0;-0")).Append(' ');
                }
            }
            // Our HQ (standard rules): enemy infantry within a move of it after their reply costs
            // hqThreatNear of the board per strength point, on it hqThreatOn per strength point.
            // (A Marine stood on our HQ worn down to 4 of 10, and nothing of ours near it took it on.)
            Building home = GameController.HQOf(us);
            if (home != null && home.tile != null && home.Capturable && (map.profile.hqThreatNear > 0f || map.profile.hqThreatOn > 0f)) {
                float threatCost = 0f;
                foreach (Unit e in map.enemyUnits) {
                    if (e == null || e.tile == null || !Building.CanCapture(e)) continue;
                    float ehp; if (!hp.TryGetValue(e, out ehp)) ehp = e.Strength;
                    if (ehp <= 0f) continue;
                    HexTile at = endsAt.ContainsKey(e) ? endsAt[e] : e.tile;
                    int pts = Mathf.Max(1, Hp(ehp));
                    if (at == home.tile) threatCost += pts * map.profile.hqThreatOn;
                    else if (at.Distance(home.tile) <= Mathf.Max(1, e.moveRange)) threatCost += pts * map.profile.hqThreatNear;
                }
                if (threatCost > 0f) {
                    float c = threatCost * map.BoardStake;
                    total -= c;
                    if (note != null) note.Append("HQ threat ").Append((-c).ToString("+0;-0")).Append(' ');
                }
            }
            w.buildings = total;
            w.buildingsHQ = hqPart;
            if (note != null && note.Length > 0) w.buildingNote = note.ToString().Trim();
            w.score += total;
        }

        /// <summary>
        /// Space: tiles each side could move to and strike next turn (union over its units), and enemy
        /// supply cut. Ours with our unit on its new tile; theirs with their movement re-run around it
        /// (the same reachable positions the reply used).
        /// </summary>
        // Scratch sets, one set per thread (forecasts run on worker threads too: AIParallel).
        [ThreadStatic] static HashSet<HexTile> scratchOurMoveT, scratchOurStrikeT, scratchTheirMoveT, scratchTheirStrikeT;
        [ThreadStatic] static Dictionary<Unit, HashSet<HexTile>> scratchFireOfT;
        [ThreadStatic] static Dictionary<HexTile, int> scratchMoveKindsT;
        static HashSet<HexTile> scratchOurMove { get { return scratchOurMoveT ?? (scratchOurMoveT = new HashSet<HexTile>()); } }
        static HashSet<HexTile> scratchOurStrike { get { return scratchOurStrikeT ?? (scratchOurStrikeT = new HashSet<HexTile>()); } }
        static HashSet<HexTile> scratchTheirMove { get { return scratchTheirMoveT ?? (scratchTheirMoveT = new HashSet<HexTile>()); } }
        static HashSet<HexTile> scratchTheirStrike { get { return scratchTheirStrikeT ?? (scratchTheirStrikeT = new HashSet<HexTile>()); } }
        static Dictionary<Unit, HashSet<HexTile>> scratchFireOf { get { return scratchFireOfT ?? (scratchFireOfT = new Dictionary<Unit, HashSet<HexTile>>()); } }
        static Dictionary<HexTile, int> scratchMoveKinds { get { return scratchMoveKindsT ?? (scratchMoveKindsT = new Dictionary<HexTile, int>()); } }

        /// <summary>The locomotions <paramref name="x"/> can fire on, as bits (1 &lt;&lt; Locomotion).</summary>
        internal static int AttackKinds(Unit x) {
            int m = 0;
            if (x != null && x.attacksLocomotion != null) foreach (Locomotion l in x.attacksLocomotion) m |= 1 << (int)l;
            return m;
        }

        /// <summary>
        /// Everyone of ours but the acting unit, as the board stands: each unit's move and strike tiles
        /// (AIMap.SpaceOf), how many of them reach each tile, how many tiles count, and which units
        /// strike each tile (mutual cover). Worked out once per acting unit and board read, not once per option: an option
        /// only moves the acting unit, kills some of ours in the forecast, or re-reads those near a unit driven back.
        /// </summary>
        sealed class OwnSpace {
            public AIMap map; public Unit u; public HashSet<Unit> theater;
            public readonly Dictionary<Unit, HashSet<HexTile>[]> sets = new Dictionary<Unit, HashSet<HexTile>[]>();
            public readonly Dictionary<HexTile, int>[] count = { new Dictionary<HexTile, int>(), new Dictionary<HexTile, int>() };
            public readonly Dictionary<HexTile, List<Unit>> coverers = new Dictionary<HexTile, List<Unit>>();
            public int union, version;
        }
        [ThreadStatic] static OwnSpace ownSpace;
        [ThreadStatic] static List<KeyValuePair<HashSet<HexTile>[], int>> scratchChanges;
        [ThreadStatic] static Dictionary<HexTile, int> scratchDeltaMove, scratchDeltaStrike;

        static OwnSpace OwnSpaceFor(Unit u, AIMap map) {
            OwnSpace o = ownSpace;
            if (o != null && o.map == map && o.u == u && o.theater == Theater && o.version == map.SpaceVersion) return o;
            // Never made while a forecast has a unit driven back on the board: the units near it would be tallied
            // from where it stands for this option only (that option re-reads them; the old way, for this call).
            if (knocked != null) return null;
            o = new OwnSpace { map = map, u = u, theater = Theater, version = map.SpaceVersion };
            AIProfile prof = map.profile;
            foreach (Unit x in map.ownUnits) {
                if (x == null || x == u || x.tile == null || x.Strength <= 0 || x.trasnporter != null || !In(x)) continue;
                HashSet<HexTile>[] s = map.SpaceOf(x);
                o.sets[x] = s;
                for (int k = 0; k < 2; k++) foreach (HexTile t in s[k]) { int c; o.count[k].TryGetValue(t, out c); o.count[k][t] = c + 1; }
                if (x.Firepower > 0 && x.Hub == null)
                    foreach (HexTile t in s[1]) { List<Unit> l; if (!o.coverers.TryGetValue(t, out l)) o.coverers[t] = l = new List<Unit>(); l.Add(x); }
            }
            for (int k = 0; k < 2; k++)
                foreach (HexTile t in o.count[k].Keys) if (map.EnemyStrikeTurns(t) <= prof.enemyReachTurns) o.union++;
            ownSpace = o;
            return o;
        }

        /// <summary>Every enemy's move and strike tiles for the space forecast on one board (per thread, theatre and board read).</summary>
        sealed class TheirSpace {
            public AIMap map; public HashSet<Unit> theater; public int version;
            public readonly Dictionary<Unit, HashSet<HexTile>[]> sets = new Dictionary<Unit, HashSet<HexTile>[]>();
            /// <summary>Per tile: how many enemies of each locomotion could move onto it; the kinds as bits; how many could strike it.</summary>
            public readonly Dictionary<HexTile, int[]> kinds = new Dictionary<HexTile, int[]>();
            public readonly Dictionary<HexTile, int> mask = new Dictionary<HexTile, int>(), strike = new Dictionary<HexTile, int>();
            public int moveUnion, strikeUnion;
            /// <summary>The move tiles each enemy's board reach was made from (null: worked out by the space read itself).</summary>
            public readonly Dictionary<Unit, HashSet<HexTile>> basePos = new Dictionary<Unit, HashSet<HexTile>>();
            /// <summary>An enemy's reach for an option against its reach on the board: tiles gained (+1) and lost (-1).</summary>
            public sealed class Diff { public Unit e; public readonly List<KeyValuePair<HexTile, int>> move = new List<KeyValuePair<HexTile, int>>(), strike = new List<KeyValuePair<HexTile, int>>(); }
            readonly Dictionary<HashSet<HexTile>, Diff> diffs = new Dictionary<HashSet<HexTile>, Diff>();
            /// <summary>Per enemy that moves and fires: how many of its board move tiles strike each tile.</summary>
            readonly Dictionary<Unit, Dictionary<HexTile, int>> strikesFrom = new Dictionary<Unit, Dictionary<HexTile, int>>();
            /// <summary>
            /// <paramref name="e"/> with move tiles <paramref name="pos"/> instead of its board ones. Its strike tiles are
            /// those in range of a move tile (SpaceFrom), so they change only around the move tiles gained and lost.
            /// </summary>
            public Diff DiffOf(Unit e, HashSet<HexTile> pos) {
                Diff d;
                if (diffs.TryGetValue(pos, out d) && d.e == e) return d;
                d = new Diff { e = e };
                HashSet<HexTile> b = basePos[e];
                foreach (HexTile t in pos) if (!b.Contains(t)) d.move.Add(new KeyValuePair<HexTile, int>(t, 1));
                foreach (HexTile t in b) if (!pos.Contains(t)) d.move.Add(new KeyValuePair<HexTile, int>(t, -1));
                if (e.Firepower > 0 && e.AttackRange > 0 && e.moveAndAttack && d.move.Count > 0) {
                    Dictionary<HexTile, int> from;
                    if (!strikesFrom.TryGetValue(e, out from)) {
                        strikesFrom[e] = from = new Dictionary<HexTile, int>();
                        foreach (HexTile p in b) foreach (HexTile r in AIPath.TilesInRangeShared(p, e.MinRange, e.AttackRange)) { int c; from.TryGetValue(r, out c); from[r] = c + 1; }
                    }
                    Dictionary<HexTile, int> change = new Dictionary<HexTile, int>();
                    foreach (KeyValuePair<HexTile, int> m in d.move)
                        foreach (HexTile r in AIPath.TilesInRangeShared(m.Key, e.MinRange, e.AttackRange)) { int c; change.TryGetValue(r, out c); change[r] = c + m.Value; }
                    foreach (KeyValuePair<HexTile, int> kv in change) {
                        if (kv.Value == 0) continue;
                        int c; from.TryGetValue(kv.Key, out c);
                        if (c > 0 && c + kv.Value <= 0) d.strike.Add(new KeyValuePair<HexTile, int>(kv.Key, -1));
                        else if (c <= 0 && c + kv.Value > 0) d.strike.Add(new KeyValuePair<HexTile, int>(kv.Key, 1));
                    }
                }
                if (diffs.Count > 8192) diffs.Clear();
                diffs[pos] = d;
                return d;
            }
        }
        static void ApplyDiff(TheirSpace.Diff d, int kind, Dictionary<HexTile, int[]> dKind, Dictionary<HexTile, int> dStrike, Stack<int[]> spare) {
            foreach (KeyValuePair<HexTile, int> kv in d.move) {
                int[] a; if (!dKind.TryGetValue(kv.Key, out a)) dKind[kv.Key] = a = spare.Count > 0 ? spare.Pop() : new int[Kinds];
                a[kind] += kv.Value;
            }
            foreach (KeyValuePair<HexTile, int> kv in d.strike) { int c; dStrike.TryGetValue(kv.Key, out c); dStrike[kv.Key] = c + kv.Value; }
        }
        [ThreadStatic] static TheirSpace theirSpace;
        [ThreadStatic] static Dictionary<HexTile, int[]> scratchDKind;
        [ThreadStatic] static Dictionary<HexTile, int> scratchDStrike, scratchMaskNow;
        [ThreadStatic] static Stack<int[]> scratchKindArrays;
        const int Kinds = 8;   // Locomotion values

        static TheirSpace TheirSpaceFor(AIMap map) {
            TheirSpace o = theirSpace;
            if (o != null && o.map == map && o.theater == Theater && o.version == map.SpaceVersion) return o;
            // Made only on the board as read (never while a unit is driven back for one option).
            if (knocked != null) return null;
            o = new TheirSpace { map = map, theater = Theater, version = map.SpaceVersion };
            foreach (Unit e in map.enemyUnits) {
                if (e == null || e.tile == null || e.Strength <= 0 || e.trasnporter != null || !In(e)) continue;
                HashSet<HexTile> pos = e.Firepower > 0 && e.CanAttack(e.tile) ? map.BaseReach(e, false) : null;
                HashSet<HexTile>[] sp = map.EnemySpace(e, pos);
                o.sets[e] = sp;
                o.basePos[e] = pos;
                int k = (int)e.locomotion;
                foreach (HexTile t in sp[0]) {
                    int[] a; if (!o.kinds.TryGetValue(t, out a)) o.kinds[t] = a = new int[Kinds];
                    a[k]++;
                    int m; o.mask.TryGetValue(t, out m); o.mask[t] = m | (1 << k);
                }
                foreach (HexTile t in sp[1]) { int c; o.strike.TryGetValue(t, out c); o.strike[t] = c + 1; }
            }
            o.moveUnion = o.mask.Count; o.strikeUnion = o.strike.Count;
            theirSpace = o;
            return o;
        }
        static void TallyChange(HashSet<HexTile>[] sp, int kind, int sign, Dictionary<HexTile, int[]> dKind, Dictionary<HexTile, int> dStrike, Stack<int[]> spare) {
            foreach (HexTile t in sp[0]) {
                int[] a; if (!dKind.TryGetValue(t, out a)) dKind[t] = a = spare.Count > 0 ? spare.Pop() : new int[Kinds];
                a[kind] += sign;
            }
            foreach (HexTile t in sp[1]) { int c; dStrike.TryGetValue(t, out c); dStrike[t] = c + sign; }
        }

        static void Space(Outcome w, Unit u, HexTile uAt, HexTile from, bool moving, AIMap map,
                          Dictionary<Unit, HashSet<HexTile>> positions, Dictionary<Unit, float> hp) {
            AIProfile prof = map.profile;
            // Scratch sets, reused call to call (this runs for every option of every unit: fresh
            // sets each time were a good part of the AI's garbage).
            HashSet<HexTile> ourMove = scratchOurMove, ourStrike = scratchOurStrike;
            ourMove.Clear(); ourStrike.Clear();
            Dictionary<Unit, HashSet<HexTile>> fireOf = scratchFireOf;
            fireOf.Clear();
            // The same counts from a per-board tally of everyone else, adjusted for this option.
            OwnSpace inc = OwnSpaceFor(u, map);
            int ourCount = 0;
            HashSet<HexTile>[] uSpace = null;
            Dictionary<Unit, HashSet<HexTile>[]> freshSpace = null;
            if (inc != null) {
                Func<HexTile, bool> counts = t => map.EnemyStrikeTurns(t) <= prof.enemyReachTurns;
                // Out of this option: units of the tally killed in the forecast, and those near a unit driven back (re-read).
                List<KeyValuePair<HashSet<HexTile>[], int>> changes = scratchChanges ?? (scratchChanges = new List<KeyValuePair<HashSet<HexTile>[], int>>());
                changes.Clear();
                foreach (KeyValuePair<Unit, HashSet<HexTile>[]> kv in inc.sets) {
                    Unit x = kv.Key;
                    bool dead = !hp.ContainsKey(x) || hp[x] <= 0f;
                    bool fresh = !dead && knocked != null && (x.tile.Distance(knockedFrom) <= x.moveRange + x.AttackRange + 1 || x.tile.Distance(knocked.tile) <= x.moveRange + x.AttackRange + 1);
                    if (!dead && !fresh) continue;
                    changes.Add(new KeyValuePair<HashSet<HexTile>[], int>(kv.Value, -1));
                    if (fresh) {
                        HashSet<HexTile>[] fs = AIMap.SpaceFrom(x, x.tile, null);
                        (freshSpace ?? (freshSpace = new Dictionary<Unit, HashSet<HexTile>[]>()))[x] = fs;
                        changes.Add(new KeyValuePair<HashSet<HexTile>[], int>(fs, 1));
                    }
                }
                if (u.tile != null && hp.ContainsKey(u) && hp[u] > 0f && u.trasnporter == null) {
                    uSpace = AIMap.SpaceFrom(u, uAt, null);
                    changes.Add(new KeyValuePair<HashSet<HexTile>[], int>(uSpace, 1));
                }
                ourCount = inc.union;
                Dictionary<HexTile, int>[] delta = { scratchDeltaMove ?? (scratchDeltaMove = new Dictionary<HexTile, int>()), scratchDeltaStrike ?? (scratchDeltaStrike = new Dictionary<HexTile, int>()) };
                delta[0].Clear(); delta[1].Clear();
                foreach (KeyValuePair<HashSet<HexTile>[], int> ch in changes)
                    for (int k = 0; k < 2; k++)
                        foreach (HexTile t in ch.Key[k]) {
                            int d0; delta[k].TryGetValue(t, out d0); delta[k][t] = d0 + ch.Value;
                        }
                for (int k = 0; k < 2; k++)
                    foreach (KeyValuePair<HexTile, int> kv in delta[k]) {
                        if (kv.Value == 0 || !counts(kv.Key)) continue;
                        int b; inc.count[k].TryGetValue(kv.Key, out b);
                        bool was = b > 0, now = b + kv.Value > 0;
                        if (was && !now) ourCount--; else if (!was && now) ourCount++;
                    }
            }
            foreach (Unit x in map.ownUnits) {
                if (inc != null) break;
                if (x == null || x.tile == null || !hp.ContainsKey(x) || hp[x] <= 0f || x.trasnporter != null || (x != u && !In(x))) continue;
                // Near a unit driven back, reach is re-run on this board (the cached read is from before).
                bool fresh = knocked != null && (x.tile.Distance(knockedFrom) <= x.moveRange + x.AttackRange + 1 || x.tile.Distance(knocked.tile) <= x.moveRange + x.AttackRange + 1);
                HashSet<HexTile>[] s = x == u ? AIMap.SpaceFrom(u, uAt, null) : fresh ? AIMap.SpaceFrom(x, x.tile, null) : map.SpaceOf(x);
                ourMove.UnionWith(s[0]);
                ourStrike.UnionWith(s[1]);
                if (x.Firepower > 0 && x.Hub == null) fireOf[x] = s[1];
            }
            // Where the enemy could move and strike next turn: a per-board tally of every enemy, changed only for the
            // enemies whose reach this option changes (or that it destroys). (Which kinds of enemy could move onto each
            // tile, as locomotion bits; a tile is in their move space when any kind can.)
            TheirSpace ts = TheirSpaceFor(map);
            Dictionary<HexTile, int> maskNow = scratchMaskNow ?? (scratchMaskNow = new Dictionary<HexTile, int>());
            maskNow.Clear();
            int theirMoveCount = 0, theirStrikeCount = 0;
            HashSet<HexTile> theirMove = null, theirStrike = null;
            Dictionary<HexTile, int> moveKinds = null;
            if (ts != null) {
                Dictionary<HexTile, int[]> dKind = scratchDKind ?? (scratchDKind = new Dictionary<HexTile, int[]>());
                Dictionary<HexTile, int> dStrike = scratchDStrike ?? (scratchDStrike = new Dictionary<HexTile, int>());
                Stack<int[]> spare = scratchKindArrays ?? (scratchKindArrays = new Stack<int[]>());
                foreach (int[] a in dKind.Values) { System.Array.Clear(a, 0, a.Length); spare.Push(a); }
                dKind.Clear(); dStrike.Clear();
                int seen = 0;
                foreach (Unit e in map.enemyUnits) {
                    if (e == null || e.tile == null || e.trasnporter != null || !In(e)) continue;
                    HashSet<HexTile>[] b;
                    bool inBase = ts.sets.TryGetValue(e, out b);
                    if (inBase) seen++;
                    HashSet<HexTile>[] now = null;
                    if (hp.ContainsKey(e) && hp[e] > 0f) {
                        HashSet<HexTile> pos;
                        positions.TryGetValue(e, out pos);
                        // Driven back (or beside one that is) for this option only: worked out here, never from or into the cache.
                        bool knockedHere = knocked != null && (e == knocked || e.tile.Distance(knockedFrom) <= e.moveRange + 1 || e.tile.Distance(knocked.tile) <= e.moveRange + 1);
                        HashSet<HexTile> basePos;
                        if (inBase && !knockedHere && pos != null && ts.basePos.TryGetValue(e, out basePos) && basePos != null) {
                            // Other move tiles than on the board: what they add and take away, from the board's tally.
                            if (!ReferenceEquals(pos, basePos)) ApplyDiff(ts.DiffOf(e, pos), (int)e.locomotion, dKind, dStrike, spare);
                            continue;
                        }
                        now = knockedHere ? AIMap.SpaceFrom(e, e.tile, pos) : map.EnemySpace(e, pos);
                    }
                    if (inBase && ReferenceEquals(now, b)) continue;
                    if (inBase) TallyChange(b, (int)e.locomotion, -1, dKind, dStrike, spare);
                    if (now != null) TallyChange(now, (int)e.locomotion, 1, dKind, dStrike, spare);
                }
                if (seen < ts.sets.Count)
                    foreach (KeyValuePair<Unit, HashSet<HexTile>[]> kv in ts.sets)
                        if (!map.enemyUnits.Contains(kv.Key) || kv.Key.tile == null || kv.Key.trasnporter != null)
                            TallyChange(kv.Value, (int)kv.Key.locomotion, -1, dKind, dStrike, spare);
                theirMoveCount = ts.moveUnion; theirStrikeCount = ts.strikeUnion;
                foreach (KeyValuePair<HexTile, int[]> kv in dKind) {
                    int[] bc; ts.kinds.TryGetValue(kv.Key, out bc);
                    int was = 0, m = 0;
                    for (int i = 0; i < kv.Value.Length; i++) {
                        int c = bc != null ? bc[i] : 0;
                        if (c > 0) was |= 1 << i;
                        if (c + kv.Value[i] > 0) m |= 1 << i;
                    }
                    maskNow[kv.Key] = m;
                    if (was != 0 && m == 0) theirMoveCount--; else if (was == 0 && m != 0) theirMoveCount++;
                }
                foreach (KeyValuePair<HexTile, int> kv in dStrike) {
                    if (kv.Value == 0) continue;
                    int c; ts.strike.TryGetValue(kv.Key, out c);
                    if (c > 0 && c + kv.Value <= 0) theirStrikeCount--; else if (c <= 0 && c + kv.Value > 0) theirStrikeCount++;
                }
            } else {
                theirMove = scratchTheirMove; theirStrike = scratchTheirStrike;
                theirMove.Clear(); theirStrike.Clear();
                moveKinds = scratchMoveKinds;
                moveKinds.Clear();
                foreach (Unit e in map.enemyUnits) {
                    if (e == null || e.tile == null || !hp.ContainsKey(e) || hp[e] <= 0f || e.trasnporter != null || !In(e)) continue;
                    HashSet<HexTile> pos;
                    positions.TryGetValue(e, out pos);
                    bool knockedHere = knocked != null && (e == knocked || e.tile.Distance(knockedFrom) <= e.moveRange + 1 || e.tile.Distance(knocked.tile) <= e.moveRange + 1);
                    HashSet<HexTile>[] sp = knockedHere ? AIMap.SpaceFrom(e, e.tile, pos) : map.EnemySpace(e, pos);
                    theirMove.UnionWith(sp[0]);
                    theirStrike.UnionWith(sp[1]);
                    int bit = 1 << (int)e.locomotion;
                    foreach (HexTile t in sp[0]) { int m; moveKinds.TryGetValue(t, out m); moveKinds[t] = m | bit; }
                }
                theirMoveCount = theirMove.Count; theirStrikeCount = theirStrike.Count;
            }
            if (AIMap.Verify && ts != null) {
                // The tally against every enemy's reach worked out afresh.
                HashSet<HexTile> vm = new HashSet<HexTile>(), vs = new HashSet<HexTile>();
                foreach (Unit e in map.enemyUnits) {
                    if (e == null || e.tile == null || !hp.ContainsKey(e) || hp[e] <= 0f || e.trasnporter != null || !In(e)) continue;
                    HashSet<HexTile> pos; positions.TryGetValue(e, out pos);
                    bool knockedHere = knocked != null && (e == knocked || e.tile.Distance(knockedFrom) <= e.moveRange + 1 || e.tile.Distance(knocked.tile) <= e.moveRange + 1);
                    HashSet<HexTile>[] sp = knockedHere || pos != null ? AIMap.SpaceFrom(e, e.tile, pos) : map.EnemySpace(e, pos);
                    vm.UnionWith(sp[0]); vs.UnionWith(sp[1]);
                }
                AIMap.CountCheck("enemy space tally", vm.Count != theirMoveCount || vs.Count != theirStrikeCount);
            }
            Func<HexTile, int> kindsAt = t => {
                int m;
                if (ts == null) return moveKinds.TryGetValue(t, out m) ? m : 0;
                return maskNow.TryGetValue(t, out m) || ts.mask.TryGetValue(t, out m) ? m : 0;
            };
            // A gun covers a tile only for the enemies it can fire on: an anti-air battery (range 7, aircraft
            // only) earned no man's land for every tile of ground an enemy tank could drive to, and rolled
            // forward into the enemy's guns for it (Korea: a missile truck took a forecast 4-point hit for
            // 78 tiles of ground it cannot shoot).
            Func<Unit, HexTile, bool> covers = (x, t) => {
                return (kindsAt(t) & AttackKinds(x)) != 0;
            };
            // Artillery's zone of control: every tile the enemy could move to next turn that this
            // gun will cover from where it ends up. It cannot move and fire, so where it stands now
            // is where it shoots from next turn. Inside enemy guns' range is already priced by the
            // reply; outside it, this pulls the battery as close as it can get — no man's land, held.
            if (prof.artilleryCoverValue > 0f && !u.moveAndAttack && u.AttackRange >= 2 && u.Firepower > 0 && hp[u] > 0f) {
                foreach (HexTile t in AIPath.TilesInRangeShared(uAt, u.MinRange, u.AttackRange)) if (covers(u, t)) w.gunCover++;
                w.score += w.gunCover * prof.artilleryCoverValue;
            }
            // Mutual cover: every tile next to one of our units that the enemy could move onto next
            // turn (where it would stand to hit that unit) is covered if another of our units could
            // strike it next turn, and exposed if none could. Covered tiles count +coverTileValue,
            // exposed ones -coverTileValue: keep within reach of each other near the enemy.
            if (prof.coverTileValue > 0f) {
                foreach (Unit f in map.ownUnits) {
                    if (f == null || f.tile == null || !hp.ContainsKey(f) || hp[f] <= 0f || f.trasnporter != null || !GameController.Targetable(f)) continue;
                    HexTile fAt = f == u ? uAt : f.tile;
                    foreach (HexTile n in fAt.neighbors) {
                        if (n == null || kindsAt(n) == 0) continue;
                        bool covered = false;
                        if (inc != null) {
                            // The tally's units that strike n (alive, not re-read), a re-read one by its fresh reach, and ours.
                            List<Unit> by;
                            if (inc.coverers.TryGetValue(n, out by))
                                foreach (Unit x in by) {
                                    if (x == f || !hp.ContainsKey(x) || hp[x] <= 0f || (freshSpace != null && freshSpace.ContainsKey(x))) continue;
                                    if (covers(x, n)) { covered = true; break; }
                                }
                            if (!covered && freshSpace != null)
                                foreach (KeyValuePair<Unit, HashSet<HexTile>[]> kv in freshSpace)
                                    if (kv.Key != f && kv.Key.Firepower > 0 && kv.Key.Hub == null && kv.Value[1].Contains(n) && (covers(kv.Key, n))) { covered = true; break; }
                            if (!covered && uSpace != null && u != f && u.Firepower > 0 && u.Hub == null && uSpace[1].Contains(n) && (covers(u, n))) covered = true;
                        } else
                        foreach (KeyValuePair<Unit, HashSet<HexTile>> kv in fireOf) if (kv.Key != f && kv.Value.Contains(n) && (covers(kv.Key, n))) { covered = true; break; }
                        if (covered) w.covered++; else w.exposed++;
                    }
                }
                w.score += (w.covered - w.exposed) * prof.coverTileValue;
            }
            if (inc != null) w.ourSpace = ourCount;
            else {
                ourMove.RemoveWhere(t => map.EnemyStrikeTurns(t) > prof.enemyReachTurns);
                ourStrike.RemoveWhere(t => map.EnemyStrikeTurns(t) > prof.enemyReachTurns);
                w.ourSpace = ourMove.Count + ourStrike.Count;
            }
            w.theirSpace = theirMoveCount + theirStrikeCount;

            // Enemy supply with our unit on its new tile — re-solved only where it could change
            // anything: in or beside their supply. Supply is checked at the start of their turn,
            // before they move, so their units count where they stand now.
            SupplyNetwork.Result after = map.theirSupply;
            // supplyForecastValue: also re-solved without an enemy supply unit our shot destroys.
            Unit deadHub = null;
            bool near = moving && map.DistanceToTheirSupply(uAt) <= 1;
            if ((prof.spaceSupplyValue > 0f || prof.enemyUnsuppliedValue > 0f) && (near || deadHub != null)) {
                Unit was = uAt.occupier;
                if (moving) { from.occupier = null; uAt.occupier = u; }
                try {
                    after = new SupplyNetwork.Result();
                    foreach (Player o in map.enemyPlayers) {
                        SupplyNetwork.Result r = deadHub != null && deadHub.owner == o
                            ? SupplyNetwork.SolveWithout(o, deadHub.Hub)
                            : SupplyNetwork.SolveMoved(o, new Dictionary<SupplyPoint, HexTile>());
                        foreach (KeyValuePair<HexTile, int> kv in r.depth)
                            if (kv.Value > after.DepthAt(kv.Key)) after.depth[kv.Key] = kv.Value;
                    }
                    w.supplyCut = Mathf.Max(0, map.theirSupply.depth.Count - after.depth.Count);
                } finally { if (moving) { uAt.occupier = was; from.occupier = u; } }
                // Enemy units in supply now and out of it at the start of their turn (when supply
                // is checked, before they move): forced to leave the fight or wither.
            }
            foreach (Unit e in map.enemyUnits) {
                if (e == null || e.tile == null || !hp.ContainsKey(e) || hp[e] <= 0f || IsHQ(e)) continue;
                if (after.DepthAt(e.tile) <= 0) w.enemyUnsupplied++;
            }
            w.space = (w.ourSpace - w.theirSpace) * prof.spaceTileValue + w.supplyCut * prof.spaceSupplyValue
                    + w.enemyUnsupplied * prof.enemyUnsuppliedValue;
            w.score += w.space;
        }

        /// <summary>
        /// Can our units that have not acted yet this turn finish <paramref name="target"/> at
        /// <paramref name="left"/> strength? Hex reach (move + range), strongest first.
        /// </summary>
        public static bool CanFinish(Unit target, float left, Unit except, AIMap map, out string by) {
            return CanFinish(target, left, except, except != null ? except.tile : null, map, out by);
        }

        /// <summary>
        /// Can our units still to act this turn finish <paramref name="target"/> at <paramref name="left"/>?
        /// Each needs a real attack: a firing tile it can reach this turn by its own movement, free
        /// (not <paramref name="exceptAt"/>, where the acting unit will stand, and not one another
        /// finisher has taken), or its own tile if it is already in range. Strongest blows first.
        /// </summary>
        public static bool CanFinish(Unit target, float left, Unit except, HexTile exceptAt, AIMap map, out string by) {
            by = "";
            if (target == null || target.tile == null) return false;
            List<KeyValuePair<Unit, List<HexTile>>> finishers = new List<KeyValuePair<Unit, List<HexTile>>>();
            Dictionary<Unit, float> blow = new Dictionary<Unit, float>();
            foreach (Unit x in map.ownUnits) {
                if (x == null || x == except || x.tile == null || !x.active || x.Firepower <= 0) continue;
                if (x.Hub != null || x.trasnporter != null || !x.CanAttack(x.tile)) continue;
                float dmg = Unit.calculateDamage(x, target, target.tile, 0);
                if (dmg <= 0f) continue;
                List<HexTile> options = new List<HexTile>();
                if (CombatMath.InFireRange(x, x.tile, target.tile, target)) options.Add(x.tile);
                if (x.moveAndAttack) {
                    MoveField f = map.ReachThisTurn(x);
                    List<HexTile> ring = AIPath.TilesInRangeSorted(target.tile, x.MinRange, x.AttackRange);
                    foreach (HexTile r in ring) {
                        if (r == exceptAt || r == x.tile || !CombatMath.LineOfFire(x, r, target.tile, target)) continue;
                        if (f.ReachableThisTurn(r) && AIPath.CanFinishTurnOn(x, r)) options.Add(r);
                    }
                }
                if (options.Count == 0) continue;
                blow[x] = dmg;
                finishers.Add(new KeyValuePair<Unit, List<HexTile>>(x, options));
            }
            finishers.Sort((p1, p2) => {
                int c = blow[p2.Key].CompareTo(blow[p1.Key]);
                return c != 0 ? c : AIMap.CompareUnits(p1.Key, p2.Key);
            });
            float sum = 0f;
            HashSet<HexTile> claimed = new HashSet<HexTile>();
            foreach (KeyValuePair<Unit, List<HexTile>> f in finishers) {
                HexTile pick = null;
                foreach (HexTile r in f.Value) if (!claimed.Contains(r)) { pick = r; break; }
                if (pick == null) continue;
                // Its own tile is not a claim on anyone else's space.
                if (pick != f.Key.tile) claimed.Add(pick);
                sum += blow[f.Key];
                by += (by.Length > 0 ? "+" : "") + f.Key.name;
                if (sum >= left) return true;
            }
            return false;
        }

        /// <summary>Material per strength point; HQs at their (deliberately enormous) cost.</summary>
        internal static float Value(Unit x) {
            float m;
            return Roles != null && x != null && Roles.TryGetValue(x, out m) ? AIScore.Worth(x) * m : AIScore.Worth(x);
        }

        /// <summary>
        /// Each unit's worth in the forecast times what it does for its side against the other
        /// (RoleWorth), set for the turn by AIPlayer (null: price alone). Every Think may run on its own thread.
        /// </summary>
        [ThreadStatic] public static Dictionary<Unit, float> Roles;

        /// <summary>
        /// What each unit on the board does for its side, against what the other side fields, as a multiplier on its
        /// price (roleWorthMin..roleWorthMax): the damage it can do to each enemy unit, in that unit's worth, weighted
        /// by how little else on its side can hurt that unit (as production weighs a purchase, AIProduction.Scarcity),
        /// per point of its own worth, against its side's average. An anti-air battery with the enemy's aircraft to
        /// shoot and nothing else that can is worth more than its price; a grunt among many, less. Units that do not
        /// fight (supply, transports): 1.
        /// </summary>
        public static Dictionary<Unit, float> RoleWorth(AIMap map, AIProfile p) {
            Dictionary<Unit, float> r = new Dictionary<Unit, float>();
            RoleSide(map.ownUnits, map.enemyUnits, p, r);
            RoleSide(map.enemyUnits, map.ownUnits, p, r);
            return r;
        }

        static void RoleSide(List<Unit> side, List<Unit> foes, AIProfile p, Dictionary<Unit, float> into) {
            Func<Unit, bool> fights = x => x != null && x.tile != null && x.Strength > 0 && x.Firepower > 0 && x.Hub == null;
            float k = Mathf.Max(0.01f, p.productionCounterUnits);
            Dictionary<Unit, float> need = new Dictionary<Unit, float>();
            foreach (Unit e in foes) {
                if (e == null || e.tile == null || e.Strength <= 0) continue;
                float cover = 0f;
                foreach (Unit a in side) if (fights(a)) cover += Mathf.Min(e.Strength, Unit.calculateDamage(a, e, e.tile, 0)) / 6f;
                need[e] = 1f / (1f + cover / k);
            }
            Dictionary<Unit, float> ratio = new Dictionary<Unit, float>();
            float sum = 0f; int n = 0;
            foreach (Unit a in side) {
                if (!fights(a)) continue;
                float done = 0f;
                foreach (KeyValuePair<Unit, float> kv in need) done += Mathf.Min(kv.Key.Strength, Unit.calculateDamage(a, kv.Key, kv.Key.tile, 0)) * AIScore.Worth(kv.Key) * kv.Value;
                float x = done / (AIScore.Worth(a) * 6f);
                ratio[a] = x; sum += x; n++;
            }
            float mean = n > 0 ? sum / n : 0f;
            foreach (Unit a in side) {
                if (a == null) continue;
                float x;
                into[a] = mean > 0f && ratio.TryGetValue(a, out x) ? Mathf.Clamp(x / mean, p.roleWorthMin, p.roleWorthMax) : 1f;
            }
        }

        /// <summary>
        /// Could <paramref name="x"/> standing on <paramref name="xAt"/> strike <paramref name="d"/> on
        /// <paramref name="dAt"/> next turn (hex reach: move + range), and for how much each way.
        /// The firing tile is approximated by the defender's neighbour nearest the attacker.
        /// </summary>
        internal static bool InReach(Unit x, HexTile xAt, HexTile dAt, out int dmg, out int back, int xHp, Unit d, int dHp) {
            dmg = 0; back = 0;
            int dist = xAt.Distance(dAt);
            int reach = (x.moveAndAttack ? x.moveRange : 0) + x.AttackRange;
            if (dist > reach || (!x.moveAndAttack && dist <= x.MinRange)) return false;
            HexTile fire = xAt;
            if (x.moveAndAttack && dist > x.AttackRange) {
                fire = null;
                foreach (HexTile n in dAt.neighbors) if (n != null && (fire == null || n.Distance(xAt) < fire.Distance(xAt))) fire = n;
                if (x.AttackRange > 1 || fire == null) fire = xAt;   // ranged: shot from range, no retaliation
            }
            CombatMath.Exchange(x, xHp, fire, d, dHp, dAt, out dmg, out back);
            return dmg > 0;
        }

        /// <summary>
        /// What our next turn could cost enemy <paramref name="e"/> (at <paramref name="eHp"/>) standing on
        /// <paramref name="tile"/>: every blow our surviving units could land there (hex reach),
        /// biggest first at weights 1, 1/2, 1/4 …, capped at its strength, plus the death premium
        /// if that would destroy it. In gold.
        /// </summary>
        internal struct Striker { public Unit x; public HexTile at; public int hp, reach; }
        /// <summary>Our units Exposure counts, where they stand and at what strength (for many Exposure looks on one board).</summary>
        internal static List<Striker> Strikers(AIMap map, Dictionary<Unit, float> hp, Func<Unit, HexTile> posOf, List<Striker> into) {
            into.Clear();
            foreach (Unit x in map.ownUnits) {
                if (x == null || !hp.ContainsKey(x) || hp[x] <= 0f || x.Firepower <= 0 || IsHQ(x)) continue;
                HexTile xAt = posOf(x);
                if (xAt == null) continue;
                into.Add(new Striker { x = x, at = xAt, hp = Hp(hp[x]), reach = (x.moveAndAttack ? x.moveRange : 0) + x.AttackRange });
            }
            return into;
        }
        /// <summary>Exposure, from <see cref="Strikers"/>.</summary>
        internal static float Exposure(Unit e, float eHp, HexTile tile, AIMap map, List<Striker> strikers) {
            if (eHp <= 0f || tile == null || !GameController.Targetable(e)) return 0f;
            float[] blows = scratchBlows != null && scratchBlows.Length >= strikers.Count ? scratchBlows : (scratchBlows = new float[Mathf.Max(16, strikers.Count)]);
            int n = 0, eh = Hp(eHp);
            for (int i = 0; i < strikers.Count; i++) {
                Striker s = strikers[i];
                if (s.at.Distance(tile) > s.reach) continue;
                int dmg, back;
                if (!InReach(s.x, s.at, tile, out dmg, out back, s.hp, e, eh)) continue;
                // Kept biggest first.
                int j = n++;
                while (j > 0 && blows[j - 1] < dmg) { blows[j] = blows[j - 1]; j--; }
                blows[j] = dmg;
            }
            float sum = 0f, w = 1f;
            for (int i = 0; i < n; i++) { sum += blows[i] * w; w *= 0.5f; }
            return Mathf.Min(sum, eHp) * Value(e) + (sum >= eHp ? map.profile.deathPremium * Value(e) : 0f);
        }
        [ThreadStatic] static float[] scratchBlows;
        [ThreadStatic] static List<Striker> scratchStrikers, scratchOurs, scratchTheirs;

        internal static float Exposure(Unit e, float eHp, HexTile tile, AIMap map, Dictionary<Unit, float> hp, Func<Unit, HexTile> posOf) {
            if (eHp <= 0f || tile == null || !GameController.Targetable(e)) return 0f;
            List<float> blows = new List<float>();
            foreach (Unit x in map.ownUnits) {
                if (x == null || !hp.ContainsKey(x) || hp[x] <= 0f || x.Firepower <= 0 || IsHQ(x)) continue;
                HexTile xAt = posOf(x);
                if (xAt == null) continue;
                int dmg, back;
                if (InReach(x, xAt, tile, out dmg, out back, Hp(hp[x]), e, Hp(eHp))) blows.Add(dmg);
            }
            blows.Sort((a, b) => b.CompareTo(a));
            float sum = 0f, w = 1f;
            foreach (float b in blows) { sum += b * w; w *= 0.5f; }
            return Mathf.Min(sum, eHp) * Value(e) + (sum >= eHp ? map.profile.deathPremium * Value(e) : 0f);
        }

        /// <summary>Simulated strength as the whole number the game's damage rules use.</summary>
        internal static int Hp(float h) { return h <= 0f ? 0 : Mathf.Max(1, Mathf.RoundToInt(h)); }

        internal static bool IsHQ(Unit x) {
            SupplyPoint sp = x != null ? x.Hub : null;
            return sp != null && sp.producer;
        }

        /// <summary>The farthest of <paramref name="pos"/> from <paramref name="from"/> (hex distance), worked out once per set.</summary>
        static int FarthestFrom(HexTile from, HashSet<HexTile> pos) {
            if (pos == null) return 0;
            Dictionary<HashSet<HexTile>, KeyValuePair<HexTile, int>> c = farthest ?? (farthest = new Dictionary<HashSet<HexTile>, KeyValuePair<HexTile, int>>());
            KeyValuePair<HexTile, int> kv;
            if (c.TryGetValue(pos, out kv) && kv.Key == from) return kv.Value;
            int far = 0;
            foreach (HexTile t in pos) { int d = from.Distance(t); if (d > far) far = d; }
            if (c.Count > 4096) c.Clear();
            c[pos] = new KeyValuePair<HexTile, int>(from, far);
            return far;
        }
        [ThreadStatic] static Dictionary<HashSet<HexTile>, KeyValuePair<HexTile, int>> farthest;

        internal static HexTile FiringTile(Unit e, HexTile target, HashSet<HexTile> pos, HashSet<HexTile> taken) {
            if (!e.moveAndAttack) {
                int d = e.tile.Distance(target);
                return d <= e.AttackRange && d > e.MinRange ? e.tile : null;
            }
            List<HexTile> ring = AIPath.TilesInRangeSorted(target, e.MinRange, e.AttackRange);
            if (ring.Contains(e.tile) && (!taken.Contains(e.tile) || e.tile.occupier == e) && CombatMath.LineOfFire(e, e.tile, target, target.occupier)) return e.tile;
            foreach (HexTile r in ring) if (pos.Contains(r) && !taken.Contains(r) && CombatMath.LineOfFire(e, r, target, target.occupier)) return r;
            return null;
        }

        struct ExposureKey : IEquatable<ExposureKey> {
            public HexTile t; public float hp;
            public bool Equals(ExposureKey o) { return ReferenceEquals(t, o.t) && hp == o.hp; }
            public override bool Equals(object o) { return o is ExposureKey && Equals((ExposureKey)o); }
            public override int GetHashCode() { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(t) * 31 + hp.GetHashCode(); }
        }

        static bool NearAny(Unit e, HashSet<Unit> gone, HexTile uAt) {
            foreach (Unit g in gone) {
                HexTile t = g.tile != null ? g.tile : uAt;
                if (t != null && e.tile.Distance(t) <= e.moveRange + 1) return true;
            }
            return false;
        }

        /// <summary>
        /// Tiles <paramref name="e"/> could fire from this turn, with our acting unit moved to
        /// <paramref name="uAt"/> and our units in <paramref name="gone"/> off the board. Tiles held by
        /// its own side count: they pass through each other and can make room.
        /// </summary>
        static readonly HashSet<Unit> NoneGone = new HashSet<Unit>();

        /// <summary>
        /// Would emptying <paramref name="vacated"/> (and the tiles of <paramref name="gone"/>) and
        /// filling <paramref name="filled"/> leave <paramref name="e"/>'s reach <paramref name="reach"/>
        /// as it is? Movement has no zone of control: a tile matters only if the enemy could stand
        /// on it (filled) or step into it from somewhere it can reach (vacated).
        /// </summary>
        static bool Unaffected(HashSet<HexTile> reach, Unit e, HexTile vacated, HexTile filled, HashSet<Unit> gone, Unit u, HexTile uAt) {
            if (filled != null && (reach.Contains(filled) || filled == e.tile)) return false;
            if (vacated != null && Touches(reach, e, vacated)) return false;
            foreach (Unit g in gone) {
                HexTile t = g == u ? uAt : g.tile;
                if (t != null && Touches(reach, e, t)) return false;
            }
            return true;
        }

        static bool Touches(HashSet<HexTile> reach, Unit e, HexTile t) {
            if (reach.Contains(t) || t == e.tile) return true;
            foreach (HexTile n in t.neighbors) if (n != null && (reach.Contains(n) || n == e.tile)) return true;
            return false;
        }

        /// <summary>Where <paramref name="e"/> could go with our <paramref name="u"/> off <paramref name="from"/> (and on no other tile), once per board read.</summary>
        static HashSet<HexTile> VacatedReach(Unit e, Unit u, HexTile from, AIMap map) {
            VacatedKey k = vacatedKey;
            if (vacated == null || k.map != map || k.version != map.SpaceVersion || k.u != u || k.from != from) {
                vacated = new Dictionary<Unit, HashSet<HexTile>>();
                vacatedKey = new VacatedKey { map = map, version = map.SpaceVersion, u = u, from = from };
            }
            HashSet<HexTile> r;
            if (vacated.TryGetValue(e, out r)) return r;
            Unit was = from.occupier;
            try { if (was == u) from.occupier = null; r = Positions(e, false); }
            finally { from.occupier = was; }
            vacated[e] = r;
            return r;
        }
        struct VacatedKey { public AIMap map; public int version; public Unit u; public HexTile from; }
        [ThreadStatic] static VacatedKey vacatedKey;
        [ThreadStatic] static Dictionary<Unit, HashSet<HexTile>> vacated;

        /// <summary>
        /// PositionsOnBoard, remembered for the board read (per thread): where <paramref name="e"/> could go depends only
        /// on the tiles emptied near it (the one our unit leaves, those of our units destroyed) and on the tile our unit
        /// takes, if that is one it could stand on. The same few of our units fall in most options of a decision, so most
        /// forecasts ask for a reach already worked out. (AIVERIFY checks every remembered one against a fresh one.)
        /// </summary>
        static HashSet<HexTile> ReachAfter(Unit e, Unit u, HexTile from, HexTile uAt, bool moving, Unit stopWas, HashSet<Unit> gone, AIMap map) {
            // Its field on the board as read, repaired for each board below.
            MoveField before = BaseField(e, map);
            // A unit driven back stands elsewhere for this option only: nothing remembered from or for that board.
            if (knocked != null) return PositionsOnBoard(e, u, from, uAt, moving, stopWas, gone, false, e == knocked ? null : before);
            if (reachMemo == null || reachMemoMap != map || reachMemoVersion != map.SpaceVersion) {
                reachMemo = new Dictionary<ReachKey, HashSet<HexTile>>();
                reachMemoMap = map; reachMemoVersion = map.SpaceVersion;
            }
            // The board PositionsOnBoard makes: tiles emptied, and the tile our unit fills (unless it is destroyed there).
            int near = e.moveRange + 1;
            ReachKey k = new ReachKey { e = e };
            HexTile filled = moving ? uAt : null;
            if (moving && e.tile.Distance(from) <= near) k.Add(from);
            foreach (Unit g in gone) {
                HexTile t = g == u ? uAt : g.tile;
                if (t == null) continue;
                Unit occ = moving && t == from ? null : moving && t == uAt ? u : t.occupier;
                if (occ != g) continue;
                if (moving && t == uAt) filled = null;
                if (e.tile.Distance(t) <= near) k.Add(t);
            }
            if (k.overflow) return PositionsOnBoard(e, u, from, uAt, moving, stopWas, gone, false, before);
            // With nothing of ours on the tile it takes: enough unless that tile is one the enemy could stand on.
            HashSet<HexTile> r0;
            if (!reachMemo.TryGetValue(k, out r0)) {
                if (filled == null) r0 = PositionsOnBoard(e, u, from, uAt, moving, stopWas, gone, false, before);
                else {
                    // (Our unit off the board for this one: it has left its tile and stands on no other.)
                    HashSet<Unit> g2 = new HashSet<Unit>(gone); g2.Add(u);
                    r0 = PositionsOnBoard(e, u, from, uAt, moving, stopWas, g2, false, before);
                }
                reachMemo[k] = r0;
            } else if (AIMap.Verify && filled == null) AIMap.CountCheck("reach after losses", !PositionsOnBoard(e, u, from, uAt, moving, stopWas, gone, false).SetEquals(r0));
            if (filled == null || (!r0.Contains(filled) && filled != e.tile)) {
                if (AIMap.Verify && filled != null) AIMap.CountCheck("reach after losses", !PositionsOnBoard(e, u, from, uAt, moving, stopWas, gone, false).SetEquals(r0));
                return r0;
            }
            k.filled = filled;
            HashSet<HexTile> r1;
            if (!reachMemo.TryGetValue(k, out r1)) { r1 = PositionsOnBoard(e, u, from, uAt, moving, stopWas, gone, false, before); reachMemo[k] = r1; }
            else if (AIMap.Verify) AIMap.CountCheck("reach after losses", !PositionsOnBoard(e, u, from, uAt, moving, stopWas, gone, false).SetEquals(r1));
            return r1;
        }
        /// <summary>An enemy unit, up to four emptied tiles near it (in board order) and the tile filled, if it matters.</summary>
        struct ReachKey : IEquatable<ReachKey> {
            public Unit e; public HexTile a, b, c, d, filled; public bool overflow;
            public void Add(HexTile t) {
                if (ReferenceEquals(t, a) || ReferenceEquals(t, b) || ReferenceEquals(t, c) || ReferenceEquals(t, d)) return;
                // Kept in board order, so the same tiles in any order make the same key.
                if ((object)a == null || CombatMath.CompareTiles(t, a) < 0) { HexTile x = a; a = t; t = x; }
                if ((object)t == null) return;
                if ((object)b == null || CombatMath.CompareTiles(t, b) < 0) { HexTile x = b; b = t; t = x; }
                if ((object)t == null) return;
                if ((object)c == null || CombatMath.CompareTiles(t, c) < 0) { HexTile x = c; c = t; t = x; }
                if ((object)t == null) return;
                if ((object)d == null || CombatMath.CompareTiles(t, d) < 0) { HexTile x = d; d = t; t = x; }
                if ((object)t != null) overflow = true;
            }
            public bool Equals(ReachKey o) { return ReferenceEquals(e, o.e) && ReferenceEquals(a, o.a) && ReferenceEquals(b, o.b) && ReferenceEquals(c, o.c) && ReferenceEquals(d, o.d) && ReferenceEquals(filled, o.filled); }
            public override bool Equals(object o) { return o is ReachKey && Equals((ReachKey)o); }
            public override int GetHashCode() {
                unchecked {
                    int h = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e);
                    h = h * 31 + ((object)a != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a) : 0);
                    h = h * 31 + ((object)b != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(b) : 0);
                    h = h * 31 + ((object)c != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c) : 0);
                    h = h * 31 + ((object)d != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(d) : 0);
                    h = h * 31 + ((object)filled != null ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(filled) : 0);
                    return h;
                }
            }
        }
        [ThreadStatic] static Dictionary<ReachKey, HashSet<HexTile>> reachMemo;
        [ThreadStatic] static AIMap reachMemoMap;
        [ThreadStatic] static int reachMemoVersion;

        static HashSet<HexTile> PositionsOnBoard(Unit e, Unit u, HexTile from, HexTile uAt, bool moving, Unit stopWas, HashSet<Unit> gone, bool ownSideBlocks = false) {
            return PositionsOnBoard(e, u, from, uAt, moving, stopWas, gone, ownSideBlocks, null);
        }
        /// <param name="before">e's field on the board as read (BaseField), to repair rather than search afresh: the board
        /// here differs from that one only on the tiles changed here and, with a unit driven back, the two it moved between.</param>
        static HashSet<HexTile> PositionsOnBoard(Unit e, Unit u, HexTile from, HexTile uAt, bool moving, Unit stopWas, HashSet<Unit> gone, bool ownSideBlocks, MoveField before) {
            Dictionary<HexTile, Unit> restore = new Dictionary<HexTile, Unit>();
            try {
                if (moving) { restore[from] = from.occupier; restore[uAt] = uAt.occupier; from.occupier = null; uAt.occupier = u; }
                foreach (Unit g in gone) {
                    HexTile t = g == u ? uAt : g.tile;
                    if (t == null || t.occupier != g) continue;
                    if (!restore.ContainsKey(t)) restore[t] = t.occupier;
                    t.occupier = null;
                }
                if (before != null) {
                    List<HexTile> changed = new List<HexTile>(restore.Keys);
                    if (knocked != null) { changed.Add(knockedFrom); changed.Add(knocked.tile); }
                    MoveField f = AIPath.RepairThisTurn(before, e, changed);
                    HashSet<HexTile> r;
                    try { r = PositionsIn(e, f, ownSideBlocks); } finally { AIPath.Release(f); }
                    if (AIMap.Verify) AIMap.CountCheck("reach repaired", !Positions(e, ownSideBlocks).SetEquals(r));
                    return r;
                }
                return Positions(e, ownSideBlocks);
            } finally {
                foreach (KeyValuePair<HexTile, Unit> kv in restore) kv.Key.occupier = kv.Value;
                if (moving) { uAt.occupier = stopWas; from.occupier = u; }
            }
        }

        /// <summary>
        /// Could <paramref name="d"/>, hit on <paramref name="dAt"/> from <paramref name="fire"/>, fall
        /// back to a free neighbour farther from the attacker (CombatMath.FindRetreatTile's rule)?
        /// Immobile units (an HQ) never can.
        /// </summary>
        internal static bool CanFallBack(Unit d, HexTile dAt, HexTile fire, Unit u, HexTile uAt, Dictionary<Unit, float> hp, HashSet<HexTile> taken) {
            if (d.moveRange <= 0) return true;   // immobile (an HQ): never driven back, never pinned
            foreach (HexTile n in dAt.neighbors) {
                if (n == null || taken.Contains(n) || n == uAt) continue;
                if (!CombatMath.IsRetreatStep(d, dAt, n, fire)) continue;
                Unit o = n.occupier;
                if (o != null && o != u && hp.ContainsKey(o) && hp[o] > 0f) continue;
                return true;
            }
            return false;
        }

        internal static HashSet<HexTile> Positions(Unit e, bool ownSideBlocks = false) {
            if (!e.moveAndAttack) return PositionsIn(e, null, ownSideBlocks);
            MoveField f = AIPath.ThisTurn(e);
            try { return PositionsIn(e, f, ownSideBlocks); } finally { AIPath.Release(f); }
        }
        static HashSet<HexTile> PositionsIn(Unit e, MoveField f, bool ownSideBlocks) {
            HashSet<HexTile> positions = new HashSet<HexTile>();
            positions.Add(e.tile);
            if (f == null) return positions;
            foreach (HexTile p in f.Tiles) {
                if (p == e.tile || !f.ReachableThisTurn(p) || !e.CanEnter(p)) continue;
                // Free, or held by its own side (which can move off).
                if (p.occupier == null || (!ownSideBlocks && p.occupier.owner == e.owner)) positions.Add(p);
            }
            return positions;
        }

        /// <summary>
        /// <paramref name="e"/>'s field this turn on the board as read, kept for the board read (per thread) to repair
        /// for each option's board (PositionsOnBoard). Made only on that board: never while a unit is driven back.
        /// </summary>
        static MoveField BaseField(Unit e, AIMap map) {
            if (!e.moveAndAttack) return null;
            if (baseFields == null || baseFieldsMap != map || baseFieldsVersion != map.SpaceVersion) {
                baseFields = new Dictionary<Unit, MoveField>();
                baseFieldsMap = map; baseFieldsVersion = map.SpaceVersion;
            }
            MoveField f;
            if (baseFields.TryGetValue(e, out f)) return f;
            if (knocked != null) return null;
            f = AIPath.ThisTurn(e);
            baseFields[e] = f;
            return f;
        }
        [ThreadStatic] static Dictionary<Unit, MoveField> baseFields;
        [ThreadStatic] static AIMap baseFieldsMap;
        [ThreadStatic] static int baseFieldsVersion;
    }
}
