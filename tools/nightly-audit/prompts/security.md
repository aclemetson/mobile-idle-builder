# Focus: security (Monday)

CodeQL and secret scanning already cover textbook flaws; their open alerts, if any, are in `audit-in/codeql-alerts.json`.
Triage those first (real, or false positive and why). Then spend most of the run on what no scanner understands:
the game's trust boundaries.

- **Client-trusted economy.** Where does the client decide currency, crystals, prestige, tournament scores or
  rewards that a server should decide? Which values come from the save file and are used without bounds checks?
  (Server-held crystals sit behind `economy.enabled`; check both paths.)
- **Cloud Code and UGS.** Inputs the Cloud Code module accepts without validation, missing ownership checks, rate
  limits, replay of redeem codes or tournament submissions, anything that trusts a client timestamp.
- **IAP and ads.** Receipt validation, reward granting before confirmation, rewarded-ad callbacks that can be
  replayed, the ad-free entitlement.
- **Remote Config and feature flags.** What happens with a malformed or missing value; kill-switch fail-open paths.
- **Secrets and data.** Keys, tokens or personal data in code, logs (`GameLogger`), analytics events or save files;
  `Debug.Log` of auth tokens; dev console commands reachable in a release build.
- **CI.** Workflows: untrusted input in `run:` steps, secrets reaching the self-hosted runner, unpinned actions.

This report goes to a private staff channel, not a public issue, so be specific about exploit paths.
