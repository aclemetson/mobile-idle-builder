"""Translations of game data (names, descriptions, dialogue, hints) and UI text: Assets/Resources/Localization/Data/<lang>.json.

    python scripts/localization/game_text.py                      # coverage per language
    python scripts/localization/game_text.py --check              # CI: fails on missing, stale or broken entries
    python scripts/localization/game_text.py --todo es out.json   # {key: English} still to translate
    python scripts/localization/game_text.py --apply es in.json   # {key: translation} -> the table

The English lives only in game_data.json, achievements.json, the season files (Assets/Resources/Seasons,
live-ops/seasons), the UXML files the game loads (`UXML`) and, in code, the
literals passed to `Loc.Ui("...")` and catalogues shown through `Loc.Data`: the literals between `// loc:begin` and
`// loc:end`, or on a line ending in `// loc:text`. The game looks a translation up by its English text
(`Loc.Data`), so the keys here (`item.proton.name`, `dialogue.intro_welcome.1`, `hint.<step>`) only organise the file;
moving a dialogue line breaks nothing, and a text whose English changed shows in English until it is retranslated.
One English text has one translation, listed under the first key that uses it.

A translation must keep the English text's $references, {placeholders} and <tags>. Item codex entries are optional
for now (`OPTIONAL`): reported, never required.
"""
import html
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DATA = ROOT / "Assets" / "Data"
TABLES = ROOT / "Assets" / "Resources" / "Localization" / "Data"
sys.path.insert(0, str(ROOT / "scripts"))
import dialogue_editor   # noqa: E402

OPTIONAL = re.compile(r"^item\..*\.codex$")
PROTECTED = re.compile(r"\$[a-z0-9_]+(?:\.[a-z0-9_]+)+|\{[^{}]*\}|<[^<>]+>")
UXML = ["GameHUD", "LoadingScreen", "SplashScreen"]   # plus the Components they instance
# The game's name, and text that code replaces before anyone sees it ("Entropy: 0", "Net worth: —").
UI_SKIP = re.compile(r"^(quantum foundry|title|description)$|\b0\b|: —$", re.I)
LITERALS = r'"(?:[^"\\]|\\.)*"'
UI_CALL = re.compile(r"Loc\.Ui\(\s*(" + LITERALS + r"(?:\s*\+\s*" + LITERALS + r")*)")
MARKED = re.compile(r"// loc:begin\n(.*?)// loc:end|^([^\n]*)// loc:text$", re.S | re.M)
CONCAT = re.compile(LITERALS + r"(?:\s*\+\s*" + LITERALS + r")*")
# Set in C# by GameDataImporter, not in game_data.json.
MAIN_TUTORIAL_COMPLETE = "Tutorial complete! The Foundry is yours."


def load_game():
    return json.loads((DATA / "game_data.json").read_text(encoding="utf-8"))


def ui_strings():
    """Text in the UXML the game loads, then the literals given to Loc.Ui and the marked catalogues in code."""
    ui = ROOT / "Assets" / "UI"
    files = [ui / f"{n}.uxml" for n in UXML]
    for path in files:
        xml = re.sub(r"<!--.*?-->", "", path.read_text(encoding="utf-8-sig"), flags=re.S)
        for name in re.findall(r'<ui:Instance[^>]*\btemplate="(\w+)"', xml):
            files.append(ui / "Components" / f"{name}.uxml")
        for text in re.findall(r'<[\w:.]+\b[^>]*?\stext="([^"]*)"', xml):
            if not UI_SKIP.search(html.unescape(text)):
                yield html.unescape(text)
    for path in sorted((ROOT / "Assets" / "Scripts").rglob("*.cs")):
        if not {"Tests", "PlayModeTests", "Editor"} & set(path.parts):
            code = path.read_text(encoding="utf-8-sig")
            for call in UI_CALL.findall(code):
                yield "".join(json.loads(part) for part in re.findall(LITERALS, call))
            for block, line in MARKED.findall(code):
                for chain in CONCAT.findall(re.sub(r"//.*", "", block or line)):
                    text = "".join(json.loads(part) for part in re.findall(LITERALS, chain))
                    if re.match(r"[A-Z0-9+]", text):   # not an id ("entropy_echo"), colour or price
                        yield text


def strings(gd=None):
    """Every game-data text the player can see, as {key: English}, each English text once."""
    gd = gd or load_game()
    out, seen = {}, set()

    def add(key, text):
        if text and text.strip() and text not in seen and re.search(r"[A-Za-z]{2}", text):
            assert key not in out, f"duplicate key {key}"
            seen.add(text)
            out[key] = text

    def section(kind, rows, **fields):
        for row in rows or []:
            if "id" in row:
                for name, field in fields.items():
                    add(f"{kind}.{row['id']}.{name}", row.get(field))

    section("item", gd["items"], name="display_name")
    section("building", gd["buildings"], name="display_name", desc="description", obsolete="obsolete_condition")
    for b in gd["buildings"]:
        for i, label in enumerate(b.get("recipe_mode_labels") or []):
            add(f"building.{b['id']}.mode.{i + 1}", label)
    section("field", gd["fields"], name="display_name")
    section("recipe", gd["recipes"], name="display_name", method="method_label")
    section("research", gd["research"], name="display_name", desc="description")
    section("block", gd["research_blocks"], name="name")
    section("world", gd["worlds"], name="display_name")
    section("cycle", gd.get("cycles"), name="display_name")
    section("league", gd["game_config"]["pve"]["leagues"], name="name")
    section("megastructure", gd["megastructure"].get("stages"), name="display_name")
    for wt in [gd.get("world_tasks")] + list(gd.get("more_world_tasks") or []):
        section("task", (wt or {}).get("stages"), name="display_name")
    section("achievement", json.loads((DATA / "achievements.json").read_text(encoding="utf-8"))["achievements"],
            name="displayName", desc="description")
    # Seasons (#642): the build's own and every one Publish Season can send (names and task text go through
    # Loc.Data). A season published later needs a build for its new text; until then it shows in English.
    for folder in (ROOT / "Assets" / "Resources" / "Seasons", ROOT / "live-ops" / "seasons"):
        for path in sorted(folder.glob("*.json")):
            season = json.loads(path.read_text(encoding="utf-8"))
            add(f"season.{season['id']}.name", season.get("name"))
            for task in (season.get("tasks") or []) + (season.get("daily") or []):
                add(f"season.task.{task['id']}", task.get("text"))

    retired = {c["dialogue"] for s in dialogue_editor.build(gd)["sections"] if s["id"] == "retired" for c in s["cards"]}
    for d in gd["dialogues"]:
        if d["id"] in retired:
            continue   # nothing plays it
        for i, line in enumerate(d["lines"], 1):
            add("speaker." + re.sub(r"\W+", "_", line["speaker_name"].lower()), line["speaker_name"])
            add(f"dialogue.{d['id']}.{i}", line["text"])

    def steps(rows):
        for s in rows:
            if "id" not in s:
                continue
            add(f"hint.{s['id']}", s.get("hint"))
            for m in (s.get("on_enter") or {}).get("locked_messages") or []:
                add(f"locked.{s['id']}.{m['trigger_id']}", m.get("message"))

    steps(gd["tutorial_steps"])
    add("tutorial.main.complete", MAIN_TUTORIAL_COMPLETE)
    for wt in gd.get("world_tutorials") or []:
        steps(wt["steps"])
        add(f"tutorial.{wt['id']}.complete", wt.get("completion_message"))
    for text in ui_strings():
        key = slug = "ui." + re.sub(r"\W+", "_", text.lower()).strip("_")[:40]
        n = 2
        while key in out and text not in seen:
            key, n = f"{slug}_{n}", n + 1
        add(key, text)
    section("item", gd["items"], codex="codex_entry")
    return out


def languages():
    return sorted(p.stem for p in TABLES.glob("*.json"))


def read(lang):
    path = TABLES / f"{lang}.json"
    return json.loads(path.read_text(encoding="utf-8"))["entries"] if path.exists() else []


def write(lang, by_src, english, old=()):
    """Writes the table in game order. Entries of `old` whose English changed stay until they are retranslated."""
    rows = [{"key": k, "text": by_src[en], "src": en} for k, en in english.items() if en in by_src]
    done = {r["key"] for r in rows}
    rows += [e for e in old if e["key"] in english and e["key"] not in done]   # stale
    TABLES.mkdir(parents=True, exist_ok=True)
    body = ",\n".join("    " + json.dumps(r, ensure_ascii=False) for r in rows)
    (TABLES / f"{lang}.json").write_text('{\n  "entries": [\n' + body + "\n  ]\n}\n", encoding="utf-8", newline="\n")


def protected(text):
    """What a translation must keep. A plural's words ({0|# item|# items}) are translated, its number is not."""
    return sorted(re.sub(r"^\{(\d+)\|[^|]*\|[^|]*\}$", r"{\1|}", token) for token in PROTECTED.findall(text))


def problems(lang, english=None):
    """(missing, stale, broken): keys without a translation, with one of older English, or with lost placeholders."""
    english = english or strings()
    entries = read(lang)
    by_src = {e["src"]: e["text"] for e in entries}
    old_keys = {e["key"] for e in entries if e["src"] not in set(english.values())}
    missing = [k for k, en in english.items() if en not in by_src and k not in old_keys]
    stale = [k for k, en in english.items() if en not in by_src and k in old_keys]
    broken = [e["key"] for e in entries
              if protected(e["src"]) != protected(e["text"]) or not e["text"].strip()]
    return missing, stale, broken


def apply(lang, translations):
    """Merges {key: translation} into a language's table; returns the keys English does not have."""
    english = strings()
    old = read(lang)
    by_src = {e["src"]: e["text"] for e in old}
    by_src.update({english[k]: t for k, t in translations.items() if k in english})
    write(lang, by_src, english, old)
    return [k for k in translations if k not in english]


def apply_by_source(lang, translations):
    """Merges {English: translation} (the dialogue editor's edits); returns the texts English no longer has."""
    key_of = {en: k for k, en in strings().items()}
    apply(lang, {key_of[src]: t for src, t in translations.items() if src in key_of})
    return [src for src in translations if src not in key_of]


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    args = sys.argv[1:]
    if args[:1] == ["--todo"]:
        english = strings()
        missing, stale, _ = problems(args[1], english)
        todo = {k: english[k] for k in english if k in set(missing + stale)}
        Path(args[2]).write_text(json.dumps(todo, ensure_ascii=False, indent=0), encoding="utf-8")
        print(f"{len(todo)} texts to translate -> {args[2]}")
        return
    if args[:1] == ["--apply"]:
        unknown = apply(args[1], json.loads(Path(args[2]).read_text(encoding="utf-8")))
        if unknown:
            print("! keys English does not have:", ", ".join(unknown))
    english = strings()
    failed = False
    for lang in languages():
        missing, stale, broken = problems(lang, english)
        required = [k for k in missing if not OPTIONAL.match(k)]
        print(f"{lang}: {len(english) - len(missing) - len(stale)}/{len(english)} translated, {len(required)} missing, "
              f"{len(missing) - len(required)} optional left, {len(stale)} stale, {len(broken)} broken")
        for name, keys in (("missing", required), ("stale", stale), ("broken placeholders", broken)):
            if keys:
                failed = True
                print(f"  {name}: {', '.join(keys[:20])}{' ...' if len(keys) > 20 else ''}")
    if failed and "--check" in args:
        sys.exit("Translations are out of date: --todo <lang> lists them, --apply <lang> writes them.")


if __name__ == "__main__":
    main()
