# Feature: Localization system (f7)

**Status:** started 2026-12-02 (schedule had 2027-01-11 to 01-22). PR 1 (core) on `feat/f7-loc-core`: `Loc`
(`Assets/Scripts/Localization/Loc.cs`), Settings language picker, culture-aware `NumberFormat`/`DialogueTokens`, `LocTests`.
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
  Settings gets a Language picker. Changing language re-binds open UI without a restart.
- **Formatting:** `{0}`-style arguments; a small plural form `{n|one text|other text}` (ES/PT/DE/FR need only
  one/other; FR treats 0 as one). Numbers use the language's culture (`7,5`, `6.500`), including
  `DialogueTokens.FormatNumber`/`FormatDuration` and `NumberFormat`, so `$references` stay correct per language.
- **Keys:** game data gets generated keys (`item.<id>.name`, `item.<id>.desc`, `research.<id>.name`, ...,
  `dialogue.<id>.<line>`, `hint.<step id>`, `tutorial.<flow id>.complete`); UXML labels get `ui.<file>.<element>`;
  C# strings get hand-named keys (`hud.prestige.confirm`). Dialogue line keys follow line moves: the apply script
  remaps translations when lines are inserted, deleted or reordered.
- **Pseudo-locale `qps`:** every string accented and 30% longer, wrapped in brackets. Shows clipped text and any
  string that skipped the tables. Dev builds only.
- **Fonts:** confirm the UI fonts (and TMP fallbacks) carry Latin-1 accents (á é í ó ú ñ ü ç ¿ ¡ ß œ).

## PRs

1. **Core:** `Loc` service, table loader, fallback, plurals, culture-aware numbers, language setting + picker,
   pseudo-locale, EditMode tests. Update the launch schedule (f7 started early).
2. **Game data + dialogue:** extraction script `scripts/localization.py` writes `en.json` from game_data.json and
   reports coverage/stale per language; importer stores keys on the SOs; display sites call `Loc`. Dialogue editor
   gains a language switcher (EN | ES side by side), and `apply_dialogue_edits.py` writes `es.json` for changed
   lines (Claude translates; the owner reviews in the editor). First Spanish pass: Physics + Chemistry dialogue,
   hints, item/research/building names.
3. **UXML:** each text label gets a key (extraction script reads the UXML); a binder fills them at runtime and on
   language change.
4. **C# strings:** move player-facing literals (~60 UI files) into the tables; a test fails on new literals assigned
   to `.text`, `ShowNotification` and friends. Spanish for all of it.

## Out of scope

Store listings and screenshots (p4), right-to-left and CJK scripts, voice-over.
