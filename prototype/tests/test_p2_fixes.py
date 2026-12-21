"""P2 review fixes: fate-reroll penalty, stale assisted_by credit, outfit
armour per member, data-driven special scenes/endings, data & save validation."""
import contextlib
import io
import json
import random
import tempfile
import unittest
from pathlib import Path

from prototype.adventure import (AdventureEngine, evaluate_ending,
                                 evaluate_party_ending, load_adventure,
                                 validate_adventure)
from prototype.character import generate_character
from prototype.data_loader import load_all, validate_data


class SequenceRng:
    def __init__(self, values):
        self.values = list(values)

    def randint(self, a, b):
        v = self.values.pop(0)
        assert a <= v <= b, f"{v} not in [{a}, {b}]"
        return v


def make_party(data, rng, size=3):
    # Creation consumes one d5 per character; keep those rolls separate so
    # the caller's queue only feeds the tests under scrutiny.
    adv = load_adventure(data, "first_case")
    party = [generate_character(data, SequenceRng([5]), s["name"], s["homeworld"], s["career"])
             for s in adv["party"][:size]]
    return AdventureEngine(data, rng, adventure_data=adv, characters=party)


def make_single(data, rng):
    adv = load_adventure(data, "first_case")
    spec = adv["starting_character"]
    char = generate_character(data, SequenceRng([5]), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, rng, char, adv)


class TestRerollPenalty(unittest.TestCase):
    def test_reroll_uses_original_target(self):
        data = load_all()
        adv = load_adventure(data, "first_case")
        probe = make_single(data, SequenceRng([5]))
        probe.state["scene"] = "docks"
        choice = next(c for c in adv["scenes"]["docks"]["choices"] if c.get("skill"))
        target = probe._test_target(choice)
        tens, units = divmod(target - 1, 10)
        # First attempt rolls 100 (fail); reroll rolls exactly `target`.
        engine = make_single(data, SequenceRng([9, 10, tens, units + 1]))
        engine.state["scene"] = "docks"
        self.assertFalse(engine.process_choice(choice["id"])["success"])
        self.assertEqual(engine.state["failed_attempts"].get(choice["id"]), 1)
        rerolled = engine.reroll_failed()
        self.assertIsNotNone(rerolled)
        self.assertTrue(rerolled["success"], "reroll must not take the -10 escalation penalty")
        self.assertEqual(rerolled["target"], target)

    def test_reroll_refunds_attempt_time(self):
        data = load_all()
        adv = load_adventure(data, "first_case")
        probe = make_single(data, SequenceRng([5]))
        probe.state["scene"] = "docks"
        choice = next(c for c in adv["scenes"]["docks"]["choices"] if c.get("skill"))
        target = probe._test_target(choice)
        tens, units = divmod(target - 1, 10)
        # First attempt rolls 100 (fail); reroll rolls exactly `target`.
        engine = make_single(data, SequenceRng([9, 10, tens, units + 1]))
        engine.state["scene"] = "docks"
        hours_before = engine.state["hours"]
        self.assertFalse(engine.process_choice(choice["id"])["success"])
        self.assertGreater(engine.state["hours"], hours_before)  # the attempt cost time
        rerolled = engine.reroll_failed()
        self.assertTrue(rerolled["success"])
        self.assertEqual(engine.state["hours"], hours_before,
                         "a fate reroll must not consume time")

    def test_failed_attempt_still_penalises_next_plain_attempt(self):
        data = load_all()
        engine = make_single(data, SequenceRng([9, 10]))
        engine.state["scene"] = "docks"
        choice = next(c for c in engine.adv["scenes"]["docks"]["choices"]
                      if c["id"] == "demand_answers")
        before = engine._test_target(choice)
        engine.process_choice("demand_answers")  # fails (100)
        self.assertEqual(engine.state["failed_attempts"]["demand_answers"], 1)
        self.assertEqual(engine._test_target(choice), before - 10)


class TestAssistedBy(unittest.TestCase):
    def test_do_test_clears_stale_assistant(self):
        data = load_all()
        engine = make_single(data, SequenceRng([0, 1]))
        engine.state["scene"] = "docks"
        choice = next(c for c in engine.adv["scenes"]["docks"]["choices"]
                      if c["id"] == "demand_answers")
        engine.last_assistant = "Acolyte Anael"  # stale from an earlier choice
        engine._do_test(choice, assist=False)
        self.assertIsNone(engine.last_assistant)

    def test_plain_attempt_has_no_assisted_by(self):
        data = load_all()
        engine = make_party(data, SequenceRng([0, 1] * 20))
        engine.state["scene"] = "docks"
        result = engine.process_choice("demand_answers", assist=False)
        self.assertNotIn("assisted_by", result)


class TestOutfitArmour(unittest.TestCase):
    def test_each_member_keeps_own_base(self):
        data = load_all()
        engine = make_party(data, random.Random(4))
        for member, armour in zip(engine.party, [0, 3, 1]):
            member.armour_rating = armour
        engine.state["scene"] = "wardrobe"
        engine.process_choice("wear_armour")
        self.assertEqual([m.armour_rating for m in engine.party], [2, 5, 3])
        engine.process_choice("wear_pilgrim")
        self.assertEqual([m.armour_rating for m in engine.party], [0, 3, 1])
        # Switching straight from armour back to armour is idempotent.
        engine.process_choice("wear_armour")
        engine.process_choice("wear_armour")
        self.assertEqual([m.armour_rating for m in engine.party], [2, 5, 3])


class TestDataDrivenSpecialScenes(unittest.TestCase):
    def test_workers_fight_spec_lives_in_json(self):
        adv = load_adventure(load_all(), "first_case")
        spec = adv["special_scenes"]["workers_fight"]
        self.assertEqual(spec["enemies"][0]["template"], "dock_worker")
        self.assertEqual(spec["on_win"]["scene"], "docks")
        self.assertEqual(spec["on_lose"]["scene"], "safehouse")

    def test_workers_fight_outcomes_match_spec(self):
        data = load_all()
        engine = make_party(data, random.Random(11))
        engine.state["scene"] = "docks"
        decider = lambda state: {"action": "attack",
                                 "target": state["living_enemies"][0],
                                 "weapon_id": state["weapons"][0]["id"] if state["weapons"] else "combat_stick"}
        with contextlib.redirect_stdout(io.StringIO()):
            won = engine.run_workers_fight(decider=decider)
        if won:
            self.assertIn("workers_scattered", engine.state["flags"])
            self.assertIn("foreman_gone", engine.state["flags"])
            self.assertEqual(engine.state["scene"], "docks")
        else:
            self.assertEqual(engine.state["scene"], "safehouse")

    def test_endings_come_from_json_in_order(self):
        data = load_all()
        adv = load_adventure(data, "first_case")
        engine = make_single(data, random.Random(1))
        state = {"timeout": True, "flags": ["survived_timeout"], "clues": ["culprit_name", "ledger_entry"]}
        self.assertEqual(evaluate_ending(state, engine.character, adv)[0], "Spared, Barely")
        party = make_party(data, random.Random(1)).party
        for member in party:
            member.wounds = 0
        self.assertEqual(evaluate_party_ending({}, party, adv)[0], "The Retinue Is Broken")


class TestValidation(unittest.TestCase):
    def test_shipped_data_validates(self):
        data = load_all()
        self.assertIs(validate_data(data), data)

    def test_duplicate_id_rejected(self):
        data = load_all()
        data["skills"]["skills"].append(dict(data["skills"]["skills"][0]))
        with self.assertRaisesRegex(ValueError, "duplicate id"):
            validate_data(data)

    def test_unknown_skill_characteristic_rejected(self):
        data = load_all()
        data["skills"]["skills"][0]["characteristic"] = "nope"
        with self.assertRaisesRegex(ValueError, "unknown characteristic"):
            validate_data(data)

    def test_bad_damage_expression_rejected(self):
        data = load_all()
        data["weapons"]["weapons"][0]["damage"] = "lots"
        with self.assertRaisesRegex(ValueError, "bad damage expression"):
            validate_data(data)

    def test_malformed_saves_rejected(self):
        data = load_all()
        with tempfile.TemporaryDirectory() as tmp:
            for name, content in [("bad.json", "{not json"),
                                  ("nostate.json", json.dumps({"party": []})),
                                  ("emptyparty.json", json.dumps({"party": [], "state": {}})),
                                  ("nochar.json", json.dumps({"state": {}}))]:
                path = Path(tmp) / name
                path.write_text(content, encoding="utf-8")
                with self.assertRaises(ValueError, msg=name):
                    AdventureEngine.load(data, str(path))

    def test_adventure_missing_keys_rejected(self):
        adv = load_adventure(load_all(), "first_case")
        validate_adventure(adv)  # shipped file is valid
        del adv["confrontation"]
        with self.assertRaisesRegex(ValueError, "missing required keys"):
            validate_adventure(adv)
        adv = load_adventure(load_all(), "first_case")
        adv["scenes"]["intro"]["choices"] = "not-a-list"
        with self.assertRaisesRegex(ValueError, "no choices list"):
            validate_adventure(adv)


if __name__ == "__main__":
    unittest.main()
