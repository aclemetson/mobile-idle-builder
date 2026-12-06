"""Builds and checks live-ops game data packs (#764, docs/design/live-ops-game-data.md).

A pack holds the game_data.json numbers that differ from one release build's data, and nothing else. The game
applies a pack only when the pack's `base` equals the build's data hash (#765), so a pack never reaches a
build it wasn't made for.

Make the change in Assets/Data/game_data.json the usual way (rebalance_curve.py, stack_recipes.py, wall_gates.py
...) on a branch cut from the release tag players run, then:

    python scripts/gamedata_pack.py build --base <git ref> --version <n>
    python scripts/gamedata_pack.py validate [pack ...]          (default: every pack in live-ops/packs/)
    python scripts/gamedata_pack.py apply <pack> --base <git ref> --out <file>
    python scripts/gamedata_pack.py hash [file | --ref <git ref>]

--base takes a git ref (a release tag such as build/ios/0.6.312); --base-file takes a game_data.json path
instead. build refuses anything but number changes on the fields in live-ops/pack_fields.json: ids added or
removed, a changed name, reference, list order or text, a field outside the list, a value out of range, or a
value moved between 0 and non-zero. Numbers it writes are complete against the base, never against an older pack.
"""
import base64
import copy
import hashlib
import json
import math
import re
import subprocess
import sys
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
GAME_DATA = ROOT / "Assets" / "Data" / "game_data.json"
GAME_DATA_GIT_PATH = "Assets/Data/game_data.json"
FIELDS_FILE = ROOT / "live-ops" / "pack_fields.json"
PACKS_DIR = ROOT / "live-ops" / "packs"
HASH_CASES = ROOT / "live-ops" / "testdata" / "data_hash_cases.json"

FORMAT = 1
MAX_PACK_BYTES = 1_000_000
WARN_RATIO = 10.0
_BOM = b"\xef\xbb\xbf"
_INDEX = re.compile(r"\[[^\]]*\]")


# ── Data hash (must match the game's GameConfigSO.dataHash, #765) ───────────────────────────────────────────

def data_hash(raw: bytes) -> str:
    """sha256 of game_data.json with a leading BOM removed and CRLF turned into LF, first 16 hex characters.

    The normalising keeps a Windows checkout (autocrlf) and the Linux build host on the same hash. The C# side
    must give the same answers for live-ops/testdata/data_hash_cases.json."""
    if raw.startswith(_BOM):
        raw = raw[len(_BOM):]
    raw = raw.replace(b"\r\n", b"\n")
    return hashlib.sha256(raw).hexdigest()[:16]


# ── Loading ─────────────────────────────────────────────────────────────────────────────────────────────────

def git_show(ref: str, path: str = GAME_DATA_GIT_PATH) -> bytes:
    try:
        return subprocess.run(["git", "show", f"{ref}:{path}"], cwd=ROOT, check=True,
                              capture_output=True).stdout
    except (OSError, subprocess.CalledProcessError) as ex:
        err = getattr(ex, "stderr", b"") or b""
        raise SystemExit(f"error: can't read {path} at '{ref}': {err.decode(errors='replace').strip() or ex}")


def git_commit(ref: str = "HEAD") -> str:
    """Full commit sha of a ref, or '' when it can't be resolved (a --base-file base)."""
    try:
        return subprocess.run(["git", "rev-parse", "--verify", f"{ref}^{{commit}}"], cwd=ROOT, check=True,
                              capture_output=True, text=True).stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        return ""


def parse_json(raw: bytes, where: str):
    try:
        return json.loads(raw.decode("utf-8-sig"))
    except (UnicodeDecodeError, json.JSONDecodeError) as ex:
        raise SystemExit(f"error: {where} is not valid JSON: {ex}")


def load_fields(path: Path = FIELDS_FILE) -> dict:
    spec = json.loads(path.read_text(encoding="utf-8"))
    if spec.get("format") != FORMAT:
        raise SystemExit(f"error: {path.name} format {spec.get('format')} (expected {FORMAT})")
    return spec


# ── Flattening ──────────────────────────────────────────────────────────────────────────────────────────────

def _is_number(v) -> bool:
    return isinstance(v, (int, float)) and not isinstance(v, bool)


def _strip_comments(o):
    if isinstance(o, dict):
        return {k: _strip_comments(v) for k, v in o.items() if not k.startswith("_")}
    if isinstance(o, list):
        return [_strip_comments(v) for v in o]
    return o


def _list_key(name: str, item, position: int, list_keys: dict):
    key = list_keys.get(name)
    if key == "#" or key is None or not isinstance(item, dict) or key not in item:
        return str(position)
    return str(item[key])


def flatten(entry, list_keys: dict, prefix: str = "", out: dict = None, errors: list = None) -> dict:
    """Every number in an entry by path, e.g. 'inputs[up_quark].quantity', 'upgrade_levels[3].output_rate'."""
    out = {} if out is None else out
    if isinstance(entry, dict):
        for k, v in entry.items():
            if k.startswith("_"):
                continue
            path = f"{prefix}.{k}" if prefix else k
            if isinstance(v, list):
                seen = set()
                for i, item in enumerate(v):
                    key = _list_key(k, item, i, list_keys)
                    if key in seen and errors is not None:
                        errors.append(f"{prefix or '(entry)'}: list '{k}' has two entries keyed '{key}'")
                    seen.add(key)
                    flatten(item, list_keys, f"{path}[{key}]", out, errors)
            else:
                flatten(v, list_keys, path, out, errors)
    elif _is_number(entry):
        out[prefix] = entry
    return out


def shape(entry):
    """The entry with every number blanked out: anything else that differs is a structural change."""
    if isinstance(entry, dict):
        return {k: shape(v) for k, v in entry.items() if not k.startswith("_")}
    if isinstance(entry, list):
        return [shape(v) for v in entry]
    if _is_number(entry):
        return "#"
    return entry


def pattern(path: str) -> str:
    return _INDEX.sub("[]", path)


def entries(doc: dict, section: str, spec: dict) -> dict:
    """id -> entry. A single-object section (game_config, megastructure) is one entry with id ''."""
    value = doc.get(section)
    if spec.get("single"):
        return {"": value if isinstance(value, dict) else {}}
    return {e.get("id"): e for e in (value or []) if isinstance(e, dict)}


def _label(section: str, ident: str, path: str) -> str:
    return f"{section}{'.' + ident if ident else ''}.{path}"


# ── Rules ───────────────────────────────────────────────────────────────────────────────────────────────────

def check_value(label: str, rule: dict, old, new) -> list:
    errors = []
    if not _is_number(new) or not math.isfinite(new):
        return [f"{label}: value must be a finite number"]
    if rule.get("int") and not float(new).is_integer():
        errors.append(f"{label}: {new} must be a whole number")
    lowest = rule.get("min", 0)
    if new < lowest:
        errors.append(f"{label}: {new} is below {lowest}")
    elif rule.get("positive") and new <= 0:
        errors.append(f"{label}: {new} must be above 0")
    if old is not None and (old == 0) != (new == 0):
        errors.append(f"{label}: {old} -> {new} moves between 0 and non-zero (0 means 'off'; that needs a build)")
    return errors


def ratio_warning(label: str, old, new):
    if not old or not new or (old < 0) != (new < 0):
        return None
    r = new / old
    if r > WARN_RATIO or r < 1 / WARN_RATIO:
        return f"{label}: {old} -> {new} (x{r:.3g})"
    return None


# ── Diff ────────────────────────────────────────────────────────────────────────────────────────────────────

def diff(base: dict, new: dict, spec: dict):
    """(changes, errors, warnings) for new against base. Changes are pack entries {s, id?, p, v}."""
    changes, errors, warnings = [], [], []
    list_keys = spec["list_keys"]
    sections = spec["sections"]

    for key in sorted(set(base) | set(new)):
        if key.startswith("_") or key in sections:
            continue
        if _strip_comments(base.get(key)) != _strip_comments(new.get(key)):
            errors.append(f"'{key}' changed: packs carry numbers in {', '.join(sorted(sections))} only "
                          "(text, tutorials, dialogue and new content need a build)")

    for section, sec_spec in sections.items():
        rules = sec_spec["paths"]
        old_entries, new_entries = entries(base, section, sec_spec), entries(new, section, sec_spec)
        added, removed = set(new_entries) - set(old_entries), set(old_entries) - set(new_entries)
        for ident in sorted(map(str, added)):
            errors.append(f"{section}: '{ident}' was added (new content needs a build)")
        for ident in sorted(map(str, removed)):
            errors.append(f"{section}: '{ident}' was removed (that needs a build)")

        for ident in [i for i in old_entries if i in new_entries]:
            old_e, new_e = old_entries[ident], new_entries[ident]
            if shape(old_e) != shape(new_e):
                errors.append(f"{_label(section, ident, '')[:-1]}: something other than a number changed "
                              "(a name, reference, flag or list order)")
                continue
            old_n = flatten(old_e, list_keys, errors=errors)
            new_n = flatten(new_e, list_keys)
            for path in sorted(old_n):
                old, val = old_n[path], new_n.get(path)
                if val is None or old == val:
                    continue
                label = _label(section, ident, path)
                rule = rules.get(pattern(path))
                if rule is None:
                    errors.append(f"{label}: {old} -> {val}, but this field can't be changed by a pack "
                                  "(live-ops/pack_fields.json)")
                    continue
                errors.extend(check_value(label, rule, old, val))
                w = ratio_warning(label, old, val)
                if w:
                    warnings.append(w)
                change = {"s": section, "p": path, "v": val}
                if not sec_spec.get("single"):
                    change = {"s": section, "id": ident, "p": path, "v": val}
                changes.append(change)
    return changes, errors, warnings


# ── Pack ────────────────────────────────────────────────────────────────────────────────────────────────────

def make_pack(changes: list, version: int, base_hash: str, base_ref: str, base_commit: str,
              source_commit: str, now: datetime = None) -> dict:
    now = now or datetime.now(timezone.utc)
    return {
        "format": FORMAT,
        "version": version,
        "base": base_hash,
        "baseRef": base_ref,
        "baseCommit": base_commit,
        "sourceCommit": source_commit,
        "createdUtc": now.strftime("%Y-%m-%dT%H:%M:%SZ"),
        "changes": changes,
    }


def pack_name(pack: dict) -> str:
    return f"gamedata-pack-{pack['base']}-{pack['version']}.json"


def dump_pack(pack: dict) -> str:
    """One change per line: small to download, readable in a PR diff."""
    head = {k: v for k, v in pack.items() if k != "changes"}
    lines = [json.dumps(c, ensure_ascii=False, separators=(",", ":")) for c in pack["changes"]]
    body = json.dumps(head, ensure_ascii=False, indent=2)[:-2]
    return body + ',\n  "changes": [\n    ' + ",\n    ".join(lines) + ("\n  ]\n}\n" if lines else "]\n}\n")


def _resolve(entry, path: str, list_keys: dict):
    """(container, key) holding the number at path, or None."""
    parts = re.findall(r"([^.\[\]]+)((?:\[[^\]]*\])?)", path)
    cur = entry
    for i, (name, index) in enumerate(parts):
        last = i == len(parts) - 1
        if not isinstance(cur, dict) or name not in cur:
            return None
        if not index:
            if last:
                return (cur, name)
            cur = cur[name]
            continue
        key = index[1:-1]
        lst = cur[name]
        if not isinstance(lst, list):
            return None
        pos = next((j for j, item in enumerate(lst) if _list_key(name, item, j, list_keys) == key), None)
        if pos is None:
            return None
        if last:
            return (lst, pos)
        cur = lst[pos]
    return None


def validate_pack(pack, base: dict, base_hash: str, spec: dict) -> list:
    """Errors for a pack read from disk, checked against the base data it names."""
    if not isinstance(pack, dict):
        return ["pack must be a JSON object"]
    errors = []
    if pack.get("format") != FORMAT:
        errors.append(f"format must be {FORMAT}")
    if not isinstance(pack.get("version"), int) or isinstance(pack.get("version"), bool) or pack["version"] < 1:
        errors.append("version must be a positive integer")
    if pack.get("base") != base_hash:
        errors.append(f"base {pack.get('base')} doesn't match the base data ({base_hash})")
    changes = pack.get("changes")
    if not isinstance(changes, list):
        return errors + ["changes must be a list"]

    list_keys, sections = spec["list_keys"], spec["sections"]
    seen = set()
    for n, c in enumerate(changes):
        where = f"changes[{n}]"
        if not isinstance(c, dict):
            errors.append(f"{where} must be an object")
            continue
        section = c.get("s")
        sec_spec = sections.get(section)
        if sec_spec is None:
            errors.append(f"{where}: section '{section}' can't be changed by a pack")
            continue
        single = bool(sec_spec.get("single"))
        extra = set(c) - ({"s", "p", "v"} if single else {"s", "id", "p", "v"})
        if extra:
            errors.append(f"{where}: unknown key(s) {', '.join(sorted(extra))}")
        ident = "" if single else c.get("id")
        path = c.get("p")
        label = _label(section, ident, str(path))
        rule = sec_spec["paths"].get(pattern(str(path)))
        if rule is None:
            errors.append(f"{label}: field can't be changed by a pack")
            continue
        entry = entries(base, section, sec_spec).get(ident)
        spot = _resolve(entry, path, list_keys) if entry is not None else None
        if spot is None:
            errors.append(f"{label}: not in the base data")
            continue
        old = spot[0][spot[1]]
        if not _is_number(old):
            errors.append(f"{label}: the base value isn't a number")
            continue
        errors.extend(check_value(label, rule, old, c.get("v")))
        if (section, ident, path) in seen:
            errors.append(f"{label}: changed twice")
        seen.add((section, ident, path))
    size = len(dump_pack(pack).encode("utf-8")) if not errors else 0
    if size > MAX_PACK_BYTES:
        errors.append(f"pack is {size} bytes (max {MAX_PACK_BYTES})")
    return errors


def apply_pack(base: dict, pack: dict, spec: dict) -> dict:
    """base with the pack's numbers written in (for the economy checks and the round-trip test)."""
    out = copy.deepcopy(base)
    sections = spec["sections"]
    for c in pack["changes"]:
        sec_spec = sections[c["s"]]
        ident = "" if sec_spec.get("single") else c["id"]
        entry = entries(out, c["s"], sec_spec)[ident]
        container, key = _resolve(entry, c["p"], spec["list_keys"])
        container[key] = c["v"]
    return out


# ── CLI ─────────────────────────────────────────────────────────────────────────────────────────────────────

def _opt(args: list, name: str):
    if name in args:
        i = args.index(name)
        if i + 1 >= len(args):
            raise SystemExit(f"error: {name} needs a value")
        val = args[i + 1]
        del args[i:i + 2]
        return val
    return None


def _base_from(args: list, fallback_ref: str = None):
    ref, path = _opt(args, "--base"), _opt(args, "--base-file")
    if path:
        return Path(path).read_bytes(), path
    ref = ref or fallback_ref
    if not ref:
        raise SystemExit("error: give --base <git ref> or --base-file <game_data.json>")
    return git_show(ref), ref


def _is_file_base(where: str) -> bool:
    return where.endswith(".json")


def cmd_build(args: list) -> int:
    version = _opt(args, "--version")
    data_path = Path(_opt(args, "--data") or GAME_DATA)
    out_dir = Path(_opt(args, "--out") or PACKS_DIR)
    allow_empty = "--allow-empty" in args
    base_raw, base_ref = _base_from(args)
    if not version or not version.isdigit() or int(version) < 1:
        raise SystemExit("error: --version <n> (a positive whole number) is required")
    spec = load_fields()
    base = parse_json(base_raw, base_ref)
    new = parse_json(data_path.read_bytes(), str(data_path))

    changes, errors, warnings = diff(base, new, spec)
    for w in warnings:
        print(f"warning: large change {w}")
    if errors:
        for e in errors:
            print(f"error: {e}")
        print(f"{len(errors)} error(s): no pack written")
        return 1
    if not changes and not allow_empty:
        print("no numbers differ from the base: no pack written (--allow-empty to write one anyway)")
        return 1

    base_commit = "" if _is_file_base(base_ref) else git_commit(base_ref)
    pack = make_pack(changes, int(version), data_hash(base_raw), base_ref, base_commit, git_commit())
    left, left_errors, _ = diff(apply_pack(base, pack, spec), new, spec)
    if left or left_errors:
        print("error: applying the pack to the base does not give the new data (bug in gamedata_pack.py)")
        return 1
    problems = validate_pack(pack, base, pack["base"], spec)
    if problems:
        for e in problems:
            print(f"error: {e}")
        return 1

    out_dir.mkdir(parents=True, exist_ok=True)
    out = out_dir / pack_name(pack)
    if out.exists():
        print(f"error: {out.name} already exists; pack names are never reused (raise --version)")
        return 1
    out.write_text(dump_pack(pack), encoding="utf-8", newline="\n")
    counts = {}
    for c in changes:
        counts[c["s"]] = counts.get(c["s"], 0) + 1
    summary = ", ".join(f"{n} {s}" for s, n in sorted(counts.items())) or "none"
    print(f"wrote {out} ({len(changes)} change(s): {summary}; base {pack['base']} = {base_ref})")
    return 0


def cmd_validate(args: list) -> int:
    base_override = _opt(args, "--base"), _opt(args, "--base-file")
    paths = [Path(a) for a in args] or sorted(PACKS_DIR.glob("gamedata-pack-*.json"))
    if not paths:
        print(f"no packs in {PACKS_DIR}")
        return 0
    spec = load_fields()
    failed = 0
    for path in paths:
        try:
            pack = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, json.JSONDecodeError) as ex:
            print(f"error: {path}: {ex}")
            failed += 1
            continue
        if base_override[1]:
            base_raw, where = Path(base_override[1]).read_bytes(), base_override[1]
        else:
            ref = base_override[0] or (isinstance(pack, dict) and (pack.get("baseCommit") or pack.get("baseRef")))
            if not ref:
                print(f"error: {path.name}: no baseRef; give --base or --base-file")
                failed += 1
                continue
            base_raw, where = git_show(ref), ref
        errors = validate_pack(pack, parse_json(base_raw, where), data_hash(base_raw), spec)
        if isinstance(pack, dict) and not errors and path.name != pack_name(pack):
            errors.append(f"file name should be {pack_name(pack)}")
        if errors:
            failed += 1
            for e in errors:
                print(f"error: {path.name}: {e}")
        else:
            print(f"{path.name}: OK ({len(pack['changes'])} change(s), base {pack['base']} = {where})")
    return 1 if failed else 0


def cmd_apply(args: list) -> int:
    out = _opt(args, "--out")
    base_raw, where = _base_from(args)
    if len(args) != 1 or not out:
        raise SystemExit("usage: gamedata_pack.py apply <pack> --base <ref> --out <file>")
    spec = load_fields()
    pack = json.loads(Path(args[0]).read_text(encoding="utf-8"))
    base = parse_json(base_raw, where)
    errors = validate_pack(pack, base, data_hash(base_raw), spec)
    if errors:
        for e in errors:
            print(f"error: {e}")
        return 1
    Path(out).write_text(json.dumps(apply_pack(base, pack, spec), ensure_ascii=False, indent=2) + "\n",
                         encoding="utf-8", newline="\n")
    print(f"wrote {out} ({where} + {len(pack['changes'])} change(s))")
    return 0


def cmd_hash(args: list) -> int:
    ref = _opt(args, "--ref")
    raw = git_show(ref) if ref else Path(args[0] if args else GAME_DATA).read_bytes()
    print(data_hash(raw))
    return 0


def hash_cases() -> list:
    """Shared cases for the C# data hash (#765): same bytes, same answer."""
    samples = [
        ("lf", b'{\n  "a": 1\n}\n'),
        ("crlf", b'{\r\n  "a": 1\r\n}\r\n'),
        ("bom_crlf", _BOM + b'{\r\n  "a": 1\r\n}\r\n'),
        ("lone_cr_kept", b'{"a":\r1}'),
        ("utf8_text", '{"name": "Protón ✦"}\n'.encode("utf-8")),
        ("empty", b""),
    ]
    return [{"name": n, "base64": base64.b64encode(b).decode("ascii"), "hash": data_hash(b)} for n, b in samples]


def main(argv) -> int:
    if len(argv) < 2 or argv[1] not in ("build", "validate", "apply", "hash", "hash-cases"):
        sys.exit(__doc__)
    args = list(argv[2:])
    if argv[1] == "hash-cases":
        HASH_CASES.parent.mkdir(parents=True, exist_ok=True)
        HASH_CASES.write_text(json.dumps({"_comment": "Written by gamedata_pack.py hash-cases. The game's data hash "
                                          "(#765) must give these answers.", "cases": hash_cases()}, indent=2) + "\n",
                              encoding="utf-8", newline="\n")
        print(f"wrote {HASH_CASES}")
        return 0
    return {"build": cmd_build, "validate": cmd_validate, "apply": cmd_apply, "hash": cmd_hash}[argv[1]](args)


if __name__ == "__main__":
    sys.exit(main(sys.argv))
