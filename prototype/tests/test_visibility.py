"""Locked options are hidden, and combat reports every result live."""
import contextlib, io, random, unittest
from prototype.data_loader import load_all
from prototype.character import generate_character
from prototype.combat import make_enemy
from prototype.main import run_party_encounter
from prototype.adventure import AdventureEngine, load_adventure


def make_engine():
    data = load_all(); adv = load_adventure(data, "first_case")
    spec = adv["party"][0]
    char = generate_character(data, random.Random(5), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, random.Random(5), character=char, adventure_data=adv)


class TestLockedOptionsHidden(unittest.TestCase):
    def test_cli_available_filter_hides_locked(self):
        engine = make_engine(); engine.state["scene"] = "docks"
        shown = [c["id"] for c, lock in engine.available_choices("docks") if not lock]
        self.assertNotIn("search_crates", shown)       # stance not chosen yet
        self.assertNotIn("interrogate_foreman", shown)
        self.assertIn("assert_authority", shown)       # only stances + travel shown
        self.assertIn("to_archive", shown)
    def test_chapel_travel_hidden_without_route_or_mark(self):
        engine = make_engine(); engine.state["scene"] = "safehouse"
        shown = [c["id"] for c, lock in engine.available_choices("safehouse") if not lock]
        self.assertNotIn("to_chapel", shown)
        engine.state["clues"].append("smuggling_route")
        shown = [c["id"] for c, lock in engine.available_choices("safehouse") if not lock]
        self.assertIn("to_chapel", shown)


class TestCombatReporting(unittest.TestCase):
    def test_report_callback_receives_rolls_and_damage(self):
        data = load_all(); rng = random.Random(3)
        player = generate_character(data, rng, "Hero", "blight_world", "line_trooper")
        enemy = make_enemy(data, rng, "Thug", "cultist_thug")
        lines = []
        # one decisive attack then fall back: at least one report per actor turn
        def decider(state):
            return {"action": "attack", "weapon_id": state["weapons"][0]["id"], "target": state["living_enemies"][0]} if not getattr(decider, "used", False) else {"action": "fallback"}
        decider.used = False
        orig = decider
        def once(state):
            if not getattr(once, "used", False):
                once.used = True
                return {"action": "attack", "weapon_id": state["weapons"][0]["id"], "target": state["living_enemies"][0]}
            return {"action": "fallback"}
        with contextlib.redirect_stdout(io.StringIO()):
            run_party_encounter(data, rng, [player], [enemy], decider=once, report=lines.append)
        self.assertTrue(any("Round 1" in l for l in lines))
        self.assertTrue(any("attacks" in l and "roll" in l for l in lines), lines)
        self.assertTrue(any(l.strip().startswith("Outcome:") for l in lines))
    def test_debrief_reports_via_callback(self):
        engine = make_engine(); engine.state["clues"] = ["bell_token"]
        lines = []
        engine.debrief(report=lines.append)
        self.assertTrue(any("Debrief" in l for l in lines))
        self.assertTrue(any("Clues found" in l for l in lines))


if __name__ == "__main__":
    unittest.main()
