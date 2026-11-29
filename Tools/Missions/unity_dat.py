"""Writes a scenario .dat exactly as the game's Save Scenario does. Kept for the builders: the work is in scenario.py
(a Python copy of the game's writer, checked byte for byte against it), so nothing here runs the game.

  write(path, data, repo)   data: the file as a dict (json.load keeps key order). repo is unused (kept for callers).
"""
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import scenario

def write(path, d, repo=None): scenario.save(path, d)
