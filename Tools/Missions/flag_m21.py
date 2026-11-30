"""Act 2's first flag: 2.1 Savannah Sunrise on the Campaign 2 map (Assets/Scenes/Campaign 2.unity), open from the start.

Campaign 2 had no flags, so the flag is copied from Act 1's 1.2 flag (Campaign.unity, PrefabInstance &1712040101) and
put under Campaign 2's Flags (RectTransform &401). Run: python3 Tools/Missions/flag_m21.py <repo root>. Rerunning only
rewrites the flag's mission fields."""
import re, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import flags as F

ROOT = sys.argv[1]
P = ROOT + "/Assets/Scenes/Campaign 2.unity"
BASE = 1712042100          # instance BASE+1, its rect BASE+2, its Mission BASE+3
FLAGS_RECT = 401
SPOT = (0.3, 0.5)          # (Claude's first spot: the owner sets it)
s = open(P).read()

if "&%d" % (BASE + 1) not in s:
    act1 = open(ROOT + "/Assets/Scenes/Campaign.unity").read()
    start, end = F.block(act1, 1712040101)
    b = act1[start:end].replace("&1712040101", "&%d" % (BASE + 1))
    b = re.sub(r"m_TransformParent: \{fileID: \d+\}", "m_TransformParent: {fileID: %d}" % FLAGS_RECT, b)
    head, entries, tail = F.split_mods(b)
    drop = F.MISSION_RE[:-1] + r"|unlocks|blocks|availableAtStart|m_Name|m_AnchorMin|m_AnchorMax|m_AnchoredPosition)"
    kept = [e for e in entries if not re.search(drop, e)]
    for e in kept:   # (nothing kept may point at an object of the Act 1 scene)
        assert not re.search(r"objectReference: \{fileID: [1-9]\d*\}", e), e
    kept.append(F.entry(F.NAME_T, "m_Name", "2.1 Savannah Sunrise"))
    kept.append(F.entry(F.TARGET, "availableAtStart", "1"))
    for k, v in (("m_AnchorMin.x", SPOT[0]), ("m_AnchorMax.x", SPOT[0]), ("m_AnchorMin.y", SPOT[1]), ("m_AnchorMax.y", SPOT[1]),
                 ("m_AnchoredPosition.x", 0), ("m_AnchoredPosition.y", 0)):
        kept.append(F.entry(F.ROOTRECT, k, str(v)))
    b = head + "    m_Modifications:\n" + "".join(kept) + "    m_RemovedComponents:" + tail
    m = re.search(r"\n--- !u!224 &1712040102 stripped\n(?:.*\n)*?--- !u!114 &1712040103 stripped\nMonoBehaviour:\n(?:  .*\n)*", act1)
    stripped = m.group(0).replace("&1712040102", "&%d" % (BASE + 2)).replace("&1712040103", "&%d" % (BASE + 3)).replace(
        "{fileID: 1712040101}", "{fileID: %d}" % (BASE + 1))
    s = s.rstrip("\n") + "\n" + b.rstrip("\n") + "\n" + stripped.lstrip("\n")
    # Campaign 2's Flags lists it
    at = s.index("--- !u!224 &%d\n" % FLAGS_RECT); stop = s.index("\n--- ", at + 5)
    rect = s[at:stop]
    assert rect.count("  m_Children: []\n") == 1
    s = s[:at] + rect.replace("  m_Children: []\n", "  m_Children:\n  - {fileID: %d}\n" % (BASE + 2)) + s[stop:]

s = F.set_overrides(s, BASE + 1, F.MISSION_RE, F.mission_entries(
    "Savannah Sunrise",
    "Welcome to Mado, Commander. Or should I say ex-Commander? Don't worry, the FCI takes care of their own.",
    "Secure the gold mining villages of Bani and Jal.",
    "2.1 Savannah Sunrise", (12, 6, 2),   # (Claude's first pars)
    [("Serge Vasiliev", "So you're the new kid, huh? Anna told me you're pretty good. Well, welcome to hell, let me show you around.")],
    [("Asiri 1", "A new age of prosperity dawns for Mado, all thanks to our partnership, friend!")],
    [("Serge Vasiliev", "You disappoint me.")]))
open(P, "w").write(s)
print("ok")
