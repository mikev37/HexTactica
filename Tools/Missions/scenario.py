#!/usr/bin/env python3
"""Read, check and edit a scenario file (.dat) from the command line, without Unity.

  scenario.py show  FILE [TRIGGER...]   sides, rules and one line per trigger; with names: those triggers in full
  scenario.py map   FILE [--fog]        the board as text: terrain, buildings, units, with a key
  scenario.py units FILE [SIDE]         one line per unit: side, kind, tile, name, strength, cargo
  scenario.py export FILE [OUT]         the triggers as a readable YAML file (only what differs from the defaults,
                                        conditions, actions and sides by name). OUT defaults to FILE with .triggers.yaml
  scenario.py import FILE [IN]          that YAML back into FILE's script, written exactly as Save Scenario writes it
  scenario.py check FILE...             names that point nowhere (parts, triggers, tags, markers, kinds, characters),
                                        tiles off the board, sides that don't exist
  scenario.py canon FILE                rewrite FILE in Save Scenario's layout (no other change)
  scenario.py schema                    regenerate schema.json from the game's code (after changing the trigger classes)

As a library (the mission builders use it): load(path) -> dict, save(path, dict), canon_script(script) -> text,
to_yaml(script, d) / from_yaml(text, d).

The script is written exactly as the game's ScenarioJson + Defective JSON pretty print would, from schema.json
(every field of every class, in the code's order, with its default). Nothing here runs the game: a write takes
well under a second.
"""
import json, os, re, struct, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
SCHEMA = json.load(open(os.path.join(HERE, "schema.json")))
CLASSES = {k: v for k, v in SCHEMA["classes"].items()}
ENUMS = SCHEMA["enums"]
SPECIAL_SIDES = SCHEMA["sides"]           # Any -1, Human -2, AI -3, Neutral -4
ENUM_NAMES = {e: {v: k for k, v in m.items()} for e, m in ENUMS.items()}

# ------------------------------------------------------------------ canonical writing (ScenarioJson + JSONObject)
def _r(x):
    """A float as JSONObject writes one: the float widened to double, then .NET's "R" (15 digits if they round-trip, else 17)."""
    x = struct.unpack("f", struct.pack("f", float(x)))[0]
    if x == int(x) and abs(x) < 1e15: return str(int(x))
    s = "%.15G" % x
    if float(s) != x: s = "%.17G" % x
    if "E" in s:
        m, e = s.split("E"); s = m + "E" + ("-" if e[0] == "-" else "+") + e.lstrip("+-").rjust(2, "0")
    return s

def _f32(x):
    """The shortest number that reads back as the same float (0.8, not 0.800000011920929)."""
    x32 = struct.unpack("f", struct.pack("f", float(x)))[0]
    if x32 == int(x32): return int(x32)
    for n in range(1, 10):
        y = float("%.*g" % (n, x32))
        if struct.unpack("f", struct.pack("f", y))[0] == x32: return y
    return x32

def _str(s):
    s = s.replace("\\", "/")
    for a, b in (("\b", "\\b"), ("\f", "\\f"), ("\n", "\\n"), ("\r", "\\r"), ("\t", "\\t"), ('"', '\\"')): s = s.replace(a, b)
    return '"' + s + '"'

def _read(t, v, default):
    """A value as ScenarioJson.Read takes it: the default where the file's value is missing or of the wrong kind."""
    if v is None: return default
    if t == "string": return v if isinstance(v, str) else (_r(v) if isinstance(v, (int, float)) and not isinstance(v, bool) else default)
    if t in ("int", "long") or t.startswith("enum:"):
        return int(v) if isinstance(v, (int, float)) and not isinstance(v, bool) else default
    if t == "float": return float(v) if isinstance(v, (int, float)) and not isinstance(v, bool) else default
    if t == "bool": return v if isinstance(v, bool) else default
    return v

def _write(t, v, depth):
    if t == "string": return _str(v)
    if t in ("int", "long") or t.startswith("enum:"): return str(int(v))
    if t == "float": return _r(v)
    if t == "bool": return "true" if v else "false"
    if t.startswith("list:"):
        it = t[5:]
        items = []
        for e in (v or []):
            if it.startswith("class:"):
                if it[6:] in CLASSES: items.append(_obj(it[6:], e, depth + 1))   # (a class the game doesn't serialize: nothing)
            else:
                e = _read(it, e, None)
                if e is not None: items.append(_write(it, e, depth + 1))
        if not items: return "[]"
        return "[\n" + ",\n".join("\t" * (depth + 1) + x for x in items) + "\n" + "\t" * depth + "]"
    if t.startswith("class:"): return _obj(t[6:], v, depth)
    raise ValueError(t)

def _is_default(t, val, default):
    """As ScenarioJson.IsDefault: a field at its default is not written (the game reads a missing field as its default)."""
    if t == "string": return (val or "") == (default or "")
    if t.startswith("list:"): return not val and not default
    if t.startswith("class:"): return False
    if t == "float": return float(val) == float(default)
    return val == default

def _obj(cls, v, depth):
    v = v if isinstance(v, dict) else {}
    out = []
    for f in CLASSES[cls]:
        t = f["type"]
        if t.startswith("class:") and t[6:] not in CLASSES: continue   # (not part of a scenario's script: ScenarioJson skips it)
        if t.startswith("list:") or t.startswith("class:"): val = v.get(f["name"]) if isinstance(v.get(f["name"]), (list, dict)) else None
        else: val = _read(t, v.get(f["name"]), f["default"])
        if _is_default(t, val, f["default"]): continue
        out.append("\t" * (depth + 1) + '"' + f["name"] + '":' + _write(t, val, depth + 1))
    if not out: return "{}"
    return "{\n" + ",\n".join(out) + "\n" + "\t" * depth + "}"

def canon_script(script):
    """The script section as Save Scenario writes it (state included, as a saved game keeps it)."""
    return _obj("ScenarioScriptData", script, 0)

def _c(o): return json.dumps(o, separators=(",", ":"), ensure_ascii=False)

PLAYER = ["personal_name", "id", "displayColor", "factionName", "AI", "aiProfile", "factionLocked", "money", "eliminated", "eliminable", "team", "bystander", "bannedUnits"]
PLAYER_DEFAULT = {"aiProfile": "", "factionLocked": False, "money": 0, "eliminated": False, "eliminable": True, "team": 0, "bystander": False, "bannedUnits": ""}
def _player(p):
    r = {k: p[k] if k in p else PLAYER_DEFAULT.get(k) for k in PLAYER}
    for k in p:
        if k not in r: r[k] = p[k]
    return r

def dumps(d):
    """The whole file as LevelEditor.BoardJson writes it."""
    tiles = sorted(d["tiles"], key=lambda t: (t["x"], -t["y"]))
    s = "{\n\"width\":" + str(d["width"]) + ",\n \"tiles\":[" + ",".join(_c(t) for t in tiles) + "\n]"
    if d.get("players"):
        s += ",\n\n\"players\":[" + ",".join(_c(_player(p)) for p in d["players"]) + "\n],\n"
        s += "\n\"active\":" + str(d.get("active", 0)) + ",\n\"day\":" + str(d.get("day", 0))
        for k in ("purchases", "allowedUnits", "fog", "factionSpecialUnits", "allies", "fixedRules", "rules"):
            s += ",\n\"" + k + "\":" + _c(d.get(k, ""))
    if d.get("buildings"): s += ",\n\n\"buildings\":[" + ",".join(_c(b) for b in d["buildings"]) + "\n]"
    if d.get("units"): s += ",\n\n\"units\":[" + ",".join(_c(u) for u in d["units"]) + "\n]\n"
    if d.get("strikes"): s += ",\n\"strikes\":" + _c(d["strikes"])
    for k in ("description", "winText", "lossText"):
        if d.get(k): s += ",\n\"" + k + "\":" + _c(d[k])
    if d.get("script"): s += ",\n\"script\":" + canon_script(d["script"]) + "\n"
    return s + "}"

def _full(cls, v):
    """Every field of <cls>, the file's value or (missing: the file leaves defaults out) its default, as the game reads it."""
    v = v if isinstance(v, dict) else {}
    r = dict(v)
    for f in CLASSES[cls]:
        t, n = f["type"], f["name"]
        if t.startswith("list:class:") and t[11:] in CLASSES: r[n] = [_full(t[11:], e) for e in (v.get(n) or [])]
        elif t.startswith("class:"):
            if t[6:] in CLASSES and isinstance(v.get(n), dict): r[n] = _full(t[6:], v[n])
        elif n not in v: r[n] = json.loads(json.dumps(f["default"]))
    return r

def load(path):
    d = json.load(open(path, encoding="utf-8"))
    if isinstance(d.get("script"), dict): d["script"] = _full("ScenarioScriptData", d["script"])
    return d
# ------------------------------------------------------------------ built missions and the owner's edits
# A builder writes a mission from its source map; the owner then edits the built mission in the map editor. Rebuilding
# would write over those edits, so each built file's last written content is fingerprinted (built.json: its git blob id),
# and a save over a file that has changed since is refused until its edits are carried into the source (`scenario.py
# edits <file>` lists them). (Owner, 2026-12-01: "I edit the actual scenario".)
BUILT = os.path.join(HERE, "built.json")

def _blob(data):
    import hashlib
    return hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()

def _built():
    try: return json.load(open(BUILT))
    except Exception: return {}

def save(path, d):
    data = dumps(d).encode("utf-8")
    key = os.path.basename(path)
    guarded = "Campaign/Scenarios/" in path.replace("\\", "/") and "Proposal" not in key
    fp = _built()
    if guarded and os.path.exists(path) and key in fp and os.environ.get("KEEP_EDITS") != "done":
        now = _blob(open(path, "rb").read())
        if now != fp[key] and now != _blob(data):
            raise SystemExit("%s was edited since its last build (in the map editor?): rebuilding would lose that. "
                             "`python3 Tools/Missions/scenario.py edits \"%s\"` lists the edits; carry them into the builder's map, "
                             "then run again with KEEP_EDITS=done." % (key, path))
    open(path, "wb").write(data)
    if guarded:
        fp[key] = _blob(data)
        json.dump(fp, open(BUILT, "w"), indent=1, sort_keys=True)

def edits(path):
    """What changed in a built mission since its last build: tiles, buildings, units, sides, rules."""
    old_id = _built().get(os.path.basename(path))
    if not old_id: print("no build recorded for", path); return 1
    r = subprocess.run(["git", "cat-file", "-p", old_id], cwd=REPO, capture_output=True)
    if r.returncode: print("the last build (%s) is not in git: commit builds before editing" % old_id); return 1
    import tempfile
    with tempfile.NamedTemporaryFile("wb", suffix=".dat", delete=False) as tmp: tmp.write(r.stdout)
    a, b = load(tmp.name), load(path)
    os.unlink(tmp.name)
    def tiles(d): return {(t["x"], t["y"]): (t.get("terrain"), t.get("under")) for t in d.get("tiles", [])}
    def blds(d): return {(x["x"], x["y"]): (bkind(x), x.get("owner_id"), x.get("personal_name")) for x in d.get("buildings", [])}
    def units(d):
        m = {}
        for u in d.get("units", []): m.setdefault((u["x"], u["y"]), []).append((kind(u), u.get("owner_id"), u.get("personalName", ""), u.get("Strength"), u.get("Veterancy")))
        return m
    n = 0
    for name, f in (("tile", tiles), ("building", blds), ("units", units)):
        ta, tb = f(a), f(b)
        for k in sorted(set(ta) | set(tb)):
            if ta.get(k) != tb.get(k): print("%s %s: %s -> %s" % (name, k, ta.get(k), tb.get(k))); n += 1
    for k in sorted(set(a) | set(b)):
        if k in ("tiles", "buildings", "units", "script"): continue
        if a.get(k) != b.get(k): print("field %s: %s -> %s" % (k, json.dumps(a.get(k))[:200], json.dumps(b.get(k))[:200])); n += 1
    if a.get("script") != b.get("script"): print("script: changed (see `export`)"); n += 1
    print("%d edits" % n)
    return 0

# ------------------------------------------------------------------ names: sides, enums
def side_names(d):
    m = {v: k for k, v in SPECIAL_SIDES.items()}
    for p in d.get("players", []): m[p["id"]] = p["personal_name"]
    return m

def side_name(v, d):
    n = side_names(d).get(v)
    return n if n is not None else v

def side_value(v, d):
    if isinstance(v, int): return v
    if v in SPECIAL_SIDES: return SPECIAL_SIDES[v]
    for p in d.get("players", []):
        if p["personal_name"] == v: return p["id"]
    m = re.match(r"^-?\d+$", str(v))
    if m: return int(v)
    raise SystemExit("no side named %r (sides: %s)" % (v, ", ".join(map(str, side_names(d).values()))))

def _field(cls, name): return next((f for f in CLASSES[cls] if f["name"] == name), None)
def _is_side(f): return "SideChoice" in f["tags"]

# ------------------------------------------------------------------ YAML: only what differs from the defaults
import yaml

class _Loader(yaml.SafeLoader): pass
# (YAML 1.1 reads On, Off, Yes and No as booleans; here only true and false are: "On" is an action's field.)
_Loader.yaml_implicit_resolvers = {k: [(tag, rx) for tag, rx in v if tag != "tag:yaml.org,2002:bool"] for k, v in yaml.SafeLoader.yaml_implicit_resolvers.items()}
import re as _re
_Loader.add_implicit_resolver("tag:yaml.org,2002:bool", _re.compile(r"^(?:true|True|TRUE|false|False|FALSE)$"), list("tTfF"))

class _Flow(list): pass
yaml.add_representer(_Flow, lambda r, v: r.represent_sequence("tag:yaml.org,2002:seq", v, flow_style=True))
def _str_rep(r, v):
    return r.represent_scalar("tag:yaml.org,2002:str", v, style='"' if (": " in v or v[:1] in "&*!|>'\"%@`#-?{[" or v != v.strip()) else None)
yaml.add_representer(str, _str_rep)

def _short(cls, o, d, skip=()):
    """The fields of o that differ from the class's defaults, enums and sides by name."""
    r = {}
    for f in CLASSES[cls]:
        k, t = f["name"], f["type"]
        if k in skip or k not in o: continue
        v = o[k]
        if t.startswith("list:class:"):
            if v: r[k] = [_short(t[11:], e, d) for e in v]
            continue
        if t.startswith("list:"):
            if v: r[k] = _Flow(v)
            continue
        if t.startswith("class:"):
            s = _short(t[6:], v or {}, d)
            if s: r[k] = s
            continue
        if _read(t, v, f["default"]) == f["default"] and not (t == "float" and float(v) != float(f["default"])): continue
        if _is_side(f): v = side_name(v, d)
        elif t.startswith("enum:"): v = ENUM_NAMES[t[5:]].get(v, v)
        elif t == "float": v = _f32(v)
        r[k] = v
    return r

def _line_out(l, d):
    s = _short("DialogueLine", l, d)
    if set(s) <= {"Character", "Text"}: return "%s: %s" % (s.get("Character", ""), s.get("Text", ""))
    return s

def _action_out(a, d):
    kind = ENUM_NAMES["TriggerActionType"].get(a.get("Type", 0), a.get("Type"))
    s = _short("TriggerAction", a, d, skip=("Type",))
    if kind in SWITCHES_ALL: s["On"] = bool(a.get("On", True))   # (always written: no default to forget)
    if "Lines" in s: s["Lines"] = [_line_out(l, d) for l in a["Lines"]]
    if kind == "Dialogue" and set(s) == {"Lines"}: return {kind: s["Lines"]}
    return {kind: s} if s else kind

def _trigger_out(t, d):
    s = {"name": t.get("Name", "")}
    cond = ENUM_NAMES["TriggerCondition"].get(t.get("Condition", 0), t.get("Condition"))
    s["when"] = cond
    rest = _short("ScenarioTrigger", t, d, skip=("Name", "Condition", "Actions"))
    s.update(rest)
    s["do"] = [_action_out(a, d) for a in t.get("Actions", [])]
    return s

HEADER = """# Triggers of %s, as `scenario.py export` writes them: only what differs from the defaults (Tools/Missions/schema.json),
# conditions (`when`), actions and sides by name. Edit, then `scenario.py import` writes them back in Save Scenario's layout.
# An action is `Kind: {fields}`; a Dialogue is a list of "Character: line". A side is a player's name, Human, AI, Any or Neutral.
"""

def to_yaml(script, d, title=""):
    out = [_trigger_out(t, d) for t in script.get("Triggers", [])]
    state = {k: v for k, v in script.items() if k not in ("Triggers", "Version") and v not in (None, [], False, 0, 0.0)}
    text = HEADER % title + yaml.dump(out, sort_keys=False, allow_unicode=True, width=1000, default_flow_style=False)
    if state: text += "# (the file also keeps game progress, kept as it is: %s)\n" % ", ".join(state)
    return text

def _enum_value(e, v):
    if isinstance(v, int): return v
    if v in ENUMS[e]: return ENUMS[e][v]
    raise SystemExit("no %s named %r" % (e, v))

def _long(cls, s, d):
    """A short form back to the full object (defaults filled in by the writer)."""
    o = {}
    for k, v in s.items():
        f = _field(cls, k)
        if f is None: raise SystemExit("%s has no field %r" % (cls, k))
        t = f["type"]
        if t.startswith("list:class:"): o[k] = [_long(t[11:], e, d) if isinstance(e, dict) else e for e in v]
        elif t.startswith("class:"): o[k] = _long(t[6:], v, d)
        elif _is_side(f): o[k] = side_value(v, d)
        elif t.startswith("enum:"): o[k] = _enum_value(t[5:], v)
        else: o[k] = v
    return o

def _line_in(l, d):
    if isinstance(l, str):
        c, _, text = l.partition(": ")
        return {"Character": c.strip(), "Text": text}
    return _long("DialogueLine", l, d)

def _action_in(a, d):
    if isinstance(a, str): kind, s = a, {}
    else: (kind, s), = a.items()
    if isinstance(s, list): s = {"Lines": s}
    s = dict(s or {})
    lines = s.pop("Lines", None)
    # A switch says which way it goes: On left out is refused, not taken as true (owner, 2026-11-30).
    if kind in SWITCHES_ALL and "On" not in s:
        raise SystemExit("%s: write On: true or On: false (a switch action has no default here)" % kind)
    o = _long("TriggerAction", s, d)
    o["Type"] = _enum_value("TriggerActionType", kind)
    if lines is not None: o["Lines"] = [_line_in(l, d) for l in lines]
    return o

def from_yaml(text, d):
    ts = yaml.load(text, Loader=_Loader) or []
    out = []
    for t in ts:
        t = dict(t)
        name, cond, acts = t.pop("name"), t.pop("when"), t.pop("do", [])
        o = {"Name": name, "Condition": _enum_value("TriggerCondition", cond)}
        o.update(_long("ScenarioTrigger", t, d))
        o["Actions"] = [_action_in(a, d) for a in acts or []]
        out.append(o)
    return out

# ------------------------------------------------------------------ show, map, units
def dist(a, b): return max(abs(a[0] - b[0]), abs(a[1] - b[1]), abs((a[0] + a[1]) - (b[0] + b[1])))
def kind(u): return u["gameobject_name"].replace("(Clone)", "").strip()
def bkind(b): return b["gameobject_name"].replace("(Clone)", "").strip()

def _summary(t, d):
    s = _trigger_out(t, d)
    when = s.pop("when"); name = s.pop("name"); do = s.pop("do")
    parts = s.pop("Parts", None)
    cond = " ".join("%s=%s" % (k, v) for k, v in s.items())
    if parts: cond += " [" + ", ".join(parts) + "]"
    acts = []
    for a in do:
        if isinstance(a, str): acts.append(a); continue
        (k, v), = a.items()
        if k == "Dialogue": acts.append("Dialogue(%d: %s)" % (len(v), ", ".join(sorted(set((x.split(":")[0] if isinstance(x, str) else x.get("Character", "")) for x in v)))))
        else:
            bits = [str(v.get(x)) for x in ("Trigger", "UnitTag", "UnitKind", "MarkerId", "Text") if v.get(x)]
            if "TileX" in v or "TileY" in v: bits.append("(%s,%s)" % (v.get("TileX", 0), v.get("TileY", 0)))
            acts.append(k + ("(" + " ".join(bits) + ")" if bits else ""))
    return "%-38s %s %s -> %s" % (name[:38], when, cond, "; ".join(acts))

def show(d, names=()):
    script = d.get("script", {})
    if names:
        ts = [t for t in script.get("Triggers", []) if t.get("Name") in names]
        missing = set(names) - {t["Name"] for t in ts}
        if missing: print("no trigger named:", ", ".join(missing))
        print(yaml.dump([_trigger_out(t, d) for t in ts], sort_keys=False, allow_unicode=True, width=1000), end="")
        return
    print("board %d wide, %d tiles; fog %s, purchases %s, allies %s, rules %s; active %s" % (
        d["width"], len(d["tiles"]), d.get("fog"), d.get("purchases"), d.get("allies"), d.get("rules"), side_name(d.get("active"), d)))
    for p in d.get("players", []):
        n = sum(1 for u in d.get("units", []) if u["owner_id"] == p["id"])
        b = sum(1 for x in d.get("buildings", []) if x["owner_id"] == p["id"])
        print("  side %-5s %-22s %s team %s faction %r profile %r eliminable %s; %d units, %d buildings" % (
            p["id"], p["personal_name"], "AI" if p.get("AI") else "human", p.get("team"), p.get("factionName"), p.get("aiProfile"), p.get("eliminable"), n, b))
    ts = script.get("Triggers", [])
    print("%d triggers (off ones marked -):" % len(ts))
    for t in ts: print(("  " if t.get("Enabled", True) else "- ") + _summary(t, d))

TERRAIN_CH = {"Grass": ".", "Plains": ".", "Forest": "f", "Hills": "h", "Mountain": "M", "Mountains": "M", "Water": "~", "Sea": "~", "Ocean": "~",
              "River": "~", "Road": "=", "Bridge": "#", "Barrens": ",", "Sand": ",", "Beach": ",", "Swamp": "s", "Bunker": "B"}

def board(d):
    return {(t["x"], t["y"]): t for t in d["tiles"]}

def show_map(d):
    """Rows as the screen shows them (north up, south down: row = 2y + x in half-rows); each tile 3 wide: terrain, then
    a unit (its kind's initial in capitals) or else a building (initial in lower case), then the owner's letter."""
    tiles = board(d)
    bld = {(b["x"], b["y"]): b for b in d.get("buildings", [])}
    uni = {}
    for u in d.get("units", []):
        if u.get("transporterIndexPlusOne", 0): continue
        uni[(u["x"], u["y"])] = u
    sides = [p["id"] for p in d.get("players", [])]
    letters = "abcdefghij"
    def sl(o): return letters[sides.index(o)] if o in sides else "n"
    cells = {}
    for (x, y), t in tiles.items():
        row = 2 * y + x                          # screen row, in half-rows (south is down)
        ter = TERRAIN_CH.get(t["terrain"], t["terrain"][:1].lower())
        mid = " "
        if (x, y) in uni: u = uni[(x, y)]; mid = kind(u)[:1].upper() + sl(u["owner_id"])
        elif (x, y) in bld: mid = bkind(bld[(x, y)])[:1].lower() + sl(bld[(x, y)]["owner_id"])
        cells[(x, row)] = (ter + mid).ljust(3)
    xs = sorted({k[0] for k in cells}); rows = sorted({k[1] for k in cells})
    print("    " + "".join(("%d" % x).rjust(3) for x in xs))
    for r in rows:
        line = "".join(cells.get((x, r), "   ") for x in xs)
        if line.strip(): print("%4d" % r + " " + line.rstrip())
    print("key: terrain %s; then a unit's initial (capital) or a building's (lower case) and its side: %s, n neutral. Row r = 2y + x: south is down."
          % (" ".join("%s %s" % (TERRAIN_CH.get(k, k[:1].lower()), k) for k in sorted({t["terrain"] for t in tiles.values()})),
             ", ".join("%s %s" % (letters[i], side_name(s, d)) for i, s in enumerate(sides))))

def show_units(d, side=None):
    us = d.get("units", [])
    for i, u in enumerate(us):
        if side is not None and str(u["owner_id"]) != str(side_value(side, d)): continue
        cargo = u.get("transporterIndexPlusOne", 0)
        print("%3d %-20s %-26s (%d,%d) %-22s str %s%s" % (i + 1, side_name(u["owner_id"], d), kind(u), u["x"], u["y"], u.get("personalName", ""),
              u.get("Strength", "?"), "  aboard %d" % cargo if cargo else ""))

# ------------------------------------------------------------------ check
def _assets(folder):
    out = set()
    root = os.path.join(REPO, "Assets", "Resources", folder)
    for dp, _, fs in os.walk(root):
        for f in fs:
            if f.endswith((".prefab", ".asset")): out.add(os.path.splitext(f)[0])
    return out

# Actions with an On switch whose "off" names only what to switch off (a marker, a side).
SWITCHES = {"AINoGoZone", "AIAvoidZone", "AIIgnore", "AICommit", "AIBias", "RevealArea", "HighlightUI", "ProtectGround", "SetAIObjective"}
SWITCHES_ALL = SWITCHES | {"SetFog", "SetPurchases"}
LINE_MAX = 150   # (owner, 2026-11-29: long lines get split; the check flags them, it does not split them itself)
def check(d, path=""):
    problems = []
    def bad(msg): problems.append(msg)
    tiles = board(d)
    script = d.get("script", {})
    ts = script.get("Triggers", [])
    names = [t.get("Name", "") for t in ts]
    for n in set(names):
        if names.count(n) > 1: bad("two triggers named %r" % n)
    sides = set(side_names(d))
    units = set(_assets("Units")) | set(_assets("CampaignUnits")) | set(_assets(os.path.join("Characters")))
    buildings = _assets("Buildings") | _assets("CampaignBuildings")
    chars = _assets("Characters")
    markers = _assets("ScenarioMarkers") | {""}
    tags = {u.get("personalName", "") for u in d.get("units", [])}
    shown = set()
    for t in ts:
        for a in t.get("Actions", []):
            if a.get("Type") in (ENUMS["TriggerActionType"].get("SpawnUnit"),) and a.get("UnitTag"): tags.add(a["UnitTag"])
            if a.get("MarkerId"): shown.add(a["MarkerId"])
    known_keys = {c: {f["name"] for f in CLASSES[c]} for c in CLASSES}
    for k in d.get("script", {}):
        if k not in known_keys["ScenarioScriptData"]: bad("script field %r is not in schema.json (stale schema? run `scenario.py schema`)" % k)
    switched_on = set()   # (switches with a marker switched on so far, in script order)
    for t in ts:
        w = "trigger %r" % t.get("Name")
        for k in t:
            if k not in known_keys["ScenarioTrigger"]: bad("%s: field %r is not in schema.json (stale schema?)" % (w, k))
        if t.get("Condition") == ENUMS["TriggerCondition"].get("AfterTrigger") and t.get("AfterTrigger") not in names:
            bad("%s: After Trigger %r is no trigger" % (w, t.get("AfterTrigger")))
        for obj, cls, where in [(t, "ScenarioTrigger", w)] + [(a, "TriggerAction", "%s, action %d (%s)" % (w, i + 1, ENUM_NAMES["TriggerActionType"].get(a.get("Type"), a.get("Type"))))
                                                              for i, a in enumerate(t.get("Actions", []))]:
            for f in CLASSES[cls]:
                k = f["name"]
                if k not in obj: continue
                v = obj[k]
                if _is_side(f) and v not in sides: bad("%s: %s %r is no side" % (where, k, v))
                if "TriggerName" in f["tags"]:
                    for x in (v if isinstance(v, list) else [v]):
                        if x and x not in names: bad("%s: %s %r is no trigger" % (where, k, x))
                if k == "UnitKind" and v and not any(x.strip() in units for x in v.split(",")): bad("%s: unit kind %r has no prefab" % (where, v))
                if k == "BuildingKind" and v and v != "None" and not any(x.strip() in buildings for x in v.split(",")): bad("%s: building kind %r has no prefab" % (where, v))
                if k == "Marker" and v not in markers: bad("%s: marker look %r has no prefab" % (where, v))
            if cls == "TriggerAction":
                for k in obj:
                    if k not in known_keys["TriggerAction"]: bad("%s: field %r is not in schema.json (stale schema?)" % (where, k))
                # On defaults to true: a switch with nothing to switch on (no place, units, buildings or text) was meant to
                # switch something off, and doesn't (owner, 2026-11-29: 1.8's arrest left Jori's zone on).
                tn = ENUM_NAMES["TriggerActionType"].get(obj.get("Type"), "")
                # (Only for a marker already switched on: tile (0,0) is a real place, and an objective names none.)
                if tn in SWITCHES and obj.get("On", True) and obj.get("MarkerId") and (tn, obj.get("MarkerId")) in switched_on and not any(obj.get(k) for k in ("TileX", "TileY", "Radius", "UnitTag", "UnitKind", "BuildingKind", "Text")) \
                        and obj.get("UnitSide", -1) == -1 and obj.get("BuildingSide", -1) == -1:
                    bad("%s: switched on with nothing to switch on: set On: false to switch it off (On defaults to true)" % where)
                if tn in SWITCHES and obj.get("On", True) and obj.get("MarkerId"): switched_on.add((tn, obj.get("MarkerId")))
                for l in obj.get("Lines", []):
                    if l.get("Character") and l["Character"] not in chars: bad("%s: character %r has no asset" % (where, l["Character"]))
                    if len(l.get("Text") or "") > LINE_MAX: bad("warning: %s: a line of %d characters (at most %d: split it at a sentence into two lines)" % (where, len(l["Text"]), LINE_MAX))
                tag = obj.get("UnitTag", "")
                if tag and "{" not in tag and tag not in tags: bad("%s: no unit is named or spawned as %r" % (where, tag))
                for k in ("Target", "AtUnit"):
                    if obj.get(k) and "{" not in obj[k] and obj[k] not in tags: bad("%s: %s %r names no unit" % (where, k, obj[k]))
            uses_tile = obj.get("InArea") or (cls == "TriggerAction" and (obj.get("TileX") or obj.get("TileY")))
            c, r = (obj.get("TileX", 0), obj.get("TileY", 0)), obj.get("Radius", 0)
            if uses_tile and c not in tiles and not any(dist(c, k) <= r for k in tiles):
                bad("%s: tile %s%s is off the board" % (where, c, " (radius %d reaches no tile)" % r if r else ""))
        if t.get("Condition") != ENUMS["TriggerCondition"].get("AfterTrigger"):
            tag = t.get("UnitTag", "")
            if tag and "{" not in tag and tag not in tags: bad("%s: no unit is named or spawned as %r" % (w, tag))
    for u in d.get("units", []):
        if (u["x"], u["y"]) not in tiles: bad("unit %s at (%d,%d) is off the board" % (kind(u), u["x"], u["y"]))
        if u["owner_id"] not in sides: bad("unit %s at (%d,%d): owner %r is no side" % (kind(u), u["x"], u["y"], u["owner_id"]))
        if kind(u) not in units: bad("unit %s at (%d,%d) has no prefab" % (kind(u), u["x"], u["y"]))
    return problems

# ------------------------------------------------------------------ command line
def _yaml_path(path): return re.sub(r"\.dat$", "", path) + ".triggers.yaml"

def main(argv):
    if len(argv) < 2: print(__doc__); return 1
    cmd, args = argv[1], argv[2:]
    if cmd == "schema":
        r = subprocess.run(["bash", "Tests/run.sh", "Assets"], cwd=REPO, env=dict(os.environ, PROBE="schema", OUT=os.path.join(HERE, "schema.json")),
                           capture_output=True, text=True)
        print(r.stdout[-2000:] + r.stderr[-2000:] if r.returncode else "schema.json written"); return r.returncode
    path = args[0]
    if cmd == "edits": return edits(path)
    d = load(path)
    if cmd == "show": show(d, args[1:])
    elif cmd == "map": show_map(d)
    elif cmd == "units": show_units(d, args[1] if len(args) > 1 else None)
    elif cmd == "export":
        out = args[1] if len(args) > 1 else _yaml_path(path)
        open(out, "w", encoding="utf-8").write(to_yaml(d.get("script", {}), d, os.path.basename(path)))
        print(out)
    elif cmd == "import":
        src = args[1] if len(args) > 1 else _yaml_path(path)
        ts = from_yaml(open(src, encoding="utf-8").read(), d)
        if ts or d.get("script"): d.setdefault("script", {})["Triggers"] = ts
        problems = check(d)
        save(path, d)
        print("%s: %d triggers written%s" % (path, len(d["script"]["Triggers"]), "" if not problems else "; problems:\n  " + "\n  ".join(problems)))
    elif cmd == "check":
        bad = 0
        for p in args:
            problems = check(load(p), p)
            warns = [m for m in problems if m.startswith("warning: ")]; problems = [m for m in problems if m not in warns]
            print("%s: %s" % (p, ("ok" if not problems else "%d problems" % len(problems)) + (", %d warnings" % len(warns) if warns else "")))
            for m in problems + warns: print("  " + m)
            bad += len(problems)
        return 1 if bad else 0
    elif cmd == "canon": save(path, d); print(path)
    else: print(__doc__); return 1
    return 0

if __name__ == "__main__":
    try: sys.exit(main(sys.argv))
    except BrokenPipeError: pass
