using System.Collections.Generic;
using UnityEngine;
using HexTactica.AI;

/// <summary>
/// A scenario's guidance for its AI sides (AI No-Go Zone, AI Avoid Zone, AI Ignore, AI Commit, AI Bias), made into each
/// side's AIGuide (main thread: it reads the board). ScenarioScript keeps the actions done (AIGuideData, saved) and makes
/// the guides again when they change, when a turn starts (units named or of a kind may have come or gone) and on a load.
/// </summary>
public static class ScenarioAIGuide {

    public static bool IsGuide(TriggerActionType t) {
        return t == TriggerActionType.AINoGoZone || t == TriggerActionType.AIAvoidZone || t == TriggerActionType.AIIgnore
            || t == TriggerActionType.AICommit || t == TriggerActionType.AIBias;
    }

    /// <summary>
    /// Do a guidance action on the list kept: On adds it; off takes away those of its kind for its side named Marker Id
    /// (empty: all of its kind for that side). A commitment's units are chosen now (<paramref name="committed"/>).
    /// </summary>
    public static void Apply(List<AIGuideData> kept, TriggerAction a, Dictionary<AIGuideData, List<Unit>> committed) {
        if (!a.On) {
            string id = a.MarkerId ?? "";
            kept.RemoveAll(g => g.Action != null && g.Action.Type == a.Type && g.Action.Side == a.Side && (id.Length == 0 || g.Action.MarkerId == id));
            return;
        }
        AIGuideData d = new AIGuideData { Action = Copy(a) };
        kept.Add(d);
        if (a.Type == TriggerActionType.AICommit) committed[d] = ChooseUnits(d.Action);
    }

    static TriggerAction Copy(TriggerAction a) {
        return new TriggerAction {
            Type = a.Type, On = true, Side = a.Side, MarkerId = a.MarkerId ?? "", TileX = a.TileX, TileY = a.TileY, Radius = Mathf.Max(0, a.Radius),
            Value = a.Value, NoFire = a.NoFire, Outside = a.Outside, Text = a.Text ?? "", Count = a.Count, InArea = a.InArea,
            UnitSide = a.UnitSide, UnitKind = a.UnitKind ?? "", UnitTag = a.UnitTag ?? "", BuildingSide = a.BuildingSide, BuildingKind = a.BuildingKind ?? "",
        };
    }

    /// <summary>A commitment's units: the side's units of its kind and name, Count of them nearest the target (0: all).</summary>
    public static List<Unit> ChooseUnits(TriggerAction a) {
        UnitFilter f = new UnitFilter { side = a.Side, kind = a.UnitKind, tag = a.UnitTag };
        List<Unit> all = ScenarioGame.Units(f);
        HexTile at = ScenarioGame.Tile(a.TileX, a.TileY);
        if (at != null) all.Sort((x, y) => { int c = Dist(x, at).CompareTo(Dist(y, at)); return c != 0 ? c : CombatMath.CompareTiles(x.RealTile, y.RealTile); });
        if (a.Count > 0 && all.Count > a.Count) all.RemoveRange(a.Count, all.Count - a.Count);
        return all;
    }

    static int Dist(Unit u, HexTile at) { HexTile t = u.RealTile; return t == null ? 9999 : t.Distance(at); }

    /// <summary>
    /// Is the commitment achieved: its building taken by its side, or destroyed (or gone); with no building, one of its
    /// units on the tile as its side's turn starts (it got there and held it through the enemy's turn)?
    /// </summary>
    public static bool Achieved(AIGuideData d, List<Unit> units) {
        TriggerAction a = d.Action;
        HexTile t = ScenarioGame.Tile(a.TileX, a.TileY);
        if (t == null) return true;
        Building b = t.building;
        if (b != null) return b.Destroyed || ScenarioGame.SideIs(b.RealOwner, a.Side);
        if (units != null) foreach (Unit u in units) if (u != null && u.RealStrength > 0 && u.RealTile == t && u.trasnporter == null) return true;
        return false;
    }

    /// <summary><paramref name="p"/>'s guide from the actions kept (null: none for it).</summary>
    public static AIGuide Build(Player p, List<AIGuideData> kept, Dictionary<AIGuideData, List<Unit>> committed) {
        AIGuide g = null;
        foreach (AIGuideData d in kept) {
            TriggerAction a = d.Action;
            if (a == null || d.Done || !ScenarioGame.SideIs(p, a.Side)) continue;
            if (g == null) g = new AIGuide(p);
            HexTile c = ScenarioGame.Tile(a.TileX, a.TileY);
            switch (a.Type) {
                case TriggerActionType.AINoGoZone:
                    foreach (HexTile t in Area(c, a.Radius, a.Outside)) g.NoGo(t, !a.NoFire);
                    break;
                case TriggerActionType.AIAvoidZone:
                    foreach (HexTile t in Area(c, a.Radius, a.Outside)) g.Avoid(t, a.Value / 6f);
                    break;
                case TriggerActionType.AIIgnore: Ignore(g, a, c); break;
                case TriggerActionType.AICommit: {
                    if (c == null) break;
                    List<Unit> us;
                    if (!committed.TryGetValue(d, out us)) committed[d] = us = ChooseUnits(a);   // (after a load)
                    AIGuide.Commit k = new AIGuide.Commit { name = a.MarkerId ?? "", target = c, building = c.building };
                    foreach (Unit u in us) if (u != null && u.RealStrength > 0 && u.owner == p) k.units.Add(u);
                    g.Add(k);
                    break;
                }
                case TriggerActionType.AIBias: {
                    AIGuide.Bias b = new AIGuide.Bias { perTile = AIGuide.BiasPerTile * a.Value / 6f };
                    if (!string.IsNullOrEmpty(a.Text) && a.Text.Trim().Length > 0) { if (!AIGuide.Compass(a.Text, out b.dx, out b.dy)) break; }
                    else { b.toward = c; if (c == null) break; }
                    if (!string.IsNullOrEmpty(a.UnitKind) || !string.IsNullOrEmpty(a.UnitTag))
                        b.units = new HashSet<Unit>(ScenarioGame.Units(new UnitFilter { side = a.Side, kind = a.UnitKind, tag = a.UnitTag }));
                    g.Add(b);
                    break;
                }
            }
        }
        return g != null ? g.Seal() : null;
    }

    /// <summary>
    /// What AI Ignore means: the units the unit filter picks and the buildings the building filter picks; with neither
    /// (no kind, name or side to either), whatever stands within Radius of the tile (In Area); a side alone (Unit Side,
    /// nothing else): that side, units and buildings, now and later.
    /// </summary>
    static void Ignore(AIGuide g, TriggerAction a, HexTile c) {
        bool units = a.UnitSide != TriggerSide.Any || !string.IsNullOrEmpty(a.UnitKind) || !string.IsNullOrEmpty(a.UnitTag);
        bool buildings = a.BuildingSide != TriggerSide.Any || !string.IsNullOrEmpty(a.BuildingKind);
        if (!units && !buildings) {
            if (a.InArea) foreach (HexTile t in Area(c, a.Radius)) g.IgnoreTile(t);
            return;
        }
        if (units && !a.InArea && string.IsNullOrEmpty(a.UnitKind) && string.IsNullOrEmpty(a.UnitTag) && !buildings) {
            foreach (Player p in ScenarioGame.Players) if (p != null && ScenarioGame.SideIs(p, a.UnitSide)) g.IgnoreSide(p);
            return;
        }
        if (units) foreach (Unit u in ScenarioGame.Units(UnitFilter.Of(a))) g.IgnoreUnit(u);
        if (buildings) foreach (Building b in ScenarioGame.Buildings(BuildingFilter.Of(a))) g.IgnoreBuilding(b);
    }

    static List<HexTile> Area(HexTile c, int radius, bool outside = false) {
        List<HexTile> r = new List<HexTile>();
        if (c == null) return r;
        radius = Mathf.Max(0, radius);
        HexGenerator.forAllTiles(t => { if ((t.Distance(c) <= radius) != outside) r.Add(t); return 0; });
        return r;
    }
}
