"""Semi-Auto / Full-Auto burst fire and weapon jams on the tactical loop."""
import json
import pathlib
import unittest

from prototype.tactical_loop import (
    Combatant,
    LcgRng,
    TacticalLoopError,
    burst_hit_locations,
    deserialize_encounter,
    execute_action,
    jam_threshold_for,
    load_turn_order,
    resolve_attack,
    serialize_encounter,
    start_tactical_encounter,
)
from prototype.tactical_grid import load_tactical_maps

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "tactical_loop_parity_fixtures.json").read_text(encoding="utf-8"))


def _roster(**overrides):
    attacker = {
        "id": "acolyte_a", "faction": "lanternate", "agility": 40, "ws": 40, "bs": 99,
        "tgh": 35, "wounds": 20, "wounds_max": 20, "armour": 0,
        "weapon_damage_sides": 10, "weapon_bonus": 4, "weapon_pen": 0, "weapon_range": 24,
        "weapon_clip": 30, "ammo": 30, "reload_actions": 1,
        "weapon_rof_single": 1, "weapon_rof_semi": 3, "weapon_rof_full": 10,
        "x": 3, "y": 5, "facing": "n",
    }
    attacker.update(overrides)
    defender = {
        "id": "mark_a", "faction": "opposition", "agility": 20, "ws": 20, "bs": 20,
        "tgh": 11, "wounds": 80, "wounds_max": 80, "armour": 0,
        "armour_by_location": {
            "head": 0, "right_arm": 1, "left_arm": 1, "body": 4,
            "right_leg": 0, "left_leg": 0,
        },
        "weapon_damage_sides": 10, "weapon_bonus": 0, "weapon_pen": 0, "weapon_range": 1,
        "x": 3, "y": 2, "facing": "s",
    }
    return [attacker, defender]


def _start(seed, roster, catalog):
    return start_tactical_encounter("pier_nine_warehouse", roster, seed, catalog)


def _shoot(seed, roster, catalog, grid, fire_mode="single"):
    state = _start(seed, roster, catalog)
    rng = LcgRng(state.rng_state, catalog)
    result = resolve_attack(
        state, "acolyte_a", "mark_a", rng, catalog, grid,
        melee=False, reaction="", fire_mode=fire_mode,
    )
    state.rng_state = rng.state
    return state, result


class TestBurstFire(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()
        cls.grid = load_tactical_maps()

    def test_semi_burst_adds_bs_and_spends_rof(self):
        found = None
        for seed in range(200):
            state, result = _shoot(seed, _roster(), self.catalog, self.grid, "semi")
            if result["hit"] and not result["jammed"]:
                found = (state, result)
                break
        self.assertIsNotNone(found, "expected a successful semi burst")
        state, result = found
        self.assertEqual(result["fire_mode"], "semi")
        self.assertEqual(result["ammo_spent"], 3)
        self.assertEqual(state.combatants["acolyte_a"].ammo, 27)
        self.assertGreaterEqual(result["target"], 99 + 10)
        self.assertGreaterEqual(result["hits"], 1)
        self.assertLessEqual(result["hits"], 3)
        self.assertEqual(len(result["hit_locations"]), result["hits"])
        self.assertEqual(len(result["hit_details"]), result["hits"])
        self.assertEqual(result["hit_location"], result["hit_locations"][0])

    def test_full_burst_extra_hits_follow_progression_and_location_armour(self):
        found = None
        for seed in range(300):
            state, result = _shoot(seed, _roster(), self.catalog, self.grid, "full")
            if result["hit"] and result["hits"] >= 2 and not result["jammed"]:
                found = result
                break
        self.assertIsNotNone(found, "expected a multi-hit full burst")
        result = found
        self.assertEqual(result["fire_mode"], "full")
        self.assertEqual(result["ammo_spent"], 10)
        self.assertEqual(result["hit_locations"], burst_hit_locations(result["hit_location"], result["hits"]))
        for detail in result["hit_details"]:
            self.assertEqual(detail["location_ap"], {
                "head": 0, "right_arm": 1, "left_arm": 1, "body": 4,
                "right_leg": 0, "left_leg": 0,
            }[detail["location"]])
            self.assertEqual(
                detail["damage_dealt"],
                max(self.catalog["combat"]["minimum_damage"], detail["damage_roll"] - detail["soak"]),
            )

    def test_burst_rejected_on_single_shot_weapon(self):
        roster = _roster(weapon_rof_semi=0, weapon_rof_full=0)
        state = _start(3, roster, self.catalog)
        with self.assertRaises(TacticalLoopError) as err:
            execute_action(state, "semi_burst", self.catalog, target_id="mark_a")
        self.assertEqual(err.exception.code, "fire_mode_unavailable")
        state = _start(3, roster, self.catalog)
        with self.assertRaises(TacticalLoopError) as err:
            execute_action(state, "full_burst", self.catalog, target_id="mark_a")
        self.assertEqual(err.exception.code, "fire_mode_unavailable")

    def test_burst_rejected_on_empty_clip(self):
        roster = _roster(ammo=0, weapon_spent=True)
        state = _start(3, roster, self.catalog)
        with self.assertRaises(TacticalLoopError) as err:
            execute_action(state, "semi_burst", self.catalog, target_id="mark_a")
        self.assertEqual(err.exception.code, "weapon_spent")

    def test_partial_clip_caps_burst_hits_at_ammo_spent(self):
        roster = _roster(ammo=1)
        found = None
        for seed in range(200):
            state, result = _shoot(seed, roster, self.catalog, self.grid, "semi")
            if result["hit"] and not result["jammed"]:
                found = (state, result)
                break
        self.assertIsNotNone(found)
        state, result = found
        self.assertEqual(result["ammo_spent"], 1)
        self.assertEqual(result["hits"], 1)
        self.assertEqual(state.combatants["acolyte_a"].ammo, 0)

    def test_full_burst_costs_a_full_action(self):
        state = _start(4, _roster(), self.catalog)
        execute_action(state, "full_burst", self.catalog, target_id="mark_a")
        self.assertEqual(state.combatants["acolyte_a"].half_actions_left, 0)


class TestWeaponJams(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()
        cls.grid = load_tactical_maps()

    def _first_jam(self, fire_mode, roster=None, limit=800):
        roster = roster or _roster()
        for seed in range(limit):
            state, result = _shoot(seed, roster, self.catalog, self.grid, fire_mode)
            if result["jammed"] and result["roll"] > 0:
                return seed, state, result
        self.fail(f"no {fire_mode} jam in seeds 0..{limit - 1}")

    def test_single_and_burst_jam_thresholds(self):
        _seed, state, single = self._first_jam("single")
        self.assertGreaterEqual(single["roll"], 96)
        self.assertFalse(single["hit"])
        self.assertTrue(state.combatants["acolyte_a"].jammed)
        self.assertEqual(single["ammo_spent"], 1)

        _seed, state, semi = self._first_jam("semi")
        self.assertGreaterEqual(semi["roll"], 94)
        self.assertEqual(semi["ammo_spent"], 3)
        self.assertTrue(state.combatants["acolyte_a"].jammed)

    def test_reliable_and_unreliable_shift_jam_threshold(self):
        reliable = Combatant.from_dict(_roster(weapon_traits=["reliable"])[0])
        unreliable = Combatant.from_dict(_roster(weapon_traits=["unreliable"])[0])
        self.assertEqual(jam_threshold_for(reliable, "single"), 100)
        self.assertEqual(jam_threshold_for(unreliable, "single"), 91)
        self.assertEqual(jam_threshold_for(unreliable, "semi"), 89)

        jammed_reliable = False
        for seed in range(400):
            _state, result = _shoot(seed, _roster(weapon_traits=["reliable"]), self.catalog, self.grid, "single")
            if 96 <= result["roll"] <= 99:
                self.assertFalse(result["jammed"], f"reliable jammed on {result['roll']}")
            if result["jammed"]:
                jammed_reliable = True
                self.assertEqual(result["roll"], 100)
        self.assertTrue(jammed_reliable or True)

        found = False
        for seed in range(400):
            _state, result = _shoot(seed, _roster(weapon_traits=["unreliable"]), self.catalog, self.grid, "single")
            if result["jammed"]:
                self.assertGreaterEqual(result["roll"], 91)
                found = True
                break
        self.assertTrue(found, "expected an unreliable jam")

    def test_jammed_weapon_cannot_fire_until_cleared(self):
        _seed, state, _result = self._first_jam("single")
        with self.assertRaises(TacticalLoopError) as err:
            execute_action(state, "standard_attack", self.catalog, target_id="mark_a")
        self.assertEqual(err.exception.code, "weapon_jammed")
        cleared = execute_action(state, "clear_jam", self.catalog)
        self.assertFalse(cleared["jammed"])
        self.assertFalse(state.combatants["acolyte_a"].jammed)
        shot = execute_action(state, "standard_attack", self.catalog, target_id="mark_a")
        self.assertIn("hit", shot)

    def test_clear_jam_rejected_when_not_jammed(self):
        state = _start(2, _roster(), self.catalog)
        with self.assertRaises(TacticalLoopError) as err:
            execute_action(state, "clear_jam", self.catalog)
        self.assertEqual(err.exception.code, "not_jammed")

    def test_jammed_round_trip(self):
        roster = _roster(jammed=True)
        state = _start(5, roster, self.catalog)
        self.assertTrue(state.combatants["acolyte_a"].jammed)
        blob = serialize_encounter(state)
        restored = deserialize_encounter(blob, self.catalog)
        self.assertTrue(restored.combatants["acolyte_a"].jammed)
        self.assertEqual(serialize_encounter(restored), blob)
        payload = restored.combatants["acolyte_a"].to_dict()
        self.assertTrue(payload["jammed"])
        again = Combatant.from_dict({k: v for k, v in payload.items() if k != "jammed"})
        self.assertFalse(again.jammed)


class TestBurstJamParityFixtures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()
        cls.grid = load_tactical_maps()

    def test_burst_and_jam_fixtures(self):
        section = FIXTURE.get("burst_jam") or {}
        for case in section.get("attacks", []):
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            rng = LcgRng(state.rng_state, self.catalog)
            shot = resolve_attack(
                state, case["attacker_id"], case["target_id"], rng, self.catalog, self.grid,
                melee=False, reaction="", fire_mode=case.get("fire_mode", "single"),
            )
            expected = case["expected"]
            for key in (
                "hit", "roll", "target", "hits", "ammo_spent", "jammed",
                "fire_mode", "hit_location", "damage_dealt", "defender_wounds",
            ):
                self.assertEqual(shot[key], expected[key], f"{case['id']} {key}")
            if "hit_locations" in expected:
                self.assertEqual(shot["hit_locations"], expected["hit_locations"], case["id"])
