<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- Settings > Account > Sign out: the first sign-in screen should open. Sign in with the same account and your whole save returns.
- Sign out, then use the other account (Apple or Google) or play as guest: a separate game, nothing carried over. Sign back in to the first: still intact.
- Offline, Sign out should refuse and change nothing.
- iPhone: cancel the Apple or Google sheet; it should ask again.
