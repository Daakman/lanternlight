"""Hit locations and per-location armour on the tactical loop."""
import json
import pathlib
import unittest

from prototype.tactical_loop import (
    Combatant,
    HIT_LOCATIONS,
    deserialize_encounter,
    hit_location,
    load_turn_order,
    resolve_attack,
    reverse_d100_digits,
    serialize_encounter,
    start_tactical_encounter,
    uniform_location_armour,
)
from prototype.tactical_grid import load_tactical_maps

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "tactical_loop_parity_fixtures.json").read_text(encoding="utf-8"))

# Current data/combat.json bands, keyed by attack roll after digit reversal.
EDGE_ROLLS = {
    1: "right_arm",    # reversed 10
    10: "head",        # reversed 01
    11: "right_arm",   # reversed 11
    20: "head",        # reversed 02
    21: "right_arm",   # reversed 12
    30: "head",        # reversed 03
    31: "right_arm",   # reversed 13
    70: "right_arm",   # reversed 07
    71: "right_arm",   # reversed 17
    85: "body",        # reversed 58
    86: "right_leg",   # reversed 68
    100: "left_leg",   # reversed 00 → 100
}

BAND_EDGES = {
    10: "head",        # reversed 1
    60: "head",        # reversed 6
    70: "right_arm",   # reversed 7
    81: "right_arm",   # reversed 18
    91: "left_arm",    # reversed 19
    3: "left_arm",     # reversed 30
    13: "body",        # reversed 31
    46: "body",        # reversed 64
    56: "right_leg",   # reversed 65
    28: "right_leg",   # reversed 82
    38: "left_leg",    # reversed 83
    100: "left_leg",   # reversed 100
}


def _roster(armour_by_location=None, armour=0, pen=0, wounds=40):
    defender = {
        "id": "mark_a", "faction": "opposition", "agility": 20, "ws": 20, "bs": 20,
        "tgh": 11, "wounds": wounds, "wounds_max": wounds, "armour": armour,
        "weapon_damage_sides": 10, "weapon_bonus": 0, "weapon_pen": 0, "weapon_range": 1,
        "x": 3, "y": 2, "facing": "s",
    }
    if armour_by_location is not None:
        defender["armour_by_location"] = dict(armour_by_location)
    return [
        {
            "id": "acolyte_a", "faction": "lanternate", "agility": 40, "ws": 40, "bs": 99,
            "tgh": 35, "wounds": 20, "wounds_max": 20, "armour": 0,
            "weapon_damage_sides": 10, "weapon_bonus": 4, "weapon_pen": pen, "weapon_range": 24,
            "weapon_clip": 10, "ammo": 10, "reload_actions": 1,
            "x": 3, "y": 5, "facing": "n",
        },
        defender,
    ]


def _attack(seed, roster, catalog, grid):
    state = start_tactical_encounter("pier_nine_warehouse", roster, seed, catalog)
    from prototype.tactical_loop import LcgRng
    rng = LcgRng(state.rng_state, catalog)
    result = resolve_attack(
        state, "acolyte_a", "mark_a", rng, catalog, grid, melee=False, reaction="",
    )
    state.rng_state = rng.state
    return state, result


def _first_hit_on(location, roster, catalog, grid, limit=400):
    for seed in range(limit):
        _state, result = _attack(seed, roster, catalog, grid)
        if result["hit"] and result["hit_location"] == location:
            return seed, result
    raise AssertionError(f"no {location} hit in seeds 0..{limit - 1}")


class TestHitLocationMapping(unittest.TestCase):
    def test_digit_reversal(self):
        self.assertEqual(reverse_d100_digits(1), 10)
        self.assertEqual(reverse_d100_digits(10), 1)
        self.assertEqual(reverse_d100_digits(27), 72)
        self.assertEqual(reverse_d100_digits(100), 100)

    def test_listed_edge_rolls(self):
        for roll, location in EDGE_ROLLS.items():
            self.assertEqual(hit_location(roll), location, f"roll {roll}")

    def test_band_edges_cover_all_six_locations(self):
        seen = set()
        for roll, location in BAND_EDGES.items():
            self.assertEqual(hit_location(roll), location, f"roll {roll}")
            seen.add(location)
        self.assertEqual(seen, set(HIT_LOCATIONS))

    def test_invalid_roll(self):
        from prototype.tactical_loop import TacticalLoopError
        for bad in (0, 101, -5):
            with self.assertRaises(TacticalLoopError) as err:
                hit_location(bad)
            self.assertEqual(err.exception.code, "invalid_roll")


class TestPerLocationArmour(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()
        cls.grid = load_tactical_maps()
        cls.spread = {
            "head": 0, "right_arm": 1, "left_arm": 1, "body": 8,
            "right_leg": 0, "left_leg": 0,
        }

    def test_body_and_head_soak_differ(self):
        roster = _roster(self.spread)
        _seed, body = _first_hit_on("body", roster, self.catalog, self.grid)
        _seed, head = _first_hit_on("head", roster, self.catalog, self.grid)
        self.assertEqual(body["location_ap"], 8)
        self.assertEqual(head["location_ap"], 0)
        self.assertGreater(body["soak"], head["soak"])
        self.assertEqual(
            body["damage_dealt"],
            max(self.catalog["combat"]["minimum_damage"], body["damage_roll"] - body["soak"]),
        )
        self.assertEqual(
            head["damage_dealt"],
            max(self.catalog["combat"]["minimum_damage"], head["damage_roll"] - head["soak"]),
        )

    def test_penetration_clamps_location_ap_at_zero(self):
        roster = _roster(self.spread, pen=3)
        _seed, body = _first_hit_on("body", roster, self.catalog, self.grid)
        self.assertEqual(body["location_ap"], 8)
        expected_soak = 1 + max(0, 8 + body["cover_ap"] - 3)
        self.assertEqual(body["soak"], expected_soak)

        punched = _roster(self.spread, pen=20)
        _seed, head = _first_hit_on("head", punched, self.catalog, self.grid)
        self.assertEqual(head["location_ap"], 0)
        self.assertEqual(head["soak"], 1 + max(0, 0 + head["cover_ap"] - 20))

        heavy = _roster({"head": 4, "right_arm": 4, "left_arm": 4, "body": 4,
                         "right_leg": 4, "left_leg": 4}, pen=9)
        _seed, hit = _first_hit_on("body", heavy, self.catalog, self.grid)
        self.assertEqual(hit["soak"], 1 + max(0, 4 + hit["cover_ap"] - 9))

    def test_scalar_armour_fallback(self):
        roster = _roster(armour_by_location=None, armour=3)
        _seed, hit = _first_hit_on("head", roster, self.catalog, self.grid)
        self.assertEqual(hit["location_ap"], 3)
        combatant = Combatant.from_dict(roster[1])
        self.assertEqual(combatant.armour_by_location, {})
        self.assertEqual(combatant.armour, 3)

    def test_miss_reports_no_location(self):
        roster = _roster(self.spread)
        roster[0]["bs"] = 1
        found = False
        for seed in range(200):
            _state, result = _attack(seed, roster, self.catalog, self.grid)
            if not result["hit"]:
                self.assertEqual(result["hit_location"], "")
                self.assertEqual(result["location_ap"], 0)
                found = True
                break
        self.assertTrue(found, "expected a miss with BS 1")


class TestArmourSerialization(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()

    def test_round_trip_per_location_armour(self):
        spread = uniform_location_armour(0)
        spread["body"] = 5
        spread["head"] = 2
        roster = _roster(spread)
        state = start_tactical_encounter("pier_nine_warehouse", roster, 4, self.catalog)
        blob = serialize_encounter(state)
        restored = deserialize_encounter(blob, self.catalog)
        self.assertEqual(serialize_encounter(restored), blob)
        self.assertEqual(restored.combatants["mark_a"].armour_by_location["body"], 5)
        self.assertEqual(restored.combatants["mark_a"].armour_by_location["head"], 2)
        payload = restored.combatants["mark_a"].to_dict()
        again = Combatant.from_dict(payload)
        self.assertEqual(again.armour_by_location, payload["armour_by_location"])

    def test_scalar_payload_round_trip(self):
        roster = _roster(armour=2)
        state = start_tactical_encounter("pier_nine_warehouse", roster, 4, self.catalog)
        blob = serialize_encounter(state)
        restored = deserialize_encounter(blob, self.catalog)
        self.assertEqual(serialize_encounter(restored), blob)
        self.assertEqual(restored.combatants["mark_a"].armour, 2)


class TestHitLocationParityFixtures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()
        cls.grid = load_tactical_maps()

    def test_mapping_fixtures(self):
        for case in FIXTURE["hit_location"]["mapping"]:
            self.assertEqual(hit_location(case["roll"]), case["location"], case["id"])

    def test_attack_fixtures(self):
        for case in FIXTURE["hit_location"]["attacks"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            from prototype.tactical_loop import LcgRng
            rng = LcgRng(state.rng_state, self.catalog)
            shot = resolve_attack(
                state, case["attacker_id"], case["target_id"], rng, self.catalog, self.grid,
                melee=False, reaction="",
            )
            expected = case["expected"]
            for key in (
                "hit", "roll", "hit_location", "location_ap", "damage_dealt",
                "soak", "defender_wounds", "cover_ap",
            ):
                self.assertEqual(shot[key], expected[key], f"{case['id']} {key}")
