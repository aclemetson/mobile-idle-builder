# /broadcast (#661), /wipe, /code and /claim Discord commands

`/wipe schedule utc:<2026-12-05 18:00> [note]` and `/wipe cancel` start `dev-wipe.yml` the same way: a scheduled reset
of internal testers' progress (`docs/runbooks/dev-broadcast.md`).

`/broadcast send message:<text> [title] [hours] [min_version]` and `/broadcast clear` send or clear the
dev broadcast from Discord. A Cloudflare Worker (free plan) receives the command, checks the Discord
signature and the caller's role, and starts the `dev-broadcast.yml` GitHub workflow. The workflow
writes Remote Config (development only) and posts the result to the dev channel. The UGS credentials
stay in GitHub secrets; the Worker only holds a GitHub token that can start workflows.

```
Discord /broadcast -> Worker (signature + role) -> GitHub workflow_dispatch -> send-broadcast.ps1 -> Remote Config
                                                                            -> DISCORD_DEV_WEBHOOK (result)
```

## One-time setup

1. **Discord application**: https://discord.com/developers/applications > New Application.
   Note the Application ID and Public Key (General Information). Bot > Reset Token, note the token.
   Installation / OAuth2: invite it to the server with the `applications.commands` scope.
2. **GitHub token**: fine-grained personal access token, this repository only, permission
   Actions: Read and write. Nothing else.
3. **Deploy the Worker** (from this folder):
   ```
   npx wrangler login
   npx wrangler secret put DISCORD_PUBLIC_KEY
   npx wrangler secret put GITHUB_TOKEN
   npx wrangler deploy
   ```
   Set `ALLOWED_ROLE_IDS` in `wrangler.toml` to the Dev role id first (Discord: Developer Mode on,
   right-click the role > Copy Role ID). Blank means nobody can send.
4. **Interactions endpoint**: paste the Worker URL (`https://dev-broadcast.<account>.workers.dev`) into
   the application's General Information > Interactions Endpoint URL and save. Discord sends a signed
   PING; saving fails if the signature check is wrong.
5. **Register the commands** (again after changing them):
   The app must be in the server first (OAuth2 > URL Generator > scope `applications.commands`, open the
   URL, pick the server), or this fails with 403 Missing Access. PowerShell, from this folder:
   ```
   $env:DISCORD_APP_ID = "<Application ID>"; $env:DISCORD_GUILD_ID = "<server id>"
   $env:DISCORD_BOT_TOKEN = "<Bot > Reset Token>"
   node register.mjs
   Remove-Item Env:DISCORD_BOT_TOKEN
   ```
   Bash: `DISCORD_APP_ID=... DISCORD_BOT_TOKEN=... DISCORD_GUILD_ID=... node register.mjs`.
   `HTTP 201` (new) or `HTTP 200` (updated) means it worked.
   The command is hidden by default (`default_member_permissions: 0`). Server Settings > Integrations >
   the app > allow the Dev role. The Worker checks the role too.
6. **Result channel**: create a webhook in the dev channel and add it as the GitHub secret
   `DISCORD_DEV_WEBHOOK`.

## Timers: nightly audit and forum sync

GitHub's own `schedule` trigger is best effort and often fires hours late or not at all, so the Worker's cron
triggers (`[triggers] crons` in `wrangler.toml`) start those workflows by `workflow_dispatch`, using the same
`GITHUB_TOKEN` as /broadcast. `src/timers.js` maps each cron to its workflows:

| Cron (UTC) | Workflow | Inputs |
|---|---|---|
| `17 8 * * *` | `nightly-audit.yml` | `scheduled=true` (a timer run: kill switch, skip-if-unchanged, once per day) |
| `*/20 * * * *` | `discord-sync.yml` | none |

Each workflow keeps its own cron as a backup. A failed nightly-audit dispatch posts to `DISCORD_STAFF_WEBHOOK` (when
set), so an expired token is noticed. `npx wrangler deploy` registers the crons; the Cloudflare dashboard (Worker >
Settings > Triggers) shows them and each run's outcome, and `npx wrangler tail` logs `timer:` lines. To try one
without waiting: `npx wrangler dev --test-scheduled`, then open `/__scheduled?cron=17+8+*+*+*` (this really
dispatches). The `scheduled` input must exist on `main` before the nightly timer can dispatch it (GitHub answers 422
to an unknown input).

## Redeem codes: /code and /claim (#569)

`/code` (staff) makes and manages redeem codes and claim campaigns; `/claim` (members) hands out a member's own code.
Unlike /broadcast, these talk to UGS Cloud Save directly, because codes must never appear in this public repo's
workflow inputs or logs. Usage and rules: `docs/runbooks/redeem-codes.md`, "Discord".

1. **Service account**: Unity Cloud > Administration > Service accounts > `discord-codes-worker`, role
   **Cloud Save Editor** in each environment the commands may touch (development, qa, production). Make a key.
2. **Secrets** (from this folder):
   ```
   npx wrangler secret put UGS_REDEEM_KEY_ID
   npx wrangler secret put UGS_REDEEM_KEY_SECRET
   npx wrangler secret put UGS_PROJECT_ID
   npx wrangler secret put UGS_ENV_IDS        # {"development":"<id>","qa":"<id>","production":"<id>"}
   npx wrangler secret put DISCORD_STAFF_WEBHOOK   # optional: a webhook in the staff channel, for the audit lines
   ```
   Leave an environment out of `UGS_ENV_IDS` to keep the commands away from it.
3. **Roles** in `wrangler.toml`: `CODE_STAFF_ROLE_IDS` = the Moderator role (development and qa); production
   always needs a role in `ALLOWED_ROLE_IDS` (the Developer). `CLAIM_ENVS` = where `/claim` looks (`production`;
   `qa,production` while a closed beta runs). `CODE_CHANNEL_IDS` / `CLAIM_CHANNEL_IDS` = the channels each command
   works in (staff channel / #rewards; blank = any). Then `npx wrangler deploy`.
4. **Register** with `node register.mjs` as above (all four commands). In Server Settings > Integrations > the app:
   allow `/code` for Developer and Moderator (it is hidden by default); `/claim` is open to everyone.
5. **Module**: deploy the PvE module (`RedeemCode` with campaigns) to each environment first, or claimed codes
   are not held to once per account across a campaign.

Check from Discord: `/code campaigns env:development` answers "No campaigns" (the key and ids work).

## Tests

```
node --test test/*.mjs
```
