import re, sys
P = sys.argv[1] + "/Assets/Scenes/Campaign.unity"
s = open(P).read()
start = s.index("--- !u!1001 &1712040101")
end = s.index("\n--- ", start + 10)
block = s[start:end]
TARGET = "{fileID: 7364205516402891153, guid: 6ac3376308d45044d9fddc0c6d58ff97, type: 3}"
head, mods_and_rest = block.split("    m_Modifications:\n", 1)
mods, rest = mods_and_rest.split("    m_RemovedComponents:", 1)
entries = re.split(r"(?=^    - target: )", mods, flags=re.M)
entries = [e for e in entries if e.strip()]
drop = re.compile(r"propertyPath: '?(title|briefing|objectives|scenario|parTurns|parKills|parLosses|intro\.|outro\.|outroLost\.)")
kept = [e for e in entries if not (TARGET in e and drop.search(e))]
def q(v): return "'" + v.replace("'", "''") + "'"
def entry(path, value, obj="{fileID: 0}"):
    return "    - target: " + TARGET + "\n      propertyPath: " + path + "\n      value: " + value + "\n      objectReference: " + obj + "\n"
new = []
new.append(entry("title", q("Combat Trials")))
new.append(entry("briefing", q("Teaches tanks, cover (forest and hills) and firing first from cover, what the damage numbers depend on, supply units spreading supply, and capturing.")))
new.append(entry("objectives", q("Take the middle city and hold it for 2 turns, or wipe out the enemy.")))
new.append(entry("scenario", "1.2 Combat Trials"))
new.append(entry("parTurns", "10")); new.append(entry("parKills", "3")); new.append(entry("parLosses", "1"))
def arr(name, lines):
    out = [entry(name + ".Array.size", str(len(lines)))]
    for i, (who, text) in enumerate(lines):
        out.append(entry(name + ".Array.data[%d].Character" % i, who))
        out.append(entry(name + ".Array.data[%d].Text" % i, q(text)))
        out.append(entry(name + ".Array.data[%d].Portrait" % i, "0"))
    return out
new += arr("intro", [
    ("Gena", "Back in my day, we won with grit, not gadgets. Today's trial: seize the central city. Hold it for two days. Simple. Clean. Don't mess it up."),
    ("Jori", "Two days? I'm not waiting around that long. You're getting wiped out first round, loser."),
    ("Anna", "Commander, focus. Today's trial is more complex.")])
new += arr("outro", [
    ("Jori", "Grrr! This was a fluke! You hear me? A fluke! Wait until my father hears about this!"),
    ("Gena", "He followed the rules. You, on the other hand, have a loose tongue, Orlov. Discipline your unit."),
    ("Anna", "A solid performance, Commander. Improvising against armor with only infantry is a skill many commanders never master.")])
new += arr("outroLost", [
    ("Anna", "He's fielded armor without the proper counter. Pull back and regroup."),
    ("Jori", "And stay down! I've won, fair and square."),
    ("Gena", "A loss is a lesson. Make sure you learn it. Dismissed.")])
block2 = head + "    m_Modifications:\n" + "".join(kept) + "".join(new) + "    m_RemovedComponents:" + rest
s = s[:start] + block2 + s[end:]
open(P, "w").write(s)
print(len(entries), "->", len(kept) + len(new))
