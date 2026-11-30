using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using HexTactica.AI;
using HexTactica.Harness;
using HexTactica.Testing;

/// <summary>
/// Scenario files: the level editor's own save format (what LevelEditor.Save writes and
/// LevelEditor.Load / ScenarioLoader read), plus a flat "test" block both of those ignore.
///
/// The same file is what Unity loads (HexTactica ▸ Load Scenario File…) and what the headless
/// harness loads, so every test is something you can open in the scene and watch.
///
/// Players are SampleScene's: Blue, id 112, has the AIPlayer (this AI); Red, id 0, is the
/// opponent — you, or a baseline AI when the test block names one.
/// </summary>
public static class ScenarioFile {

    public const long AI_ID = 112;
    public const long OTHER_ID = 0;
    /// <summary>
    /// Radius of the board being written or read. SampleScene's board is radius 15 (HexGenerator
    /// width 31); a file records its own width, and tiles outside it load as Water.
    /// </summary>
    public static int Board = 7;

    public class Meta {
        public readonly Dictionary<string, string> fields = new Dictionary<string, string>();
        public string Get(string k, string fallback) { string v; return fields.TryGetValue(k, out v) ? v : fallback; }
        public int GetInt(string k, int fallback) { string v; int n; return fields.TryGetValue(k, out v) && int.TryParse(v, out n) ? n : fallback; }
        public string Name { get { return Get("name", "?"); } }
    }

    public class Loaded {
        public Meta meta;
        public Player ai, other;
        /// <summary>Every side the file has, Blue and Red first, then any others (a third side, allies), in file order.</summary>
        public List<Player> sides = new List<Player>();
        public string path;
    }

    // ------------------------------------------------------------------ terrain

    static readonly Dictionary<string, TerrainData> terrain = new Dictionary<string, TerrainData>();

    /// <summary>A terrain asset from Assets/Tiles, read from its YAML.</summary>
    /// <summary>Where the terrain asset called <paramref name="name"/> is: Assets/Tiles or any folder under it (biomes have their own).</summary>
    static string TerrainPath(string name) {
        string root = Path.Combine(PrefabLoader.Root("Tiles"));
        string flat = Path.Combine(root, name + ".asset");
        if (File.Exists(flat) || !Directory.Exists(root)) return flat;
        string[] found = Directory.GetFiles(root, name + ".asset", SearchOption.AllDirectories);
        System.Array.Sort(found, System.StringComparer.Ordinal);
        return found.Length > 0 ? found[0] : flat;
    }

    public static TerrainData Terrain(string name) {
        TerrainData td;
        if (terrain.TryGetValue(name, out td)) return td;
        string path = TerrainPath(name);
        string now;
        // A terrain renamed since the file was saved loads as the game loads it (LevelEditor.loadTerrain).
        if (!File.Exists(path) && LevelEditor.renamed.TryGetValue(name, out now)) { td = Terrain(now); terrain[name] = td; return td; }
        td = new TerrainData();
        td.name = name;
        if (File.Exists(path)) {
            terrain[name] = td;   // before reading: a destroyedInto chain may come back here
            string list = null; int states = 0; string into = null;
            foreach (string raw in File.ReadAllLines(path)) {
                string line = raw.Trim();
                if (list == "damageStates" && line.StartsWith("- ")) { states++; continue; }
                list = null;
                int c = line.IndexOf(':');
                if (c < 0) continue;
                string k = line.Substring(0, c).Trim(), v = line.Substring(c + 1).Trim();
                if (k == "damageStates") { list = v == "[]" ? null : k; continue; }
                if (k == "destroyedInto") { System.Text.RegularExpressions.Match g = System.Text.RegularExpressions.Regex.Match(v, "guid: ([0-9a-f]+)"); if (g.Success) into = g.Groups[1].Value; continue; }
                int n;
                if (k == "road") td.road = v == "1";
                if (!int.TryParse(v, out n)) continue;
                if (k == "cover") td.cover = n;
                else if (k == "moveability") td.moveability = n;
                else if (k == "elevation") td.elevation = n;
                else if (k == "health") td.health = n;
            }
            // Damage pictures: only how many there are matters here.
            td.damageStates = new Sprite[states];
            for (int i = 0; i < states; i++) td.damageStates[i] = new Sprite();
            if (into != null)
                foreach (string meta in Directory.GetFiles(Path.Combine(PrefabLoader.Root("Tiles")), "*.asset.meta", SearchOption.AllDirectories))
                    if (File.ReadAllText(meta).Contains("guid: " + into)) { td.destroyedInto = Terrain(Path.GetFileName(meta).Replace(".asset.meta", "")); break; }
        } else {
            throw new Exception("No terrain asset " + path);
        }
        terrain[name] = td;
        return td;
    }

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// Write the current headless board as a scenario file: every tile of SampleScene's board
    /// (those outside the generated map as Water), every unit, and the test block.
    /// </summary>
    /// <summary>The scenario script the next Save writes (its triggers: ScenarioScript.ToJson), then forgets; null: none.</summary>
    public static Defective.JSON.JSONObject ScriptToSave;

    public static void Save(string path, Dictionary<string, string> test, Player ai, Player other, Player first) {
        StringBuilder sb = new StringBuilder();
        sb.Append("{\n\"width\":").Append(2 * Board + 1).Append(",\n\"active\":").Append(first == ai ? AI_ID : OTHER_ID).Append(",\n\"test\":{");
        bool f = true;
        foreach (KeyValuePair<string, string> kv in test) {
            if (!f) sb.Append(',');
            f = false;
            sb.Append('"').Append(kv.Key).Append("\":\"").Append(kv.Value.Replace("\"", "'")).Append('"');
        }
        sb.Append("}");
        // Every side: Blue and Red, and any others the board has (a third side; teams for allies). Written as the game
        // writes its players (PlayerData), only when there is more than Blue and Red to say, so older files stay as they were.
        List<Player> sides = new List<Player> { ai, other };
        foreach (Player p in Rig.gc.players) if (p != null && !sides.Contains(p)) sides.Add(p);
        bool teams = sides.Exists(p => p.team != 0) || sides.Exists(p => !string.IsNullOrEmpty(p.bannedUnits));
        if (sides.Count > 2 || teams) {
            sb.Append(",\n\"players\":[");
            for (int i = 0; i < sides.Count; i++) {
                Player p = sides[i];
                Color c = p.id == AI_ID ? new Color(0.2f, 0.4f, 1f, 1f) : p.id == OTHER_ID ? new Color(1f, 0.25f, 0.2f, 1f) : SideColour(i);
                sb.Append(i > 0 ? "," : "").Append(string.Format(CultureInfo.InvariantCulture,
                    "\n{{\"personal_name\":\"{0}\",\"id\":{1},\"displayColor\":{{\"r\":{2},\"g\":{3},\"b\":{4},\"a\":1.0}},\"factionName\":\"\",\"AI\":{5},\"aiProfile\":\"\",\"factionLocked\":false,\"money\":{6},\"eliminated\":false,\"eliminable\":{7},\"team\":{8}{9}}}",
                    p.personal_name, p.id, c.r, c.g, c.b, p.id == AI_ID ? "true" : "false", p.money, p.eliminable ? "true" : "false", p.team,
                    string.IsNullOrEmpty(p.bannedUnits) ? "" : ",\"bannedUnits\":\"" + p.bannedUnits + "\""));
            }
            sb.Append("\n]");
            if (teams) sb.Append(",\n\"allies\":\"").Append(Rig.gc.AlliesSetting).Append("\"");
        }
        sb.Append(",\n\"tiles\":[");
        f = true;
        for (int x = -Board; x <= Board; x++) for (int y = -Board; y <= Board; y++) {
            int z = -x - y;
            if (Math.Abs(z) > Board) continue;
            HexTile t = Rig.At(x, y);
            TerrainData under = t != null ? (t.building != null ? t.building.Underlying(t) : t.terrain) : null;
            string name = under != null ? under.name : "Water";
            if (!f) sb.Append(',');
            f = false;
            sb.Append(string.Format("\n{{\"x\":{0},\"y\":{1},\"z\":{2},\"damage\":0,\"combatCount\":0,\"terrain\":\"{3}\"}}", x, y, z, name));
        }
        sb.Append("\n],\n\"buildings\":[");
        f = true;
        foreach (Building b in Rig.bc.buildings) {
            if (b == null || b.tile == null) continue;
            if (!f) sb.Append(',');
            f = false;
            long oid = b.owner != null ? b.owner.id : -1;
            long cid = b.capturingPlayer != null ? b.capturingPlayer.id : -1;
            sb.Append(string.Format("\n{{\"x\":{0},\"y\":{1},\"z\":{2},\"gameobject_name\":\"{3}\",\"personal_name\":\"{4}\",\"type\":{5},\"owner_id\":{6},\"income\":{7},\"producesSupply\":{8},\"supplyRange\":{9},\"supplies\":{10},\"suppliesMax\":{11},\"damageLevel\":0,\"capturePoints\":{12},\"capturingPlayerId\":{13}}}",
                b.tile.x, b.tile.y, b.tile.z, b.name.Replace("(Clone)", ""), b.personal_name, (int)b.type, oid, b.income, b.producesSupply ? "true" : "false", b.supplyRange, b.supplies, b.suppliesMax, b.capturePoints, cid));
        }
        sb.Append("\n],\n\"units\":[");
        f = true;
        // Every unit in file order first, so cargo can name its transport's place (transporterIndexPlusOne, as the game writes it).
        List<Unit> order = new List<Unit>();
        foreach (Player p in sides) foreach (Unit u in p.units) if (u != null && u.tile != null) order.Add(u);
        foreach (Unit u in order) {
            long id = u.owner != null ? u.owner.id : OTHER_ID;
            if (!f) sb.Append(',');
            f = false;
            string prefab = u.name.Replace("(Clone)", "");
            int carrier = u.trasnporter != null ? order.IndexOf(u.trasnporter) + 1 : 0;
            sb.Append(string.Format("\n{{\"x\":{0},\"y\":{1},\"z\":{2},\"Strength\":{3},\"Veterancy\":{4},\"personalName\":\"{5}\",\"active\":true,\"owner_id\":{6},\"supplies\":{7},\"fuel\":{8},\"ammo\":{9},\"gameobject_name\":\"{10}\",\"transporterIndexPlusOne\":{11}}}",
                u.tile.x, u.tile.y, u.tile.z, u.Strength, u.Veterancy, prefab, id, u.supplies, u.fuel, u.ammo, prefab, carrier));
        }
        sb.Append("\n]");
        // Strikes in the air, as the game's own save writes them.
        sb.Append(Strikes.SaveJson());
        // A scenario script (its triggers), as the game's own save writes it (LevelEditor.BoardJson).
        if (ScriptToSave != null) { sb.Append(",\n\"").Append(ScenarioScript.FileKey).Append("\":").Append(ScriptToSave.Print(true)); ScriptToSave = null; }
        sb.Append("\n}\n");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, sb.ToString());
    }

    /// <summary>A third side's colour onward (Blue and Red have theirs): green, gold, purple, ...</summary>
    static Color SideColour(int i) {
        Color[] c = { new Color(0.25f, 0.8f, 0.3f, 1f), new Color(0.95f, 0.8f, 0.2f, 1f), new Color(0.7f, 0.35f, 0.9f, 1f), new Color(0.2f, 0.85f, 0.85f, 1f) };
        return c[Math.Max(0, i - 2) % c.Length];
    }

    // ------------------------------------------------------------------ reading

    static readonly Regex Pair = new Regex("\"(\\w+)\"\\s*:\\s*(\"((?:[^\"\\\\]|\\\\.)*)\"|-?[0-9.]+|true|false)");

    static Dictionary<string, string> Flat(string obj) {
        Dictionary<string, string> d = new Dictionary<string, string>();
        foreach (Match m in Pair.Matches(obj)) d[m.Groups[1].Value] = m.Groups[3].Success && m.Groups[2].Value.StartsWith("\"") ? m.Groups[3].Value : m.Groups[2].Value;
        return d;
    }

    /// <summary>The flat objects inside the array named <paramref name="key"/>.</summary>
    internal static List<Dictionary<string, string>> Array(string json, string key) {
        List<Dictionary<string, string>> list = new List<Dictionary<string, string>>();
        int i = json.IndexOf("\"" + key + "\"");
        if (i < 0) return list;
        int open = json.IndexOf('[', i);
        int depth = 0, start = -1;
        for (int k = open + 1; k < json.Length; k++) {
            char c = json[k];
            if (c == '{') { if (depth == 0) start = k; depth++; }
            else if (c == '}') { depth--; if (depth == 0) list.Add(Flat(json.Substring(start, k - start + 1))); }
            else if (c == ']' && depth == 0) break;
        }
        return list;
    }

    public static Meta ReadMeta(string path) {
        string json = File.ReadAllText(path);
        Meta meta = new Meta();
        int i = json.IndexOf("\"test\"");
        if (i >= 0) {
            int open = json.IndexOf('{', i), close = json.IndexOf('}', open);
            foreach (KeyValuePair<string, string> kv in Flat(json.Substring(open, close - open + 1))) meta.fields[kv.Key] = kv.Value;
        }
        if (!meta.fields.ContainsKey("name")) meta.fields["name"] = Path.GetFileNameWithoutExtension(path);
        return meta;
    }

    /// <summary>
    /// Load a scenario file into a fresh headless board, attach this AI to Blue and the opponent
    /// the test block names (or <paramref name="opponentOverride"/>) to Red.
    /// </summary>
    public static Loaded Load(string path, string opponentOverride, Action<AIProfile> tweak) {
        return Load(path, opponentOverride, tweak, tweak);
    }

    /// <param name="tweakRed">Profile tweak for Red when it is played by this AI ("Full").</param>
    public static Loaded Load(string path, string opponentOverride, Action<AIProfile> tweak, Action<AIProfile> tweakRed) {
        string json = File.ReadAllText(path);
        Loaded l = new Loaded { path = path, meta = ReadMeta(path) };
        Match w = Regex.Match(json, "\"width\"\\s*:\\s*(\\d+)");
        Board = w.Success ? int.Parse(w.Groups[1].Value) / 2 : 7;
        Rig.NewGame(Board);
        List<HexTile> cities = new List<HexTile>();
        foreach (Dictionary<string, string> t in Array(json, "tiles")) {
            HexTile tile = Rig.hg.get(int.Parse(t["x"]), int.Parse(t["y"]), int.Parse(t["z"]));
            if (tile == null) continue;
            // City was a terrain; it is a building now (as the game's loader does).
            if (t["terrain"] == "City") { tile.terrain = Terrain("Grassland"); cities.Add(tile); }
            else tile.terrain = Terrain(t["terrain"]);
            string under;
            if (t.TryGetValue("under", out under) && !string.IsNullOrEmpty(under)) tile.pendingUnder = Terrain(under);
        }
        l.ai = Rig.AddPlayer("Blue", AI_ID);
        l.other = Rig.AddPlayer("Red", OTHER_ID);
        // Any other sides, and every side's team (allies), from the file's players (older files: Blue and Red, no teams).
        Dictionary<long, Player> byId = new Dictionary<long, Player> { { AI_ID, l.ai }, { OTHER_ID, l.other } };
        l.sides.Add(l.ai); l.sides.Add(l.other);
        foreach (Dictionary<string, string> pd in Array(json, "players")) {
            long id; if (!pd.ContainsKey("id") || !long.TryParse(pd["id"], out id)) continue;
            Player side;
            if (!byId.TryGetValue(id, out side)) { side = Rig.AddPlayer(pd.ContainsKey("personal_name") ? pd["personal_name"] : "Side " + id, id); byId[id] = side; l.sides.Add(side); }
            int team; if (pd.ContainsKey("team") && int.TryParse(pd["team"], out team)) side.team = team;
            // A board saved in play (a game log's snapshot) has each side's money and whether it is out, as the game's loader reads them.
            int money; if (pd.ContainsKey("money") && int.TryParse(pd["money"], out money)) side.money = money;
            if (pd.ContainsKey("eliminated") && pd["eliminated"] == "true") side.eliminated = true;
            if (pd.ContainsKey("eliminable") && pd["eliminable"] == "false") side.eliminable = false;
            if (pd.ContainsKey("bystander") && pd["bystander"] == "true") side.bystander = true;
            if (pd.ContainsKey("bannedUnits")) side.bannedUnits = pd["bannedUnits"];
            // A side's faction (its versions of units: what a spawn makes, what a filter's kind names), as the game's loader sets it.
            if (pd.ContainsKey("factionName") && !string.IsNullOrEmpty(pd["factionName"])) side.faction = GameAssets.Faction(pd["factionName"]);
        }
        Func<long, Player> sideOf = id => { Player s; return byId.TryGetValue(id, out s) ? s : null; };
        foreach (Dictionary<string, string> b in Array(json, "buildings")) {
            HexTile at = Rig.hg.get(int.Parse(b["x"]), int.Parse(b["y"]), int.Parse(b["z"]));
            if (at == null || at.building != null) continue;
            long oid = b.ContainsKey("owner_id") ? long.Parse(b["owner_id"]) : -1;
            Player owner = sideOf(oid);
            Building made = Rig.PlaceBuilding(b["gameobject_name"].Replace("(Clone)", "").Trim(), owner, at.x, at.y);
            int n;
            if (b.ContainsKey("capturePoints") && int.TryParse(b["capturePoints"], out n) && (n > 0 || owner == null)) made.capturePoints = n;
            if (b.ContainsKey("supplies") && int.TryParse(b["supplies"], out n)) made.supplies = n;
            if (b.ContainsKey("income") && int.TryParse(b["income"], out n)) made.income = n;   // (as the game's loader: a board saved in play keeps what it was earning)
            long cid = b.ContainsKey("capturingPlayerId") ? long.Parse(b["capturingPlayerId"]) : -1;
            made.capturingPlayer = sideOf(cid);
        }
        foreach (HexTile c in cities) if (c.building == null) Rig.PlaceBuilding("City", null, c.x, c.y);
        // Units by their place in the file (null: none made); cargo (transporterIndexPlusOne, as the
        // game writes it) goes aboard its transport once every unit exists.
        List<Unit> byIndex = new List<Unit>();
        List<KeyValuePair<Unit, int>> aboard = new List<KeyValuePair<Unit, int>>();
        foreach (Dictionary<string, string> u in Array(json, "units")) {
            Player owner = sideOf(long.Parse(u["owner_id"])) ?? l.other;
            string prefab = u["gameobject_name"].Replace("(Clone)", "").Trim();
            HexTile at = Rig.hg.get(int.Parse(u["x"]), int.Parse(u["y"]), int.Parse(u["z"]));
            // TempHQ is retired: an HQ unit in an older file becomes the HQ building.
            if (prefab == "TempHQ") { if (at.building == null) Rig.PlaceBuilding("HQ", owner, at.x, at.y); byIndex.Add(null); continue; }
            int carriedBy;
            bool cargo = u.ContainsKey("transporterIndexPlusOne") && int.TryParse(u["transporterIndexPlusOne"], out carriedBy) && carriedBy > 0;
            Unit unit;
            if (cargo) {
                unit = Rig.Clone(PrefabLoader.Load(prefab));
                unit.owner = owner; unit.tile = at; unit.path = new List<HexTile>(); unit.transported = new List<Unit>(); unit.active = true;
                Rig.uc.units.Add(unit); owner.units.Add(unit);
                aboard.Add(new KeyValuePair<Unit, int>(unit, int.Parse(u["transporterIndexPlusOne"]) - 1));
            } else unit = Rig.Spawn(PrefabLoader.Load(prefab), owner, at.x, at.y);
            byIndex.Add(unit);
            PrefabLoader.AttachHubIfAny(prefab, unit);
            int n;
            if (u.ContainsKey("Strength") && int.TryParse(u["Strength"], out n)) unit.Strength = n;
            if (u.ContainsKey("supplies") && int.TryParse(u["supplies"], out n)) unit.supplies = n;
            if (u.ContainsKey("ammo") && int.TryParse(u["ammo"], out n)) unit.ammo = n;
            if (u.ContainsKey("fuel") && int.TryParse(u["fuel"], out n)) unit.fuel = n;
            if (u.ContainsKey("suppressed") && int.TryParse(u["suppressed"], out n)) unit.suppressed = Math.Min(n, unit.Strength);
            if (u.ContainsKey("personalName")) unit.personal_name = u["personalName"];
        }
        foreach (KeyValuePair<Unit, int> kv in aboard) {
            Unit transport = kv.Value >= 0 && kv.Value < byIndex.Count ? byIndex[kv.Value] : null;
            if (transport == null) continue;
            kv.Key.tile = transport.tile;
            kv.Key.trasnporter = transport;
            transport.transported.Add(kv.Key);
        }

        AIProfile profile = ScriptableObject.CreateInstance<AIProfile>();
        profile.annotateBoard = false;
        if (tweak != null) tweak(profile);
        Rig.AttachAI(l.ai, profile);
        string opponent = opponentOverride ?? l.meta.Get("opponent", "Legacy");
        if (opponent == "Full") {
            AIProfile p2 = ScriptableObject.CreateInstance<AIProfile>();
            p2.annotateBoard = false;
            if (tweakRed != null) tweakRed(p2);
            Rig.AttachAI(l.other, p2);
        } else if (opponent == "Greedy") Rig.AttachBaseline(l.other, AIKind.Greedy);
        else if (opponent == "Legacy") Rig.AttachBaseline(l.other, AIKind.Legacy);
        // "Human": nobody acts for Red; the harness ends its turns.

        string rules = Environment.GetEnvironmentVariable("RULES") ?? l.meta.Get("rules", "standard");
        Rig.gc.rules = GameController.ParseRules(rules);
        // Purchases: PURCHASES=on|off, else the file's (test block or top level), else the rules' default.
        Func<string, string> top = key => { Match m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"([^\"]*)\""); return m.Success ? m.Groups[1].Value : null; };
        Rig.gc.ApplyPurchaseRules(Environment.GetEnvironmentVariable("PURCHASES") ?? l.meta.Get("purchases", null) ?? top("purchases"),
                                  l.meta.Get("allowedUnits", null) ?? top("allowedUnits"));
        Rig.gc.roundLimit = l.meta.GetInt("rounds", 30);
        // Fog of war: FOG=on|off, else the file's (test block or top level), else off.
        Rig.gc.fogOfWar = GameController.ParseFog(Environment.GetEnvironmentVariable("FOG") ?? l.meta.Get("fog", null) ?? top("fog"));
        FogOfWar.Reset();
        // Allies: ALLIES=on|off, else the file's, else on (sides on one team are allies).
        string allies = Environment.GetEnvironmentVariable("ALLIES") ?? top("allies");
        Rig.gc.alliances = string.IsNullOrEmpty(allies) || GameController.ParseFog(allies);
        // A side the scenario keeps in (Player.eliminable: false in its players entry).
        foreach (Player side in l.sides) {
            Match e = Regex.Match(json, "\"id\"\\s*:\\s*" + side.id + "\\s*,[^\\]]*?\"eliminable\"\\s*:\\s*(true|false)");
            if (e.Success) side.eliminable = e.Groups[1].Value == "true";
        }
        string active = Regex.Match(json, "\"active\"\\s*:\\s*(\\d+)").Groups[1].Value;
        Rig.gc.activePlayer = active == OTHER_ID.ToString() ? l.other : l.ai;
        // The round it was saved on (a board saved in play), as the game's loader reads it (ScenarioLoader.DayOf).
        {
            Defective.JSON.JSONObject whole = new Defective.JSON.JSONObject(json);
            Defective.JSON.JSONObject day = whole.GetField("day");
            if (day != null && day.isNumber) Rig.gc.days = (int)day.longValue;
        }
        // Strikes in the air and ground lit up, as the game's loader puts them back (ScenarioLoader.LoadStrikes).
        foreach (Dictionary<string, string> s in Array(json, Strikes.FileKey)) {
            Func<string, int> n = k => { int v; return s.ContainsKey(k) && int.TryParse(s[k], out v) ? v : 0; };
            new StrikeData { owner_id = s.ContainsKey("owner_id") ? long.Parse(s["owner_id"]) : -1, kind = s.ContainsKey("kind") ? s["kind"] : "", strength = n("strength"), veterancy = n("veterancy"),
                             attackBonus = n("attackBonus"), fromX = n("fromX"), fromY = n("fromY"), x = n("x"), y = n("y"), day = n("day"),
                             seenBy = s.ContainsKey("seenBy") ? s["seenBy"] : "" }.Load();
        }
        foreach (Dictionary<string, string> s in Array(json, Strikes.LitKey)) {
            Func<string, int> n = k => { int v; return s.ContainsKey(k) && int.TryParse(s[k], out v) ? v : 0; };
            Strikes.LoadLit(s.ContainsKey("owner_id") ? long.Parse(s["owner_id"]) : -1, n("x"), n("y"), n("radius"));
        }
        // The scenario's script (its triggers), as the game loads it (ScenarioLoader); none: no triggers.
        ScenarioScript.LoadFromBoard(json.Contains("\"" + ScenarioScript.FileKey + "\"") ? new Defective.JSON.JSONObject(json) : null, path);
        return l;
    }

    /// <summary>Play the active player's whole turn, whoever it is.</summary>
    public static void PlayTurn() {
        GameController gc = Rig.gc;
        Player active = gc.activePlayer;
        if (active == null || active.eliminated) { gc.EndTurn(); return; }
        AIPlayer full = active.gameObject.GetComponent<AIPlayer>();
        HexTactica.OldAI.OldAIPlayer old = active.gameObject.GetComponent<HexTactica.OldAI.OldAIPlayer>();
        BaselineAIPlayer baseline = active.gameObject.GetComponent<BaselineAIPlayer>();
        if (old != null && old.enabled) old.PlayWholeTurn();
        else if (full != null) full.PlayWholeTurn();
        else if (baseline != null) baseline.PlayWholeTurn();
        else gc.EndTurn();
    }

    /// <summary>Material: strength times material worth, every unit.</summary>
    public static int Material(Player p) {
        float m = 0;
        foreach (Unit u in p.units) if (u != null) m += u.Strength * AIScore.Cost(u);
        return (int)m;
    }
}
