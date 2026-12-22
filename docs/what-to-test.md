<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- New milestones in Achievements > Progression: make set amounts of items like Water, ATP or Fish for crystals. Each comes in 5 stages; claim one and the next appears. Tell us if any feels too slow or too quick, and on which day you finished it.
- Play as normal; the build still reports load time, frame rate, heat and battery if you allowed analytics.
