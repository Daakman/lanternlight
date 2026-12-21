import random, unittest
from prototype.data_loader import load_all
from prototype.character import generate_character
from prototype.progression import (advance_characteristic, advance_skill, award_xp,
                                    gain_corruption, gain_insanity, spend_fate)


class TestProgression(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def _char(self):
        return generate_character(self.data, random.Random(1), "Hero", "spire_city", "lawkeeper")

    def test_advance_costs_xp_and_adds_10(self):
        c = self._char(); award_xp(c, 100)
        self.assertTrue(advance_characteristic(self.data, c, "ws"))
        self.assertEqual(c.xp, 0); self.assertEqual(c.characteristic_advances["ws"], 1)

    def test_advance_requires_xp(self):
        self.assertFalse(advance_characteristic(self.data, self._char(), "ws"))

    def test_second_advance_costs_more(self):
        c = self._char(); award_xp(c, 100 + 200)
        self.assertTrue(advance_characteristic(self.data, c, "ws"))
        self.assertTrue(advance_characteristic(self.data, c, "ws"))
        self.assertEqual(c.xp, 0)

    def test_skill_advance(self):
        c = self._char(); award_xp(c, 100)
        self.assertTrue(advance_skill(self.data, c, "awareness"))
        self.assertEqual(c.skills["awareness"], 20)

    def test_fate_points(self):
        c = self._char(); self.assertTrue(spend_fate(c)); self.assertEqual(c.fate_points, 2)
        c.fate_points = 0; self.assertFalse(spend_fate(c))

    def test_corruption_thresholds_and_cap(self):
        c = self._char()
        self.assertEqual(gain_corruption(c, 12), [10])
        self.assertEqual(gain_corruption(c, 200), [20, 30, 40, 50, 60, 70, 80, 90, 100])
        self.assertEqual(c.corruption, 100)
        self.assertEqual(gain_insanity(c, 5), [])


if __name__ == "__main__":
    unittest.main()
