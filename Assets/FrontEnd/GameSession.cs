using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Runs the game scene for the front end (nothing on screen of its own): opens what the main menu asked for
/// (MatchSetup) once the board is ready — a scenario under the pre-game screen, a saved game, the map editor — and
/// loads the overlay scenes over the game: the in-game menu on the menu key, the post-game screen when the game ends.
/// Holds the game (GameController.Paused) while an overlay that needs it is open.
/// Installed in every game scene (GameScene); opened directly in the editor, the scene plays its own board as before,
/// with the in-game menu and the post-game screen.
/// </summary>
public class GameSession : MonoBehaviour {

    public static GameSession Instance { get; private set; }

    bool menuOpen, postShown, ready;
    /// <summary>What this game scene was opened for (MatchSetup.Mode when it opened; Play once a set-up game starts).</summary>
    SessionMode mode;
    /// <summary>What this game scene is open for now (the music follows it: MusicManager).</summary>
    public SessionMode Mode { get { return mode; } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook() { GameScene.WhenLoaded(Install); }

    static void Install() {
        if (GameController.gc != null && GameController.gc.headless) return;
        if (Instance != null) return;
        new GameObject("GameSession").AddComponent<GameSession>();
    }

    void Awake() { Instance = this; ShowCover(); }

    /// <summary>Seconds the black cover takes to lift once the game is open.</summary>
    const float CoverFadeSeconds = 0.4f;
    CanvasGroup cover;
    GameObject coverRoot;

    /// <summary>
    /// Black over the whole screen from the scene's first frame, so the scene's own default board (grass and its hexes)
    /// never shows before the game opened from the menus is in place. Lifted by Reveal once the game is open.
    /// </summary>
    void ShowCover() {
        coverRoot = new GameObject("LoadCover");
        coverRoot.AddComponent<RectTransform>();
        Canvas canvas = coverRoot.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;   // over the overlay scenes (pre-game, menus) while it lifts
        coverRoot.AddComponent<GraphicRaycaster>();   // blocks clicks through the cover
        cover = coverRoot.AddComponent<CanvasGroup>();
        Image black = coverRoot.AddComponent<Image>();
        black.color = Color.black;
        black.raycastTarget = true;
        RectTransform rt = coverRoot.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
    }

    /// <summary>Lifts the cover: two frames for the board to draw, then a fade from black.</summary>
    IEnumerator Reveal() {
        yield return null;
        yield return null;
        for (float t = 0f; t < CoverFadeSeconds; t += Time.unscaledDeltaTime) {
            if (cover != null) cover.alpha = 1f - t / CoverFadeSeconds;
            yield return null;
        }
        if (coverRoot != null) Destroy(coverRoot);
        cover = null; coverRoot = null;
    }

    void OnDestroy() {
        if (Instance == this) Instance = null;
        // The game scene is going: what lives on in statics would point at its destroyed objects.
        Building.all.Clear();
    }

    IEnumerator Start() {
        // Every object of the scene has started (the board is built, the level editor is ready).
        yield return null;
        FrontEndSettings s = FrontEndSettings.Get;
        mode = MatchSetup.Mode;
        ShowGamePanels(mode);
        // The game scene keeps whatever editing switch it was saved with (SampleScene: terrain painting on): a game
        // opened from the menus starts with every editing tool off (the map editor's tools turn them on).
        if (mode != SessionMode.None && LevelEditor.singleton != null) {
            LevelEditor le = LevelEditor.singleton;
            le.editing = le.unit_placement = le.building_placement = le.mouseDown = false;
        }
        switch (mode) {
            case SessionMode.Setup:
                GameController.Paused = true;
                MatchSetup.LoadPreview();
                MatchSetup.ReadFromBoard();   // the pre-game screen's starting choices, as the file has them
                // Who plays which side is not chosen yet: the board is shown whole, with no fog at all (Start loads the
                // scenario again, with the fog the pre-game screen chose).
                // A campaign mission's sides are its own: its board is shown as its player will see it, fog and all, with
                // what its Briefing triggers mark and reveal.
                if (GameController.gc != null && MatchSetup.Mission == null) { GameController.gc.fogOfWar = false; FogOfWar.Reset(); FogOfWar.Changed(); FogOfWar.Refresh(); }
                Frame();
                if (MatchSetup.Mission != null && ScenarioScript.Instance != null) ScenarioScript.Instance.Brief();
                // A campaign mission is briefed, not set up: no choices to make.
                SceneManager.LoadScene(MatchSetup.Mission != null ? s.missionBriefScene : s.preGameScene, LoadSceneMode.Additive);
                break;
            case SessionMode.Play:
                GameController.Paused = false;
                MatchSetup.LoadSave(MatchSetup.FilePath);
                Frame();
                break;
            case SessionMode.Editor:
                GameController.Paused = true;
                if (!string.IsNullOrEmpty(MatchSetup.FilePath)) MatchSetup.LoadForEditing(MatchSetup.FilePath);
                Frame();
                SceneManager.LoadScene(s.mapEditorScene, LoadSceneMode.Additive);
                break;
            case SessionMode.Networked:
                // The game as the store has it: the board it is played on from, then its log (MpSession). The overlay
                // over it says what is going on while the game is opened. The scene's own board is held meanwhile.
                GameController.Paused = true;
                SceneManager.LoadScene(HexTactica.Multiplayer.MultiplayerSettings.Get.overlayScene, LoadSceneMode.Additive);
                yield return OpenNetworked();
                break;
            case SessionMode.Replay:
                // Nobody plays: the game is held, and the Replay scene's controls step through the recording.
                GameController.Paused = true;
                HexTactica.Harness.Replay.BuiltInPanel = false;
                // Whatever goes wrong opening the recording, the controls still come up (their Exit leads back).
                bool opened = false;
                try { opened = HexTactica.Harness.Replay.Open(MatchSetup.FilePath); }
                catch (System.Exception e) { Debug.LogError("Could not open the recording " + MatchSetup.FilePath + ": " + e); opened = HexTactica.Harness.Replay.Active; }
                if (opened) {
                    Frame();
                    SceneManager.LoadScene(s.replayScene, LoadSceneMode.Additive);
                } else MatchSetup.ToMainMenu();
                break;
            default:
                GameController.Paused = false;
                break;
        }
        ready = true;
        yield return Reveal();
    }

    /// <summary>A networked game opened from the store (the overlay says so if it cannot be: MpSession.Notice).</summary>
    IEnumerator OpenNetworked() {
        System.Threading.Tasks.Task<bool> open = HexTactica.Multiplayer.MpSession.Open(MatchSetup.NetCode);
        while (!open.IsCompleted) yield return null;
        if (open.IsFaulted) Debug.LogError("Could not open the networked game " + MatchSetup.NetCode + ": " + open.Exception);
        // Not opened (the overlay says why): the scene's own board stays held, not played; the menu key leads back.
        GameController.Paused = open.IsFaulted || !open.Result;
        Frame();
    }

    /// <summary>The host's lobby started the networked game: the pre-game screen goes, the game plays, the overlay comes.</summary>
    public void NetworkedStarted() {
        SetupDone();
        mode = SessionMode.Networked;
        ShowGamePanels(mode);
        SceneManager.LoadScene(HexTactica.Multiplayer.MultiplayerSettings.Get.overlayScene, LoadSceneMode.Additive);
    }

    /// <summary>The camera on the whole board (a board just loaded may be another size).</summary>
    public static void Frame() {
        CameraRig rig = Camera.main != null ? Camera.main.GetComponent<CameraRig>() : null;
        if (rig != null) rig.Frame();
    }

    void Update() {
        if (!ready) return;
        GameController gc = GameController.gc;
        if (gc == null) return;
        bool playing = mode == SessionMode.Play || mode == SessionMode.None || mode == SessionMode.Networked;
        if (playing && Input.GetKeyDown(FrontEndSettings.Get.menuKey)) { if (menuOpen) CloseMenu(); else OpenMenu(); }
        if (playing && gc.gameOver && !postShown) {
            postShown = true;
            if (menuOpen) CloseMenu();
            HexTactica.Harness.GameLog.EndIfOver();   // the log's last line, read by the report
            StartCoroutine(PostGameAfterBanner());
        }
    }

    /// <summary>The post-game screen once the end-of-game banner ("Red wins") has played out.</summary>
    IEnumerator PostGameAfterBanner() {
        yield return null;   // the banner starts the frame after the game ends
        TurnBanner banner = FindAnyObjectByType<TurnBanner>();
        while (banner != null && banner.BannerShowing) yield return null;
        // A campaign mission ends on its result (pars and stars), and from there on the campaign screen.
        FrontEndSettings s = FrontEndSettings.Get;
        SceneManager.LoadScene(MatchSetup.Mission != null ? s.missionResultScene : s.postGameScene, LoadSceneMode.Additive);
    }

    /// <summary>The in-game menu over the game (the game is held while it is open).</summary>
    public void OpenMenu() {
        if (menuOpen) return;
        menuOpen = true;
        GameController.Paused = true;
        SceneManager.LoadScene(FrontEndSettings.Get.inGameMenuScene, LoadSceneMode.Additive);
    }

    /// <summary>Back to the game.</summary>
    public void CloseMenu() {
        if (!menuOpen) return;
        menuOpen = false;
        GameController.Paused = mode != SessionMode.Play && mode != SessionMode.None && mode != SessionMode.Networked;
        Unload(FrontEndSettings.Get.inGameMenuScene);
    }

    /// <summary>
    /// The post-game screen closed (View Board): the board stays to look at, all of it (no fog), (the menu key opens the in-game menu), with a
    /// Results button that opens the screen again, to go on from it (a campaign mission: its Return to the campaign).
    /// </summary>
    public void ClosePostGame() {
        Unload(FrontEndSettings.Get.postGameScene); Unload(FrontEndSettings.Get.missionResultScene);
        // The game is over: the whole board is shown, fog or not (only the screen: nobody plays on).
        GameController gc = GameController.gc;
        if (gc != null && gc.gameOver && gc.fogShownOnScreen) { gc.fogShownOnScreen = false; fogLifted = true; FogShown(); }
        ResultsButton.Show(ReopenPostGame);
    }

    /// <summary>The post-game screen again, over the board viewed after the game (the Results button).</summary>
    public void ReopenPostGame() {
        GameController gc = GameController.gc;
        if (gc == null || !gc.gameOver) return;
        ResultsButton.Hide();
        FrontEndSettings s = FrontEndSettings.Get;
        SceneManager.LoadScene(MatchSetup.Mission != null ? s.missionResultScene : s.postGameScene, LoadSceneMode.Additive);
    }

    /// <summary>A game was loaded or started again: the post-game screen may show again when it ends.</summary>
    public void NewGame() {
        postShown = false; mode = SessionMode.Play; ResultsButton.Hide();
        GameController gc = GameController.gc;
        if (fogLifted && gc != null) { gc.fogShownOnScreen = true; FogShown(); }
        fogLifted = false;
    }

    /// <summary>View Board lifted the fog from the screen (put back for the next game).</summary>
    bool fogLifted;

    static void FogShown() { FogOfWar.Changed(); FogOfWar.Refresh(); FogView.BoardLoaded(); }

    /// <summary>The pre-game screen started the game: it goes, and the game plays.</summary>
    public void SetupDone() {
        postShown = false;
        mode = SessionMode.Play;
        ShowGamePanels(mode);
        Unload(FrontEndSettings.Get.preGameScene);
        Unload(FrontEndSettings.Get.missionBriefScene);
    }

    /// <summary>
    /// The game's own panels for the mode: all of them in play; none while setting up; in the map editor the HUD's
    /// unit and tile panels (they show the pick) without the turn controls (gold, next unit, end turn) or the banner.
    /// </summary>
    static void ShowGamePanels(SessionMode m) {
        bool hud = m != SessionMode.Setup, turns = m == SessionMode.Play || m == SessionMode.None || m == SessionMode.Networked;
        foreach (Hud h in Resources.FindObjectsOfTypeAll<Hud>()) if (h != null && h.gameObject.scene.IsValid()) h.gameObject.SetActive(hud);
        foreach (TurnControls c in Resources.FindObjectsOfTypeAll<TurnControls>()) if (c != null && c.gameObject.scene.IsValid()) c.gameObject.SetActive(turns);
        foreach (TurnBanner b in Resources.FindObjectsOfTypeAll<TurnBanner>()) if (b != null && b.gameObject.scene.IsValid()) b.gameObject.SetActive(turns);
    }

    public static void Unload(string scene) {
        Scene sc = SceneManager.GetSceneByName(scene);
        if (sc.IsValid() && sc.isLoaded) SceneManager.UnloadSceneAsync(sc);
    }
}
