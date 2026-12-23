"""Midnight clock, wardrobe outfits, knowledge plays, assistance, aftermath."""
import random
import unittest
from prototype.data_loader import load_all
from prototype.character import generate_character
from prototype.adventure import AdventureEngine, load_adventure, evaluate_ending


class GoodRng:
    def randint(self, a, b): return 1 if a == 1 else 0
class BadRng:
    def randint(self, a, b): return 10 if a == 1 else 9


def make_engine(rng=None, party=False):
    data = load_all(); adv = load_adventure(data, "first_case")
    if party:
        specs = adv["party"][:3]
        party_chars = [generate_character(data, random.Random(5 + i), s["name"], s["homeworld"], s["career"]) for i, s in enumerate(specs)]
        return AdventureEngine(data, rng or random.Random(5), adventure_data=adv, characters=party_chars)
    spec = adv["party"][0]
    return AdventureEngine(data, rng or random.Random(5), character=generate_character(data, random.Random(5), spec["name"], spec["homeworld"], spec["career"]), adventure_data=adv)


class TestClock(unittest.TestCase):
    def test_choices_consume_time(self):
        e = make_engine(GoodRng()); e.process_choice("accept_assignment")
        self.assertGreater(e.state["hours"], 0)
        self.assertIn("Time:", e.clock_text())
    def test_minor_actions_do_not_consume_time(self):
        # Asking friendly questions and changing clothes are free; only
        # travel and major actions (searching, interrogating) advance the
        # clock. Fate rerolls are covered in test_p2_fixes.
        e = make_engine(GoodRng())
        e.process_choice("ask_last_chance")
        e.process_choice("ask_bell")
        self.assertEqual(e.state["hours"], 0)
        e.process_choice("accept_assignment")  # travel: costs time
        self.assertGreater(e.state["hours"], 0)
        e.state["scene"] = "safehouse"
        e.process_choice("open_wardrobe")
        e.state["scene"] = "wardrobe"
        e.process_choice("wear_dockhand")
        e.process_choice("wear_uniform")
        e.process_choice("wear_armour")
        e.process_choice("close_wardrobe")
        self.assertEqual(e.state["hours"], 0.5)  # wardrobe changes are free
        e.state["scene"] = "docks"
        e.process_choice("assert_authority")
        self.assertEqual(e.state["hours"], 0.5)
        e.process_choice("search_crates")  # major action: costs time
        self.assertGreater(e.state["hours"], 0.5)

    def test_timeout_forces_debrief(self):
        e = make_engine(GoodRng()); e.state["hours"] = 9.6; e.state["scene"] = "safehouse"
        r = e.process_choice("to_docks")  # +0.5h -> past midnight
        self.assertTrue(e.state["timeout"])
        self.assertEqual(r["next"], "midnight")
        self.assertEqual(evaluate_ending(e.state, e.character)[0], "The Lanternate's Judgment")
        e.state["flags"].append("survived_timeout")
        self.assertEqual(evaluate_ending(e.state, e.character)[0], "Spared, Barely")
    def test_midnight_present_notebook_needs_two_clues(self):
        e = make_engine(GoodRng()); e.state["scene"] = "midnight"; e.state["clues"] = ["bell_token"]
        self.assertFalse(e.process_choice("present_notebook")["ok"])
        e.state["clues"].append("ledger_entry")
        r = e.process_choice("present_notebook")
        self.assertTrue(r["ok"])
        self.assertIn("survived_timeout", e.state["flags"])
    def test_confrontation_allowed_after_midnight_pressure(self):
        e = make_engine(GoodRng()); e.state["hours"] = 9.6; e.state["scene"] = "safehouse"
        e.state["clues"] = ["culprit_name"]
        self.assertEqual(e.process_choice("confront")["next"], "chapel_approach")


class TestWardrobe(unittest.TestCase):
    def test_outfits_switch_and_armour_applies(self):
        e = make_engine(GoodRng()); e.state["scene"] = "wardrobe"
        base = e.character.armour_rating
        e.process_choice("wear_armour")
        self.assertEqual(e.state["outfit"], "armour")
        self.assertEqual(e.character.armour_rating, base + 2)
        e.process_choice("wear_pilgrim")
        self.assertEqual(e.character.armour_rating, base)  # bonus removed on switch
    def test_uniform_boosts_demand(self):
        e = make_engine(GoodRng()); e.state["scene"] = "docks"; e.state["outfit"] = "uniform"
        choice = next(c for c in e.adv["scenes"]["docks"]["choices"] if c["id"] == "demand_answers")
        self.assertEqual(e._test_target(choice), e.character.characteristics["fel"] + e.character.skills.get("intimidation", 0) + 10)


class TestKnowledgePlays(unittest.TestCase):
    def test_show_token_to_foreman_gives_route(self):
        e = make_engine(GoodRng()); e.state["scene"] = "docks"; e.state["clues"].append("bell_token")
        self.assertIn("smuggling_route", e.process_choice("show_token_foreman").get("new_clues", []))
    def test_overplaying_token_makes_foreman_suspicious(self):
        e = make_engine(BadRng()); e.state["scene"] = "docks"; e.state["clues"].append("bell_token")
        r = e.process_choice("show_token_foreman")
        self.assertFalse(r["success"]); self.assertIn("foreman_suspicious", e.state["flags"])
        choice = next(c for c in e.adv["scenes"]["docks"]["choices"] if c["id"] == "interrogate_foreman")
        self.assertEqual(e._test_target(choice), e.character.characteristics["wp"] + e.character.skills.get("interrogation", 0) - 10)
    def test_present_route_to_archivist_gives_ledger(self):
        e = make_engine(GoodRng()); e.state["scene"] = "archive"; e.state["clues"].append("smuggling_route")
        self.assertIn("ledger_entry", e.process_choice("present_route_archivist").get("new_clues", []))
    def test_no_alternative_hint_leaks_locations(self):
        adv = load_adventure(load_all(), "first_case")
        for scene in adv["scenes"].values():
            for c in scene["choices"]:
                self.assertNotIn("alternative_hint", c)


class TestAssistanceAndAftermath(unittest.TestCase):
    def test_best_assistant_found(self):
        e = make_engine(party=True)
        choice = {"skill": "artifice"}
        self.assertIsNotNone(e.best_assistant(choice))
    def test_interrogate_corva_gives_future_chapter_ending(self):
        e = make_engine(GoodRng()); e.state["scene"] = "aftermath"; e.state["clues"] = ["culprit_name", "ledger_entry"]
        self.assertTrue(e.process_choice("interrogate_corva")["success"])
        self.assertEqual(evaluate_ending(e.state, e.character)[0], "A Name, and More")
    def test_combat_intro_names_targets(self):
        adv = load_adventure(load_all(), "first_case")
        self.assertIn("Cultist Thug", adv["confrontation"]["intro"])
        self.assertIn("Armed Enforcer", adv["confrontation"]["intro"])


if __name__ == "__main__":
    unittest.main()
