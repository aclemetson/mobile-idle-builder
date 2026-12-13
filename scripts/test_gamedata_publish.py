"""Unit tests for scripts/gamedata_publish.py (#210).  python -m unittest scripts/test_gamedata_publish.py"""
import copy
import json
import sys
import unittest
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import gamedata_publish as gp  # noqa: E402

FIELDS = {
    "config": {"prestigeBaseValue", "startingEntropy"},
    "items": {"baseSellValue"},
    "research": {"durationSeconds"},
}
IDS = {"items": {"iron"}, "research": {"automation_1"}}
GOOD = {
    "version": 3,
    "notice": {"title": "Game Updated", "message": "Balance pass."},
    "overrides": {
        "config": [{"field": "prestigeBaseValue", "value": 600}],
        "items": [{"id": "iron", "field": "baseSellValue", "value": 2.5}],
        "research": [],
    },
}


def errors_for(mutate):
    doc = copy.deepcopy(GOOD)
    mutate(doc)
    return gp.validate(doc, FIELDS, IDS)


class ValidateTests(unittest.TestCase):
    def test_good_document_has_no_errors(self):
        self.assertEqual(gp.validate(copy.deepcopy(GOOD), FIELDS, IDS), [])

    def test_unknown_field_is_rejected(self):
        errs = errors_for(lambda d: d["overrides"]["config"].append({"field": "nope", "value": 1}))
        self.assertTrue(any("'nope' is not overridable" in e for e in errs), errs)

    def test_unknown_item_id_is_rejected(self):
        errs = errors_for(lambda d: d["overrides"]["items"].append(
            {"id": "unobtainium", "field": "baseSellValue", "value": 1}))
        self.assertTrue(any("unknown items id 'unobtainium'" in e for e in errs), errs)

    def test_non_numeric_and_negative_values_are_rejected(self):
        errs = errors_for(lambda d: d["overrides"]["config"].extend([
            {"field": "startingEntropy", "value": "250"}]))
        self.assertTrue(any("finite number" in e for e in errs), errs)
        errs = errors_for(lambda d: d["overrides"]["config"].__setitem__(0, {"field": "prestigeBaseValue", "value": -1}))
        self.assertTrue(any("must not be negative" in e for e in errs), errs)

    def test_bool_is_not_a_number(self):
        errs = errors_for(lambda d: d["overrides"]["config"].__setitem__(0, {"field": "prestigeBaseValue", "value": True}))
        self.assertTrue(any("finite number" in e for e in errs), errs)

    def test_duplicate_override_is_rejected(self):
        errs = errors_for(lambda d: d["overrides"]["config"].append({"field": "prestigeBaseValue", "value": 700}))
        self.assertTrue(any("duplicate" in e for e in errs), errs)

    def test_unknown_section_and_top_level_keys_are_rejected(self):
        errs = errors_for(lambda d: d["overrides"].__setitem__("buildings", []))
        self.assertTrue(any("unknown section" in e for e in errs), errs)
        errs = errors_for(lambda d: d.__setitem__("overides", {}))
        self.assertTrue(any("unknown top-level" in e for e in errs), errs)

    def test_version_and_notice_are_required(self):
        self.assertTrue(errors_for(lambda d: d.__setitem__("version", -1)))
        self.assertTrue(errors_for(lambda d: d.__setitem__("version", "3")))
        self.assertTrue(errors_for(lambda d: d["notice"].__setitem__("title", "  ")))
        self.assertTrue(errors_for(lambda d: d["notice"].__setitem__("message", "x" * (gp.MAX_MESSAGE + 1))))

    def test_config_entry_must_not_carry_an_id(self):
        errs = errors_for(lambda d: d["overrides"]["config"][0].__setitem__("id", "x"))
        self.assertTrue(any("unknown key(s): id" in e for e in errs), errs)


class PayloadTests(unittest.TestCase):
    def test_blob_is_compact_and_drops_empty_sections(self):
        blob = gp.overrides_blob(GOOD["overrides"])
        self.assertNotIn(" ", blob)
        self.assertEqual(set(json.loads(blob)), {"config", "items"})
        self.assertEqual(gp.overrides_blob({}), "{}")

    def test_announce_sets_updated_utc(self):
        now = datetime(2026, 11, 26, 9, 5, 7, tzinfo=timezone.utc)
        p = gp.build_payload(GOOD, announce=True, now=now)
        self.assertEqual(p["gamedata.updatedUtc"], "2026-11-26T09:05:07Z")
        self.assertEqual(p["gamedata.version"], 3)
        self.assertNotIn("gamedata.updatedUtc", gp.build_payload(GOOD, announce=False))


PACK = {"format": 1, "version": 4, "base": "aaaa000011112222", "baseRef": "build/ios/0.7.12", "changes": []}


def listing(values: dict) -> dict:
    """A Remote Config GET .../configs response holding these settings."""
    return {"configs": [{"type": "game-overrides", "value": []},
                        {"type": "settings", "value": [{"key": k, "type": "string", "value": v}
                                                       for k, v in values.items()]}]}


class PointerTests(unittest.TestCase):
    """gamedata.pack, the pointer the game reads (#766)."""

    def merge(self, current, pack=PACK, minimums=("", ""), sha="ab" * 32):
        return gp.merge_pointer(current, pack, gp_name(pack), sha, "bucket-dev", list(minimums))

    def test_first_publish_makes_a_one_entry_pointer(self):
        pointer, notes = self.merge("")
        self.assertEqual(pointer["bucket"], "bucket-dev")
        self.assertEqual(pointer["packs"], [{"base": "aaaa000011112222", "version": 4,
                                             "path": "gamedata-pack-aaaa000011112222-4.json",
                                             "sha256": "ab" * 32, "ref": "build/ios/0.7.12"}])
        self.assertTrue(any("first pack" in n for n in notes))

    def test_replaces_only_its_own_base(self):
        other = {"base": "bbbb", "version": 2, "path": "gamedata-pack-bbbb-2.json", "sha256": "cd" * 32,
                 "ref": "build/ios/0.7.3"}
        older = dict(other, base="aaaa000011112222", version=3, path="gamedata-pack-aaaa000011112222-3.json")
        pointer, _ = self.merge(json.dumps({"bucket": "bucket-dev", "packs": [other, older]}))
        self.assertEqual([(e["base"], e["version"]) for e in pointer["packs"]],
                         [("bbbb", 2), ("aaaa000011112222", 4)])

    def test_rollback_is_an_older_pack_for_the_same_base(self):
        newer = {"base": "aaaa000011112222", "version": 6, "path": "x", "sha256": "ef" * 32, "ref": "build/ios/0.7.12"}
        pointer, notes = self.merge({"bucket": "bucket-dev", "packs": [newer]})
        self.assertEqual([e["version"] for e in pointer["packs"]], [4])
        self.assertTrue(any("rolls back from pack 6 to 4" in n for n in notes))

    def test_drops_builds_below_every_minimum(self):
        old = {"base": "old1", "version": 1, "path": "p", "sha256": "1" * 64, "ref": "build/ios/0.6.400"}
        mid = {"base": "mid1", "version": 1, "path": "p", "sha256": "2" * 64, "ref": "build/android/0.7.2"}
        pointer, notes = self.merge({"packs": [old, mid]}, minimums=("0.7.0", "0.7.5"))
        self.assertEqual([e["base"] for e in pointer["packs"]], ["mid1", "aaaa000011112222"])
        self.assertTrue(any("dropped base old1" in n for n in notes))

    def test_a_platform_without_a_minimum_keeps_every_build(self):
        old = {"base": "old1", "version": 1, "path": "p", "sha256": "1" * 64, "ref": "build/ios/0.1.0"}
        pointer, _ = self.merge({"packs": [old]}, minimums=("0.7.0", ""))
        self.assertIn("old1", [e["base"] for e in pointer["packs"]])

    def test_entry_without_a_version_is_kept_with_a_note(self):
        odd = {"base": "odd1", "version": 1, "path": "p", "sha256": "1" * 64, "ref": "3f2a9c1"}
        pointer, notes = self.merge({"packs": [odd]}, minimums=("0.7.0", "0.7.0"))
        self.assertIn("odd1", [e["base"] for e in pointer["packs"]])
        self.assertTrue(any("kept base odd1" in n for n in notes))

    def test_refuses_a_pack_for_a_build_below_the_minimum(self):
        with self.assertRaises(ValueError):
            self.merge("", minimums=("0.8.0", "0.8.0"))

    def test_refuses_a_live_pointer_that_is_not_json(self):
        with self.assertRaises(ValueError):
            self.merge("{not json")

    def test_version_of_reads_tags_and_plain_versions(self):
        self.assertEqual(gp.version_of("build/ios/0.6.312"), (0, 6, 312))
        self.assertEqual(gp.version_of("0.7.0"), (0, 7, 0))
        self.assertIsNone(gp.version_of(""))
        self.assertIsNone(gp.version_of(None))

    def test_rc_values_reads_the_settings_config(self):
        self.assertEqual(gp.rc_values(listing({"a": "1"})), {"a": "1"})
        self.assertEqual(gp.rc_values({}), {})

    def test_payload_carries_the_pointer_and_the_notice_pack(self):
        now = datetime(2026, 12, 14, 9, 0, 0, tzinfo=timezone.utc)
        pointer = {"bucket": "b", "packs": []}
        p = gp.build_payload(GOOD, announce=True, now=now, pointer=pointer, notice_pack="ab" * 32)
        self.assertEqual(json.loads(p["gamedata.pack"]), pointer)
        self.assertNotIn(" ", p["gamedata.pack"])
        self.assertEqual(p["gamedata.noticePack"], "ab" * 32)
        quiet = gp.build_payload(GOOD, announce=False, pointer=pointer, notice_pack="ab" * 32)
        self.assertNotIn("gamedata.noticePack", quiet)      # no notice: leave the key as it is
        plain = gp.build_payload(GOOD, announce=True, now=now)
        self.assertEqual(plain["gamedata.noticePack"], "")  # an overrides notice shows at once
        self.assertNotIn("gamedata.pack", plain)

    def test_build_command_end_to_end(self):
        import tempfile
        with tempfile.TemporaryDirectory() as d:
            d = Path(d)
            pack_file = d / gp_name(PACK)
            pack_file.write_text(json.dumps(PACK), encoding="utf-8")
            current = d / "configs.json"
            current.write_text(json.dumps(listing({"update.minimum.android": "", "update.minimum.ios": ""})),
                               encoding="utf-8")
            out = d / "payload.json"
            rc = gp.main(["x", "build", str(out), "--announce", "--pack", str(pack_file),
                          "--current", str(current), "--bucket", "bucket-dev"])
            self.assertEqual(rc, 0)
            payload = json.loads(out.read_text(encoding="utf-8"))
            sha = gp.pack_sha256(pack_file.read_bytes())
            self.assertEqual(payload["gamedata.noticePack"], sha)
            self.assertEqual(json.loads(payload["gamedata.pack"])["packs"][0]["sha256"], sha)

    def test_pack_options_go_together(self):
        with self.assertRaises(SystemExit):
            gp.main(["x", "build", "out.json", "--pack", "p.json"])


def gp_name(pack):
    return f"gamedata-pack-{pack['base']}-{pack['version']}.json"


class RepoTests(unittest.TestCase):
    """The real allow-list, game data and live file."""

    def test_allow_list_matches_game_data_overrides_cs(self):
        fields = gp.allowed_fields(gp.OVERRIDES_CS.read_text(encoding="utf-8"))
        self.assertIn("prestigeBaseValue", fields["config"])
        self.assertIn("baseSellValue", fields["items"])
        self.assertIn("durationSeconds", fields["research"])
        self.assertNotIn("baseSellValue", fields["config"])

    def test_sample_overrides_are_valid(self):
        sample = json.loads((gp.ROOT / "Assets" / "Data" / "overrides.sample.json").read_text(encoding="utf-8"))
        sample.pop("_comment", None)
        doc = {"version": 0, "notice": {"title": "t", "message": "m"}, "overrides": sample}
        fields = gp.allowed_fields(gp.OVERRIDES_CS.read_text(encoding="utf-8"))
        ids = gp.known_ids(json.loads(gp.GAME_DATA.read_text(encoding="utf-8")))
        errs = gp.validate(doc, fields, ids)
        # The sample may name ids that the item timeline later renamed; only field names must stay valid.
        self.assertFalse([e for e in errs if "not overridable" in e], errs)

    def test_live_file_is_valid(self):
        doc, errors = gp.load_and_validate(gp.DEFAULT_FILE)
        self.assertEqual(errors, [])


if __name__ == "__main__":
    unittest.main()
