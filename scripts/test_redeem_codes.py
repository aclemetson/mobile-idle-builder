"""Unit tests for scripts/redeem_codes.py (no network).

    python -m unittest scripts/test_redeem_codes.py
"""
import os
import random
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import redeem_codes as r  # noqa: E402

CAT = {"color_gold", "title_idle_physicist"}


class Rules(unittest.TestCase):
    def test_normalize_matches_the_game(self):
        self.assertEqual(r.normalize(" discord-2026 "), "DISCORD2026")
        self.assertEqual(r.normalize("ab 12_cd"), "AB12CD")

    def test_well_formed(self):
        self.assertTrue(r.well_formed("DISCORD2026"))
        self.assertFalse(r.well_formed("ABC"))
        self.assertFalse(r.well_formed("A" * 25))
        self.assertFalse(r.well_formed("AB/CD"))

    def test_random_codes_use_the_safe_alphabet(self):
        code = r.random_code("beta", rng=random.Random(1))
        self.assertTrue(code.startswith("BETA"))
        self.assertEqual(len(code), 4 + r.RANDOM_LEN)
        self.assertTrue(all(c in r.ALPHABET for c in code[4:]))
        self.assertTrue(r.well_formed(code))
        for bad in "0O1I":
            self.assertNotIn(bad, r.ALPHABET)

    def test_catalogue_is_read_from_the_game(self):
        cat = r.known_cosmetics()
        self.assertIn("color_gold", cat)
        self.assertIn("belt_aurora", cat)

    def test_dates(self):
        self.assertEqual(r.iso_date(""), "")
        self.assertEqual(r.iso_date("2027-03-01"), "2027-03-01T00:00:00.0000000Z")
        self.assertEqual(r.iso_date("2027-03-01", end_of_day=True), "2027-03-01T23:59:59.0000000Z")
        self.assertEqual(r.iso_date("2027-03-01T10:00:00+02:00"), "2027-03-01T08:00:00.0000000Z")


class Definition(unittest.TestCase):
    def test_valid_definition_has_every_server_field(self):
        d = r.make_definition("DISCORD2026", 100, ["color_gold"], "", "2027-03-01T23:59:59.0000000Z", 5000, "x", CAT)
        for field in ("id", "rewardCrystals", "cosmetics", "startsUtc", "expiresUtc", "maxUses", "uses",
                      "disabled", "note", "redeemedBy"):
            self.assertIn(field, d)
        self.assertEqual(d["redeemedBy"], [])
        self.assertEqual(d["uses"], 0)

    def test_refusals(self):
        with self.assertRaises(ValueError):
            r.make_definition("AB", 10, [], "", "", 0, "", CAT)                 # too short
        with self.assertRaises(ValueError):
            r.make_definition("GOODCODE", 0, [], "", "", 0, "", CAT)            # grants nothing
        with self.assertRaises(ValueError):
            r.make_definition("GOODCODE", 10, ["color_golld"], "", "", 0, "", CAT)   # typo
        with self.assertRaises(ValueError):
            r.make_definition("GOODCODE", -1, [], "", "", 0, "", CAT)
        with self.assertRaises(ValueError):
            r.make_definition("GOODCODE", 10, [], "2027-03-02T00:00:00.0000000Z", "2027-03-01T00:00:00.0000000Z", 0, "", CAT)

    def test_stored_value_string_or_object(self):
        self.assertEqual(r.parse_value('{"id":"X"}'), {"id": "X"})
        self.assertEqual(r.parse_value({"id": "X"}), {"id": "X"})

    def test_summary_counts_redeemers(self):
        d = r.make_definition("DISCORD2026", 100, [], "", "", 0, "", CAT)
        d["redeemedBy"] = ["a", "b"]
        self.assertIn("2/inf", r.summary(d).replace(" ", ""))

    def test_summary_names_the_campaign(self):
        d = r.make_definition("JOINABCDEFGH", 50, [], "", "", 1, "claim", CAT)
        d["campaign"] = "discord-join"
        self.assertIn("[discord-join]", r.summary(d))

    def test_campaign_summary(self):
        c = {"id": "discord-join", "label": "Thanks for joining", "rewardCrystals": 50, "cosmetics": [],
             "roleId": "", "maxClaims": 500, "claims": {"1": "A", "2": "B"}, "redeemedBy": ["p"], "disabled": False}
        line = r.campaign_summary(c)
        self.assertIn("claimed 2/500, redeemed 1", line)
        self.assertIn("any member", line)
        self.assertIn("CLOSED", r.campaign_summary({**c, "disabled": True}))


if __name__ == "__main__":
    unittest.main()
