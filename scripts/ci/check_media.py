#!/usr/bin/env python3
"""Fails when the repo tracks media outside the game (owner rule, 2026-12-06).

Only what the game ships lives in the repo, under Assets/ (and Packages/). Concept renders, store and social
images, video, audio, Blender files and mockups made anywhere else stay on the machine that made them: they are
proprietary work in progress and repo weight. .gitignore keeps them out of `git add`; this check catches a forced
add or a file that was tracked before the rule.

    python scripts/ci/check_media.py          # exit 1 and list offenders
"""
import subprocess
import sys
from pathlib import PurePosixPath

MEDIA = {
    ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".tga", ".tif", ".tiff", ".exr", ".hdr", ".psd", ".svg",
    ".mp4", ".mov", ".webm", ".mkv", ".avi", ".wav", ".mp3", ".ogg", ".flac", ".m4a", ".aac", ".mid", ".midi",
    ".blend", ".fbx", ".glb", ".gltf", ".obj", ".pdf", ".xlsx", ".zip",
}
GAME = ("Assets/", "Packages/")


def offenders(paths):
    return [p for p in paths if PurePosixPath(p).suffix.lower() in MEDIA and not p.startswith(GAME)]


def main():
    files = subprocess.run(["git", "ls-files"], capture_output=True, text=True, check=True).stdout.splitlines()
    bad = offenders(files)
    if bad:
        print("Media outside Assets/ must stay local (see .gitignore, 'Media and content stay local'):")
        for p in bad:
            print(f"  {p}")
        print("Untrack with: git rm --cached <file>  (the file stays on disk)")
        return 1
    print(f"OK: no media outside Assets/ ({len(files)} tracked files)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
