
"""Phase 1.1 tests: wounds-buffer starting wounds + critical-damage pool."""
import random, unittest
from prototype.data_loader import load_all
from prototype.character import generate_character, starting_wounds
from prototype.combat import make_enemy


class FixedRng:
    """randint always returns the same value (valid for d5/die rolls)."""
    def __init__(self, value): self.value = value
    def randint(self, a, b):
        assert a <= self.value <= b, f"{self.value} not in [{a},{b}]"
        return self.value


class TestPhase11(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_starting_wounds_formula(self):
        # base 6 + per-bonus 1 * bonus + d5(=5) + modifier 0
        self.assertEqual(starting_wounds(self.data, FixedRng(5), 30), 6 + 2 + 5)   # TGH 30 -> bonus 2
        self.assertEqual(starting_wounds(self.data, FixedRng(5), 60), 6 + 5 + 5)   # TGH 60 -> bonus 5
        self.assertEqual(starting_wounds(self.data, FixedRng(1), 30, modifier=-1), 6 + 2 + 1 - 1)

    def test_generated_character_has_buffered_wounds(self):
        # Spire City (-10 TGH) + Lawkeeper (+10 TGH) + default allocations; d5 forced to 5.
        c = generate_character(self.data, FixedRng(5), "Test", "spire_city", "lawkeeper")
        from prototype.dice import characteristic_bonus
        expected = 6 + characteristic_bonus(c.characteristics["tgh"]) + 5
        self.assertEqual(c.max_wounds, expected)
        self.assertEqual(c.max_critical_damage, 10)
        self.assertEqual(c.condition, "unhurt")

    def test_enemy_wounds_use_same_formula(self):
        e = make_enemy(self.data, FixedRng(3), "Thug", "cultist_thug")  # TGH 30, modifier 0
        self.assertEqual(e.max_wounds, 6 + 2 + 3)

    def test_overkill_spills_into_critical_pool(self):
        c = generate_character(self.data, random.Random(1), "Test", "spire_city", "lawkeeper")
        c.wounds = 3; c.critical_damage = 0
        out = c.take_damage(11)
        self.assertEqual((out.wounds_lost, out.critical_gained), (3, 8))
        self.assertEqual(c.wounds, 0)
        self.assertTrue(c.incapacitated)
        self.assertFalse(c.dead)          # down, not dead: the whole point of 1.1
        self.assertEqual(c.condition, "down")

    def test_damage_within_wounds_touches_no_critical(self):
        c = generate_character(self.data, random.Random(1), "Test", "spire_city", "lawkeeper")
        out = c.take_damage(4)
        self.assertEqual((out.wounds_lost, out.critical_gained), (4, 0))
        self.assertEqual(c.condition, "wounded")

    def test_critical_pool_caps_and_kills(self):
        c = generate_character(self.data, random.Random(1), "Test", "spire_city", "lawkeeper")
        c.wounds = 1; c.critical_damage = 0
        out = c.take_damage(25)
        self.assertEqual(out.critical_gained, 10)   # capped, not 24
        self.assertEqual(c.critical_damage, 10)
        self.assertTrue(c.dead)
        self.assertEqual(c.condition, "dead")

    def test_severe_threshold(self):
        c = generate_character(self.data, random.Random(1), "Test", "spire_city", "lawkeeper")
        c.wounds = 20; c.max_wounds = 20; c.critical_damage = 4
        c.take_damage(1)  # wounds 19, crit still 4
        self.assertEqual(c.condition, "wounded")
        c.wounds = 0  # simulate prior damage leaving crit at 4 -> down takes precedence
        self.assertEqual(c.condition, "down")


if __name__ == "__main__":
    unittest.main()
