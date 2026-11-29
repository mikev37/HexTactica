# Mission build scripts (Act 1)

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
| Campaign flags | `flag_m2.py`, `flag_m5.py`–`flag_m7.py` | `Assets/Scenes/Campaign.unity`. They write the flag's title, briefing, pars and dialogue. |

The `build_*` scripts rebuild the whole mission from the proposed map. If the owner edits a built mission's map in Unity, copy that map into `maps/` first, or the rebuild drops the edit.

## Helpers
- `patch.py`: the trigger vocabulary (dialogue, camera, markers, spawns, orders, parts) and the condition and action numbers.
- `unity_dat.py`: writes the file in Save Scenario's exact layout. It runs the test harness once (`PROBE=canon`), so the script section is written by the game's own serializer. That makes each build take a minute or two.
- `flags.py`: edits a mission flag's overrides in Campaign.unity.
- `dump.py`: prints a scenario's triggers, for reading.
