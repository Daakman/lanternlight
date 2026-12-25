"""Cases 2 and 3, Emberreach Arc campaign runner, and parity fixtures."""
import json
import pathlib
import re
import unittest

from prototype.bestiary import load_bestiary
from prototype.campaign import (
    CampaignError, apply_campaign_choice, assign_campaign_downtime, begin_current_case,
    evaluate_epilogue, export_campaign_progress, import_campaign_progress, load_campaign,
    resolve_campaign_downtime, start_campaign, validate_campaign,
)
from prototype.case_engine import (
    apply_choice, get_available_choices, load_case, resolve_pending_encounter, start_case,
    validate_case_against_bestiary,
)
from prototype.downtime import create_hub

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "campaign_parity_fixtures.json").read_text(encoding="utf-8"))
FORBIDDEN = re.compile(
    r"\b(warhammer|dark heresy|games workshop|bolter|lasgun|psyker|warp|chaos|"
    r"imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes|"
    + "auto" + "gun|"
    + "data" + "slate|"
    + "tech" + "-use|"
    + "medi" + r"cae)\b",
    re.IGNORECASE,
)


def _apply_case_steps(case, state, steps):
    for step in steps:
        if state.pending_encounter is not None:
            resolve_pending_encounter(state, "victory")
        apply_choice(
            case, state, step["choice_id"],
            roll=step.get("roll"), target=step.get("target"),
            qualified_assistants=step.get("qualified_assistants", 0),
        )
    return state


def _hub_from_fixture(setup):
    return create_hub(
        FIXTURE["party_members"],
        {"subtlety": setup["subtlety"], "heat": 0},
        campaign_id="emberreach_arc",
        seed=setup["seed"],
        influence=setup["influence"],
    )


def _run_campaign(play):
    campaign = load_campaign()
    hub = _hub_from_fixture(play)
    if play.get("tainted"):
        roster = hub.list_members()
        for member in roster:
            member["snapshot"]["corruption"] = 55
        hub.write_members(roster)
    state = start_campaign(
        campaign, hub=hub, subtlety=play["subtlety"], seals=play["seals"],
        seed=play["seed"], influence=play["influence"],
    )
    downtime_cycles = []
    for steps in play["cases"]:
        for step in steps:
            if state.case_state is not None and state.case_state.pending_encounter is not None:
                resolve_pending_encounter(state.case_state, "victory")
            apply_campaign_choice(
                campaign, state, step["choice_id"],
                roll=step.get("roll"), target=step.get("target"),
                qualified_assistants=step.get("qualified_assistants", 0),
            )
        if state.phase == "downtime":
            for assignment in FIXTURE["downtime_assignments"]:
                assign_campaign_downtime(
                    state, assignment["member_id"], assignment["action_id"],
                    assignment.get("faction_id"), assignment.get("skill_id"),
                )
            result = resolve_campaign_downtime(campaign, state)
            downtime_cycles.append(result["cycle"])
    return campaign, state, downtime_cycles


def _assert_campaign_expected(test, state, expected, downtime_cycles, label):
    test.assertEqual(state.phase, expected["phase"], label)
    test.assertEqual(state.chapter_index, expected["chapter_index"], label)
    test.assertEqual(state.completed, expected["completed"], label)
    test.assertEqual(state.campaign_flags, expected["campaign_flags"], label)
    test.assertEqual(
        [{"case_id": entry["case_id"], "ending_id": entry["ending_id"], "ending_tier": entry["ending_tier"]}
         for entry in state.completed_endings],
        expected["completed_endings"],
        label,
    )
    test.assertEqual(state.hub.subtlety, expected["subtlety"], label)
    test.assertEqual(state.hub.influence, expected["influence"], label)
    test.assertEqual(state.hub.heat, expected["heat"], label)
    test.assertEqual(state.hub.cycle, expected["cycle"], label)
    test.assertEqual(state.seals, expected["seals"], label)
    test.assertEqual(state.corruption_total, expected["corruption_total"], label)
    test.assertEqual(state.insanity_total, expected["insanity_total"], label)
    test.assertEqual(state.hub.faction_standing, expected["faction_standing"], label)
    test.assertEqual(state.faction_standing_deltas, expected["faction_standing_deltas"], label)
    test.assertEqual(state.epilogue["id"], expected["epilogue_id"], label)
    test.assertEqual(state.epilogue["title"], expected["epilogue_title"], label)
    test.assertEqual(len(state.step_log), expected["step_count"], label)
    test.assertEqual(downtime_cycles, expected["downtime_cycles"], label)


class TestCampaignCases(unittest.TestCase):
    def test_new_cases_load_and_validate(self):
        bestiary = load_bestiary()
        for case_id, expected in FIXTURE["load_cases"].items():
            case = load_case(ROOT / "data" / "cases" / f"{case_id}.json")
            validate_case_against_bestiary(case, bestiary)
            self.assertEqual(case["id"], expected["id"])
            self.assertEqual(case["title"], expected["title"])
            self.assertEqual(case["start_scene"], expected["start_scene"])
            self.assertEqual(len(case["scenes"]), expected["scene_count"])
            endings = [sid for sid, scene in case["scenes"].items() if scene.get("ending")]
            self.assertEqual(endings, expected["ending_ids"])
            self.assertGreaterEqual(len(case["scenes"]), 9)
            self.assertEqual(len(endings), 3)

    def test_new_cases_use_required_gates_and_encounters(self):
        for case_id in ("cinder_choir", "lantern_vault"):
            case = load_case(ROOT / "data" / "cases" / f"{case_id}.json")
            keys = set()
            encounters = 0
            checks = 0
            for scene in case["scenes"].values():
                for choice in scene.get("choices") or []:
                    keys.update(choice)
                    if choice.get("skill_check"):
                        checks += 1
                    for blob in (choice.get("effects"), choice.get("on_success"), choice.get("on_failure")):
                        if isinstance(blob, dict) and blob.get("encounter"):
                            encounters += 1
            for required in ("requires_flags", "forbids_flags", "requires_clues", "min_subtlety", "min_seals", "skill_check"):
                self.assertIn(required, keys, case_id)
            self.assertGreaterEqual(checks, 8, case_id)
            self.assertGreaterEqual(encounters, 3, case_id)
            self._assert_grounded_narrative(case)

    def _assert_grounded_narrative(self, case):
        required = {
            "cinder_choir": {
                "magister_briefing": ("Ivelle", "Saint Vael", "warrant", "seal"),
                "cordon_gate": ("quarantine seal", "watch", "chapel", "fracture ward"),
                "ash_chapel": ("pew", "loft", "scriptorium", "ward"),
                "hymn_loft": ("slate", "prayer-cord", "ossuary", "choir-master"),
                "quarantine_ward": ("cot", "patient", "sister", "key"),
                "parish_scriptorium": ("burial", "sister", "ossuary", "choir-master"),
                "cinder_ossuary": ("niche", "brand", "circle", "gate"),
                "choir_master": ("choir-master", "fracture", "loft", "ossuary"),
            },
            "lantern_vault": {
                "magister_briefing": ("Ivelle", "vault", "warrant", "Curia"),
                "curia_annex": ("docket", "clerk", "watch", "stair", "grille"),
                "broker_exchange": ("broker", "second book", "tin", "door"),
                "parish_refuge": ("witness", "survivor", "husk", "hymn"),
                "vault_approach": ("iron", "cipher-wheel", "lock", "stair"),
                "vault_stacks": ("tin", "focus", "ledger room", "well"),
                "conspiracy_chamber": ("ledger", "desk", "well", "stacks"),
                "hollow_well": ("well", "chart", "Lanternlight", "rest"),
            },
        }
        terms = required.get(case["id"], {})
        for scene_id, scene in case["scenes"].items():
            text = scene["text"].replace("St.", "Saint")
            count = len(re.findall(r"[^.!?]+[.!?]", text))
            self.assertGreaterEqual(count, 3, f"{case['id']} {scene_id}")
            self.assertLessEqual(count, 5, f"{case['id']} {scene_id}")
            lowered = scene["text"].lower()
            for term in terms.get(scene_id, ()):
                self.assertIn(term.lower(), lowered, f"{case['id']} {scene_id} missing {term}")
            for choice in scene.get("choices") or []:
                if choice.get("skill_check"):
                    self.assertGreaterEqual(len((choice["on_success"].get("text") or "").strip()), 40, choice["id"])
                    self.assertGreaterEqual(len((choice["on_failure"].get("text") or "").strip()), 40, choice["id"])
                else:
                    self.assertGreaterEqual(len((choice.get("outcome_text") or "").strip()), 40, choice["id"])

    def test_case_playthrough_fixtures(self):
        for play in FIXTURE["case_playthroughs"]:
            case = load_case(ROOT / play["path"])
            state = start_case(case, subtlety=play["subtlety"], seals=play["seals"])
            for flag in play.get("flags") or []:
                if flag not in state.flags:
                    state.flags.append(flag)
            _apply_case_steps(case, state, play["steps"])
            expected = play["expected"]
            label = play["id"]
            self.assertEqual(state.current_scene_id, expected["current_scene_id"], label)
            self.assertEqual(state.visited_scenes, expected["visited_scenes"], label)
            self.assertEqual(state.flags, expected["flags"], label)
            self.assertEqual(state.clues_found, expected["clues_found"], label)
            self.assertEqual(state.subtlety, expected["subtlety"], label)
            self.assertEqual(state.seals, expected["seals"], label)
            self.assertEqual(state.influence_delta, expected["influence_delta"], label)
            self.assertEqual(state.corruption_delta, expected["corruption_delta"], label)
            self.assertEqual(state.insanity_delta, expected["insanity_delta"], label)
            self.assertEqual(state.pending_encounter, expected["pending_encounter"], label)
            self.assertEqual(state.completed, expected["completed"], label)
            self.assertEqual(state.ending_id, expected["ending_id"], label)
            self.assertEqual(state.debrief, expected["debrief"], label)
            self.assertEqual(len(state.step_log), expected["step_count"], label)

    def test_original_ip_terms(self):
        blob = ""
        for relative in (
            "data/cases/cinder_choir.json",
            "data/cases/lantern_vault.json",
            "data/campaigns/emberreach_arc.json",
            "design/15-campaign-arc-spec.md",
            "prototype/campaign.py",
        ):
            blob += (ROOT / relative).read_text(encoding="utf-8")
        blob += (ROOT / "data" / "cases" / "ash_ledger.json").read_text(encoding="utf-8")
        match = FORBIDDEN.search(blob)
        self.assertIsNone(match, f"forbidden term {match.group(0) if match else ''}")
        banned = re.compile(
            r"\b(warhammer|40k|dark heresy|inquisitor|autogun|dataslate|medicae|tech-use)\b",
            re.IGNORECASE,
        )
        hit = banned.search(blob)
        self.assertIsNone(hit, f"banned term {hit.group(0) if hit else ''}")


class TestCampaignData(unittest.TestCase):
    def test_campaign_loads_and_validates_referenced_cases(self):
        campaign = load_campaign()
        expected = FIXTURE["load_campaign"]
        self.assertEqual(campaign["id"], expected["id"])
        self.assertEqual(campaign["title"], expected["title"])
        self.assertEqual([chapter["id"] for chapter in campaign["chapters"]], expected["chapter_ids"])
        self.assertEqual([chapter["type"] for chapter in campaign["chapters"]], expected["chapter_types"])
        self.assertEqual(expected["case_ids"], ["ash_ledger", "cinder_choir", "lantern_vault"])
        self.assertGreaterEqual(len(campaign["epilogue_tiers"]), 4)
        self.assertEqual(len(campaign["epilogue_tiers"]), expected["epilogue_count"])

    def test_validation_rejects_bad_chapter_order_and_missing_case(self):
        payload = json.loads((ROOT / "data" / "campaigns" / "emberreach_arc.json").read_text(encoding="utf-8"))
        payload["chapters"][0]["type"] = "downtime"
        with self.assertRaises(CampaignError) as order:
            validate_campaign(payload)
        self.assertEqual(order.exception.code, "invalid_chapter_order")
        payload = json.loads((ROOT / "data" / "campaigns" / "emberreach_arc.json").read_text(encoding="utf-8"))
        payload["chapters"][2]["case_path"] = "cases/missing_case.json"
        with self.assertRaises(CampaignError) as missing:
            validate_campaign(payload)
        self.assertEqual(missing.exception.code, "missing_case_file")


class TestCampaignRunner(unittest.TestCase):
    def test_start_and_entry_modifiers(self):
        campaign = load_campaign()
        play = FIXTURE["campaign_playthroughs"][0]
        hub = _hub_from_fixture(play)
        state = start_campaign(campaign, hub=hub, subtlety=play["subtlety"], seals=play["seals"],
                               seed=play["seed"], influence=play["influence"])
        expected = FIXTURE["campaign_start"]["expected"]
        self.assertEqual(state.phase, expected["phase"])
        self.assertEqual(state.chapter_index, expected["chapter_index"])
        self.assertEqual(state.current_case_id, expected["current_case_id"])
        self.assertEqual(state.case_state.current_scene_id, expected["scene"])

        for step in play["cases"][0]:
            if state.case_state.pending_encounter is not None:
                resolve_pending_encounter(state.case_state, "victory")
            apply_campaign_choice(campaign, state, step["choice_id"], roll=step.get("roll"),
                                  target=step.get("target"),
                                  qualified_assistants=step.get("qualified_assistants", 0))
        after = FIXTURE["after_case1_clean"]
        self.assertEqual(state.phase, after["phase"])
        self.assertEqual(state.campaign_flags, after["campaign_flags"])
        self.assertEqual(state.hub.subtlety, after["subtlety"])
        self.assertEqual(state.hub.influence, after["influence"])
        for assignment in FIXTURE["downtime_assignments"]:
            assign_campaign_downtime(state, assignment["member_id"], assignment["action_id"])
        resolve_campaign_downtime(campaign, state)
        opened = FIXTURE["after_downtime1_clean"]
        self.assertEqual(state.current_case_id, opened["current_case_id"])
        self.assertEqual(state.case_state.clues_found, opened["case_clues"])
        self.assertEqual(state.case_state.flags, opened["case_flags"])
        self.assertEqual(state.case_state.subtlety, opened["case_subtlety"])
        available = [choice["id"] for choice in get_available_choices(
            load_case(ROOT / "data" / "cases" / "cinder_choir.json"), state.case_state)]
        self.assertIn("use_pier_nine_mark", available)

    def test_campaign_playthrough_fixtures(self):
        for play in FIXTURE["campaign_playthroughs"]:
            _campaign, state, cycles = _run_campaign(play)
            _assert_campaign_expected(self, state, play["expected"], cycles, play["id"])

    def test_wrong_phase_actions_raise(self):
        campaign = load_campaign()
        state = start_campaign(campaign, seals=1)
        with self.assertRaises(CampaignError) as downtime:
            resolve_campaign_downtime(campaign, state)
        self.assertEqual(downtime.exception.code, "not_downtime_chapter")
        apply_campaign_choice(campaign, state, "depart_for_pier_nine")
        apply_campaign_choice(campaign, state, "demand_escort")
        apply_campaign_choice(campaign, state, "abandon_case")
        with self.assertRaises(CampaignError) as case_phase:
            apply_campaign_choice(campaign, state, "quiet_purge")
        self.assertEqual(case_phase.exception.code, "not_case_chapter")

    def test_export_import_round_trip(self):
        campaign = load_campaign()
        play = FIXTURE["campaign_playthroughs"][0]
        hub = _hub_from_fixture(play)
        state = start_campaign(campaign, hub=hub, subtlety=play["subtlety"], seals=play["seals"],
                               seed=play["seed"], influence=play["influence"])
        for step in play["cases"][0]:
            if state.case_state.pending_encounter is not None:
                resolve_pending_encounter(state.case_state, "victory")
            apply_campaign_choice(campaign, state, step["choice_id"], roll=step.get("roll"),
                                  target=step.get("target"),
                                  qualified_assistants=step.get("qualified_assistants", 0))
        exported = export_campaign_progress(state)
        restored = import_campaign_progress(json.loads(json.dumps(exported)))
        self.assertEqual(export_campaign_progress(restored), exported)
        expected = FIXTURE["export_import"]["expected"]
        self.assertEqual(restored.campaign_id, expected["campaign_id"])
        self.assertEqual(restored.chapter_index, expected["chapter_index"])
        self.assertEqual(restored.phase, expected["phase"])
        self.assertEqual(restored.campaign_flags, expected["campaign_flags"])
        self.assertEqual([entry["ending_id"] for entry in restored.completed_endings], expected["completed_ending_ids"])
        self.assertEqual(restored.hub.subtlety, expected["hub_subtlety"])
        self.assertEqual(restored.hub.influence, expected["hub_influence"])
        self.assertEqual(len(restored.step_log), expected["step_count"])

    def test_current_case_id_must_be_a_string(self):
        campaign = load_campaign()
        state = start_campaign(campaign)
        exported = export_campaign_progress(state)
        exported["current_case_id"] = {}
        with self.assertRaises(CampaignError) as bad:
            import_campaign_progress(exported)
        self.assertEqual(bad.exception.code, "invalid_progress")

    def test_epilogue_requires_three_cases(self):
        campaign = load_campaign()
        state = start_campaign(campaign)
        with self.assertRaises(CampaignError) as locked:
            evaluate_epilogue(campaign, state)
        self.assertEqual(locked.exception.code, "epilogue_locked")
        self.assertIsNotNone(begin_current_case(campaign, state))
