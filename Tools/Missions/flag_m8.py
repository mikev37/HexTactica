import sys
sys.argv = [sys.argv[0], sys.argv[1], "none"]
import flags
P = sys.argv[1] + "/Assets/Scenes/Campaign.unity"
s = open(P).read()
if "1.8 Trial by Combat" not in s:
    s = flags.add_flag(s, 1712040700, "1.8 Trial by Combat", (0.86, 0.93), 1712040601, 1712040602)
s = flags.set_overrides(s, 1712040701, flags.MISSION_RE, flags.mission_entries(
    "Trial by Combat",
    "With peace tentatively restored, you are sent to oversee a demilitarized zone. The new Blakian government, backed by the Blue Sun Federation, is suppressing \"loyalist\" resistance. Your mission is to maintain order, but the real objective is to manage a political tinderbox.",
    "Maintain the DMZ. Defeat any hostiles that violate the cease-fire.",
    "1.8 Trial by Combat", (20, 30, 12),   # (Claude's first pars)
    [("Gena", "In the end, it looks like the exercise was a success. The Green Cog Union pulled out,"),
     ("Gena", "and we were able to show the country its \"rightful\" place in the Federation. You and Jori might be promoted by the end of this, Commander."),
     ("Kristoff", "A successful campaign, despite the complications. Your handling of the Union was... adequate. You will now command the peacekeeping force in the DMZ."),
     ("Kristoff", "I trust you understand the delicacy of the situation. The Green Cog Union left Blakia in the dust to negotiate in committee."),
     ("Anna", "Don't be fooled, Commander. The fighting isn't over. We're getting reports of Blakian loyalists who don't recognize the new government."),
     ("Anna", "This whole situation is a political minefield. Jori's recklessness got us bogged down, and the Union made us look like fools."),
     ("Anna", "Minister Orlov will need someone to take the fall for that embarrassment when he talks to Amara. It won't be his son. It'll be you."),
     ("Anna", "I'm gathering the proof we need to make sure Jori answers for what he did."),
     ("Jori", "Peacekeeping? Babysitting whining Blakians. What a waste of time.")],
    [("Kristoff", "An officer of the Blue Sun Federation attacked a fellow commander. A classified operation was exposed."),
     ("Kristoff", "And now, my son's incompetence is a matter of record, all because you and your spook couldn't keep it in-house."),
     ("Anna", "Minister, with all due respect, Commander Orlov was a rogue element who jeopardized the entire..."),
     ("Kristoff", "Silence. I don't care. Escort the bitch out. And you, Commander. You work for the Department of Defense, not for the FCI."),
     ("Kristoff", "I don't care who you kill or who you stick it in as long as I don't hear about it. This? I've heard about this."),
     ("Gena", "Brother fighting brother does not lead to victory. We were a house divided, and that's no way to reach the stars."),
     ("Kristoff", "You're discharged from the military, with extreme prejudice and as much dishonor as I can pour on it. Get out."),
     ("Kristoff", "If I see you again I'll shoot you myself. Whatever your goal in this exercise, you've failed.")],
    [("Kristoff", "Mutiny. To fire upon fellow Federation officers is treason."),
     ("Kristoff", "You attacked a commander, turned our own soldiers against each other, and broadcast our internal failures for all to see."),
     ("Anna", "I... I see. Commander, this is not how I wanted this to go."),
     ("Anna", "Kristoff, it will be good for our diplomatic relationship with the Union to have someone to blame for the Blakian affair."),
     ("Kristoff", "Ah, I see. In addition, I'm seeing in this report that you are to blame for the war crimes in Blakia,"),
     ("Kristoff", "including the hiring of mercenaries and the destruction of civilian infrastructure."),
     ("Kristoff", "The sentence is death. But it would be too messy. You'll be sent to the Vorkuta maximum security facility for the rest of your natural life."),
     ("Anna", "Sorry, Commander. I truly am. But this is bigger than you or me. Good luck in Vorkuta.")]))
s = flags.set_overrides(s, 1712040701, r"propertyPath: unlocksCampaigns", [
    flags.entry(flags.TARGET, "unlocksCampaigns.Array.size", "1"), flags.entry(flags.TARGET, "unlocksCampaigns.Array.data[0]", "Campaign 2")])
# Anna killed: the loss outro without her, and Jori's jab (owner, 2026-11-29; the Win/Lose action's Text names the ending).
ANNA_DEAD = [("Kristoff", "Mutiny. To fire upon fellow Federation officers is treason."),
     ("Kristoff", "You attacked a commander, turned our own soldiers against each other, and broadcast our internal failures for all to see."),
     ("Jori", "Shame your spook bitch isn't here to help you out."),
     ("Kristoff", "In addition, I'm seeing in this report that you are to blame for the war crimes in Blakia,"),
     ("Kristoff", "including the hiring of mercenaries and the destruction of civilian infrastructure."),
     ("Kristoff", "The sentence is death. But it would be too messy. You'll be sent to the Vorkuta maximum security facility for the rest of your natural life.")]
E = [flags.entry(flags.TARGET, "endingOutros.Array.size", "1"), flags.entry(flags.TARGET, "endingOutros.Array.data[0].ending", "Anna killed"),
     flags.entry(flags.TARGET, "endingOutros.Array.data[0].lines.Array.size", str(len(ANNA_DEAD)))]
for i, (who, text) in enumerate(ANNA_DEAD):
    E += [flags.entry(flags.TARGET, "endingOutros.Array.data[0].lines.Array.data[%d].Character" % i, who),
          flags.entry(flags.TARGET, "endingOutros.Array.data[0].lines.Array.data[%d].Text" % i, flags.q(text)),
          flags.entry(flags.TARGET, "endingOutros.Array.data[0].lines.Array.data[%d].Portrait" % i, "0")]
s = flags.set_overrides(s, 1712040701, r"propertyPath: endingOutros", E)
open(P, "w").write(s)
print("ok")
