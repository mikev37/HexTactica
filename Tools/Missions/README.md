# Mission build scripts (Acts 1 and 2)

## scenario.py: read, check and edit a scenario without Unity
```
python3 Tools/Missions/scenario.py show  FILE [TRIGGER...]   # sides, rules, one line per trigger; or those triggers in full
python3 Tools/Missions/scenario.py map   FILE                # the board as text
python3 Tools/Missions/scenario.py units FILE [SIDE]         # one line per unit
python3 Tools/Missions/scenario.py export FILE [OUT]         # triggers as readable YAML (defaults left out, names not numbers)
python3 Tools/Missions/scenario.py import FILE [IN]          # that YAML back, in Save Scenario's exact layout; runs check
python3 Tools/Missions/scenario.py check FILE...             # names that point nowhere, tiles off the board, unknown sides
python3 Tools/Missions/scenario.py canon FILE                # rewrite in Save Scenario's layout
python3 Tools/Missions/scenario.py schema                    # regenerate schema.json after changing the trigger classes
```
- **For agents:** read a mission with `show` and `export`, not the raw .dat. For 1.7 the YAML is 17 KB; the file is 222 KB.
- **Small edits:** export, edit the YAML, import. Triggers you didn't touch come back byte for byte, so the owner's Unity saves diff cleanly.
- **Switches say which way they go:** every switch action (zones, ignore, commit, bias, reveal, highlight, protect ground, AI objective, fog, purchases) must say `On: true` or `On: false`. Import refuses one that leaves it out, and export always writes it. (Left out, it used to default to true, so an action meant to switch something off added another instead: 1.8's arrest.) `check` also flags a .dat whose switch names only a marker already switched on and is still on.
- **How it writes:** a Python copy of the game's writer (ScenarioJson plus Defective JSON's pretty print), driven by `schema.json`. It was checked byte for byte against the game's own output for all 34 scenario scripts in the repo, and takes well under a second.
- **schema.json:** generated from the code (`Tests/ScenarioSchema.cs`). After adding a field, condition or action, run `scenario.py schema`. `check` warns when a file has a field the schema doesn't know.

## How missions are made and changed (owner, 2026-12-01)
- **The mission file is the source.** `Assets/Resources/Campaign/Scenarios/<mission>.dat` is what the game plays and what
  the owner edits in the map editor. Nothing regenerates it.
- **A proposal map is used once:** the owner's proposal is turned into the mission by a one-off script, and then the
  proposal is deleted. (The builders for 1.4–2.6, their story YAML and the proposal maps were removed on 2026-12-01; they
  are in git history.)
- **Every change after that is a one-off edit of the mission as it stands,** so the owner's editor changes are kept:
  - triggers: `scenario.py export` the mission, edit the YAML, `scenario.py import` it back (only the triggers are replaced);
  - anything else (tiles, buildings, units, sides): a short script that `scenario.load`s the mission, changes it and
    `scenario.save`s it; `patch.py`'s `Mission` helps with triggers by name;
  - campaign flags (title, briefing, pars, outros): `flags.py`'s helpers, or the owner in Unity.
  Don't keep the script once it has run: commit the mission file.
- **Run `check`** after every change.
