# Feature: Localization system (f7)

**Status:** done 2026-12-03 (f7, #705 #712); archived 2026-12-29 (audit #1057). Still to do: the other languages in March (p4) and the optional item codex entries. The status below is history.
**Status at the time:** done 2026-12-03 (f7, #705 #712; on develop). History: started 2026-12-02 (schedule had 2027-01-11 to 01-22). PR 1 (core) on `feat/f7-loc-core`: `Loc`
(`Assets/Scripts/Localization/Loc.cs`), Settings language picker, culture-aware `NumberFormat`/`DialogueTokens`, `LocTests`.
PR 2 (game data + dialogue) on `feat/f7-loc-game-data`, 2026-12-03.
PR 3 (menus and buttons) on `feat/f7-loc-menus`, 2026-12-03. PR 4 (the rest of the C# text) on `feat/f8-loc-code`,
2026-12-03. All four are done; what is left is the 217 optional item codex entries and the other languages (p4).
**Size:** L, four PRs (below).
**Required reading:** `architecture.md`, `data-pipeline.md` (Editing surfaces: dialogue editor, game-value
references), `ui-toolkit.md`.

## Decisions (owner, 2026-12-02)

- **Own JSON string tables**, not the Unity Localization package (it needs Addressables, which would change the
  build, CI and the version guard, and its tables are hard for our scripts and the dialogue editor to drive).
- **Spanish is translated alongside English from now on**; the owner reads Spanish and reviews it. PT-BR, DE and FR
  are translated in March (p4) once the UI settles.
- Every dialogue edit made through the editor updates every existing language in the same apply/PR.

## Design

- **Tables:** `Assets/Resources/Localization/<lang>.json` (+ `languages.json`, the picker's list with native names and cultures) (`en`, `es`, later `pt-BR`, `de`, `fr`), one entry per line
  under `entries` (JsonUtility-friendly). English entries are `{"key", "text"}`; other languages are `{"text": "...", "src": "<English it
  was translated from>"}`. When the English changes, the entry is **stale**. A stale or missing entry falls back to
  English (an outdated translation could state the wrong rule or number), and the coverage report lists it; the
  apply script retranslates stale entries in the same PR.
- **Runtime:** `Loc.T(key)` / `Loc.T(key, args)`; language = saved choice, else the device language, else `en`.
  A first launch asks before anything else (`LanguagePrompt`, the same flags as Settings through `LanguageFlags`);
  `clear save` and `clear cloud save` make it ask again. Settings gets a Language picker. Changing language re-binds open UI without a restart.
- **Formatting:** `{0}`-style arguments; a small plural form `{n|one text|other text}` (ES/PT/DE/FR need only
  one/other; FR treats 0 as one). Numbers use the language's culture (`7,5`, `6.500`), including
  `DialogueTokens.FormatNumber`/`FormatDuration` and `NumberFormat`, so `$references` stay correct per language.
- **Game data is looked up by its English text**, not by key: `Loc.Data(english)` reads
  `Resources/Localization/Data/<lang>.json`. `game_data.json` and `achievements.json` stay the only English source, so
  nothing is duplicated in `en.json`, moving a dialogue line needs no remapping, and English changed by remote game data
  shows in English until it is retranslated. The keys in that file (`item.<id>.name`, `dialogue.<id>.<line>`,
  `hint.<step id>`) only organise it.
- **In code:** the lowercase SO fields (`displayName`, `description`) hold the English source, for the importer, ids and
  logs. Anything a player reads uses `DisplayName`, `Description`, ... (`LocTests.UiCode_ShowsTranslatedNames`).
- **UI text works the same way, without keys.** `LocalizedLabels.Bind(root)` translates the text written in a UXML file
  and follows a language change, except where code has since written other text. In C#, write
  `Loc.Ui("Place {0} first", name)`: the first argument must be a literal (or literals joined with `+`), because
  `game_text.py` collects the English from the source. Use a property, not a `const`, for shared messages. Plurals are
  `{0|# item|# items}`. Don't build sentences from pieces ("a " + name): other languages order and gender them differently.
- **C# catalogues** (shop tiers, prestige upgrades, tournament track) keep plain English fields and are shown through
  `Loc.Data`. Put the list between `// loc:begin` and `// loc:end`, or end a single line with `// loc:text`, so
  `game_text.py` collects it. Files `CloudCode/PveModule` also compiles can't call `Loc`: mark them this way too.
- `LocTests.Code_ShowsNoUntranslatedText` fails on English literals given to `.text`, `new Label`, `ShowNotification`
  and friends. End the line with `// loc:dev` if only we ever see it.
- **Pseudo-locale `qps`:** every string accented and 30% longer, wrapped in brackets. Shows clipped text and any
  string that skipped the tables. Dev builds only.
- **Fonts:** confirm the UI fonts (and TMP fallbacks) carry Latin-1 accents (á é í ó ú ñ ü ç ¿ ¡ ß œ).

## PRs

1. **Core:** `Loc` service, table loader, fallback, plurals, culture-aware numbers, language setting + picker,
   pseudo-locale, EditMode tests. Update the launch schedule (f7 started early).
2. **Game data + dialogue:** `scripts/localization/game_text.py` (coverage, `--check` in CI, `--todo`/`--apply` for
   translating), display sites, the language buttons in the dialogue editor, `apply_dialogue_edits.py` writing corrected
   translations back, and Spanish for everything except the 217 item codex entries (optional for now).
   The Spanish hints already name menus (Construir, Investigación, Mundos); PRs 3 and 4 must use the same words.
3. **Menus and buttons:** every UXML label, the first-launch windows, and the code text of the Builder, Research, Recipes,
   belt, placement and removal menus.
4. **The rest of the C# text** (about 60 files): building inspector, Demon, Upgrades, Prestige, Managers, Achievements,
   Worlds, Megastructure, Cyclotron, Tournament, Shop, Settings messages, daily events, notifications, world names in
   `WorldGate`. A test fails on new literals assigned to `.text`, `ShowNotification` and friends.

## Out of scope

Store listings and screenshots (p4), right-to-left and CJK scripts, voice-over.

**Ready for RTL and CJK (#809):** the dialogue reveal (`TextReveal`) already steps in reading order through grapheme clusters and lets the text engine place glyphs, so it needs no change when the first RTL language lands. In joining scripts (Arabic, Syriac, N'Ko, Mongolian) the hidden part only starts at word breaks, so those lines appear word by word and shaping never breaks. Dense scripts can reveal slower with an optional `revealScale` (default 1) on their `languages.json` entry. Mirroring the layout, RTL fonts and the Advanced Text Generator remain the RTL work's job; check the colour-tag hiding with the Advanced Text Generator on when it is enabled.
