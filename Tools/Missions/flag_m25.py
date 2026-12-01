"""2.5 Evacuation's flag on the Campaign 2 map, unlocked by winning 2.4 (act2_flags.py).
Run: python3 Tools/Missions/flag_m25.py <repo root> (after flag_m24.py)."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
sys.argv = sys.argv[:2] + ["none"]
import flags as F, act2_flags as A2

P = sys.argv[1] + "/Assets/Scenes/Campaign 2.unity"
s = open(P).read()
s = A2.flag(s, 1712042400, 1712042500, "2.5 Evacuation", (0.5, 0.7))   # (the spot is Claude's: the owner sets it)
s = F.set_overrides(s, 1712042501, F.MISSION_RE, F.mission_entries(
    "Evacuation",
    "With the warlords defeated and Mado united, the remnants of the Allied Nations peacekeeping force are finally withdrawing. We have a mandate from the president to secure the interior of the country and replace them before the rebels can seize their equipment.",
    "Capture the Rebel HQ or all their Bases.",
    "2.5 Evacuation", (25, 25, 8),   # (Claude's first pars)
    [("Diallo", "In accordance with international treaty, all Allied Nations military installations in Mado are being abandoned."),
     ("Marek Kovac", "We are withdrawing?"),
     ("Diallo", "Orders, Colonel. The AN wants to avoid looking like colonizers. Our peacekeeping mandate is over."),
     ("Serge Vasiliev", "Well, look at that. The Greenies are finally getting the hell out of dodge.")],
    [("Asiri 3", "Commander! My brother! Victory is ours! The people of Mado will sing songs of this day! You are the hero of our republic!"),
     ("Midhat", "You have won this battle, infidel. But the war for Mado's soul continues.")],
    [("Asiri 3", "How could this be? The rebellion was supposed to be finished!"),
     ("Serge Vasiliev", "We got our asses kicked. That's how.")]))
open(P, "w").write(s)
print("ok")
