"""Intro scene, undercover preparation, and suspicion-style failure feedback."""
import random
import unittest
from prototype.data_loader import load_all
from prototype.character import generate_character
from prototype.adventure import AdventureEngine, load_adventure


class GoodRng:
    def randint(self, a, b): return 1 if a == 1 else 0
class BadRng:
    def randint(self, a, b): return 10 if a == 1 else 9


def make_engine(rng=None):
    data = load_all(); adv = load_adventure(data, "first_case")
    spec = adv["party"][0]
    char = generate_character(data, random.Random(5), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, rng or random.Random(5), character=char, adventure_data=adv)


class TestIntro(unittest.TestCase):
    def test_game_starts_at_intro(self):
        self.assertEqual(make_engine().state["scene"], "intro")
    def test_intro_no_prison_cell_or_public_uniform_contradiction(self):
        adv = load_adventure(load_all(), "first_case")
        text = adv["scenes"]["intro"]["text"]
        self.assertNotIn("prison cell", text)
        self.assertIn("your retinue", text)
        self.assertIn("no public uniform", text)
        self.assertIn("private seal", text)
    def test_intro_explains_lanternate_role_and_situation(self):
        adv = load_adventure(load_all(), "first_case")
        text = adv["scenes"]["intro"]["text"]
        for needle in ('Lanternate', "Magister", "acolyte", "Dock 9", "Emberreach", "NAME", "PROOF", "ROUTE", "seal"):
            self.assertIn(needle, text, needle)
    def test_midnight_deadline_has_a_story_reason(self):
        adv = load_adventure(load_all(), "first_case")
        text = adv["scenes"]["intro"]["text"]
        for needle in ("transfer night", "out on the tide", "Harrowgate", "Questioning"):
            self.assertIn(needle, text, needle)
        self.assertIn("Harrowgate", adv["scenes"]["midnight"]["text"])
        self.assertIn("transfer", adv["scenes"]["midnight"]["text"].lower())
    def test_ask_last_chance_tells_the_harrowgate_story(self):
        engine = make_engine()
        result = engine.process_choice("ask_last_chance")
        self.assertTrue(result["ok"])
        self.assertIn("Harrowgate", result["result_text"])
        self.assertIn("I do not do thirds", result["result_text"])
        self.assertEqual(engine.state["scene"], "intro")
    def test_clock_names_the_transfer(self):
        self.assertIn("transfer goes through", make_engine().clock_text())
    def test_intro_leads_straight_to_safehouse(self):
        engine = make_engine()
        self.assertEqual(engine.process_choice("accept_assignment")["next"], "safehouse")


class TestUndercoverPrep(unittest.TestCase):
    def test_undercover_locked_until_wearing_dockhand_outfit(self):
        engine = make_engine(); engine.state["scene"] = "docks"
        self.assertFalse(engine.process_choice("go_undercover")["ok"])
        engine.state["flags"].append("undercover_prepared"); engine.state["outfit"] = "dockhand"
        self.assertTrue(engine.process_choice("go_undercover")["ok"])
    def test_wardrobe_dockhand_is_a_real_test(self):
        engine = make_engine(GoodRng()); engine.state["scene"] = "wardrobe"
        result = engine.process_choice("wear_dockhand")
        self.assertTrue(result.get("success"))
        self.assertEqual(engine.state["outfit"], "dockhand")
    def test_prepared_undercover_search_is_not_penalised(self):
        engine = make_engine(); engine.state["scene"] = "docks"
        engine.state["flags"].append("undercover_prepared"); engine.state["outfit"] = "dockhand"
        engine.process_choice("go_undercover")
        choice = next(c for c in engine.adv["scenes"]["docks"]["choices"] if c["id"] == "search_crates")
        self.assertEqual(engine._test_target(choice), 40)  # Awareness 40, no penalty once prepared


class TestFailureFeedback(unittest.TestCase):
    def test_failure_gives_suspicion_text_not_numbers(self):
        engine = make_engine(BadRng()); engine.state["scene"] = "docks"
        engine.state["flags"].append("undercover_prepared"); engine.state["outfit"] = "dockhand"
        engine.process_choice("go_undercover")
        result = engine.process_choice("bribe_workers")
        self.assertFalse(result["success"])
        self.assertIn("suspicious", result["escalation_text"].lower())
        self.assertNotIn("target", result["escalation_text"].lower())
    def test_exhausted_flag_when_retries_run_out(self):
        engine = make_engine(BadRng()); engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        engine.state["failed_attempts"]["search_crates"] = 3  # next target would be <= 0
        result = engine.process_choice("search_crates")
        self.assertFalse(result["success"])
        self.assertTrue(result.get("exhausted"))


if __name__ == "__main__":
    unittest.main()
