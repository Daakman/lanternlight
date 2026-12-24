"""Shell content tables load from data/shell_content.json and fail loudly."""
import json
import pathlib
import shutil
import tempfile
import unittest

from prototype.data_loader import load_all, validate_data

DATA = pathlib.Path(__file__).resolve().parents[2] / "data"


class TestShellContent(unittest.TestCase):
    def test_shipped_shell_content_loads_and_cross_references(self):
        data = load_all(DATA)
        content = data["shell_content"]
        self.assertEqual(content["maps"]["case_maps"]["ash_ledger"], "pier_nine_warehouse")
        self.assertEqual(content["maps"]["case_maps"]["cinder_choir"], "st_vael_cloister")
        self.assertEqual(content["maps"]["conflict_maps"]["unlight_shrine"], "shrine_under_pier")
        self.assertIn("Magister Ivelle", content["dialogue"]["greetings"])
        self.assertEqual(content["skirmishes"]["title"]["enemy_ids"], ["gutter_knife_pack", "ash_broker_runner"])
        roster_ids = [entry["id"] for entry in content["companions"]["roster"]]
        self.assertEqual(roster_ids, ["companion_bren", "companion_sera", "companion_holt"])
        self.assertIs(validate_data(data, DATA), data)

    def test_unknown_map_id_is_rejected(self):
        self._assert_mutation_fails(lambda payload: payload["maps"]["case_maps"].__setitem__("ash_ledger", "not_a_map"), "unknown id")

    def test_unknown_enemy_id_is_rejected(self):
        self._assert_mutation_fails(lambda payload: payload["skirmishes"]["title"].__setitem__("enemy_ids", ["not_a_foe"]), "unknown id")

    def test_unknown_item_id_is_rejected(self):
        def mutate(payload):
            payload["companions"]["roster"][0]["item_ids"] = ["not_an_item"]
        self._assert_mutation_fails(mutate, "unknown id")

    def test_missing_skirmish_is_rejected(self):
        self._assert_mutation_fails(lambda payload: payload["skirmishes"].pop("title"), "missing skirmish")

    def _assert_mutation_fails(self, mutate, expected):
        with tempfile.TemporaryDirectory() as tmp:
            dest = pathlib.Path(tmp) / "data"
            shutil.copytree(DATA, dest)
            path = dest / "shell_content.json"
            payload = json.loads(path.read_text(encoding="utf-8"))
            mutate(payload)
            path.write_text(json.dumps(payload), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, expected):
                load_all(dest)


if __name__ == "__main__":
    unittest.main()
