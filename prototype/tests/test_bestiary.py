"""Grimdark bestiary, encounter budgets, swarms, AI intent, and parity fixtures."""
import json
import pathlib
import re
import unittest

from prototype.bestiary import (
    BestiaryError, apply_swarm_damage, build_encounter, calculate_encounter_budget,
    choose_tactical_intent, evaluate_encounter, filter_adversaries, get_adversary,
    load_bestiary, spawn_adversary,
)

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "bestiary_parity_fixtures.json").read_text(encoding="utf-8"))
FORBIDDEN = re.compile(
    r"\b(bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|"
    r"ork|eldar|tyranid|astartes|"
    + "auto" + "gun|"
    + "data" + "slate|"
    + "tech" + "-use|"
    + "medi" + r"cae)\b",
    re.IGNORECASE,
)


class TestBestiaryData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bestiary = load_bestiary()

    def test_twenty_adversaries_five_per_faction(self):
        adversaries = self.bestiary["adversaries"]
        self.assertEqual(len(adversaries), 20)
        counts = {}
        for entry in adversaries:
            counts[entry["faction"]] = counts.get(entry["faction"], 0) + 1
            self.assertEqual(set(entry["characteristics"]), {"ws", "bs", "str", "tgh", "agil", "int", "per", "wp", "fel"})
            self.assertEqual(set(entry["armour_by_location"]),
                             {"head", "body", "left_arm", "right_arm", "left_leg", "right_leg"})
            self.assertGreater(entry["wounds"], 0)
            self.assertGreater(entry["threat_rating"], 0)
            self.assertTrue(entry["weapons"])
        self.assertEqual(counts, {
            "spire_underworld": 5, "hollow_cult": 5, "unlight_horrors": 5, "rogue_mechanisms": 5,
        })
        self.assertEqual(len({entry["id"] for entry in adversaries}), 20)

    def test_original_ip_terms(self):
        blob = (ROOT / "data" / "bestiary.json").read_text(encoding="utf-8")
        blob += (ROOT / "design" / "11-bestiary-and-encounters-spec.md").read_text(encoding="utf-8")
        match = FORBIDDEN.search(blob)
        self.assertIsNone(match, f"forbidden term {match.group(0) if match else ''}")

    def test_get_and_filter(self):
        pack = get_adversary("gutter_knife_pack", self.bestiary)
        self.assertEqual(pack["name"], "Gutter-Knife Pack")
        with self.assertRaises(BestiaryError) as missing:
            get_adversary("nope", self.bestiary)
        self.assertEqual(missing.exception.code, "unknown_adversary")
        minions = filter_adversaries(self.bestiary, faction="spire_underworld", tier="minion")
        self.assertEqual([entry["id"] for entry in minions], ["gutter_knife_pack"])
        cheap = filter_adversaries(self.bestiary, max_threat=20)
        self.assertEqual([entry["id"] for entry in cheap],
                         ["gutter_knife_pack", "unlight_initiate", "wisp_stalker", "feral_lumen_drone"])
        snipers = filter_adversaries(self.bestiary, ai_role="sniper")
        self.assertEqual([entry["id"] for entry in snipers], ["chem_needle_adept"])

    def test_validation_rejects_duplicate_and_bad_schema(self):
        payload = json.loads((ROOT / "data" / "bestiary.json").read_text(encoding="utf-8"))
        payload["adversaries"][1]["id"] = payload["adversaries"][0]["id"]
        from prototype.bestiary import validate_bestiary
        with self.assertRaises(BestiaryError) as dup:
            validate_bestiary(payload)
        self.assertEqual(dup.exception.code, "duplicate_id")
        payload = json.loads((ROOT / "data" / "bestiary.json").read_text(encoding="utf-8"))
        payload["adversaries"][0]["faction"] = "not_a_faction"
        with self.assertRaises(BestiaryError) as bad:
            validate_bestiary(payload)
        self.assertEqual(bad.exception.code, "invalid_faction")


class TestEncounterBudgets(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bestiary = load_bestiary()

    def test_budget_fixtures(self):
        for case in FIXTURE["budgets"]:
            got = calculate_encounter_budget(case["party_size"], case["average_rank"], case["difficulty"], self.bestiary)
            self.assertEqual(got, case["expected"], case["id"])

    def test_budget_rejects_bad_inputs(self):
        with self.assertRaises(BestiaryError):
            calculate_encounter_budget(0, 1, "standard", self.bestiary)
        with self.assertRaises(BestiaryError):
            calculate_encounter_budget(4, 9, "standard", self.bestiary)
        with self.assertRaises(BestiaryError):
            calculate_encounter_budget(4, 1, "impossible", self.bestiary)

    def test_evaluate_fixtures(self):
        for case in FIXTURE["evaluate"]:
            got = evaluate_encounter(self.bestiary, case["adversary_ids"], case["party_size"], case["average_rank"])
            expected = case["expected"]
            self.assertEqual(got["total_threat"], expected["total_threat"], case["id"])
            self.assertEqual(got["budget_ratio_milli"], expected["budget_ratio_milli"], case["id"])
            self.assertEqual(got["budget_ratio"], expected["budget_ratio"], case["id"])
            self.assertEqual(got["difficulty_band"], expected["difficulty_band"], case["id"])
            self.assertEqual(got["max_fear_rating"], expected["max_fear_rating"], case["id"])
            self.assertEqual(got["has_swarm"], expected["has_swarm"], case["id"])
            self.assertEqual(got["role_counts"], expected["role_counts"], case["id"])
            self.assertEqual(got["standard_budget"], expected["standard_budget"], case["id"])

    def test_build_encounter_fixtures_are_deterministic(self):
        for case in FIXTURE["build_encounter"]:
            first = build_encounter(self.bestiary, case["faction"], case["budget"], case["seed"])
            second = build_encounter(self.bestiary, case["faction"], case["budget"], case["seed"])
            self.assertEqual(first, second)
            self.assertEqual(first["adversary_ids"], case["adversary_ids"], case)
            self.assertEqual(first["total_threat"], case["total_threat"])
            self.assertEqual(first["remaining_budget"], case["remaining_budget"])
            self.assertLessEqual(first["total_threat"], case["budget"])


class TestSpawnSwarmAndIntent(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bestiary = load_bestiary()

    def test_spawn_copies_template_state(self):
        template = get_adversary("cinder_pit_boss", self.bestiary)
        inst = spawn_adversary(template, "boss-1")
        self.assertEqual(inst.instance_id, "boss-1")
        self.assertEqual(inst.current_wounds, template["wounds"])
        self.assertEqual(inst.max_wounds, template["wounds"])
        self.assertIsNone(inst.current_magnitude)
        self.assertEqual(inst.fatigue, 0)
        self.assertFalse(inst.broken)
        swarm = spawn_adversary(get_adversary("wisp_stalker", self.bestiary), "wisp-1")
        self.assertEqual(swarm.starting_magnitude, 12)
        self.assertEqual(swarm.current_magnitude, 12)

    def test_swarm_damage_fixtures(self):
        for case in FIXTURE["swarm_damage"]:
            inst = spawn_adversary(get_adversary(case["template_id"], self.bestiary), case["id"])
            result = None
            for hit in case["hits"]:
                result = apply_swarm_damage(inst, hit["raw_damage"], hit["is_blast_or_flame"], self.bestiary)
            expected = case["expected"]
            self.assertEqual(result["magnitude"], expected["magnitude"], case["id"])
            self.assertEqual(result["magnitude_lost"], expected["magnitude_lost"], case["id"])
            self.assertEqual(result["size_tier"], expected["size_tier"], case["id"])
            self.assertEqual(result["bonus_damage"], expected["bonus_damage"], case["id"])
            self.assertEqual(result["health_percent"], expected["health_percent"], case["id"])
            self.assertEqual(result["broken"], expected["broken"], case["id"])
            self.assertEqual(result["dispersed"], expected["dispersed"], case["id"])
            self.assertEqual(inst.broken, expected["broken"], case["id"])

    def test_swarm_damage_rejects_non_swarm(self):
        inst = spawn_adversary(get_adversary("cinder_pit_boss", self.bestiary), "boss-1")
        with self.assertRaises(BestiaryError) as err:
            apply_swarm_damage(inst, 3, False, self.bestiary)
        self.assertEqual(err.exception.code, "not_swarm")

    def test_intent_fixtures(self):
        for case in FIXTURE["intents"]:
            inst = spawn_adversary(get_adversary(case["template_id"], self.bestiary), case["id"])
            if "current_wounds" in case:
                inst.current_wounds = case["current_wounds"]
            got = choose_tactical_intent(inst, case["distance_band"], case["allies_alive"], self.bestiary)
            self.assertEqual(got, case["expected"], case["id"])

    def test_intent_rejects_unknown_distance(self):
        inst = spawn_adversary(get_adversary("wire_hound", self.bestiary), "hound-1")
        with self.assertRaises(BestiaryError) as err:
            choose_tactical_intent(inst, "orbit", 1, self.bestiary)
        self.assertEqual(err.exception.code, "invalid_distance")
