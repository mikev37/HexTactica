using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace HexTactica.Testing {

    /// <summary>
    /// Reads unit stats straight out of the project's .prefab YAML, so tests run
    /// against the units the game actually ships rather than invented fixtures.
    ///
    /// Only scalar fields are read. A prefab is a multi-document YAML file; the Unit
    /// component is the MonoBehaviour document that has a "Firepower:" key, and the
    /// SupplyPoint is the one with a "producer:" key.
    /// </summary>
    public static class PrefabLoader {

        public static string AssetsRoot = "../HexTactica/Assets";

        static readonly Dictionary<string, Unit> cache = new Dictionary<string, Unit>();
        static readonly Dictionary<string, Dictionary<string, string>> hubCache =
            new Dictionary<string, Dictionary<string, string>>();

        public static bool Has(string name) {
            return File.Exists(PathFor(name));
        }

        /// <summary>
        /// Resources.LoadAll as the harness has it (GameAssets): unit and building prefabs as their game objects, terrains,
        /// from the project's Resources folders.
        /// </summary>
        public static object[] ResourcesProvider(Type type, string path) {
            List<object> r = new List<object>();
            if (type == typeof(GameObject) && (path == "Units" || path == GameAssets.CampaignUnitsFolder)) {
                if (!Directory.Exists(Root(path))) return r.ToArray();
                foreach (string f in Directory.GetFiles(Root(path), "*.prefab", SearchOption.AllDirectories)) {
                    string n = Path.GetFileNameWithoutExtension(f);
                    // The archetype, as in Unity: Resources.LoadAll gives the same prefab every building's list points at, so a
                    // unit looked up by name (GameAssets.Unit: a replay's purchase) is the one a building offers.
                    try { Unit u = Archetype(n); u.name = n; u.gameObject.name = n; r.Add(u.gameObject); } catch (Exception) { }
                }
            } else if (type == typeof(GameObject) && (path == "Buildings" || path == GameAssets.CampaignBuildingsFolder)) {
                string dir = path == "Buildings" ? Path.Combine(Root("Buildings"), "Prefabs") : Root(path);
                if (!Directory.Exists(dir)) return r.ToArray();
                foreach (string f in Directory.GetFiles(dir, "*.prefab")) {
                    string n = Path.GetFileNameWithoutExtension(f);
                    try { Building b = LoadBuilding(n); b.name = n; b.gameObject.name = n; r.Add(b.gameObject); } catch (Exception) { }
                }
            } else if (type == typeof(Faction) && path == "Factions") {
                // A faction's versions of units, read from its .asset (replacements, removed, extras: prefabs by GUID).
                Dictionary<string, string> byGuid = new Dictionary<string, string>();
                foreach (string f in Directory.GetFiles(Root("Units"), "*.prefab.meta", SearchOption.AllDirectories)) {
                    foreach (string line in File.ReadAllLines(f))
                        if (line.StartsWith("guid: ")) { byGuid[line.Substring(6).Trim()] = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(f)); break; }
                }
                string dir = Root("Factions");
                if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir, "*.asset")) {
                    try { r.Add(LoadFaction(f, byGuid)); } catch (Exception) { }
                }
            } else if (type == typeof(TerrainData) && path == "Tiles") {
                foreach (string f in Directory.GetFiles(Root("Tiles"), "*.asset", SearchOption.AllDirectories)) {
                    try { TerrainData t = ScenarioFile.Terrain(Path.GetFileNameWithoutExtension(f)); if (t != null) r.Add(t); } catch (Exception) { }
                }
            }
            return r.ToArray();
        }

        static readonly System.Text.RegularExpressions.Regex GuidRef = new System.Text.RegularExpressions.Regex(@"guid: ([0-9a-f]+)");

        /// <summary>A Faction from its .asset: its name, and its replacements, removed units and extras as unit archetypes (by prefab GUID).</summary>
        static Faction LoadFaction(string file, Dictionary<string, string> byGuid) {
            Faction fa = ScriptableObject.CreateInstance<Faction>();
            fa.name = Path.GetFileNameWithoutExtension(file);
            fa.replacements = new List<Faction.Replacement>(); fa.removed = new List<Unit>(); fa.extras = new List<Faction.Extra>(); fa.unitlist = new List<Unit>();
            Func<string, Unit> unitOf = line => {
                System.Text.RegularExpressions.Match m = GuidRef.Match(line);
                string n;
                if (!m.Success || !byGuid.TryGetValue(m.Groups[1].Value, out n)) return null;
                try { Unit u = Archetype(n); u.name = n; return u; } catch (Exception) { return null; }
            };
            string section = "";
            Faction.Replacement pending = null;
            foreach (string raw in File.ReadAllLines(file)) {
                string line = raw.TrimEnd();
                if (!line.StartsWith(" ")) continue;
                string t = line.Trim();
                if (line.StartsWith("  ") && !line.StartsWith("   ") && !t.StartsWith("-")) { section = t.Split(':')[0]; continue; }
                if (section == "replacements") {
                    if (t.StartsWith("- original:")) pending = new Faction.Replacement { original = unitOf(t) };
                    else if (t.StartsWith("replacement:") && pending != null) { pending.replacement = unitOf(t); if (pending.original != null && pending.replacement != null) fa.replacements.Add(pending); pending = null; }
                } else if (section == "removed" && t.StartsWith("- ")) { Unit u = unitOf(t); if (u != null) fa.removed.Add(u); }
                else if (section == "extras" && t.StartsWith("- unit:")) { Unit u = unitOf(t); if (u != null) fa.extras.Add(new Faction.Extra { unit = u }); }
            }
            return fa;
        }

        /// <summary>A folder of the project's assets: under Resources (where the game loads them by name), else at the top.</summary>
        public static string Root(string sub) {
            string r = Path.Combine(AssetsRoot, "Resources", sub);
            return Directory.Exists(r) ? r : Path.Combine(AssetsRoot, sub);
        }

        /// <summary>Every unit prefab by name, in any folder under Units (faction variants have their own folders).</summary>
        static Dictionary<string, string> unitFiles;
        static string PathFor(string name) {
            if (unitFiles == null) {
                unitFiles = new Dictionary<string, string>();
                foreach (string folder in new[] { Root("Units"), Root(GameAssets.CampaignUnitsFolder) }) {
                    if (!Directory.Exists(folder)) continue;
                    foreach (string f in Directory.GetFiles(folder, "*.prefab", SearchOption.AllDirectories)) {
                        string n = Path.GetFileNameWithoutExtension(f);
                        if (!unitFiles.ContainsKey(n)) unitFiles[n] = f;
                    }
                }
            }
            string p;
            if (unitFiles.TryGetValue(name, out p)) return p;
            string now;
            // A unit renamed since the file was saved loads as the game loads it (LevelEditor.RenamedUnit).
            if ((now = LevelEditor.RenamedUnit(name)) != null && unitFiles.TryGetValue(now, out p)) return p;
            return Path.Combine(Root("Units"), name + ".prefab");
        }

        /// <summary>A fresh archetype built from the prefab. Throws if the prefab is missing.</summary>
        /// <summary>
        /// The one object a building's list holds for a unit it builds: as in Unity, where every building's list points at
        /// the same prefab. (Each building had its own copy here, so "the same unit at another facility" never matched.)
        /// </summary>
        static readonly Dictionary<string, Unit> archetypes = new Dictionary<string, Unit>();
        public static Unit Archetype(string name) {
            Unit a;
            if (!archetypes.TryGetValue(name, out a)) { a = Load(name); AttachHubIfAny(name, a); archetypes[name] = a; }
            return a;
        }

        public static Unit Load(string name) {
            Unit cached;
            if (!cache.TryGetValue(name, out cached)) {
                cached = Parse(name);
                cache[name] = cached;
            }
            return Rig.Clone(cached);
        }

        /// <summary>Attach the prefab's SupplyPoint, if it has one, with its real range and producer flag.</summary>
        public static SupplyPoint AttachHubIfAny(string name, Unit unit) {
            Dictionary<string, string> hub;
            if (!hubCache.TryGetValue(name, out hub) || hub == null) return null;
            SupplyPoint sp = unit.gameObject.AddComponent<SupplyPoint>();
            sp.myUnit = unit;
            sp.range = ParseInt(hub, "range", 4);
            sp.producer = ParseInt(hub, "producer", 0) != 0;
            return sp;
        }

        /// <summary>A unit prefab's serialized Unit and SupplyPoint fields (and their documents' ids), and its carries list.</summary>
        class Doc {
            public Dictionary<string, string> unit, hub;
            public string unitId, hubId;
            public List<Locomotion> carries = new List<Locomotion>();
        }

        /// <summary>
        /// Read a unit prefab. A prefab variant (Truck Variant, say) has no Unit document of its own:
        /// it is its base prefab with the changes listed on the instance of it at its root, applied here
        /// (scalar fields, and the carries list).
        /// </summary>
        static Doc Read(string name, int depth = 0) {
            string text = File.ReadAllText(PathFor(name)).Replace("\r", "");
            string[] docs = text.Split(new[] { "\n--- " }, StringSplitOptions.None);
            Doc d = new Doc();
            foreach (string doc in docs) {
                Dictionary<string, string> f = Fields(doc);
                string id = DocId(doc);
                if (f.ContainsKey("Firepower")) { d.unit = f; d.unitId = id; }
                else if (f.ContainsKey("producer")) { d.hub = f; d.hubId = id; }
            }
            if (d.unit != null) { d.carries = Carries(text); return d; }
            if (depth > 4) throw new Exception("no Unit component in " + name);
            // A variant: the root instance's source prefab, then its changes.
            foreach (string doc in docs) {
                if (!doc.StartsWith("!u!1001 ")) continue;
                if (!doc.Contains("m_TransformParent: {fileID: 0}")) continue;
                int sp = doc.IndexOf("m_SourcePrefab:");
                int spEnd = sp >= 0 ? doc.IndexOf('\n', sp) : -1;
                string guid = sp >= 0 ? GuidIn(spEnd >= 0 ? doc.Substring(sp, spEnd - sp) : doc.Substring(sp)) : null;
                string baseName = guid != null ? AssetByGuid(Path.Combine(Root("Units")), "*.prefab.meta", guid) : null;
                if (baseName == null || baseName == name) continue;
                Doc b = Read(baseName, depth + 1);
                Doc v = new Doc { unit = new Dictionary<string, string>(b.unit), unitId = b.unitId, hub = b.hub != null ? new Dictionary<string, string>(b.hub) : null, hubId = b.hubId, carries = new List<Locomotion>(b.carries) };
                string[] lines = doc.Split('\n');
                int carriesSize = -1, attacksSize = -1;
                Dictionary<int, int> carriesAt = new Dictionary<int, int>(), attacksAt = new Dictionary<int, int>();
                for (int i = 0; i + 2 < lines.Length; i++) {
                    if (!lines[i].TrimStart().StartsWith("- target:")) continue;
                    int fi = lines[i].IndexOf("fileID: ");
                    if (fi < 0) continue;
                    int te = fi + 8;
                    while (te < lines[i].Length && char.IsDigit(lines[i][te])) te++;
                    string target = lines[i].Substring(fi + 8, te - fi - 8);
                    string path = lines[i + 1].Trim().StartsWith("propertyPath:") ? lines[i + 1].Trim().Substring("propertyPath:".Length).Trim().Trim('\'') : null;
                    string value = lines[i + 2].Trim().StartsWith("value:") ? lines[i + 2].Trim().Substring("value:".Length).Trim() : null;
                    if (path == null || value == null) continue;
                    Dictionary<string, string> into = target == v.unitId ? v.unit : target == v.hubId ? v.hub : null;
                    if (into == null) continue;
                    if (into == v.unit && path == "carries.Array.size") { int n; if (int.TryParse(value, out n)) carriesSize = n; continue; }
                    if (into == v.unit && path.StartsWith("carries.Array.data[")) {
                        int k, val;
                        if (int.TryParse(path.Substring(19).TrimEnd(']'), out k) && int.TryParse(value, out val)) carriesAt[k] = val;
                        continue;
                    }
                    if (into == v.unit && path == "attacksLocomotion.Array.size") { int n; if (int.TryParse(value, out n)) attacksSize = n; continue; }
                    if (into == v.unit && path.StartsWith("attacksLocomotion.Array.data[")) {
                        int k, val;
                        if (int.TryParse(path.Substring("attacksLocomotion.Array.data[".Length).TrimEnd(']'), out k) && int.TryParse(value, out val)) attacksAt[k] = val;
                        continue;
                    }
                    if (path.Contains(".") || value.Length == 0) continue;
                    into[path] = value;
                }
                if (attacksSize >= 0 || attacksAt.Count > 0) {
                    // The base's checklist (as the prefab saved it, else every kind), with this variant's changes, packed back as Unity writes it.
                    List<int> was = new List<int>();
                    string baseHex;
                    if (v.unit.TryGetValue("attacksLocomotion", out baseHex)) was = PackedInts(baseHex.Trim());
                    else foreach (Locomotion l in Enum.GetValues(typeof(Locomotion))) was.Add((int)l);
                    int size = attacksSize >= 0 ? attacksSize : was.Count;
                    System.Text.StringBuilder hex = new System.Text.StringBuilder();
                    for (int k = 0; k < size; k++) {
                        int val = attacksAt.ContainsKey(k) ? attacksAt[k] : (k < was.Count ? was[k] : 0);
                        for (int byteI = 0; byteI < 4; byteI++) hex.Append(((val >> (8 * byteI)) & 0xFF).ToString("x2"));
                    }
                    v.unit["attacksLocomotion"] = hex.ToString();
                }
                if (carriesSize >= 0) {
                    List<Locomotion> c = new List<Locomotion>();
                    for (int k = 0; k < carriesSize; k++) c.Add(carriesAt.ContainsKey(k) ? (Locomotion)carriesAt[k] : (k < v.carries.Count ? v.carries[k] : Locomotion.Boots));
                    v.carries = c;
                } else foreach (KeyValuePair<int, int> kv in carriesAt) if (kv.Key < v.carries.Count) v.carries[kv.Key] = (Locomotion)kv.Value;
                // Seen from a prefab built on this one, its objects have Unity's derived ids (the source object's id
                // XOR the prefab instance's, top bit clear): a variant of a variant (Transport Helo on Gunship on
                // Tank) targets those.
                string inst = DocId(doc);
                v.unitId = Derived(v.unitId, inst);
                v.hubId = Derived(v.hubId, inst);
                return v;
            }
            throw new Exception("no Unit component in " + name);
        }

        /// <summary>Unity's id for an object of a nested prefab: (source id XOR instance id) with the top bit clear.</summary>
        static string Derived(string id, string instance) {
            long a, b;
            if (id == null || instance == null || !long.TryParse(id, out a) || !long.TryParse(instance, out b)) return id;
            return ((a ^ b) & long.MaxValue).ToString();
        }

        /// <summary>The id of a YAML document ("!u!114 &amp;9081080694409079478" gives 9081080694409079478).</summary>
        static string DocId(string doc) {
            int amp = doc.IndexOf('&');
            int nl = doc.IndexOf('\n');
            if (amp < 0 || (nl >= 0 && amp > nl)) return null;
            int end = amp + 1;
            while (end < doc.Length && char.IsDigit(doc[end])) end++;
            return doc.Substring(amp + 1, end - amp - 1);
        }

        static Unit Parse(string name) {
            Doc d = Read(name);
            Dictionary<string, string> unitFields = d.unit;
            Dictionary<string, string> hubFields = d.hub;
            hubCache[name] = hubFields;

            Unit u = Rig.New<Unit>();
            u.name = name;
            u.personal_name = name;
            u.path = new List<HexTile>();
            u.transported = new List<Unit>();

            foreach (FieldInfo fi in SerializedFields(typeof(Unit))) {
                string raw;
                if (!unitFields.TryGetValue(fi.Name, out raw) && !unitFields.TryGetValue(SerializedName(fi), out raw)) continue;
                try {
                    if (fi.FieldType == typeof(int)) fi.SetValue(u, int.Parse(raw, CultureInfo.InvariantCulture));
                    else if (fi.FieldType == typeof(float)) fi.SetValue(u, float.Parse(raw, CultureInfo.InvariantCulture));
                    else if (fi.FieldType == typeof(bool)) fi.SetValue(u, raw.Trim() == "1");
                    else if (fi.FieldType.IsEnum) fi.SetValue(u, Enum.ToObject(fi.FieldType, int.Parse(raw)));
                } catch (FormatException) { /* complex value: skip */ }
            }
            // Lists: the locomotion types a transport carries.
            u.carries = new List<Locomotion>(d.carries);
            // What it can attack (Unit.attacksLocomotion), as the prefab ticks it; a prefab that never saved the field keeps the default (all).
            string attacks;
            if (unitFields.TryGetValue("attacksLocomotion", out attacks)) {
                u.attacksLocomotion = new List<Locomotion>();
                foreach (int v in PackedInts((attacks ?? "").Trim())) u.attacksLocomotion.Add((Locomotion)v);
            }
            // The terrain its strike leaves (Unit.craterTerrain), a reference to a terrain asset.
            string crater;
            if (unitFields.TryGetValue("craterTerrain", out crater)) {
                string g = GuidIn(crater);
                string terrain = g != null ? AssetByGuid(Path.Combine(Root("Tiles")), "*.asset.meta", g) : null;
                u.craterTerrain = terrain != null ? ScenarioFile.Terrain(terrain) : null;
            }
            return u;
        }

        /// <summary>The carries list of a prefab's Unit (as a YAML list, or as Unity's hex string of little-endian ints).</summary>
        /// <summary>A packed int list as Unity writes it: 8 hex digits per int, little-endian.</summary>
        static List<int> PackedInts(string hex) {
            List<int> r = new List<int>();
            for (int k = 0; k + 8 <= hex.Length; k += 8) {
                int v = 0; bool ok = true;
                for (int byteI = 0; byteI < 4; byteI++) {
                    int bv;
                    if (!int.TryParse(hex.Substring(k + byteI * 2, 2), System.Globalization.NumberStyles.HexNumber, null, out bv)) { ok = false; break; }
                    v |= bv << (8 * byteI);
                }
                if (ok) r.Add(v);
            }
            return r;
        }

        static List<Locomotion> Carries(string text) {
            List<Locomotion> carries = new List<Locomotion>();
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++) {
                if (lines[i].StartsWith("  carries: ") && lines[i].Trim() != "carries:") {
                    string hex = lines[i].Substring("  carries: ".Length).Trim();
                    for (int k = 0; k + 8 <= hex.Length; k += 8) {
                        int v = 0; bool ok = true;
                        for (int byteI = 0; byteI < 4; byteI++) {
                            int bv;
                            if (!int.TryParse(hex.Substring(k + byteI * 2, 2), System.Globalization.NumberStyles.HexNumber, null, out bv)) { ok = false; break; }
                            v |= bv << (8 * byteI);
                        }
                        if (ok) carries.Add((Locomotion)v);
                    }
                    break;
                }
                if (lines[i] != "  carries:") continue;
                for (int j = i + 1; j < lines.Length && lines[j].StartsWith("  - "); j++) carries.Add((Locomotion)int.Parse(lines[j].Substring(4).Trim()));
                break;
            }
            return carries;
        }

        static readonly Dictionary<string, Building> buildingCache = new Dictionary<string, Building>();

        public static bool HasBuilding(string name) {
            return File.Exists(Path.Combine(Root("Buildings"), "Prefabs", name + ".prefab"));
        }

        /// <summary>
        /// A building archetype from Assets/Buildings/Prefabs/&lt;name&gt;.prefab: its Building fields,
        /// footprint, services, build list (unit prefab names) and ground terrain.
        /// </summary>
        /// <summary>The fields Unity serializes: public ones, and private ones marked [SerializeField] (a property's backing field).</summary>
        public static List<FieldInfo> SerializedFields(Type t) {
            List<FieldInfo> list = new List<FieldInfo>();
            foreach (FieldInfo fi in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)) {
                if (fi.IsInitOnly) continue;
                if (fi.IsPublic || fi.GetCustomAttributes(typeof(SerializeField), false).Length > 0) list.Add(fi);
            }
            return list;
        }

        /// <summary>
    /// A field's old name if it was renamed ([FormerlySerializedAs]): a prefab saved before the rename
    /// has it under that name, one saved since under the field's own (both are read, as Unity does).
    /// </summary>
        public static string SerializedName(FieldInfo fi) {
            object[] old = fi.GetCustomAttributes(typeof(UnityEngine.Serialization.FormerlySerializedAsAttribute), false);
            return old.Length > 0 ? ((UnityEngine.Serialization.FormerlySerializedAsAttribute)old[0]).oldName : fi.Name;
        }

        public static Building LoadBuilding(string name) {
            Building cached;
            if (!buildingCache.TryGetValue(name, out cached)) {
                cached = ParseBuilding(name);
                buildingCache[name] = cached;
            }
            Building b = Rig.New<Building>();
            b.name = cached.name;
            b.gameObject.name = cached.name;   // what a save writes for it (GameLog, LevelEditor), as in Unity
            foreach (FieldInfo fi in SerializedFields(typeof(Building))) {
                object v = fi.GetValue(cached);
                if (v is List<Locomotion>) v = new List<Locomotion>((List<Locomotion>)v);
                else if (v is List<Unit>) v = new List<Unit>((List<Unit>)v);
                fi.SetValue(b, v);
            }
            b.tile = null;
            b.owner = null;
            return b;
        }

        static Building ParseBuilding(string name) {
            string path = Path.Combine(Root("Buildings"), "Prefabs", name + ".prefab");
            if (!File.Exists(path)) path = Path.Combine(Root(GameAssets.CampaignBuildingsFolder), name + ".prefab");   // (campaign-only buildings)
            string text = File.ReadAllText(path);
            string doc = null;
            foreach (string d in text.Split(new[] { "\n--- " }, StringSplitOptions.None)) if (d.Contains("\n  supplyRange:")) doc = d;
            if (doc == null) throw new Exception("no Building component in " + name);
            Dictionary<string, string> f = Fields(doc);
            Building b = Rig.New<Building>();
            b.name = name;
            foreach (FieldInfo fi in SerializedFields(typeof(Building))) {
                string raw;
                if (!f.TryGetValue(fi.Name, out raw) && !f.TryGetValue(SerializedName(fi), out raw)) continue;
                try {
                    if (fi.FieldType == typeof(int)) fi.SetValue(b, int.Parse(raw, CultureInfo.InvariantCulture));
                    else if (fi.FieldType == typeof(float)) fi.SetValue(b, float.Parse(raw, CultureInfo.InvariantCulture));
                    else if (fi.FieldType == typeof(bool)) fi.SetValue(b, raw.Trim() == "1");
                    else if (fi.FieldType == typeof(string)) fi.SetValue(b, raw);
                    else if (fi.FieldType.IsEnum) fi.SetValue(b, Enum.ToObject(fi.FieldType, int.Parse(raw)));
                } catch (FormatException) { }
            }
            b.services = new List<Locomotion>();
            b.buildable = new List<Unit>();
            List<string> lines = new List<string>(doc.Split('\n'));
            for (int i = 0; i < lines.Count; i++) {
                string l = lines[i];
                if (l.StartsWith("  services:")) {
                    // Unity writes an int list either as "- n" lines or packed on the line as hex (4 bytes each, little-endian, then "i").
                    string packed = l.Substring("  services:".Length).Trim();
                    if (packed.Length > 0) foreach (int v in PackedInts(packed)) b.services.Add((Locomotion)v);
                    for (int j = i + 1; j < lines.Count && lines[j].StartsWith("  - "); j++) b.services.Add((Locomotion)int.Parse(lines[j].Substring(4).Trim()));
                } else if (l.StartsWith("  buildable:")) {
                    for (int j = i + 1; j < lines.Count && lines[j].StartsWith("  - "); j++) {
                        string g = GuidIn(lines[j]);
                        string unit = g != null ? AssetByGuid(Path.Combine(Root("Units")), "*.prefab.meta", g) : null;
                        if (unit != null && Has(unit)) b.buildable.Add(Archetype(unit));   // as in Unity: the prefab carries its SupplyPoint
                    }
                } else if (l.StartsWith("  ground:")) {
                    string g = GuidIn(l);
                    string terrain = g != null ? AssetByGuid(Path.Combine(Root("Tiles")), "*.asset.meta", g) : null;
                    TerrainData td = terrain != null ? ScenarioFile.Terrain(terrain) : null;
                    b.ground = td;
                }
            }
            return b;
        }

        static string GuidIn(string line) {
            int i = line.IndexOf("guid: ");
            if (i < 0) return null;
            int j = line.IndexOf(',', i);
            return line.Substring(i + 6, (j < 0 ? line.Length : j) - i - 6).Trim();
        }

        /// <summary>The asset in <paramref name="dir"/> whose meta carries <paramref name="guid"/> (name without extensions).</summary>
        static string AssetByGuid(string dir, string pattern, string guid) {
            foreach (string meta in Directory.GetFiles(dir, pattern, SearchOption.AllDirectories)) {
                if (File.ReadAllText(meta).Contains("guid: " + guid)) {
                    string n = Path.GetFileName(meta);
                    return n.Substring(0, n.IndexOf('.'));
                }
            }
            return null;
        }

        /// <summary>Top-level scalar keys of one YAML document (exactly two-space indent).</summary>
        static Dictionary<string, string> Fields(string doc) {
            Dictionary<string, string> f = new Dictionary<string, string>();
            foreach (string line in doc.Split('\n')) {
                if (line.Length < 4 || line[0] != ' ' || line[1] != ' ' || line[2] == ' ') continue;
                int colon = line.IndexOf(':');
                if (colon < 0) continue;
                string key = line.Substring(2, colon - 2).Trim();
                string val = line.Substring(colon + 1).Trim();
                // (References are skipped, but for a terrain a strike leaves: Unit.craterTerrain.)
                if (val.Length == 0 || (val.StartsWith("{") && key != "craterTerrain")) continue;
                if (!f.ContainsKey(key)) f[key] = val;
            }
            return f;
        }

        static int ParseInt(Dictionary<string, string> d, string key, int fallback) {
            string raw;
            int v;
            if (d != null && d.TryGetValue(key, out raw) && int.TryParse(raw, out v)) return v;
            return fallback;
        }
    }
}
