import sys
sys.argv = [sys.argv[0], sys.argv[1], "none"]
import flags
P = sys.argv[1] + "/Assets/Scenes/Campaign.unity"
s = open(P).read()
if "1.7 No Fly Zone" not in s:
    s = flags.add_flag(s, 1712040600, "1.7 No Fly Zone", (0.93, 0.84), 1712040501, 1712040502)
s = flags.set_overrides(s, 1712040601, flags.MISSION_RE, flags.mission_entries(
    "No Fly Zone",
    "The Green Cog Union has enforced a \"no-fly zone\" over Blakia. Jori's remaining forces are trapped behind enemy lines, cut off from supply and on the verge of collapse. Your mission is to break through the Union lines, extract Jori, and pull back to the Federation border. This is an off-the-books operation. If you are caught, the Federation will deny all knowledge of your existence.",
    "Locate and rescue Jori's command unit. Destroy the GCU runway to halt their air operations.",
    "1.7 No Fly Zone", (18, 15, 10),
    [("Anna", "The cease-fire is holding, but just barely. The Union has set up a cordon. Jori's task force is trapped in the south. Officially, we're not supposed to move the line of contact. Unofficially, we can't let the Minister's son become a POW. You're going in to get him out."),
     ("Gena", "A fool's errand. But the political calculus is clear. We cannot abandon an Orlov, no matter how incompetent. Get him back. Avoid a major confrontation with the Union if possible."),
     ("Jori", "...anyone... this is Commander Orlov... we're holed up in some miserable village... supplies are gone... my men are eating leather... does anyone read me? Over...")],
    [("Kristoff", "We've settled on a cease fire. The Blakians have had 'elections' and replaced Gurgen with a more pro-federation, less greenie leader. Amara can go back to her committees and Jori's little misadventure will be quietly forgotten."),
     ("Gena", "You did good work cleaning up his mess.")],
    [("Anna", "We failed to break through. Jori's unit is gone. We have to pull back before the Union counterattacks."),
     ("Fatou", "They are fleeing. A wise choice. This is an embarrassment the Blue Sun Federation will not soon forget.")]))
open(P, "w").write(s)
print("ok")
