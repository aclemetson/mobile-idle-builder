"""Tests for scripts/pacing_review.py (#768). Run: python -m unittest scripts/test_pacing_review.py"""
import contextlib
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gamedata_pack as gp  # noqa: E402
import pacing_review as pr  # noqa: E402

# game_data.json in the file's own layout (gamedata_edit edits it in place).
BASE_TEXT = """{
  "game_config": {
    "starting_entropy": 250,
    "prestige_base_value": 5000
  },
  "research": [
    {
      "id": "fusion_i",
      "display_name": "Fusion I",
      "cost_base_currency": 40000,
      "duration_seconds": 60,
      "deliveries": [
        { "item": "proton", "quantity": 20 }
      ]
    },
    {
      "id": "slow_lab",
      "display_name": "Slow Lab",
      "cost_base_currency": 500,
      "duration_seconds": 5400
    }
  ]
}
"""
DOC = {"_comment": "c", "version": 4, "notice": {"title": "Old", "message": "Old message."},
       "overrides": {"config": [], "items": [], "research": []}}


class ApplyTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        d = Path(self.tmp.name)
        self.base = d / "base.json"
        self.base.write_text(BASE_TEXT, encoding="utf-8", newline="\n")
        self.data = d / "game_data.json"
        self.data.write_text(BASE_TEXT, encoding="utf-8", newline="\n")
        self.packs = d / "packs"
        self.doc = d / "gamedata.json"
        self.doc.write_text(json.dumps(DOC, indent=2) + "\n", encoding="utf-8")
        self.summary = d / "summary.md"
        self.hash = gp.data_hash(self.base.read_bytes())

    def tearDown(self):
        self.tmp.cleanup()

    def run_apply(self, changes, *extra):
        args = ["--base-tag", "build/android/0.8.69", "--base-file", str(self.base), "--changes", json.dumps(changes),
                "--packs", str(self.packs), "--data", str(self.data), "--gamedata-doc", str(self.doc),
                "--summary", str(self.summary), "--title", "Game Updated", "--message", "Tuned.", *extra]
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            code = pr.cmd_apply(args)
        return code, out.getvalue()

    def pack(self, version):
        return json.loads((self.packs / f"gamedata-pack-{self.hash}-{version}.json").read_text(encoding="utf-8"))

    def test_writes_the_pack_the_branch_number_and_the_card(self):
        code, out = self.run_apply([{"s": "research", "id": "fusion_i", "p": "cost_base_currency", "v": 30000}])
        self.assertEqual(code, 0, out)
        self.assertEqual(self.pack(1)["changes"], [{"s": "research", "id": "fusion_i", "p": "cost_base_currency", "v": 30000}])
        # Only that one line of game_data.json changed.
        before, after = BASE_TEXT.splitlines(), self.data.read_text(encoding="utf-8").splitlines()
        self.assertEqual([(a, b) for a, b in zip(before, after) if a != b],
                         [('      "cost_base_currency": 40000,', '      "cost_base_currency": 30000,')])
        doc = json.loads(self.doc.read_text(encoding="utf-8"))
        self.assertEqual((doc["version"], doc["notice"]), (5, {"title": "Game Updated", "message": "Tuned."}))
        self.assertIn(f"PACK=gamedata-pack-{self.hash}-1.json", out)
        self.assertIn("| `research.fusion_i.cost_base_currency` | 40000 | 30000 |", self.summary.read_text(encoding="utf-8"))

    def test_keeps_the_earlier_pack_for_the_build_and_numbers_above_every_pack(self):
        self.packs.mkdir()
        earlier = gp.make_pack([{"s": "research", "id": "slow_lab", "p": "duration_seconds", "v": 4100},
                                {"s": "research", "id": "fusion_i", "p": "cost_base_currency", "v": 35000}],
                               3, self.hash, "build/android/0.8.69", "", "")
        (self.packs / gp.pack_name(earlier)).write_text(gp.dump_pack(earlier), encoding="utf-8")
        other = gp.make_pack([{"s": "research", "id": "slow_lab", "p": "duration_seconds", "v": 10}], 7, "0" * 16, "x", "", "")
        (self.packs / gp.pack_name(other)).write_text(gp.dump_pack(other), encoding="utf-8")

        code, out = self.run_apply([{"s": "research", "id": "fusion_i", "p": "cost_base_currency", "v": 30000}])
        self.assertEqual(code, 0, out)
        got = {(c["id"], c["p"]): c["v"] for c in self.pack(8)["changes"]}
        self.assertEqual(got, {("slow_lab", "duration_seconds"): 4100, ("fusion_i", "cost_base_currency"): 30000})
        self.assertIn("keeping pack 3's numbers", self.summary.read_text(encoding="utf-8"))

    def test_nested_and_game_config_numbers_keep_the_file_parsing(self):
        code, out = self.run_apply([{"s": "game_config", "p": "starting_entropy", "v": 300},
                                    {"s": "research", "id": "fusion_i", "p": "deliveries[proton].quantity", "v": 15}])
        self.assertEqual(code, 0, out)
        data = json.loads(self.data.read_text(encoding="utf-8"))
        self.assertEqual(data["game_config"]["starting_entropy"], 300)
        self.assertEqual(data["research"][0]["deliveries"], [{"item": "proton", "quantity": 15}])
        self.assertEqual(data["research"][1], json.loads(BASE_TEXT)["research"][1])

    def test_refuses_what_a_pack_may_not_change_and_writes_nothing(self):
        for bad in ([{"s": "research", "id": "fusion_i", "p": "display_name", "v": 3}],
                    [{"s": "research", "id": "nope", "p": "cost_base_currency", "v": 3}],
                    [{"s": "research", "id": "fusion_i", "p": "cost_base_currency", "v": 0}]):
            code, _ = self.run_apply(bad)
            self.assertEqual(code, 1, bad)
        self.assertFalse(self.packs.exists())
        self.assertEqual(self.data.read_text(encoding="utf-8"), BASE_TEXT)
        self.assertEqual(json.loads(self.doc.read_text(encoding="utf-8"))["version"], 4)

    def test_reports_a_number_the_branch_already_changed(self):
        self.data.write_text(BASE_TEXT.replace('"cost_base_currency": 500', '"cost_base_currency": 450'), encoding="utf-8")
        code, out = self.run_apply([{"s": "research", "id": "slow_lab", "p": "cost_base_currency", "v": 400}])
        self.assertEqual(code, 0, out)
        self.assertIn("was already 450 on this branch (the build has 500); set to 400", self.summary.read_text(encoding="utf-8"))
        self.assertEqual(json.loads(self.data.read_text(encoding="utf-8"))["research"][1]["cost_base_currency"], 400)

    def test_without_the_card_only_the_version_moves(self):
        code, out = self.run_apply([{"s": "research", "id": "fusion_i", "p": "duration_seconds", "v": 45}], "--no-announce")
        self.assertEqual(code, 0, out)
        doc = json.loads(self.doc.read_text(encoding="utf-8"))
        self.assertEqual((doc["version"], doc["notice"]["title"]), (5, "Old"))

    def test_parse_changes_refuses_shapes_and_duplicates(self):
        for text in ("{}", "[]", "nope", '[{"s": "research"}]', '[{"s":"research","id":"a","p":"x","v":1,"extra":2}]',
                     '[{"s":"research","id":"a","p":"x","v":1},{"s":"research","id":"a","p":"x","v":2}]'):
            with self.assertRaises(SystemExit, msg=text):
                pr.parse_changes(text)


if __name__ == "__main__":
    unittest.main()
