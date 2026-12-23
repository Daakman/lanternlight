"""Hit locations, burst location progression, per-location armour and
critical-injury lookups (Pass 2). Mirrored in tests/Lanternfall.Tests/Program.cs;
shared fixtures live in tests/parity_fixtures.json."""
import copy
import unittest

from prototype.character import Character
from prototype.combat import (burst_hit_locations, hit_location,
                              lookup_critical_injury, melee_attack,
                              ranged_attack)
from prototype.data_loader import by_id, load_all

_DEFAULT = {"ws": 40, "bs": 40, "str": 30, "tgh": 30, "agil": 40,
            "int": 30, "per": 30, "wp": 30, "fel": 30}
_DAMAGE_TYPES = ("impact", "rending", "energy", "explosive")
_LOCATIONS = ("head", "right_arm", "left_arm", "body", "right_leg", "left_leg")


class QueueRng:
    def __init__(self, values): self.values = list(values)
    def randint(self, a, b):
        v = self.values.pop(0); assert a <= v <= b, f"{v} not in [{a},{b}]"; return v


def char(name, wounds=100, armour=0, armour_by_location=None, critical_damage=0,
         **overrides):
    chars = dict(_DEFAULT); chars.update(overrides)
    return Character(name=name, homeworld_id="n/a", career_id="fixture",
                     characteristics=chars, skills={}, max_wounds=wounds,
                     wounds=wounds, armour_rating=armour,
                     armour_by_location=dict(armour_by_location or {}),
                     critical_damage=critical_damage)


class TestHitLocation(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_digit_reversal_examples(self):
        # 01 -> 10 (right_arm), 10 -> 01 (head), 04 -> 40 (body),
        # 27 -> 72 (right_leg), 100 -> 00 counted as 100 (left_leg).
        self.assertEqual(hit_location(self.data, 1), "right_arm")
        self.assertEqual(hit_location(self.data, 10), "head")
        self.assertEqual(hit_location(self.data, 4), "body")
        self.assertEqual(hit_location(self.data, 27), "right_leg")
        self.assertEqual(hit_location(self.data, 100), "left_leg")

    def test_band_boundaries(self):
        # Reversed values on each band edge: 6/7, 18/19, 30/31, 64/65, 82/83.
        expected = {
            2: "left_arm",     # reversed 20
            11: "right_arm",   # reversed 11
            12: "left_arm",    # reversed 21
            21: "right_arm",   # reversed 12
            13: "body",        # reversed 31
            31: "right_arm",   # reversed 13
            58: "left_leg",    # reversed 85
            85: "body",        # reversed 58
            68: "left_leg",    # reversed 86
            69: "left_leg",    # reversed 96
            70: "right_arm",   # reversed 07 -> 7
            71: "right_arm",   # reversed 17
            86: "right_leg",   # reversed 68
            87: "right_leg",   # reversed 78
            99: "left_leg",    # reversed 99
            20: "head",        # reversed 02 -> 2
        }
        for roll, location in expected.items():
            self.assertEqual(hit_location(self.data, roll), location, f"roll {roll}")

    def test_invalid_roll(self):
        for bad in (0, 101, -5):
            with self.assertRaises(ValueError):
                hit_location(self.data, bad)


class TestBurstHitLocations(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_six_hit_progressions_from_every_start(self):
        expected = {
            "head": ["head", "body", "right_arm", "body", "right_leg", "body"],
            "right_arm": ["right_arm", "body", "head", "body", "right_arm", "right_leg"],
            "left_arm": ["left_arm", "body", "head", "body", "left_arm", "right_leg"],
            "body": ["body", "right_arm", "body", "right_leg", "head", "body"],
            "right_leg": ["right_leg", "body", "right_arm", "body", "head", "right_leg"],
            "left_leg": ["left_leg", "body", "right_arm", "body", "head", "left_leg"],
        }
        for start, locations in expected.items():
            self.assertEqual(burst_hit_locations(self.data, start, 6), locations, start)

    def test_more_hits_than_list_stays_on_last_location(self):
        self.assertEqual(
            burst_hit_locations(self.data, "head", 8),
            ["head", "body", "right_arm", "body", "right_leg", "body", "body", "body"])
        self.assertEqual(
            burst_hit_locations(self.data, "left_leg", 8),
            ["left_leg", "body", "right_arm", "body", "head", "left_leg", "left_leg", "left_leg"])
        self.assertEqual(burst_hit_locations(self.data, "body", 9)[-3:],
                         ["body", "body", "body"])

    def test_zero_and_single_hit(self):
        self.assertEqual(burst_hit_locations(self.data, "head", 0), [])
        self.assertEqual(burst_hit_locations(self.data, "body", 1), ["body"])

    def test_empty_progression_list_uses_default(self):
        data = copy.deepcopy(self.data)
        data["combat"]["burst_location_progression"]["head"] = []
        self.assertEqual(
            burst_hit_locations(data, "head", 6),
            ["head", "body", "right_arm", "body", "right_leg", "body"])


class TestCriticalInjuryLookup(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_every_damage_type_location_and_severity(self):
        raw = {(e["damage_type"], e["location"], e["severity"]): e
               for e in self.data["criticals"]["critical_injuries"]}
        self.assertEqual(len(raw), 240)
        descriptions = set()
        for damage_type in _DAMAGE_TYPES:
            for location in _LOCATIONS:
                for severity in range(1, 11):
                    injury = lookup_critical_injury(self.data, damage_type, location, severity)
                    self.assertIsNotNone(injury, (damage_type, location, severity))
                    self.assertEqual(injury.damage_type, damage_type)
                    self.assertEqual(injury.location, location)
                    self.assertEqual(injury.severity, severity)
                    self.assertEqual(injury.fatal, raw[(damage_type, location, severity)]["instant_death"])
                    self.assertEqual(injury.effects, raw[(damage_type, location, severity)]["effects"])
                    self.assertTrue(injury.description)
                    descriptions.add(injury.description)
        self.assertEqual(len(descriptions), 240)  # no templated duplicates

    def test_severity_clamps_to_1_10(self):
        self.assertEqual(lookup_critical_injury(self.data, "energy", "body", 0).severity, 1)
        self.assertEqual(lookup_critical_injury(self.data, "energy", "body", 99).severity, 10)
        self.assertEqual(lookup_critical_injury(self.data, "energy", "body", -3).severity, 1)

    def test_unknown_type_or_location_returns_none(self):
        self.assertIsNone(lookup_critical_injury(self.data, "bogus", "head", 5))
        self.assertIsNone(lookup_critical_injury(self.data, "impact", "bogus", 5))

    def test_fatal_entries_are_only_head_and_body_severity_10(self):
        fatal = [(dt, loc) for dt in _DAMAGE_TYPES for loc in _LOCATIONS
                 if lookup_critical_injury(self.data, dt, loc, 10).fatal]
        self.assertEqual(sorted(fatal),
                         sorted((dt, loc) for dt in _DAMAGE_TYPES for loc in ("head", "body")))


class TestHitLocationAttacks(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_head_hit_uses_per_location_armour(self):
        # Roll 10 -> head; head armour 4, pen 0: (5+3)-2-4 = 2.
        res = ranged_attack(self.data, QueueRng([0, 10, 5]), char("A"),
                            char("D", armour_by_location={"head": 4}),
                            "sunlance_rifle", fire_mode="single")
        self.assertTrue(res.hit)
        self.assertEqual(res.hit_location, "head")
        self.assertEqual(res.hit_locations, ["head"])
        self.assertEqual(res.damage_dealt, 2)

    def test_body_hit_falls_back_to_scalar_armour(self):
        # Roll 13 -> reversed 31 -> body; scalar armour 2, pen 0: (5+3)-2-2 = 4.
        res = ranged_attack(self.data, QueueRng([1, 3, 5]), char("A"),
                            char("D", armour=2),
                            "sunlance_rifle", fire_mode="single")
        self.assertEqual(res.hit_location, "body")
        self.assertEqual(res.damage_dealt, 4)

    def test_zero_per_location_armour_overrides_scalar(self):
        # Roll 10 -> head; head armour 0 overrides scalar 2: (5+3)-2 = 6.
        res = ranged_attack(self.data, QueueRng([0, 10, 5]), char("A"),
                            char("D", armour=2, armour_by_location={"head": 0}),
                            "sunlance_rifle", fire_mode="single")
        self.assertEqual(res.hit_location, "head")
        self.assertEqual(res.damage_dealt, 6)

    def test_full_burst_reports_progression(self):
        # BS 50, roll 10 vs 70 -> 6 DoS -> 7 hits from head.
        res = ranged_attack(self.data, QueueRng([0, 10] + [5] * 7), char("A", bs=50),
                            char("D"), "sunlance_rifle", fire_mode="full")
        self.assertEqual(res.hits, 7)
        self.assertEqual(res.hit_location, "head")
        self.assertEqual(res.hit_locations,
                         ["head", "body", "right_arm", "body", "right_leg", "body", "body"])
        self.assertEqual(res.damage_dealt, 42)

    def test_critical_hit_reports_matching_injury(self):
        # 1 wound, roll 10 (head), die 5 -> damage 6: 1 wound + 5 critical.
        res = ranged_attack(self.data, QueueRng([0, 10, 5]), char("A"),
                            char("D", wounds=1), "sunlance_rifle", fire_mode="single")
        self.assertEqual(res.wounds_lost, 1)
        self.assertEqual(res.critical_gained, 5)
        self.assertEqual(len(res.critical_injuries), 1)
        injury = res.critical_injuries[0]
        self.assertEqual((injury.severity, injury.location, injury.damage_type),
                         (5, "head", "impact"))
        self.assertFalse(injury.fatal)
        self.assertEqual(injury.description,
                         lookup_critical_injury(self.data, "impact", "head", 5).description)

    def test_fatal_injury_reported_with_fatal_true(self):
        # Defender already at 9 critical damage; one more spills to 10.
        res = ranged_attack(self.data, QueueRng([0, 10, 5]), char("A"),
                            char("D", wounds=1, critical_damage=9),
                            "sunlance_rifle", fire_mode="single")
        self.assertEqual(res.critical_gained, 1)
        self.assertEqual(len(res.critical_injuries), 1)
        self.assertTrue(res.critical_injuries[0].fatal)
        self.assertEqual(res.critical_injuries[0].severity, 10)
        self.assertTrue(res.critical_injuries[0].instant_death)

    def test_severity_ten_fatal_critical_kills_immediately(self):
        defender = char("D", wounds=1, critical_damage=9)
        res = ranged_attack(self.data, QueueRng([0, 10, 5]), char("A"),
                            defender, "sunlance_rifle", fire_mode="single")
        self.assertTrue(res.critical_injuries[0].fatal)
        self.assertEqual(res.critical_injuries[0].severity, 10)
        self.assertEqual(defender.wounds, 0)
        self.assertEqual(defender.critical_damage, defender.max_critical_damage)
        self.assertTrue(defender.dead)
        self.assertTrue(defender.incapacitated)

    def test_cinder_charge_triggers_explosive_critical_injury(self):
        weapon = by_id(self.data["weapons"]["weapons"], "cinder_charge", "weapon")
        self.assertEqual(weapon["damage_type"], "explosive")
        defender = char("D", wounds=1)
        # 1d10+2, die 5, tgh 30: 5+2-2 = 5; 1 wound + 4 critical. Roll 10 -> head.
        res = ranged_attack(self.data, QueueRng([0, 10, 5]), char("A"),
                            defender, "cinder_charge", fire_mode="single")
        self.assertTrue(res.hit)
        self.assertEqual(res.hit_location, "head")
        self.assertEqual(len(res.critical_injuries), 1)
        injury = res.critical_injuries[0]
        self.assertEqual((injury.severity, injury.location, injury.damage_type),
                         (4, "head", "explosive"))
        self.assertEqual(injury.description,
                         lookup_critical_injury(self.data, "explosive", "head", 4).description)

    def test_melee_rending_critical_injury(self):
        # Serrated blade: die 4 + 4 + STR bonus 2 - TGH bonus 2 = 8;
        # 3 wounds -> 5 critical, roll 10 -> head, damage type rending.
        res = melee_attack(self.data, QueueRng([0, 10, 4]), char("A"),
                           char("D", wounds=3), "serrated_blade")
        self.assertEqual(res.damage_dealt, 8)
        self.assertEqual(len(res.critical_injuries), 1)
        self.assertEqual((res.critical_injuries[0].severity,
                          res.critical_injuries[0].location,
                          res.critical_injuries[0].damage_type),
                         (5, "head", "rending"))

    def test_miss_and_dodge_report_no_location(self):
        miss = ranged_attack(self.data, QueueRng([5, 10]), char("A"), char("D"),
                             "sunlance_rifle", fire_mode="single")
        self.assertFalse(miss.hit)
        self.assertEqual(miss.hit_location, "")
        self.assertEqual(miss.hit_locations, [])
        self.assertEqual(miss.critical_injuries, [])
        dodge = ranged_attack(self.data, QueueRng([0, 10, 0, 5]), char("A"),
                              char("D", agil=50), "sunlance_rifle",
                              fire_mode="single", defender_dodges=True)
        self.assertTrue(dodge.dodged)
        self.assertEqual(dodge.hit_location, "")
        self.assertEqual(dodge.hit_locations, [])
        self.assertEqual(dodge.critical_injuries, [])


if __name__ == "__main__":
    unittest.main()
