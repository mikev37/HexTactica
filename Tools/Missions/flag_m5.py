import sys
sys.argv = [sys.argv[0], sys.argv[1], "none"]
import flags
P = sys.argv[1] + "/Assets/Scenes/Campaign.unity"
s = open(P).read()
s = flags.add_flag(s, 1712040400, "1.5 Border Brawl", (0.93, 0.6), 1712040301, 1712040302)
s = flags.set_overrides(s, 1712040401, flags.MISSION_RE, flags.mission_entries(
    "Border Brawl",
    "We've identified the location of the raiders that have interrupted our exercise, a camp on the Blakian border. Eliminate them.",
    "Destroy the Bandit Camp or capture it.",
    "1.5 Border Brawl", (14, 6, 2),
    [("Anna", "Good news. The bandits you fought fled back to a camp just over the border. We have a right to pursue them. This is a real mission now, Commander. Not an exercise. Be discreet and don't cross the river - we don't want an incident. I haven't told Genadi or Jori about this mission.")],
    [("Anna", "You can't let him do this!"),
     ("Jori", "I have secured a vital crossing into Blakian territory. The separatists are on the run. I request permission to pursue and pacify the region."),
     ("Gena", "It seems we have no choice. Commander, you will support Orlov's advance. Let's clean up this mess."),
     ("Jori", "Hah! You see that? Even the old man knows when to recognize a superior commander.")],
    []))
open(P, "w").write(s)
print("ok")
