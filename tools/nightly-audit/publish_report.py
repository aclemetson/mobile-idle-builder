#!/usr/bin/env python3
"""Nightly audit plumbing: owner notes in, report out. Standard library + the gh CLI (GH_TOKEN, GH_REPO).

    publish_report.py notes   --focus performance --out audit-in/owner-notes.md
    publish_report.py publish --focus performance --report audit-out/report.md --run-url URL [--usage audit-out/claude.json]

Each focus has one open issue, "Nightly audit: <Focus>", labelled nightly-audit. Publishing replaces its body with
the new report and adds a one-line comment, so the issue always shows the current findings and the owner can answer
in comments ("1: intended", "3: not a bug"). `notes` hands the owner's comments since the last report to the next
run. Only comments by the repository owner are passed on: the repo is public and anyone can comment.

The security focus never goes to a public issue: it is posted to the private staff Discord channel
(DISCORD_STAFF_WEBHOOK) as a file, and the run fails rather than fall back to anything public.
"""
from __future__ import annotations

import argparse
import json
import os
import subprocess
import sys
import urllib.request
import uuid
from pathlib import Path

LABEL = "nightly-audit"
TITLES = {
    "security": "Security",
    "performance": "Performance",
    "cleanliness": "Code cleanliness",
    "unused-files": "Unused files",
    "tests": "Test gaps",
    "docs-drift": "Docs drift",
    "ci-deps": "CI, build and dependencies",
}
BODY_LIMIT = 60000  # GitHub caps issue bodies at 65536 characters


def gh(*args: str, input_text: str | None = None) -> str:
    res = subprocess.run(["gh", *args], input=input_text, capture_output=True, text=True)
    if res.returncode != 0:
        raise SystemExit(f"gh {' '.join(args[:2])} failed: {res.stderr.strip()}")
    return res.stdout


def title_for(focus: str) -> str:
    return f"Nightly audit: {TITLES[focus]}"


def find_issue(focus: str) -> int | None:
    out = gh("issue", "list", "--state", "open", "--label", LABEL, "--limit", "50", "--json", "number,title")
    for issue in json.loads(out):
        if issue["title"] == title_for(focus):
            return issue["number"]
    return None


def cmd_notes(args: argparse.Namespace) -> int:
    out = Path(args.out)
    if args.focus == "security":
        out.write_text("", encoding="utf-8")
        return 0
    number = find_issue(args.focus)
    if number is None:
        out.write_text("", encoding="utf-8")
        return 0
    data = json.loads(gh("issue", "view", str(number), "--json", "comments"))
    notes = []
    for c in data.get("comments", []):
        body = (c.get("body") or "").strip()
        if c.get("authorAssociation") != "OWNER" or not body or body.startswith("<!-- nightly-audit -->"):
            continue
        notes.append(f"- ({c.get('createdAt', '')[:10]}) {body[:2000]}")
    text = ""
    if notes:
        text = "## Owner notes on the previous report\n\n" + "\n".join(notes[-30:]) + "\n"
    out.write_text(text, encoding="utf-8")
    print(f"{len(notes)} owner note(s) from issue #{number}")
    return 0


def usage_line(path: str | None) -> str:
    if not path or not Path(path).is_file():
        return ""
    try:
        u = json.loads(Path(path).read_text(encoding="utf-8"))
    except (OSError, ValueError):
        return ""
    cost = u.get("total_cost_usd")
    turns = u.get("num_turns")
    parts = []
    if turns is not None:
        parts.append(f"{turns} turns")
    if cost is not None:
        parts.append(f"${cost:.2f}")
    return ", ".join(parts)


def audited_line(args: argparse.Namespace) -> str:
    """Which branch and commit the report covers, and whether that is the open release branch or develop."""
    if not args.ref:
        return ""
    short = (args.sha or "")[:9]
    kind = {
        "release": "the open release branch (newest code, not yet in `develop`)",
        "develop": "no release branch is open (the last release was merged into `develop`)",
        "pinned": "a branch pinned by the run or `AUDIT_REF`",
    }.get(args.ref_kind or "", "")
    line = f"Audited `{args.ref}`" + (f" at `{short}`" if short else "") + (f", {kind}" if kind else "")
    if args.model:
        line += f". Model: {args.model}" + (f" ({args.effort} effort)" if args.effort else "")
    return line + "."


def post_discord(webhook: str, title: str, report: Path, run_url: str, usage: str, audited: str = "") -> None:
    content = f"**{title}** ({usage or 'usage n/a'}). {audited} Full report attached. Run: {run_url}"
    boundary = uuid.uuid4().hex
    payload = json.dumps({"content": content[:1900], "allowed_mentions": {"parse": []}})
    body = (
        f"--{boundary}\r\nContent-Disposition: form-data; name=\"payload_json\"\r\n"
        f"Content-Type: application/json\r\n\r\n{payload}\r\n"
        f"--{boundary}\r\nContent-Disposition: form-data; name=\"files[0]\"; filename=\"security-audit.md\"\r\n"
        f"Content-Type: text/markdown\r\n\r\n"
    ).encode() + report.read_bytes() + f"\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(webhook, data=body, method="POST",
                                 headers={"Content-Type": f"multipart/form-data; boundary={boundary}",
                                          "User-Agent": "nightly-audit"})
    with urllib.request.urlopen(req, timeout=30) as resp:
        if resp.status >= 300:
            raise SystemExit(f"Discord webhook returned {resp.status}")


def cmd_publish(args: argparse.Namespace) -> int:
    report = Path(args.report)
    if not report.is_file() or report.stat().st_size == 0:
        raise SystemExit(f"no report at {report}: the Claude step wrote nothing")
    usage = usage_line(args.usage)
    title = title_for(args.focus)
    audited = audited_line(args)

    if args.focus == "security":
        webhook = os.environ.get("DISCORD_STAFF_WEBHOOK", "")
        if not webhook:
            raise SystemExit("DISCORD_STAFF_WEBHOOK is not set; refusing to publish a security report anywhere public")
        post_discord(webhook, title, report, args.run_url, usage, audited)
        print("security report posted to the staff channel")
        return 0

    text = report.read_text(encoding="utf-8")
    if len(text) > BODY_LIMIT:
        text = text[:BODY_LIMIT] + "\n\n_(truncated; the full report is in the run's job summary)_\n"
    header = (f"_Updated by the nightly audit ({usage or 'usage n/a'}). [Run]({args.run_url}). "
              f"Reply in a comment to dismiss or explain a finding (e.g. `2: intended`); the next run on this "
              f"focus reads your comments._\n\n")
    if audited:
        header += f"**{audited}**\n\n"
    # The plan job reads this marker to skip a scheduled run when the branch has not moved since this report.
    marker = f"<!-- audited-sha: {args.sha} -->\n" if args.sha else ""
    body = marker + header + text

    gh("label", "create", LABEL, "--color", "5319e7", "--force",
       "--description", "Nightly Claude code audit (tools/nightly-audit)")
    number = find_issue(args.focus)
    if number is None:
        url = gh("issue", "create", "--title", title, "--label", LABEL, "--body-file", "-", input_text=body).strip()
        print(f"opened {url}")
    else:
        gh("issue", "edit", str(number), "--body-file", "-", input_text=body)
        gh("issue", "comment", str(number), "--body-file", "-",
           input_text=f"<!-- nightly-audit -->\nReport replaced by [this run]({args.run_url}).")
        print(f"updated issue #{number}")
    return 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = ap.add_subparsers(dest="cmd", required=True)
    n = sub.add_parser("notes")
    n.add_argument("--focus", choices=TITLES, required=True)
    n.add_argument("--out", required=True)
    p = sub.add_parser("publish")
    p.add_argument("--focus", choices=TITLES, required=True)
    p.add_argument("--report", required=True)
    p.add_argument("--run-url", required=True)
    p.add_argument("--usage")
    p.add_argument("--ref", help="audited branch")
    p.add_argument("--ref-kind", choices=["release", "develop", "pinned"])
    p.add_argument("--sha", help="audited commit (full SHA)")
    p.add_argument("--model")
    p.add_argument("--effort")
    args = ap.parse_args()
    return cmd_notes(args) if args.cmd == "notes" else cmd_publish(args)


if __name__ == "__main__":
    sys.exit(main())
