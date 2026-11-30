using System;
using System.Collections.Generic;

/// <summary>A mission's three stars. Saved by number (campaign progress): append only.</summary>
[Flags]
public enum MissionStars {
    None = 0,
    /// <summary>Won within the mission's par of turns.</summary>
    Speed = 1,
    /// <summary>At least the mission's par of enemy units destroyed.</summary>
    Aggression = 2,
    /// <summary>At most the mission's par of the player's own units lost.</summary>
    Defense = 4,
    /// <summary>Bonus stars: given by the mission's script (Bonus Stars), apart from the pars. A mission has at most 5 stars: 3 for the pars, 2 bonus.</summary>
    Bonus1 = 8,
    Bonus2 = 16,
}

/// <summary>How a mission went, in the numbers its stars are judged by.</summary>
public struct MissionTally {
    /// <summary>The numbers are known (the game was recorded): without them a win earns no stars.</summary>
    public bool recorded;
    public bool won;
    /// <summary>The player's turns, the one the game ended on included.</summary>
    public int turns;
    /// <summary>Enemy units the player destroyed (starved and ditched ones too).</summary>
    public int kills;
    /// <summary>The player's units lost, to anything.</summary>
    public int losses;
    /// <summary>Stars the scenario's script gave or took (its Bonus Stars actions): given, they are bonus stars of their own (at most 2); taken (a city destroyed, -1), they come off the stars earned, bonus ones first.</summary>
    public int bonus;
    /// <summary>The script's name for how it ended (its Win or Lose action's Text): picks the mission's outro made for it.</summary>
    public string ending;
    /// <summary>Why (the actions' texts, one per line).</summary>
    public string bonusNotes;
}

/// <summary>
/// The stars a mission's result earns against its pars (Mission.parTurns, parKills, parLosses), and the result read
/// from the game log (GameRecord: the one record of a game, the post-game report's too, and whole across saves).
/// </summary>
public static class MissionRating {

    /// <summary>The par stars, in order.</summary>
    public static readonly MissionStars[] Each = { MissionStars.Speed, MissionStars.Aggression, MissionStars.Defense };
    /// <summary>The bonus stars, in order.</summary>
    public static readonly MissionStars[] Bonuses = { MissionStars.Bonus1, MissionStars.Bonus2 };
    /// <summary>Every star a mission can have: the pars', then the bonus ones (5).</summary>
    public static readonly MissionStars[] All = { MissionStars.Speed, MissionStars.Aggression, MissionStars.Defense, MissionStars.Bonus1, MissionStars.Bonus2 };
    public const int MaxStars = 5;

    /// <summary>The stars this result earns: none unless the mission was won and its numbers are known.</summary>
    public static MissionStars Stars(MissionInfo m, MissionTally t) {
        if (m == null || !t.won || !t.recorded) return MissionStars.None;
        MissionStars s = MissionStars.None;
        if (m.parTurns > 0 && t.turns <= m.parTurns) s |= MissionStars.Speed;
        if (t.kills >= m.parKills) s |= MissionStars.Aggression;
        if (t.losses <= m.parLosses) s |= MissionStars.Defense;
        // The script's bonus: stars of their own, never a par's (owner, 2026-11-29); a penalty takes the last star earned.
        for (int i = 0; i < t.bonus && i < Bonuses.Length; i++) s |= Bonuses[i];
        for (int i = 0; i < -t.bonus; i++) for (int k = All.Length - 1; k >= 0; k--) if (Has(s, All[k])) { s &= ~All[k]; break; }
        return s;
    }

    public static bool Has(MissionStars stars, MissionStars one) { return (stars & one) != 0; }

    public static int Count(MissionStars stars) {
        int n = 0;
        foreach (MissionStars s in All) if (Has(stars, s)) n++;
        return n;
    }

    /// <summary>
    /// The result as the game log tells it, for the side <paramref name="viewer"/> (the player's): its turns begun, the
    /// enemy units it destroyed (in combat, those that went down with a transport, and those that starved or ditched), its own units lost.
    /// </summary>
    public static MissionTally Tally(GameRecord s, long viewer, bool won) {
        MissionTally t = new MissionTally { won = won };
        if (s == null) return t;
        t.recorded = true;
        // Days the player moved on (each counted once: a turn logged again, at a load or a script's restart, is the same day).
        HashSet<int> days = new HashSet<int>();
        foreach (GameRecord.Snap snap in s.snaps) if (snap.mover == viewer) days.Add(snap.round);
        t.turns = days.Count;
        foreach (GameRecord.Loss l in s.losses) {
            if (l.side == viewer) t.losses++;
            // An enemy's unit (never an ally's): killed by us, gone down aboard a transport, or starved out of supply
            // (or ditched out of fuel): the enemy it was cut off from gets the kill.
            else if (s.Hostile(l.side, viewer) && (l.killerSide == viewer || l.cause == HexTactica.Harness.GameLog.Lines.Aboard
                     || l.cause == HexTactica.Harness.GameLog.Lines.Supply || l.cause == HexTactica.Harness.GameLog.Lines.Fuel)) t.kills++;
        }
        return t;
    }
}
