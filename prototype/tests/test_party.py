
"""Phase 2.2 tests: party roster, active-actor tests, party combat, saves."""
import random
import tempfile
import unittest
from pathlib import Path
from prototype.adventure import (AdventureEngine, evaluate_party_ending,
                                 load_adventure, new_engine)
from prototype.character import generate_character
from prototype.data_loader import load_all
from prototype.main import run_party_encounter
from prototype.combat import make_enemy


def make_party(data, rng, size=3):
    adv = load_adventure(data, "first_case")
    specs = adv["party"][:size]
    party = [generate_character(data, rng, s["name"], s["homeworld"], s["career"]) for s in specs]
    return AdventureEngine(data, rng, adventure_data=adv, characters=party)


class TestParty(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def test_new_engine_builds_diverse_party(self):
        import io
        import contextlib
        with contextlib.redirect_stdout(io.StringIO()):
            engine = new_engine(self.data, random.Random(3), "unused.json", party_size=4)
        self.assertEqual(len(engine.party), 4)
        self.assertEqual(len({c.career_id for c in engine.party}), 4)

    def test_active_actor_does_the_test(self):
        engine = make_party(self.data, random.Random(1))
        engine.state["scene"] = "archive"
        engine.state["clues"].append("bell_token")  # gate for the ledger work
        # Default active is Vess (INT 20, Artifice 10) -> target 30.
        # Switch to Anael (case_scribe, INT 40+) -> target must be higher.
        first = engine.process_choice("hack_ledger")
        engine.set_active(1)
        second = engine.process_choice("hack_ledger")
        self.assertGreater(second.get("target", 0), first.get("target", 0))

    def test_set_active_bounds(self):
        engine = make_party(self.data, random.Random(1))
        self.assertFalse(engine.set_active(99))
        self.assertTrue(engine.set_active(2))
        self.assertEqual(engine.character.name, "Acolyte Cassian")

    def test_party_combat_runs_and_returns_rounds(self):
        import contextlib
        import io
        rng = random.Random(9)
        players = [generate_character(self.data, rng, "A", "blight_world", "pyre_warden"),
                   generate_character(self.data, rng, "B", "foundry_world", "case_scribe")]
        enemies = [make_enemy(self.data, rng, "Thug", "cultist_thug")]
        with contextlib.redirect_stdout(io.StringIO()):
            rounds = run_party_encounter(self.data, rng, players, enemies)
        self.assertGreaterEqual(rounds, 1)

    def test_party_ending_only_when_all_down(self):
        engine = make_party(self.data, random.Random(1))
        engine.party[0].wounds = 0
        self.assertNotEqual(evaluate_party_ending(engine.state, engine.party)[0], "The Retinue Is Broken")
        for member in engine.party:
            member.wounds = 0
        self.assertEqual(evaluate_party_ending(engine.state, engine.party)[0], "The Retinue Is Broken")

    def test_party_save_load_roundtrip(self):
        engine = make_party(self.data, random.Random(2))
        engine.set_active(2)
        engine.state["clues"] = ["bell_token"]
        with tempfile.TemporaryDirectory() as tmp:
            path = str(Path(tmp) / "party.json")
            import contextlib
            import io
            with contextlib.redirect_stdout(io.StringIO()):
                engine.save(path)
                loaded = AdventureEngine.load(self.data, path, rng=random.Random(2))
        self.assertEqual(len(loaded.party), 3)
        self.assertEqual(loaded.character.name, "Acolyte Cassian")
        self.assertEqual(loaded.state["clues"], ["bell_token"])

    def test_legacy_single_character_save_still_loads(self):
        import json
        import contextlib
        import io
        data = self.data
        char = generate_character(data, random.Random(1), "Solo", "spire_city", "lanternate_watcher")
        from prototype.character import character_to_dict
        with tempfile.TemporaryDirectory() as tmp:
            path = str(Path(tmp) / "old.json")
            Path(path).write_text(json.dumps(
                {"character": character_to_dict(char),
                 "state": {"scene": "safehouse", "clues": [], "flags": [], "xp_awarded": False}}),
                encoding="utf-8")
            with contextlib.redirect_stdout(io.StringIO()):
                loaded = AdventureEngine.load(data, path)
        self.assertEqual(len(loaded.party), 1)
        self.assertEqual(loaded.character.name, "Solo")


if __name__ == "__main__":
    unittest.main()
