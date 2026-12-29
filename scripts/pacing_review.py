#!/usr/bin/env python3
"""Applies the numbers approved on the admin site's Pacing review page (#768) as a data pack.

The site works out the weekly review from our own telemetry store and, on approval, starts the Apply Pacing Review
workflow (.github/workflows/apply-pacing-review.yml), which runs this on a new branch cut from the PR's target:

    python scripts/pacing_review.py apply --base-tag build/android/0.8.69 --changes '<json>' \\
        [--title T --message M | --no-announce] [--summary out.md]

--changes is a JSON list of pack changes ({"s": "research", "id": "fusion_i", "p": "cost_base_currency", "v": 30000}),
the same shape as a pack's (live-ops/pack_fields.json says which numbers may change). It:

1. Checks every change against the build players run (the tag's game_data.json), with gamedata_pack's rules.
2. Keeps what the newest earlier pack for that build already changed (a pack is complete against its base, never
   against an older pack), with the new numbers on top.
3. Builds live-ops/packs/gamedata-pack-<base>-<n>.json, n = one above every pack on the branch.
4. Writes the same new numbers into this branch's Assets/Data/game_data.json, in place (gamedata_edit), so the next
   store build ships them. A number this branch already changed since the tag is reported, not overwritten blindly.
5. Raises version in live-ops/gamedata.json and sets the update card (left as it is with --no-announce).

Then the workflow commits, opens a draft PR and runs Publish Game Data to qa. Nothing reaches production here.
"""
import argparse
import json
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gamedata_pack as gp  # noqa: E402
from gamedata_edit import GameData, _scan_close  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
GAMEDATA_DOC = ROOT / "live-ops" / "gamedata.json"
MAX_TITLE = 60
MAX_MESSAGE = 600


def parse_changes(text: str) -> list:
    """The --changes list, refused if it isn't a list of {s, id?, p, v} with no duplicates."""
    try:
        changes = json.loads(text)
    except ValueError as e:
        raise SystemExit(f"error: --changes is not JSON ({e})")
    if not isinstance(changes, list) or not changes:
        raise SystemExit("error: --changes must be a non-empty JSON list")
    seen = set()
    for n, c in enumerate(changes):
        if not isinstance(c, dict) or not {"s", "p", "v"} <= set(c) or set(c) - {"s", "id", "p", "v"}:
            raise SystemExit(f"error: change {n} must be an object with s, id, p and v")
        key = (c["s"], c.get("id", ""), c["p"])
        if key in seen:
            raise SystemExit(f"error: change {n} changes {'.'.join(key)} twice")
        seen.add(key)
    return changes


def key_of(c: dict) -> tuple:
    return (c["s"], c.get("id", ""), c["p"])


def read_packs(folder: Path) -> list:
    packs = []
    for path in sorted(folder.glob("gamedata-pack-*.json")):
        try:
            packs.append(json.loads(path.read_text(encoding="utf-8")))
        except ValueError:
            raise SystemExit(f"error: {path.name} is not JSON")
    return packs


def next_version(packs: list) -> int:
    return max([p.get("version", 0) for p in packs if isinstance(p.get("version"), int)] + [0]) + 1


def merge_with_earlier(packs: list, base_hash: str, changes: list) -> tuple:
    """(all changes for the new pack, the earlier pack's version or None): the newest pack for this base, with the new
    changes replacing its numbers at the same paths."""
    earlier = [p for p in packs if p.get("base") == base_hash]
    if not earlier:
        return list(changes), None
    newest = max(earlier, key=lambda p: p.get("version", 0))
    merged = {key_of(c): c for c in newest.get("changes", [])}
    for c in changes:
        merged[key_of(c)] = c
    return list(merged.values()), newest.get("version")


def check(changes: list, base: dict, base_hash: str, spec: dict) -> list:
    """gamedata_pack's own checks (allowed field, in the base data, range, no 0 <-> non-zero), on a pack of `changes`."""
    pack = {"format": gp.FORMAT, "version": 1, "base": base_hash, "changes": changes}
    return gp.validate_pack(pack, base, base_hash, spec)


def write_branch_numbers(gd: GameData, branch: dict, base: dict, changes: list, spec: dict) -> list:
    """Writes each change into this branch's game_data.json text. Returns notes for the PR: numbers the branch had
    already changed since the base, and changes whose entry is gone on this branch (left out)."""
    notes = []
    sections = spec["sections"]
    for c in changes:
        sec = sections[c["s"]]
        single = bool(sec.get("single"))
        ident = "" if single else c["id"]
        label = f"{c['s']}.{ident + '.' if ident else ''}{c['p']}"
        entry = gp.entries(branch, c["s"], sec).get(ident)
        spot = gp._resolve(entry, c["p"], spec["list_keys"]) if entry is not None else None
        if spot is None:
            notes.append(f"`{label}` is not on this branch any more: only the pack changes it.")
            continue
        now = spot[0][spot[1]]
        base_spot = gp._resolve(gp.entries(base, c["s"], sec).get(ident), c["p"], spec["list_keys"])
        then = base_spot[0][base_spot[1]] if base_spot else None
        if now != then:
            notes.append(f"`{label}` was already {now} on this branch (the build has {then}); set to {c['v']}.")
        spot[0][spot[1]] = c["v"]
        if single:
            set_single(gd, c["s"], c["p"], c["v"])
        elif "." in c["p"] or "[" in c["p"]:
            gd.put(c["s"], entry)
        else:
            gd.set_line(c["s"], ident, c["p"], c["v"])
    return notes


def set_single(gd: GameData, section: str, key: str, value):
    """A top-level number of a single-object section (game_config), its line kept as it is otherwise."""
    head = f'\n  "{section}": {{'
    start = gd.text.index(head) + len(head) - 1
    end = _scan_close(gd.text, start)
    span = gd.text[start:end + 1]
    tag = f'\n    "{key}": '
    a = span.index(tag) + len(tag)
    b = a
    while span[b] not in ",\n}":
        b += 1
    new = span[:a] + json.dumps(value) + span[b:]
    json.loads(new)
    gd.text = gd.text[:start] + new + gd.text[end + 1:]


def bump_notice(doc: dict, title, message, announce: bool) -> dict:
    doc = dict(doc)
    doc["version"] = int(doc.get("version", 0)) + 1
    if announce:
        t, m = (title or "").strip(), (message or "").strip()
        if not t or not m or len(t) > MAX_TITLE or len(m) > MAX_MESSAGE:
            raise SystemExit(f"error: the update card needs a title (max {MAX_TITLE}) and a message (max {MAX_MESSAGE})")
        doc["notice"] = {"title": t, "message": m}
    return doc


def cmd_apply(argv) -> int:
    ap = argparse.ArgumentParser(prog="pacing_review.py apply")
    ap.add_argument("--base-tag", required=True, help="release tag of the build players run (build/android/0.8.69)")
    ap.add_argument("--changes", required=True, help="JSON list of pack changes")
    ap.add_argument("--title", default="")
    ap.add_argument("--message", default="")
    ap.add_argument("--no-announce", action="store_true")
    ap.add_argument("--review", default="", help="review id from the site, for the summary")
    ap.add_argument("--summary", help="write a Markdown summary for the PR here")
    ap.add_argument("--packs", default=str(gp.PACKS_DIR))
    ap.add_argument("--data", default=str(gp.GAME_DATA))
    ap.add_argument("--gamedata-doc", default=str(GAMEDATA_DOC))
    ap.add_argument("--base-file", help="game_data.json of the build (tests; default: read at --base-tag)")
    args = ap.parse_args(argv)

    spec = gp.load_fields()
    changes = parse_changes(args.changes)
    base_raw = Path(args.base_file).read_bytes() if args.base_file else gp.git_show(args.base_tag)
    base = gp.parse_json(base_raw, args.base_tag)
    base_hash = gp.data_hash(base_raw)

    errors = check(changes, base, base_hash, spec)
    if errors:
        for e in errors:
            print(f"error: {e}")
        print(f"{len(errors)} error(s): nothing written")
        return 1

    packs_dir = Path(args.packs)
    packs = read_packs(packs_dir)
    merged, earlier = merge_with_earlier(packs, base_hash, changes)
    version = next_version(packs)

    # The pack is built from the build's data with every number written in (gamedata_pack build checks it again).
    after = gp.apply_pack(base, {"changes": merged}, spec)
    with tempfile.TemporaryDirectory() as tmp:
        after_file = Path(tmp) / "after.json"
        after_file.write_text(json.dumps(after, ensure_ascii=False), encoding="utf-8")
        build_args = ["--version", str(version), "--data", str(after_file), "--out", str(packs_dir)]
        build_args += ["--base-file", args.base_file] if args.base_file else ["--base", args.base_tag]
        if gp.cmd_build(build_args) != 0:
            return 1
    name = f"gamedata-pack-{base_hash}-{version}.json"

    gd = GameData(args.data)
    branch = json.loads(gd.text)
    notes = write_branch_numbers(gd, branch, base, changes, spec)
    gd.save()

    doc_path = Path(args.gamedata_doc)
    doc = json.loads(doc_path.read_text(encoding="utf-8"))
    doc = bump_notice(doc, args.title, args.message, not args.no_announce)
    doc_path.write_text(json.dumps(doc, indent=2, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")

    lines = [f"Numbers approved on the admin site's Pacing review{f' ({args.review})' if args.review else ''}.", "",
             f"Pack `{name}` for the build at `{args.base_tag}` (data hash `{base_hash}`)"
             + (f", keeping pack {earlier}'s numbers for that build." if earlier else "."), "",
             "| Number | In the build | New |", "|---|---|---|"]
    for c in changes:
        sec = spec["sections"][c["s"]]
        ident = "" if sec.get("single") else c["id"]
        spot = gp._resolve(gp.entries(base, c["s"], sec)[ident], c["p"], spec["list_keys"])
        lines.append(f"| `{c['s']}.{ident + '.' if ident else ''}{c['p']}` | {spot[0][spot[1]]} | {c['v']} |")
    if notes:
        lines += ["", "**Check:**"] + [f"- {n}" for n in notes]
    lines += ["", f"`live-ops/gamedata.json` version {doc['version']}" + ("" if args.no_announce else f", update card \"{doc['notice']['title']}\"") + ".",
              "", "**Before merging:** open the project in Unity and run MobileIdleBuilder > Import Game Data, then commit the",
              "changed assets to this branch (`GameDataPackTests` fails until then). That push also runs the PR checks, which",
              "a PR opened by a workflow doesn't start by itself.",
              "", "Publish Game Data to qa starts with this branch (approve it in GitHub if asked). Production: run it again",
              f"with `environment` production, `pack` `{name}` and `confirm` production, after checking on a QA build."]
    summary = "\n".join(lines) + "\n"
    if args.summary:
        Path(args.summary).write_text(summary, encoding="utf-8")
    print(summary)
    print(f"PACK={name}")
    return 0


def main(argv) -> int:
    if len(argv) < 2 or argv[1] != "apply":
        sys.exit(__doc__)
    return cmd_apply(argv[2:])


if __name__ == "__main__":
    sys.exit(main(sys.argv))
