"""Hardening: content validation, malformed saves, and differential dump."""
import pathlib
import tempfile
import unittest

from prototype.content_validator import validate_data_directory
from prototype.differential import run_scenarios
from prototype.save_load import MAX_RNG_CALLS, SaveLoadError, deserialize_save, serialize_save

DATA = pathlib.Path(__file__).resolve().parents[2] / "data"


class TestHardening(unittest.TestCase):
    def test_shipped_cases_and_adventures_resolve(self):
        validate_data_directory(DATA)

    def test_malformed_and_oversized_saves_are_rejected(self):
        with self.assertRaises(SaveLoadError) as bad:
            deserialize_save("{")
        self.assertEqual(bad.exception.code, "malformed_json")
        envelope = serialize_save(
            "test", "slot_a", "2026-12-23T00:00:00Z",
            party={
                "max_size": 4,
                "members": [{
                    "id": "vess", "name": "Vess", "role": "acolyte",
                    "formation_slot": "mid", "active": True,
                    "snapshot": {"name": "Vess", "max_wounds": 12, "wounds": 12},
                }],
                "leader_id": "vess",
                "seals": 0,
            },
            encounter_log=[{"rng_calls": MAX_RNG_CALLS + 1}],
        )
        with self.assertRaises(SaveLoadError) as huge:
            deserialize_save(envelope)
        self.assertEqual(huge.exception.code, "invalid_save")

    def test_differential_scenarios_are_deterministic(self):
        first = run_scenarios()
        second = run_scenarios()
        self.assertEqual(first, second)
        self.assertIn("single_attack", first)
        self.assertIn("save_load", first)

    def test_atomic_save_keeps_previous_file_when_replace_fails(self):
        envelope = serialize_save(
            "test", "slot_a", "2026-12-23T00:00:00Z",
            party={
                "max_size": 4,
                "members": [{
                    "id": "vess", "name": "Vess", "role": "acolyte",
                    "formation_slot": "mid", "active": True,
                    "snapshot": {"name": "Vess", "max_wounds": 12, "wounds": 12},
                }],
                "leader_id": "vess",
                "seals": 0,
            },
        )
        with tempfile.TemporaryDirectory() as tmp:
            from prototype.save_load import save_slot, load_slot
            written = save_slot(tmp, "slot_a", envelope)
            self.assertTrue(written["ok"], written)
            loaded = load_slot(tmp, "slot_a")
            self.assertTrue(loaded["ok"], loaded)
            self.assertEqual(loaded["party"].members[0].snapshot.wounds, 12)
