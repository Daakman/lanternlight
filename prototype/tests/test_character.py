import random, unittest
from prototype.data_loader import load_all
from prototype.character import generate_character, default_allocation


class TestCharacter(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_generation_applies_homeworld_and_career(self):
        rng = random.Random(1)
        c = generate_character(self.data, rng, "Test", "blight_world", "line_trooper")
        # blight: tgh+10, agil+10, int-10 ; line_trooper: bs+10, tgh+10, str+10
        self.assertGreaterEqual(c.characteristics["tgh"], 30 + 20)
        self.assertIn("resistance", c.skills)
        self.assertIn("sunlance_rifle", c.gear)
        self.assertEqual(c.fate_points, 3)
        self.assertGreaterEqual(c.max_wounds, 1)

    def test_explicit_allocations(self):
        rng = random.Random(2)
        alloc = ["ws", "ws", "bs", "bs", "agil", "per"]
        c = generate_character(self.data, rng, "Test", "spire_city", "lawkeeper", alloc)
        self.assertEqual(c.characteristics["ws"], 30 + 10 + 10)  # base + career + 2x5

    def test_allocation_validation(self):
        rng = random.Random(3)
        with self.assertRaises(ValueError):
            generate_character(self.data, rng, "Test", "spire_city", "lawkeeper", ["ws", "ws", "ws", "bs", "bs", "agil"])
        with self.assertRaises(ValueError):
            generate_character(self.data, rng, "Test", "spire_city", "lawkeeper", ["ws", "bs"])

    def test_default_allocation_is_six_and_valid(self):
        hw = next(h for h in self.data["homeworlds"]["homeworlds"] if h["id"] == "foundry_world")
        car = next(c for c in self.data["careers"]["careers"] if c["id"] == "scholar")
        alloc = default_allocation(self.data, hw, car)
        self.assertEqual(len(alloc), 6)
        from collections import Counter
        self.assertTrue(all(n <= 2 for n in Counter(alloc).values()))

    def test_unknown_ids_raise(self):
        with self.assertRaises(KeyError):
            generate_character(self.data, random.Random(1), "X", "nope", "lawkeeper")
        with self.assertRaises(KeyError):
            generate_character(self.data, random.Random(1), "X", "spire_city", "nope")

    def test_skill_test_uses_difficulty_penalty(self):
        # Force roll 55 via stub: tens 5, units 5 -> 55.
        class Stub:
            def randint(self, a, b):
                return {0: 5, 1: 5}[a]
        c = generate_character(self.data, random.Random(4), "Test", "spire_city", "scholar")
        c.characteristics["int"] = 30; c.skills["lore_fall"] = 10  # target = 40 at Normal
        result = c.skill_test(self.data, Stub(), "lore_fall", "normal")
        self.assertEqual(result.roll, 55)
        self.assertFalse(result.success)


if __name__ == "__main__":
    unittest.main()
