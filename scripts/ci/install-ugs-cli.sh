#!/usr/bin/env bash
# Installs the Unity Gaming Services CLI for a workflow job (Linux) and puts it on the job's PATH.
#   env: GH_TOKEN (the job's own token), RUNNER_TEMP and GITHUB_PATH (set by GitHub).
#
# The release binary, fetched with the job's own token: the npm "ugs" installer asks the GitHub API anonymously, and
# hosted runners share IPs, so it failed on the anonymous rate limit (Release Internal #83, 2026-11-27).
#
# The job runs it with UGS service keys, so the file must match the hash below. To update: change VERSION, then copy
# the new hash from `gh api repos/Unity-Technologies/unity-gaming-services-cli/releases/tags/v<version>` (asset digest).
set -euo pipefail

VERSION=2.1.0
SHA256=91894e7e150c7013a97a94980b8705fc7817b8ad0d8ee822eb153d87b3f0574b

dir="$RUNNER_TEMP/ugs-bin"
mkdir -p "$dir"
gh release download "v$VERSION" --repo Unity-Technologies/unity-gaming-services-cli \
  --pattern ugs-linux-x64 --output "$dir/ugs" --clobber
if ! echo "$SHA256  $dir/ugs" | sha256sum -c - ; then
  rm -f "$dir/ugs"
  echo "::error::The UGS CLI v$VERSION download does not match its known hash, so it was not run. See scripts/ci/install-ugs-cli.sh."
  exit 1
fi
chmod +x "$dir/ugs"
echo "$dir" >> "$GITHUB_PATH"
