"""Character creation wizard, omen table, and parity fixtures."""
import json
import pathlib
import re
import unittest

from prototype.chargen import (
    CharGenError, OmenPackageDraft, allocate_point_buy, build_character, generate_random_acolyte,
    load_chargen_data, lookup_omen, roll_characteristics, validate_chargen_data,
)
from prototype.party import MemberSnapshot
from prototype.save_load import canonical_json

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "chargen_parity_fixtures.json").read_text(encoding="utf-8"))
FORBIDDEN = re.compile(
    r"\b(bolter|lasgun|psyker|warp|chaos|imperium|inquisitor|adeptus|servitor|"
    r"ork|eldar|tyranid|astartes|"
    + "auto" + "gun|"
    + "data" + "slate|"
    + "tech" + "-use|"
    + "medi" + r"cae)\b",
    re.IGNORECASE,
)
MEMBER_KEYS = (
    "name", "homeworld_id", "career_id", "characteristics", "skills", "talents", "traits", "gear",
    "max_wounds", "wounds", "corruption", "insanity", "xp", "psychic", "xp_total",
    "xp_spent", "career_rank", "career_rank_title", "channel_rating", "fate_max", "fate_current",
    "inventory", "equipped_gear", "influence",
)


def _slim(member):
    return {key: member[key] for key in MEMBER_KEYS}


class TestCharGenData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_chargen_data()

    def test_six_homeworlds_backgrounds_careers_and_ten_omens(self):
        self.assertEqual(len(self.data["homeworlds"]), 6)
        self.assertEqual(len(self.data["backgrounds"]), 6)
        self.assertEqual(len(self.data["careers"]), 6)
        self.assertEqual(len(self.data["omens"]), 10)
        self.assertEqual(len({entry["id"] for entry in self.data["homeworlds"]}), 6)
        for homeworld in self.data["homeworlds"]:
            self.assertEqual(sorted(homeworld["characteristic_modifiers"].values()), [-5, 5])
            self.assertGreaterEqual(homeworld["wounds_base"], 0)
            self.assertGreaterEqual(homeworld["sparks_base"], 0)
        for career in self.data["careers"]:
            self.assertEqual(career["starting_xp"], 400)
            self.assertTrue(career["rank_1_title"])
            self.assertEqual(len(career["aptitudes"]), 3)

    def test_original_ip_terms(self):
        blob = (ROOT / "data" / "chargen.json").read_text(encoding="utf-8")
        blob += (ROOT / "design" / "13-character-creation-spec.md").read_text(encoding="utf-8")
        match = FORBIDDEN.search(blob)
        self.assertIsNone(match, f"forbidden term {match.group(0) if match else ''}")

    def test_validation_rejects_duplicate_ids_and_broken_omen_ranges(self):
        payload = json.loads((ROOT / "data" / "chargen.json").read_text(encoding="utf-8"))
        payload["homeworlds"][1]["id"] = payload["homeworlds"][0]["id"]
        with self.assertRaises(CharGenError) as dup:
            validate_chargen_data(payload)
        self.assertEqual(dup.exception.code, "duplicate_id")
        payload = json.loads((ROOT / "data" / "chargen.json").read_text(encoding="utf-8"))
        payload["omens"][1]["min"] = 12
        with self.assertRaises(CharGenError) as gap:
            validate_chargen_data(payload)
        self.assertEqual(gap.exception.code, "invalid_omen_ranges")


class TestCharGenMechanics(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_chargen_data()

    def test_rolled_fixtures(self):
        for case in FIXTURE["rolled"]:
            got = roll_characteristics(
                self.data, case["homeworld_id"], dice=case["dice"],
                reroll_lowest=case["reroll_lowest"],
            )
            self.assertEqual(got["base_rolls"], case["expected"]["base_rolls"], case["id"])
            self.assertEqual(got["characteristics"], case["expected"]["characteristics"], case["id"])

    def test_reroll_lowest_fixtures(self):
        for case in FIXTURE["reroll_lowest"]:
            got = roll_characteristics(
                self.data, case["homeworld_id"], dice=case["dice"],
                reroll_lowest=True, reroll_dice=case["reroll_dice"],
            )
            self.assertEqual(got["rerolled_characteristic"], case["expected"]["rerolled_characteristic"], case["id"])
            self.assertEqual(got["base_rolls"], case["expected"]["base_rolls"], case["id"])
            self.assertEqual(got["characteristics"], case["expected"]["characteristics"], case["id"])

    def test_point_buy_fixtures(self):
        for case in FIXTURE["point_buy"]:
            got = allocate_point_buy(self.data, case["allocations"], case["homeworld_id"])
            self.assertEqual(got["characteristics"], case["expected"]["characteristics"], case["id"])
            self.assertEqual(got["points_spent"], 60, case["id"])

    def test_point_buy_errors(self):
        for case in FIXTURE["point_buy_errors"]:
            with self.assertRaises(CharGenError) as err:
                allocate_point_buy(self.data, case["allocations"])
            self.assertEqual(err.exception.code, case["code"], case["id"])

    def test_omen_fixtures(self):
        for case in FIXTURE["omens"]:
            self.assertEqual(lookup_omen(case["roll"], self.data)["id"], case["expected_id"], case["roll"])
        with self.assertRaises(CharGenError) as err:
            lookup_omen(0, self.data)
        self.assertEqual(err.exception.code, "invalid_roll")

    def test_build_character_fixtures(self):
        for case in FIXTURE["build_character"]:
            spec = case["input"]
            got = build_character(
                self.data, spec["name"], spec["homeworld_id"], spec["background_id"], spec["career_id"],
                spec["stat_mode"], allocations=spec.get("allocations"), dice=spec.get("dice"),
                reroll_lowest=spec.get("reroll_lowest", False), reroll_dice=spec.get("reroll_dice"),
                talent_choice=spec["talent_choice"], skill_choice=spec["skill_choice"],
                wounds_roll=spec["wounds_roll"], sparks_roll=spec["sparks_roll"], omen_roll=spec["omen_roll"],
            )
            self.assertEqual(_slim(got["member"]), case["expected_member"], case["id"])
            self.assertEqual(got["summary"], case["expected_summary"], case["id"])
            restored = MemberSnapshot.from_dict(got["member"])
            self.assertEqual(restored.name, spec["name"])
            self.assertEqual(canonical_json(restored.to_dict()), canonical_json(got["member"]))

    def test_generate_random_acolyte_fixtures(self):
        for case in FIXTURE["generate_random_acolyte"]:
            got = generate_random_acolyte(self.data, case["name"], case["seed"])
            self.assertEqual(_slim(got["member"]), case["expected_member"], case["seed"])
            self.assertEqual(got["summary"], case["expected_summary"], case["seed"])
            again = generate_random_acolyte(self.data, case["name"], case["seed"])
            self.assertEqual(again["member"], got["member"])

    def test_starting_loadout_equips_chosen_kit(self):
        built = build_character(
            self.data, "Mira Venn", "ash_hab_stacks", "dock_clerk", "case_scribe", "rolled",
            dice=[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1, 2, 3, 4, 5, 6, 7, 8],
            talent_choice="dock_sense", skill_choice="survey",
            wounds_roll=3, sparks_roll=8, omen_roll=25, loadout_id="pistol_kit",
        )
        self.assertEqual(built["member"]["equipped_weapon"], "venom_pistol")
        self.assertIn("serrated_blade", built["member"]["inventory"])
        self.assertIn("undercity_wrap", built["member"]["equipped_armour"])
        self.assertIn("lockpick_roll", built["member"]["inventory"])
        self.assertIn("glow_rod", built["member"]["inventory"])

    def test_build_rejects_bad_choices(self):
        with self.assertRaises(CharGenError) as talent:
            build_character(
                self.data, "Mira Venn", "ash_hab_stacks", "dock_clerk", "case_scribe", "rolled",
                dice=[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 1, 2, 3, 4, 5, 6, 7, 8],
                talent_choice="roof_landing", skill_choice="survey",
                wounds_roll=3, sparks_roll=8, omen_roll=25,
            )
        self.assertEqual(talent.exception.code, "invalid_talent_choice")
        with self.assertRaises(CharGenError) as mode:
            build_character(
                self.data, "Mira Venn", "ash_hab_stacks", "dock_clerk", "case_scribe", "mystery",
                talent_choice="dock_sense", skill_choice="survey",
                wounds_roll=3, sparks_roll=8, omen_roll=25,
            )
        self.assertEqual(mode.exception.code, "invalid_stat_mode")

    def test_omen_package_rolls_once_and_resets_for_a_new_draft(self):
        draft = OmenPackageDraft()
        first = draft.roll(self.data, wounds_roll=3, sparks_roll=8, omen_roll=25)
        self.assertEqual(first["wounds_roll"], 3)
        self.assertTrue(draft.locked)
        with self.assertRaises(CharGenError) as locked:
            draft.roll(self.data, wounds_roll=1, sparks_roll=1, omen_roll=1)
        self.assertEqual(locked.exception.code, "omen_locked")
        self.assertEqual(draft.wounds_roll, 3)
        draft.reset()
        self.assertFalse(draft.locked)
        second = draft.roll(self.data, seed=42)
        self.assertIn(second["wounds_roll"], range(1, 6))
        rolled = roll_characteristics(self.data, "lantern_archive", seed=7, reroll_lowest=True)
        self.assertTrue(rolled["reroll_lowest"])
