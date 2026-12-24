"""Parity: the Python engine must agree with tests/parity_fixtures.json,
which the C# suite reads too. Guards against the two ports drifting apart
on pure rules math."""
import json
import pathlib
import unittest

from prototype.dice import characteristic_bonus, resolve_test, roll_d100, roll_damage, roll_die

FIXTURE = json.loads((pathlib.Path(__file__).resolve().parents[2]
                      / "tests" / "parity_fixtures.json").read_text(encoding="utf-8"))


class QueueRng:
    def __init__(self, values):
        self.values = list(values)

    def randint(self, a, b):
        v = self.values.pop(0)
        assert a <= v <= b, f"stub value {v} outside [{a}, {b}]"
        return v


class TestParityFixtures(unittest.TestCase):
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


if __name__ == "__main__":
    unittest.main()
