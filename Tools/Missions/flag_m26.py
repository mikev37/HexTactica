"""2.6 Heat Haze's flag on the Campaign 2 map, unlocked by winning 2.5 (act2_flags.py).
Run: python3 Tools/Missions/flag_m26.py <repo root> (after flag_m25.py)."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.argv = sys.argv[:2] + ["none"]
import flags as F, act2_flags as A2

P = sys.argv[1] + "/Assets/Scenes/Campaign 2.unity"
s = open(P).read()
s = A2.flag(s, 1712042500, 1712042600, "2.6 Heat Haze", (0.6, 0.8))   # (the spot is Claude's: the owner sets it)
s = F.set_overrides(s, 1712042601, F.MISSION_RE, F.mission_entries(
    "Heat Haze",
    "The rebellion is more resilient than we thought. They're still getting advanced weapons from somewhere. Anna is tracking the source, while we secure the territory from their desperate attacks.",
    "Find the source of the rebel weapons. Destroy the secret base.",
    "2.6 Heat Haze", (25, 25, 8),   # (Claude's first pars, as 2.5)
    # (The middle sentence is 167 characters: split at its semicolon, the only break in it.)
    [("Anna Casual", "We have a problem. The rebels are being supplied by an external party;"),
     ("Anna Casual", "the rebellion can never be defeated by conventional tactics, they don't need cities or popular support for funding."),
     ("Anna Casual", "We need to cut the head off the snake."),
     ("Serge Vasiliev", "You FCI always talk like that? The snake is the guy giving them guns. Find him.")],
    [("Asiri 3", "Are they really going to invade over some old boat?"),
     ("Anna Casual", "They don't care about the boat, old man."),
     ("Anna Casual", "The Coalition is using this as a pretext for a full invasion - they want Mado's resources and to make an example of us.")],
    [("Anna Casual", "We lost the trail. Finja is too careful.")]))
open(P, "w").write(s)
print("ok")
