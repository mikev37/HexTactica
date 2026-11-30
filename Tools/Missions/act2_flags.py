"""Act 2 flags on the Campaign 2 map (Assets/Scenes/Campaign 2.unity): a mission's flag copied from the one before it,
unlocked by it. flag_m21.py made the first (&1712042101, from Act 1's 1.2); flag_m22.py the second by hand; this is the
same step for 2.3 on: flag(s, before, base, name, spot) then flags.set_overrides for its mission fields."""
import re
import flags as F
FLAGS_RECT = 401

def flag(s, before, base, name, spot):
    """The flag base+1 (rect base+2, Mission base+3), copied from the flag before+1, under Campaign 2's Flags, unlocked by it.
    Once made, only its object name is kept current."""
    if "&%d" % (base + 1) not in s:
        start, end = F.block(s, before + 1)
        b = s[start:end].replace("&%d" % (before + 1), "&%d" % (base + 1))
        head, entries, tail = F.split_mods(b)
        drop = F.MISSION_RE[:-1] + r"|unlocks|blocks|availableAtStart|m_Name|m_AnchorMin|m_AnchorMax|m_AnchoredPosition)"
        kept = [e for e in entries if not re.search(drop, e)]
        kept.append(F.entry(F.NAME_T, "m_Name", name))
        kept.append(F.entry(F.TARGET, "availableAtStart", "0"))
        for k, v in (("m_AnchorMin.x", spot[0]), ("m_AnchorMax.x", spot[0]), ("m_AnchorMin.y", spot[1]), ("m_AnchorMax.y", spot[1]),
                     ("m_AnchoredPosition.x", 0), ("m_AnchoredPosition.y", 0)):
            kept.append(F.entry(F.ROOTRECT, k, str(v)))
        b = head + "    m_Modifications:\n" + "".join(kept) + "    m_RemovedComponents:" + tail
        m = re.search(r"\n--- !u!224 &%d stripped\n(?:.*\n)*?--- !u!114 &%d stripped\nMonoBehaviour:\n(?:  .*\n)*" % (before + 2, before + 3), s)
        stripped = m.group(0).replace("&%d" % (before + 2), "&%d" % (base + 2)).replace("&%d" % (before + 3), "&%d" % (base + 3)).replace(
            "{fileID: %d}" % (before + 1), "{fileID: %d}" % (base + 1))
        s = s.rstrip("\n") + "\n" + b.rstrip("\n") + "\n" + stripped.lstrip("\n")
        at = s.index("--- !u!224 &%d\n" % FLAGS_RECT); stop = s.index("\n--- ", at + 5)
        rect = s[at:stop]
        line = "  - {fileID: %d}\n" % (before + 2)
        assert rect.count(line) == 1
        s = s[:at] + rect.replace(line, line + "  - {fileID: %d}\n" % (base + 2)) + s[stop:]
        s = F.set_overrides(s, before + 1, r"propertyPath: '?unlocks\.", [
            F.entry(F.TARGET, "unlocks.Array.size", "1"), F.entry(F.TARGET, "'unlocks.Array.data[0]'", "", "{fileID: %d}" % (base + 3))])
    s = F.set_overrides(s, base + 1, r"propertyPath: m_Name\n", [F.entry(F.NAME_T, "m_Name", name)])
    return s
