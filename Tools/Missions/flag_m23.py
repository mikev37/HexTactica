"""2.3 The Deep Desert's flag on the Campaign 2 map, unlocked by winning 2.2 (act2_flags.py).
Run: python3 Tools/Missions/flag_m23.py <repo root> (after flag_m22.py)."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.argv = sys.argv[:2] + ["none"]
import flags as F, act2_flags as A2

P = sys.argv[1] + "/Assets/Scenes/Campaign 2.unity"
s = open(P).read()
s = A2.flag(s, 1712042200, 1712042300, "2.3 The Deep Desert", (0.6, 0.35))   # (the spot is Claude's: the owner sets it)
s = F.set_overrides(s, 1712042301, F.MISSION_RE, F.mission_entries(
    "The Deep Desert",
    "The desert holds many secrets, and many resources. We need the oil fields to fund our operations.",
    "Take every desert village and the Warlord HQ.",   # (owner, 2026-11-30)
    "2.3 The Deep Desert", (25, 20, 6),   # (Claude's first pars)
    [("Serge Vasiliev", "Alright, kid. Time to leave the green behind. Our Intel says Midhat, the prophet these tribals are so fond of,"),
     ("Serge Vasiliev", "is hiding out in a command post somewhere in the deep desert. Find him, and the rest will scatter like rats."),
     ("Midhat", "Do not be so hasty to find your grave in these sands, outlander. This desert does not forgive."),
     ("Asiri 2", "Also, my dear and good friend, those oil fields out there are a fat target; I mean - vital to our national security and development."),
     ("Asiri 2", "If you know what I mean good friend...")],
    [("Midhat", "You fight for gold and a tyrant. I fight for God. We will meet again, on a field of my choosing."),
     ("Asiri 2", "My friend! A tremendous victory! Your name is whispered in awe across Mado!"),
     ("Asiri 2", "With the rebels on the run and our oil secured, nothing can stop us now!")],
    [("Midhat", "The desert has reclaimed its own. Your bones will bleach in the sun.")]))
open(P, "w").write(s)
print("ok")
