<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- Building panels now update their numbers once a second instead of twice, to keep the game smoother. Open a few buildings and check the panel still feels right.
- Tapping in the panel (pick a recipe, buy an upgrade, empty a buffer) should still update straight away.
- Progress bars in the panel should still fill smoothly.
