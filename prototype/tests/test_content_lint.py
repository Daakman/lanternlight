"""Content lint: shipped balance numbers and catalog windows.

Loaders keep structural checks. These tests pin the current data/*.json
balance so a later data-only PR can change a number without editing engines.
"""
import copy
import json
import pathlib
import shutil
import tempfile
import unittest

from prototype.data_loader import load_all

DATA = pathlib.Path(__file__).resolve().parents[2] / "data"


class TestContentLint(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_all(DATA)

    def test_investigation_balance_defaults(self):
        payload = self.data["investigation"]
        self.assertEqual(payload["subtlety"]["min"], 0)
        self.assertEqual(payload["subtlety"]["max"], 100)
        self.assertEqual(payload["subtlety"]["default"], 50)
        self.assertEqual(
            [band["id"] for band in payload["subtlety"]["bands"]],
            ["compromised", "watched", "unnoticed", "ghost_cell", "invisible"],
        )
        self.assertEqual(
            {band["id"]: band["covert_modifier"] for band in payload["subtlety"]["bands"]},
            {"compromised": -20, "watched": -10, "unnoticed": 0, "ghost_cell": 10, "invisible": 20},
        )
        event_ids = {event["id"] for event in payload["subtlety"]["events"]}
        for required in (
            "loud_firefight", "flash_lanternate_seal", "quiet_bribe",
            "clean_extraction", "burn_cover", "false_identity_check_pass",
        ):
            self.assertIn(required, event_ids)
        self.assertEqual(
            payload["availability_modifiers"],
            {
                "ubiquitous": 30, "abundant": 20, "plentiful": 10, "common": 0, "average": -10,
                "scarce": -20, "rare": -30, "very_rare": -40, "near_unique": -60,
            },
        )
        trade = payload["requisition"]["seal_trade"]
        self.assertEqual(trade["subtlety_delta"], -10)
        self.assertEqual(trade["influence_bonus"], 10)
        self.assertEqual(payload["influence"]["default"], 25)

    def test_affliction_thresholds_and_table_windows(self):
        self.assertEqual(self.data["corruption"]["thresholds"], [30, 60, 90])
        self.assertEqual(self.data["corruption"]["lost_at"], 100)
        self.assertEqual(
            [stage["id"] for stage in self.data["corruption"]["stages"]],
            ["untouched", "tainted", "deeply_blighted", "hollow_touched", "lost_to_hollow"],
        )
        self.assertTrue(10 <= len(self.data["corruption"]["blights"]) <= 12)
        self.assertEqual(len(self.data["corruption"]["blights"]), 12)
        self.assertEqual(self.data["insanity"]["thresholds"], [10, 40, 60, 80])
        self.assertEqual(self.data["insanity"]["shattered_at"], 100)
        self.assertEqual(
            [stage["id"] for stage in self.data["insanity"]["stages"]],
            ["steady", "unsettled", "disturbed", "unhinged", "deranged", "shattered_mind"],
        )
        self.assertTrue(10 <= len(self.data["insanity"]["disorders"]) <= 12)
        self.assertEqual(len(self.data["insanity"]["disorders"]), 12)
        ratings = self.data["insanity"]["fear_ratings"]
        self.assertEqual([entry["rating"] for entry in ratings], [1, 2, 3, 4])
        self.assertEqual([entry["modifier"] for entry in ratings], [0, -10, -20, -30])

    def test_catalog_count_windows(self):
        talents = self.data["talents"]["talents"]
        armour = self.data["armour"]["armour"]
        gear = self.data["gear"]["gear"]
        powers = self.data["powers"]["powers"]
        self.assertTrue(18 <= len(talents) <= 24)
        self.assertEqual(len(talents), 24)
        self.assertTrue(10 <= len(armour) <= 12)
        self.assertEqual(len(armour), 12)
        self.assertTrue(12 <= len(gear) <= 15)
        self.assertEqual(len(gear), 14)
        self.assertTrue(15 <= len(powers) <= 20)
        self.assertEqual(len(powers), 18)
        self.assertEqual(
            {entry["id"] for entry in self.data["powers"]["disciplines"]},
            {"luminance", "resonance", "mending", "veilcraft", "read_the_room"},
        )
        self.assertTrue(10 <= len(self.data["perils"]["hollow_ripples"]) <= 12)
        self.assertEqual(len(self.data["perils"]["hollow_ripples"]), 12)
        self.assertTrue(10 <= len(self.data["perils"]["perils_of_the_fall"]) <= 12)
        self.assertEqual(len(self.data["perils"]["perils_of_the_fall"]), 12)

    def test_progression_and_fate_defaults(self):
        prog = self.data["progression"]
        self.assertEqual(len(prog["career_ranks"]), 8)
        self.assertEqual(prog["characteristic_advance"]["max_advances"], 4)
        self.assertEqual(prog["characteristic_advance"]["bonus_per_advance"], 5)
        self.assertEqual(prog["skill_training"]["max_tier"], 3)
        self.assertEqual(self.data["fate"]["starting_fate_max"], 2)
        self.assertEqual(
            {entry["id"] for entry in self.data["fate"]["uses"]},
            {
                "reroll_failed_test", "add_bonus_dos", "heal_d5_wounds",
                "shrug_stun_and_fatigue", "auto_win_initiative",
            },
        )
        self.assertEqual(self.data["fate"]["burn"]["id"], "burn_fate")
        self.assertEqual(
            {entry["id"] for entry in self.data["conditions"]["conditions"]},
            {"stunned", "bleeding", "blinded", "prone", "deafened", "burning", "fatigued", "unconscious"},
        )

    def test_perils_mode_balance(self):
        modes = self.data["perils"]["casting_modes"]
        self.assertIs(modes["fettered"]["triggers_ripples_on_doubles"], False)
        self.assertIs(modes["unfettered"]["triggers_ripples_on_doubles"], True)
        self.assertIs(modes["overdriven"]["always_triggers_ripples"], True)
        self.assertEqual(modes["overdriven"]["overdriven_perils_at"], 75)
        self.assertEqual(self.data["perils"]["doubles"], [11, 22, 33, 44, 55, 66, 77, 88, 99, 100])

    def test_loader_accepts_balance_changes_outside_old_pins(self):
        with tempfile.TemporaryDirectory() as tmp:
            dest = pathlib.Path(tmp) / "data"
            shutil.copytree(DATA, dest)
            investigation = json.loads((dest / "investigation.json").read_text(encoding="utf-8"))
            investigation["subtlety"]["default"] = 40
            investigation["influence"]["default"] = 30
            (dest / "investigation.json").write_text(json.dumps(investigation), encoding="utf-8")

            armour = json.loads((dest / "armour.json").read_text(encoding="utf-8"))
            extra_armour = copy.deepcopy(armour["armour"][-1])
            extra_armour["id"] = "lint_extra_mail"
            extra_armour["name"] = "Lint Extra Mail"
            armour["armour"].append(extra_armour)
            (dest / "armour.json").write_text(json.dumps(armour), encoding="utf-8")

            talents = json.loads((dest / "talents.json").read_text(encoding="utf-8"))
            extra_talent = copy.deepcopy(talents["talents"][-1])
            extra_talent["id"] = "lint_extra_talent"
            extra_talent["name"] = "Lint Extra Talent"
            extra_talent["prerequisites"] = {}
            talents["talents"].append(extra_talent)
            (dest / "talents.json").write_text(json.dumps(talents), encoding="utf-8")

            corruption = json.loads((dest / "corruption.json").read_text(encoding="utf-8"))
            corruption["thresholds"] = [25, 55, 85]
            (dest / "corruption.json").write_text(json.dumps(corruption), encoding="utf-8")

            loaded = load_all(dest)
            self.assertEqual(loaded["investigation"]["subtlety"]["default"], 40)
            self.assertEqual(len(loaded["armour"]["armour"]), 13)
            self.assertEqual(len(loaded["talents"]["talents"]), 25)
            self.assertEqual(loaded["corruption"]["thresholds"], [25, 55, 85])

    def test_loader_still_rejects_structural_defects(self):
        self._assert_mutation_fails("talents.json", lambda payload: payload["talents"][0].pop("description"), "description")
        self._assert_mutation_fails(
            "talents.json",
            lambda payload: payload["talents"].append(copy.deepcopy(payload["talents"][0])),
            "duplicate id",
        )
        self._assert_mutation_fails(
            "skills.json",
            lambda payload: payload["skills"][0].__setitem__("characteristic", "not_a_stat"),
            "unknown characteristic",
        )

    def _assert_mutation_fails(self, filename, mutate, expected):
        with tempfile.TemporaryDirectory() as tmp:
            dest = pathlib.Path(tmp) / "data"
            shutil.copytree(DATA, dest)
            path = dest / filename
            payload = json.loads(path.read_text(encoding="utf-8"))
            mutate(payload)
            path.write_text(json.dumps(payload), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, expected):
                load_all(dest)


if __name__ == "__main__":
    unittest.main()
