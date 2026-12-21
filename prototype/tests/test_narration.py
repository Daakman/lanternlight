
"""Tests for outcome narration, one-time actions, and exhaustion locks."""
import random, unittest
from prototype.adventure import AdventureEngine, load_adventure
from prototype.character import generate_character
from prototype.data_loader import load_all


class SeqRng:
    def __init__(self, values): self.values = list(values)
    def randint(self, a, b):
        v = self.values.pop(0); assert a <= v <= b, f"{v} not in [{a},{b}]"; return v


def make_engine(rng):
    data = load_all(); adv = load_adventure(data, "first_case")
    spec = adv["party"][0]
    char = generate_character(data, SeqRng([5]), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, rng, character=char, adventure_data=adv)


class TestNarration(unittest.TestCase):
    def test_success_carries_result_text(self):
        engine = make_engine(SeqRng([0, 1]))  # roll 1: success
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        result = engine.process_choice("search_crates")
        self.assertTrue(result["success"])
        self.assertIn("bell-shaped metal token", result["result_text"])

    def test_failure_carries_fail_text(self):
        engine = make_engine(SeqRng([9, 10]))  # roll 100: fail
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        result = engine.process_choice("search_crates")
        self.assertFalse(result["success"])
        self.assertIn("work through the crates", result["fail_text"])

    def test_once_action_cannot_be_repeated(self):
        engine = make_engine(SeqRng([0, 1]))
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        self.assertTrue(engine.process_choice("search_crates")["ok"])
        again = engine.process_choice("search_crates")
        self.assertFalse(again["ok"])
        self.assertIn("already searched", again["error"])

    def test_exhausted_action_locks_out(self):
        # awareness 40, Normal: targets 40, 30, 20, 10, then 0 -> locked.
        engine = make_engine(SeqRng([9, 10] * 4))
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        for _ in range(4):
            self.assertFalse(engine.process_choice("search_crates")["success"])
        self.assertFalse(engine.process_choice("search_crates")["ok"])
        self.assertIn("exhausted", engine.process_choice("search_crates")["error"])

    def test_all_skill_choices_have_narration(self):
        adv = load_adventure(load_all(), "first_case")
        for scene in adv["scenes"].values():
            for ch in scene["choices"]:
                if ch.get("skill"):
                    self.assertTrue(ch.get("result_text"), ch["id"])
                    self.assertTrue(ch.get("fail_text"), ch["id"])


if __name__ == "__main__":
    unittest.main()
