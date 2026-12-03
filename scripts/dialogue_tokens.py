"""$id.property references in dialogue and hints: the Python mirror of Assets/Scripts/UI/DialogueTokens.cs.

Used by scripts/dialogue_editor.py (the editor's autocomplete list and preview) and
scripts/apply_dialogue_edits.py (refuses unknown references). Keep the rules and formats in step with the C#;
`python scripts/dialogue_tokens.py` runs the shared format cases.

    $helium_4.value   $helium_4.time   $nucleosynthesis.cost   $recipe.electrolysis.time
"""
import math
import re

PATTERN = re.compile(r"\$(?:(item|recipe|research|building|field|step)\.)?([a-z0-9_]+)\.([a-z]+)")
KIND_ORDER = ["item", "research", "building", "recipe", "field", "step"]
PROPS = {
    "item": {"name": "display name", "value": "sell value (entropy)"},
    "research": {"name": "display name", "cost": "research cost (entropy)", "time": "research time"},
    "building": {"name": "display name", "cost": "placement cost (entropy)", "power": "power draw (eV)",
                 "output": "power output (eV)"},
    "recipe": {"name": "display name", "time": "craft time"},
    "field": {"name": "display name", "cost": "first purchase cost (entropy)", "growth": "price multiplier per purchase"},
    "step": {"reward": "entropy the tutorial step grants"},
}


def compact(v):
    """NumberFormat.Compact."""
    v = float(v)
    if math.isnan(v) or v < 0.05:
        return "0"
    if v < 10:
        return f"{round(v):,}" if abs(v - round(v)) < 1e-9 else f"{v:.1f}"
    if v < 10_000:
        return f"{int(math.floor(v + 0.5)):,}"
    for limit, div, suffix, fmt in ((1e6, 1e3, "K", ".1f"), (1e9, 1e6, "M", ".2f"), (1e12, 1e9, "B", ".2f"),
                                    (1e15, 1e12, "T", ".2f")):
        if v < limit:
            return f"{v / div:{fmt}}{suffix}"
    if math.isinf(v):
        return "∞"
    exp = math.floor(math.log10(v))
    sup = str.maketrans("-0123456789", "⁻⁰¹²³⁴⁵⁶⁷⁸⁹")
    return f"{v / 10 ** exp:.2f}×10{str(exp).translate(sup)}"


def number(v):
    """DialogueTokens.FormatNumber: exact (one decimal at most) below 10,000, then compact."""
    v = float(v or 0)
    if math.isnan(v) or v < 0:
        v = 0.0
    if v >= 10_000:
        return compact(v)
    r = math.floor(v * 10 + 0.5) / 10
    return f"{round(r):,}" if abs(r - round(r)) < 1e-9 else f"{r:,.1f}"


def duration(seconds):
    """DialogueTokens.FormatDuration."""
    seconds = max(0.0, float(seconds))
    if seconds < 60:
        r = round(seconds, 1)
        return (f"{round(r)}" if abs(r - round(r)) < 1e-9 else f"{r:.1f}") + "s"
    s = round(seconds)
    if s < 3600:
        return f"{s // 60}m" if s % 60 == 0 else f"{s // 60}m {s % 60:02d}s"
    m = (s + 30) // 60
    return f"{m // 60}h" if m % 60 == 0 else f"{m // 60}h {m % 60:02d}m"


def catalog(gd):
    """{kind: {id: {property: formatted value}}} from game_data.json, plus display names for labels."""
    out = {k: {} for k in KIND_ORDER}
    for x in gd["items"]:
        out["item"][x["id"]] = {"name": x.get("display_name", x["id"]), "value": number(x.get("base_sell_value", 0))}
    for x in gd["research"]:
        out["research"][x["id"]] = {"name": x.get("display_name", x["id"]),
                                    "cost": number(x.get("cost_base_currency", 0)),
                                    "time": duration(x.get("duration_seconds", 0))}
    for x in gd["buildings"]:
        out["building"][x["id"]] = {"name": x.get("display_name", x["id"]), "cost": number(x.get("entropy_cost", 0)),
                                    "power": number(x.get("base_power_cost_ev", 0)),
                                    "output": number(x.get("base_output_ev", 0))}
    for x in gd["fields"]:
        if x.get("purchase_cost_base") is not None:
            out["field"][x["id"]] = {"name": x.get("display_name", x["id"]), "cost": number(x["purchase_cost_base"]),
                                     "growth": number(x.get("purchase_cost_multiplier", 1))}
        else:
            out["field"][x["id"]] = {"name": x.get("display_name", x["id"])}
    steps = list(gd.get("tutorial_steps") or []) + [s for w in gd.get("world_tutorials") or [] for s in w["steps"]]
    for s in steps:
        if s.get("reward_entropy"):
            out["step"].setdefault(s["id"], {"reward": number(s["reward_entropy"])})
    for x in gd["recipes"]:
        out["recipe"][x["id"]] = {"name": x.get("display_name", x["id"]), "time": duration(x.get("base_craft_time", 0))}
    return out


def lookup(cat, kind, id_, prop):
    return (cat.get(kind) or {}).get(id_, {}).get(prop)


def resolve_match(cat, m):
    kind, id_, prop = m.group(1), m.group(2), m.group(3)
    if kind:
        return lookup(cat, kind, id_, prop)
    for k in KIND_ORDER:
        v = lookup(cat, k, id_, prop)
        if v is not None:
            return v
    return None


def resolve(cat, text):
    return PATTERN.sub(lambda m: resolve_match(cat, m) or m.group(0), text)


def unresolved(cat, text):
    return [m.group(0) for m in PATTERN.finditer(text) if resolve_match(cat, m) is None]


def self_check():
    cases = {0: "0s", 2.5: "2.5s", 10: "10s", 59.96: "60s", 90: "1m 30s", 120: "2m", 3660: "1h 01m", 7200: "2h"}
    for s, want in cases.items():
        assert duration(s) == want, (s, duration(s), want)
    for v, want in {0: "0", 2.5: "2.5", 12.5: "12.5", 40: "40", 6500: "6,500", 12345: "12.3K", 2.02e9: "2.02B"}.items():
        assert number(v) == want, (v, number(v), want)
    print("dialogue_tokens: format cases match DialogueTokensTests")


if __name__ == "__main__":
    self_check()
