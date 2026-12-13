"""Uploads the store graphics in docs/store/ to the Google Play listing (en-US) through the Play Developer API.

docs/store/ is local only (media outside Assets/ is not in the repo): locally it holds what feature_graphic.py made;
the workflow fills it from the studio press kit first.

    GOOGLE_PLAY_JSON_KEY='<service account json>' python scripts/store/play_listing_images.py [--dry-run]

Replaces the hi-res icon (docs/store/icon-512.png) and the feature graphic (docs/store/feature-graphic.png) in one
edit. --dry-run uploads into an edit, validates it and throws it away, so nothing reaches the listing.
Run by .github/workflows/play-store-listing.yml. The service account needs the Play Console permission
"Manage store presence" as well as the release permissions it already has.

The App Store icon needs no upload: Xcode takes it from the build (Unity's 1024 App Store icon slot).
"""
import argparse
import json
import os
import struct
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
PACKAGE = "com.clemtek.mobileidlebuilder"
LANGUAGE = "en-US"
# (Play image type, file, required size, alpha allowed)
IMAGES = [
    ("icon", ROOT / "docs/store/icon-512.png", (512, 512), True),
    ("featureGraphic", ROOT / "docs/store/feature-graphic.png", (1024, 500), False),
]
MAX_BYTES = 1024 * 1024


def png_info(path):
    """(width, height, has_alpha) from the PNG header, no Pillow needed on the runner."""
    with open(path, "rb") as f:
        head = f.read(26)
    if head[:8] != b"\x89PNG\r\n\x1a\n":
        raise ValueError(f"{path} is not a PNG")
    w, h = struct.unpack(">II", head[16:24])
    colour_type = head[25]
    return w, h, colour_type in (4, 6)


def check():
    problems = []
    for kind, path, size, alpha_ok in IMAGES:
        if not path.exists():
            problems.append(f"{kind}: {path} is missing")
            continue
        w, h, alpha = png_info(path)
        if (w, h) != size:
            problems.append(f"{kind}: {w}x{h}, Play needs {size[0]}x{size[1]}")
        if alpha and not alpha_ok:
            problems.append(f"{kind}: has an alpha channel, Play rejects it")
        if path.stat().st_size > MAX_BYTES:
            problems.append(f"{kind}: {path.stat().st_size} bytes, over Play's 1 MB")
    return problems


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true", help="validate the edit, then discard it")
    args = ap.parse_args()

    problems = check()
    if problems:
        print("\n".join(problems))
        return 1

    from google.oauth2 import service_account
    from googleapiclient.discovery import build
    from googleapiclient.http import MediaFileUpload

    key = os.environ.get("GOOGLE_PLAY_JSON_KEY")
    if not key:
        print("GOOGLE_PLAY_JSON_KEY is not set")
        return 1
    creds = service_account.Credentials.from_service_account_info(
        json.loads(key), scopes=["https://www.googleapis.com/auth/androidpublisher"])
    edits = build("androidpublisher", "v3", credentials=creds, cache_discovery=False).edits()

    edit_id = edits.insert(packageName=PACKAGE, body={}).execute()["id"]
    try:
        for kind, path, _, _ in IMAGES:
            edits.images().deleteall(packageName=PACKAGE, editId=edit_id, language=LANGUAGE,
                                     imageType=kind).execute()
            res = edits.images().upload(packageName=PACKAGE, editId=edit_id, language=LANGUAGE, imageType=kind,
                                        media_body=MediaFileUpload(str(path), mimetype="image/png")).execute()
            print(f"uploaded {kind}: {path.relative_to(ROOT)} (sha1 {res['image'].get('sha1', '?')})")
        edits.validate(packageName=PACKAGE, editId=edit_id).execute()
        if args.dry_run:
            edits.delete(packageName=PACKAGE, editId=edit_id).execute()
            print("dry run: edit validated and discarded, the listing is unchanged")
        else:
            edits.commit(packageName=PACKAGE, editId=edit_id).execute()
            print("committed: the new graphics are on the listing (Play may review them first)")
    except Exception:
        try:
            edits.delete(packageName=PACKAGE, editId=edit_id).execute()
        except Exception:
            pass
        raise
    return 0


if __name__ == "__main__":
    sys.exit(main())
