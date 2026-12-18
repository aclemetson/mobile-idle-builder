<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- New Telemetry tab in Settings (test builds only). Turn on Gameplay Analytics under Account, tap all three buttons and report anything not green.
- Prestige: the amount on the button must match what you get.
- Close or background the game for a few minutes. Offline pay and research timers should match the real time away.
- Crystal packs: each purchase adds its crystals once.
- Chemistry: streams now flow into the Calorimeter's fire.
