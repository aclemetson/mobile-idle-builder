## What and why

<!-- The problem this solves and the change in one or two paragraphs. Link the issue: Fixes #123 -->

## How it was tested

- [ ] Full EditMode suite passes (`scripts/test-local.ps1` or Test Runner)
- [ ] New or changed behaviour has a test
- [ ] Checked in the Editor or on device (say which)

## Checklist

- [ ] `game_data.json` changes were re-imported and the generated assets are committed
- [ ] Docs in `docs/agents/` updated for any system this changes
- [ ] Scene and asset wiring is committed with the code
- [ ] PR into `release/**`: `docs/what-to-test.md` says what testers should try in this build; `docs/whats-new.md` rewritten if players will notice the change

## Store listing (PRs into `develop` only)

Delete this section for any other target. See "When to review this file" in `docs/store/store-listing.md`.

- [ ] Store descriptions in `docs/store/store-listing.md` still match the release (features, worlds, currencies, ads/IAP); consoles updated if not
- [ ] Screenshots and feature graphic still show the current look
- [ ] New SDK or data type? `docs/runbooks/store-privacy-declarations.md`, `docs/privacy-policy.html` and the Data safety / App Privacy forms updated
- [ ] Store translations re-run after any English listing change
