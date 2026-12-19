<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- The menu button on the left edge shows its three lines again.
- Look for blank buttons or empty gaps in text. These should show a symbol: the arrow on the dialogue and Watch ad buttons, the hourglass on research and craft timers, the picture in pop-up messages.
- Research: Belt Filters costs 400K (was 1.6M).
- Changing the phone's clock must not add offline pay.
