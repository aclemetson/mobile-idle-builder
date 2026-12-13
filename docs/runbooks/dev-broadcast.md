# Dev broadcast message (#661) and tester wipe

A one-time message that dev builds show the next time the app opens, or within about 5 minutes if it is open. It goes through Remote Config in the
UGS **development** environment (or **qa** for external testers, `environment=qa`), so production builds never see it. Each player sees each message once;
sending a new one makes it unread for everyone (including brand-new players).

## Send a message

From the GitHub Actions tab: **Dev Broadcast > Run workflow**, fill in the title and message. Or:

```
gh workflow run dev-broadcast.yml -f title="Heads up" -f message="New build tonight, please update."
```

Optional inputs:
- `until_utc`: ISO-8601 UTC expiry (e.g. `2026-12-07T00:00:00Z`). After it, nobody sees the message.
- `expires_in_hours`: expiry in hours from now. Ignored when `until_utc` is set.
- `min_version`: only builds at this version or newer show it (e.g. a message about a feature in 0.6.200).
- `environment`: `development` (internal testers, the default) or `qa` (external testers, f6).
- `dry_run`: show the payload and the result, but do not write Remote Config.

The workflow writes `broadcast.id` (the current UTC time, `yyyyMMddTHHmmZ`), `broadcast.title`,
`broadcast.message`, `broadcast.untilUtc` and `broadcast.minVersion` in one Remote Config write. Players pick
it up on their next cold start, or at the next Remote Config poll while playing (`maintenance.pollSeconds`, 5 min),
once no dialogue or prompt is open. A time written as `[2026-12-05 18:00 UTC]` shows in the player's own timezone.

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

## Wipe every internal tester's progress

From Discord (Dev role): `/wipe schedule utc:2026-12-05 18:00 [note]`, 10 minutes to 30 days ahead, or `/wipe cancel`.
Without Discord: `gh workflow run dev-wipe.yml -f at_utc="2026-12-05 18:00"`.

1. Right away: a post in #beta-announcements pings the beta role (each reader sees their local time), and the game
   shows the warning. It replaces the current broadcast. For an OS push too, paste the text from the command's reply
   into a campaign (`push-campaigns.md`).
2. At that time: every dev build replaces its save with a new game (`TesterWipe.cs`). An open game reloads; a closed
   one resets on its next open, also offline. Tournament profile and crystals on the server are cleared by the Cloud
   Code function `ResetMyData` (development only), retried each launch until it works.

Kept: account and sign-in, player name, settings, language, privacy choices. Accounts are never deleted: UGS accounts
are shared with production. The old save stays on the device as `save.before-wipe.json`.

- **Builds from before 2026-12-03 show the warning but do not reset** until they update, so ship a build first.
- A tester who also plays on an older build can be reset twice (older builds drop the save's creation time).
- Cancel only before the time. Cancelling later stops the reset for testers who haven't opened the game since, and a
  phone that saved the schedule and stays offline still resets.
- The Editor, QA and production builds never act on it. To try it in the Editor, run `wipe now` in the dev console
  (back up your save first).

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
