"""Unit tests for the #647 tester-distribution helpers.  python -m unittest scripts/test_tester_distribution.py"""
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
sys.path.insert(0, str(HERE / "ios"))
sys.path.insert(0, str(HERE / "ci"))
import whats_new as wn  # noqa: E402
import testflight_distribute as tf  # noqa: E402
import tag_build  # noqa: E402
import check_tester_notes as ctn  # noqa: E402


class TagNameTests(unittest.TestCase):
    def test_names(self):
        self.assertEqual("build/android/0.6.202", tag_build.tag_name("android", "0.6.202"))
        self.assertEqual("build/ios/0.6.202", tag_build.tag_name("ios", "0.6.202"))
        self.assertEqual("build/android-qa/0.6.202", tag_build.tag_name("android-qa", "0.6.202"))
        self.assertEqual("build/ios-qa/0.6.202", tag_build.tag_name("ios-qa", "0.6.202"))

    def test_bad_input_is_refused(self):
        with self.assertRaises(ValueError):
            tag_build.tag_name("windows", "0.6.202")
        with self.assertRaises(ValueError):
            tag_build.tag_name("ios", "0.6")


class AppStoreTextTests(unittest.TestCase):
    def test_game_glyphs_are_spelled_out(self):
        self.assertEqual("Every prestige currency you spent is refunded, plus 5 crystals.",
                         tf.app_store_text("Every ✦ you spent is refunded, plus 5 ◆."))

    def test_other_symbols_are_dropped_but_text_and_punctuation_stay(self):
        self.assertEqual("Belts glide  - 2x faster: (yes) é ñ \"ok\"",
                         tf.app_store_text("Belts glide ★ - 2x faster: (yes) é ñ \"ok\""))


class TesterNotesTests(unittest.TestCase):
    def test_no_notes_still_names_the_build(self):
        self.assertEqual("Build 0.6.202 (561), commit abcdef1.",
                         wn.tester_notes("", "0.6.202", "561", "abcdef1234567", 500))

    def test_short_notes_keep_every_line_and_add_the_footer(self):
        out = wn.tester_notes("- Belts\n- Chemistry", "0.6.202", "561", "abcdef1", 500)
        self.assertEqual("- Belts\n- Chemistry\n\nBuild 0.6.202 (561), commit abcdef1.", out)

    def test_long_notes_are_cut_on_a_whole_line_to_fit_the_limit(self):
        notes = "\n".join(f"- point number {i} about the build" for i in range(40))
        out = wn.tester_notes(notes, "0.6.202", "561", "abcdef1", 500)
        self.assertLessEqual(len(out), 500)
        self.assertTrue(out.endswith("Build 0.6.202 (561), commit abcdef1."))
        body = out.split("\n\n")[0]
        self.assertTrue(body.endswith("build..."), body[-40:])
        self.assertIn("- point number 0 about the build", body)

    def test_one_long_line_is_cut_mid_line(self):
        out = wn.tester_notes("x" * 900, "0.6.202", "561", "abcdef1", 500)
        self.assertLessEqual(len(out), 500)
        self.assertIn("...\n\nBuild", out)


class NotesSourceTests(unittest.TestCase):
    """Test builds carry the tester notes; production must only ever carry the player notes."""

    def write(self, flag, player, tester):
        with tempfile.TemporaryDirectory() as d:
            d = Path(d)
            (d / "player.md").write_text(player, encoding="utf-8")
            (d / "tester.md").write_text(tester, encoding="utf-8")
            with mock.patch.object(wn, "NOTES", d / "player.md"), mock.patch.object(wn, "TESTER_NOTES", d / "tester.md"):
                wn.main(["whats_new.py", flag, "0.6.1", "10", "abcdef1", "500", str(d / "out.txt")])
            return (d / "out.txt").read_text(encoding="utf-8")

    def test_testers_get_the_tester_notes(self):
        out = self.write("--tester", "- For players", "<!-- rules -->\n- For testers")
        self.assertTrue(out.startswith("- For testers"))
        self.assertNotIn("players", out)

    def test_testers_get_the_player_notes_when_theirs_are_blank(self):
        self.assertTrue(self.write("--tester", "- For players", "<!-- rules -->\n").startswith("- For players"))

    def test_the_store_never_gets_the_tester_notes(self):
        self.assertNotIn("testers", self.write("--store", "- For players", "- For testers"))
        self.assertEqual("Build 0.6.1 (10), commit abcdef1.", self.write("--store", "", "- For testers"))


class ReminderTests(unittest.TestCase):
    def test_a_game_change_without_tester_notes_warns(self):
        self.assertEqual(1, len(ctn.warnings(["Assets/Scripts/UI/HUDController.cs"], "- Belts")))

    def test_updated_notes_are_quiet(self):
        self.assertEqual([], ctn.warnings(["Assets/Scripts/A.cs", "docs/what-to-test.md"], "- Belts"))

    def test_changes_testers_cannot_see_are_quiet(self):
        self.assertEqual([], ctn.warnings(
            ["docs/x.md", ".github/workflows/a.yml", "scripts/a.py", "ProjectSettings/ProjectSettings.asset",
             "Assets/Scripts/Tests/ATests.cs", "Assets/Scripts/PlayModeTests/B.cs", "Assets/Scripts/Editor/C.cs"], "- Belts"))

    def test_notes_google_play_would_cut_warn(self):
        self.assertIn("450", ctn.warnings(["docs/what-to-test.md"], "x" * 451)[0])


def group(gid, name, internal, all_builds=False):
    return {"id": gid, "attributes": {"name": name, "isInternalGroup": internal, "hasAccessToAllBuilds": all_builds}}


class GroupTests(unittest.TestCase):
    def test_parse_trims_and_drops_blanks_and_repeats(self):
        self.assertEqual(["Internal", "Beta"], tf.parse_groups(" Internal, Beta ,,Internal"))
        self.assertEqual([], tf.parse_groups(""))

    def test_internal_and_external_are_both_added_and_external_asks_for_review(self):
        add, skip, missing, external = tf.plan_groups(
            ["Internal", "Beta"], [group("1", "Internal", True), group("2", "Beta", False)])
        self.assertEqual(["1", "2"], [g["id"] for g in add])
        self.assertEqual(([], []), (skip, missing))
        self.assertTrue(external)

    def test_an_all_builds_internal_group_is_skipped(self):
        add, skip, _, external = tf.plan_groups(["Internal"], [group("1", "Internal", True, all_builds=True)])
        self.assertEqual(([], ["Internal"]), (add, skip))
        self.assertFalse(external)

    def test_an_unknown_name_is_reported(self):
        _, _, missing, _ = tf.plan_groups(["Internal", "Beta"], [group("1", "Internal", True)])
        self.assertEqual(["Beta"], missing)


if __name__ == "__main__":
    unittest.main()
