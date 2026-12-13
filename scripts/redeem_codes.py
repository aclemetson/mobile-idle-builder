#!/usr/bin/env python3
"""Makes and manages redeem codes (#569, docs/runbooks/redeem-codes.md).

Each code is one key of the private Cloud Save custom item `redeem_codes` (RedeemCodeRules.CodesId), keyed by its
normalized id. The Cloud Code function RedeemCode checks it and records every account that redeems it in the same
key (`redeemedBy`, `uses`), under the key's write lock. So the key must exist before anyone redeems: this script
creates it, and every later edit (disable, enable) is written with the lock it read, never over a redemption.

    python scripts/redeem_codes.py --env development create DISCORD2026 --crystals 100 --expires 2027-03-01 --max-uses 5000 --note "Discord join"
    python scripts/redeem_codes.py --env qa create --count 30 --prefix BETA --crystals 250 --cosmetic title_idle_physicist --note "closed beta testers"
    python scripts/redeem_codes.py --env production list
    python scripts/redeem_codes.py --env production show DISCORD2026
    python scripts/redeem_codes.py --env production disable DISCORD2026        # enable turns it back on
    python scripts/redeem_codes.py --env production campaigns                  # Discord /claim campaigns (read-only)
    python scripts/redeem_codes.py --env production campaign-show discord-join

Discord: staff make codes and open claim campaigns with /code, members get their own code with /claim
(scripts/discord/broadcast-worker). Bigger batches than 25 and CSV exports stay here.

--count N makes N random single-use codes (max uses 1 unless --max-uses says otherwise) and writes them to
redeem-codes-<env>-<timestamp>.csv in the current folder. --dry-run prints what would be written.

Env: UGS_REDEEM_SERVICE_KEY_ID / UGS_REDEEM_SERVICE_KEY_SECRET (service account with Cloud Save Editor, see the
runbook), UGS_PROJECT_ID, UGS_ENV_ID_DEVELOPMENT / UGS_ENV_ID_QA / UGS_ENV_ID_PRODUCTION.
"""
import argparse
import base64
import csv
import json
import os
import re
import secrets
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from datetime import datetime, timezone
from pathlib import Path

API = "https://services.api.unity.com"
CODES_ID = "redeem_codes"                      # RedeemCodeRules.CodesId
CAMPAIGNS_ID = "redeem_campaigns"              # RedeemCodeRules.CampaignsId
ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"  # RedeemCodeRules.Alphabet (no 0/O, 1/I)
MIN_LEN, MAX_LEN = 4, 24                       # RedeemCodeRules.MinLength / MaxLength
RANDOM_LEN = 10
ROOT = Path(__file__).resolve().parents[1]
COSMETICS_CS = ROOT / "Assets" / "Scripts" / "PvE" / "PveCosmetics.cs"
ENVS = ("development", "qa", "production")


# ── Rules (pure, unit-tested in scripts/test_redeem_codes.py; mirror RedeemCodeRules.cs) ─────────────────────

def normalize(code):
    """Upper case without spaces, dashes or underscores, as the game sends it."""
    return "".join(c.upper() for c in (code or "") if not c.isspace() and c not in "-_")


def well_formed(code_id):
    return MIN_LEN <= len(code_id) <= MAX_LEN and re.fullmatch(r"[A-Z0-9]+", code_id) is not None


def random_code(prefix="", length=RANDOM_LEN, rng=secrets):
    body = "".join(rng.choice(ALPHABET) for _ in range(length))
    return normalize(prefix) + body


def known_cosmetics(path=COSMETICS_CS):
    """Cosmetic ids from the shared catalogue (PveCosmetics.All), so a typo is refused here as well as on the server."""
    return set(re.findall(r'new CosmeticDef\("([a-z0-9_]+)"', path.read_text(encoding="utf-8")))


def iso_date(value, end_of_day=False):
    """'2027-03-01' or a full ISO time -> ISO UTC string ('' stays ''). A bare date starts (or ends) that UTC day."""
    if not value:
        return ""
    if re.fullmatch(r"\d{4}-\d{2}-\d{2}", value):
        value += "T23:59:59Z" if end_of_day else "T00:00:00Z"
    dt = datetime.fromisoformat(value.replace("Z", "+00:00"))
    if dt.tzinfo is None:
        dt = dt.replace(tzinfo=timezone.utc)
    return dt.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%S.0000000Z")


def make_definition(code_id, crystals, cosmetics, starts, expires, max_uses, note, catalogue):
    """The stored RedeemCodeDef, or raises ValueError with what is wrong."""
    if not well_formed(code_id):
        raise ValueError(f"{code_id!r}: {MIN_LEN}-{MAX_LEN} letters/digits")
    if crystals < 0 or max_uses < 0:
        raise ValueError("crystals and max uses can't be negative")
    unknown = [c for c in cosmetics if c not in catalogue]
    if unknown:
        raise ValueError(f"unknown cosmetic id(s) {unknown}; known: {sorted(catalogue)}")
    if crystals == 0 and not cosmetics:
        raise ValueError("a code must grant crystals or a cosmetic")
    if starts and expires and starts >= expires:
        raise ValueError("--starts must be before --expires")
    return {
        "id": code_id, "rewardCrystals": crystals, "cosmetics": list(cosmetics),
        "startsUtc": starts, "expiresUtc": expires, "maxUses": max_uses, "uses": 0,
        "disabled": False, "note": note or "", "redeemedBy": [],
    }


def parse_value(value):
    """A stored value: the module writes a JSON string; the dashboard may hold an object."""
    if isinstance(value, str):
        return json.loads(value)
    return value


def summary(d):
    cap = d.get("maxUses") or 0
    uses = max(d.get("uses") or 0, len(d.get("redeemedBy") or []))
    reward = ", ".join(([f"{d['rewardCrystals']} crystals"] if d.get("rewardCrystals") else []) + list(d.get("cosmetics") or []))
    state = "DISABLED" if d.get("disabled") else ""
    when = f"{d.get('startsUtc') or 'now'} .. {d.get('expiresUtc') or 'never'}"
    campaign = f"[{d['campaign']}] " if d.get("campaign") else ""
    return f"{d.get('id'):<24} {uses:>6}/{cap if cap else 'inf':<6} {reward:<40} {when}  {state} {campaign}{d.get('note') or ''}".rstrip()


def campaign_summary(c):
    claims = len(c.get("claims") or {})
    cap = c.get("maxClaims") or 0
    reward = ", ".join(([f"{c['rewardCrystals']} crystals"] if c.get("rewardCrystals") else []) + list(c.get("cosmetics") or []))
    who = f"role {c['roleId']}" if c.get("roleId") else "any member"
    state = "CLOSED" if c.get("disabled") else f"open until {c.get('claimEndsUtc') or 'closed'}"
    return (f"{c.get('id'):<24} claimed {claims}/{cap if cap else 'inf'}, redeemed {len(c.get('redeemedBy') or [])}  "
            f"{reward}  {who}  {state}  \"{c.get('label') or ''}\"")


# ── HTTP ───────────────────────────────────────────────────────────────────────────────────────────────────

class Api:
    def __init__(self, key_id, secret, project, env_id, item=CODES_ID):
        self.header = "Basic " + base64.b64encode(f"{key_id}:{secret}".encode()).decode()
        self.base = f"/cloud-save/v1/data/projects/{project}/environments/{env_id}/custom/{item}/private/items"

    def call(self, method, path, query=None, body=None, attempts=6):
        url = API + path + ("?" + urllib.parse.urlencode(query, doseq=True) if query else "")
        data = json.dumps(body).encode() if body is not None else None
        headers = {"Authorization": self.header}
        if data is not None:
            headers["Content-Type"] = "application/json"
        for i in range(attempts):
            req = urllib.request.Request(url, data=data, method=method, headers=headers)
            try:
                with urllib.request.urlopen(req, timeout=30) as r:
                    raw = r.read()
                    return r.status, (json.loads(raw) if raw else None)
            except urllib.error.HTTPError as e:
                if e.code == 429 or (e.code >= 500 and i < attempts - 1):
                    time.sleep(min(float(e.headers.get("Retry-After") or 2 ** i), 120))
                    continue
                return e.code, e.read().decode(errors="replace")
            except urllib.error.URLError as e:
                if i < attempts - 1:
                    time.sleep(2 ** i)
                    continue
                return f"network error ({e.reason})", None
        return 429, None

    def get(self, code_id):
        """(definition, writeLock) or (None, None) when the code doesn't exist."""
        status, data = self.call("GET", self.base, {"keys": code_id})
        if status == 404:
            return None, None
        if status != 200:
            sys.exit(f"Reading {code_id} failed: HTTP {status} {data}")
        for item in data.get("results") or []:
            if item.get("key") == code_id:
                return parse_value(item.get("value")), item.get("writeLock")
        return None, None

    def all(self):
        out, after = [], None
        while True:
            q = {"after": after} if after else None
            status, data = self.call("GET", self.base, q)
            if status == 404:
                return out
            if status != 200:
                sys.exit(f"Listing codes failed: HTTP {status} {data}")
            results = data.get("results") or []
            out += [parse_value(r.get("value")) for r in results]
            if not results or not (data.get("links") or {}).get("next"):
                return out
            after = results[-1].get("key")

    def put(self, code_id, definition, write_lock=None):
        body = {"key": code_id, "value": json.dumps(definition, separators=(",", ":"))}
        if write_lock:
            body["writeLock"] = write_lock
        status, data = self.call("POST", self.base, body=body)
        if status == 409:
            sys.exit(f"{code_id} changed while editing (someone redeemed it): run the command again.")
        if status not in (200, 201):
            sys.exit(f"Writing {code_id} failed: HTTP {status} {data}")


# ── Commands ───────────────────────────────────────────────────────────────────────────────────────────────

def cmd_create(api, args):
    catalogue = known_cosmetics()
    starts, expires = iso_date(args.starts), iso_date(args.expires, end_of_day=True)
    if args.count:
        if args.code:
            sys.exit("Give a code or --count, not both.")
        max_uses = 1 if args.max_uses is None else args.max_uses
        ids = set()
        while len(ids) < args.count:
            ids.add(random_code(args.prefix))
    else:
        if not args.code:
            sys.exit("Give a code, or --count N for random single-use codes.")
        max_uses = args.max_uses or 0
        ids = {normalize(args.code)}

    defs = []
    for code_id in sorted(ids):
        try:
            defs.append(make_definition(code_id, args.crystals, args.cosmetic or [], starts, expires, max_uses,
                                        args.note, catalogue))
        except ValueError as e:
            sys.exit(f"Refused: {e}")

    for d in defs:
        print(("would create " if args.dry_run else "create ") + summary(d))
        if args.dry_run:
            continue
        existing, _ = api.get(d["id"])
        if existing is not None:
            sys.exit(f"{d['id']} already exists; pick another code (existing codes are never overwritten).")
        api.put(d["id"], d)

    if args.count and not args.dry_run:
        stamp = datetime.now(timezone.utc).strftime("%Y%m%d-%H%M%S")
        out = Path(f"redeem-codes-{args.env}-{stamp}.csv")
        with out.open("w", newline="", encoding="utf-8") as f:
            w = csv.writer(f)
            w.writerow(["code", "crystals", "cosmetics", "max_uses", "expires_utc", "note"])
            for d in defs:
                w.writerow([d["id"], d["rewardCrystals"], " ".join(d["cosmetics"]), d["maxUses"], d["expiresUtc"], d["note"]])
        print(f"{len(defs)} codes written to {out.resolve()}")


def cmd_list(api, _args):
    defs = sorted(api.all(), key=lambda d: d.get("id") or "")
    for d in defs:
        print(summary(d))
    print(f"{len(defs)} codes")


def cmd_show(api, args):
    d, _ = api.get(normalize(args.code))
    if d is None:
        sys.exit("No such code.")
    print(json.dumps(d, indent=2))


def cmd_set_disabled(api, args, disabled):
    code_id = normalize(args.code)
    d, lock = api.get(code_id)
    if d is None:
        sys.exit("No such code.")
    d["disabled"] = disabled
    if args.dry_run:
        print("would write " + summary(d))
        return
    api.put(code_id, d, lock)
    print(summary(d))


def cmd_campaigns(api, _args):
    camps = sorted(api.all(), key=lambda c: (bool(c.get("disabled")), c.get("id") or ""))
    for c in camps:
        print(campaign_summary(c))
    print(f"{len(camps)} campaigns (open, change and close them with /code in Discord)")


def cmd_campaign_show(api, args):
    c, _ = api.get(args.campaign.strip().lower())
    if c is None:
        sys.exit("No such campaign.")
    # Discord user ids -> codes stay out of the console by default: counts only unless asked.
    if not args.claims:
        c["claims"] = f"{len(c.get('claims') or {})} (add --claims to print them)"
    print(json.dumps(c, indent=2))


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--env", required=True, choices=ENVS)
    ap.add_argument("--dry-run", action="store_true")
    sub = ap.add_subparsers(dest="command", required=True)
    c = sub.add_parser("create")
    c.add_argument("code", nargs="?")
    c.add_argument("--count", type=int, default=0, help="N random single-use codes")
    c.add_argument("--prefix", default="", help="prefix for random codes, e.g. BETA")
    c.add_argument("--crystals", type=int, default=0)
    c.add_argument("--cosmetic", action="append", help="PveCosmetics id; repeat for more")
    c.add_argument("--starts", default="", help="UTC date or ISO time; empty = now")
    c.add_argument("--expires", default="", help="UTC date (end of that day) or ISO time; empty = never")
    c.add_argument("--max-uses", type=int, default=None, help="0 = unlimited (default for a named code)")
    c.add_argument("--note", default="")
    sub.add_parser("list")
    for name in ("show", "disable", "enable"):
        sub.add_parser(name).add_argument("code")
    sub.add_parser("campaigns")
    cs = sub.add_parser("campaign-show")
    cs.add_argument("campaign")
    cs.add_argument("--claims", action="store_true", help="also print each Discord user id and its code")
    args = ap.parse_args(argv)

    env_id = os.environ.get(f"UGS_ENV_ID_{args.env.upper()}")
    key_id, secret = os.environ.get("UGS_REDEEM_SERVICE_KEY_ID"), os.environ.get("UGS_REDEEM_SERVICE_KEY_SECRET")
    project = os.environ.get("UGS_PROJECT_ID")
    api = None
    if not (args.dry_run and args.command == "create"):
        missing = [n for n, v in (("UGS_REDEEM_SERVICE_KEY_ID", key_id), ("UGS_REDEEM_SERVICE_KEY_SECRET", secret),
                                  ("UGS_PROJECT_ID", project), (f"UGS_ENV_ID_{args.env.upper()}", env_id)) if not v]
        if missing:
            sys.exit("Missing environment variables: " + ", ".join(missing))
        api = Api(key_id, secret, project, env_id, CAMPAIGNS_ID if args.command.startswith("campaign") else CODES_ID)

    if args.command == "create":
        cmd_create(api, args)
    elif args.command == "list":
        cmd_list(api, args)
    elif args.command == "show":
        cmd_show(api, args)
    elif args.command == "campaigns":
        cmd_campaigns(api, args)
    elif args.command == "campaign-show":
        cmd_campaign_show(api, args)
    else:
        cmd_set_disabled(api, args, args.command == "disable")


if __name__ == "__main__":
    main()
