<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
-->
- Play as you normally do. If you allowed analytics, this build reports how the game runs on your phone: load time, frame rate, memory, heat and battery. It helps us find slow phones before launch.
- Tell us if your phone gets hot, the game stutters, or it takes long to load, and which phone you have.
