#!/usr/bin/env python3
"""Helpers for the media history purge (#777, docs/runbooks/media-history-purge.md).

Uses the same rule as scripts/ci/check_media.py (media extensions outside Assets/ and Packages/), plus every
path under .claude/ (personal files and a settings.local.json committed before .claude/ was ignored).

    python -I scripts/maintenance/media_history.py find <git-dir> <paths-out>
        List every such path in the full history (all refs) into <paths-out>, for
        `git filter-repo --invert-paths --paths-from-file <paths-out>`, and print sizes by folder.
        Run it again after the rewrite: it must report 0 paths.

    python -I scripts/maintenance/media_history.py compare <old-repo-dir> <new-git-dir>
        For every branch on origin (seen from <old-repo-dir>, a normal clone with fresh fetch), compare the tip's
        tree with the same branch in the rewritten mirror. A changed branch lists the files the rewrite dropped:
        expected only for branches that still track media; anything else means stop.
"""
import subprocess
import sys
from collections import defaultdict
from pathlib import Path, PurePosixPath

sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "ci"))
from check_media import GAME, MEDIA  # noqa: E402  (one rule for CI and the purge)


def git(*args, stdin=None):
    return subprocess.run(["git", *args], input=stdin, capture_output=True, text=True, check=True,
                          encoding="utf-8").stdout


def is_bad(path):
    if path.startswith(".claude/"):
        return True
    return PurePosixPath(path).suffix.lower() in MEDIA and not path.startswith(GAME)


def find(git_dir, out):
    hits = {}
    for line in git("--git-dir", git_dir, "rev-list", "--objects", "--all").splitlines():
        sha, _, path = line.partition(" ")
        if path and is_bad(path):
            hits.setdefault(sha, path)
    sizes = {}
    if hits:
        check = git("--git-dir", git_dir, "cat-file", "--batch-check=%(objectname) %(objecttype) %(objectsize)",
                    stdin="\n".join(hits))
        for row in check.splitlines():
            sha, typ, size = row.split()
            if typ == "blob":
                sizes[sha] = int(size)
    paths = sorted({hits[s] for s in sizes})
    by_dir = defaultdict(lambda: [0, 0])
    for sha, size in sizes.items():
        parts = hits[sha].split("/")
        key = "/".join(parts[:2]) if len(parts) > 2 else parts[0]
        by_dir[key][0] += 1
        by_dir[key][1] += size
    Path(out).write_text("".join(p + "\n" for p in paths), encoding="utf-8", newline="\n")
    print(f"{len(paths)} paths, {len(sizes)} blobs, {sum(sizes.values()) / 1e6:.1f} MB")
    for key, (n, size) in sorted(by_dir.items(), key=lambda kv: -kv[1][1]):
        print(f"  {size / 1e6:7.2f} MB  {n:5d} blobs  {key}")
    return 0


def compare(old_repo, new_dir):
    same = changed = missing = skipped = 0
    for line in git("-C", old_repo, "ls-remote", "origin", "refs/heads/*").splitlines():
        sha, ref = line.split("\t")
        try:
            new_tree = git("--git-dir", new_dir, "rev-parse", ref + "^{tree}").strip()
        except subprocess.CalledProcessError:
            print(f"MISSING in rewrite: {ref}")
            missing += 1
            continue
        try:
            old_tree = git("-C", old_repo, "rev-parse", sha + "^{tree}").strip()
        except subprocess.CalledProcessError:
            print(f"SKIPPED (fetch first): {ref} {sha[:8]}")
            skipped += 1
            continue
        if old_tree == new_tree:
            same += 1
            continue
        changed += 1
        old_files = set(git("-C", old_repo, "ls-tree", "-r", "--name-only", sha).splitlines())
        new_files = set(git("--git-dir", new_dir, "ls-tree", "-r", "--name-only", ref).splitlines())
        dropped = sorted(old_files - new_files)
        flag = "" if all(is_bad(p) for p in dropped) else "  <-- NON-MEDIA FILES DROPPED: branch moved since the mirror clone?"
        print(f"CHANGED {ref}: dropped {dropped}{flag}")
    print(f"branches: {same} identical, {changed} changed, {missing} missing, {skipped} skipped")
    return 1 if missing or skipped else 0


def main(argv):
    if len(argv) == 4 and argv[1] == "find":
        return find(argv[2], argv[3])
    if len(argv) == 4 and argv[1] == "compare":
        return compare(argv[2], argv[3])
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
