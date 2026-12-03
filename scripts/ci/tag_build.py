"""Tags an uploaded store build in git (#647): build/<platform>/<version> on the commit it was built from.

    python scripts/ci/tag_build.py <android|ios|android-qa|ios-qa> <version> <sha>

Run by release-internal.yml and release-ios.yml after the store upload. It uses the gh CLI with GH_TOKEN (the job
needs contents: write) and GITHUB_REPOSITORY. A lightweight tag through the API needs no checkout or git identity.
Tags pushed with the workflow token start no workflows. If the tag already exists on the same commit (a re-run),
nothing changes; on a different commit it warns and leaves the tag alone, because the first upload of that
version is the one testers have.
"""
import json
import os
import re
import subprocess
import sys


def tag_name(platform: str, version: str) -> str:
    # android-qa / ios-qa (f6): the QA lane builds the same version from develop, a different commit.
    if platform not in ("android", "ios", "android-qa", "ios-qa"):
        raise ValueError(f"platform must be android, ios, android-qa or ios-qa, not {platform!r}")
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError(f"bad version {version!r}")
    return f"build/{platform}/{version}"


def gh(*args):
    return subprocess.run(["gh", "api", *args], capture_output=True, text=True)


def main(argv):
    if len(argv) != 4:
        sys.exit(__doc__)
    tag, sha, repo = tag_name(argv[1], argv[2]), argv[3], os.environ["GITHUB_REPOSITORY"]
    r = gh(f"repos/{repo}/git/refs", "-f", f"ref=refs/tags/{tag}", "-f", f"sha={sha}")
    if r.returncode == 0:
        print(f"tagged {tag} -> {sha}")
        return
    existing = gh(f"repos/{repo}/git/ref/tags/{tag}")
    if existing.returncode == 0:
        at = json.loads(existing.stdout)["object"]["sha"]
        if at == sha:
            print(f"{tag} already on {sha}")
            return
        print(f"::warning::{tag} already points at {at}, not {sha}; left as it is")
        return
    sys.exit(f"could not create {tag}: {r.stderr.strip() or r.stdout.strip()}")


if __name__ == "__main__":
    main(sys.argv)
