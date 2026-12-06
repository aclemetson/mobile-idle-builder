# Postiz: self-hosted social posting

Postiz is open source. We use it to write a post once and send it to every Quantum Foundry social account:
TikTok, YouTube, Instagram, Threads, Facebook, X, Bluesky, Discord and Reddit. Posts can also be scheduled.
It runs on `server-windows` (the CI runner box) inside WSL2 and is published through a Cloudflare Tunnel, so the
server opens no ports.

Files: `tools/postiz/` (compose override, `.env.example`, `setup-wsl.ps1`, `install.sh`).
Upstream stack: [gitroomhq/postiz-docker-compose](https://github.com/gitroomhq/postiz-docker-compose), pinned by
commit in `install.sh`. It runs Postiz, Postgres, Redis and Temporal (Postgres, Elasticsearch and a UI).

Reddit stays manual even though Postiz supports it. Subreddit self-promotion rules expect a hand-written post
for each sub (see `docs/marketing/marketing-plan.md`). Connect it only to post to our own profile or
r/QuantumFoundry.

## 1. Domain (one time)

1. Buy the domain through Cloudflare Registrar (Dashboard > Domain Registration). Registering it there also
   puts its DNS on Cloudflare, which the tunnel needs.
2. Optional, same dashboard: Email > Email Routing, forward `press@` to the owner inbox. This is the
   checklist's press email item.

Postiz lives at `https://social.<domain>`. The rest of this runbook writes that address as `POSTIZ_URL`.

## 2. Tunnel (one time)

1. Cloudflare dashboard > Zero Trust > Networks > Tunnels > Create a tunnel > Cloudflared. Name it `postiz`.
2. On the install page, copy the token: the long string after `--token` in any of the install commands. Do not
   install the connector on Windows. It runs as a container in the stack.
3. Public hostname: subdomain `social`, your domain, service type `HTTP`, URL `postiz:5000`.

Don't put Cloudflare Access in front of the hostname. The platforms' login redirects and TikTok's media fetch
must reach it without a login. Postiz has its own login, and registration is closed in step 4.

## 3. Install on server-windows (RDP)

1. Copy the `tools/postiz` folder to the server, for example `C:\postiz-setup`.
2. Open Windows PowerShell **as administrator** in that folder and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup-wsl.ps1
   ```

   The first run installs WSL and Ubuntu 24.04 and asks you to create a Linux user. Remember its password:
   `install.sh` asks for it (sudo). Restart the server if Windows asks, then run
   `wsl --install -d Ubuntu-24.04` again to finish. Check with `wsl --list --verbose`: Ubuntu-24.04 must be listed.
   Run the script again; it continues where it left off. It:
   - turns on systemd in WSL (Docker needs it)
   - caps WSL at 4 GB RAM and 2 cores in `%USERPROFILE%\.wslconfig`, leaving the rest for Unity builds
   - registers the scheduled task `Postiz WSL keep-alive` (runs at boot, logged on or not; it asks for the
     Windows password once)
   - runs `install.sh` in WSL: installs Docker Engine, clones the pinned compose repo into `~/postiz`, and
     writes `~/postiz/.env` with a random JWT secret and database password
3. The script stops and asks for `POSTIZ_URL` and `CLOUDFLARE_TUNNEL_TOKEN`. Edit them in:

   ```powershell
   wsl -d Ubuntu-24.04 -- nano ~/postiz/.env
   ```

   Run the script a third time. It pulls the images and starts the stack. The first boot takes about 2 minutes.

## 4. Owner account

1. Open `POSTIZ_URL` and sign up. This is the only account.
2. Close registration: set `DISABLE_REGISTRATION=true` in `~/postiz/.env`, then run
   `cd ~/postiz && docker compose up -d`.

No email provider is configured, so sign-up needs no activation email and password reset by email doesn't work.
Keep the password in the password manager.

## 5. Platform apps

Postiz posts through a developer app that we register on each platform. Every redirect URI has the form
`POSTIZ_URL/integrations/social/<provider>`. After each app, put its keys in `~/postiz/.env`, run
`docker compose up -d`, and connect the account in Postiz with Add Channel. A provider with no keys still shows
in Add Channel but fails when you connect it.

Every app only ever connects our own accounts. That keeps most platforms on their basic access level, with no
review. The exceptions are in the last column.

| Platform | Where | Provider in redirect | `.env` keys | Gate |
|---|---|---|---|---|
| Bluesky | nothing to register | n/a | none | In Add Channel, give the handle and an app password (Bluesky Settings > Privacy and security > App passwords). |
| Discord | discord.com/developers/applications > New Application | `discord` | `DISCORD_CLIENT_ID`, `DISCORD_CLIENT_SECRET` (OAuth2 page), `DISCORD_BOT_TOKEN_ID` = the bot token (Bot > Reset Token) | Upload an app icon, or Add Channel fails with 404s. Keep this bot separate from the forum-sync and broadcast bots. |
| YouTube | Google Cloud console: new project, enable YouTube Data API v3, YouTube Analytics API, YouTube Reporting API; OAuth client of type Web application | `youtube` | `YOUTUBE_CLIENT_ID`, `YOUTUBE_CLIENT_SECRET` | Consent screen External, with the owner Google account added as a test user. Testing-mode refresh tokens expire after 7 days; publish the consent screen to stop that. Brand account: allow about 5 hours to propagate. |
| X | developer.x.com > Projects & Apps | `x` | `X_API_KEY`, `X_API_SECRET` (Keys and tokens > Consumer keys) | Permissions Read and Write; app type **Native App** (any other type gives auth error 32). Check the current API plan's monthly post limit and cost before relying on it. |
| Threads | developers.facebook.com/apps/creation, use case "Access the Threads API" with `threads_basic` + `threads_content_publish` | `threads` | `THREADS_APP_ID`, `THREADS_APP_SECRET` (the Threads ones, not the Meta app ID) | Add our Threads account under App roles > Testers and accept the invite at threads.com > Settings > Website permissions. Click "Finish customization". The redirect URI has to be clicked before the form will save. |
| Facebook + Instagram | One Meta app (use case Other, under the business portfolio), shared by both | `facebook`, `instagram` | `FACEBOOK_APP_ID`, `FACEBOOK_APP_SECRET` | Instagram must be a Professional account linked to the Facebook Page. Switch the app to **Live** or posts are only visible to app roles. Live needs a privacy policy URL and a data-deletion URL: use `https://aclemetson.github.io/mobile-idle-builder/privacy-policy.html` and its `#delete` anchor. Business verification and App Review are only for advanced access (other people's accounts), so we should not need them. |
| TikTok | developers.tiktok.com/apps: Login Kit + Content Posting API with Direct Post on | `tiktok` | `TIKTOK_CLIENT_ID`, `TIKTOK_CLIENT_SECRET` | **Audit.** Until TikTok audits the app, every post is private (SELF_ONLY). The audit needs a verified website with terms of service and a privacy policy, so verify the domain from step 1 and host both pages there first. Scopes: `user.info.basic`, `user.info.profile`, `video.create`, `video.upload`, `video.publish`. Until it passes, post TikToks in the app by hand. |
| Reddit (optional) | reddit.com/prefs/apps, type web app | `reddit` | `REDDIT_CLIENT_ID`, `REDDIT_CLIENT_SECRET` | See the note at the top: profile and own sub only. |

Instagram can also connect without a Facebook Page through a separate Instagram app (`INSTAGRAM_APP_ID`,
`INSTAGRAM_APP_SECRET`, provider `instagram-standalone`). The checklist already plans a Facebook Page, so use the
shared Meta app instead.

Suggested order: Bluesky, Discord, YouTube, X (each takes minutes), then Threads, Facebook and Instagram, then
TikTok (start its audit early; it is the slow one).

## Claude connector (MCP)

Postiz has an MCP server, so Claude can list channels and draft, schedule or upload posts. It advertises its
OAuth endpoints at the domain root (`/.well-known/oauth-*`, `/mcp-oauth-dynamic`), but in this container the
backend only answers under `/api`. The root paths reach the web app, which redirects to `/auth`, so no login
page ever opens. Fix it in the tunnel: send those paths straight to the backend port (3000) inside the
Postiz container. In Zero Trust > Networks > Tunnels > `postiz` > Published application routes, add:

| Subdomain | Path | Service |
|---|---|---|
| `social` | `^/\.well-known/oauth-` | HTTP `postiz:3000` |
| `social` | `^/mcp-oauth-dynamic` | HTTP `postiz:3000` |

Order them **above** the catch-all `social` → `postiz:5000` route, because routes match top to bottom. Check
first that the backend is reachable from the compose network:
`sudo docker run --rm --network postiz_postiz-network curlimages/curl -s http://postiz:3000/.well-known/oauth-protected-resource/mcp-oauth-dynamic`
should print JSON. Use routes, not Cloudflare redirect rules: a redirect changes the URL the client sees, so it
no longer matches the advertised resource. (Zone URL Rewrite Rules adding `/api` should also work in theory,
but they didn't take effect when we tried on 2026-12-05.)

Then add a custom connector with URL `POSTIZ_URL/mcp-oauth-dynamic` (no `/api`, so it matches the advertised
resource), sign-in OAuth, client registration DCR. Log in with the Postiz email and password, not the Google
button: Google login isn't configured, and it fails with "Missing required parameter: client_id".

Check: `curl POSTIZ_URL/.well-known/oauth-protected-resource/mcp-oauth-dynamic` must return JSON, not a 307.
Fallback if OAuth won't complete: Settings > Developers > Public API key, connector URL
`POSTIZ_URL/api/mcp/<API_KEY>`. That URL is a secret; regenerating the key revokes it.

## Operations

All commands run in WSL (`wsl -d Ubuntu-24.04`), in `~/postiz`.

- Status and logs: `docker compose ps`, `docker compose logs -f postiz`
- Restart after changing `.env`: `docker compose up -d`
- **Updating:** bump `POSTIZ_VERSION` (or `CLOUDFLARED_VERSION`) in `tools/postiz/.env.example` in a PR. After
  merge, copy the folder to the server again and rerun `setup-wsl.ps1`. `install.sh` carries the version keys
  into the live `.env` and leaves the secrets alone. Read the Postiz release notes first: some releases need
  migration steps. To move the upstream compose commit, change `COMPOSE_COMMIT` in `install.sh` and review the
  upstream diff.
- **Backup** (the database holds every channel's login tokens and all scheduled posts):

  ```bash
  docker compose exec -T postiz-postgres pg_dump -U postiz-user postiz-db-local | gzip > ~/postiz-backup-$(date +%F).sql.gz
  ```

  Copy the file off the server (for example to `/mnt/c/...`, then cloud storage). Uploaded media is in the
  `postiz-uploads` volume.
- CI contention: scheduled posts are handled by Temporal. A long Unity build can delay a post by a little, but
  posts aren't dropped. If builds get noticeably slower, lower `memory` in `.wslconfig` (3GB is still enough).
- The stack restarts by itself after a reboot: the keep-alive task starts WSL, systemd starts Docker, and every
  container has `restart: always`.

## Security notes

- `~/postiz/.env` holds the JWT secret, the database password, the tunnel token and every platform secret. It is
  created with mode 600, lives only on the server, and is gitignored here. Record each platform's secret in the
  owner's password manager too (`docs/runbooks/secrets.md` lists where secrets live).
- Postiz stores the channel login tokens in its Postgres database without encryption at rest. That database is
  only reachable on the internal compose network.
- The repo is public. Never put real values in `.env.example`.
- If the tunnel token leaks, rotate it in Zero Trust > Tunnels > `postiz` > Refresh token, then update `.env`.
