"""Shared LCG range mapping: d100 coverage and even 2d10 characteristic totals."""
import unittest

from prototype.chargen import load_chargen_data, roll_characteristics
from prototype.tactical_loop import LcgRng, load_turn_order


class TestSharedLcgRange(unittest.TestCase):
    def test_tactical_d100_covers_every_face(self):
        catalog = load_turn_order()
        seen = set()
        for seed in range(200):
            rng = LcgRng(seed, catalog)
            for _ in range(500):
                seen.add(rng.d100())
        self.assertEqual(seen, set(range(1, 101)))

    def test_rolled_characteristics_include_even_2d10_totals(self):
        data = load_chargen_data()
        found_even = False
        for seed in range(1000):
            rolled = roll_characteristics(data, "ash_hab_stacks", seed=seed)
            if any(total % 2 == 0 for total in rolled["base_rolls"].values()):
                found_even = True
                break
        self.assertTrue(found_even, "rolled 2d10 totals were all odd across seeds 0..999")
