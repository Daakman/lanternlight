import json
import pathlib
import random
import unittest
from prototype.data_loader import load_all
from prototype.character import Character, generate_character
from prototype.progression import (advance_characteristic, advance_skill, award_xp,
                                    buy_characteristic_advance, buy_skill_advance, buy_talent,
                                    can_buy_characteristic_advance, can_buy_skill_advance,
                                    can_buy_talent, ensure_progression_state, gain_corruption,
                                    gain_insanity, get_career_rank, list_available_advances,
                                    spend_fate)

PROGRESSION_FIXTURE = json.loads((pathlib.Path(__file__).resolve().parents[2]
                                 / "tests" / "progression_parity_fixtures.json").read_text(encoding="utf-8"))


class TestProgression(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.data = load_all()

    def _char(self):
        return generate_character(self.data, random.Random(1), "Hero", "spire_city", "lanternate_watcher")

    def test_advance_costs_xp_and_adds_10(self):
        c = self._char(); award_xp(c, 100)
        self.assertTrue(advance_characteristic(self.data, c, "ws"))
        self.assertEqual(c.xp, 0); self.assertEqual(c.characteristic_advances["ws"], 1)

    def test_advance_requires_xp(self):
        self.assertFalse(advance_characteristic(self.data, self._char(), "ws"))

    def test_second_advance_costs_more(self):
        c = self._char(); award_xp(c, 100 + 200)
        self.assertTrue(advance_characteristic(self.data, c, "ws"))
        self.assertTrue(advance_characteristic(self.data, c, "ws"))
        self.assertEqual(c.xp, 0)

    def test_skill_advance(self):
        c = self._char(); award_xp(c, 100)
        self.assertTrue(advance_skill(self.data, c, "awareness"))
        self.assertEqual(c.skills["awareness"], 20)

    def test_fate_points(self):
        c = self._char(); self.assertTrue(spend_fate(c)); self.assertEqual(c.fate_current, 1)
        c.fate_current = 0; self.assertFalse(spend_fate(c))

    def test_corruption_thresholds_and_cap(self):
        c = self._char()
        self.assertEqual(gain_corruption(c, 12), [10])
        self.assertEqual(gain_corruption(c, 200), [20, 30, 40, 50, 60, 70, 80, 90, 100])
        self.assertEqual(c.corruption, 100)
        self.assertEqual(gain_insanity(c, 5), [])


def _fixture_character(data, overrides=None):
    spec = dict(PROGRESSION_FIXTURE["base_character"])
    if overrides:
        spec.update({k: v for k, v in overrides.items() if k in spec or k in (
            "characteristic_advances", "skill_tiers", "talent_counts", "career_id")})
        if "characteristics" in overrides:
            chars = dict(PROGRESSION_FIXTURE["base_character"]["characteristics"])
            chars.update(overrides["characteristics"])
            spec["characteristics"] = chars
        if "skills" in overrides:
            skills = dict(PROGRESSION_FIXTURE["base_character"]["skills"])
            skills.update(overrides["skills"])
            spec["skills"] = skills
        if "talents" in overrides:
            spec["talents"] = list(overrides["talents"])
    character = Character(
        name=spec["name"], homeworld_id=spec["homeworld_id"], career_id=spec["career_id"],
        characteristics=dict(spec["characteristics"]), skills=dict(spec["skills"]),
        talents=list(spec["talents"]), max_wounds=spec["max_wounds"], wounds=spec["wounds"],
        xp=spec.get("xp", 0), xp_total=spec.get("xp_total", 0), xp_spent=spec.get("xp_spent", 0),
        characteristic_advances=dict(spec.get("characteristic_advances", {})),
        skill_tiers=dict(spec.get("skill_tiers", {})),
        talent_counts=dict(spec.get("talent_counts", {})),
    )
    if overrides:
        if "xp_total" in overrides:
            character.xp_total = overrides["xp_total"]
            character.xp = overrides["xp_total"] - character.xp_spent
        if "max_wounds" in overrides:
            character.max_wounds = overrides["max_wounds"]
        if "wounds" in overrides:
            character.wounds = overrides["wounds"]
        if "characteristic_advances" in overrides:
            character.characteristic_advances = dict(overrides["characteristic_advances"])
        if "skill_tiers" in overrides:
            character.skill_tiers.update(overrides["skill_tiers"])
        if "talent_counts" in overrides:
            character.talent_counts.update(overrides["talent_counts"])
    ensure_progression_state(character, data)
    return character


class TestProgressionParityFixtures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all()

    def test_rank_thresholds(self):
        for case in PROGRESSION_FIXTURE["rank_thresholds"]:
            info = get_career_rank(case["xp_total"], case["career_id"], self.data)
            self.assertEqual(info["rank"], case["rank"], case)
            self.assertEqual(info["title"], case["title"], case)

    def test_award_xp_rank_ups(self):
        for case in PROGRESSION_FIXTURE["award_xp"]:
            character = _fixture_character(self.data)
            amounts = case.get("amounts", [case.get("amount")])
            for amount in amounts:
                award_xp(character, amount, self.data)
            expected = case["expected"]
            self.assertEqual(character.xp_total, expected["xp_total"], case["id"])
            self.assertEqual(character.xp_available, expected["xp_available"], case["id"])
            self.assertEqual(character.xp, expected["xp"], case["id"])
            self.assertEqual(character.career_rank, expected["career_rank"], case["id"])
            self.assertEqual(character.career_rank_title, expected["career_rank_title"], case["id"])

    def test_characteristic_advances(self):
        for case in PROGRESSION_FIXTURE["characteristic_advances"]:
            character = _fixture_character(self.data, case)
            check = can_buy_characteristic_advance(character, case["char_id"], self.data)
            expected = case["expected"]
            self.assertEqual(check["ok"], expected["ok"], case["id"])
            if "cost" in expected:
                self.assertEqual(check["cost"], expected["cost"], case["id"])
            if "reason_contains" in expected:
                self.assertIn(expected["reason_contains"], check["reason"], case["id"])
            if case["buy"]:
                self.assertTrue(buy_characteristic_advance(character, case["char_id"], self.data), case["id"])
                self.assertEqual(character.characteristics[case["char_id"]], expected["characteristic"], case["id"])
                self.assertEqual(character.characteristic_advances[case["char_id"]], expected["advances"], case["id"])
                self.assertEqual(character.xp_spent, expected["xp_spent"], case["id"])
                self.assertEqual(character.xp_available, expected["xp_available"], case["id"])
                self.assertEqual(check["aptitude"], expected["aptitude"], case["id"])
                self.assertEqual(check["tier"], expected["tier"], case["id"])
            else:
                self.assertFalse(buy_characteristic_advance(character, case["char_id"], self.data), case["id"])

    def test_skill_advances(self):
        for case in PROGRESSION_FIXTURE["skill_advances"]:
            character = _fixture_character(self.data, case)
            check = can_buy_skill_advance(character, case["skill_id"], self.data, tier=case.get("tier"))
            expected = case["expected"]
            self.assertEqual(check["ok"], expected["ok"], case["id"])
            if "cost" in expected:
                self.assertEqual(check["cost"], expected["cost"], case["id"])
            if "reason_contains" in expected:
                self.assertIn(expected["reason_contains"], check["reason"], case["id"])
            if case["buy"]:
                self.assertTrue(buy_skill_advance(character, case["skill_id"], self.data, tier=case.get("tier")), case["id"])
                self.assertEqual(character.skills[case["skill_id"]], expected["skill_bonus"], case["id"])
                self.assertEqual(character.skill_tiers[case["skill_id"]], expected["skill_tier"], case["id"])
                self.assertEqual(character.xp_spent, expected["xp_spent"], case["id"])
                self.assertEqual(character.xp_available, expected["xp_available"], case["id"])
            else:
                self.assertFalse(buy_skill_advance(character, case["skill_id"], self.data, tier=case.get("tier")), case["id"])

    def test_talents(self):
        for case in PROGRESSION_FIXTURE["talents"]:
            character = _fixture_character(self.data, case)
            check = can_buy_talent(character, case["talent_id"], self.data)
            expected = case["expected"]
            self.assertEqual(check["ok"], expected["ok"], case["id"])
            if "cost" in expected:
                self.assertEqual(check["cost"], expected["cost"], case["id"])
            if "reason_contains" in expected:
                self.assertIn(expected["reason_contains"], check["reason"], case["id"])
            if case["buy"]:
                self.assertTrue(buy_talent(character, case["talent_id"], self.data), case["id"])
                self.assertEqual(character.talent_counts[case["talent_id"]], expected["owned"], case["id"])
                if "xp_available" in expected:
                    self.assertEqual(character.xp_available, expected["xp_available"], case["id"])
                if "xp_spent" in expected:
                    self.assertEqual(character.xp_spent, expected["xp_spent"], case["id"])
                if "max_wounds" in expected:
                    self.assertEqual(character.max_wounds, expected["max_wounds"], case["id"])
                    self.assertEqual(character.wounds, expected["wounds"], case["id"])
                if "wits_bonus" in expected:
                    self.assertEqual(character.skills.get("wits", 0), expected["wits_bonus"], case["id"])
                if "career_rank" in expected:
                    self.assertEqual(character.career_rank, expected["career_rank"], case["id"])
            else:
                self.assertFalse(buy_talent(character, case["talent_id"], self.data), case["id"])

    def test_list_available_advances(self):
        for case in PROGRESSION_FIXTURE["list_available"]:
            character = _fixture_character(self.data, case)
            listing = list_available_advances(character, self.data)
            expected = case["expected"]
            self.assertEqual(listing["career_rank"], expected["career_rank"], case["id"])
            self.assertEqual(listing["career_rank_title"], expected["career_rank_title"], case["id"])
            self.assertEqual(listing["xp_available"], expected["xp_available"], case["id"])
            char_ids = [row["id"] for row in listing["characteristics"]]
            self.assertEqual(char_ids, expected["characteristic_ids"], case["id"])
            ws = next(row for row in listing["characteristics"] if row["id"] == "ws")
            self.assertEqual(ws["eligible"], expected["ws_eligible"], case["id"])
            self.assertEqual(ws["cost"], expected["ws_cost"], case["id"])
            self.assertEqual("int" in char_ids, expected["int_listed"], case["id"])
            wits = next(row for row in listing["skills"] if row["id"] == "wits")
            self.assertEqual(wits["eligible"], expected["wits_eligible"], case["id"])
            self.assertEqual(wits["cost"], expected["wits_cost"], case["id"])
            awareness = next(row for row in listing["skills"] if row["id"] == "awareness")
            self.assertEqual(awareness["next_tier"], expected["awareness_next_tier"], case["id"])
            talent_ids = [row["id"] for row in listing["talents"]]
            dock_sense = next(row for row in listing["talents"] if row["id"] == "dock_sense")
            self.assertEqual(dock_sense["eligible"], expected["streetwise_eligible"], case["id"])
            self.assertEqual("lanternate_standing" in talent_ids, expected["peer_listed"], case["id"])
            self.assertEqual("lantern_gap" in talent_ids, expected["deadeye_listed"], case["id"])

    def test_legacy_save_hydrates_xp_total(self):
        character = generate_character(self.data, random.Random(1), "Hero", "spire_city", "lanternate_watcher")
        payload = {
            "name": character.name, "homeworld_id": character.homeworld_id, "career_id": character.career_id,
            "characteristics": dict(character.characteristics), "skills": dict(character.skills),
            "talents": list(character.talents), "traits": list(character.traits), "gear": list(character.gear),
            "max_wounds": character.max_wounds, "wounds": character.wounds,
            "critical_damage": character.critical_damage, "max_critical_damage": character.max_critical_damage,
            "corruption": character.corruption, "insanity": character.insanity,
            "fate_points": character.fate_current, "xp": 55,
            "armour_rating": character.armour_rating, "psychic": character.psychic,
            "characteristic_advances": {}, "skill_advances": {},
        }
        from prototype.character import character_from_dict
        loaded = character_from_dict(self.data, payload)
        self.assertEqual(loaded.xp, 55)
        self.assertEqual(loaded.xp_total, 55)
        self.assertEqual(loaded.career_rank, 1)


if __name__ == "__main__":
    unittest.main()
