<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- Rewarded ads: watch one to the end. The reward should arrive and the game should carry on normally.
- After updating, check that you are still signed in and your progress is there.
- Belts: items should glide smoothly from tile to tile.
- Menus: short lists should not pull past their end.
- Codex: look through the new tabs and tell us about any entry that reads wrong.
