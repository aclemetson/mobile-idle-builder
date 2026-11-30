# Dev broadcast message (#661)

A one-time message that dev builds show the next time the app opens. It goes through Remote Config in the
UGS **development** environment, so production builds never see it. Each player sees each message once;
sending a new one makes it unread for everyone (including brand-new players).

## Send a message

From the GitHub Actions tab: **Dev Broadcast > Run workflow**, fill in the title and message. Or:

```
gh workflow run dev-broadcast.yml -f title="Heads up" -f message="New build tonight, please update."
```

Optional inputs:
- `until_utc`: ISO-8601 UTC expiry (e.g. `2026-12-07T00:00:00Z`). After it, nobody sees the message.
- `min_version`: only builds at this version or newer show it (e.g. a message about a feature in 0.6.200).

The workflow writes `broadcast.id` (the current UTC time, `yyyyMMddTHHmmZ`), `broadcast.title`,
`broadcast.message`, `broadcast.untilUtc` and `broadcast.minVersion` in one Remote Config write. Players pick
it up on their next cold start. A running session does not re-check.

Locally (same logic, `scripts/send-broadcast.ps1`), with `UGS_SERVICE_KEY_ID`, `UGS_SERVICE_SECRET`,
`UGS_PROJECT_ID` and `UGS_ENV_ID_DEVELOPMENT` set in the shell:

```
./scripts/send-broadcast.ps1 -Title "Heads up" -Message "Testing" -ExpiresInHours 2
./scripts/send-broadcast.ps1 -Message "Testing" -DryRun   # show the payload only
./scripts/send-broadcast.ps1 -Clear
```

From Discord (once set up, see `scripts/discord/broadcast-worker/README.md`):
`/broadcast send message:... [title] [hours] [min_version]` or `/broadcast clear`. Only the Dev role can
run it; the result posts to the dev channel (`DISCORD_DEV_WEBHOOK`).

## Clear a message

Run the workflow with **clear** ticked. It blanks the message, so players who haven't seen it yet won't.

## Manual fallback (no GitHub)

Unity Cloud dashboard > Remote Config > **development** environment:
1. Edit `broadcast.title` and `broadcast.message`.
2. Set `broadcast.id` to a newer timestamp than the current one (same `yyyyMMddTHHmmZ` format; ids compare as
   strings, so an older or differently formatted id may never show).
3. Publish.

## How it works

- `Broadcast.ShouldShow` (pure, `BroadcastTests`) decides; `HudChromeSubController.MaybeShowBroadcast` shows it
  after the save loads.
- The save keeps one string, `lastSeenBroadcastId`, updated when the player taps OK.
- Notices on the same launch (What's new, game-data notice, broadcast) queue in `NoticeQueue` and show in turn.
- Telemetry: `broadcast_shown` with `broadcast_id` (only when analytics is on). The UGS Analytics dashboard
  needs that event schema added before it accepts the event.
