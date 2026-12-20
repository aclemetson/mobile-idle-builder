<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- iPhone/iPad: Sign in with Apple should work as before, with the same save.
- iPhone/iPad: in iOS Settings, stop using Apple Account with this game, then reopen it. It should ask you to sign in; Apple brings your save back.
- Android: clear storage (save in the cloud first), then Sign in with Google on the first screen. Your save loads with only its own fields.
- Stray quark or electron fields in Biology should be gone.
