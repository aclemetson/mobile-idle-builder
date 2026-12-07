# Focus: unused files (Thursday)

`audit-in/unused-assets.json` is the output of `tools/nightly-audit/find_unused_assets.py`: assets under `Assets/`
that nothing reachable from the build scenes, `Resources/`, `StreamingAssets/` or project settings references.
It also lists `Resources/` assets whose name never appears in code or data (weaker evidence).

1. For each candidate, decide **remove**, **keep** (with the reason: loaded by a path built at runtime, used by an
   SDK by name, editor-only tool input, test fixture) or **unsure**. Check code that builds paths
   (`Resources.Load` with interpolated strings, `Shader.Find`, JSON data that names assets), UXML/USS loaded from
   code, and binary owners the script cannot read. Group a dead cluster (a UXML and its USS) as one finding.
2. Outside `Assets/`: scripts in `scripts/` and `tools/` that no workflow, doc or other script mentions; docs that
   describe removed systems; stale task files in `docs/agents/tasks/` for features that shipped.
3. Large files that ship but look like leftovers (big textures under `Resources/`, duplicate fonts).

Every "remove" needs the evidence (what you searched). Never recommend deleting anything under `Plugins/` or an SDK
folder. Media must stay out of the repo outside `Assets/` (CLAUDE.md "Media Stays Local"); flag any you see.
