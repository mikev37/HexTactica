# Working on HexTactica

## Tests
- **Scenario or campaign content only** (triggers, maps, dialogue, flags): don't run the test suite. If you're unsure how a trigger will play, write one temporary probe, run just that probe, then delete it.
- **Code changes:** run only the checks that cover the code you touched: `ONLY=rules NAME=<check name> bash Tests/run.sh Assets` (environment variables before the command; written after it, they are ignored and the whole suite runs). A check that lives in `Tests/ScenarioTriggerChecks.cs` needs `PROBE=export bash Tests/run.sh Assets` first, so its scenario file is exported.
- **Full suite** (`ONLY=rules`): only before merging a large engine change.
- **After an export**, revert the five files that always drift: `git checkout -- Tests/Scenarios/{ai-strike-fire,script-strike,strike-log-replay,strike-missile,strike-save}.dat`. Delete any `Tests/Scenarios/zz-*.dat`.
- **No per-mission tests in the repo.** Every new trigger condition or action gets one rule check.

## Missions
- **Mission tools** live in `Tools/Missions` (see its README), never in a scratch folder outside the repo. One-off edit scripts are run and then dropped; the mission file is committed.
- **Reading and editing a mission:** use `Tools/Missions/scenario.py` (`show`, `map`, `export`/`import`, `check`), not the raw .dat. Run `check` after any change to a mission. After changing the trigger classes, run `scenario.py schema`.
- **The script:** the owner's script is the source. Fix obvious typos in the owner's lines, and say plainly which lines are Claude's.
- **The mission file is the source** (the `.dat` the game plays, which the owner also edits in the map editor). A proposal map is turned into a mission once, then deleted. Every later change is a one-off edit of the mission as it stands (`scenario.py export`/`import` for triggers, a short `scenario.load`/`save` script for the rest); never regenerate a mission from a proposal. See `Tools/Missions/README.md`.
- **Line length:** a dialogue line is at most 150 characters (`scenario.py check` warns past that; it does not split them). Split a longer line at a sentence into lines by the same speaker, without changing the words. Campaign-screen intros and outros follow the same rule.
- **A trigger counts as fired when it starts,** before its lines finish and its later actions run. A condition that depends on those actions (After Trigger X, then the units X gives) must test their result too.
- **Decisions:** record a mission's decisions in its project doc, and keep that doc and the Act 1 script doc current, including the open questions.
- **Code a trigger needs:** making it is Claude's job, without asking. Don't bloat the UI or the codebase, and use existing properties before adding new ones.
