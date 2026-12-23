"""Narrative case engine, Ash-Ledger of Pier Nine, and parity fixtures."""
import json
import pathlib
import re
import unittest

from prototype.bestiary import load_bestiary
from prototype.case_engine import (
    CaseEngineError, apply_choice, assist_bonus, choice_narrative, decline_reroll, export_case_progress,
    get_available_choices, get_pending_reroll, import_case_progress, load_case, reroll_choice,
    resolve_case_test, resolve_pending_encounter, scene_text, start_case, validate_case, validate_case_against_bestiary,
)

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "case_engine_parity_fixtures.json").read_text(encoding="utf-8"))
FORBIDDEN = re.compile(
    r"\b(bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|"
    r"ork|eldar|tyranid|astartes|"
    + "auto" + "gun|"
    + "data" + "slate|"
    + "tech" + "-use|"
    + "medi" + r"cae)\b",
    re.IGNORECASE,
)


def _apply_steps(case, state, steps):
    for step in steps:
        if state.pending_encounter is not None:
            resolve_pending_encounter(state, "victory")
        apply_choice(
            case, state, step["choice_id"],
            roll=step.get("roll"), target=step.get("target"),
            qualified_assistants=step.get("qualified_assistants", 0),
        )
    return state


def _choice_ids(case, state):
    return [choice["id"] for choice in get_available_choices(case, state)]


def _sentence_count(text):
    cleaned = text.replace("St.", "Saint")
    return len(re.findall(r"[^.!?]+[.!?]", cleaned))


def _assert_case_prose(case, required_terms=None):
    required_terms = required_terms or {}
    for scene_id, scene in case["scenes"].items():
        text = scene["text"]
        count = _sentence_count(text)
        if not 3 <= count <= 5:
            raise AssertionError(f"{case['id']} {scene_id} has {count} sentences")
        lowered = text.lower()
        for term in required_terms.get(scene_id, ()):
            if term.lower() not in lowered:
                raise AssertionError(f"{case['id']} {scene_id} never mentions {term!r}")
        for choice in scene.get("choices") or []:
            if choice.get("skill_check"):
                for branch in ("on_success", "on_failure"):
                    narrative = (choice.get(branch) or {}).get("text") or ""
                    if len(narrative.strip()) < 40:
                        raise AssertionError(f"{choice['id']} {branch} needs narrative")
            else:
                narrative = choice.get("outcome_text") or ""
                if len(narrative.strip()) < 40:
                    raise AssertionError(f"{choice['id']} needs outcome_text")


class TestCaseData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.case = load_case()

    def test_ash_ledger_loads_opening_briefing_and_three_endings(self):
        expected = FIXTURE["load_case"]
        self.assertEqual(self.case["id"], expected["id"])
        self.assertEqual(self.case["title"], expected["title"])
        self.assertEqual(self.case["start_scene"], expected["start_scene"])
        self.assertEqual(len(self.case["scenes"]), expected["scene_count"])
        endings = [sid for sid, scene in self.case["scenes"].items() if scene.get("ending")]
        self.assertEqual(endings, expected["ending_ids"])
        for ending_id in endings:
            debrief = self.case["scenes"][ending_id]["debrief"]
            for key in ("xp_reward", "influence_reward", "ending_tier", "summary"):
                self.assertIn(key, debrief)

    def test_bestiary_references_exist(self):
        validate_case_against_bestiary(self.case, load_bestiary())

    def test_original_ip_terms(self):
        blob = (ROOT / "data" / "cases" / "ash_ledger.json").read_text(encoding="utf-8")
        blob += (ROOT / "design" / "12-narrative-case-engine-spec.md").read_text(encoding="utf-8")
        match = FORBIDDEN.search(blob)
        self.assertIsNone(match, f"forbidden term {match.group(0) if match else ''}")

    def test_gating_covers_required_keys(self):
        keys = set()
        for scene in self.case["scenes"].values():
            for choice in scene.get("choices") or []:
                keys.update(choice)
                if choice.get("skill_check"):
                    keys.add("skill_check")
        for required in ("requires_flags", "forbids_flags", "requires_clues", "min_subtlety", "min_seals", "skill_check"):
            self.assertIn(required, keys)

    def test_scenes_are_grounded_and_choices_have_narrative(self):
        _assert_case_prose(self.case, {
            "magister_briefing": ("Ivelle", "Pier Nine", "ash-ledger", "seal"),
            "pier_nine": ("piling", "hauler", "watch-lamp", "tally office", "warehouse"),
            "tally_office": ("clerk", "ledger", "warehouse", "pier"),
            "cinder_warehouse": ("ash-sack", "brand", "broker", "door"),
            "unlight_shrine": ("chalk", "circle", "tide", "sing"),
        })

    def test_choice_narrative_returns_branch_prose(self):
        state = start_case(self.case)
        apply_choice(self.case, state, "depart_for_pier_nine")
        apply_choice(self.case, state, "take_quiet_brief")
        result = apply_choice(self.case, state, "search_pilings", roll=1, target=40)
        self.assertTrue(result["narrative"])
        self.assertNotRegex(result["narrative"], r"\b(target|Rolled)\b")
        choice = next(c for c in self.case["scenes"]["pier_nine"]["choices"] if c["id"] == "search_pilings")
        self.assertEqual(result["narrative"], choice_narrative(choice, True))


class TestCaseValidation(unittest.TestCase):
    def test_unknown_start_scene(self):
        payload = json.loads((ROOT / "data" / "cases" / "ash_ledger.json").read_text(encoding="utf-8"))
        payload["start_scene"] = "missing_scene"
        with self.assertRaises(CaseEngineError) as err:
            validate_case(payload)
        self.assertEqual(err.exception.code, "unknown_start_scene")

    def test_unknown_next_scene(self):
        payload = json.loads((ROOT / "data" / "cases" / "ash_ledger.json").read_text(encoding="utf-8"))
        payload["scenes"]["magister_briefing"]["choices"][0]["next_scene"] = "nowhere"
        with self.assertRaises(CaseEngineError) as err:
            validate_case(payload)
        self.assertEqual(err.exception.code, "unknown_next_scene")

    def test_duplicate_choice_id(self):
        payload = json.loads((ROOT / "data" / "cases" / "ash_ledger.json").read_text(encoding="utf-8"))
        payload["scenes"]["pier_nine"]["choices"][1]["id"] = payload["scenes"]["pier_nine"]["choices"][0]["id"]
        with self.assertRaises(CaseEngineError) as err:
            validate_case(payload)
        self.assertEqual(err.exception.code, "duplicate_choice")

    def test_no_ending(self):
        payload = json.loads((ROOT / "data" / "cases" / "ash_ledger.json").read_text(encoding="utf-8"))
        for scene in payload["scenes"].values():
            scene["ending"] = False
            if not scene.get("choices"):
                scene["choices"] = [{
                    "id": f"leave_{scene['id']}",
                    "label": "Leave",
                    "next_scene": "magister_briefing",
                }]
        with self.assertRaises(CaseEngineError) as err:
            validate_case(payload)
        self.assertEqual(err.exception.code, "no_ending")

    def test_unknown_adversary(self):
        payload = json.loads((ROOT / "data" / "cases" / "ash_ledger.json").read_text(encoding="utf-8"))
        payload["scenes"]["cinder_warehouse"]["choices"][1]["effects"]["encounter"]["adversary_ids"] = ["not_a_foe"]
        with self.assertRaises(CaseEngineError) as err:
            validate_case_against_bestiary(payload, load_bestiary())
        self.assertEqual(err.exception.code, "unknown_adversary")


class TestCasePlay(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.case = load_case()

    def test_unavailable_and_completed_choices_raise(self):
        state = start_case(self.case, seals=0)
        apply_choice(self.case, state, "depart_for_pier_nine")
        with self.assertRaises(CaseEngineError) as err:
            apply_choice(self.case, state, "flash_authority")
        self.assertEqual(err.exception.code, "choice_unavailable")
        apply_choice(self.case, state, "demand_escort")
        apply_choice(self.case, state, "abandon_case")
        self.assertTrue(state.completed)
        with self.assertRaises(CaseEngineError) as done:
            apply_choice(self.case, state, "quiet_purge")
        self.assertEqual(done.exception.code, "case_completed")

    def test_skill_check_requires_roll_and_target(self):
        state = start_case(self.case)
        apply_choice(self.case, state, "depart_for_pier_nine")
        apply_choice(self.case, state, "take_quiet_brief")
        with self.assertRaises(CaseEngineError) as missing_roll:
            apply_choice(self.case, state, "search_pilings", target=40)
        self.assertEqual(missing_roll.exception.code, "missing_roll")
        with self.assertRaises(CaseEngineError) as missing_target:
            apply_choice(self.case, state, "search_pilings", roll=20)
        self.assertEqual(missing_target.exception.code, "missing_target")

    def test_subtlety_and_seals_clamp(self):
        state = start_case(self.case, subtlety=98, seals=0)
        apply_choice(self.case, state, "depart_for_pier_nine")
        apply_choice(self.case, state, "take_quiet_brief")
        self.assertEqual(state.subtlety, 100)
        state = start_case(self.case, subtlety=4, seals=1)
        apply_choice(self.case, state, "depart_for_pier_nine")
        apply_choice(self.case, state, "flash_authority")
        self.assertEqual(state.seals, 0)
        self.assertEqual(state.subtlety, 0)

    def test_export_import_round_trip(self):
        spec = FIXTURE["export_import"]
        state = start_case(self.case, subtlety=spec["subtlety"], seals=spec["seals"])
        _apply_steps(self.case, state, spec["steps"])
        exported = export_case_progress(state)
        restored = import_case_progress(json.loads(json.dumps(exported)))
        self.assertEqual(export_case_progress(restored), exported)
        expected = spec["expected"]
        self.assertEqual(restored.current_scene_id, expected["current_scene_id"])
        self.assertEqual(restored.clues_found, expected["clues_found"])
        self.assertEqual(len(restored.step_log), expected["step_count"])
        self.assertEqual(restored.resolved_choices, state.resolved_choices)


class TestResolvedChoicesAndRerolls(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.case = load_case()

    def _at_tally_office(self):
        state = start_case(self.case)
        apply_choice(self.case, state, "depart_for_pier_nine")
        apply_choice(self.case, state, "take_quiet_brief")
        apply_choice(self.case, state, "search_pilings", roll=20, target=50)
        apply_choice(self.case, state, "follow_ash_stain")
        return state

    def test_succeeded_choice_disappears_and_cannot_be_repeated(self):
        state = self._at_tally_office()
        apply_choice(self.case, state, "decode_ash_ledger", roll=20, target=50)
        self.assertIn("ash_ledger_page", state.clues_found)
        self.assertNotIn("decode_ash_ledger", _choice_ids(self.case, state))
        with self.assertRaises(CaseEngineError) as err:
            apply_choice(self.case, state, "decode_ash_ledger", roll=20, target=50)
        self.assertEqual(err.exception.code, "choice_unavailable")
        self.assertIn("tally_to_warehouse", _choice_ids(self.case, state))
        self.assertIn("tally_to_pier", _choice_ids(self.case, state))

    def test_failed_test_with_sparks_offers_one_reroll_that_spends_a_spark(self):
        state = self._at_tally_office()
        result = apply_choice(
            self.case, state, "decode_ash_ledger", roll=90, target=40, lantern_sparks=2,
        )
        self.assertFalse(result["success"])
        self.assertTrue(result["pending_reroll"])
        self.assertEqual(state.insanity_delta, 0)
        self.assertNotIn("decode_ash_ledger", _choice_ids(self.case, state))
        pending = get_pending_reroll(state)
        self.assertEqual(pending["choice_id"], "decode_ash_ledger")
        rerolled = reroll_choice(
            self.case, state, roll=10, target=40, lantern_sparks=2,
        )
        self.assertEqual(rerolled["sparks_spent"], 1)
        self.assertTrue(rerolled["success"])
        self.assertIn("ash_ledger_page", state.clues_found)
        self.assertIsNone(state.pending_reroll)
        self.assertNotIn("decode_ash_ledger", _choice_ids(self.case, state))
        self.assertIn("decode_ash_ledger", state.rerolled_choices)

    def test_failed_test_with_zero_sparks_disappears_without_soft_locking_navigation(self):
        state = self._at_tally_office()
        result = apply_choice(
            self.case, state, "decode_ash_ledger", roll=90, target=40, lantern_sparks=0,
        )
        self.assertFalse(result["success"])
        self.assertFalse(result["pending_reroll"])
        self.assertEqual(state.insanity_delta, 1)
        available = _choice_ids(self.case, state)
        self.assertNotIn("decode_ash_ledger", available)
        self.assertIn("tally_to_warehouse", available)
        self.assertIn("tally_to_pier", available)
        apply_choice(self.case, state, "tally_to_pier")
        self.assertEqual(state.current_scene_id, "pier_nine")
        apply_choice(self.case, state, "follow_ash_stain")
        self.assertEqual(state.current_scene_id, "tally_office")
        self.assertIn("tally_to_warehouse", _choice_ids(self.case, state))
        self.assertNotIn("decode_ash_ledger", _choice_ids(self.case, state))

    def test_resolved_choices_survive_save_load(self):
        state = self._at_tally_office()
        apply_choice(self.case, state, "decode_ash_ledger", roll=20, target=50)
        restored = import_case_progress(json.loads(json.dumps(export_case_progress(state))))
        self.assertNotIn("decode_ash_ledger", _choice_ids(self.case, restored))
        self.assertIn("tally_to_pier", _choice_ids(self.case, restored))

    def test_decline_reroll_applies_failure_and_keeps_navigation(self):
        state = self._at_tally_office()
        apply_choice(self.case, state, "decode_ash_ledger", roll=90, target=40, lantern_sparks=2)
        decline_reroll(self.case, state)
        self.assertEqual(state.insanity_delta, 1)
        self.assertNotIn("decode_ash_ledger", _choice_ids(self.case, state))
        self.assertIn("tally_to_warehouse", _choice_ids(self.case, state))


class TestCaseParityFixtures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.case = load_case()

    def test_assist_and_resolve_fixtures(self):
        for case in FIXTURE["assist"]:
            self.assertEqual(assist_bonus(case["qualified_assistants"]), case["bonus"], case)
        for case in FIXTURE["resolve_case_test"]:
            result = resolve_case_test(case["roll"], case["target"])
            self.assertEqual(result["success"], case["success"], case)
            self.assertEqual(result["critical_success"], case["critical_success"], case)
            self.assertEqual(result["critical_failure"], case["critical_failure"], case)

    def test_gating_fixtures(self):
        for case in FIXTURE["gating"]:
            state = start_case(self.case, subtlety=case["subtlety"], seals=case["seals"])
            _apply_steps(self.case, state, case["steps"])
            self.assertEqual(_choice_ids(self.case, state), case["expected_choice_ids"], case["id"])

    def test_skill_check_fixtures(self):
        for case in FIXTURE["skill_checks"]:
            state = start_case(self.case)
            _apply_steps(self.case, state, case["steps"])
            result = apply_choice(
                self.case, state, case["choice_id"],
                roll=case["roll"], target=case["target"],
                qualified_assistants=case["qualified_assistants"],
            )
            expected = case["expected"]
            self.assertEqual(result["success"], expected["success"], case["id"])
            self.assertEqual(result["test"]["target"], expected["final_target"], case["id"])
            self.assertEqual(result["test"]["assist_bonus"], expected["assist_bonus"], case["id"])
            self.assertEqual(state.clues_found, expected["clues_found"], case["id"])
            if "insanity_delta" in expected:
                self.assertEqual(state.insanity_delta, expected["insanity_delta"], case["id"])
            if "subtlety" in expected:
                self.assertEqual(state.subtlety, expected["subtlety"], case["id"])

    def test_playthrough_fixtures(self):
        for case in FIXTURE["playthroughs"]:
            state = start_case(self.case, subtlety=case["subtlety"], seals=case["seals"])
            _apply_steps(self.case, state, case["steps"])
            expected = case["expected"]
            self.assertEqual(state.current_scene_id, expected["current_scene_id"], case["id"])
            self.assertEqual(state.visited_scenes, expected["visited_scenes"], case["id"])
            self.assertEqual(state.flags, expected["flags"], case["id"])
            self.assertEqual(state.clues_found, expected["clues_found"], case["id"])
            self.assertEqual(state.subtlety, expected["subtlety"], case["id"])
            self.assertEqual(state.seals, expected["seals"], case["id"])
            self.assertEqual(state.influence_delta, expected["influence_delta"], case["id"])
            self.assertEqual(state.corruption_delta, expected["corruption_delta"], case["id"])
            self.assertEqual(state.insanity_delta, expected["insanity_delta"], case["id"])
            self.assertEqual(state.pending_encounter, expected["pending_encounter"], case["id"])
            self.assertEqual(state.completed, expected["completed"], case["id"])
            self.assertEqual(state.ending_id, expected["ending_id"], case["id"])
            self.assertEqual(state.debrief, expected["debrief"], case["id"])
            self.assertEqual(len(state.step_log), expected["step_count"], case["id"])

    def test_cleared_warehouse_fight_cannot_retrigger(self):
        case = load_case()
        state = start_case(case)
        for choice_id, roll in (
            ("depart_for_pier_nine", None),
            ("take_quiet_brief", None),
            ("search_pilings", 1),
            ("follow_ash_stain", None),
            ("decode_ash_ledger", 1),
            ("tally_to_warehouse", None),
            ("force_warehouse", None),
        ):
            apply_choice(case, state, choice_id, roll=roll, target=80)
        self.assertIsNotNone(state.pending_encounter)
        resolve_pending_encounter(state, "victory")
        self.assertIn("warehouse_floor", state.resolved_encounters)
        self.assertIn("cinder_warehouse", state.resolved_conflicts)
        ids = [choice["id"] for choice in get_available_choices(case, state)]
        self.assertNotIn("force_warehouse", ids)
        self.assertNotIn("infiltrate_stacks", ids)
        self.assertIsNone(state.pending_encounter)

    def test_warehouse_prose_updates_after_the_fight(self):
        case = load_case()
        state = start_case(case)
        for choice_id, roll in (
            ("depart_for_pier_nine", None),
            ("take_quiet_brief", None),
            ("search_pilings", 1),
            ("follow_ash_stain", None),
            ("decode_ash_ledger", 1),
            ("tally_to_warehouse", None),
            ("force_warehouse", None),
        ):
            apply_choice(case, state, choice_id, roll=roll, target=80)
        resolve_pending_encounter(state, "victory")
        text = scene_text(case["scenes"]["cinder_warehouse"], state)
        self.assertIn("emptied of knives", text)
        self.assertNotIn("runner moves between the stacks", text)
