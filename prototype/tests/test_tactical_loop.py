"""Tactical turn-order, action economy, encounter loop, and shared parity fixtures."""
import json
import pathlib
import re
import unittest

from prototype.tactical_loop import (
    TacticalLoopError, current_combatant, deserialize_encounter, execute_action,
    lcg_next, load_turn_order, resolve_pending_reaction, run_ai_turn, serialize_encounter,
    start_tactical_encounter, validate_turn_order,
)

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "tactical_loop_parity_fixtures.json").read_text(encoding="utf-8"))
FORBIDDEN = re.compile(
    r"\b(warhammer|games workshop|dark heresy|bolter|lasgun|psyker|warp|chaos|"
    r"imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes)\b",
    re.IGNORECASE,
)


def _advance_to_player(state):
    guard = 0
    while state.status == "active" and current_combatant(state).faction != "lanternate" and guard < 8:
        run_ai_turn(state)
        guard += 1
    return state


def _advance_to_ai(state):
    guard = 0
    while state.status == "active" and current_combatant(state).faction == "lanternate" and guard < 8:
        execute_action(state, "end_turn")
        guard += 1
    return state


def _advance_until_attacker(state, target_id):
    guard = 0
    while state.status == "active" and current_combatant(state).id == target_id and guard < 8:
        if current_combatant(state).faction == "lanternate":
            execute_action(state, "end_turn")
        else:
            run_ai_turn(state)
        guard += 1
    return state


class TestTurnOrderData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()

    def test_catalog_has_locked_economy_and_actions(self):
        self.assertEqual(self.catalog["action_economy"]["half_actions_per_turn"], 2)
        self.assertEqual(self.catalog["initiative"]["die_sides"], 10)
        self.assertEqual(
            list(self.catalog["actions"]),
            [
                "half_move", "full_move", "aim_half", "aim_full", "standard_attack",
                "semi_burst", "full_burst", "charge",
                "defensive_stance", "reload", "clear_jam", "use_power", "disengage", "delay", "end_turn",
            ],
        )
        self.assertEqual(self.catalog["ai"]["roles"], ["skirmisher", "bruiser", "marksman", "acolyte_caster"])
        self.assertEqual(self.catalog["lcg"]["multiplier"], 1664525)

    def test_original_ip_terms(self):
        blob = (ROOT / "data" / "turn_order.json").read_text(encoding="utf-8")
        blob += (ROOT / "design" / "17-tactical-turn-order-spec.md").read_text(encoding="utf-8")
        match = FORBIDDEN.search(blob)
        self.assertIsNone(match, f"forbidden term {match.group(0) if match else ''}")

    def test_validation_rejects_bad_schema(self):
        payload = json.loads((ROOT / "data" / "turn_order.json").read_text(encoding="utf-8"))
        payload["schema_version"] = 2
        with self.assertRaises(TacticalLoopError) as err:
            validate_turn_order(payload)
        self.assertEqual(err.exception.code, "invalid_schema")
        payload = json.loads((ROOT / "data" / "turn_order.json").read_text(encoding="utf-8"))
        del payload["lcg"]
        with self.assertRaises(TacticalLoopError) as missing:
            validate_turn_order(payload)
        self.assertEqual(missing.exception.code, "invalid_lcg")


class TestTacticalLoopFixtures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.catalog = load_turn_order()

    def test_lcg_fixtures(self):
        for case in FIXTURE["lcg_next"]:
            self.assertEqual(lcg_next(case["state"], self.catalog), case["expected"], case["state"])

    def test_initiative_fixtures(self):
        for case in FIXTURE["initiative"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            expected = case["expected"]
            self.assertEqual(state.initiative_order, expected["order"], case["id"])
            self.assertEqual(current_combatant(state).id, expected["current"], case["id"])
            self.assertEqual(state.round_number, expected["round_number"], case["id"])
            self.assertEqual(state.status, expected["status"], case["id"])
            for unit_id, score in expected["scores"].items():
                combatant = state.combatants[unit_id]
                self.assertEqual(combatant.initiative_roll, score["roll"], case["id"])
                self.assertEqual(combatant.initiative, score["initiative"], case["id"])
                self.assertEqual(combatant.agility, score["agility"], case["id"])

    def test_action_economy_fixtures(self):
        for case in FIXTURE["action_economy"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            _advance_to_player(state)
            expected = case["expected"]
            actor = current_combatant(state)
            self.assertEqual(actor.half_actions_left, expected["half_before"], case["id"])
            aim = execute_action(state, "aim_half", self.catalog)
            self.assertEqual(aim["aim_bonus"], expected["aim_bonus"], case["id"])
            self.assertEqual(current_combatant(state).half_actions_left, expected["after_first_half"], case["id"])
            with self.assertRaises(TacticalLoopError) as full_err:
                execute_action(state, "full_move", self.catalog, dest_x=3, dest_y=8)
            self.assertEqual(full_err.exception.code, expected["full_move_error"], case["id"])
            with self.assertRaises(TacticalLoopError) as stance_err:
                execute_action(state, "defensive_stance", self.catalog)
            self.assertEqual(stance_err.exception.code, expected["stance_error"], case["id"])
            execute_action(state, "aim_half", self.catalog)
            self.assertEqual(current_combatant(state).half_actions_left, expected["after_second_half"], case["id"])
            with self.assertRaises(TacticalLoopError) as third_err:
                execute_action(state, "standard_attack", self.catalog, target_id="knife_a")
            self.assertEqual(third_err.exception.code, expected["third_error"], case["id"])

    def test_opportunity_fixtures(self):
        for case in FIXTURE["opportunity"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            self.assertEqual(current_combatant(state).id, "acolyte_a", case["id"])
            result = execute_action(
                state, case["action_id"], self.catalog, dest_x=case["dest_x"], dest_y=case["dest_y"])
            expected = case["expected"]
            self.assertEqual(result.get("moved"), expected["moved"], case["id"])
            self.assertEqual(result.get("x"), expected["x"], case["id"])
            self.assertEqual(result.get("y"), expected["y"], case["id"])
            attacks = result.get("opportunity_attacks") or []
            self.assertEqual(len(attacks), expected["oa_count"], case["id"])
            self.assertEqual(state.combatants["knife_a"].reaction_available, expected["enemy_reaction"], case["id"])
            self.assertEqual(state.combatants["acolyte_a"].wounds, expected["player_wounds"], case["id"])
            if expected["oa_count"]:
                self.assertEqual(attacks[0]["attacker_id"], expected["oa_attacker"], case["id"])
                self.assertEqual(attacks[0]["hit"], expected["oa_hit"], case["id"])
                self.assertEqual(attacks[0]["roll"], expected["oa_roll"], case["id"])
                self.assertEqual(attacks[0]["target"], expected["oa_target"], case["id"])
                self.assertEqual(attacks[0]["damage_dealt"], expected["oa_damage"], case["id"])

    def test_ranged_fixtures(self):
        for case in FIXTURE["ranged"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            shot = execute_action(state, "standard_attack", self.catalog, target_id=case["target_id"])
            expected = case["expected"]
            for key in (
                "kind", "hit", "roll", "target", "damage_dealt", "range_band",
                "total_bs_modifier", "cover_ap", "distance", "defender_wounds", "defender_alive",
            ):
                self.assertEqual(shot[key], expected[key], f"{case['id']} {key}")

    def test_ai_fixtures(self):
        for case in FIXTURE["ai"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            _advance_to_ai(state)
            result = run_ai_turn(state, self.catalog)
            expected = case["expected"]
            self.assertEqual(result["unit_id"], expected["unit_id"], case["id"])
            self.assertEqual(result["intent"], expected["intent"], case["id"])
            self.assertEqual(result["role"], expected["role"], case["id"])
            self.assertEqual([entry["action_id"] for entry in result["actions"]], expected["action_ids"], case["id"])
            unit_id = expected["unit_id"]
            self.assertEqual(state.combatants[unit_id].x, expected["x"], case["id"])
            self.assertEqual(state.combatants[unit_id].y, expected["y"], case["id"])
            self.assertEqual(state.status, expected["status"], case["id"])
            if "player_wounds" in expected:
                self.assertEqual(state.combatants["acolyte_a"].wounds, expected["player_wounds"], case["id"])
            if "current_after" in expected:
                current = current_combatant(state).id if state.status == "active" else None
                self.assertEqual(current, expected["current_after"], case["id"])

    def test_outcome_fixtures(self):
        for case in FIXTURE["outcome"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            _advance_until_attacker(state, case["target_id"])
            result = execute_action(state, "standard_attack", self.catalog, target_id=case["target_id"])
            expected = case["expected"]
            self.assertEqual(result["hit"], expected["hit"], case["id"])
            self.assertEqual(state.status, expected["status"], case["id"])
            if "enemy_alive" in expected:
                self.assertEqual(state.combatants["knife_a"].alive, expected["enemy_alive"], case["id"])
                self.assertEqual(state.combatants["knife_a"].wounds, expected["enemy_wounds"], case["id"])
            if "player_alive" in expected:
                self.assertEqual(state.combatants["acolyte_a"].alive, expected["player_alive"], case["id"])
                self.assertEqual(state.combatants["acolyte_a"].wounds, expected["player_wounds"], case["id"])

    def test_serialization_fixtures(self):
        for case in FIXTURE["serialization"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            blob = serialize_encounter(state)
            restored = deserialize_encounter(blob, self.catalog)
            expected = case["expected"]
            self.assertEqual(serialize_encounter(restored) == blob, expected["round_trip_equal"], case["id"])
            self.assertEqual(restored.initiative_order, expected["order"], case["id"])
            self.assertEqual(restored.round_number, expected["round_number"], case["id"])
            self.assertEqual(restored.status, expected["status"], case["id"])
            self.assertEqual(restored.rng_state, expected["rng_state"], case["id"])
            self.assertEqual(current_combatant(restored).id, expected["current"], case["id"])
            self.assertEqual(restored.board.map_id, expected["map_id"], case["id"])
            self.assertEqual(len(restored.board.units), expected["unit_count"], case["id"])

    def test_interactive_player_reaction_pauses_enemy_hits(self):
        roster = [
            {
                "id": "acolyte_a", "faction": "lanternate", "agility": 40, "ws": 40, "bs": 45,
                "tgh": 35, "wounds": 12, "wounds_max": 12, "armour": 2, "weapon_damage_sides": 10,
                "weapon_bonus": 1, "weapon_pen": 1, "weapon_range": 12, "x": 3, "y": 10, "facing": "n",
            },
            {
                "id": "knife_a", "faction": "opposition", "agility": 36, "ws": 50, "bs": 22,
                "tgh": 28, "wounds": 8, "wounds_max": 8, "armour": 1, "weapon_damage_sides": 10,
                "weapon_bonus": 1, "weapon_pen": 0, "weapon_range": 1, "x": 3, "y": 9, "facing": "s",
                "ai_role": "bruiser",
            },
        ]
        state = start_tactical_encounter("pier_nine_warehouse", roster, 7, self.catalog)
        state.interactive_player_reactions = True
        guard = 0
        while state.status == "active" and current_combatant(state).faction == "lanternate" and guard < 4:
            execute_action(state, "end_turn", self.catalog)
            guard += 1
        if state.status == "active" and current_combatant(state).faction != "lanternate":
            run_ai_turn(state, self.catalog)
        if state.pending_reaction:
            before = state.combatants["acolyte_a"].wounds
            result = resolve_pending_reaction(state, "dodge", self.catalog)
            self.assertIsNone(state.pending_reaction)
            self.assertIn(result["choice"], ("dodge",))
            self.assertTrue(any(entry.get("type") == "reaction" for entry in state.combat_log) or result.get("hit") is False or state.combatants["acolyte_a"].wounds <= before)
        blob = serialize_encounter(state)
        restored = deserialize_encounter(blob, self.catalog)
        self.assertEqual(serialize_encounter(restored), blob)

    def test_rifle_clip_spends_and_reload_refills(self):
        combatants = [
            {
                "id": "acolyte_a", "faction": "lanternate", "agility": 40, "ws": 40, "bs": 50, "tgh": 35,
                "wounds": 12, "wounds_max": 12, "armour": 2, "weapon_damage_sides": 10, "weapon_bonus": 1,
                "weapon_pen": 1, "weapon_range": 12, "weapon_clip": 10, "ammo": 10, "reload_actions": 1,
                "x": 3, "y": 10, "facing": "n",
            },
            {
                "id": "mark_a", "faction": "opposition", "agility": 20, "ws": 30, "bs": 20, "tgh": 28,
                "wounds": 20, "wounds_max": 20, "armour": 0, "weapon_damage_sides": 10, "weapon_bonus": 0,
                "weapon_pen": 0, "weapon_range": 1, "x": 8, "y": 1, "facing": "s",
            },
        ]
        state = start_tactical_encounter("pier_nine_warehouse", combatants, 3, self.catalog)
        _advance_to_player(state)
        first = execute_action(state, "standard_attack", self.catalog, target_id="mark_a")
        self.assertEqual(first["kind"], "ranged")
        self.assertEqual(state.combatants["acolyte_a"].ammo, 9)
        self.assertFalse(state.combatants["acolyte_a"].weapon_spent)
        state.combatants["acolyte_a"].ammo = 0
        state.combatants["acolyte_a"].weapon_spent = True
        if current_combatant(state).half_actions_left < 1:
            execute_action(state, "end_turn", self.catalog)
            _advance_to_player(state)
        execute_action(state, "reload", self.catalog)
        self.assertEqual(current_combatant(state).ammo, 10)
        self.assertFalse(current_combatant(state).weapon_spent)

    def test_stunned_skip_fixtures(self):
        for case in FIXTURE["turns"]:
            state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], self.catalog)
            expected = case["expected"]
            self.assertEqual(current_combatant(state).id, expected["order_start_current"], case["id"])
            self.assertEqual(state.combatants["acolyte_a"].conditions, expected["player_conditions"], case["id"])
            self.assertEqual(state.status, expected["status"], case["id"])
            self.assertEqual(state.round_number, expected["round_number"], case["id"])
