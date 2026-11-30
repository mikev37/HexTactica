"""2.2's flag on the Campaign 2 map, unlocked by winning 2.1. Copied from 2.1's flag (flag_m21.py, &1712042101).
Run: python3 Tools/Missions/flag_m22.py <repo root> (after flag_m21.py). Rerunning only rewrites the mission fields."""
import re, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import flags as F

ROOT = sys.argv[1]
P = ROOT + "/Assets/Scenes/Campaign 2.unity"
FROM, BASE, FLAGS_RECT = 1712042100, 1712042200, 401
SPOT = (0.45, 0.45)   # (Claude's first spot: the owner sets it)
s = open(P).read()

if "&%d" % (BASE + 1) not in s:
    start, end = F.block(s, FROM + 1)
    b = s[start:end].replace("&%d" % (FROM + 1), "&%d" % (BASE + 1))
    head, entries, tail = F.split_mods(b)
    drop = F.MISSION_RE[:-1] + r"|unlocks|blocks|availableAtStart|m_Name|m_AnchorMin|m_AnchorMax|m_AnchoredPosition)"
    kept = [e for e in entries if not re.search(drop, e)]
    kept.append(F.entry(F.NAME_T, "m_Name", "2.2 Desert Quartet"))
    kept.append(F.entry(F.TARGET, "availableAtStart", "0"))
    for k, v in (("m_AnchorMin.x", SPOT[0]), ("m_AnchorMax.x", SPOT[0]), ("m_AnchorMin.y", SPOT[1]), ("m_AnchorMax.y", SPOT[1]),
                 ("m_AnchoredPosition.x", 0), ("m_AnchoredPosition.y", 0)):
        kept.append(F.entry(F.ROOTRECT, k, str(v)))
    b = head + "    m_Modifications:\n" + "".join(kept) + "    m_RemovedComponents:" + tail
    m = re.search(r"\n--- !u!224 &%d stripped\n(?:.*\n)*?--- !u!114 &%d stripped\nMonoBehaviour:\n(?:  .*\n)*" % (FROM + 2, FROM + 3), s)
    stripped = m.group(0).replace("&%d" % (FROM + 2), "&%d" % (BASE + 2)).replace("&%d" % (FROM + 3), "&%d" % (BASE + 3)).replace(
        "{fileID: %d}" % (FROM + 1), "{fileID: %d}" % (BASE + 1))
    s = s.rstrip("\n") + "\n" + b.rstrip("\n") + "\n" + stripped.lstrip("\n")
    at = s.index("--- !u!224 &%d\n" % FLAGS_RECT); stop = s.index("\n--- ", at + 5)
    rect = s[at:stop]
    line = "  - {fileID: %d}\n" % (FROM + 2)
    assert rect.count(line) == 1
    s = s[:at] + rect.replace(line, line + "  - {fileID: %d}\n" % (BASE + 2)) + s[stop:]
    # 2.1 unlocks it
    s = F.set_overrides(s, FROM + 1, r"propertyPath: '?unlocks\.", [
        F.entry(F.TARGET, "unlocks.Array.size", "1"), F.entry(F.TARGET, "'unlocks.Array.data[0]'", "", "{fileID: %d}" % (BASE + 3))])

s = F.set_overrides(s, BASE + 1, F.MISSION_RE, F.mission_entries(
    "Desert Quartet",   # (owner, 2026-11-30)
    "Secure a former Colonial army base. This will be our new forward operating base, and will be key to securing the region.",
    "Capture the Army Base and the 3 cities around it.",
    "2.2 Desert Quartet", (20, 15, 4),   # (Claude's first pars)
    [("Serge Vasiliev", "Hey kid, get ready to roll out. We got Intel on an old Colonial Cog Union base."),
     ("Serge Vasiliev", "The Union left in a hurry, so if we can get there before the warlords and tribals tear it apart, it's ours."),
     ("Asiri 1", "My friend, we cannot let these lawless Vandals get their hands on such a valuable strategic asset."),
     ("Asiri 1", "With it, we can train a true army, a force for order and progress!")],
    [("Asiri 1", "Magnificent! With this base, we can finally build a national army! The people will see we are their true protectors."),
     ("Asiri 1", "Your name will be legendary in Mado, my friend!"),
     ("Serge Vasiliev", "You did good, kid. Real good. But this is just the beginning. There's always another warlord, another mine, another payday.")],
    [("Rebel", "We have driven the foreign devils from our lands!"),
     ("Warlord", "This territory is ours now!"),
     ("Serge Vasiliev", "Well, kid... you blew it. There goes our bonus. And probably our client's goodwill.")]))
# (the flag's object name: written once at the copy, kept current here)
s = F.set_overrides(s, BASE + 1, r"propertyPath: m_Name\n      value: 2\.2", [F.entry(F.NAME_T, "m_Name", "2.2 Desert Quartet")])
open(P, "w").write(s)
print("ok")
