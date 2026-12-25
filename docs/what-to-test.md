<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- The tutorial is shorter: 3 reading-only steps are gone. On a fresh install (or after /wipe), play to the first hydrogen and tell us anything that still feels like reading instead of doing.
- The "Stay in the loop?" notification card now comes right after your first hydrogen loop (about 10 minutes in), not at the end of the tutorial. Check it shows once and doesn't get in the way.
