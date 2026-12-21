<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- Building panels were redrawn in a faster way. Open several buildings and check every tab looks right: cards, buttons, the highlighted recipe, upgrade prices (greyed when you can't afford them), maxed upgrades.
- Pick a different recipe or buy an upgrade with the panel open: the highlight and card should update straight away.
- Progress bars in the panel should fill smoothly from the left.
