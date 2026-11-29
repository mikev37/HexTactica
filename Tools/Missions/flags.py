"""Campaign.unity flag edits. add_flag copies the 1.2 flag (PrefabInstance &1712040101) as a new flag."""
import re
P = None
TARGET = "{fileID: 7364205516402891153, guid: 6ac3376308d45044d9fddc0c6d58ff97, type: 3}"
ROOTRECT = "{fileID: 440116831460846396, guid: 6ac3376308d45044d9fddc0c6d58ff97, type: 3}"
NAME_T = "{fileID: 3718294514905684263, guid: 6ac3376308d45044d9fddc0c6d58ff97, type: 3}"
def q(v): return "'" + v.replace("'", "''") + "'"
def entry(target, path, value, obj="{fileID: 0}"):
    return "    - target: " + target + "\n      propertyPath: " + path + "\n      value: " + value + "\n      objectReference: " + obj + "\n"
def block(s, inst):
    start = s.index("--- !u!1001 &%d" % inst); end = s.index("\n--- ", start + 10)
    return start, end
def split_mods(b):
    head, rest = b.split("    m_Modifications:\n", 1)
    mods, tail = rest.split("    m_RemovedComponents:", 1)
    entries = [e for e in re.split(r"(?=^    - target: )", mods, flags=re.M) if e.strip()]
    return head, entries, tail
def set_overrides(s, inst, drop_re, new_entries):
    start, end = block(s, inst)
    head, entries, tail = split_mods(s[start:end])
    kept = [e for e in entries if not re.search(drop_re, e)]
    return s[:start] + head + "    m_Modifications:\n" + "".join(kept) + "".join(new_entries) + "    m_RemovedComponents:" + tail + s[end:]
def mission_entries(title, briefing, objectives, scenario, pars, intro, outro, lost):
    out = [entry(TARGET, "title", q(title)), entry(TARGET, "briefing", q(briefing)), entry(TARGET, "objectives", q(objectives)),
           entry(TARGET, "scenario", scenario), entry(TARGET, "parTurns", str(pars[0])), entry(TARGET, "parKills", str(pars[1])), entry(TARGET, "parLosses", str(pars[2]))]
    for name, lines in (("intro", intro), ("outro", outro), ("outroLost", lost)):
        out.append(entry(TARGET, name + ".Array.size", str(len(lines))))
        for i, (who, text) in enumerate(lines):
            out.append(entry(TARGET, name + ".Array.data[%d].Character" % i, who))
            out.append(entry(TARGET, name + ".Array.data[%d].Text" % i, q(text)))
            out.append(entry(TARGET, name + ".Array.data[%d].Portrait" % i, "0"))
    return out
MISSION_RE = r"propertyPath: '?(title|briefing|objectives|scenario|parTurns|parKills|parLosses|intro\.|outro\.|outroLost\.)"
def add_flag(s, base, name, anchor, unlocked_by, after_rect):
    """A new flag (ids base+1 instance, +2 rect, +3 mission) copied from the 1.2 flag; unlocked_by: the instance whose flag unlocks it."""
    start, end = block(s, 1712040101)
    b = s[start:end]
    tail_start = end
    # its two stripped objects follow it
    strip_end = s.index("--- !u!1 ", tail_start) if False else None
    m = re.search(r"\n--- !u!224 &1712040102 stripped\n(?:.*\n)*?--- !u!114 &1712040103 stripped\nMonoBehaviour:\n(?:  .*\n)*", s)
    stripped = m.group(0)
    nb = b.replace("&1712040101", "&%d" % (base + 1))
    head, entries, tail = split_mods(nb)
    drop = MISSION_RE[:-1] + r"|unlocks|availableAtStart|m_Name|m_AnchorMin|m_AnchorMax|m_AnchoredPosition)"
    kept = [e for e in entries if not re.search(drop, e)]
    kept.append(entry(NAME_T, "m_Name", name))
    kept.append(entry(TARGET, "availableAtStart", "0"))
    for k, v in (("m_AnchorMin.x", anchor[0]), ("m_AnchorMax.x", anchor[0]), ("m_AnchorMin.y", anchor[1]), ("m_AnchorMax.y", anchor[1]),
                 ("m_AnchoredPosition.x", 0), ("m_AnchoredPosition.y", 0)):
        kept.append(entry(ROOTRECT, k, str(v)))
    nb = head + "    m_Modifications:\n" + "".join(kept) + "    m_RemovedComponents:" + tail
    ns = stripped.replace("&1712040102", "&%d" % (base + 2)).replace("&1712040103", "&%d" % (base + 3)).replace("{fileID: 1712040101}", "{fileID: %d}" % (base + 1))
    assert "&%d" % (base + 1) not in s
    # after the last stripped object of the 1.2 flag
    at = s.index(stripped) + len(stripped)
    s = s[:at] + nb[0:] .rstrip("\n").join(["", ""]) + "\n" + ns.lstrip("\n") + s[at:] if False else s[:at] + nb.rstrip("\n") + "\n" + ns.lstrip("\n") + s[at:]
    # the flags' parent lists it
    line = "  - {fileID: %d}\n" % after_rect
    assert s.count(line) == 1, after_rect
    s = s.replace(line, line + "  - {fileID: %d}\n" % (base + 2), 1)
    # the flag before unlocks it
    s = set_overrides(s, unlocked_by, r"propertyPath: '?unlocks\.", [
        entry(TARGET, "unlocks.Array.size", "1"),
        entry(TARGET, "'unlocks.Array.data[0]'", "", "{fileID: %d}" % (base + 3))])
    return s

if __name__ == "__main__":
    import sys
    P = sys.argv[1] + "/Assets/Scenes/Campaign.unity"
    s = open(P).read()
    what = sys.argv[2]
    if what == "m3":
        s = add_flag(s, 1712040200, "1.3 Transit Trouble", (0.7, 0.5), 1712040101, 1712040102)
        s = set_overrides(s, 1712040201, MISSION_RE, mission_entries(
            "Transit Trouble",
            "Learn to use transports, roads, carrying supply in a vehicle, why unloading it far out cuts it off, and enemies cutting a supply line.",
            "Take the village. Keep your squad supplied on the way.",
            "1.3 Transit Trouble", (6, 1, 0),
            [("Gena", "The last exercise is a wash. Both sides were cheating, so I won't count it against anyone. We'll try again, the objective is the same: seize the central city. This time, no more tanks."),
             ("Jori", "He's got one more chance to be embarrassed in front of everyone."),
             ("Anna", "Yeah right. I'm on to you.")],
            [("Gena", "You know what? I'm calling it. Round one goes to the Commander. Jori, I'm sorry, but this exercise was a disaster. Go to the mess hall and think about what you did wrong."),
             ("Jori", "Whatever. We'll see how you fare in the live fire clash tomorrow, when father is watching."),
             ("Anna", "I'm more interested in those bandits. Why would they attack us in the middle of a Federation exercise? Let's do some digging.")],
            [("Anna", "We're cut off! We can't advance or retreat! We need to get out of here!"),
             ("Jori", "Hah! That's what you get for trying to be clever. You're stuck! I win.")]))
        # 1.2 no longer opens Campaign 2
        s = set_overrides(s, 1712040101, r"propertyPath: '?unlocksCampaigns", [entry(TARGET, "unlocksCampaigns.Array.size", "0")])
    if what == "m4":
        s = add_flag(s, 1712040300, "1.4 Live Fire", (0.85, 0.45), 1712040201, 1712040202)
        s = set_overrides(s, 1712040301, MISSION_RE, mission_entries(
            "Live Fire",
            "The exercise proper begins: a full battle, both sides even, opened with a cannon salute. Kristoff Orlov, Jori's father, is expected to watch.",
            "Defeat Jori's force or take his HQ.",
            "1.4 Live Fire", (12, 10, 3),
            [("Anna", "This is the main event. Minister Orlov himself will be observing. Jori will do anything to impress him. Be ready for anything."),
             ("Jori", "Father!")],
            [("Anna", "Blakians should know better than to cross our border. Even if they are just bandits, it's a provocation. I'm going to look into this."),
             ("Gena", "And to think that we were once one nation with one dream... How the mighty have fallen. He fought well, but he relied too much on tricks. A good commander relies on fundamentals."),
             ("Jori", "You may have won this little game, but I swear, I'll see you court-martialed for your disrespect!")],
            [("Anna", "This is a disaster. Federal troops lose to bandits? What an embarrassment.")]))
    open(P, "w").write(s)
    print("ok")
