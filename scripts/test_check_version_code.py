"""Tests for the store version-code rules in check-version-code.py (#416).

Run: python -m unittest scripts/test_check_version_code.py
"""

import importlib.util
import unittest
from pathlib import Path

_spec = importlib.util.spec_from_file_location(
    "check_version_code", Path(__file__).with_name("check-version-code.py")
)
cvc = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(cvc)


class StoreCodeRules(unittest.TestCase):
    def test_lowest_store_code_is_the_dev_variant(self):
        self.assertEqual(cvc.lowest_store_code(572), 5720)

    def test_first_x10_commit_clears_the_old_unmapped_codes(self):
        # Play holds 571 (the last build before the mapping); committed 572 uploads 5720.
        self.assertIsNone(cvc.check(572, play_max=571, base_code=571))

    def test_rejects_a_commit_whose_dev_build_play_already_has(self):
        # A prod build of 600 (6002) is on Play; another build of 600 would reuse or undercut it.
        self.assertIsNotNone(cvc.check(600, play_max=6002, base_code=599))

    def test_accepts_the_next_commit_after_a_prod_build(self):
        self.assertIsNone(cvc.check(601, play_max=6002, base_code=600))

    def test_rejects_a_code_not_above_the_base_branch(self):
        self.assertIsNotNone(cvc.check(600, play_max=0, base_code=600))

    def test_base_branch_optional(self):
        self.assertIsNone(cvc.check(600, play_max=5990, base_code=None))


if __name__ == "__main__":
    unittest.main()
