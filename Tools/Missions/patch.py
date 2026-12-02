"""Amends a campaign mission's scenario file in place: the file as it is in the repo (the owner's Save Scenario edits
kept) is read, triggers are changed, added or removed by name, and it is written back exactly as Save Scenario writes it
(scenario.save). Use: m = Mission(repo, "1.1 Field Exercises"); m.add(...); m.save()."""
import json, copy
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import scenario

HUMAN, AI, ANY = -2, -3, -1

# conditions
LevelStart, UnitEnters, UnitKilled, BuildingCaptured, BuildingDestroyed, DayReached, UnitsInArea = 0, 1, 2, 3, 4, 5, 6
Ambush_ = 37
UnitDamaged, TurnOver, UnitHealed, UnitStarving = 10, 11, 12, 13
AfterTrigger, AllOf, AnyOf, NoneOf, TurnStarted, UnitsAtMost, BuildingOwned, UnitCutOff, UnitsAtLeast = 17, 18, 19, 20, 21, 22, 23, 24, 25
UnitSelected, UnitSpent, UnitSpotted, UnitBoarded, UnitUnloaded = 26, 28, 29, 30, 31
MoveProposed, EnemyInspected, AttackProposed, Ambush, UnitMoved, UnitsExposed = 34, 35, 36, 37, 38, 39
UnloadProposed, SupplyContact, BuildingDamaged, Briefing = 40, 41, 42, 43
# actions
Dialogue, Camera, ShowMarker, HideMarker, Win, Lose, Spawn, GiveUnits = 0, 1, 2, 3, 6, 7, 8, 9
SetStat, Enable, Disable, DestroyUnits, Reset, Ready, Wait, FrameBoard, Order = 16, 17, 18, 20, 22, 23, 24, 25, 26
SetFog, StrikeTile, Place, MarkReach, Salute, BonusStars, Reveal, Highlight = 28, 29, 30, 31, 32, 33, 34, 35
SetTeam, SetObjective, ProtectGround, PlaceBuilding, SetAIObjective = 36, 37, 38, 39, 40
FiredFromFog = 44
AttackRepulsed = 45
UnitAttacked = 46

ZOOM = 17   # the camera's close-up (orthographic size) for a scene


def line(who, text): return {"Character": who, "Text": text, "Sound": "", "Portrait": 0}
def say(*pairs): return {"Type": Dialogue, "Lines": [line(w, t) for w, t in pairs]}
def cam_unit(u, s=0.8, zoom=ZOOM): return {"Type": Camera, "AtUnit": u, "Zoom": zoom, "Seconds": s}
def cam_tile(xy, s=0.8, zoom=ZOOM): return {"Type": Camera, "TileX": xy[0], "TileY": xy[1], "Zoom": zoom, "Seconds": s}
def whole_map(): return {"Type": FrameBoard}
def mark_unit(mid, u, text, look="Marker"): return {"Type": ShowMarker, "Marker": look, "MarkerId": mid, "Text": text, "AtUnit": u}
def mark_tile(mid, xy, text, look="Marker"): return {"Type": ShowMarker, "Marker": look, "MarkerId": mid, "Text": text, "TileX": xy[0], "TileY": xy[1]}
def unmark(mid=""): return {"Type": HideMarker, "MarkerId": mid}
def enable(*n): return [{"Type": Enable, "Trigger": x} for x in n]
def disable(*n): return [{"Type": Disable, "Trigger": x} for x in n]
def reset(*n): return [{"Type": Reset, "Trigger": x} for x in n]
def wait(s): return {"Type": Wait, "Seconds": s}
def reveal(rid, xy, r=1, side=HUMAN): return {"Type": Reveal, "Side": side, "TileX": xy[0], "TileY": xy[1], "Radius": r, "MarkerId": rid, "On": True}
def unreveal(rid): return {"Type": Reveal, "MarkerId": rid, "On": False}
def highlight(what, hid=""): return {"Type": Highlight, "Text": what, "MarkerId": hid, "On": True}
def unhighlight(hid): return {"Type": Highlight, "MarkerId": hid, "On": False}
def stars(n, why): return {"Type": BonusStars, "Value": n, "Text": why}
def order_to(side, tag, xy): return {"Type": Order, "UnitSide": side, "UnitTag": tag, "TileX": xy[0], "TileY": xy[1]}
def order_at(side, tag, target_side, **kw): return dict({"Type": Order, "UnitSide": side, "UnitTag": tag, "TargetSide": target_side}, **kw)
def spawn(side, kind, xy, tag="", out_of_sight=False, ready=True):
    return {"Type": Spawn, "Side": side, "UnitKind": kind, "TileX": xy[0], "TileY": xy[1], "Count": 1, "Value": 6, "Veterancy": 0,
            "UnitTag": tag, "ReadyToAct": ready, "OutOfSight": out_of_sight}
def hold(side, tag): return {"Type": Ready, "UnitSide": side, "UnitTag": tag, "Value": 0}
def area(xy, r=0): return dict(InArea=True, TileX=xy[0], TileY=xy[1], Radius=r)


def trigger(name, cond, actions=(), enabled=True, **f):
    t = {"Name": name, "Enabled": enabled, "Condition": cond, "Actions": list(actions)}
    t.update(f)
    if not t["Actions"]: t["Actions"] = [wait(0)]
    return t


def part(name, cond, **f):
    return trigger(name, cond, (), enabled=False, **f)


class Mission:
    def __init__(self, repo, name):
        self.repo = repo
        self.path = repo + "/Assets/Resources/Campaign/Scenarios/" + name + ".dat"
        self.d = json.load(open(self.path))
        self.T = self.d["script"]["Triggers"]

    def names(self): return [t["Name"] for t in self.T]

    def get(self, name):
        for t in self.T:
            if t["Name"] == name: return t
        raise KeyError(name)

    def has(self, name): return any(t["Name"] == name for t in self.T)

    def _at(self, name): return self.names().index(name)

    def put(self, t, before=None, after=None):
        """Add a trigger (or replace the one of its name, where it stands); before/after: where a new one goes."""
        if self.has(t["Name"]):
            self.T[self._at(t["Name"])] = t
        elif before: self.T.insert(self._at(before), t)
        elif after: self.T.insert(self._at(after) + 1, t)
        else: self.T.append(t)
        return t

    def remove(self, *names):
        for n in names:
            if self.has(n): del self.T[self._at(n)]

    def check(self):
        names = self.names()
        assert len(names) == len(set(names)), [n for n in names if names.count(n) > 1]
        for t in self.T:
            for p in t.get("Parts", []): assert p in names, (t["Name"], p)
            if t.get("Condition") == AfterTrigger: assert t.get("AfterTrigger") in names, t["Name"]
            for a in t["Actions"]:
                if a["Type"] in (Enable, Disable, Reset) and a.get("Trigger"): assert a["Trigger"] in names, (t["Name"], a["Trigger"])

    def save(self):
        self.check()
        scenario.save(self.path, self.d)
        print(self.path.split("/")[-1], len(self.T), "triggers")
