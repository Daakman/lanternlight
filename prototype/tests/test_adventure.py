
import random
import tempfile
import unittest
from pathlib import Path
from prototype.data_loader import load_all
from prototype.adventure import AdventureEngine, evaluate_ending, load_adventure
from prototype.character import generate_character


class StubRng:
    """Fixed d100: tens=0, units=1 -> roll 1 (always succeeds)."""
    def randint(self, a, b):
        return 1 if a == 1 else 0


class FailingRng(StubRng):
    """d100: tens=9, units=10 -> roll 100 (critical failure)."""
    def randint(self, a, b):
        return 10 if a == 1 else 9


def make_engine(rng=None):
    data = load_all()
    adv = load_adventure(data, "first_case")
    spec = adv["starting_character"]
    char = generate_character(data, random.Random(7), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, rng or StubRng(), char, adv)


class TestAdventure(unittest.TestCase):
    def test_confrontation_locked_without_clues(self):
        engine = make_engine()
        engine.state["scene"] = "safehouse"
        result = engine.process_choice("confront")
        self.assertFalse(result["ok"])

    def test_successful_search_grants_clue_and_xp(self):
        engine = make_engine()
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        before_xp = engine.character.xp
        result = engine.process_choice("search_crates")
        self.assertTrue(result["ok"])
        self.assertTrue(result["success"])
        self.assertIn("bell_token", engine.state["clues"])
        self.assertEqual(engine.character.xp, before_xp + 20)

    def test_failed_test_grants_nothing(self):
        engine = make_engine(rng=FailingRng())
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        result = engine.process_choice("search_crates")
        self.assertTrue(result["ok"])
        self.assertFalse(result["success"])
        self.assertNotIn("bell_token", engine.state["clues"])

    def test_flag_gate_for_informant_persuasion(self):
        engine = make_engine()
        engine.state["scene"] = "informant"
        self.assertFalse(engine.process_choice("persuade_informant")["ok"])
        engine.state["flags"].append("informant_willing")
        self.assertTrue(engine.process_choice("persuade_informant")["ok"])
        self.assertIn("culprit_name", engine.state["clues"])

    def test_unknown_choice_rejected(self):
        engine = make_engine()
        self.assertFalse(engine.process_choice("nope")["ok"])

    def test_save_load_roundtrip(self):
        engine = make_engine()
        engine.state.update(scene="docks", clues=["bell_token"], flags=["foreman_broken"])
        engine.character.xp = 55
        with tempfile.TemporaryDirectory() as tmp:
            path = str(Path(tmp) / "save.json")
            engine.save(path)
            loaded = AdventureEngine.load(engine.data, path, rng=StubRng())
        self.assertEqual(loaded.state["clues"], ["bell_token"])
        self.assertEqual(loaded.state["scene"], "docks")
        self.assertEqual(loaded.character.xp, 55)
        self.assertEqual(loaded.character.name, engine.character.name)
        self.assertEqual(loaded.character.characteristics, engine.character.characteristics)

    def test_ending_needs_name_and_ledger(self):
        data = load_all(); _adv = load_adventure(data, "first_case")
        char = generate_character(data, random.Random(1), "V", "blight_world", "line_trooper")
        self.assertEqual(evaluate_ending({"clues": ["culprit_name"]}, char)[0], "A Costly Arrest")
        self.assertEqual(evaluate_ending({"clues": ["culprit_name", "ledger_entry"]}, char)[0], "The Clean Purge")
        self.assertEqual(evaluate_ending({"clues": []}, char)[0], "A Messy Purge")
        char.wounds = 0
        self.assertEqual(evaluate_ending({"clues": ["culprit_name", "ledger_entry"]}, char)[0], "The Retinue Is Broken")


if __name__ == "__main__":
    unittest.main()
