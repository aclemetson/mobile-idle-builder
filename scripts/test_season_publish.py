import json
import unittest
from pathlib import Path

import season_publish as sp

ROOT = Path(__file__).resolve().parent.parent


class SeasonPublishTests(unittest.TestCase):
    def doc(self, **over):
        d = json.loads((ROOT / "Assets/Resources/Seasons/season_0.json").read_text(encoding="utf-8"))
        d.update(over)
        return d

    def test_build_writes_both_places_with_the_same_season(self):
        rc, cs = sp.build(self.doc())
        self.assertEqual("season_0", rc["season.id"])
        self.assertEqual(self.doc(), json.loads(rc["season.def"]))
        self.assertEqual({"key": "def", "value": self.doc()}, cs)

    def test_id_must_match_the_file_and_be_safe(self):
        self.assertEqual(([], []), sp.check(self.doc(), "season_0.json"))
        errors, _ = sp.check(self.doc(), "season_9.json")
        self.assertTrue(any("file name" in e for e in errors))
        errors, _ = sp.check(self.doc(id="../x"), "../x.json")
        self.assertTrue(any("letters" in e for e in errors))

    def test_dates_days_and_missing_fields(self):
        errors, warnings = sp.check(self.doc(startUtc="2027-01-19"), "season_0.json")
        self.assertEqual([], errors)
        self.assertTrue(warnings, "a Tuesday start warns")
        errors, _ = sp.check(self.doc(startUtc="soon", days=0), "season_0.json")
        self.assertEqual(2, len(errors))
        d = self.doc()
        del d["tiers"]
        errors, _ = sp.check(d, "season_0.json")
        self.assertIn("missing 'tiers'", errors)

    def test_live_ops_seasons_are_publishable(self):
        for f in sorted((ROOT / "live-ops/seasons").glob("*.json")):
            errors, _ = sp.check(json.loads(f.read_text(encoding="utf-8")), f.name)
            self.assertEqual([], errors, f.name)


if __name__ == "__main__":
    unittest.main()
