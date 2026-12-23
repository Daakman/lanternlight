"""Weapon / tactical combat upgrade: degrees, firing modes, ammo, jams,
aim, all-out, defensive stance, suppressive fire, rally, Lantern's Wrath."""
import copy
import unittest

from prototype.character import Character
from prototype.combat import (CombatState, all_out_attack, attack, clear_jam,
                              defensive_stance, full_aim, half_aim,
                              melee_attack, ranged_attack, rally, reload,
                              roll_damage_with_wrath, start_turn,
                              suppressive_fire)
from prototype.data_loader import load_all
from prototype.dice import resolve_test

_DEFAULT = {"ws": 40, "bs": 40, "str": 30, "tgh": 30, "agil": 40,
            "int": 30, "per": 30, "wp": 30, "fel": 30}


class QueueRng:
    def __init__(self, values): self.values = list(values)
    def randint(self, a, b):
        v = self.values.pop(0); assert a <= v <= b, f"{v} not in [{a},{b}]"; return v


def char(name, **overrides):
    chars = dict(_DEFAULT); chars.update(overrides)
    return Character(name=name, homeworld_id="n/a", career_id="fixture",
                     characteristics=chars, skills={}, max_wounds=100, wounds=100)


class TestDegrees(unittest.TestCase):
    def test_success_exact_and_failure(self):
        self.assertEqual(resolve_test(30, 50).degrees_of_success, 2)
        self.assertEqual(resolve_test(50, 50).degrees_of_success, 0)
        self.assertEqual(resolve_test(51, 50).degrees_of_success, 0)
        self.assertEqual(resolve_test(51, 50).degrees_of_failure, 0)
        self.assertEqual(resolve_test(60, 50).degrees_of_failure, 1)
        self.assertEqual(resolve_test(100, 50).degrees_of_failure, 5)
        self.assertEqual(resolve_test(100, 50).degrees_of_success, 0)
        r = resolve_test(100, 100)
        self.assertFalse(r.success); self.assertTrue(r.critical_failure)
        self.assertEqual(r.degrees_of_failure, 0)


class TestTactical(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_half_and_full_aim(self):
        state = CombatState()
        self.assertEqual(half_aim(self.data, state), 10); self.assertEqual(state.aim_bonus, 10)
        self.assertEqual(full_aim(self.data, state), 20); self.assertEqual(state.aim_bonus, 20)

    def test_aim_consumed_by_next_attack(self):
        full_aim(self.data, CombatState())  # sanity: no crash on a fresh state
        state = CombatState(); half_aim(self.data, state)
        res = ranged_attack(self.data, QueueRng([0, 10, 5]), char("A", bs=40), char("D"),
                            "sunlance_rifle", state, fire_mode="single")  # roll 10 vs 50
        self.assertTrue(res.hit); self.assertEqual(res.test_target, 50)
        self.assertEqual(state.aim_bonus, 0)

    def test_all_out_blocks_dodging_until_next_turn(self):
        state = CombatState()
        self.assertEqual(all_out_attack(self.data, state), 20)
        self.assertTrue(state.cannot_defend)
        # Defender with cannot_defend cannot dodge even when defender_dodges.
        defender_state = CombatState(); all_out_attack(self.data, defender_state)
        res = melee_attack(self.data, QueueRng([0, 10, 4]), char("A"), char("D", agil=90),
                           "serrated_blade", defender_state=defender_state, defender_dodges=True)
        self.assertTrue(res.hit); self.assertFalse(res.dodged)  # no dodge roll consumed
        start_turn(defender_state)
        self.assertFalse(defender_state.cannot_defend)
        res2 = melee_attack(self.data, QueueRng([0, 10, 0, 5]), char("A"), char("D", agil=90),
                            "serrated_blade", defender_state=defender_state, defender_dodges=True)
        self.assertTrue(res2.dodged)  # dodge works again next turn

    def test_all_out_melee_bonus(self):
        state = CombatState()
        res = melee_attack(self.data, QueueRng([2, 10, 4]), char("A"), char("D"),
                           "serrated_blade", attacker_state=state, all_out=True)  # roll 30 vs 60
        self.assertTrue(res.hit); self.assertEqual(res.test_target, 60)
        self.assertTrue(state.cannot_defend)
        with self.assertRaises(ValueError):
            melee_attack(self.data, QueueRng([]), char("A"), char("D"),
                         "sunlance_rifle", all_out=True)

    def test_defensive_stance(self):
        state = CombatState()
        self.assertEqual(defensive_stance(self.data, state), -20)
        self.assertTrue(state.defensive_stance)
        res = ranged_attack(self.data, QueueRng([2, 10]), char("A", bs=40), char("D"),
                            "sunlance_rifle", defender_state=state)  # roll 30 vs 20
        self.assertFalse(res.hit); self.assertEqual(res.test_target, 20)
        start_turn(state)
        self.assertFalse(state.defensive_stance)

    def test_brace_still_halves_damage(self):
        res = attack(self.data, QueueRng([0, 10, 5]), char("A"), char("D"),
                     "sunlance_rifle", defender_braced=True)  # (5+3)-2=6 -> braced 3
        self.assertEqual(res.damage_dealt, 3)

    def test_reload_and_clear_jam(self):
        state = CombatState()
        state.ammo_by_weapon["venom_pistol"] = 1
        state.jammed_weapons.add("venom_pistol")
        self.assertEqual(reload(self.data, state, "venom_pistol"), 1)
        self.assertEqual(state.ammo_in_clip("venom_pistol", 6), 6)
        self.assertTrue(state.is_jammed("venom_pistol"))  # reload does not unjam
        self.assertTrue(clear_jam(state, "venom_pistol"))
        self.assertFalse(clear_jam(state, "venom_pistol"))

    def test_missing_weapon_fields_use_defaults(self):
        data = copy.deepcopy(self.data)
        weapon = next(w for w in data["weapons"]["weapons"] if w["id"] == "venom_pistol")
        for key in ("rof", "clip", "reload_actions"):
            weapon.pop(key, None)
        state = CombatState()
        res = ranged_attack(data, QueueRng([0, 10, 5]), char("A", bs=40), char("D"),
                            "venom_pistol", state, fire_mode="single")
        self.assertTrue(res.hit)  # single works without rof/clip data
        with self.assertRaises(ValueError):
            ranged_attack(data, QueueRng([]), char("A"), char("D"), "venom_pistol",
                          state, fire_mode="semi")

    def test_suppressive_fire_and_rally(self):
        attacker, target = char("A", bs=50), char("T", wp=30)
        a_state, t_state = CombatState(), CombatState()
        res = suppressive_fire(self.data, QueueRng([0, 10, 2, 10]), attacker,
                               "sunlance_rifle", a_state, targets=[target], target_states=[t_state])
        # BS 50-20=30 roll 10 succeeds; WP 30-20=10 roll 20 fails -> pinned
        self.assertTrue(res.success); self.assertEqual(res.pinned_targets, ["T"])
        self.assertTrue(t_state.pinned)
        self.assertEqual(a_state.ammo_in_clip("sunlance_rifle", 30), 20)
        # Rally: WP test passes -> unpinned; fails -> stays pinned.
        self.assertTrue(rally(self.data, QueueRng([0, 10]), target, t_state).success)
        self.assertFalse(t_state.pinned)
        t_state.pinned = True
        self.assertFalse(rally(self.data, QueueRng([9, 10]), target, t_state).success)
        self.assertTrue(t_state.pinned)

    def test_suppressive_fire_requires_full_auto(self):
        with self.assertRaises(ValueError):
            suppressive_fire(self.data, QueueRng([]), char("A"), "venom_pistol",
                             CombatState(), targets=[char("T")])

    def test_partial_clip_caps_burst_hits_at_ammo_spent(self):
        state = CombatState(); state.ammo_by_weapon["sunlance_rifle"] = 2
        defender = char("D"); defender.wounds = defender.max_wounds = 100
        # Full auto: BS 50+20=70, roll 10, DoS 6 -> 7 hits before the ammo cap.
        res = ranged_attack(self.data, QueueRng([0, 10, 4, 5]), char("A", bs=50), defender,
                            "sunlance_rifle", state, fire_mode="full")
        self.assertTrue(res.hit); self.assertEqual(res.ammo_spent, 2); self.assertEqual(res.hits, 2)
        self.assertEqual(state.ammo_in_clip("sunlance_rifle", 30), 0)

    def test_unlimited_clip_never_runs_dry_but_jam_blocks_fire(self):
        state = CombatState()
        attacker, defender = char("A", bs=40), char("D")
        first = ranged_attack(self.data, QueueRng([9, 6]), attacker, defender,
                              "spark_caster", state, fire_mode="single")  # roll 96 jams
        self.assertTrue(first.jammed); self.assertTrue(state.is_jammed("spark_caster"))
        blocked = ranged_attack(self.data, QueueRng([]), attacker, defender,
                                "spark_caster", state, fire_mode="single")
        self.assertTrue(blocked.jammed); self.assertFalse(blocked.empty_clip)
        self.assertEqual(blocked.test_roll, 0)
        clear_jam(state, "spark_caster")
        again = ranged_attack(self.data, QueueRng([0, 10, 5]), attacker, defender,
                              "spark_caster", state, fire_mode="single")
        self.assertTrue(again.hit); self.assertFalse(again.empty_clip)
        self.assertEqual(again.ammo_spent, 1)

    def test_dodge_honours_critical_rolls(self):
        attacker = char("A", bs=40)
        low = char("D", agil=20)  # dodge target 0 after Hard -20
        dodged = ranged_attack(self.data, QueueRng([0, 10, 0, 1]), attacker, low,
                               "sunlance_rifle", defender_dodges=True)  # dodge 01 always succeeds
        self.assertTrue(dodged.dodged); self.assertFalse(dodged.hit)
        high = char("D", agil=120)  # dodge target 100; roll 100 always fails
        failed = ranged_attack(self.data, QueueRng([0, 10, 9, 10, 5]), attacker, high,
                               "sunlance_rifle", defender_dodges=True)
        self.assertTrue(failed.hit); self.assertFalse(failed.dodged)

    def test_all_out_attack_applies_bonus_without_all_out_flag(self):
        state = CombatState()
        self.assertEqual(all_out_attack(self.data, state), 20)
        res = melee_attack(self.data, QueueRng([4, 10, 4]), char("A"), char("D"),
                           "serrated_blade", attacker_state=state)  # roll 50 vs 60
        self.assertTrue(res.hit); self.assertEqual(res.test_target, 60)
        self.assertTrue(state.cannot_defend)
        self.assertEqual(state.all_out_bonus, 0)

    def test_suppressive_fire_rejects_mismatched_target_states(self):
        with self.assertRaises(ValueError):
            suppressive_fire(self.data, QueueRng([]), char("A"), "sunlance_rifle",
                             CombatState(), targets=[char("T1"), char("T2")],
                             target_states=[CombatState()])


class TestLanternsWrath(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_roll_damage_with_wrath_disabled_consumes_no_confirmations(self):
        total, extra = roll_damage_with_wrath(QueueRng([10]), "1d10+3", 40, enabled=False)
        self.assertEqual((total, extra), (13, 0))

    def test_roll_damage_with_wrath_chain_and_cap(self):
        # 10, confirm 30, extra 10, confirm 30, extra 3 -> 23 (+modifier 0)
        total, extra = roll_damage_with_wrath(
            QueueRng([10, 3, 10, 10, 3, 10, 3]), "1d10", 40)
        self.assertEqual((total, extra), (23, 2))

    def test_wrath_disabled_in_data_matches_old_behaviour(self):
        data = copy.deepcopy(self.data)
        data["combat"]["lanterns_wrath"]["enabled"] = False
        res = attack(data, QueueRng([0, 10, 10]), char("A"), char("D"), "sunlance_rifle")
        self.assertEqual(res.damage_dealt, 11)  # no confirmation roll consumed
        self.assertEqual(res.lanterns_wrath_extra_dice, 0)

    def test_wrath_missing_section_matches_old_behaviour(self):
        data = copy.deepcopy(self.data)
        del data["combat"]["lanterns_wrath"]
        res = attack(data, QueueRng([0, 10, 10]), char("A"), char("D"), "sunlance_rifle")
        self.assertEqual(res.damage_dealt, 11)
        self.assertEqual(res.lanterns_wrath_extra_dice, 0)

    def test_wrath_spillover_per_hit(self):
        # Burst of two hits; first hit maxes and confirms, defender has 5 wounds.
        defender = char("D"); defender.wounds = defender.max_wounds = 5
        defender.max_critical_damage = 100  # keep the crit pool from capping the expectation
        res = ranged_attack(self.data, QueueRng([0, 10, 10, 3, 10, 4, 5, 5]),
                            char("A", bs=40), defender, "venom_pistol",
                            fire_mode="semi")  # roll 10 vs 50, DoS 4 -> 3 hits capped? 1+4//2=3
        # hits: (10+4-2)=12 -> 5 wounds + 7 crit; then 5-2=3 crit on the
        # second head hit. Severity 10 is fatal, so the pool fills and the
        # third hit adds no further critical damage.
        self.assertEqual(res.hits, 3)
        self.assertEqual(res.damage_dealt, 18)
        self.assertEqual(res.wounds_lost, 5)
        self.assertEqual(res.critical_gained, 10)
        self.assertEqual(defender.critical_damage, defender.max_critical_damage)
        self.assertTrue(defender.dead)
        self.assertEqual(res.lanterns_wrath_extra_dice, 1)


if __name__ == "__main__":
    unittest.main()
