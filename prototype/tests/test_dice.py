import unittest
from prototype.dice import characteristic_bonus, resolve_test, roll_d100


class StubRng:
    """Returns queued randint values in order; asserts requested ranges."""
    def __init__(self, values): self.values = list(values)
    def randint(self, a, b):
        v = self.values.pop(0)
        assert a <= v <= b, f"stub value {v} outside [{a},{b}]"
        return v


class TestDice(unittest.TestCase):
    def test_bonus_tens_digit(self):
        self.assertEqual(characteristic_bonus(1), 0)
        self.assertEqual(characteristic_bonus(10), 0)
        self.assertEqual(characteristic_bonus(11), 1)
        self.assertEqual(characteristic_bonus(45), 4)
        self.assertEqual(characteristic_bonus(60), 5)
        self.assertEqual(characteristic_bonus(100), 9)

    def test_d100_range_and_composition(self):
        self.assertEqual(roll_d100(StubRng([0, 1])), 1)
        self.assertEqual(roll_d100(StubRng([9, 10])), 100)
        self.assertEqual(roll_d100(StubRng([4, 7])), 47)

    def test_roll_under_and_crits(self):
        self.assertTrue(resolve_test(50, 50).success)
        self.assertFalse(resolve_test(51, 50).success)
        self.assertTrue(resolve_test(1, 5).critical_success)
        r = resolve_test(100, 100); self.assertFalse(r.success); self.assertTrue(r.critical_failure)
        self.assertTrue(resolve_test(40, 50).dramatic_success)
        self.assertTrue(resolve_test(60, 50).dramatic_failure)
        self.assertFalse(resolve_test(51, 50).dramatic_failure)

    def test_critical_rolls_ignore_extreme_targets(self):
        low = resolve_test(1, 0)
        self.assertTrue(low.success); self.assertTrue(low.critical_success)
        high = resolve_test(100, 120)
        self.assertFalse(high.success); self.assertTrue(high.critical_failure)
        self.assertTrue(resolve_test(1, -10).success)
        self.assertFalse(resolve_test(100, 100).success)

    def test_invalid_roll(self):
        with self.assertRaises(ValueError): resolve_test(0, 50)
        with self.assertRaises(ValueError): resolve_test(101, 50)


if __name__ == "__main__":
    unittest.main()
