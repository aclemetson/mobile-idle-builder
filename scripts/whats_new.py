"""Builds the what's-new Remote Config payload (#502) from docs/whats-new.md.

The release workflow runs this after the Android build and passes the JSON to
scripts/set-remote-config.ps1 -JsonFile, which writes whatsnew.notes and whatsnew.version in one PUT.
The game shows the notes once on a build at least that version (Assets/Scripts/RemoteConfig/WhatsNew.cs).

    python scripts/whats_new.py <version> <out.json>     # prints "skip" and writes nothing if there are no notes
    python scripts/whats_new.py --tester <version> <build> <sha> <limit> <out.txt>
    python scripts/whats_new.py --store  <version> <build> <sha> <limit> <out.txt>

The --tester form writes the notes for a test build (#647): docs/what-to-test.md (the player notes when it is blank)
plus a "Build <version> (<build>), commit <sha>" line, cut to fit <limit> characters (Play release notes 500,
TestFlight What to Test 4000). It always writes a file, so a build with no notes still names its commit.
The --store form does the same with the player notes, for production: players never see the tester text.

docs/whats-new.md holds the player-facing notes for the next release. HTML comments are for maintainers and
are stripped; everything else is shown as written (plain text, one point per line).
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
NOTES = ROOT / "docs" / "whats-new.md"
TESTER_NOTES = ROOT / "docs" / "what-to-test.md"
MAX_CHARS = 1200   # the card scrolls, but keep it a quick read


def notes_text(md: str) -> str:
    text = re.sub(r"<!--.*?-->", "", md, flags=re.S)
    lines = [ln.rstrip() for ln in text.replace("\r\n", "\n").split("\n")]
    # collapse runs of blank lines left by stripped comments
    out, blank = [], False
    for ln in lines:
        if not ln.strip():
            if out and not blank:
                out.append("")
            blank = True
            continue
        out.append(ln)
        blank = False
    return "\n".join(out).strip()


def read_notes(path: Path) -> str:
    return notes_text(path.read_text(encoding="utf-8")) if path.exists() else ""


def notes_for(testers: bool) -> str:
    """Testers get what-to-test.md, or the player notes when it is blank. Players only ever get whats-new.md."""
    return (read_notes(TESTER_NOTES) if testers else "") or read_notes(NOTES)


def tester_notes(notes: str, version: str, build: str, sha: str, limit: int) -> str:
    footer = f"Build {version} ({build}), commit {sha[:7]}."
    if not notes:
        return footer
    room = limit - len(footer) - 2          # the blank line between notes and footer
    if room < 1:
        return footer[:limit]
    if len(notes) > room:
        cut = notes[: max(room - 3, 0)]
        cut = cut[: cut.rfind("\n")] if "\n" in cut else cut    # end on a whole line when there is one
        notes = cut.rstrip() + "..."
    return f"{notes}\n\n{footer}"


def main_tester(argv):
    if len(argv) != 7:
        sys.exit(__doc__)
    version, build, sha, limit, out = argv[2].strip(), argv[3].strip(), argv[4].strip(), int(argv[5]), Path(argv[6])
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        sys.exit(f"bad version {version!r}")
    text = notes_for(testers=argv[1] == "--tester")
    out.parent.mkdir(parents=True, exist_ok=True)
    body = tester_notes(text, version, build, sha, limit)
    out.write_text(body, encoding="utf-8")
    print(f"wrote {out} ({len(body)} chars)")


def main(argv):
    if len(argv) > 1 and argv[1] in ("--tester", "--store"):
        main_tester(argv)
        return
    if len(argv) != 3:
        sys.exit(__doc__)
    version, out = argv[1].strip(), Path(argv[2])
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        sys.exit(f"bad version {version!r}")
    text = notes_for(testers=False)
    if not text:
        print("skip")
        return
    if len(text) > MAX_CHARS:
        sys.exit(f"docs/whats-new.md is {len(text)} characters; keep it under {MAX_CHARS}")
    out.write_text(json.dumps({"whatsnew.notes": text, "whatsnew.version": version}, ensure_ascii=False),
                   encoding="utf-8")
    print(f"wrote {out} ({len(text)} chars) for {version}")


if __name__ == "__main__":
    main(sys.argv)
