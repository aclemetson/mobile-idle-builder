<!--
  Tester notes for the NEXT build: what to try, one "- " point per line, most important first. CI sends this text with
  every test build to TestFlight ("What to Test"), Google Play internal and QA testing, and the Discord beta post.
  Rewrite it in every PR into release/** that changes the game; PR Tests warns when a PR forgets. Plain text. Keep it
  under 450 characters: Google Play allows 500 with the build line, and the rest is cut. Never name features that are
  switched off on phones. Blank = the player notes (docs/whats-new.md) are sent instead. See scripts/whats_new.py.
  Each "- " point is also an item on the testers' checklist page (studio site /testers/, read at the build's tag), so
  write each one as something a tester can try and answer Works / Problem.
-->
- Settings > Support > Tester page opens a page for your build: try the checklist and send it.
- Report a bug (QA builds) opens the bug form on that page: send a short test report.
- Recipes panel and building recipe picker: ingredient tables show icon, name, Have or In, Need, with nothing cut off.
