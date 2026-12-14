<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- New engine version: nothing should look different. Tell us if anything does.
- Prestige currency is now Higgs Bosons (new symbol: a ball on a hat). Check the top bar, Prestige window and shops.
- Start from closed: it should open to your save, still signed in.
- Watch a rewarded ad and buy something small: both should finish normally.
- Close the game fully, then tap a notification: it should open the game.
