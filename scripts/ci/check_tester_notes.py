"""Reminds a PR into release/** to say what testers should try. Warns only: it never fails the check.

    python scripts/ci/check_tester_notes.py <base ref, e.g. origin/release/0.6>

docs/what-to-test.md goes out with every test build. Nobody rewrote the notes between 2026-12-08 and 2026-12-12, so
every build in between told testers the same thing.
"""
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))
from whats_new import TESTER_NOTES, read_notes  # noqa: E402

NOTES_FILE = "docs/what-to-test.md"
GAME = ("Assets/", "Packages/", "CloudCode/", "live-ops/")
NOT_GAME = ("/Tests/", "/PlayModeTests/", "/Editor/")
MAX_CHARS = 450     # Play's 500 minus the build line


def warnings(changed, notes):
    out = []
    game = [f for f in changed if f.startswith(GAME) and not any(part in f for part in NOT_GAME)]
    if game and NOTES_FILE not in changed:
        out.append(f"This PR changes the game ({len(game)} files) but not {NOTES_FILE}, so testers get the last "
                   "build's notes again. Rewrite it, unless this is a small fix.")
    if len(notes) > MAX_CHARS:
        out.append(f"{NOTES_FILE} is {len(notes)} characters. Google Play cuts it after about {MAX_CHARS}.")
    return out


def main(argv):
    if len(argv) != 2:
        sys.exit(__doc__)
    diff = subprocess.run(["git", "diff", "--name-only", f"{argv[1]}...HEAD"], cwd=ROOT, capture_output=True, text=True)
    if diff.returncode != 0:
        print(f"::warning::Tester notes reminder skipped: {diff.stderr.strip()}")
        return
    found = warnings(diff.stdout.splitlines(), read_notes(TESTER_NOTES))
    for text in found:
        print(f"::warning file={NOTES_FILE}::{text}")
    if not found:
        print("Tester notes are fine.")


if __name__ == "__main__":
    main(sys.argv)
