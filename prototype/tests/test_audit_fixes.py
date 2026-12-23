"""Regression tests for the PR audit high- and medium-severity rules fixes."""
import json
import pathlib
import random
import unittest

from prototype.campaign import load_campaign, start_campaign
from prototype.case_engine import (
    CaseEngineError, apply_choice, get_available_choices, load_case,
    resolve_pending_encounter, start_case,
)
from prototype.character import Character
from prototype.combat import make_enemy, ranged_attack
from prototype.data_loader import load_all
from prototype.equipment import equip_armour, unequip_armour
from prototype.party import MemberSnapshot
from prototype.tactical_loop import (
    TacticalLoopError, _resolve_test, current_combatant, execute_action,
    is_player_faction, load_turn_order, run_ai_turn, start_tactical_encounter,
)

ROOT = pathlib.Path(__file__).resolve().parents[2]
LOOP_FIXTURE = json.loads((ROOT / "tests" / "tactical_loop_parity_fixtures.json").read_text(encoding="utf-8"))

_DEFAULT = {"ws": 40, "bs": 40, "str": 30, "tgh": 30, "agil": 40,
            "int": 30, "per": 30, "wp": 30, "fel": 30}


class QueueRng:
    def __init__(self, values):
        self.values = list(values)

    def randint(self, a, b):
        v = self.values.pop(0)
        assert a <= v <= b, f"{v} not in [{a},{b}]"
        return v


def _char(name, **overrides):
    chars = dict(_DEFAULT)
    chars.update(overrides)
    return Character(
        name=name, homeworld_id="n/a", career_id="fixture",
        characteristics=chars, skills={}, max_wounds=100, wounds=100,
    )


class TestAuditFixes(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()
        cls.case = load_case()
        cls.catalog = load_turn_order()

    def test_h1_pending_encounter_blocks_progression_until_victory(self):
        state = start_case(self.case, seals=0)
        apply_choice(self.case, state, "depart_for_pier_nine")
        apply_choice(self.case, state, "demand_escort")
        apply_choice(self.case, state, "go_warehouse_loud")
        apply_choice(self.case, state, "force_warehouse")
        self.assertIsNotNone(state.pending_encounter)
        self.assertEqual(get_available_choices(self.case, state), [])
        with self.assertRaises(CaseEngineError) as blocked:
            apply_choice(self.case, state, "take_brand_after_fight")
        self.assertEqual(blocked.exception.code, "choice_unavailable")
        resolve_pending_encounter(state, "defeat")
        self.assertIsNotNone(state.pending_encounter)
        self.assertEqual(get_available_choices(self.case, state), [])
        resolve_pending_encounter(state, "victory")
        self.assertIsNone(state.pending_encounter)
        ids = [choice["id"] for choice in get_available_choices(self.case, state)]
        self.assertIn("take_brand_after_fight", ids)

    def test_h3_equipped_cuirass_applies_body_ap_in_hit_location_combat(self):
        defender = _char("D")
        result = equip_armour(defender, "riveted_plate_cuirass", self.data)
        self.assertTrue(result["ok"])
        self.assertEqual(defender.armour_by_location["body"], 6)
        self.assertEqual(defender.armour_rating, 6)
        # Roll 13 -> reversed 31 -> body; damage die 5; tgh 30; pen 0; AP 6:
        # (5+3)-2-6 = 0.
        armoured = ranged_attack(
            self.data, QueueRng([1, 3, 5]), _char("A"), defender,
            "sunlance_rifle", fire_mode="single",
        )
        self.assertTrue(armoured.hit)
        self.assertEqual(armoured.hit_location, "body")
        self.assertEqual(armoured.damage_dealt, 0)
        unequip_armour(defender, "riveted_plate_cuirass", self.data)
        self.assertEqual(defender.armour_by_location.get("body", 0), 0)
        bare = ranged_attack(
            self.data, QueueRng([1, 3, 5]), _char("A"), defender,
            "sunlance_rifle", fire_mode="single",
        )
        self.assertEqual(bare.damage_dealt, 6)

    def test_h4_tactical_loop_honours_01_and_100(self):
        self.assertTrue(_resolve_test(1, 0)["success"])
        self.assertTrue(_resolve_test(1, -10)["success"])
        self.assertFalse(_resolve_test(100, 120)["success"])
        self.assertFalse(_resolve_test(100, 100)["success"])

    def test_m2_spent_ranged_weapon_cannot_fire_until_reload(self):
        case = LOOP_FIXTURE["ranged"][0]
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
        target = state.combatants[case["target_id"]]
        target.wounds = 20
        target.wounds_max = 20
        actor_id = current_combatant(state).id
        first = execute_action(state, "standard_attack", self.catalog, target_id=case["target_id"])
        self.assertEqual(first["kind"], "ranged")
        self.assertTrue(state.combatants[actor_id].weapon_spent)
        with self.assertRaises(TacticalLoopError) as spent:
            execute_action(state, "standard_attack", self.catalog, target_id=case["target_id"])
        self.assertEqual(spent.exception.code, "weapon_spent")
        execute_action(state, "end_turn", self.catalog)
        guard = 0
        while state.status == "active" and current_combatant(state).id != actor_id and guard < 16:
            current = current_combatant(state)
            if is_player_faction(current.faction, self.catalog):
                execute_action(state, "end_turn", self.catalog)
            else:
                run_ai_turn(state, self.catalog)
            guard += 1
        self.assertEqual(current_combatant(state).id, actor_id)
        self.assertTrue(current_combatant(state).weapon_spent)
        execute_action(state, "reload", self.catalog)
        self.assertFalse(current_combatant(state).weapon_spent)

    def test_m6_start_campaign_uses_passed_data_dir(self):
        data_dir = ROOT / "data"
        campaign = load_campaign(data_dir=data_dir)
        state = start_campaign(campaign, seed=7, data_dir=data_dir)
        self.assertEqual(state.current_case_id, "ash_ledger")
        self.assertEqual(state.phase, "case")

    def test_m8_enemy_and_snapshot_armour_by_location_reach_combat(self):
        enemy = make_enemy(self.data, random.Random(1), "E", "armed_enforcer")
        self.assertEqual(enemy.armour_by_location["body"], 2)
        self.assertEqual(enemy.armour_by_location["head"], 2)
        snap = MemberSnapshot.from_character(enemy)
        self.assertEqual(snap.armour_by_location["body"], 2)
        restored = Character(
            name="R", homeworld_id="n/a", career_id="fixture",
            characteristics=dict(_DEFAULT), skills={},
        )
        snap.apply_to_character(restored)
        self.assertEqual(restored.armour_by_location["head"], 2)
        # Body hit vs AP 2: (5+3)-2-2 = 4.
        shot = ranged_attack(
            self.data, QueueRng([1, 3, 5]), _char("A"), restored,
            "sunlance_rifle", fire_mode="single",
        )
        self.assertEqual(shot.hit_location, "body")
        self.assertEqual(shot.damage_dealt, 4)


if __name__ == "__main__":
    unittest.main()
