"""Writes a scenario .dat exactly as the game's Save Scenario does (LevelEditor.BoardJson), so the owner's saves
and the builders' output diff only where something changed.

  write(path, data, repo)   data: the file as a dict (json.load keeps key order).

Tiles, players, buildings and units: one compact JSON object each, tiles in the board's order (x up, then y down).
The script: through the test harness (PROBE=canon), which reads and writes it with the game's own ScenarioJson,
so every field is written, in the game's order, with the game's defaults.
"""
import json, os, subprocess, tempfile

def _c(o): return json.dumps(o, separators=(",", ":"), ensure_ascii=False)

def canon_script(script, repo):
    with tempfile.TemporaryDirectory() as td:
        src, out = os.path.join(td, "in.dat"), os.path.join(td, "out.txt")
        json.dump({"script": script}, open(src, "w"), ensure_ascii=False)
        env = dict(os.environ, PROBE="canon", IN=src, OUT=out)
        r = subprocess.run(["bash", "Tests/run.sh", "Assets"], cwd=repo, env=env, capture_output=True, text=True)
        if not os.path.exists(out): raise SystemExit("canon failed:\n" + r.stdout[-3000:] + r.stderr[-3000:])
        return open(out).read()

PLAYER = ["personal_name", "id", "displayColor", "factionName", "AI", "aiProfile", "factionLocked", "money", "eliminated", "eliminable", "team", "bystander"]
PLAYER_DEFAULT = {"aiProfile": "", "factionLocked": False, "money": 0, "eliminated": False, "eliminable": True, "team": 0, "bystander": False}

def _player(p):
    """Every field PlayerData has, in its order (what Save Scenario writes), defaults filled in."""
    r = {k: p[k] if k in p else PLAYER_DEFAULT.get(k) for k in PLAYER}
    for k in p:
        if k not in r: r[k] = p[k]
    return r

def write(path, d, repo):
    tiles = sorted(d["tiles"], key=lambda t: (t["x"], -t["y"]))
    s = "{\n\"width\":" + str(d["width"]) + ",\n \"tiles\":[" + ",".join(_c(t) for t in tiles) + "\n]"
    if d.get("players"):
        s += ",\n\n\"players\":[" + ",".join(_c(_player(p)) for p in d["players"]) + "\n],\n"
        s += "\n\"active\":" + str(d.get("active", 0)) + ",\n\"day\":" + str(d.get("day", 0))
        for k in ("purchases", "allowedUnits", "fog", "factionSpecialUnits", "allies", "fixedRules", "rules"):
            s += ",\n\"" + k + "\":" + _c(d.get(k, ""))
    if d.get("buildings"):
        s += ",\n\n\"buildings\":[" + ",".join(_c(b) for b in d["buildings"]) + "\n]"
    if d.get("units"):
        s += ",\n\n\"units\":[" + ",".join(_c(u) for u in d["units"]) + "\n]\n"
    if d.get("strikes"):
        s += ",\n\"strikes\":" + _c(d["strikes"])
    for k in ("description", "winText", "lossText"):
        if d.get(k): s += ",\n\"" + k + "\":" + _c(d[k])
    if d.get("script"):
        s += ",\n\"script\":" + canon_script(d["script"], repo) + "\n"
    s += "}"
    open(path, "w").write(s)
