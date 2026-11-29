"""1.1 Field Exercises, playtest amends (2026-11-25): what is said depends on how Jori's Pride dies."""
import sys; sys.path.insert(0, __import__("os").path.dirname(__import__("os").path.dirname(__import__("os").path.abspath(__file__))))
from patch import *
m = Mission(sys.argv[1], "1.1 Field Exercises")
JORI, PRIDE = 112, "Jori's Pride"
# Said before the win (the win would end the game at once): S1 is switched off first, so it does not end it under the lines.
m.put(trigger("1.23 Jori's Pride killed", UnitKilled, [*disable("S1 Jori has no units"), cam_unit("{unit}"), say(
    ("Jori", "No!"),
    ("Anna", "Impressive work, Commander. I thought he'd run out of supplies, but you managed to surpass my expectations.")),
    {"Type": Win, "Side": HUMAN}], Side=JORI, UnitTag=PRIDE, Value=1), before="S1 Jori has no units")
m.put(trigger("1.24 Jori's Pride starved", UnitKilled, [*disable("S1 Jori has no units"), cam_unit("{unit}"), say(
    ("Federation Soldier", "We can't go on like this... we surrender."),
    ("Anna", "Shows you how important staying in supply is.")),
    {"Type": Win, "Side": HUMAN}], Side=JORI, UnitTag=PRIDE, Value=2), before="S1 Jori has no units")
m.save()
