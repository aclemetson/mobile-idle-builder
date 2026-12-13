"""Keeps the game data a build ships in step with the data packs that are live (docs/design/live-ops-game-data.md).

A pack is made on a branch cut from the release tag players run, so its numbers must also reach the branch the
next build comes from. If they don't, that build has a new data hash, gets no pack, and players who update fall
back to the old balance. Two commands, one per environment as a build goes up the chain
(development -> qa -> production):

    python scripts/gamedata_drift.py check  --configs <configs.json> --env <name> [--data <game_data.json>]
                                            [--bases-dir <dir>] [--allow <file>] [--summary <file>]
    python scripts/gamedata_drift.py retire --configs <configs.json> --out <payload.json>
                                            (--keep-data [--data <game_data.json>] | --below <x.y.z>
                                             | --below-minimums)
    python scripts/gamedata_drift.py bases  --configs <configs.json>

--configs is the environment's Remote Config listing (GET .../environments/<env>/configs).

check, before a build for that environment: for every pack in its gamedata.pack pointer, each number the pack
changes is compared with the build's game_data.json.
  carried  the build has the pack's value                                  fine
  lost     the build has the value from before the pack                    FAILS (the tuning would be undone)
  changed  the build has some third value (someone re-tuned it since)      warning
  gone     the entry or path is no longer in the data (content changed)   warning
A lost number that is meant to go back is listed in live-ops/drift_allow.json with a reason. A pointer entry for
this build's own data (a code-only release) keeps applying and isn't checked. The pack file must be in
live-ops/packs/ with the sha256 the pointer names. Live gamedata.overrides are listed as a warning: they apply to
every build, so fold them into game_data.json and empty them when this build goes out.

retire, after the build is out in that environment: writes a payload for scripts/set-remote-config.ps1 with the
pointer minus the packs that build no longer needs (nothing is written when nothing changes).
  --keep-data   drop every entry except the one for this build's data: development and qa, where testers update
  --below       drop entries for builds below this version
  --below-minimums  the same, below the lowest of update.minimum.android / .ios (nothing when either is blank):
                production, run when a new minimum is set, so players who haven't updated keep their tuning until
                they have to update

bases prints the base commit of every pack in the pointer, one per line, for the workflow to fetch.
"""
import json
import math
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gamedata_pack as gpk  # noqa: E402
import gamedata_publish as gpub  # noqa: E402

ALLOW_FILE = gpk.ROOT / "live-ops" / "drift_allow.json"


# ── Reading ─────────────────────────────────────────────────────────────────────────────────────────────────

def pointer_of(values: dict) -> dict:
    """The gamedata.pack pointer from Remote Config values ({} when blank). Raises ValueError when unreadable."""
    raw = values.get("gamedata.pack")
    if isinstance(raw, dict):
        return raw
    if not raw or not str(raw).strip():
        return {}
    try:
        pointer = json.loads(raw)
    except json.JSONDecodeError:
        raise ValueError("the live gamedata.pack is not JSON")
    return pointer if isinstance(pointer, dict) else {}


def pointer_entries(pointer: dict) -> list:
    return [e for e in pointer.get("packs") or [] if isinstance(e, dict)]


def load_allow(path: Path) -> set:
    if not path or not Path(path).exists():
        return set()
    doc = json.loads(Path(path).read_text(encoding="utf-8"))
    out = set()
    for n, a in enumerate(doc.get("allow", [])):
        if not isinstance(a, dict) or not a.get("s") or not a.get("p") or not str(a.get("reason", "")).strip():
            raise ValueError(f"{Path(path).name}: allow[{n}] needs s, p and a reason (and id unless the section "
                             "is game_config or megastructure)")
        out.add((a["s"], a.get("id") or "", a["p"]))
    return out


def value_at(doc: dict, change: dict, spec: dict):
    """The number at a pack change's section, id and path in doc, or None when it isn't there."""
    sec_spec = spec["sections"].get(change.get("s"))
    if sec_spec is None:
        return None
    ident = "" if sec_spec.get("single") else change.get("id")
    entry = gpk.entries(doc, change["s"], sec_spec).get(ident)
    spot = gpk._resolve(entry, change.get("p", ""), spec["list_keys"]) if entry is not None else None
    if spot is None:
        return None
    v = spot[0][spot[1]]
    return v if gpk._is_number(v) else None


def same(a, b) -> bool:
    return a is not None and b is not None and math.isclose(a, b, rel_tol=1e-9, abs_tol=1e-12)


# ── Check ───────────────────────────────────────────────────────────────────────────────────────────────────

def label(c: dict) -> str:
    return gpk._label(c["s"], c.get("id") or "", c["p"])


def compare(pack: dict, base: dict, new: dict, spec: dict, allow: set) -> dict:
    """{'carried': [...], 'lost': [...], 'allowed': [...], 'changed': [...], 'gone': [...]} of label strings."""
    out = {k: [] for k in ("carried", "lost", "allowed", "changed", "gone")}
    for c in pack.get("changes", []):
        now, before = value_at(new, c, spec), value_at(base, c, spec)
        if now is None:
            out["gone"].append(label(c))
        elif same(now, c.get("v")):
            out["carried"].append(label(c))
        elif same(now, before):
            key = (c["s"], c.get("id") or "", c["p"])
            out["allowed" if key in allow else "lost"].append(f"{label(c)}: pack {c.get('v')}, build {now}")
        else:
            out["changed"].append(f"{label(c)}: pack {c.get('v')}, build {now} (was {before})")
    return out


def check(values: dict, env: str, new_raw: bytes, packs_dir: Path, load_base, allow: set, spec: dict):
    """(errors, warnings, lines) for the build's data against the environment's live packs."""
    errors, warnings, lines = [], [], []
    try:
        pointer = pointer_of(values)
    except ValueError as ex:
        return [str(ex)], [], []
    new_hash = gpk.data_hash(new_raw)
    new = gpk.parse_json(new_raw, "game_data.json")
    live = pointer_entries(pointer)
    if not live:
        lines.append(f"{env}: no data packs are live.")
    for e in live:
        name, base_hash = e.get("path", ""), e.get("base", "")
        head = f"{env}: {name} (build {e.get('ref') or base_hash})"
        if base_hash == new_hash:
            lines.append(f"{head}: made for this build's data, so it keeps applying. Not checked.")
            continue
        path = packs_dir / name
        if not name or not path.exists():
            errors.append(f"{head}: the pack isn't in live-ops/packs/ on this branch, so it can't be checked. "
                          "Merge the pack PR into this branch first.")
            continue
        raw = path.read_bytes()
        if e.get("sha256") and gpub.pack_sha256(raw).lower() != str(e["sha256"]).lower():
            errors.append(f"{head}: live-ops/packs/{name} isn't the file that is live (sha256 differs)")
            continue
        pack = json.loads(raw.decode("utf-8"))
        commit = pack.get("baseCommit") or pack.get("baseRef")
        try:
            base = load_base(commit)
        except SystemExit as ex:
            errors.append(f"{head}: {ex}")
            continue
        r = compare(pack, base, new, spec, allow)
        total = len(pack.get("changes", []))
        lines.append(f"{head}: {len(r['carried'])} of {total} number(s) carried"
                     + "".join(f", {len(r[k])} {k}" for k in ("lost", "allowed", "changed", "gone") if r[k]))
        errors += [f"{head}: tuning lost, {x}" for x in r["lost"]]
        warnings += [f"{head}: re-tuned since the pack, {x}" for x in r["changed"]]
        warnings += [f"{head}: no longer in the data, {x}" for x in r["gone"]]
        lines += [f"  allowed back (live-ops/drift_allow.json): {x}" for x in r["allowed"]]
    overrides = values.get("gamedata.overrides")
    if isinstance(overrides, dict):
        overrides = json.dumps(overrides)
    if overrides and str(overrides).strip() not in ("", "{}"):
        try:
            n = sum(len(v) for v in json.loads(overrides).values() if isinstance(v, list))
        except (json.JSONDecodeError, AttributeError):
            n = "?"
        warnings.append(f"{env}: gamedata.overrides holds {n} value(s). They apply to every build, this one "
                        "included: fold them into game_data.json and empty overrides in live-ops/gamedata.json "
                        "when this build goes out.")
    return errors, warnings, lines


# ── Retire ──────────────────────────────────────────────────────────────────────────────────────────────────

def retire(pointer: dict, keep_hash: str = None, below: str = None):
    """(new pointer, dropped entries). keep_hash keeps only that build's entry; below drops builds under it."""
    floor = gpub.version_of(below) if below else None
    kept, dropped = [], []
    for e in pointer_entries(pointer):
        if keep_hash is not None:
            (kept if e.get("base") == keep_hash else dropped).append(e)
        else:
            v = gpub.version_of(e.get("ref"))
            (dropped if floor and v and v < floor else kept).append(e)
    out = dict(pointer)
    out["packs"] = kept
    return out, dropped


# ── CLI ─────────────────────────────────────────────────────────────────────────────────────────────────────

def _base_loader(bases_dir):
    def load(commit):
        if not commit:
            raise SystemExit("the pack names no base commit")
        if bases_dir and (Path(bases_dir) / f"{commit}.json").exists():
            raw = (Path(bases_dir) / f"{commit}.json").read_bytes()
        else:
            raw = gpk.git_show(commit)
        return gpk.parse_json(raw, f"game_data.json at {commit}")
    return load


def main(argv) -> int:
    if len(argv) < 2 or argv[1] not in ("check", "retire", "bases"):
        sys.exit(__doc__)
    args = list(argv[2:])
    if argv[1] == "retire":
        out, below, keep = gpk._opt(args, "--out"), gpk._opt(args, "--below"), "--keep-data" in args
        by_minimums = "--below-minimums" in args
        if not out or [keep, bool(below), by_minimums].count(True) != 1:
            sys.exit("error: retire needs --out and one of --keep-data / --below <x.y.z> / --below-minimums")
        if below and not gpub.version_of(below):
            sys.exit(f"error: --below wants x.y.z, got '{below}'")
    configs = gpk._opt(args, "--configs")
    if not configs:
        sys.exit("error: --configs <file> is required")
    values = gpub.rc_values(json.loads(Path(configs).read_text(encoding="utf-8")))
    data_path = Path(gpk._opt(args, "--data") or gpk.GAME_DATA)

    if argv[1] == "bases":
        for e in pointer_entries(pointer_of(values)):
            path = gpk.PACKS_DIR / e.get("path", "")
            if path.is_file():
                pack = json.loads(path.read_text(encoding="utf-8"))
                if pack.get("baseCommit"):
                    print(pack["baseCommit"])
        return 0

    if argv[1] == "check":
        env = gpk._opt(args, "--env") or "this environment"
        summary = gpk._opt(args, "--summary")
        try:
            allow = load_allow(Path(gpk._opt(args, "--allow") or ALLOW_FILE))
        except ValueError as ex:
            print(f"error: {ex}")
            return 1
        errors, warnings, lines = check(values, env, data_path.read_bytes(), gpk.PACKS_DIR,
                                        _base_loader(gpk._opt(args, "--bases-dir")), allow, gpk.load_fields())
        for x in lines:
            print(x)
        for w in warnings:
            print(f"warning: {w}")
        for e in errors:
            print(f"error: {e}")
        if summary:
            with open(summary, "a", encoding="utf-8") as f:
                f.write(f"### Game data drift: {env}\n\n")
                f.writelines(f"- {x}\n" for x in lines)
                f.writelines(f"- :warning: {w}\n" for w in warnings)
                f.writelines(f"- :x: {e}\n" for e in errors)
                if errors:
                    f.write("\nCarry the pack's numbers into this branch's `Assets/Data/game_data.json` (merge the "
                            "pack's branch here), or list a number in `live-ops/drift_allow.json` with a reason "
                            "if it is meant to go back. live-ops/README.md, \"Keeping builds and packs in step\".\n")
                f.write("\n")
        if errors:
            print(f"{len(errors)} problem(s): this build would undo live tuning in {env}")
            return 1
        print(f"{env}: OK")
        return 0

    if by_minimums:
        floors = [gpub.version_of(values.get(k)) for k in gpub.MINIMUM_KEYS]
        if not all(floors):
            print("Nothing to retire: a platform has no update.minimum, so every build may still be running.")
            return 0
        below = ".".join(map(str, min(floors)))
        print(f"Retiring packs for builds below {below} (the lowest update.minimum).")
    try:
        pointer = pointer_of(values)
    except ValueError as ex:
        print(f"error: {ex}")
        return 1
    new_pointer, dropped = retire(pointer, keep_hash=gpk.data_hash(data_path.read_bytes()) if keep else None,
                                  below=below)
    if not dropped:
        print("Nothing to retire.")
        return 0
    for e in dropped:
        print(f"retire: {e.get('path')} (build {e.get('ref') or e.get('base')})")
    Path(out).write_text(json.dumps({"gamedata.pack": json.dumps(new_pointer, separators=(",", ":"))}, indent=2),
                         encoding="utf-8")
    print(f"wrote {out}: {len(new_pointer['packs'])} pack(s) stay live")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
