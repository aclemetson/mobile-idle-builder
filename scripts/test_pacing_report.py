"""Tests for scripts/pacing_report.py (python -m unittest scripts/test_pacing_report.py)."""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pacing_report as pr  # noqa: E402


def row(name, t, player="p1", run=None, sec=None, **extra):
    r = {"EVENT_NAME": name, "EVENT_TIMESTAMP": t, "PLAYER_ID": player, "PHASE": "beta-1",
         "RUN_COUNT": "" if run is None else str(run), "RUN_SEC": "" if sec is None else str(sec), "DEV_CONSOLE": "false"}
    r.update({k.upper(): v for k, v in extra.items()})
    return r


class ParseTime(unittest.TestCase):
    def test_formats(self):
        base = pr.parse_time("2026-12-06T10:00:00Z")
        self.assertEqual(base, pr.parse_time("2026-12-06 10:00:00"))
        self.assertEqual(base, pr.parse_time("2026-12-06 10:00:00 UTC"))
        self.assertEqual(base, pr.parse_time("2026-12-06 11:00:00+01:00"))
        self.assertAlmostEqual(base + 0.123456, pr.parse_time("2026-12-06 10:00:00.123456789"), places=5)
        self.assertIsNone(pr.parse_time(""))
        self.assertIsNone(pr.parse_time("yesterday"))


class ReadEvents(unittest.TestCase):
    def test_case_insensitive_columns_and_drops(self):
        rows = [
            {"event_name": "wall_reached", "event_timestamp": "2026-12-06 10:00:00", "player_id": "a",
             "run_count": "3", "run_sec": "5400", "research_id": "fatty_acids", "networth": "1.5e9", "dev_console": "TRUE"},
            row("player_snapshot", "2026-12-06 10:00:00"),          # not a pacing event
            row("research_completed", "2026-12-06 10:00:00", player=""),
            row("research_completed", "not a time"),
        ]
        events = pr.read_events(rows)
        self.assertEqual(1, len(events))
        e = events[0]
        self.assertEqual(("wall_reached", "a", 3, 5400, "fatty_acids"), (e["name"], e["player"], e["run"], e["run_sec"], e["id"]))
        self.assertEqual(1.5e9, e["networth"])
        self.assertTrue(e["dev"])


class BuildPlayers(unittest.TestCase):
    def test_runs_walls_and_partial(self):
        rows = [
            # Run 2 is the first seen (data started mid-run): partial.
            row("research_completed", "2026-12-01 09:00:00", run=2, sec=100, research_id="a"),
            row("prestige_completed", "2026-12-01 10:00:00", run=2, sec=900, networth="5"),
            # Run 3: a wall at 1 h of play, prestige at 3 h (2 h of play at the wall, 26 h on the calendar).
            row("research_completed", "2026-12-02 09:00:00", run=3, sec=1800, research_id="b"),
            row("wall_reached", "2026-12-02 10:00:00", run=3, sec=3600, research_id="fatty_acids"),
            row("world_unlocked", "2026-12-02 10:30:00", run=3, sec=4000, world_id="world_chemistry", total_sec="90000"),
            row("prestige_completed", "2026-12-03 12:00:00", run=3, sec=10800, prestige_earned="40"),
            # Run 4: a wall with no prestige yet.
            row("wall_reached", "2026-12-04 09:00:00", run=4, sec=600, research_id="energy_currency"),
            # Old build: research without a run number is dropped.
            row("research_completed", "2026-11-30 09:00:00", research_id="old"),
        ]
        players = pr.build_players(pr.read_events(rows))
        self.assertEqual(1, len(players))
        runs = players[0]["runs"]
        self.assertEqual([2, 3, 4], [r["n"] for r in runs])
        self.assertEqual([True, False, False], [r["partial"] for r in runs])

        wall = runs[1]["walls"][0]
        self.assertEqual(7200, wall["atWall"])
        self.assertEqual(26 * 3600, wall["atWallCal"])
        self.assertEqual(40, runs[1]["prestige"]["earned"])
        self.assertEqual("world_chemistry", runs[1]["worlds"][0][1])
        self.assertEqual(90000, runs[1]["worlds"][0][3])

        self.assertIsNone(runs[2]["walls"][0]["atWall"], "still at the wall")
        self.assertIsNone(runs[2]["prestige"])

    def test_dev_flag_from_any_row(self):
        rows = [row("research_completed", "2026-12-01 09:00:00", run=1, sec=10, research_id="a"),
                row("tier_reached", "2026-12-01 09:01:00", run=1, sec=70, tier="2", dev_console="true")]
        self.assertTrue(pr.build_players(pr.read_events(rows))[0]["dev"])


class Sources(unittest.TestCase):
    def test_plan_targets_from_source(self):
        src = 'X = 1\nPLAN = [\n    ("light_elements", 0, 1.0),   # run 1\n    ("cno_cycle", 2, 1.2),\n]\n'
        self.assertEqual(["light_elements", "cno_cycle"], pr.plan_targets(src))

    def test_real_plan_and_game_data_load(self):
        with open(pr.PRESTIGE_PLAN, encoding="utf-8") as f:
            self.assertGreater(len(pr.plan_targets(f.read())), 10)
        import json
        with open(pr.GAME_DATA, encoding="utf-8") as f:
            names = pr.game_names(json.load(f))
        self.assertIn("fatty_acids", names["walls"])
        self.assertIn("world_chemistry", names["worlds"])


if __name__ == "__main__":
    unittest.main()
