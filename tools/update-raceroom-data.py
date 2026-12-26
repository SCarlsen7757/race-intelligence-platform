#!/usr/bin/env python3
"""Get RaceRoom's newest list of cars, liveries and tracks.

    python tools/update-raceroom-data.py

Its developer publishes it at https://github.com/sector3studios/r3e-spectator-overlay, and it is free to use (Unlicense). The
file is kept exactly as it is there. A list that misses a part is an error, and one that misses something that ours has is not written.
"""

from __future__ import annotations

import json
import sys
import urllib.request
from pathlib import Path

SOURCE = "https://raw.githubusercontent.com/sector3studios/r3e-spectator-overlay/master/r3e-data.json"
FILE = Path(__file__).resolve().parent.parent / "src" / "RaceIntelligence.Ingest.RaceRoom" / "r3e-data.json"
PARTS = ("classes", "manufacturers", "cars", "teams", "liveries", "tracks", "layouts")


def main() -> int:
    with urllib.request.urlopen(SOURCE, timeout=60) as answer:
        newest = answer.read()

    old, new = json.loads(FILE.read_bytes()), json.loads(newest)
    gone = False
    for part in PARTS:
        before, after = old[part], new[part]
        added = [one for id, one in after.items() if id not in before]
        missing = [one for id, one in before.items() if id not in after]
        changed = sum(1 for id, one in after.items() if id in before and before[id] != one)
        print(f"{part}: {len(after)}, {len(added)} new, {changed} changed, {len(missing)} gone")
        if part in ("classes", "cars", "tracks"):
            for one in added:
                print(f"  new: {one['Name'].strip()} ({one['Id']})")
        for one in missing:
            print(f"  gone: {one['Name'].strip()} ({one['Id']})")
        gone |= bool(missing)

    if gone and "--accept-gone" not in sys.argv:
        print("Nothing is written. If it is right that these are gone, run it again with --accept-gone.")
        return 1

    FILE.write_bytes(newest)
    return 0


if __name__ == "__main__":
    sys.exit(main())
