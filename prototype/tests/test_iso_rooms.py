"""Structural loader checks for data/iso_rooms.json."""
import json
import pathlib
import shutil
import tempfile
import unittest

from prototype.data_loader import load_all, validate_data

DATA = pathlib.Path(__file__).resolve().parents[2] / "data"


class TestIsoRooms(unittest.TestCase):
    def test_shipped_iso_rooms_load_and_bind_emberreach_scenes(self):
        data = load_all(DATA)
        rooms = data["iso_rooms"]
        self.assertEqual(rooms["safehouse_id"], "emberreach_safehouse")
        room_ids = {room["id"] for room in rooms["rooms"]}
        self.assertIn("emberreach_safehouse", room_ids)
        self.assertIn("pier_nine", room_ids)
        bound = {(row["case_id"], row["scene_id"]) for row in rooms["bindings"]}
        for case_id in ("ash_ledger", "cinder_choir", "lantern_vault"):
            payload = json.loads((DATA / "cases" / f"{case_id}.json").read_text(encoding="utf-8"))
            for scene_id, scene in payload["scenes"].items():
                if scene.get("ending"):
                    continue
                self.assertIn((case_id, scene_id), bound)
        self.assertIs(validate_data(data, DATA), data)

    def test_out_of_bounds_hotspot_is_rejected(self):
        self._assert_mutation_fails(
            lambda payload: payload["rooms"][0]["hotspots"][0].__setitem__("x", 99),
            "out of bounds",
        )

    def test_unknown_room_binding_is_rejected(self):
        self._assert_mutation_fails(
            lambda payload: payload["bindings"][0].__setitem__("room_id", "not_a_room"),
            "unknown room",
        )

    def test_duplicate_room_id_is_rejected(self):
        def mutate(payload):
            payload["rooms"].append(payload["rooms"][0])
        self._assert_mutation_fails(mutate, "duplicate room id")

    def _assert_mutation_fails(self, mutate, expected):
        with tempfile.TemporaryDirectory() as tmp:
            dest = pathlib.Path(tmp) / "data"
            shutil.copytree(DATA, dest)
            path = dest / "iso_rooms.json"
            payload = json.loads(path.read_text(encoding="utf-8"))
            mutate(payload)
            path.write_text(json.dumps(payload), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, expected):
                load_all(dest)


if __name__ == "__main__":
    unittest.main()
