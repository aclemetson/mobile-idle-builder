"""Apply edits saved from the Dialogue editor (docs/dialogue-editor.html) to Assets/Data/game_data.json.

    python scripts/apply_dialogue_edits.py saved.json                      # preview the changes
    python scripts/apply_dialogue_edits.py saved.json --apply              # write them
    python scripts/apply_dialogue_edits.py saved.json --apply --changed-out changed.json

saved.json is the editor's `edits/working` document (Claude reads it from the artifact's database with
ArtifactData). It holds only what changed: `dialogues` maps a dialogue id to its full new line list, `hints` maps
"<scope>/<step id>" to the new hint text (scope is `tutorial_steps` or `world_tutorials/<tutorial id>`).

Each edited dialogue is rewritten in place in the file's own layout for that dialogue (expanded or one line per
line), so the diff shows only what changed. Afterwards re-run `python scripts/dialogue_editor.py` and the Unity
"Import Game Data" step so the DialogueSO assets match.

Translations: `translations` maps a language to {English text: translation} for the lines the owner corrected in the
editor; they are written to that language's table. Every English line this changes then needs translating in the same
PR: `python scripts/localization/game_text.py --todo <lang> out.json` lists them, `--apply <lang> in.json` writes them
(`--check` runs in CI). `--changed-out` writes the changed English strings to a JSON file.
"""
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from gamedata_edit import GameData, _scan_close, style_of   # noqa: E402
from dialogue_editor import languages                       # noqa: E402
import dialogue_tokens                                      # noqa: E402
sys.path.insert(0, str(Path(__file__).resolve().parent / "localization"))
import game_text                                            # noqa: E402

LINE_KEYS = ["speaker_name", "text", "portrait_path", "pause_game", "highlight_target", "action"]


def fmt_dialogue(o, compact, ascii_):
    """Serialise one dialogue object the way game_data.json lays it out (4-space object indent)."""
    dump = lambda v: json.dumps(v, ensure_ascii=ascii_)   # noqa: E731
    if not compact:
        s = json.dumps(o, indent=2, ensure_ascii=ascii_)
        return "\n".join("    " + l for l in s.split("\n"))
    out = ["    {"]
    keys = list(o.keys())
    for k in keys:
        end = "," if k != keys[-1] else ""
        if k == "lines":
            body = ",\n".join("        { " + ", ".join(f"{dump(a)}: {dump(b)}" for a, b in l.items()) + " }" for l in o[k])
            out.append(f'      "lines": [\n{body}\n      ]{end}')
        else:
            out.append(f"      {dump(k)}: {dump(o[k])}{end}")
    out.append("    }")
    return "\n".join(out)


def dialogue_spans(g):
    """id -> (start of line, end index, object, compact?, ascii?) for every dialogue."""
    out = {}
    for j, k in g._spans("dialogues"):
        span = g.text[j:k + 1]
        o = json.loads(span)
        start = g.text.rfind("\n", 0, j) + 1
        compact = '"lines": [\n        { "' in span
        out[o["id"]] = (start, k + 1, o, compact, style_of(span))
    return out


def clean_lines(lines):
    out = []
    for l in lines:
        row = {key: l.get(key, "" if key != "pause_game" else False) for key in LINE_KEYS}
        row["pause_game"] = bool(row["pause_game"])
        row["portrait_path"] = row["portrait_path"] or "TODO"
        for key in LINE_KEYS:
            if key != "pause_game":
                row[key] = str(row[key])
        out.append(row)
    return out


def step_span(g, scope, step_id):
    """Text span of a tutorial step object inside tutorial_steps or one world tutorial."""
    if scope == "tutorial_steps":
        lo, hi = g._section("tutorial_steps")
    elif scope.startswith("world_tutorials/"):
        lo, hi = g._section("world_tutorials")
        tid = scope.split("/", 1)[1]
        t = g.text.index(f'"id": {json.dumps(tid)}', lo, hi)
        lo, hi = t, _scan_close(g.text, g.text.rfind("{", lo, t))
    else:
        raise KeyError(scope)
    i = g.text.index(f'"id": {json.dumps(step_id)}', lo, hi)
    j = g.text.rfind("{", lo, i)
    return j, _scan_close(g.text, j)


def set_hint(g, scope, step_id, value):
    j, k = step_span(g, scope, step_id)
    span = g.text[j:k + 1]
    m = re.search(r'"hint": ("(?:[^"\\]|\\.)*")', span)
    if not m:
        raise KeyError(f"{scope}/{step_id} has no hint")
    old = json.loads(m.group(1))
    new = span[:m.start(1)] + json.dumps(value, ensure_ascii=style_of(span)) + span[m.end(1):]
    assert json.loads(new).get("hint") == value
    g.text = g.text[:j] + new + g.text[k + 1:]
    return old


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    if not args:
        sys.exit(__doc__)
    saved = json.loads(Path(args[0]).read_text(encoding="utf-8"))
    apply = "--apply" in sys.argv
    changed_out = sys.argv[sys.argv.index("--changed-out") + 1] if "--changed-out" in sys.argv else None
    g = GameData()
    spans = dialogue_spans(g)
    cat = dialogue_tokens.catalog(json.loads(g.text))
    report, changed, errors = [], {}, []

    edits = {}
    for did, lines in (saved.get("dialogues") or {}).items():
        if did not in spans:
            errors.append(f"! unknown dialogue {did}: skipped")
            continue
        lines = clean_lines(lines)
        if not lines or any(not l["text"].strip() for l in lines):
            errors.append(f"! {did} has an empty line: skipped")
            continue
        bad = [t for l in lines for t in dialogue_tokens.unresolved(cat, l["text"])]
        if bad:
            errors.append(f"! {did} has unknown references {bad}: skipped")
            continue
        old = spans[did][2]["lines"]
        if lines == old:
            continue
        edits[did] = lines
        for i in range(max(len(lines), len(old))):
            a = old[i] if i < len(old) else None
            b = lines[i] if i < len(lines) else None
            if a == b:
                continue
            if b is None:
                report.append(f"- {did}[{i + 1}] removed: {a['text']!r}")
                continue
            if a is None:
                report.append(f"+ {did}[{i + 1}] {b['text']!r}")
            else:
                for key in LINE_KEYS:
                    if a[key] != b[key]:
                        report.append(f"~ {did}[{i + 1}].{key}: {a[key]!r} -> {b[key]!r}")
            if a is None or a["text"] != b["text"]:
                changed[f"dialogue.{did}.{i + 1}"] = b["text"]
        if len(lines) != len(old):
            report.append(f"  ({did}: {len(old)} -> {len(lines)} lines; later line keys shift)")

    hint_edits = {}
    for key, value in (saved.get("hints") or {}).items():
        scope, step_id = key.rsplit("/", 1)
        try:
            j, k = step_span(g, scope, step_id)
        except (KeyError, ValueError):
            errors.append(f"! unknown step {key}: skipped")
            continue
        old = json.loads(g.text[j:k + 1]).get("hint")
        bad = dialogue_tokens.unresolved(cat, value)
        if bad:
            errors.append(f"! hint {key} has unknown references {bad}: skipped")
        elif old is None:
            errors.append(f"! step {key} has no hint field: skipped")
        elif old != value:
            hint_edits[key] = value
            report.append(f"~ hint {key}: {old!r} -> {value!r}")
            changed[f"hint.{step_id}"] = value

    # JSON text in the saved document, because database field names cannot hold whole sentences.
    translated = saved.get("translations") or {}
    if isinstance(translated, str):
        translated = json.loads(translated)
    for lang, rows in translated.items():
        for src, text in rows.items():
            report.append(f"~ {lang}: {src!r} -> {text!r}")

    print("\n".join(report) or "no changes")
    if errors:
        print("\n".join(errors))
    others = [l for l in languages() if l != "en"]
    if changed:
        print(f"\n{len(changed)} English strings changed.")
        print(f"Translations to update for: {', '.join(others)} (scripts/localization/game_text.py --todo)")
    if changed_out:
        Path(changed_out).write_text(json.dumps(changed, indent=2, ensure_ascii=False), encoding="utf-8")
    if not apply:
        print("\npreview only; add --apply to write")
        return

    # Rewrite dialogues from the end of the file backwards so earlier offsets stay valid.
    for did in sorted(edits, key=lambda d: spans[d][0], reverse=True):
        start, end, o, compact, ascii_ = spans[did]
        assert fmt_dialogue(o, compact, ascii_) == g.text[start:end], f"{did}: unexpected layout, not rewritten"
        o = dict(o)
        o["lines"] = edits[did]
        g.text = g.text[:start] + fmt_dialogue(o, compact, ascii_) + g.text[end:]
    for key, value in hint_edits.items():
        scope, step_id = key.rsplit("/", 1)
        set_hint(g, scope, step_id, value)
    g.save()
    for lang, rows in translated.items():
        for src in game_text.apply_by_source(lang, rows):
            print(f"! {lang}: the English of this translation changed, retranslate it: {src!r}")
    print(f"\napplied to {Path(g.path).name}; now run scripts/dialogue_editor.py and Import Game Data")


if __name__ == "__main__":
    main()
