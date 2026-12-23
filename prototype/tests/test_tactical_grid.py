"""Tactical grid, LoS, cover, flanking, movement, and shared parity fixtures."""
import json
import pathlib
import re
import unittest

from prototype.tactical_grid import (
    GridUnit, TacticalBoard, TacticalGridError, blast_tiles, bresenham_line,
    cone_tiles, disengage_triggers_opportunity_attack, evaluate_melee_engagement,
    evaluate_ranged_shot, find_path, has_line_of_sight, is_engaged, load_tactical_maps,
    move_unit, range_band_for_distance, reachable_tiles, validate_tactical_maps,
)

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "tactical_grid_parity_fixtures.json").read_text(encoding="utf-8"))
FORBIDDEN = re.compile(
    r"\b(warhammer|games workshop|dark heresy|bolter|lasgun|psyker|warp|chaos|"
    r"imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes)\b",
    re.IGNORECASE,
)


def _board(catalog, case):
    board = TacticalBoard.from_map(case["map_id"], catalog)
    for unit in case.get("units", []):
        board.place_unit(GridUnit.from_dict({**unit, "alive": unit.get("alive", True)}), catalog)
    return board


class TestTacticalMaps(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_tactical_maps()

    def test_three_emberreach_maps_and_terrain(self):
        ids = [entry["id"] for entry in self.catalog["maps"]]
        self.assertEqual(ids, ["pier_nine_warehouse", "shrine_under_pier", "st_vael_cloister", "sealed_lantern_vault"])
        terrain = self.catalog["terrain"]
        self.assertEqual(terrain["open"]["move_cost"], 1)
        self.assertEqual(terrain["difficult"]["move_cost"], 2)
        self.assertEqual(terrain["low_cover"]["cover_ap"], 2)
        self.assertTrue(terrain["high_cover"]["blocks_los"])
        self.assertTrue(terrain["hazard"]["hazard"])
        self.assertFalse(terrain["impassable"]["passable"])
        self.assertEqual(self.catalog["flanking"]["bonus_2v1"], 10)
        self.assertEqual(self.catalog["flanking"]["bonus_3v1_plus"], 20)

    def test_original_ip_terms(self):
        blob = (ROOT / "data" / "tactical_maps.json").read_text(encoding="utf-8")
        blob += (ROOT / "design" / "16-tactical-grid-and-cover-spec.md").read_text(encoding="utf-8")
        match = FORBIDDEN.search(blob)
        self.assertIsNone(match, f"forbidden term {match.group(0) if match else ''}")

    def test_validation_rejects_bad_schema(self):
        payload = json.loads((ROOT / "data" / "tactical_maps.json").read_text(encoding="utf-8"))
        payload["terrain"]["open"]["move_cost"] = 9
        with self.assertRaises(TacticalGridError) as err:
            validate_tactical_maps(payload)
        self.assertEqual(err.exception.code, "invalid_terrain")
        payload = json.loads((ROOT / "data" / "tactical_maps.json").read_text(encoding="utf-8"))
        payload["maps"][0]["rows"][1] = "short"
        with self.assertRaises(TacticalGridError) as bad:
            validate_tactical_maps(payload)
        self.assertEqual(bad.exception.code, "invalid_map")

    def test_spawn_boards_place_living_units(self):
        board = TacticalBoard.from_map("pier_nine_warehouse", self.catalog, place_spawns=True)
        self.assertEqual(sorted(board.units), ["acolyte_1", "acolyte_2", "knife_1", "knife_2"])
        self.assertTrue(all(unit.alive for unit in board.units.values()))
        self.assertIsNotNone(board.unit_at(3, 10))


class TestTacticalFixtures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_tactical_maps()

    def test_bresenham_fixtures(self):
        for case in FIXTURE["bresenham"]:
            line = bresenham_line(case["x0"], case["y0"], case["x1"], case["y1"])
            self.assertEqual([{"x": x, "y": y} for x, y in line], case["expected"], case["id"])

    def test_los_fixtures(self):
        for case in FIXTURE["los"]:
            board = TacticalBoard.from_map(case["map_id"], self.catalog)
            got = has_line_of_sight(board, case["x0"], case["y0"], case["x1"], case["y1"], self.catalog)
            self.assertEqual(got, case["expected"], case["id"])

    def test_path_fixtures(self):
        for case in FIXTURE["paths"]:
            board = _board(self.catalog, case)
            try:
                result = find_path(board, case["unit_id"], case["dest_x"], case["dest_y"], self.catalog)
                got = {
                    "ok": result["ok"],
                    "cost": result["cost"],
                    "path": [{"x": x, "y": y} for x, y in result["path"]],
                    "reason": result.get("reason"),
                }
            except TacticalGridError as err:
                got = {"ok": False, "cost": 0, "path": [], "reason": err.code}
            self.assertEqual(got, case["expected"], case["id"])

    def test_reachable_fixtures(self):
        for case in FIXTURE["reachable"]:
            board = _board(self.catalog, case)
            self.assertEqual(reachable_tiles(board, case["unit_id"], self.catalog), case["expected"], case["id"])

    def test_ranged_fixtures(self):
        for case in FIXTURE["ranged"]:
            board = _board(self.catalog, case)
            self.assertEqual(
                evaluate_ranged_shot(board, case["attacker_id"], case["defender_id"], self.catalog),
                case["expected"],
                case["id"],
            )

    def test_melee_fixtures(self):
        for case in FIXTURE["melee"]:
            board = _board(self.catalog, case)
            self.assertEqual(
                evaluate_melee_engagement(board, case["attacker_id"], case["defender_id"], self.catalog),
                case["expected"],
                case["id"],
            )

    def test_opportunity_fixtures(self):
        for case in FIXTURE["opportunity"]:
            board = _board(self.catalog, case)
            self.assertEqual(
                disengage_triggers_opportunity_attack(
                    board, case["unit_id"], case["dest_x"], case["dest_y"], self.catalog),
                case["expected"],
                case["id"],
            )

    def test_blast_and_cone_fixtures(self):
        for case in FIXTURE["blast"]:
            board = TacticalBoard.from_map(case["map_id"], self.catalog)
            self.assertEqual(blast_tiles(board, case["cx"], case["cy"], case["radius"]), case["expected"], case["id"])
        for case in FIXTURE["cone"]:
            board = TacticalBoard.from_map(case["map_id"], self.catalog)
            self.assertEqual(
                cone_tiles(board, case["ox"], case["oy"], case["facing"], case["length"], self.catalog),
                case["expected"],
                case["id"],
            )

    def test_move_and_range_band_fixtures(self):
        for case in FIXTURE["move"]:
            board = _board(self.catalog, case)
            result = move_unit(board, case["unit_id"], case["dest_x"], case["dest_y"], self.catalog)
            unit = board.get_unit(case["unit_id"])
            got = {
                "ok": result["ok"],
                "cost": result["cost"],
                "path": [{"x": x, "y": y} for x, y in result["path"]],
                "movement_points": result["movement_points"],
                "facing": result["facing"],
                "hazards": result["hazards"],
                "x": unit.x,
                "y": unit.y,
            }
            self.assertEqual(got, case["expected"], case["id"])
        for case in FIXTURE["range_bands"]:
            band = range_band_for_distance(case["distance"], self.catalog)
            self.assertEqual(band["id"], case["expected_id"])
            self.assertEqual(band["bs_modifier"], case["expected_bs"])

    def test_serialization_round_trip(self):
        for case in FIXTURE["serialization"]:
            board = TacticalBoard.from_map(case["map_id"], self.catalog, place_spawns=case["place_spawns"])
            payload = board.to_dict()
            self.assertEqual(payload, case["expected"], case["id"])
            restored = TacticalBoard.from_dict(payload, self.catalog)
            self.assertEqual(restored.to_dict(), payload)
            self.assertTrue(case["round_trip_equal"])

    def test_engaged_helper(self):
        board = TacticalBoard.from_map("pier_nine_warehouse", self.catalog)
        board.place_unit(GridUnit("a1", "lanternate", 5, 5, 4), self.catalog)
        board.place_unit(GridUnit("e1", "opposition", 5, 6, 4), self.catalog)
        self.assertTrue(is_engaged(board, "a1", self.catalog))
        board.units["e1"].alive = False
        self.assertFalse(is_engaged(board, "a1", self.catalog))
