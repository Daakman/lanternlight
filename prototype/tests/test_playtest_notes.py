"""Playtest notes: kit balance, retinue wording, and spoiler-free choices."""
import json
import pathlib
import re
import unittest

from prototype.chargen import load_chargen_data

ROOT = pathlib.Path(__file__).resolve().parents[2]
RANGE_RANK = {"melee": 0, "short": 1, "normal": 2, "standard": 2, "long": 3}
CELL_WORD = re.compile(r"\bcell\b", re.IGNORECASE)
PROTECTED = ("cell_exposed", "choir-master's cell", "narrow cell", "cellar")


def _load(name):
    return json.loads((ROOT / "data" / name).read_text(encoding="utf-8"))


def _weapon_map():
    return {entry["id"]: entry for entry in _load("weapons.json")["weapons"]}


def _armour_map():
    return {entry["id"]: entry for entry in _load("armour.json")["armour"]}


def _damage_bonus(expression):
    match = re.search(r"([+-]\d+)$", expression or "")
    return int(match.group(1)) if match else 0


def kit_vector(loadout, weapons, armour):
    ranged = next((weapons[wid] for wid in loadout["weapons"] if weapons[wid]["type"] == "ranged"), None)
    melee = next((weapons[wid] for wid in loadout["weapons"] if weapons[wid]["type"] == "melee"), None)
    coat = armour[loadout["armour"][0]]
    gear = set(loadout.get("gear") or [])
    heal = (3 if "field_apothecary_kit" in gear else 0) + (1 if "field_dressing" in gear else 0)
    utility = len(gear - {"field_apothecary_kit", "field_dressing"})
    return {
        "ranged_damage": _damage_bonus(ranged["damage"]) if ranged else -1,
        "penetration": int(ranged["penetration"]) if ranged else 0,
        "range": RANGE_RANK.get(ranged["range_band"], 0) if ranged else 0,
        "clip": int(ranged["clip"]) if ranged else 0,
        "reload": 3 - int(ranged["reload_actions"]) if ranged else 0,
        "melee_damage": _damage_bonus(melee["damage"]) if melee else 0,
        "melee_pen": int(melee["penetration"]) if melee else 0,
        "armour_ap": int(coat["ap"]),
        "armour_locations": len(coat["locations"]),
        "heal": heal,
        "utility": utility,
    }


def dominates(left, right):
    keys = left.keys()
    return all(left[key] >= right[key] for key in keys) and any(left[key] > right[key] for key in keys)


class TestStartingKitBalance(unittest.TestCase):
    def test_five_kits_have_identities_and_no_strict_winner(self):
        chargen = load_chargen_data()
        loadouts = chargen["starting_loadouts"]
        self.assertEqual(len(loadouts), 5)
        weapons = _weapon_map()
        armour = _armour_map()
        vectors = {entry["id"]: kit_vector(entry, weapons, armour) for entry in loadouts}
        for left_id, left in vectors.items():
            for right_id, right in vectors.items():
                if left_id == right_id:
                    continue
                self.assertFalse(
                    dominates(left, right),
                    f"{left_id} is strictly better than {right_id}: {left} vs {right}",
                )
        self.assertGreater(vectors["enforcer_kit"]["penetration"], vectors["autorifle_kit"]["penetration"])
        self.assertGreater(vectors["autorifle_kit"]["clip"], vectors["enforcer_kit"]["clip"])
        self.assertGreater(vectors["stormgun_kit"]["melee_pen"], vectors["enforcer_kit"]["melee_pen"])
        self.assertGreater(vectors["pistol_kit"]["utility"], vectors["enforcer_kit"]["utility"])
        self.assertGreater(vectors["warden_kit"]["armour_ap"], vectors["enforcer_kit"]["armour_ap"])
        self.assertEqual(vectors["warden_kit"]["melee_damage"], 0)


class TestRetinueTerminologyAndChoices(unittest.TestCase):
    def test_player_facing_case_copy_uses_retinue(self):
        for path in sorted((ROOT / "data" / "cases").glob("*.json")):
            for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
                lowered = line.lower()
                if any(token in lowered for token in PROTECTED):
                    continue
                self.assertIsNone(CELL_WORD.search(line), f"{path.name}:{number}: {line.strip()}")

    def test_choice_descriptions_name_the_action_not_the_result(self):
        for path in sorted((ROOT / "data" / "cases").glob("*.json")):
            case = json.loads(path.read_text(encoding="utf-8"))
            for scene in case["scenes"].values():
                for choice in scene.get("choices") or []:
                    description = choice.get("description") or ""
                    self.assertTrue(description, choice["id"])
                    self.assertNotIn("If the attempt fails", description)
                    self.assertNotEqual(description, choice.get("outcome_text"))
                    self.assertNotRegex(description, r"target\s+\d", re.IGNORECASE)
                    travels = choice.get("next_scene") not in (None, scene["id"])
                    if not travels:
                        for branch in ("on_success", "on_failure"):
                            dest = (choice.get(branch) or {}).get("next_scene")
                            if dest and dest != scene["id"]:
                                travels = True
                    if travels:
                        self.assertNotIn("[Travel →", description, choice["id"])

    def test_magister_questions_are_dialogue_topics(self):
        for case_id in ("ash_ledger", "cinder_choir", "lantern_vault"):
            case = json.loads((ROOT / "data" / "cases" / f"{case_id}.json").read_text(encoding="utf-8"))
            topics = [
                choice for choice in case["scenes"]["magister_briefing"]["choices"]
                if choice.get("dialogue_npc") == "Magister Ivelle"
            ]
            self.assertGreaterEqual(len(topics), 3, case_id)
            text = case["scenes"]["magister_briefing"]["text"]
            self.assertNotIn("does not sit", text)
            self.assertNotIn("and does not sit", text)
            self.assertIn("Ivelle", text)

    def test_safe_house_bottom_copy_and_chargen_note_data(self):
        downtime = _load("downtime.json")
        copy = downtime["hub_copy"]
        for key in ("assign_remaining", "resolve_cycle", "inspect_loadout", "save_game", "return_title"):
            self.assertGreater(len(copy[key]), 40, key)
        self.assertIn("Recuperate", copy["assign_remaining"])
        self.assertIn("upkeep", copy["resolve_cycle"].lower())
        chargen = (ROOT / "data" / "chargen.json").read_text(encoding="utf-8")
        self.assertNotRegex(chargen, r"\bcell\b")
