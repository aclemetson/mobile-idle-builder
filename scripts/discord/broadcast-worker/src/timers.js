// Cron triggers ([triggers] crons in wrangler.toml) -> GitHub workflow dispatches.
// GitHub's own `schedule` trigger is best effort: under load it fires hours late or not at all (the 08:00 UTC
// nightly audit ran 13 h late on 2026-12-07 and never on 2026-12-08; the 20-minute forum sync ran 2-3 times a
// day). Cloudflare's cron triggers are reliable, so the Worker starts these workflows and each keeps its own cron
// only as a backup. Keep every key here in step with wrangler.toml (a test checks).

export const TIMERS = {
  // Nightly audit: scheduled=true makes it a timer run (kill switch, skip-if-unchanged, once per UTC day).
  // alert: a failed dispatch posts to the staff channel, so an expired GITHUB_TOKEN gets noticed.
  '17 8 * * *': [{ workflow: 'nightly-audit.yml', inputs: { scheduled: 'true' }, alert: true }],
  // Discord forum <-> issues sync: idempotent and one pass at a time, so a backup cron run on top does no harm.
  '*/20 * * * *': [{ workflow: 'discord-sync.yml', inputs: {} }],
};

/** The dispatches a cron trigger starts (none for an unknown cron). */
export function dispatchesFor(cron) {
  return TIMERS[cron] || [];
}
