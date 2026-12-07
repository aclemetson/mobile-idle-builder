#!/usr/bin/env python3
"""List assets under Assets/ that nothing the game loads can reach (nightly audit, unused-files night).

Unity links assets by GUID: a scene or prefab stores `guid: <32 hex>` for every material, mesh,
texture or script it uses, and each asset's .meta file holds its own GUID. This script builds that
graph from text files and walks it from the roots the game actually starts from:

  * scenes in ProjectSettings/EditorBuildSettings.asset
  * everything in a Resources/ folder (loaded by path at runtime, e.g. Resources.Load<ItemSO>($"Items/{id}"))
  * StreamingAssets/, ProjectSettings/ and Packages/ references
  * shaders whose `Shader "Name"` appears in code (Shader.Find)
  * any asset path written out in text (USS url("project://database/Assets/..."), JSON, C#)

Whatever is left is a *candidate*, not a verdict: code can still build a path at runtime, and
binary assets (FBX, some .asset files) are not scanned for the GUIDs inside them. A second list
names Resources/ assets whose file name never appears in code or data, which is weaker still,
because Resources paths are often built from IDs.

Standard library only. Usage:
    python3 find_unused_assets.py [--project .] [--json out.json] [--markdown out.md]
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

GUID_RE = re.compile(rb"\b([0-9a-f]{32})\b")
OWN_GUID_RE = re.compile(rb"^guid: ([0-9a-f]{32})", re.MULTILINE)
PATH_RE = re.compile(rb"Assets/[^\"'()\s<>?#]+")
SHADER_NAME_RE = re.compile(rb'^\s*Shader\s+"([^"]+)"', re.MULTILINE)
# UI Toolkit links files by relative path: <Style src="../components.uss" />, @import url("x.uss"), url('../Fonts/x.ttf').
REL_RE = re.compile(rb"""(?:src=|url\()\s*["']([^"'?#)]+)""")

# Never candidates: code, assembly definitions, editor-only content and third-party SDK folders.
SKIP_EXT = {".cs", ".asmdef", ".asmref", ".dll", ".so", ".a", ".aar", ".jar", ".rsp", ".xml",
            ".md", ".txt", ".h", ".m", ".mm", ".java", ".plist", ".bundle", ".framework"}
SKIP_DIRS = {"Editor", "Plugins", "TextMesh Pro", "GoogleSignIn", "LevelPlay", "MobileDependencyResolver",
             "Parse", "Push Notifications", "GeneratedLocalRepo", "SceneDependencyCache", "ExternalDependencyManager",
             "CloudCode", "Screenshots", "Build Profiles"}
# Text-like files we read for references, even when they are also candidates themselves.
TEXT_EXT = {".unity", ".prefab", ".asset", ".mat", ".controller", ".overrideController", ".anim", ".mask",
            ".playable", ".uxml", ".uss", ".tss", ".shadergraph", ".shadersubgraph", ".vfx", ".json",
            ".inputactions", ".cs", ".shader", ".hlsl", ".cginc", ".lighting", ".spriteatlas",
            ".spriteatlasv2", ".signal", ".preset", ".physicMaterial", ".flare", ".renderTexture",
            ".guiskin", ".fontsettings", ".terrainlayer", ".brush", ".mixer", ".meta", ".xml", ".txt"}
MAX_READ = 8 * 1024 * 1024


def read_text(path: Path) -> bytes | None:
    try:
        if path.stat().st_size > MAX_READ:
            return None
        data = path.read_bytes()
    except OSError:
        return None
    return None if b"\x00" in data[:8192] else data


def is_skipped(rel: Path) -> bool:
    return rel.suffix.lower() in SKIP_EXT or any(part in SKIP_DIRS for part in rel.parts[:-1])


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--project", default=".", help="Unity project root (holds Assets/)")
    ap.add_argument("--json", help="write the full result as JSON here")
    ap.add_argument("--markdown", help="write a short Markdown summary here")
    args = ap.parse_args()

    root = Path(args.project).resolve()
    assets = root / "Assets"
    if not assets.is_dir():
        print(f"no Assets/ under {root}", file=sys.stderr)
        return 2

    guid_to_path: dict[str, str] = {}
    files: list[Path] = []
    for meta in assets.rglob("*.meta"):
        target = meta.with_suffix("")
        if not target.is_file():
            continue  # folder meta
        m = OWN_GUID_RE.search(meta.read_bytes()[:4096])
        if m:
            rel = target.relative_to(root).as_posix()
            guid_to_path[m.group(1).decode()] = rel
            files.append(target)
    path_set = set(guid_to_path.values())

    # Edges: file -> assets it names, by GUID or by path. An asset's .meta edges count as the asset's own
    # (model import settings remap materials there).
    edges: dict[str, set[str]] = {}
    code_and_data = bytearray()
    shader_names: dict[str, str] = {}

    def refs_in(data: bytes, own: str | None) -> set[str]:
        out = set()
        if own and own.endswith((".uxml", ".uss", ".tss")):
            base = (root / own).parent
            for raw in REL_RE.findall(data):
                ref = raw.decode(errors="ignore").strip()
                if ref.startswith("project://database/"):
                    ref = ref[len("project://database/"):]
                if ref.startswith("/"):
                    ref = ref[1:]
                cand = (root / ref) if ref.startswith("Assets/") else (base / ref)
                try:
                    p = cand.resolve().relative_to(root).as_posix()
                except ValueError:
                    continue
                if p in path_set and p != own:
                    out.add(p)
        for g in GUID_RE.findall(data):
            p = guid_to_path.get(g.decode())
            if p and p != own:
                out.add(p)
        for raw in PATH_RE.findall(data):
            p = raw.decode(errors="ignore").rstrip(".,;")
            if p in path_set and p != own:
                out.add(p)
        return out

    for f in files:
        rel = f.relative_to(root).as_posix()
        ext = f.suffix.lower()
        refs: set[str] = set()
        if ext in TEXT_EXT:
            data = read_text(f)
            if data is not None:
                refs |= refs_in(data, rel)
                if ext in (".cs", ".json", ".uxml", ".uss"):
                    code_and_data += data + b"\n"
                if ext == ".shader":
                    m = SHADER_NAME_RE.search(data)
                    if m:
                        shader_names[rel] = m.group(1).decode(errors="ignore")
        meta = read_text(Path(str(f) + ".meta"))
        if meta is not None:
            refs |= refs_in(OWN_GUID_RE.sub(b"", meta), rel)
        edges[rel] = refs

    roots: set[str] = set()
    reasons: dict[str, str] = {}

    def add_root(p: str, why: str) -> None:
        if p in path_set and p not in roots:
            roots.add(p)
            reasons[p] = why

    for sub in ("ProjectSettings", "Packages"):
        for f in (root / sub).glob("*"):
            data = read_text(f) if f.is_file() else None
            if data:
                for p in refs_in(data, None):
                    add_root(p, f"{sub}/{f.name}")
    for p in path_set:
        parts = p.split("/")
        if "Resources" in parts[:-1]:
            add_root(p, "Resources/ (loaded by path)")
        elif "StreamingAssets" in parts[:-1]:
            add_root(p, "StreamingAssets/")
        elif "Editor" in parts[:-1] or Path(p).suffix.lower() in (".cs", ".asmdef"):
            add_root(p, "code / editor")
    code_blob = bytes(code_and_data)
    for p, name in shader_names.items():
        if name.encode() in code_blob:
            add_root(p, f'Shader.Find("{name}")')

    # Walk.
    reached = set(roots)
    stack = list(roots)
    while stack:
        cur = stack.pop()
        for nxt in edges.get(cur, ()):
            if nxt not in reached:
                reached.add(nxt)
                stack.append(nxt)

    candidates = []
    for p in sorted(path_set - reached):
        rel = Path(p)
        if is_skipped(rel):
            continue
        size = (root / p).stat().st_size
        referenced_by = sorted(src for src, refs in edges.items() if p in refs)
        candidates.append({"path": p, "bytes": size, "referenced_only_by": referenced_by[:5]})
    candidates.sort(key=lambda c: -c["bytes"])

    weak = []
    for p in sorted(path_set):
        parts = p.split("/")
        if "Resources" not in parts[:-1] or is_skipped(Path(p)):
            continue
        stem = Path(p).stem.encode()
        if len(stem) >= 4 and stem not in code_blob:
            weak.append(p)

    result = {
        "assets_indexed": len(path_set),
        "roots": len(roots),
        "reached": len(reached),
        "unreached_candidates": candidates,
        "resources_name_never_mentioned": weak,
        "notes": [
            "Candidates are unreached from build scenes, Resources/, StreamingAssets/ and settings.",
            "'referenced_only_by' lists unreached files that point at it (a dead cluster).",
            "Binary assets are not scanned for GUIDs; check FBX/binary .asset owners before deleting.",
        ],
    }
    out = json.dumps(result, indent=2)
    if args.json:
        Path(args.json).write_text(out, encoding="utf-8")
    if args.markdown:
        total = sum(c["bytes"] for c in candidates)
        lines = [f"# Unused asset candidates", "",
                 f"{len(candidates)} unreached of {len(path_set)} indexed assets ({total / 1048576:.1f} MiB). "
                 f"{len(weak)} Resources/ assets never named in code or data.", "",
                 "| Asset | KiB | Only referenced by |", "|---|---:|---|"]
        for c in candidates[:200]:
            lines.append(f"| `{c['path']}` | {c['bytes'] // 1024} | {', '.join(c['referenced_only_by']) or '-'} |")
        Path(args.markdown).write_text("\n".join(lines) + "\n", encoding="utf-8")
    if not args.json and not args.markdown:
        print(out)
    else:
        print(f"{len(candidates)} candidates, {len(weak)} weak Resources/ candidates, "
              f"{len(reached)}/{len(path_set)} reached")
    return 0


if __name__ == "__main__":
    sys.exit(main())
