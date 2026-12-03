# /broadcast (#661) and /wipe Discord commands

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

## Tests

```
node --test test/logic.test.mjs
```
