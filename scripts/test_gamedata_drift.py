"""Tests for scripts/gamedata_drift.py. Run: python -m unittest scripts/test_gamedata_drift.py"""
import copy
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gamedata_drift as gd  # noqa: E402
import gamedata_pack as gpk  # noqa: E402
import gamedata_publish as gpub  # noqa: E402
from test_gamedata_pack import BASE  # noqa: E402

SPEC = gpk.load_fields()
BASE_RAW = json.dumps(BASE).encode("utf-8")
BASE_HASH = gpk.data_hash(BASE_RAW)


def tuned(d):
    """The pack's tuning: Proton sells for 12 and the prestige base is 6000."""
    d["items"][0]["base_sell_value"] = 12.0
    d["game_config"]["prestige_base_value"] = 6000
    return d


def make_pack(version=3):
    changes, errors, _ = gpk.diff(BASE, tuned(copy.deepcopy(BASE)), SPEC)
    assert not errors, errors
    return gpk.make_pack(changes, version, BASE_HASH, "build/ios/0.7.12", "c0ffee", "beef")


class Fixture:
    """A packs folder holding one published pack, and the pointer that names it."""

    def __init__(self, pack=None):
        self.dir = tempfile.TemporaryDirectory()
        self.packs = Path(self.dir.name)
        self.pack = pack or make_pack()
        name = gpk.pack_name(self.pack)
        raw = gpk.dump_pack(self.pack).encode("utf-8")
        (self.packs / name).write_bytes(raw)
        self.entry = {"base": BASE_HASH, "version": self.pack["version"], "path": name,
                      "sha256": gpub.pack_sha256(raw), "ref": "build/ios/0.7.12"}

    def values(self, *entries, overrides="{}"):
        return {"gamedata.pack": json.dumps({"bucket": "b", "packs": list(entries) or [self.entry]}),
                "gamedata.overrides": overrides}

    def check(self, new: dict, values=None, allow=frozenset()):
        new_raw = json.dumps(new).encode("utf-8")
        return gd.check(values or self.values(), "development", new_raw, self.packs, lambda c: BASE, set(allow), SPEC)


def next_build(fn=None):
    """The next build's data: the base with new content (a site) and fn's edits."""
    d = copy.deepcopy(BASE)
    d["sites"].append({"id": "site_b", "unlock_cost": 900})
    return fn(d) if fn else d


class CheckTests(unittest.TestCase):
    def setUp(self):
        self.f = Fixture()

    def tearDown(self):
        self.f.dir.cleanup()

    def test_carried_tuning_passes(self):
        errors, warnings, lines = self.f.check(next_build(tuned))
        self.assertEqual(errors, [])
        self.assertEqual(warnings, [])
        self.assertIn("2 of 2 number(s) carried", lines[0])

    def test_lost_tuning_fails_and_names_the_number(self):
        errors, _, _ = self.f.check(next_build())
        self.assertEqual(len(errors), 2)
        self.assertTrue(any("items.proton.base_sell_value: pack 12.0, build 10.0" in e for e in errors), errors)

    def test_allow_list_lets_a_number_go_back(self):
        allow = {("items", "proton", "base_sell_value"), ("game_config", "", "prestige_base_value")}
        errors, _, lines = self.f.check(next_build(), allow=allow)
        self.assertEqual(errors, [])
        self.assertTrue(any("allowed back" in x for x in lines))

    def test_a_third_value_is_a_warning(self):
        def retuned(d):
            tuned(d)
            d["items"][0]["base_sell_value"] = 15.0
            return d
        errors, warnings, _ = self.f.check(next_build(retuned))
        self.assertEqual(errors, [])
        self.assertTrue(any("pack 12.0, build 15.0 (was 10.0)" in w for w in warnings), warnings)

    def test_removed_content_is_a_warning(self):
        def removed(d):
            tuned(d)
            d["items"] = []
            return d
        errors, warnings, _ = self.f.check(next_build(removed))
        self.assertEqual(errors, [])
        self.assertTrue(any("no longer in the data" in w for w in warnings))

    def test_a_pack_for_this_builds_data_is_not_checked(self):
        errors, _, lines = self.f.check(BASE)   # a code-only release: same data, same hash
        self.assertEqual(errors, [])
        self.assertIn("keeps applying", lines[0])

    def test_a_pack_missing_from_the_branch_fails(self):
        entry = dict(self.f.entry, path="gamedata-pack-ffff000011112222-9.json")
        errors, _, _ = self.f.check(next_build(tuned), values=self.f.values(entry))
        self.assertTrue(any("isn't in live-ops/packs/" in e for e in errors), errors)

    def test_a_repo_copy_that_differs_from_the_live_file_fails(self):
        entry = dict(self.f.entry, sha256="0" * 64)
        errors, _, _ = self.f.check(next_build(tuned), values=self.f.values(entry))
        self.assertTrue(any("sha256 differs" in e for e in errors), errors)

    def test_live_overrides_are_a_warning(self):
        values = self.f.values(overrides='{"items":[{"id":"proton","field":"baseSellValue","value":11}]}')
        errors, warnings, _ = self.f.check(next_build(tuned), values=values)
        self.assertEqual(errors, [])
        self.assertTrue(any("gamedata.overrides holds 1 value(s)" in w for w in warnings), warnings)

    def test_no_pointer_is_fine(self):
        errors, warnings, lines = self.f.check(next_build(), values={"gamedata.pack": ""})
        self.assertEqual((errors, warnings), ([], []))
        self.assertIn("no data packs are live", lines[0])

    def test_unreadable_pointer_fails(self):
        errors, _, _ = self.f.check(next_build(), values={"gamedata.pack": "{oops"})
        self.assertEqual(errors, ["the live gamedata.pack is not JSON"])

    def test_floats_compare_with_tolerance(self):
        self.assertTrue(gd.same(0.1 + 0.2, 0.3))
        self.assertFalse(gd.same(0.3, None))


class AllowFileTests(unittest.TestCase):
    def test_repo_allow_file_loads(self):
        self.assertIsInstance(gd.load_allow(gd.ALLOW_FILE), set)

    def test_entry_needs_a_reason(self):
        with tempfile.TemporaryDirectory() as d:
            p = Path(d) / "allow.json"
            p.write_text(json.dumps({"allow": [{"s": "items", "id": "proton", "p": "base_sell_value"}]}))
            with self.assertRaises(ValueError):
                gd.load_allow(p)
            p.write_text(json.dumps({"allow": [{"s": "items", "id": "proton", "p": "base_sell_value",
                                                "reason": "price goes back with the new Proton recipe"}]}))
            self.assertEqual(gd.load_allow(p), {("items", "proton", "base_sell_value")})


class RetireTests(unittest.TestCase):
    ENTRIES = [{"base": "old", "ref": "build/ios/0.6.400"}, {"base": "mid", "ref": "build/android/0.7.3"},
               {"base": "now", "ref": "build/ios/0.7.12"}, {"base": "odd", "ref": "c0ffee"}]

    def test_keep_data_keeps_only_this_builds_entry(self):
        pointer, dropped = gd.retire({"bucket": "b", "packs": self.ENTRIES}, keep_hash="now")
        self.assertEqual([e["base"] for e in pointer["packs"]], ["now"])
        self.assertEqual(pointer["bucket"], "b")
        self.assertEqual(len(dropped), 3)

    def test_below_drops_only_older_builds_and_keeps_unknown_versions(self):
        pointer, dropped = gd.retire({"packs": self.ENTRIES}, below="0.7.0")
        self.assertEqual([e["base"] for e in pointer["packs"]], ["mid", "now", "odd"])
        self.assertEqual([e["base"] for e in dropped], ["old"])

    def test_retire_command_writes_a_payload_only_when_something_goes(self):
        with tempfile.TemporaryDirectory() as d:
            d = Path(d)
            configs, out = d / "configs.json", d / "payload.json"
            pointer = {"bucket": "b", "packs": self.ENTRIES}
            configs.write_text(json.dumps({"configs": [{"type": "settings", "value": [
                {"key": "gamedata.pack", "type": "string", "value": json.dumps(pointer)}]}]}))
            self.assertEqual(gd.main(["x", "retire", "--configs", str(configs), "--out", str(out),
                                      "--below", "0.5.0"]), 0)
            self.assertFalse(out.exists())
            self.assertEqual(gd.main(["x", "retire", "--configs", str(configs), "--out", str(out),
                                      "--below", "0.7.5"]), 0)
            written = json.loads(json.loads(out.read_text())["gamedata.pack"])
            self.assertEqual([e["base"] for e in written["packs"]], ["now", "odd"])

    def test_below_minimums_uses_the_lowest_and_needs_both(self):
        with tempfile.TemporaryDirectory() as d:
            d = Path(d)
            configs, out = d / "configs.json", d / "payload.json"

            def run(android, ios):
                if out.exists():
                    out.unlink()
                configs.write_text(json.dumps({"configs": [{"type": "settings", "value": [
                    {"key": "gamedata.pack", "type": "string", "value": json.dumps({"packs": self.ENTRIES})},
                    {"key": "update.minimum.android", "type": "string", "value": android},
                    {"key": "update.minimum.ios", "type": "string", "value": ios}]}]}))
                self.assertEqual(gd.main(["x", "retire", "--configs", str(configs), "--out", str(out),
                                          "--below-minimums"]), 0)
                return [e["base"] for e in json.loads(json.loads(out.read_text())["gamedata.pack"])["packs"]] \
                    if out.exists() else None

            self.assertIsNone(run("0.7.5", ""))                       # iOS has no minimum: keep everything
            self.assertEqual(run("0.7.5", "0.7.0"), ["mid", "now", "odd"])   # lowest is 0.7.0
            self.assertEqual(run("0.7.5", "0.7.10"), ["now", "odd"])

    def test_retire_needs_exactly_one_mode(self):
        with self.assertRaises(SystemExit):
            gd.main(["x", "retire", "--configs", "c.json", "--out", "o.json"])


class CheckCommandTests(unittest.TestCase):
    def test_end_to_end_against_the_repo_data_with_no_packs_live(self):
        with tempfile.TemporaryDirectory() as d:
            configs, summary = Path(d) / "configs.json", Path(d) / "summary.md"
            configs.write_text(json.dumps({"configs": [{"type": "settings", "value": []}]}))
            rc = gd.main(["x", "check", "--configs", str(configs), "--env", "qa", "--summary", str(summary)])
            self.assertEqual(rc, 0)
            self.assertIn("Game data drift: qa", summary.read_text(encoding="utf-8"))


if __name__ == "__main__":
    unittest.main()
