"""Critical injuries on the tactical loop."""
import json
import pathlib
import unittest

from prototype.tactical_loop import (
    Combatant,
    DAMAGE_TYPES,
    HIT_LOCATIONS,
    LcgRng,
    clamp_critical_severity,
    deserialize_encounter,
    lookup_critical_injury,
    max_critical_damage,
    resolve_attack,
    serialize_encounter,
    start_tactical_encounter,
    load_turn_order,
)
from prototype.tactical_grid import load_tactical_maps

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "tactical_loop_parity_fixtures.json").read_text(encoding="utf-8"))
CRITICALS = json.loads((ROOT / "data" / "criticals.json").read_text(encoding="utf-8"))


def _roster(**defender_overrides):
    attacker = {
        "id": "acolyte_a", "faction": "lanternate", "agility": 40, "ws": 40, "bs": 99,
        "tgh": 35, "wounds": 20, "wounds_max": 20, "armour": 0,
        "weapon_damage_sides": 10, "weapon_bonus": 8, "weapon_pen": 0, "weapon_range": 24,
        "weapon_clip": 30, "ammo": 30, "reload_actions": 1,
        "weapon_rof_single": 1, "weapon_rof_semi": 3, "weapon_rof_full": 10,
        "weapon_damage_type": "impact",
        "x": 3, "y": 5, "facing": "n",
    }
    defender = {
        "id": "mark_a", "faction": "opposition", "agility": 20, "ws": 20, "bs": 20,
        "tgh": 11, "wounds": 4, "wounds_max": 12, "armour": 0,
        "weapon_damage_sides": 10, "weapon_bonus": 0, "weapon_pen": 0, "weapon_range": 1,
        "x": 3, "y": 2, "facing": "s",
    }
    defender.update(defender_overrides)
    return [attacker, defender]


def _shoot(seed, roster, catalog, grid, fire_mode="single"):
    state = start_tactical_encounter("pier_nine_warehouse", roster, seed, catalog)
    rng = LcgRng(state.rng_state, catalog)
    result = resolve_attack(
        state, "acolyte_a", "mark_a", rng, catalog, grid,
        melee=False, reaction="", fire_mode=fire_mode,
    )
    state.rng_state = rng.state
    return state, result


def _first_hit(roster, catalog, grid, fire_mode="single", limit=400):
    for seed in range(limit):
        state, result = _shoot(seed, roster, catalog, grid, fire_mode)
        if result["hit"] and not result["jammed"]:
            return seed, state, result
    raise AssertionError("expected a successful hit")


class TestCriticalLookup(unittest.TestCase):
    def test_table_covers_every_type_location_and_severity(self):
        self.assertEqual(len(CRITICALS["critical_injuries"]), 240)
        for damage_type in DAMAGE_TYPES:
            for location in HIT_LOCATIONS:
                for severity in range(1, 11):
                    entry = lookup_critical_injury(damage_type, location, severity)
                    self.assertIsNotNone(entry, f"{damage_type} {location} {severity}")
                    self.assertEqual(entry["damage_type"], damage_type)
                    self.assertEqual(entry["location"], location)
                    self.assertEqual(entry["severity"], severity)
                    self.assertTrue(entry["description"])

    def test_severity_clamps_above_table_max(self):
        self.assertEqual(clamp_critical_severity(0), 1)
        self.assertEqual(clamp_critical_severity(14), max_critical_damage())
        high = lookup_critical_injury("rending", "head", 18)
        ten = lookup_critical_injury("rending", "head", 10)
        self.assertEqual(high["severity"], 10)
        self.assertEqual(high["description"], ten["description"])
        self.assertTrue(high["instant_death"])

    def test_missing_damage_type_defaults_to_impact(self):
        entry = lookup_critical_injury("", "body", 3)
        self.assertEqual(entry["damage_type"], "impact")


class TestCriticalDamage(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()
        cls.grid = load_tactical_maps()

    def test_overflow_past_zero_wounds_adds_critical_damage(self):
        _seed, state, result = _first_hit(_roster(wounds=2), self.catalog, self.grid)
        defender = state.combatants["mark_a"]
        self.assertEqual(result["defender_wounds"], 0)
        self.assertGreater(result["damage_dealt"], 2)
        self.assertEqual(result["critical_gained"], result["damage_dealt"] - 2)
        self.assertEqual(defender.critical_damage, result["critical_gained"])
        self.assertTrue(result["critical_injuries"])
        injury = result["critical_injuries"][0]
        self.assertEqual(injury["location"], result["hit_location"])
        self.assertEqual(injury["severity"], defender.critical_damage)
        self.assertFalse(defender.alive)
        self.assertFalse(defender.dead)
        self.assertIn("downed", defender.conditions)

    def test_hit_on_downed_combatant_raises_cumulative_severity(self):
        roster = _roster(wounds=0, critical_damage=2)
        roster[1]["alive"] = False
        _seed, state, result = _first_hit(roster, self.catalog, self.grid)
        defender = state.combatants["mark_a"]
        self.assertEqual(result["defender_wounds"], 0)
        self.assertEqual(result["critical_gained"], result["damage_dealt"])
        self.assertEqual(defender.critical_damage, 2 + result["damage_dealt"])
        self.assertEqual(result["critical_injuries"][0]["severity"], min(10, defender.critical_damage))

    def test_lookup_uses_weapon_damage_type_and_hit_location(self):
        for damage_type in DAMAGE_TYPES:
            roster = _roster(wounds=1)
            roster[0]["weapon_damage_type"] = damage_type
            _seed, _state, result = _first_hit(roster, self.catalog, self.grid)
            injury = result["critical_injuries"][0]
            expected = lookup_critical_injury(damage_type, result["hit_location"], injury["severity"])
            self.assertEqual(injury["damage_type"], damage_type)
            self.assertEqual(injury["description"], expected["description"])

    def test_severity_clamps_when_overflow_exceeds_ten(self):
        roster = _roster(wounds=0, critical_damage=8)
        roster[1]["alive"] = False
        roster[0]["weapon_bonus"] = 12
        _seed, state, result = _first_hit(roster, self.catalog, self.grid)
        self.assertGreaterEqual(state.combatants["mark_a"].critical_damage, 10)
        self.assertEqual(result["critical_injuries"][0]["severity"], 10)

    def test_mechanical_effects_stun_fatigue_blood_loss_and_death(self):
        roster = _roster(wounds=0, critical_damage=3)
        roster[1]["alive"] = False
        roster[0]["weapon_damage_type"] = "rending"
        found = None
        for seed in range(500):
            state, result = _shoot(seed, roster, self.catalog, self.grid)
            if result["hit"] and result["hit_location"] == "head" and result["critical_injuries"]:
                found = (state, result)
                break
        self.assertIsNotNone(found, "expected a rending head critical")
        state, result = found
        defender = state.combatants["mark_a"]
        injury = result["critical_injuries"][0]
        effects = injury["effects"]
        if int(effects.get("stunned_rounds") or 0) > 0:
            self.assertIn("stunned", defender.conditions)
            self.assertEqual(defender.condition_rounds["stunned"], int(effects["stunned_rounds"]))
        if effects.get("bleeding"):
            self.assertIn("bleeding", defender.conditions)
        if int(effects.get("fatigue") or 0) > 0:
            self.assertGreaterEqual(defender.fatigue, int(effects["fatigue"]))
            self.assertIn("fatigued", defender.conditions)

        lethal = _roster(wounds=0, critical_damage=9)
        lethal[1]["alive"] = False
        lethal[0]["weapon_damage_type"] = "impact"
        killed = None
        for seed in range(500):
            state, result = _shoot(seed, lethal, self.catalog, self.grid)
            if result["hit"] and result["hit_location"] == "head" and result["critical_injuries"]:
                killed = (state, result)
                break
        self.assertIsNotNone(killed, "expected a fatal head critical")
        state, result = killed
        self.assertTrue(result["critical_injuries"][0]["fatal"])
        self.assertTrue(state.combatants["mark_a"].dead)
        self.assertEqual(state.combatants["mark_a"].critical_damage, max_critical_damage())
        self.assertFalse(state.combatants["mark_a"].alive)

    def test_burst_stops_when_a_hit_downs_the_target(self):
        roster = _roster(wounds=3)
        found = None
        for seed in range(400):
            state, result = _shoot(seed, roster, self.catalog, self.grid, "full")
            if result["hit"] and not result["jammed"] and result["hits"] >= 1:
                found = (state, result)
                if result["defender_wounds"] == 0:
                    break
        self.assertIsNotNone(found)
        state, result = found
        if result["defender_wounds"] == 0:
            self.assertLessEqual(result["hits"], 10)
            self.assertEqual(result["hits"], len(result["hit_details"]))
            self.assertTrue(state.combatants["mark_a"].wounds <= 0)

    def test_serialization_round_trip_of_critical_state(self):
        roster = _roster(wounds=0, critical_damage=4, fatigue=2)
        roster[1]["alive"] = False
        roster[1]["critical_injuries"] = [{
            "severity": 4, "location": "body", "damage_type": "impact",
            "description": "recorded", "effects": {"bleeding": True}, "fatal": False,
        }]
        roster[1]["disabled_limbs"] = ["right_leg"]
        roster[1]["weapon_damage_type"] = "rending"
        state = start_tactical_encounter("pier_nine_warehouse", roster, 4, self.catalog)
        blob = serialize_encounter(state)
        restored = deserialize_encounter(blob, self.catalog)
        self.assertEqual(serialize_encounter(restored), blob)
        mark = restored.combatants["mark_a"]
        self.assertEqual(mark.critical_damage, 4)
        self.assertEqual(mark.fatigue, 2)
        self.assertEqual(mark.disabled_limbs, ["right_leg"])
        self.assertEqual(mark.weapon_damage_type, "rending")
        self.assertEqual(mark.critical_injuries[0]["severity"], 4)
        legacy = Combatant.from_dict({
            "id": "legacy", "faction": "opposition", "agility": 20, "ws": 20, "bs": 20,
            "tgh": 20, "wounds": 8, "wounds_max": 8, "armour": 0,
            "weapon_damage_sides": 10, "weapon_bonus": 0, "weapon_pen": 0, "weapon_range": 1,
        })
        self.assertEqual(legacy.weapon_damage_type, "impact")
        self.assertEqual(legacy.critical_damage, 0)
        self.assertEqual(legacy.fatigue, 0)
        self.assertEqual(legacy.critical_injuries, [])
        self.assertFalse(legacy.dead)


class TestCriticalParityFixtures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()
        cls.grid = load_tactical_maps()

    def test_critical_attack_fixtures(self):
        section = FIXTURE.get("critical_injuries") or {}
        for case in section.get("attacks") or []:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            rng = LcgRng(state.rng_state, self.catalog)
            shot = resolve_attack(
                state, case["attacker_id"], case["target_id"], rng, self.catalog, self.grid,
                melee=False, reaction="", fire_mode=case.get("fire_mode", "single"),
            )
            expected = case["expected"]
            for key in (
                "hit", "roll", "hit_location", "damage_dealt", "defender_wounds",
                "critical_gained", "critical_damage", "defender_dead",
            ):
                self.assertEqual(shot[key], expected[key], f"{case['id']} {key}")
            self.assertEqual(
                [item["severity"] for item in shot["critical_injuries"]],
                expected["injury_severities"],
                case["id"],
            )
            self.assertEqual(
                [item["damage_type"] for item in shot["critical_injuries"]],
                expected["injury_damage_types"],
                case["id"],
            )
