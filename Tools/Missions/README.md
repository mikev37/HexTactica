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

These Python scripts write the campaign scenario files in `Assets/Resources/Campaign/Scenarios/`. A mission's triggers are written here as code (`say(...)`, `spawn(...)`, `trigger(...)`) rather than clicked together in the inspector. The output is the same file Save Scenario writes, line for line.

Run from the repo root: `python3 Tools/Missions/<script>.py "$PWD"`.

## Which script makes which mission
| Mission | Script | Reads |
|---|---|---|
| 1.1–1.3 | `amend/m1.py`, `m2.py`, `m3.py` | The committed .dat. They patch triggers by name and keep the owner's Unity edits. |
| 1.4 | `build_m4b.py` | `maps/1.4-proposed.dat` |
| 1.5 | `build_m5.py` | `maps/1.5-proposed.dat` |
| 1.6 | `build_m6.py` | `maps/1.6-proposed.dat` (includes the owner's eastern road) |
| 1.7 | `build_m7.py` | `maps/1.7-proposed.dat` |
| 1.8 | `build_m8.py` + `m8_story.yaml` (the story triggers, in scenario.py's YAML) | `maps/1.8-proposed.dat` |
| 2.1 | `build_m21.py` + `m21_story.yaml` | `maps/2.1-proposed.dat` |
| 2.2 Desert Quartet | `build_m22.py` + `m22_story.yaml` | `maps/2.2-proposed.dat` |
| 2.3 The Deep Desert | `build_m23.py` + `m23_story.yaml` | `maps/2.3-proposed.dat` |
| 2.4 The Great Game | `build_m24.py` + `m24_story.yaml` | `maps/2.4-proposed.dat` |
| 2.5 Evacuation | `build_m25.py` + `m25_story.yaml` | `maps/2.5-proposed.dat` |
| 2.6 Heat Haze | `build_m26.py` + `m26_story.yaml` (its disguises: `Resources/CampaignBuildings/Camouflaged FOB`, `Camouflaged HQ`) | `maps/2.6-proposed.dat` |
| Campaign flags | `flag_m2.py`, `flag_m5.py`–`flag_m8.py` | `Assets/Scenes/Campaign.unity`. They write the flag's title, briefing, pars and dialogue. |
| Act 2 flags | `flag_m21.py`, `flag_m22.py`, `flag_m23.py`, `flag_m24.py`, `flag_m25.py`, `flag_m26.py` (2.3 on: `act2_flags.py` copies the flag before) | `Assets/Scenes/Campaign 2.unity` (2.1's flag copied from Act 1's 1.2 flag, under Campaign 2's Flags) |

The `build_*` scripts rebuild the whole mission from the proposed map. If the owner edits a built mission's map in Unity, copy that map into `maps/` first, or the rebuild drops the edit.

## Helpers
- `patch.py`: the trigger vocabulary (dialogue, camera, markers, spawns, orders, parts) and the condition and action numbers.
- `unity_dat.py`: the builders' writer; it calls `scenario.save`.
- `flags.py`: edits a mission flag's overrides in Campaign.unity.
- `dump.py`: prints a scenario's triggers, for reading.

## The owner's edits to built missions
The owner edits the built mission (the `.dat` the game plays) in the map editor, not the proposal map a builder starts from. `scenario.save` keeps a fingerprint of each built mission it writes (`built.json`) and refuses to write over one that has changed since. `scenario.py edits <mission.dat>` lists what changed (tiles, buildings, units, fields, script) against the last build, read back from git. Carry those into the builder's source, then rebuild with `KEEP_EDITS=done`.
