
"""Phase 2.1 tests: fate rerolls, diminishing retries, unlock, pacing data."""
import random, unittest
from prototype.adventure import AdventureEngine, load_adventure
from prototype.character import generate_character
from prototype.data_loader import load_all


class SequenceRng:
    """Returns queued randint values in order (d100 pairs: tens, units)."""
    def __init__(self, values): self.values = list(values)
    def randint(self, a, b):
        v = self.values.pop(0); assert a <= v <= b, f"{v} not in [{a},{b}]"; return v


def make_engine(rng):
    data = load_all(); adv = load_adventure(data, "first_case")
    spec = adv["starting_character"]
    char = generate_character(data, SequenceRng([5]), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, rng, char, adv)


class TestPhase21(unittest.TestCase):
    def test_trooper_has_archive_skills(self):
        data = load_all()
        trooper = next(c for c in data["careers"]["careers"] if c["id"] == "line_trooper")
        self.assertEqual(trooper["starting_skills"]["tech_use"], 10)
        self.assertEqual(trooper["starting_skills"]["lore_fall"], 10)

    def test_fate_reroll_can_save_a_failed_test(self):
        engine = make_engine(SequenceRng([9, 10, 0, 1]))  # fail 100, then reroll 1
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        self.assertFalse(engine.process_choice("search_crates")["success"])
        self.assertEqual(engine.character.fate_points, 3)
        result = engine.reroll_failed()
        self.assertTrue(result["success"])
        self.assertEqual(engine.character.fate_points, 2)
        self.assertIn("bell_token", engine.state["clues"])

    def test_no_fate_means_no_reroll(self):
        engine = make_engine(SequenceRng([9, 10]))
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        engine.character.fate_points = 0
        engine.process_choice("search_crates")
        self.assertIsNone(engine.reroll_failed())

    def test_repeated_failures_lower_the_target(self):
        engine = make_engine(SequenceRng([9, 10, 9, 10]))
        engine.state["scene"] = "docks"
        engine.process_choice("assert_authority")
        first = engine.process_choice("search_crates")
        second = engine.process_choice("search_crates")
        self.assertEqual(second["target"], first["target"] - 10)

    def test_confrontation_unlocks_after_visiting_all_sites(self):
        engine = make_engine(SequenceRng([]))
        engine.state["scene"] = "safehouse"
        engine.state["flags"] = ["visited_docks", "visited_archive", "visited_informant"]
        result = engine.process_choice("confront")
        self.assertTrue(result["ok"])
        self.assertEqual(result["next"], "chapel_approach")

    def test_confrontation_still_locked_before_that(self):
        engine = make_engine(SequenceRng([]))
        engine.state["scene"] = "safehouse"
        self.assertFalse(engine.process_choice("confront")["ok"])

    def test_show_token_is_an_alternative_informant_path(self):
        engine = make_engine(SequenceRng([]))
        engine.state["scene"] = "informant"
        self.assertFalse(engine.process_choice("show_token")["ok"])  # no token yet
        engine.state["clues"].append("bell_token")
        result = engine.process_choice("show_token")
        self.assertTrue(result["ok"])
        self.assertIn("culprit_name", engine.state["clues"])

    def test_enemy_pacing_data(self):
        data = load_all()
        thug = next(e for e in data["enemies"]["enemies"] if e["id"] == "cultist_thug")
        enforcer = next(e for e in data["enemies"]["enemies"] if e["id"] == "armed_enforcer")
        self.assertEqual(thug["characteristics"]["str"], 40)  # bonus 3: threatening, not lethal vs TGH 60 + armour
        self.assertEqual(enforcer["weapon"], "enforcer_rifle")
        rifle = next(w for w in data["weapons"]["weapons"] if w["id"] == "enforcer_rifle")
        self.assertEqual(rifle["penetration"], 1)
        self.assertEqual(rifle["damage"], "1d10+1")


if __name__ == "__main__":
    unittest.main()
