<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- A behind-the-scenes build: fixes for rewards and the build pipeline. Nothing new to look for.
- Daily login reward: claim it, including the day that pays entropy, and check the amount shown is what you get, also just after a prestige.
- Placing a building or belt still shows the see-through model and the belt route before you confirm.
