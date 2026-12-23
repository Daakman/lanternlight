"""Live adventure combat routes through tactical ranged/melee resolution."""
import unittest

from prototype.character import Character
from prototype.combat import CombatState
from prototype.data_loader import load_all
from prototype.main import resolve_live_attack


class QueueRng:
    def __init__(self, values): self.values = list(values)
    def randint(self, a, b):
        v = self.values.pop(0); assert a <= v <= b, f"{v} not in [{a},{b}]"; return v


def char(name, **overrides):
    chars = {"ws": 40, "bs": 40, "str": 30, "tgh": 30, "agil": 40,
             "int": 30, "per": 30, "wp": 30, "fel": 30}
    chars.update(overrides)
    return Character(name=name, homeworld_id="n/a", career_id="fixture",
                     characteristics=chars, skills={}, max_wounds=100, wounds=100)


class TestLiveCombat(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_ranged_live_attack_spends_ammo_and_can_jam(self):
        state = CombatState()
        res, status = resolve_live_attack(
            self.data, QueueRng([0, 10, 5]), char("A"), char("D"),
            "sunlance_rifle", state)
        self.assertEqual(status, "attack")
        self.assertTrue(res.hit)
        self.assertEqual(res.ammo_spent, 1)
        self.assertEqual(state.ammo_in_clip("sunlance_rifle", 30), 29)

        jammed, status = resolve_live_attack(
            self.data, QueueRng([9, 6]), char("A"), char("D"),
            "sunlance_rifle", state)
        self.assertEqual(status, "attack")
        self.assertTrue(jammed.jammed)
        cleared, status = resolve_live_attack(
            self.data, QueueRng([]), char("A"), char("D"),
            "sunlance_rifle", state)
        self.assertEqual(status, "cleared_jam")
        self.assertIsNone(cleared)
        self.assertFalse(state.is_jammed("sunlance_rifle"))

    def test_empty_clip_reloads_instead_of_firing(self):
        state = CombatState(); state.ammo_by_weapon["venom_pistol"] = 0
        res, status = resolve_live_attack(
            self.data, QueueRng([]), char("A"), char("D"),
            "venom_pistol", state)
        self.assertEqual(status, "reloaded")
        self.assertIsNone(res)
        self.assertEqual(state.ammo_in_clip("venom_pistol", 6), 6)

    def test_melee_live_attack_uses_melee_path(self):
        res, status = resolve_live_attack(
            self.data, QueueRng([0, 10, 4]), char("A"), char("D"),
            "serrated_blade", CombatState())
        self.assertEqual(status, "attack")
        self.assertTrue(res.hit)
        self.assertEqual(res.ammo_spent, 0)


if __name__ == "__main__":
    unittest.main()
