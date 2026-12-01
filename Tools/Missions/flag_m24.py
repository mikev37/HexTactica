"""2.4 The Great Game's flag on the Campaign 2 map, unlocked by winning 2.3 (act2_flags.py).
Run: python3 Tools/Missions/flag_m24.py <repo root> (after flag_m23.py)."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.argv = sys.argv[:2] + ["none"]
import flags as F, act2_flags as A2

P = sys.argv[1] + "/Assets/Scenes/Campaign 2.unity"
s = open(P).read()
s = A2.flag(s, 1712042300, 1712042400, "2.4 The Great Game", (0.75, 0.55))   # (the spot is Claude's: the owner sets it)
s = F.set_overrides(s, 1712042401, F.MISSION_RE, F.mission_entries(
    "The Great Game",
    "With the oil fields secured, the last remaining obstacle to total control are the old colonial Warlords who still cling to their fiefdoms. We can push them away from the coast and force them into the desert.",
    "Capture the port city of Marakai. Destroy all Warlord forces.",
    "2.4 The Great Game", (30, 100, 30),   # (Claude's, from the owner's game of 2026-12-01: 155 kills, 38 lost; turns not yet known)
    [("Anna Casual", "Good to see you again, Commander. I knew you would land on your feet. Out here, a person with your skills is invaluable."),
     ("Serge Vasiliev", "Well, well. Look what the cat dragged in. The spook. You here to tell us who to shoot? We're already doing that."),
     ("Anna Casual", "I'm just here for the sun, Serge. It's good for my skin.")],
    [("Asiri 2", "We have done it! The coast is ours! Mado is finally whole! I shall announce the birth of the United Republic of Mado tonight!"),
     ("Asiri 2", "You are our national hero, my friend!"),
     ("Anna Casual", "Congratulations Commander, although I doubt our troubles with the rebels are over yet."),
     ("Anna Casual", "I'm going to investigate where their weapons are coming from.")],
    [("Serge Vasiliev", "We got our asses handed to us.")]))
open(P, "w").write(s)
print("ok")
