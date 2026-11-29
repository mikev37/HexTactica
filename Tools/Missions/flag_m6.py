import sys
sys.argv = [sys.argv[0], sys.argv[1], "none"]
import flags
P = sys.argv[1] + "/Assets/Scenes/Campaign.unity"
s = open(P).read()
if "1.6 Into Blakia" not in s:
    s = flags.add_flag(s, 1712040500, "1.6 Into Blakia", (0.97, 0.72), 1712040401, 1712040402)
s = flags.set_overrides(s, 1712040501, flags.MISSION_RE, flags.mission_entries(
    "Into Blakia",
    "With Blue Sun troops now in Blakian territory, we have no choice but to press the attack. The objective is the Blakian capital, and to do that we need to secure the runway inside their country. We expect minimal resistance, but be prepared for anything.",
    "Capture the Blakian runway.",
    "1.6 Into Blakia", (25, 40, 20),
    [("Anna", "The Minister of Defense has officially authorized a \"peacekeeping operation\" to \"stabilize\" the Blakian border region following unprovoked attacks from their side. In reality, it's a full-scale invasion, and you're the point of the spear for Jori's glory-seeking charge."),
     ("Gena", "The objective is Gurgen's palace in the capital. Take it. The political fallout is not your concern. We can play this by the book."),
     ("Jori", "Finally! A real war! I'll be sipping champagne in Gurgen's throne room by nightfall. Just try to keep up.")],
    [("Amara", "To all involved, this needless bloodshed ends now. The Green Cog Union is prepared to mediate a universally acceptable settlement to this crisis. I propose we form a committee on the future of the Blakian border."),
     ("Fatou", "Ms. President! Please let me expel them from Blakia! I can push them all the way back to the Federation border!"),
     ("Amara", "You've done enough."),
     ("Anna", "You did well, Commander. You held the line when Jori's ambition got our men killed. That's something.")],
    [("Amara", "To all involved, this needless bloodshed ends now. The Green Cog Union is establishing a demilitarized zone around the Blakian capital. Any and all Blue Sun Federation forces will withdraw immediately."),
     ("Gena", "We have no choice. Pull back to the border.")]))
open(P, "w").write(s)
print("ok")
