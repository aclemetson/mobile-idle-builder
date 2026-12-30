"""Builds what the Publish Season workflow writes for one season file (#642, live-ops seasons).

A season is one JSON file in live-ops/seasons/<id>.json, in the same shape as Assets/Resources/Seasons. Publishing
writes it to two places, so the game and the server always run the same season:
  - Cloud Save custom item season_<id>, key "def": the server reads it in SeasonReport / SeasonClaim.
  - Remote Config season.id and season.def (string): the game reads them at the next cold start.
The game's full checks (stages, bands, tiers, triggers) run in the Cloud Code module's tests
(LiveOpsSeasons_AllFilesPassTheGamesChecks); this script checks the file shape and builds the payloads.

  python scripts/season_publish.py check <season.json>
  python scripts/season_publish.py build <season.json> <remote-config.json> <cloud-save.json>
"""
import datetime
import json
import re
import sys
from pathlib import Path

ID_PATTERN = re.compile(r"^[A-Za-z0-9_-]{1,40}$")
REQUIRED = ("id", "name", "startUtc", "days", "tierPoints", "tiers", "tasks", "daily")


def check(doc: dict, file_name: str) -> tuple:
    """Errors (blocking) and warnings for one season document."""
    errors, warnings = [], []
    if not isinstance(doc, dict):
        return ["the file is not a JSON object"], warnings
    for key in REQUIRED:
        if key not in doc:
            errors.append(f"missing '{key}'")
    sid = doc.get("id")
    if not isinstance(sid, str) or not ID_PATTERN.match(sid):
        errors.append(f"id '{sid}' must be 1-40 letters, digits, _ or -")
    elif Path(file_name).stem != sid:
        errors.append(f"id '{sid}' must match the file name ({Path(file_name).stem})")
    try:
        start = datetime.date.fromisoformat(str(doc.get("startUtc")))
        if start.weekday() != 0:
            warnings.append(f"startUtc {start} is a {start.strftime('%A')}; seasons normally start on a Monday")
    except ValueError:
        errors.append(f"startUtc '{doc.get('startUtc')}' is not yyyy-MM-dd")
    days = doc.get("days")
    if not isinstance(days, int) or days < 1:
        errors.append("days must be a whole number of at least 1")
    return errors, warnings


def build(doc: dict) -> tuple:
    """(Remote Config keys, Cloud Save request body)."""
    compact = json.dumps(doc, ensure_ascii=False, separators=(",", ":"))
    return {"season.id": doc["id"], "season.def": compact}, {"key": "def", "value": doc}


def main(argv):
    if len(argv) < 3 or argv[1] not in ("check", "build") or (argv[1] == "build" and len(argv) != 5):
        sys.exit(__doc__)
    path = Path(argv[2])
    doc = json.loads(path.read_text(encoding="utf-8"))
    errors, warnings = check(doc, path.name)
    for w in warnings:
        print(f"warning: {w}")
    for e in errors:
        print(f"error: {e}")
    if errors:
        print(f"{path}: {len(errors)} error(s), not publishable")
        return 1
    print(f"{path}: OK ({doc['id']}, starts {doc['startUtc']}, {doc['days']} days)")
    if argv[1] == "build":
        rc, cs = build(doc)
        Path(argv[3]).write_text(json.dumps(rc, ensure_ascii=False, indent=2), encoding="utf-8")
        Path(argv[4]).write_text(json.dumps(cs, ensure_ascii=False), encoding="utf-8")
        print(f"wrote {argv[3]} ({', '.join(rc)}) and {argv[4]} (Cloud Save season_{doc['id']} / def)")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
