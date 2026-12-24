"""Subtlety, Influence requisition, and Magister case boards: data, engines, and parity fixtures."""
import json
import pathlib
import random
import unittest

from prototype.character import Character, character_from_dict, character_to_dict, generate_character
from prototype.data_loader import load_all
from prototype.investigation import (
    add_clue, adjust_subtlety, apply_subtlety_event, check_case_progress, get_subtlety_band,
    investigate_lead, new_cell, requisition_item,
)

FIXTURE = json.loads((pathlib.Path(__file__).resolve().parents[2]
                      / "tests" / "investigation_parity_fixtures.json").read_text(encoding="utf-8"))


class QueueRng:
    def __init__(self, values):
        self.values = list(values)

    def randint(self, a, b):
        if not self.values:
            raise AssertionError("rng exhausted")
        v = self.values.pop(0)
        assert a <= v <= b, f"stub value {v} outside [{a}, {b}]"
        return v


def _character(overrides=None):
    spec = dict(FIXTURE["base_character"])
    overrides = overrides or {}
    chars = dict(spec["characteristics"])
    chars.update(overrides.get("characteristics", {}))
    skills = dict(spec["skills"])
    skills.update(overrides.get("skills", {}))
    return Character(
        name=spec["name"], homeworld_id=spec["homeworld_id"], career_id=spec["career_id"],
        characteristics=chars, skills=skills,
        talents=list(overrides.get("talents", spec["talents"])),
        influence=overrides.get("influence", spec["influence"]),
        fatigue=overrides.get("fatigue", 0),
        conditions=dict(overrides.get("conditions", {})),
        max_wounds=spec["max_wounds"], wounds=spec["wounds"],
    )


class TestInvestigationData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_data_file_loads_and_validates(self):
        payload = self.data["investigation"]
        self.assertEqual(payload["subtlety"]["default"], 50)
        self.assertEqual(payload["influence"]["default"], 25)
        self.assertEqual(payload["availability_modifiers"]["near_unique"], -60)
        self.assertEqual(payload["requisition"]["seal_trade"]["influence_bonus"], 10)

    def test_generated_character_has_influence_default(self):
        character = generate_character(self.data, random.Random(2), "Hero", "foundry_world", "case_scribe")
        self.assertEqual(character.influence, 25)

    def test_save_roundtrip_and_legacy_load(self):
        character = generate_character(self.data, random.Random(3), "Hero", "spire_city", "lanternate_watcher")
        character.influence = 41
        loaded = character_from_dict(self.data, character_to_dict(character))
        self.assertEqual(loaded.influence, 41)
        legacy = {
            "name": character.name, "homeworld_id": character.homeworld_id, "career_id": character.career_id,
            "characteristics": dict(character.characteristics), "skills": dict(character.skills),
            "talents": list(character.talents), "traits": list(character.traits), "gear": list(character.gear),
            "max_wounds": character.max_wounds, "wounds": character.wounds,
            "critical_damage": character.critical_damage, "max_critical_damage": character.max_critical_damage,
            "corruption": character.corruption, "insanity": character.insanity,
            "fate_points": character.fate_current, "xp": character.xp,
            "armour_rating": character.armour_rating, "psychic": character.psychic,
            "characteristic_advances": {}, "skill_advances": {},
        }
        restored = character_from_dict(self.data, legacy)
        self.assertEqual(restored.influence, 25)

    def test_gear_and_armour_expose_availability(self):
        armour = {piece["id"]: piece["availability"] for piece in self.data["armour"]["armour"]}
        gear = {item["id"]: item["availability"] for item in self.data["gear"]["gear"]}
        self.assertEqual(armour["padded_hab_vest"], "common")
        self.assertEqual(armour["lanternate_aegis_mantle"], "very_rare")
        self.assertEqual(gear["filter_plugs"], "ubiquitous")
        self.assertEqual(gear["vigil_chrono"], "near_unique")


class TestInvestigationParity(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_subtlety_bands(self):
        for case in FIXTURE["subtlety_bands"]:
            band = get_subtlety_band(case["subtlety"], self.data)
            self.assertEqual(band["id"], case["id"], case)
            self.assertEqual(band["label"], case["label"], case)
            self.assertEqual(band["covert_modifier"], case["covert_modifier"], case)
            self.assertEqual(band["requisition_modifier"], case["requisition_modifier"], case)

    def test_adjust_subtlety_fixtures(self):
        for case in FIXTURE["adjust_subtlety"]:
            cell = new_cell(self.data, subtlety=case["subtlety"])
            result = adjust_subtlety(cell, case["delta"], case["reason"], self.data)
            expected = case["expected"]
            self.assertEqual(result["subtlety"], expected["subtlety"], case["id"])
            self.assertEqual(result["delta"], expected["delta"], case["id"])
            self.assertEqual(result["band_id"], expected["band_id"], case["id"])
            self.assertEqual(result["covert_modifier"], expected["covert_modifier"], case["id"])

    def test_subtlety_event_fixtures(self):
        for case in FIXTURE["subtlety_events"]:
            cell = new_cell(self.data, subtlety=case["start"])
            result = apply_subtlety_event(cell, case["id"], self.data)
            expected = case["expected"]
            self.assertEqual(result["subtlety"], expected["subtlety"], case["id"])
            self.assertEqual(result["delta"], expected["delta"], case["id"])
            self.assertEqual(result["band_id"], expected["band_id"], case["id"])
            self.assertEqual(result["heat"], expected["heat"], case["id"])
            self.assertEqual(result["clock"], expected["clock"], case["id"])

    def test_requisition_fixtures(self):
        for case in FIXTURE["requisition"]:
            character = _character(case)
            cell = None
            if "subtlety" in case or case.get("flash_seal"):
                cell = new_cell(self.data, subtlety=case.get("subtlety", 50))
            result = requisition_item(
                QueueRng(case["values"]), character, case["item_id"], self.data,
                cell=cell, flash_seal=case.get("flash_seal", False),
            )
            expected = case["expected"]
            self.assertEqual(result.success, expected["success"], case["id"])
            self.assertEqual(result.roll, expected["roll"], case["id"])
            self.assertEqual(result.target, expected["target"], case["id"])
            if "dos" in expected:
                self.assertEqual(result.dos, expected["dos"], case["id"])
            if "dof" in expected:
                self.assertEqual(result.dof, expected["dof"], case["id"])
            if "availability" in expected:
                self.assertEqual(result.availability, expected["availability"], case["id"])
            if "peer_bonus" in expected:
                self.assertEqual(result.peer_bonus, expected["peer_bonus"], case["id"])
            if "streetwise_bonus" in expected:
                self.assertEqual(result.streetwise_bonus, expected["streetwise_bonus"], case["id"])
            if "seal_bonus" in expected:
                self.assertEqual(result.seal_bonus, expected["seal_bonus"], case["id"])
            if "scrutiny_modifier" in expected:
                self.assertEqual(result.scrutiny_modifier, expected["scrutiny_modifier"], case["id"])
            self.assertEqual(result.subtlety_delta, expected.get("subtlety_delta", 0), case["id"])
            self.assertEqual(case["item_id"] in character.inventory, expected["inventory_contains"], case["id"])
            if "subtlety" in expected:
                self.assertEqual(cell.subtlety, expected["subtlety"], case["id"])

    def test_investigation_fixtures(self):
        for case in FIXTURE["investigation"]:
            character = _character(case)
            cell = new_cell(self.data, subtlety=case["subtlety"])
            result = investigate_lead(
                QueueRng(case["values"]), character, cell, case["lead_id"],
                case["skill_id"], case["difficulty"], self.data,
            )
            expected = case["expected"]
            self.assertEqual(result.success, expected["success"], case["id"])
            self.assertEqual(result.roll, expected["roll"], case["id"])
            self.assertEqual(result.target, expected["target"], case["id"])
            if "dos" in expected:
                self.assertEqual(result.dos, expected["dos"], case["id"])
            if "dof" in expected:
                self.assertEqual(result.dof, expected["dof"], case["id"])
            self.assertEqual(result.clue_id, expected.get("clue_id"), case["id"])
            if "insight_clue_id" in expected:
                self.assertEqual(result.insight_clue_id, expected["insight_clue_id"], case["id"])
            self.assertEqual(result.lead_status, expected["lead_status"], case["id"])
            if "covert_modifier" in expected:
                self.assertEqual(result.covert_modifier, expected["covert_modifier"], case["id"])
            if "condition_modifier" in expected:
                self.assertEqual(result.condition_modifier, expected["condition_modifier"], case["id"])
            if "clue_count" in expected:
                self.assertEqual(result.progress["clue_count"], expected["clue_count"], case["id"])
            if "resolved_leads" in expected:
                self.assertEqual(result.progress["resolved_leads"], expected["resolved_leads"], case["id"])
            if "heat" in expected:
                self.assertEqual(cell.heat, expected["heat"], case["id"])
            if "case_complete" in expected:
                self.assertEqual(result.progress["case_complete"], expected["case_complete"], case["id"])

    def test_case_completion_fixture(self):
        character = _character()
        cell = new_cell(self.data)
        spec = FIXTURE["case_completion"]
        for step in spec["steps"]:
            investigate_lead(QueueRng(step["values"]), character, cell, step["lead_id"],
                             step["skill_id"], "normal", self.data)
        progress = check_case_progress(cell)
        expected = spec["expected"]
        self.assertEqual(progress["clue_count"], expected["clue_count"])
        self.assertEqual(progress["resolved_leads"], expected["resolved_leads"])
        self.assertTrue(progress["conclusion_unlocked"])
        self.assertTrue(progress["case_complete"])

    def test_add_clue_is_idempotent(self):
        cell = new_cell(self.data)
        clue = cell.clue_catalog[0]
        first = add_clue(cell, clue)
        second = add_clue(cell, clue)
        self.assertTrue(first["added"])
        self.assertFalse(second["added"])
        self.assertEqual(check_case_progress(cell)["clue_count"], 1)


if __name__ == "__main__":
    unittest.main()
