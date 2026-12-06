"""Tests for scripts/gamedata_pack.py (#764). Run: python -m unittest scripts/test_gamedata_pack.py"""
import base64
import copy
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gamedata_pack as gp  # noqa: E402

SPEC = gp.load_fields()

BASE = {
    "_meta": {"version": "x"},
    "game_config": {"prestige_base_value": 5000, "belt_items_per_tile": 2, "starting_entropy": 250,
                    "pve": {"run_hours": 24}},
    "items": [{"id": "proton", "item_id": 4, "base_sell_value": 10.0, "isotope_sell_multiplier": 1.0}],
    "research": [{"id": "fusion_i", "cost_base_currency": 400, "cost_prestige_currency": 0,
                  "duration_seconds": 60, "deliveries": [{"item": "proton", "quantity": 20}]}],
    "recipes": [{"id": "proton", "recipe_id": 4, "display_name": "Proton", "base_craft_time": 5.0,
                 "manual_craft_time": 0.0, "output_quantity": 1,
                 "inputs": [{"item": "up_quark", "quantity": 2}, {"item": "down_quark", "quantity": 1}]}],
    "buildings": [{"id": "harvester", "entropy_cost": 100, "base_output_ev": 0.0,
                   "upgrade_levels": [{"level": 2, "cost_base_currency": 500, "output_rate": 2.0},
                                      {"level": 3, "cost_base_currency": 2000, "output_rate": 4.0}]}],
    "managers": [{"id": "mgr", "star_costs": [0, 20, 40]}],
    "megastructure": {"id": "dyson", "stages": [{"id": "s1", "costs": [{"item": "node", "quantity": 10}],
                                                 "reward_value": 0.1}]},
    "dialogues": [{"id": "intro", "text": "Hello"}],
}


def edited(**changes):
    d = copy.deepcopy(BASE)
    for fn in changes.values():
        fn(d)
    return d


class DataHashTests(unittest.TestCase):
    def test_line_endings_and_bom_do_not_change_the_hash(self):
        lf = b'{\n  "a": 1\n}\n'
        self.assertEqual(gp.data_hash(lf), gp.data_hash(lf.replace(b"\n", b"\r\n")))
        self.assertEqual(gp.data_hash(lf), gp.data_hash(b"\xef\xbb\xbf" + lf))
        self.assertEqual(len(gp.data_hash(lf)), 16)

    def test_content_changes_the_hash(self):
        self.assertNotEqual(gp.data_hash(b'{"a":1}'), gp.data_hash(b'{"a":2}'))

    def test_shared_cases_file_matches(self):
        cases = json.loads(gp.HASH_CASES.read_text(encoding="utf-8"))["cases"]
        self.assertGreaterEqual(len(cases), 5)
        for c in cases:
            with self.subTest(c["name"]):
                self.assertEqual(gp.data_hash(base64.b64decode(c["base64"])), c["hash"])


class DiffTests(unittest.TestCase):
    def diff(self, new):
        return gp.diff(BASE, new, SPEC)

    def test_no_change_gives_no_changes(self):
        changes, errors, _ = self.diff(copy.deepcopy(BASE))
        self.assertEqual(changes, [])
        self.assertEqual(errors, [])

    def test_allowed_numbers_become_changes(self):
        new = edited(
            a=lambda d: d["recipes"][0].update(base_craft_time=4.0),
            b=lambda d: d["recipes"][0]["inputs"][0].update(quantity=3),
            c=lambda d: d["buildings"][0]["upgrade_levels"][1].update(cost_base_currency=2500),
            e=lambda d: d["game_config"].update(prestige_base_value=6000),
            f=lambda d: d["managers"][0]["star_costs"].__setitem__(2, 50),
            g=lambda d: d["megastructure"]["stages"][0]["costs"][0].update(quantity=12),
        )
        changes, errors, _ = self.diff(new)
        self.assertEqual(errors, [])
        got = {(c["s"], c.get("id"), c["p"]): c["v"] for c in changes}
        self.assertEqual(got, {
            ("recipes", "proton", "base_craft_time"): 4.0,
            ("recipes", "proton", "inputs[up_quark].quantity"): 3,
            ("buildings", "harvester", "upgrade_levels[3].cost_base_currency"): 2500,
            ("game_config", None, "prestige_base_value"): 6000,
            ("managers", "mgr", "star_costs[2]"): 50,
            ("megastructure", None, "stages[s1].costs[node].quantity"): 12,
        })

    def test_field_outside_the_list_is_refused(self):
        _, errors, _ = self.diff(edited(a=lambda d: d["game_config"].update(belt_items_per_tile=3)))
        self.assertTrue(any("belt_items_per_tile" in e and "can't be changed" in e for e in errors), errors)

    def test_server_owned_config_is_refused(self):
        _, errors, _ = self.diff(edited(a=lambda d: d["game_config"]["pve"].update(run_hours=12)))
        self.assertTrue(any("pve.run_hours" in e for e in errors), errors)

    def test_text_and_references_are_refused(self):
        _, errors, _ = self.diff(edited(a=lambda d: d["recipes"][0].update(display_name="Protons")))
        self.assertTrue(any("other than a number" in e for e in errors), errors)
        _, errors, _ = self.diff(edited(a=lambda d: d["recipes"][0]["inputs"][0].update(item="strange")))
        self.assertTrue(errors)

    def test_other_sections_are_refused(self):
        _, errors, _ = self.diff(edited(a=lambda d: d["dialogues"][0].update(text="Hi")))
        self.assertTrue(any("'dialogues' changed" in e for e in errors), errors)

    def test_comments_are_ignored(self):
        changes, errors, _ = self.diff(edited(a=lambda d: d["recipes"][0].update(_comment="note"),
                                              b=lambda d: d.update(_new_note="x")))
        self.assertEqual((changes, errors), ([], []))

    def test_added_and_removed_entries_are_refused(self):
        _, errors, _ = self.diff(edited(a=lambda d: d["items"].append({"id": "neutron", "base_sell_value": 1})))
        self.assertTrue(any("'neutron' was added" in e for e in errors), errors)
        _, errors, _ = self.diff(edited(a=lambda d: d["research"].clear()))
        self.assertTrue(any("'fusion_i' was removed" in e for e in errors), errors)

    def test_list_reorder_is_refused(self):
        _, errors, _ = self.diff(edited(a=lambda d: d["recipes"][0]["inputs"].reverse()))
        self.assertTrue(errors)

    def test_zero_flip_is_refused(self):
        _, errors, _ = self.diff(edited(a=lambda d: d["recipes"][0].update(manual_craft_time=2.0)))
        self.assertTrue(any("between 0 and non-zero" in e for e in errors), errors)
        _, errors, _ = self.diff(edited(a=lambda d: d["research"][0].update(cost_base_currency=0)))
        self.assertTrue(errors)

    def test_ranges(self):
        for fn, text in [
            (lambda d: d["recipes"][0]["inputs"][0].update(quantity=2.5), "whole number"),
            (lambda d: d["items"][0].update(base_sell_value=-3), "below 0"),
            (lambda d: d["recipes"][0].update(base_craft_time=float("nan")), "finite"),
        ]:
            _, errors, _ = self.diff(edited(a=fn))
            self.assertTrue(any(text in e for e in errors), (text, errors))

    def test_large_change_warns_but_passes(self):
        changes, errors, warnings = self.diff(edited(a=lambda d: d["items"][0].update(base_sell_value=500.0)))
        self.assertEqual(errors, [])
        self.assertEqual(len(changes), 1)
        self.assertEqual(len(warnings), 1)

    def test_int_and_float_spellings_are_equal(self):
        changes, errors, _ = self.diff(edited(a=lambda d: d["game_config"].update(prestige_base_value=5000.0)))
        self.assertEqual((changes, errors), ([], []))


class PackTests(unittest.TestCase):
    def make(self, new, version=1):
        changes, errors, _ = gp.diff(BASE, new, SPEC)
        self.assertEqual(errors, [])
        return gp.make_pack(changes, version, "abcdabcdabcdabcd", "build/ios/0.6.312", "c0ffee", "beef")

    def test_apply_round_trips(self):
        new = edited(a=lambda d: d["recipes"][0]["inputs"][1].update(quantity=4),
                     b=lambda d: d["buildings"][0]["upgrade_levels"][0].update(output_rate=2.5))
        pack = self.make(new)
        self.assertEqual(gp.apply_pack(BASE, pack, SPEC), new)

    def test_validate_accepts_a_built_pack(self):
        pack = self.make(edited(a=lambda d: d["research"][0].update(duration_seconds=90)))
        self.assertEqual(gp.validate_pack(pack, BASE, "abcdabcdabcdabcd", SPEC), [])

    def test_validate_refuses_another_base(self):
        pack = self.make(edited(a=lambda d: d["research"][0].update(duration_seconds=90)))
        errors = gp.validate_pack(pack, BASE, "0000000000000000", SPEC)
        self.assertTrue(any("doesn't match" in e for e in errors), errors)

    def test_validate_refuses_hand_edits(self):
        pack = self.make(edited(a=lambda d: d["research"][0].update(duration_seconds=90)))
        bad = copy.deepcopy(pack)
        bad["changes"].append({"s": "dialogues", "id": "intro", "p": "x", "v": 1})
        bad["changes"].append({"s": "items", "id": "ghost", "p": "base_sell_value", "v": 1})
        bad["changes"].append({"s": "recipes", "id": "proton", "p": "inputs[strange].quantity", "v": 1})
        bad["changes"].append({"s": "research", "id": "fusion_i", "p": "duration_seconds", "v": 30})
        bad["changes"].append({"s": "game_config", "p": "belt_items_per_tile", "v": 3})
        errors = gp.validate_pack(bad, BASE, "abcdabcdabcdabcd", SPEC)
        for text in ["'dialogues'", "items.ghost", "inputs[strange]", "changed twice", "belt_items_per_tile"]:
            self.assertTrue(any(text in e for e in errors), (text, errors))

    def test_dump_is_valid_json_one_change_per_line(self):
        pack = self.make(edited(a=lambda d: d["items"][0].update(base_sell_value=11.0),
                                b=lambda d: d["research"][0].update(duration_seconds=70)))
        text = gp.dump_pack(pack)
        self.assertEqual(json.loads(text), pack)
        self.assertEqual(sum(1 for line in text.splitlines() if line.strip().startswith('{"s"')), 2)
        empty = gp.make_pack([], 1, "abcdabcdabcdabcd", "r", "", "")
        self.assertEqual(json.loads(gp.dump_pack(empty)), empty)

    def test_name_carries_base_and_version(self):
        pack = self.make(edited(a=lambda d: d["items"][0].update(base_sell_value=11.0)), version=7)
        self.assertEqual(gp.pack_name(pack), "gamedata-pack-abcdabcdabcdabcd-7.json")


class CommandTests(unittest.TestCase):
    def test_build_writes_once_and_validates(self):
        with tempfile.TemporaryDirectory() as tmp:
            tmp = Path(tmp)
            base_file, data_file, out = tmp / "base.json", tmp / "new.json", tmp / "packs"
            base_file.write_text(json.dumps(BASE), encoding="utf-8")
            data_file.write_text(json.dumps(edited(a=lambda d: d["items"][0].update(base_sell_value=12.0))),
                                 encoding="utf-8")
            args = ["build", "--base-file", str(base_file), "--data", str(data_file), "--version", "3",
                    "--out", str(out)]
            self.assertEqual(gp.main(["x"] + args), 0)
            written = list(out.glob("gamedata-pack-*-3.json"))
            self.assertEqual(len(written), 1)
            pack = json.loads(written[0].read_text(encoding="utf-8"))
            self.assertEqual(pack["base"], gp.data_hash(base_file.read_bytes()))
            self.assertEqual(pack["baseCommit"], "")
            self.assertEqual(gp.main(["x"] + args), 1, "a pack name is never reused")
            self.assertEqual(gp.main(["x", "validate", str(written[0]), "--base-file", str(base_file)]), 0)

    def test_build_refuses_without_changes(self):
        with tempfile.TemporaryDirectory() as tmp:
            base_file = Path(tmp) / "base.json"
            base_file.write_text(json.dumps(BASE), encoding="utf-8")
            self.assertEqual(gp.main(["x", "build", "--base-file", str(base_file), "--data", str(base_file),
                                      "--version", "1", "--out", tmp]), 1)


class RealDataTests(unittest.TestCase):
    def test_real_game_data_flattens_cleanly_against_itself(self):
        data = json.loads(gp.GAME_DATA.read_text(encoding="utf-8"))
        changes, errors, _ = gp.diff(data, copy.deepcopy(data), SPEC)
        self.assertEqual((changes, errors), ([], []))

    def test_every_allowed_path_exists_in_real_data(self):
        """A typo in pack_fields.json would silently allow nothing; every path must match a real number."""
        data = json.loads(gp.GAME_DATA.read_text(encoding="utf-8"))
        for section, sec in SPEC["sections"].items():
            seen = set()
            for entry in gp.entries(data, section, sec).values():
                seen.update(gp.pattern(p) for p in gp.flatten(entry, SPEC["list_keys"]))
            for path in sec["paths"]:
                with self.subTest(f"{section}.{path}"):
                    self.assertIn(path, seen)


if __name__ == "__main__":
    unittest.main()
