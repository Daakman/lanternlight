
"""Tests for the clue chain, direct travel, and notebook deductions."""
import random, unittest
from prototype.adventure import AdventureEngine, load_adventure
from prototype.character import generate_character
from prototype.data_loader import load_all


def make_engine():
    data = load_all(); adv = load_adventure(data, "first_case")
    spec = adv["party"][0]
    char = generate_character(data, random.Random(5), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, random.Random(5), character=char, adventure_data=adv)


class TestIntertwined(unittest.TestCase):
    def test_ledger_requires_bell_token(self):
        engine = make_engine(); engine.state["scene"] = "archive"
        self.assertFalse(engine.process_choice("hack_ledger")["ok"])
        engine.state["clues"].append("bell_token")
        self.assertTrue(engine.process_choice("hack_ledger")["ok"])

    def test_mark_requires_foreman_route(self):
        engine = make_engine(); engine.state["scene"] = "archive"
        self.assertFalse(engine.process_choice("read_mark")["ok"])
        engine.state["clues"].append("smuggling_route")
        self.assertTrue(engine.process_choice("read_mark")["ok"])

    def test_direct_travel_between_sites(self):
        adv = load_adventure(load_all(), "first_case")
        for scene, targets in {"docks": {"archive", "informant"},
                               "archive": {"docks", "informant"},
                               "informant": {"docks", "archive"}}.items():
            nxt = {c["next"] for c in adv["scenes"][scene]["choices"]}
            self.assertTrue(targets <= nxt, f"{scene} missing direct travel to {targets}")

    def test_confrontation_needs_proof_not_any_clue(self):
        engine = make_engine(); engine.state["scene"] = "safehouse"
        engine.state["clues"] = ["bell_token"]  # a clue, but not proof
        self.assertFalse(engine.process_choice("confront")["ok"])
        engine.state["clues"] = ["ledger_entry", "fall_mark"]
        self.assertEqual(engine.process_choice("confront")["next"], "chapel_approach")

    def test_notebook_shows_knowns_and_deductions(self):
        engine = make_engine()
        engine.state["clues"] = ["bell_token", "ledger_entry"]
        text = engine.notebook_text()
        self.assertIn("What I know:", text)
        self.assertIn("paid in bell-shaped tokens", text)
        self.assertIn("Deduction: the token trade and the ledger are the same operation.", text)

    def test_notebook_after_docks_lists_knowns(self):
        engine = make_engine()
        engine.state["clues"] = ["bell_token", "smuggling_route"]
        self.assertIn("Crates move through the chapel store-room", engine.notebook_text())


if __name__ == "__main__":
    unittest.main()
