import random
import unittest
from prototype.data_loader import load_all
from prototype.character import generate_character
from prototype.combat import attack, initiative, make_enemy, roll_damage


class QueueRng:
    def __init__(self, values): self.values = list(values)
    def randint(self, a, b):
        v = self.values.pop(0); assert a <= v <= b, f"{v} not in [{a},{b}]"; return v


class TestCombat(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def _player(self, seed=1):
        return generate_character(self.data, random.Random(seed), "Hero", "blight_world", "line_trooper")

    def test_damage_expression(self):
        self.assertEqual(roll_damage(QueueRng([7]), "1d10+3"), 10)
        self.assertEqual(roll_damage(QueueRng([2, 9]), "2d10"), 11)
        with self.assertRaises(ValueError): roll_damage(QueueRng([1]), "banana")

    def test_miss_on_high_roll(self):
        player, enemy = self._player(), make_enemy(self.data, random.Random(1), "E", "cultist_thug")
        # d100 tens 9, units 10 -> 100 critical failure -> guaranteed miss
        res = attack(self.data, QueueRng([9, 10]), player, enemy, "sunlance_rifle")
        self.assertFalse(res.hit); self.assertEqual(res.damage_dealt, 0)

    def test_hit_deals_damage_and_applies_toughness(self):
        player, enemy = self._player(), make_enemy(self.data, random.Random(1), "E", "cultist_thug")
        enemy.wounds = enemy.max_wounds = 20  # known total: no overkill, all damage hits wounds
        before = 20
        enemy.characteristics["tgh"] = 30  # bonus 2; armour 0, so (10+3) - 2 = 11
        # Damage die rolls max (10), so Lantern's Wrath asks for a confirmation
        # (stub 100 (critical failure) fails the hit target) and adds no extra die.
        res = attack(self.data, QueueRng([0, 1, 10, 9, 10]), player, enemy, "sunlance_rifle")
        self.assertTrue(res.hit)
        self.assertEqual(res.damage_dealt, 11)
        self.assertEqual(enemy.wounds, before - 11)

    def test_armour_blocks_below_penetration(self):
        player = self._player()
        enforcer = make_enemy(self.data, random.Random(1), "E", "armed_enforcer")  # armour 2
        enforcer.characteristics["tgh"] = 30  # bonus 2; pen 0 vs armour 2 -> (10+3) - 2 - 2 = 9
        # Damage die rolls max (10): Lantern's Wrath confirmation (stub 100) fails.
        res = attack(self.data, QueueRng([0, 1, 10, 9, 10]), player, enforcer, "sunlance_rifle")
        self.assertEqual(res.damage_dealt, 9)

    def test_initiative_bounds(self):
        player = self._player(); player.characteristics["agil"] = 30  # bonus 2 -> 20 + d10
        self.assertEqual(initiative(QueueRng([10]), player), 30)

    def test_incapacitation(self):
        _, enemy = self._player(), make_enemy(self.data, random.Random(1), "E", "cultist_thug")
        enemy.take_damage(enemy.max_wounds)
        self.assertTrue(enemy.incapacitated)


if __name__ == "__main__":
    unittest.main()
