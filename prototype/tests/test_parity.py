"""Parity: the Python engine must agree with tests/parity_fixtures.json,
which the C# suite reads too. Guards against the two ports drifting apart
on pure rules math."""
import json
import pathlib
import unittest

from prototype.combat import (CombatState, attack, burst_hit_locations,
                              clear_jam, hit_location, lookup_critical_injury,
                              melee_attack, ranged_attack, reload,
                              suppressive_fire, roll_damage)
from prototype.character import Character
from prototype.data_loader import load_all, by_id
from prototype.dice import characteristic_bonus, resolve_test, roll_d100, roll_die

FIXTURE = json.loads((pathlib.Path(__file__).resolve().parents[2]
                      / "tests" / "parity_fixtures.json").read_text(encoding="utf-8"))

_DEFAULT_CHARS = {"ws": 40, "bs": 40, "str": 30, "tgh": 30, "agil": 40,
                  "int": 30, "per": 30, "wp": 30, "fel": 30}


def _char(name, overrides=None, wounds=100, armour=0, armour_by_location=None,
          critical_damage=0):
    chars = dict(_DEFAULT_CHARS)
    chars.update(overrides or {})
    return Character(name=name, homeworld_id="n/a", career_id="fixture",
                     characteristics=chars, skills={}, max_wounds=wounds,
                     wounds=wounds, armour_rating=armour,
                     armour_by_location=dict(armour_by_location or {}),
                     critical_damage=critical_damage)


def _state(spec):
    state = CombatState()
    if not spec:
        return state
    if "aim_bonus" in spec:
        state.aim_bonus = spec["aim_bonus"]
    if "defensive_stance" in spec:
        state.defensive_stance = spec["defensive_stance"]
    if "cannot_defend" in spec:
        state.cannot_defend = spec["cannot_defend"]
    if "pinned" in spec:
        state.pinned = spec["pinned"]
    if "initial_ammo" in spec:
        # Caller supplies the weapon id via a sentinel key filled in below.
        state.ammo_by_weapon[spec["_weapon_id"]] = spec["initial_ammo"]
    if spec.get("jammed"):
        state.jammed_weapons.add(spec["_weapon_id"])
    return state


class QueueRng:
    def __init__(self, values):
        self.values = list(values)

    def randint(self, a, b):
        v = self.values.pop(0)
        assert a <= v <= b, f"stub value {v} outside [{a}, {b}]"
        return v


class TestParityFixtures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_characteristic_bonus(self):
        for case in FIXTURE["characteristic_bonus"]:
            self.assertEqual(characteristic_bonus(case["value"]), case["expected"], case)

    def test_roll_d100(self):
        for case in FIXTURE["roll_d100"]:
            self.assertEqual(roll_d100(QueueRng(case["values"])), case["expected"], case)

    def test_resolve_test(self):
        for case in FIXTURE["resolve_test"]:
            r = resolve_test(case["roll"], case["target"])
            for field in ("success", "critical_success", "critical_failure",
                          "dramatic_success", "dramatic_failure",
                          "degrees_of_success", "degrees_of_failure"):
                self.assertEqual(getattr(r, field), case[field], f"{case} {field}")
            self.assertEqual(r.margin, case["target"] - case["roll"])

    def test_roll_damage(self):
        for case in FIXTURE["roll_damage"]:
            self.assertEqual(roll_damage(QueueRng(case["values"]), case["expression"]),
                             case["expected"], case)

    def test_roll_die(self):
        for case in FIXTURE["roll_die"]:
            self.assertEqual(roll_die(QueueRng(case["values"]), case["sides"]), case["expected"], case)

    def test_ranged_attack(self):
        for case in FIXTURE["ranged_attack"]:
            attacker = _char("Attacker", case.get("attacker"))
            defender = _char("Defender", case.get("defender"))
            weapon = by_id(self.data["weapons"]["weapons"], case["weapon_id"], "weapon")
            a_spec = dict(case.get("attacker_state", {})); a_spec["_weapon_id"] = case["weapon_id"]
            d_spec = dict(case.get("defender_state", {})); d_spec["_weapon_id"] = case["weapon_id"]
            a_state, d_state = _state(a_spec), _state(d_spec)
            res = ranged_attack(self.data, QueueRng(case["values"]), attacker, defender,
                                case["weapon_id"], a_state, d_state, fire_mode=case["fire_mode"],
                                defender_dodges=case.get("defender_dodges", False))
            exp = case["expected"]
            self.assertEqual(res.hit, exp["hit"], case["name"])
            self.assertEqual(res.dodged, exp["dodged"], case["name"])
            self.assertEqual(res.hits, exp["hits"], case["name"])
            self.assertEqual(res.damage_roll, exp["damage_roll"], case["name"])
            self.assertEqual(res.damage_dealt, exp["damage_dealt"], case["name"])
            self.assertEqual(res.wounds_lost, exp["wounds_lost"], case["name"])
            self.assertEqual(res.critical_gained, exp["critical_gained"], case["name"])
            self.assertEqual(res.test_roll, exp["test_roll"], case["name"])
            self.assertEqual(res.test_target, exp["test_target"], case["name"])
            self.assertEqual(res.ammo_spent, exp["ammo_spent"], case["name"])
            self.assertEqual(a_state.ammo_in_clip(case["weapon_id"], weapon["clip"]),
                             exp["ammo_remaining"], case["name"])
            self.assertEqual(res.jammed, exp["jammed"], case["name"])
            self.assertEqual(res.lanterns_wrath_extra_dice, exp["lanterns_wrath_extra_dice"], case["name"])
            self.assertEqual(res.empty_clip, exp["empty_clip"], case["name"])
            if "attacker_aim_after" in exp:
                self.assertEqual(a_state.aim_bonus, exp["attacker_aim_after"], case["name"])

    def test_ranged_attack_errors(self):
        for case in FIXTURE["ranged_attack_errors"]:
            with self.assertRaises(ValueError, msg=case):
                ranged_attack(self.data, QueueRng([]), _char("A"), _char("D"),
                              case["weapon_id"], fire_mode=case["fire_mode"])

    def test_melee_attack(self):
        for case in FIXTURE["melee_attack"]:
            attacker = _char("Attacker", case.get("attacker"))
            defender = _char("Defender", case.get("defender"))
            a_state = _state({**case.get("attacker_state", {}), "_weapon_id": case["weapon_id"]})
            d_state = _state({**case.get("defender_state", {}), "_weapon_id": case["weapon_id"]})
            res = melee_attack(self.data, QueueRng(case["values"]), attacker, defender,
                               case["weapon_id"], a_state, d_state,
                               all_out=case.get("all_out", False))
            exp = case["expected"]
            self.assertEqual(res.hit, exp["hit"], case["name"])
            self.assertEqual(res.hits, exp["hits"], case["name"])
            self.assertEqual(res.damage_roll, exp["damage_roll"], case["name"])
            self.assertEqual(res.damage_dealt, exp["damage_dealt"], case["name"])
            self.assertEqual(res.wounds_lost, exp["wounds_lost"], case["name"])
            self.assertEqual(res.critical_gained, exp["critical_gained"], case["name"])
            self.assertEqual(res.test_roll, exp["test_roll"], case["name"])
            self.assertEqual(res.test_target, exp["test_target"], case["name"])
            self.assertEqual(res.lanterns_wrath_extra_dice, exp["lanterns_wrath_extra_dice"], case["name"])
            if "attacker_cannot_defend_after" in exp:
                self.assertEqual(a_state.cannot_defend, exp["attacker_cannot_defend_after"], case["name"])

    def test_lanterns_wrath(self):
        for case in FIXTURE["lanterns_wrath"]:
            res = attack(self.data, QueueRng(case["values"]), _char("Attacker"), _char("Defender"),
                         case["weapon_id"])
            exp = case["expected"]
            self.assertEqual(res.hit, exp["hit"], case["name"])
            self.assertEqual(res.hits, exp["hits"], case["name"])
            self.assertEqual(res.damage_roll, exp["damage_roll"], case["name"])
            self.assertEqual(res.damage_dealt, exp["damage_dealt"], case["name"])
            self.assertEqual(res.wounds_lost, exp["wounds_lost"], case["name"])
            self.assertEqual(res.critical_gained, exp["critical_gained"], case["name"])
            self.assertEqual(res.test_roll, exp["test_roll"], case["name"])
            self.assertEqual(res.test_target, exp["test_target"], case["name"])
            self.assertEqual(res.lanterns_wrath_extra_dice, exp["lanterns_wrath_extra_dice"], case["name"])

    def test_suppressive_fire(self):
        for case in FIXTURE["suppressive_fire"]:
            attacker = _char("Attacker", case.get("attacker"))
            targets = [_char(t["name"], {"wp": t["wp"]}) for t in case["targets"]]
            states = [CombatState() for _ in targets]
            a_spec = dict(case.get("attacker_state", {})); a_spec["_weapon_id"] = case["weapon_id"]
            a_state = _state(a_spec)
            res = suppressive_fire(self.data, QueueRng(case["values"]), attacker, case["weapon_id"],
                                   a_state, targets=targets, target_states=states)
            exp = case["expected"]
            weapon = by_id(self.data["weapons"]["weapons"], case["weapon_id"], "weapon")
            self.assertEqual(res.success, exp["success"], case["name"])
            self.assertEqual(res.jammed, exp["jammed"], case["name"])
            self.assertEqual(res.empty_clip, exp["empty_clip"], case["name"])
            self.assertEqual(res.ammo_spent, exp["ammo_spent"], case["name"])
            self.assertEqual(a_state.ammo_in_clip(case["weapon_id"], weapon["clip"]),
                             exp["ammo_remaining"], case["name"])
            self.assertEqual(res.test_roll, exp["test_roll"], case["name"])
            self.assertEqual(res.test_target, exp["test_target"], case["name"])
            self.assertEqual(res.pinned_targets, exp["pinned_targets"], case["name"])

    def test_suppressive_fire_errors(self):
        for case in FIXTURE["suppressive_fire_errors"]:
            with self.assertRaises(ValueError, msg=case):
                suppressive_fire(self.data, QueueRng([]), _char("A"), case["weapon_id"],
                                 targets=[_char("D")])

    def test_reload_and_clear_jam(self):
        for case in FIXTURE["reload_and_clear_jam"]:
            weapon = by_id(self.data["weapons"]["weapons"], case["weapon_id"], "weapon")
            state = CombatState()
            if case["initial_ammo"]:
                state.ammo_by_weapon[case["weapon_id"]] = case["initial_ammo"]
            if case["initially_jammed"]:
                state.jammed_weapons.add(case["weapon_id"])
            self.assertEqual(reload(self.data, state, case["weapon_id"]), case["reload_cost"], case)
            self.assertEqual(state.ammo_in_clip(case["weapon_id"], weapon["clip"]),
                             case["ammo_after_reload"], case)
            self.assertEqual(clear_jam(state, case["weapon_id"]), case["clear_jam_result"], case)
            self.assertEqual(state.is_jammed(case["weapon_id"]), case["jammed_after_clear"], case)


    def test_hit_locations(self):
        for case in FIXTURE["hit_locations"]:
            self.assertEqual(hit_location(self.data, case["roll"]), case["expected"], case)

    def test_burst_location_progression(self):
        for case in FIXTURE["burst_location_progression"]:
            self.assertEqual(
                burst_hit_locations(self.data, case["starting_location"], case["hit_count"]),
                case["expected"], case)

    def test_critical_injury_lookups(self):
        for case in FIXTURE["critical_injury_lookups"]:
            injury = lookup_critical_injury(self.data, case["damage_type"],
                                            case["location"], case["severity"])
            exp = case["expected"]
            if exp is None:
                self.assertIsNone(injury, case)
                continue
            self.assertIsNotNone(injury, case)
            self.assertEqual(injury.severity, exp["severity"], case)
            self.assertEqual(injury.location, exp["location"], case)
            self.assertEqual(injury.damage_type, exp["damage_type"], case)
            self.assertEqual(injury.description, exp["description"], case)
            self.assertEqual(injury.effects, exp["effects"], case)
            self.assertEqual(injury.fatal, exp["fatal"], case)

    def test_hit_location_attacks(self):
        for case in FIXTURE["hit_location_attacks"]:
            attacker = _char("Attacker", case.get("attacker"))
            spec = case.get("defender") or {}
            chars = {k: v for k, v in spec.items()
                     if k not in ("armour", "armour_by_location", "wounds", "critical_damage")}
            defender = _char("Defender", chars, wounds=spec.get("wounds", 100),
                             armour=spec.get("armour", 0),
                             armour_by_location=spec.get("armour_by_location"),
                             critical_damage=spec.get("critical_damage", 0))
            if case.get("kind") == "melee":
                res = melee_attack(self.data, QueueRng(case["values"]), attacker, defender,
                                   case["weapon_id"])
            else:
                res = ranged_attack(self.data, QueueRng(case["values"]), attacker, defender,
                                    case["weapon_id"], fire_mode=case["fire_mode"],
                                    defender_dodges=case.get("defender_dodges", False))
            exp = case["expected"]
            for field in ("hit", "dodged", "hits", "damage_roll", "damage_dealt",
                          "wounds_lost", "critical_gained", "test_roll", "test_target",
                          "hit_location", "hit_locations"):
                self.assertEqual(getattr(res, field), exp[field], f"{case['name']} {field}")
            self.assertEqual(len(res.critical_injuries), len(exp["critical_injuries"]),
                             case["name"])
            for got, want in zip(res.critical_injuries, exp["critical_injuries"]):
                self.assertEqual(got.severity, want["severity"], case["name"])
                self.assertEqual(got.location, want["location"], case["name"])
                self.assertEqual(got.damage_type, want["damage_type"], case["name"])
                self.assertEqual(got.description, want["description"], case["name"])
                self.assertEqual(got.effects, want["effects"], case["name"])
                self.assertEqual(got.fatal, want["fatal"], case["name"])


if __name__ == "__main__":
    unittest.main()
