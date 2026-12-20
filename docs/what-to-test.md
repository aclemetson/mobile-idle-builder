<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- Android: clear the game's storage (make sure your save is in the cloud first), then choose Sign in with Google on the first screen. Your save should load with only its own fields.
- If quark or electron fields appeared in your Biology world, they should be gone after this update.
- Pop-ups at launch should come one at a time, never on top of each other.
