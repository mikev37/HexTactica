using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A campaign mission's post-game screen (the MissionResult scene, loaded over the game when it ends, in place of the
/// PostGame scene): won or lost, the scenario's own words for it, and the result against the mission's three pars —
/// speed, aggression, defense — with the stars it earned gained one after the other. The result is read from the game
/// log (GameRecord), as the post-game report is, and kept in the campaign's progress as the screen opens; Return
/// leads to the campaign screen, where the flag gains its new stars and what was unlocked appears.
/// </summary>
public class MissionResultScreen : MonoBehaviour {

    /// <summary>One par's line: what it is, how the player did against it, and its star.</summary>
    [System.Serializable]
    public class ParRow {
        [Tooltip("How the player did against the par.")]
        public TMP_Text result;
        public StarPip star;
        [Tooltip("Hidden when the mission has no such par (a mission with no speed star). Optional.")]
        public GameObject row;
    }

    public TMP_Text title;
    public TMP_Text headline;
    public string wonHeadline = "Victory";
    public string lostHeadline = "Defeat";
    [Tooltip("The scenario's own words for how it went (its win or loss text).")]
    public TMP_Text said;

    [Header("Rating")]
    public ParRow speed = new ParRow();
    public ParRow aggression = new ParRow();
    public ParRow defense = new ParRow();
    [Tooltip("Speed: {0} the player's turns, {1} the par.")]
    public string speedFormat = "Speed: {0} turns (par {1})";
    [Tooltip("Aggression: {0} enemy units destroyed, {1} the par.")]
    public string aggressionFormat = "Aggression: {0} enemy units destroyed (par {1})";
    [Tooltip("A bonus star's line (a row of its own, made from the Defense row): {0} why.")]
    public string bonusRowFormat = "Bonus: {0}";
    [Tooltip("Defense: {0} of the player's units lost, {1} the par.")]
    public string defenseFormat = "Defense: {0} units lost (par {1})";
    [Tooltip("How many stars the attempt earned, and what that changed: {0} earned now, {1} the mission's stars in all, {2} the most it can give (pars' and bonus stars).")]
    public TMP_Text summary;
    public string summaryWon = "{0} of {2} stars this time; {1} of {2} earned in all.";
    public string summaryLost = "No stars for a mission lost. Its stars so far: {1} of {2}.";
    [Tooltip("Before the summary when the mission's script gave stars: {0} how many, {1} \"s\" for more than one, {2} why.")]
    public string bonusFormat = "Mission bonus: +{0} star{1}. {2}";
    [Tooltip("Before the summary when the mission's script took stars away: {0} how many, {1} \"s\" for more than one, {2} why.")]
    public string penaltyFormat = "Mission penalty: -{0} star{1}. {2}";
    [Tooltip("Shown in place of the summary when the game has no game log (recording was turned off): the win counts, without stars.")]
    public string notRecorded = "This game was not recorded (no game log), so its stars could not be judged.";
    [Tooltip("Seconds before the first star, and between one star and the next.")]
    public float firstStarDelay = 0.8f, starInterval = 0.5f;
    [Tooltip("Off until the stars have been shown.")]
    public Button returnButton;

    static string finishedGame;
    static CampaignProgress.Outcome finishedOutcome;

    void Awake() { TransportPanel.EnsureEventSystem(); }

    void Start() {
        MissionInfo m = MatchSetup.Mission;
        GameController gc = GameController.gc;
        GameRecord record = GameRecord.Read(HexTactica.Harness.GameLog.Folder);
        Player me = FogOfWar.Viewer;
        if (me == null && gc != null && gc.players != null) foreach (Player p in gc.players) if (p != null && FogOfWar.IsHuman(p)) { me = p; break; }
        bool won = gc != null && gc.Won(me);   // the winner, or one of its allies
        MissionTally tally = MissionRating.Tally(record, me != null ? me.id : GameInsights.ViewerId(record), won);
        ScenarioScript script = ScenarioScript.Instance;
        if (script != null) { tally.bonus = script.BonusStars; tally.bonusNotes = script.BonusNotes; tally.ending = script.Ending; }
        System.Collections.Generic.List<string> given = script != null ? script.BonusGiven : new System.Collections.Generic.List<string>();
        // Opened again over the same game (View Board, then Results): its result was kept the first time; finishing it
        // again would read as a repeat win (no first win, nothing newly unlocked) and lose the campaign screen's news.
        string game = HexTactica.Harness.GameLog.Folder ?? "";
        CampaignProgress.Outcome o;
        if (finishedOutcome != null && game.Length > 0 && finishedGame == game) { o = finishedOutcome; CampaignProgress.Pending = o; }
        else { o = CampaignProgress.Finish(m, tally); finishedGame = game; finishedOutcome = o; }

        if (title != null) title.text = m != null ? m.NumberedTitle : "";
        if (headline != null) headline.text = won ? wonHeadline : lostHeadline;
        if (said != null) said.text = gc != null ? ScenarioScript.EndText(won) : "";
        int parTurns = m != null ? m.parTurns : 0, parKills = m != null ? m.parKills : 0, parLosses = m != null ? m.parLosses : 0;
        Fill(speed, tally.recorded && parTurns > 0, string.Format(speedFormat, tally.turns, parTurns));
        Fill(aggression, tally.recorded, string.Format(aggressionFormat, tally.kills, parKills));
        Fill(defense, tally.recorded, string.Format(defenseFormat, tally.losses, parLosses));
        // The bonus stars earned, each on a row of its own under the pars' (never lighting a par's star).
        bonusRows.Clear();
        for (int i = 0; i < MissionRating.Bonuses.Length; i++) {
            if (!MissionRating.Has(o.earned, MissionRating.Bonuses[i]) || defense.row == null) continue;
            GameObject g = Instantiate(defense.row, defense.row.transform.parent);
            g.name = "Bonus " + (i + 1);
            g.transform.SetSiblingIndex(defense.row.transform.GetSiblingIndex() + 1 + i);
            ParRow r = new ParRow { row = g, result = g.GetComponentInChildren<TMP_Text>(true), star = g.GetComponentInChildren<StarPip>(true) };
            Fill(r, true, string.Format(bonusRowFormat, i < given.Count ? given[i] : ""));
            bonusRows.Add(r);
        }
        if (summary != null) {
            summary.text = !tally.recorded ? notRecorded
                : string.Format(won ? summaryWon : summaryLost, MissionRating.Count(o.earned), MissionRating.Count(CampaignProgress.Get(m).stars), MissionRating.MostStars(m, m != null ? GameFiles.CampaignScenarioPath(m.ScenarioName) : null));
            if (won && tally.recorded && tally.bonus < 0)
                summary.text = string.Format(penaltyFormat, Mathf.Abs(tally.bonus), tally.bonus == 1 || tally.bonus == -1 ? "" : "s", tally.bonusNotes ?? "") + "\n" + summary.text;
        }
        if (returnButton != null) returnButton.interactable = false;
        StartCoroutine(ShowStars(o.earned));
    }

    static void Fill(ParRow r, bool shown, string text) {
        if (r.row != null) r.row.SetActive(shown);
        if (r.result != null) r.result.text = shown ? text : "";
        if (r.star != null) r.star.Show(false);
    }

    readonly System.Collections.Generic.List<ParRow> bonusRows = new System.Collections.Generic.List<ParRow>();

    /// <summary>The stars earned, one after the other (the pars', then the bonus ones); then Return is offered.</summary>
    IEnumerator ShowStars(MissionStars earned) {
        System.Collections.Generic.List<ParRow> rows = new System.Collections.Generic.List<ParRow> { speed, aggression, defense };
        rows.AddRange(bonusRows);
        if (earned != MissionStars.None && firstStarDelay > 0f) yield return new WaitForSecondsRealtime(firstStarDelay);
        for (int i = 0; i < rows.Count; i++) {
            bool has = i < MissionRating.Each.Length ? MissionRating.Has(earned, MissionRating.Each[i]) : true;   // (a bonus row is there only when earned)
            if (rows[i].star == null || !has) continue;
            yield return rows[i].star.Gain();
            if (starInterval > 0f) yield return new WaitForSecondsRealtime(starInterval);
        }
        if (returnButton != null) returnButton.interactable = true;
    }

    /// <summary>Back to the campaign screen, where the result is played out on the map.</summary>
    public void ReturnToCampaign() { MatchSetup.ToCampaign(); }

    /// <summary>Close the screen and leave the board to look at, with a Results button to come back here (GameSession.ClosePostGame).</summary>
    public void ViewBoard() { if (GameSession.Instance != null) GameSession.Instance.ClosePostGame(); }
}
