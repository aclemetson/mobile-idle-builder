#!/usr/bin/env bash
# Installs or updates Postiz inside WSL (Ubuntu 24.04). Safe to run again.
# Normally started by setup-wsl.ps1; can also be run by hand inside WSL:
#   bash /mnt/c/<path to>/tools/postiz/install.sh
# Runbook: docs/runbooks/postiz-self-host.md
set -euo pipefail

# Upstream compose file, pinned so an upstream change can't alter the stack unseen.
COMPOSE_REPO=https://github.com/gitroomhq/postiz-docker-compose.git
COMPOSE_COMMIT=dd4969e5e694cd009619a0d53cff14c21104580b

SRC="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DEST="$HOME/postiz"

step() { printf '\n== %s\n' "$*"; }

# Line endings: a Windows checkout may give the copied files CRLF, which breaks .env parsing.
strip_cr() { sed -i 's/\r$//' "$1"; }

step "Docker Engine"
if ! command -v docker >/dev/null 2>&1; then
  sudo apt-get update -y
  sudo apt-get install -y ca-certificates curl git
  sudo install -m 0755 -d /etc/apt/keyrings
  sudo curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
  sudo chmod a+r /etc/apt/keyrings/docker.asc
  . /etc/os-release
  echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu ${VERSION_CODENAME} stable" \
    | sudo tee /etc/apt/sources.list.d/docker.list >/dev/null
  sudo apt-get update -y
  sudo apt-get install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
  sudo usermod -aG docker "$USER"
else
  echo "already installed: $(docker --version)"
fi
sudo systemctl enable --now docker >/dev/null

# Group membership only applies to new logins, so use sudo for this run.
DOCKER="docker"
docker info >/dev/null 2>&1 || DOCKER="sudo docker"

step "Compose files in $DEST"
if [ ! -d "$DEST/.git" ]; then
  git clone --quiet "$COMPOSE_REPO" "$DEST"
fi
git -C "$DEST" fetch --quiet origin
git -C "$DEST" checkout --quiet "$COMPOSE_COMMIT"
cp "$SRC/docker-compose.override.yaml" "$DEST/docker-compose.override.yaml"
strip_cr "$DEST/docker-compose.override.yaml"

step "Settings (.env)"
if [ ! -f "$DEST/.env" ]; then
  cp "$SRC/.env.example" "$DEST/.env"
  strip_cr "$DEST/.env"
  sed -i "s|^JWT_SECRET=.*|JWT_SECRET=$(openssl rand -hex 48)|" "$DEST/.env"
  sed -i "s|^POSTGRES_PASSWORD=.*|POSTGRES_PASSWORD=$(openssl rand -hex 24)|" "$DEST/.env"
  chmod 600 "$DEST/.env"
  echo "created $DEST/.env with new secrets"
else
  echo "kept the existing $DEST/.env"
  # Pick up version bumps from the repo without touching secrets.
  for key in POSTIZ_VERSION CLOUDFLARED_VERSION; do
    val="$(grep -E "^$key=" "$SRC/.env.example" | tr -d '\r' | cut -d= -f2-)"
    sed -i "s|^$key=.*|$key=$val|" "$DEST/.env"
  done
fi

missing=()
for key in POSTIZ_URL CLOUDFLARE_TUNNEL_TOKEN; do
  val="$(grep -E "^$key=" "$DEST/.env" | cut -d= -f2-)"
  if [ -z "$val" ] || [[ "$val" == *example.com* ]]; then missing+=("$key"); fi
done
if [ ${#missing[@]} -gt 0 ]; then
  printf '\nFill in %s in %s, then run this script again.\n' "${missing[*]}" "$DEST/.env"
  printf 'Open it with:  nano %s\n' "$DEST/.env"
  exit 2
fi

step "Start"
cd "$DEST"
$DOCKER compose config --quiet
$DOCKER compose pull --quiet
$DOCKER compose up -d --remove-orphans
$DOCKER compose ps --format 'table {{.Name}}\t{{.Status}}'

url="$(grep -E '^POSTIZ_URL=' .env | cut -d= -f2-)"
printf '\nPostiz is starting (first boot takes about 2 minutes). Open %s\n' "$url"
