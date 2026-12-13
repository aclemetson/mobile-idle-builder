"""Hands a freshly uploaded TestFlight build to its tester groups, with What to Test notes (#647).

release-ios.yml runs this on ubuntu after the macOS job uploads the .ipa, so the 10-30 min of App Store
processing is waited out on a cheap runner, not the 10x macOS one.

    python scripts/ios/testflight_distribute.py <version> <build> <notes.txt>

Steps (App Store Connect API, key from APP_STORE_CONNECT_KEY_ID / _ISSUER_ID / _API_KEY_P8, base64 .p8):
  1. find the build (CFBundleShortVersionString <version>, CFBundleVersion <build>) and wait until it is VALID;
  2. set its en-US "What to Test" text from <notes.txt>;
  3. add it to every group named in TESTFLIGHT_GROUPS (comma separated). A group with "access to all builds"
     already has it and is skipped;
  4. if any of those groups is external, submit the build for Beta App Review. Apple reviews the first build
     of each version (about a day); later builds of an approved version usually go out at once.

Needs PyJWT with crypto (pip install "PyJWT[crypto]"). Exit code 1 on any failure, with the API's message.
"""
import base64
import json
import os
import sys
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

API = "https://api.appstoreconnect.apple.com/v1"
BUNDLE_ID = os.environ.get("IOS_BUNDLE_ID", "com.clemtek.mobileidlebuilder")
LOCALE = "en-US"
WHAT_TO_TEST_MAX = 4000
WAIT_SECONDS = int(os.environ.get("TESTFLIGHT_WAIT_SECONDS", "3600"))
POLL_SECONDS = 60


class ApiError(Exception):
    def __init__(self, status, body):
        super().__init__(f"HTTP {status}: {body}")
        self.status = status
        self.body = body


def parse_groups(raw: str) -> list:
    """'Internal, Beta ,,' -> ['Internal', 'Beta'] (order kept, duplicates dropped)."""
    out = []
    for name in (raw or "").split(","):
        name = name.strip()
        if name and name not in out:
            out.append(name)
    return out


def plan_groups(wanted: list, found: list):
    """Splits the App Store Connect groups into (add, skip_all_builds, missing_names, any_external).
    found: [{"id", "attributes": {"name", "isInternalGroup", "hasAccessToAllBuilds"}}]."""
    by_name = {g["attributes"]["name"]: g for g in found}
    add, skip, missing, external = [], [], [], False
    for name in wanted:
        g = by_name.get(name)
        if g is None:
            missing.append(name)
            continue
        a = g["attributes"]
        if not a.get("isInternalGroup"):
            external = True
        if a.get("isInternalGroup") and a.get("hasAccessToAllBuilds"):
            skip.append(name)
        else:
            add.append(g)
    return add, skip, missing, external


def token() -> str:
    import jwt  # PyJWT; imported here so the pure helpers above test without it
    key = base64.b64decode(os.environ["APP_STORE_CONNECT_API_KEY_P8"]).decode()
    now = int(time.time())
    return jwt.encode({"iss": os.environ["APP_STORE_CONNECT_ISSUER_ID"], "iat": now, "exp": now + 900,
                       "aud": "appstoreconnect-v1"}, key, algorithm="ES256",
                      headers={"kid": os.environ["APP_STORE_CONNECT_KEY_ID"], "typ": "JWT"})


def call(method, path, body=None, query=None):
    url = API + path + ("?" + urllib.parse.urlencode(query) if query else "")
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(url, data=data, method=method,
                                 headers={"Authorization": f"Bearer {token()}", "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            raw = r.read()
            return json.loads(raw) if raw else {}
    except urllib.error.HTTPError as e:
        raise ApiError(e.code, e.read().decode(errors="replace")) from None


def find_build(app_id, version, build):
    q = {"filter[app]": app_id, "filter[version]": build, "filter[preReleaseVersion.version]": version, "limit": 1}
    deadline = time.time() + WAIT_SECONDS
    while True:
        data = call("GET", "/builds", query=q)["data"]
        state = data[0]["attributes"].get("processingState") if data else "NOT_FOUND"
        print(f"[testflight] build {version} ({build}): {state}")
        if state == "VALID":
            return data[0]["id"]
        if state in ("FAILED", "INVALID"):
            sys.exit(f"[testflight] App Store processing marked the build {state}")
        if time.time() > deadline:
            sys.exit(f"[testflight] build still {state} after {WAIT_SECONDS} s")
        time.sleep(POLL_SECONDS)


# App Store Connect refuses some symbols in What to Test ("Text for whatsNew contains invalid characters:'[✦]'",
# HTTP 409, 2026-12-11). The game's currency glyphs are spelled out; any other symbol (Unicode "So", e.g. dingbats and
# emoji) is dropped, so a note written for Play or Discord never blocks the TestFlight groups step.
GLYPH_WORDS = {"✦": "prestige currency", "◆": "crystals"}


def app_store_text(text):
    for glyph, word in GLYPH_WORDS.items():
        text = text.replace(glyph, word)
    return "".join(c for c in text if unicodedata.category(c) != "So")


def set_what_to_test(build_id, text):
    text = app_store_text(text)
    locs = call("GET", f"/builds/{build_id}/betaBuildLocalizations")["data"]
    mine = next((l for l in locs if l["attributes"].get("locale") == LOCALE), None)
    if mine:
        call("PATCH", f"/betaBuildLocalizations/{mine['id']}",
             {"data": {"type": "betaBuildLocalizations", "id": mine["id"], "attributes": {"whatsNew": text}}})
    else:
        call("POST", "/betaBuildLocalizations",
             {"data": {"type": "betaBuildLocalizations", "attributes": {"locale": LOCALE, "whatsNew": text},
                       "relationships": {"build": {"data": {"type": "builds", "id": build_id}}}}})
    print(f"[testflight] What to Test set ({len(text)} chars)")


def main(argv):
    if len(argv) != 4:
        sys.exit(__doc__)
    version, build, notes_path = argv[1], argv[2], Path(argv[3])
    text = notes_path.read_text(encoding="utf-8").strip()[:WHAT_TO_TEST_MAX]
    wanted = parse_groups(os.environ.get("TESTFLIGHT_GROUPS", ""))

    apps = call("GET", "/apps", query={"filter[bundleId]": BUNDLE_ID})["data"]
    if not apps:
        sys.exit(f"[testflight] no App Store Connect app with bundle id {BUNDLE_ID}")
    app_id = apps[0]["id"]

    build_id = find_build(app_id, version, build)
    set_what_to_test(build_id, text)

    if not wanted:
        print("[testflight] TESTFLIGHT_GROUPS is not set: the build is up with notes but in no group")
        return
    found = call("GET", "/betaGroups", query={"filter[app]": app_id, "limit": 200})["data"]
    add, skip, missing, external = plan_groups(wanted, found)
    if missing:
        have = ", ".join(sorted(g["attributes"]["name"] for g in found)) or "none"
        sys.exit(f"[testflight] no TestFlight group named {', '.join(missing)} (the app has: {have})")
    for name in skip:
        print(f"[testflight] {name}: has access to all builds, nothing to add")
    if add:
        call("POST", f"/builds/{build_id}/relationships/betaGroups",
             {"data": [{"type": "betaGroups", "id": g["id"]} for g in add]})
        print(f"[testflight] added to {', '.join(g['attributes']['name'] for g in add)}")

    if external:
        try:
            call("POST", "/betaAppReviewSubmissions",
                 {"data": {"type": "betaAppReviewSubmissions",
                           "relationships": {"build": {"data": {"type": "builds", "id": build_id}}}}})
            print("[testflight] submitted for Beta App Review; external testers get it once Apple approves")
        except ApiError as e:
            # 409/422: already submitted, or this version is already approved. Neither stops the release.
            if e.status in (409, 422):
                print(f"[testflight] Beta App Review not submitted: {e.body}")
            else:
                raise


if __name__ == "__main__":
    try:
        main(sys.argv)
    except ApiError as e:
        sys.exit(f"[testflight] App Store Connect API error {e}")
