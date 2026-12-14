#!/usr/bin/env python3
"""Checks that each UGS service account can do its CI job, and nothing more.

Run by .github/workflows/ugs-key-check.yml after a key is created or rotated (docs/runbooks/secrets.md).
Prints only HTTP status codes, never response bodies (the symbols endpoint returns an upload token).

Accounts (env vars, empty = skipped):
  ci-project      UGS_PROJECT_SERVICE_KEY_ID / UGS_PROJECT_SERVICE_KEY_SECRET   Remote Config Admin (project)
  ci-development  UGS_DEV_SERVICE_KEY_ID / UGS_DEV_SERVICE_KEY_SECRET           Cloud Code Editor (development env)
  ci-symbols      UGS_SYMBOLS_SERVICE_KEY_ID / UGS_SYMBOLS_SERVICE_KEY_SECRET   Observability Symbols Uploader (project)
  ci-qa           UGS_QA_SERVICE_KEY_ID / UGS_QA_SERVICE_KEY_SECRET             Cloud Code Editor (qa env)
  ci-ccd          UGS_CCD_SERVICE_KEY_ID / UGS_CCD_SERVICE_KEY_SECRET           CCD API Public Editor (organization)
Also: UGS_PROJECT_ID, UGS_ENV_ID_DEVELOPMENT, UGS_ENV_ID_PRODUCTION (production checks skip without it),
UGS_ENV_ID_QA (the ci-qa checks skip without it).

--write also PUTs the development Remote Config settings back unchanged, to prove the write permission.
"""
import base64
import json
import os
import sys
import urllib.error
import urllib.request

API = "https://services.api.unity.com"
DIAG = "https://services.unity.com/api/cloud-diagnostics/crash-service/v1/projects"

ALLOWED = "allowed"
DENIED = "denied"


def env(name):
    return os.environ.get(name, "").strip()


def auth(prefix):
    key_id, secret = env(f"UGS_{prefix}_SERVICE_KEY_ID"), env(f"UGS_{prefix}_SERVICE_KEY_SECRET")
    if not key_id or not secret:
        return None
    return "Basic " + base64.b64encode(f"{key_id}:{secret}".encode()).decode()


def call(method, url, header, body=None):
    """Returns (status, parsed JSON or None). Never prints the body."""
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(url, data=data, method=method, headers={"Authorization": header})
    if data is not None:
        req.add_header("Content-Type", "application/json")
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            raw = r.read()
            try:
                return r.status, json.loads(raw) if raw else None
            except ValueError:
                return r.status, None
    except urllib.error.HTTPError as e:
        return e.code, None
    except urllib.error.URLError as e:
        return f"network error ({e.reason})", None


def outcome(status):
    if isinstance(status, int) and 200 <= status < 300:
        return ALLOWED
    if status in (401, 403):
        return DENIED
    return None  # 404, 5xx, network: inconclusive, reported as a failure


results = []


def check(label, method, url, header, expect, body=None):
    status, data = call(method, url, header, body)
    got = outcome(status)
    ok = got == expect
    results.append(ok)
    mark = "PASS" if ok else "FAIL"
    print(f"[{mark}] {label}: HTTP {status} (expected {expect})")
    return data


def main():
    write = "--write" in sys.argv
    project = env("UGS_PROJECT_ID")
    dev, prod, qa = env("UGS_ENV_ID_DEVELOPMENT"), env("UGS_ENV_ID_PRODUCTION"), env("UGS_ENV_ID_QA")
    if not project or not dev:
        print("::error::UGS_PROJECT_ID and UGS_ENV_ID_DEVELOPMENT are required.")
        return 1
    if not prod:
        print("::warning::UGS_ENV_ID_PRODUCTION not available to this job: production checks skipped.")

    rc = lambda e: f"{API}/remote-config/v1/projects/{project}/environments/{e}/configs"
    cc = lambda e: f"{API}/cloud-code/v1/projects/{project}/environments/{e}/modules"
    ccd = lambda e: f"{API}/ccd/management/v1/projects/{project}/environments/{e}/buckets"
    symbols = f"{DIAG}/{project}/symbols/token"

    keys = {"PROJECT": auth("PROJECT"), "DEV": auth("DEV"), "SYMBOLS": auth("SYMBOLS"), "QA": auth("QA"),
            "CCD": auth("CCD")}
    for name, header in keys.items():
        if header is None:
            print(f"::warning::UGS_{name}_SERVICE_KEY_ID / _SECRET not set: its checks are skipped.")

    # Each UGS_ENV_ID_* secret must name the environment it claims to. The project-scoped key reads every
    # environment, so a swapped id passes its checks and only shows up as an env-scoped key's 403.
    # Prints environment names only, never ids.
    # Not every role may list environments (Remote Config Admin can't), so try each key until one can.
    print("\n== environment ids")
    names, statuses = None, []
    for key in ("QA", "DEV", "CCD", "PROJECT", "SYMBOLS"):
        if not keys[key]:
            continue
        status, data = call("GET", f"{API}/unity/v1/projects/{project}/environments", keys[key])
        statuses.append(f"{key} {status}")
        if status == 200:
            names = {e.get("id"): e.get("name") for e in (data or {}).get("results", [])}
            break
    if names is None:
        print(f"::warning::No key could list environments ({', '.join(statuses)}): environment ids not checked.")
    else:
        for secret, want, value in (("UGS_ENV_ID_DEVELOPMENT", "development", dev),
                                    ("UGS_ENV_ID_PRODUCTION", "production", prod),
                                    ("UGS_ENV_ID_QA", "qa", qa)):
            if not value:
                continue
            got = names.get(value)
            ok = got == want
            results.append(ok)
            print(f"[{'PASS' if ok else 'FAIL'}] {secret} is environment '{got or 'not in this project'}' "
                  f"(expected '{want}')")

    if keys["PROJECT"]:
        h = keys["PROJECT"]
        print("\n== ci-project (Remote Config Admin, project)")
        configs = check("read development Remote Config", "GET", rc(dev), h, ALLOWED)
        if prod:
            check("read production Remote Config", "GET", rc(prod), h, ALLOWED)
        if qa:
            # Release QA publishes the qa update prompt with this key; also proves UGS_ENV_ID_QA is a real id.
            check("read qa Remote Config", "GET", rc(qa), h, ALLOWED)
        check("Cloud Code in development (should not have it)", "GET", cc(dev), h, DENIED)
        if write:
            settings = [c for c in (configs or {}).get("configs", []) if c.get("type") == "settings"]
            if len(settings) != 1:
                results.append(False)
                print(f"[FAIL] write development Remote Config: expected 1 settings config, found {len(settings)}")
            else:
                c = settings[0]
                check("write development Remote Config (unchanged values)", "PUT",
                      f"{API}/remote-config/v1/projects/{project}/configs/{c['id']}", h, ALLOWED,
                      body={"type": "settings", "value": c.get("value", [])})

    if keys["DEV"]:
        h = keys["DEV"]
        print("\n== ci-development (Cloud Code Editor, development environment)")
        check("list Cloud Code modules in development", "GET", cc(dev), h, ALLOWED)
        if prod:
            check("list Cloud Code modules in production (must be denied)", "GET", cc(prod), h, DENIED)
            check("read production Remote Config (must be denied)", "GET", rc(prod), h, DENIED)
        check("read development Remote Config (should not have it)", "GET", rc(dev), h, DENIED)

    if keys["SYMBOLS"]:
        h = keys["SYMBOLS"]
        print("\n== ci-symbols (Observability Symbols Uploader, project)")
        check("get a symbol upload token", "GET", symbols, h, ALLOWED)
        check("read development Remote Config (must be denied)", "GET", rc(dev), h, DENIED)
        check("list Cloud Code modules in development (must be denied)", "GET", cc(dev), h, DENIED)

    if keys["QA"] and not qa:
        print("::warning::UGS_ENV_ID_QA not set: the ci-qa checks are skipped.")
    elif keys["QA"]:
        h = keys["QA"]
        print("\n== ci-qa (Cloud Code Editor, qa environment)")
        check("list Cloud Code modules in qa", "GET", cc(qa), h, ALLOWED)
        # Remote Config in qa is written with ci-project, so this key has no Remote Config role.
        check("read qa Remote Config (should not have it)", "GET", rc(qa), h, DENIED)
        check("list Cloud Code modules in development (must be denied)", "GET", cc(dev), h, DENIED)
        check("read development Remote Config (must be denied)", "GET", rc(dev), h, DENIED)
        if prod:
            check("list Cloud Code modules in production (must be denied)", "GET", cc(prod), h, DENIED)
            check("read production Remote Config (must be denied)", "GET", rc(prod), h, DENIED)

    if keys["CCD"]:
        h = keys["CCD"]
        print("\n== ci-ccd (Cloud Content Delivery API Public Editor, organization)")
        # Publish Game Data uploads packs to each environment's gamedata bucket (#766). CCD has no project or
        # environment roles, so the key reaches every environment's buckets, production included.
        check("list CCD buckets in development", "GET", ccd(dev), h, ALLOWED)
        if qa:
            check("list CCD buckets in qa", "GET", ccd(qa), h, ALLOWED)
        check("read development Remote Config (must be denied)", "GET", rc(dev), h, DENIED)
        check("list Cloud Code modules in development (must be denied)", "GET", cc(dev), h, DENIED)

    if not results:
        print("::error::No key was available, so nothing was checked.")
        return 1
    failed = results.count(False)
    print(f"\n{len(results) - failed}/{len(results)} checks passed.")
    if failed:
        print("::error::A key can't do its job, or can do more than it should. A 404/5xx means the check itself "
              "needs fixing, not the key.")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
