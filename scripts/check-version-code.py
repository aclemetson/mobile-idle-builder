#!/usr/bin/env python3
"""Guard that the committed AndroidBundleVersionCode is safe to upload.

Google Play requires the version code to be strictly increasing and globally
unique for the lifetime of the app. We keep the version code in source
(ProjectSettings.asset, owned by the local pre-commit hook), so this script is
the gate that rejects a value which:

  * would upload a store code (committed x 10 + variant, see MULTIPLIER) that is not
    above the highest code already on Google Play, or
  * is not greater than the version code currently on the base release branch
    (catches two in-flight PRs that picked the same code before either merged).

It is read-only against Google Play: it opens an edit to list bundles, then
deletes the edit. It never commits anything.

Exit 0 when the proposed code is safe, exit 1 otherwise.

Environment:
  GOOGLE_PLAY_JSON_KEY  Service-account JSON (plaintext). Required.
  PACKAGE_NAME          App id. Default: com.clemtek.mobileidlebuilder
  PROJECT_SETTINGS      Path to ProjectSettings.asset.
                        Default: ProjectSettings/ProjectSettings.asset
  BASE_REF              Optional. Base branch (e.g. release/0.3) to compare the
                        tip version code against. Best-effort: skipped if the
                        ref is not fetched locally.
"""

import json
import os
import re
import subprocess
import sys

# Builds upload committed * MULTIPLIER + variant (dev 0, QA 1, production 2) as the store code, so the dev
# and production builds of one commit never collide (#416). Keep in step with
# Assets/Scripts/Editor/StoreVersion.cs.
MULTIPLIER = 10

VERSION_CODE_RE = re.compile(r"^\s*AndroidBundleVersionCode:\s*(\d+)\s*$", re.MULTILINE)
SCOPE = "https://www.googleapis.com/auth/androidpublisher"


def fail(msg):
    print(f"::error::{msg}")
    sys.exit(1)


def parse_version_code(text, source):
    match = VERSION_CODE_RE.search(text)
    if not match:
        fail(f"Could not find AndroidBundleVersionCode in {source}")
    return int(match.group(1))


def read_proposed_code(settings_path):
    try:
        with open(settings_path, "r", encoding="utf-8") as fh:
            text = fh.read()
    except OSError as exc:
        fail(f"Could not read {settings_path}: {exc}")
    return parse_version_code(text, settings_path)


def read_base_branch_code(base_ref, settings_path):
    """Return the version code on the tip of base_ref, or None if unavailable."""
    if not base_ref:
        return None
    for ref in (f"origin/{base_ref}", base_ref):
        try:
            text = subprocess.check_output(
                ["git", "show", f"{ref}:{settings_path}"],
                stderr=subprocess.DEVNULL,
                text=True,
            )
        except subprocess.CalledProcessError:
            continue
        return parse_version_code(text, f"{ref}:{settings_path}")
    print(
        f"::warning::Base ref '{base_ref}' not available locally; "
        "skipping base-branch comparison (Google Play check still applies)."
    )
    return None


def lowest_store_code(committed):
    """The smallest code a build of this commit uploads (the Development variant)."""
    return committed * MULTIPLIER


def check(committed, play_max, base_code):
    """Return an error message, or None when every store build of `committed` is safe to upload.

    Play holds store codes (committed * 10 + variant); the base branch holds a committed code.
    """
    if base_code is not None and committed <= base_code:
        return f"AndroidBundleVersionCode {committed} is not greater than the base branch's {base_code}."
    if lowest_store_code(committed) <= play_max:
        return (
            f"Store code {lowest_store_code(committed)} (AndroidBundleVersionCode {committed} x {MULTIPLIER}) "
            f"is not greater than {play_max}, the highest code on Google Play."
        )
    return None


def google_play_max_code(package_name):
    try:
        from google.oauth2 import service_account
        from googleapiclient.discovery import build
        from googleapiclient.errors import HttpError
    except ImportError:
        fail(
            "Missing deps. Install with: "
            "pip install google-api-python-client google-auth"
        )

    raw = os.environ.get("GOOGLE_PLAY_JSON_KEY")
    if not raw:
        fail("GOOGLE_PLAY_JSON_KEY is not set")

    try:
        info = json.loads(raw)
    except json.JSONDecodeError as exc:
        fail(f"GOOGLE_PLAY_JSON_KEY is not valid JSON: {exc}")

    creds = service_account.Credentials.from_service_account_info(info, scopes=[SCOPE])
    service = build("androidpublisher", "v3", credentials=creds, cache_discovery=False)
    edits = service.edits()

    edit_id = None
    try:
        edit_id = edits.insert(packageName=package_name, body={}).execute()["id"]
        bundles = edits.bundles().list(
            packageName=package_name, editId=edit_id
        ).execute().get("bundles", [])
    except HttpError as exc:
        fail(f"Google Play API error: {exc}")
    finally:
        if edit_id:
            try:
                edits.delete(packageName=package_name, editId=edit_id).execute()
            except Exception:  # cleanup only; never mask the real result
                pass

    codes = [b["versionCode"] for b in bundles]
    return max(codes) if codes else 0


def main():
    package_name = os.environ.get("PACKAGE_NAME", "com.clemtek.mobileidlebuilder")
    settings_path = os.environ.get(
        "PROJECT_SETTINGS", "ProjectSettings/ProjectSettings.asset"
    )
    base_ref = os.environ.get("BASE_REF", "").strip()

    proposed = read_proposed_code(settings_path)
    play_max = google_play_max_code(package_name)
    base_code = read_base_branch_code(base_ref, settings_path)

    lowest_store = lowest_store_code(proposed)
    print(f"Committed version code    : {proposed} (store codes {lowest_store}..{lowest_store + MULTIPLIER - 1})")
    print(f"Max on Google Play        : {play_max}")
    print(f"Base branch ({base_ref or 'n/a'}) tip : {base_code if base_code is not None else 'n/a'}")

    problem = check(proposed, play_max, base_code)
    if problem:
        fail(problem + " Bump AndroidBundleVersionCode in ProjectSettings/ProjectSettings.asset.")

    print(f"OK: committed code {proposed} (store code {lowest_store}+) is safe to upload.")


if __name__ == "__main__":
    main()
