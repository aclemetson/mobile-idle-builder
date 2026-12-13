<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- Settings > Privacy: turn Gameplay analytics off, then on. The game should carry on normally either way.
- Close the game for a while and come back. Check the welcome-back income looks right.
- Loading screen: the game should always start, even in airplane mode or on a slow connection.
- After updating, check you are still signed in and your progress is there.
