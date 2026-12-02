<!--
  Player-facing notes for the NEXT release (#502). When integration merges into release/**, CI publishes
  this text to Remote Config (whatsnew.notes, with the build's version as whatsnew.version) and every player
  on that build or newer sees it once. Rewrite it in the integration -> release PR; leave it unchanged for a
  hotfix and nobody sees the same notes twice. Plain text, one "- " point per line (the game font has no bullet glyph), under 1,200 characters.
  HTML comments like this one are stripped. See scripts/whats_new.py.
-->
- Walls past Silicon now need prestige shop levels before their research opens. The Research panel says which (for example Catalysis V for ATP), and the wall research itself costs far less.
- Every world starts on a 14x14 area and grows with its own Grid Expansion research. Locked edges stay hidden until you open them.
- Mines run at the pace their items are worth: Chemistry extractors, ore and organic harvesters and the Uranium mine are slower, and the Metallurgy and Engineering delivery goals are smaller to match.
- The Chemistry tutorial layout moved to fit the new start area.
