<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- Android: update over the old version. You should still be signed in with the same save.
- Android: as a guest, Settings > Sign in with Google. Close Google's window once (you stay a guest), then sign in and check your save.
- Pop-ups at launch should come one at a time, never on top of each other.
- Tournament, shop and achievements: look for cut-off text or buttons that are hard to tap.
