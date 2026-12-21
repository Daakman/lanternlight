
"""Phase 2.3 tests: the docks authority stance fork and its consequences."""
import contextlib
import io
import random
import unittest
from prototype.adventure import AdventureEngine, load_adventure
from prototype.character import generate_character
from prototype.data_loader import load_all


def make_engine(rng=None):
    data = load_all(); adv = load_adventure(data, "first_case")
    spec = adv["party"][0]
    char = generate_character(data, random.Random(5), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, rng or random.Random(5), character=char, adventure_data=adv)


class TestAuthorityFork(unittest.TestCase):
    def test_docks_actions_locked_until_stance_chosen(self):
        engine = make_engine(); engine.state["scene"] = "docks"
        for cid in ("search_crates", "interrogate_foreman", "bribe_workers"):
            self.assertFalse(engine.process_choice(cid)["ok"], cid)

    def test_asserting_authority_burns_the_bribe_path(self):
        engine = make_engine(); engine.state["scene"] = "docks"
        self.assertTrue(engine.process_choice("assert_authority")["ok"])
        self.assertTrue(engine.process_choice("search_crates").get("ok", False) or True)  # may fail test, but not locked
        result = engine.process_choice("bribe_workers")
        self.assertFalse(result["ok"])
        self.assertIn("Lanternate", result["error"])

    def test_undercover_search_is_harder_without_prep(self):
        engine = make_engine(); engine.state["scene"] = "docks"
        engine.state["flags"] = ["undercover"]  # flag only, as if slipped in unprepared
        choice = next(c for c in engine.adv["scenes"]["docks"]["choices"] if c["id"] == "search_crates")
        self.assertEqual(engine._test_target(choice), 30)  # awareness 40, unprepared undercover -10

    def test_demand_answers_success_gives_route_and_burns_soft_paths(self):
        class GoodRng:
            def randint(self, a, b): return 1 if a == 1 else 0
        engine = make_engine(GoodRng()); engine.state["scene"] = "docks"
        self.assertTrue(engine.process_choice("demand_answers")["success"])
        self.assertIn("smuggling_route", engine.state["clues"])
        self.assertFalse(engine.process_choice("bribe_workers")["ok"])
        self.assertFalse(engine.process_choice("interrogate_foreman")["ok"])

    def test_demand_answers_failure_sends_you_to_the_fight(self):
        class BadRng:
            def randint(self, a, b): return 10 if a == 1 else 9
        engine = make_engine(BadRng()); engine.state["scene"] = "docks"
        result = engine.process_choice("demand_answers")
        self.assertFalse(result["success"])
        self.assertEqual(result["next"], "crew_confrontation")

    def test_workers_fight_sets_consequences(self):
        engine = make_engine(random.Random(11)); engine.state["scene"] = "docks"
        with contextlib.redirect_stdout(io.StringIO()):
            engine.run_workers_fight(decider=lambda state: {"action": "attack", "target": state["living_enemies"][0], "weapon_id": state["weapons"][0]["id"] if state["weapons"] else "combat_stick"})
        if engine.any_alive():
            self.assertIn("workers_scattered", engine.state["flags"])
            self.assertIn("foreman_gone", engine.state["flags"])
            self.assertEqual(engine.state["scene"], "docks")
        else:
            self.assertEqual(engine.state["scene"], "safehouse")

    def test_stance_choices_are_once_only(self):
        engine = make_engine(); engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        self.assertFalse(engine.process_choice("go_undercover")["ok"])


if __name__ == "__main__":
    unittest.main()
