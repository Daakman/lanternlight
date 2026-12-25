"""Cell party management, rest, and versioned save/load parity fixtures."""
import json
import pathlib
import tempfile
import unittest

from prototype.party import (
    CellParty, MemberSnapshot, PartyError, add_member, add_seals, apply_rest, new_party,
    remove_member, resolve_assisted_test, resolve_group_test, set_formation, set_leader,
    spend_seals, swap_order, transfer_stash_item,
)
from prototype.save_load import (
    CURRENT_SCHEMA_VERSION, SaveLoadError, canonical_json, default_investigation_state,
    delete_slot, deserialize_save, list_slots, load_slot, migrate_save_data, payload_checksum,
    save_slot, serialize_save, validate_slot_name,
)

FIXTURE = json.loads((pathlib.Path(__file__).resolve().parents[2]
                      / "tests" / "party_save_parity_fixtures.json").read_text(encoding="utf-8"))


def _member(member_id, name, slot="mid", **snap):
    snapshot = {"name": name, "max_wounds": 12, "wounds": 12, "fatigue": 0, "fate_max": 2, "fate_current": 2}
    snapshot.update(snap)
    return {
        "id": member_id, "name": name, "role": "acolyte", "formation_slot": slot,
        "active": True, "snapshot": snapshot,
    }


class TestPartyRoster(unittest.TestCase):
    def test_add_remove_leader_and_capacity(self):
        party = new_party(max_size=2, seals=1)
        add_member(party, _member("vess", "Vess", "front"))
        add_member(party, _member("anael", "Anael", "rear"))
        self.assertEqual(party.leader_id, "vess")
        with self.assertRaises(PartyError) as full:
            add_member(party, _member("cassian", "Cassian"))
        self.assertEqual(full.exception.code, "party_full")
        with self.assertRaises(PartyError):
            add_member(party, _member("vess", "Other"))
        set_leader(party, "anael")
        self.assertEqual(party.leader_id, "anael")
        removed = remove_member(party, "anael")
        self.assertTrue(removed["leader_reassigned"])
        self.assertEqual(party.leader_id, "vess")
        remove_member(party, "vess")
        self.assertIsNone(party.leader_id)

    def test_formation_swap_seals_and_stash(self):
        party = new_party(seals=2)
        add_member(party, _member("vess", "Vess", "front", inventory=["field_kit"]))
        add_member(party, _member("anael", "Anael", "rear"))
        set_formation(party, "anael", "mid")
        self.assertEqual(party.member_by_id("anael").formation_slot, "mid")
        with self.assertRaises(PartyError):
            set_formation(party, "anael", "flank")
        swap_order(party, 0, 1)
        self.assertEqual([m.id for m in party.members], ["anael", "vess"])
        add_seals(party, 3)
        self.assertEqual(party.seals, 5)
        spend_seals(party, 2)
        self.assertEqual(party.seals, 3)
        with self.assertRaises(PartyError) as neg:
            add_seals(party, -1)
        self.assertEqual(neg.exception.code, "invalid_seals")
        with self.assertRaises(PartyError) as poor:
            spend_seals(party, 9)
        self.assertEqual(poor.exception.code, "insufficient_seals")
        party.shared_stash.append("lantern_oil")
        transfer_stash_item(party, "lantern_oil", "stash", "anael")
        self.assertIn("lantern_oil", party.member_by_id("anael").snapshot.inventory)
        transfer_stash_item(party, "field_kit", "vess", "stash")
        self.assertIn("field_kit", party.shared_stash)

    def test_snapshot_round_trips_serialized_fields(self):
        snap = MemberSnapshot(name="Hero", fatigue=2, fate_current=1, fate_max=2, wounds=12, max_wounds=12)
        self.assertEqual(snap.name, "Hero")
        self.assertEqual(snap.fatigue, 2)
        self.assertEqual(snap.fate_current, 1)
        snap.wounds = max(1, snap.wounds - 1)
        self.assertEqual(snap.wounds, 11)

    def test_max_size_bounds(self):
        with self.assertRaises(PartyError):
            new_party(max_size=0)
        with self.assertRaises(PartyError):
            new_party(max_size=7)
        self.assertEqual(new_party(max_size=6).max_size, 6)


class TestAssistGroupRestFixtures(unittest.TestCase):
    def test_assisted_test_fixtures(self):
        for case in FIXTURE["assisted_tests"]:
            result = resolve_assisted_test(
                case["lead_target"], case["roll"], case["qualified_assistants"], case.get("modifier", 0))
            expected = case["expected"]
            self.assertEqual(result["target"], expected["target"], case["id"])
            self.assertEqual(result["success"], expected["success"], case["id"])
            if "assist_bonus" in expected:
                self.assertEqual(result["assist_bonus"], expected["assist_bonus"], case["id"])
            if "assistants_counted" in expected:
                self.assertEqual(result["assistants_counted"], expected["assistants_counted"], case["id"])
            if "critical_success" in expected:
                self.assertEqual(result["critical_success"], expected["critical_success"], case["id"])
            if "critical_failure" in expected:
                self.assertEqual(result["critical_failure"], expected["critical_failure"], case["id"])
            if "degrees_of_success" in expected:
                self.assertEqual(result["degrees_of_success"], expected["degrees_of_success"], case["id"])
            if "degrees_of_failure" in expected:
                self.assertEqual(result["degrees_of_failure"], expected["degrees_of_failure"], case["id"])

    def test_group_test_fixtures(self):
        for case in FIXTURE["group_tests"]:
            result = resolve_group_test(case["member_targets"], case["rolls"], case.get("modifier", 0))
            expected = case["expected"]
            self.assertEqual(result["success"], expected["success"], case["id"])
            self.assertEqual(result["pass_count"], expected["pass_count"], case["id"])
            self.assertEqual(result["required_count"], expected["required_count"], case["id"])
            if "member_count" in expected:
                self.assertEqual(result["member_count"], expected["member_count"], case["id"])
            if "net_degrees" in expected:
                self.assertEqual(result["net_degrees"], expected["net_degrees"], case["id"])
            self.assertEqual(len(result["members"]), len(case["rolls"]))

    def test_rest_fixtures(self):
        for case in FIXTURE["rest"]:
            party = CellParty.from_dict(FIXTURE["rest_party"])
            apply_rest(party, case["kind"], tending_success=case["tending_success"])
            for member_id, expected in case["expected"].items():
                snap = party.member_by_id(member_id).snapshot
                if "fatigue" in expected:
                    self.assertEqual(snap.fatigue, expected["fatigue"], f"{case['id']} {member_id} fatigue")
                if "wounds" in expected:
                    self.assertEqual(snap.wounds, expected["wounds"], f"{case['id']} {member_id} wounds")
                if "fate_current" in expected:
                    self.assertEqual(snap.fate_current, expected["fate_current"], f"{case['id']} {member_id} fate")
                if "fate_max" in expected:
                    self.assertEqual(snap.fate_max, expected["fate_max"], f"{case['id']} {member_id} fate_max")

    def test_invalid_rest_and_group(self):
        party = CellParty.from_dict(FIXTURE["rest_party"])
        with self.assertRaises(PartyError):
            apply_rest(party, "camp")
        with self.assertRaises(PartyError):
            resolve_group_test([40], [10, 20])
        with self.assertRaises(PartyError):
            resolve_group_test([], [])


class TestSaveLoad(unittest.TestCase):
    def test_schema_version(self):
        self.assertEqual(CURRENT_SCHEMA_VERSION, 2)

    def test_canonical_samples_and_checksum_fixture(self):
        for sample in FIXTURE["canonical_samples"]:
            self.assertEqual(canonical_json(sample["value"]), sample["canonical"], sample["id"])
        save = FIXTURE["save"]
        self.assertEqual(canonical_json(save["payload"]), save["canonical_payload"])
        self.assertEqual(payload_checksum(save["payload"]), save["checksum"])
        envelope = serialize_save(
            save["campaign_id"], save["slot_name"], save["saved_at_utc"], payload=save["payload"])
        self.assertEqual(envelope["checksum"], save["checksum"])
        loaded = deserialize_save(envelope)
        self.assertEqual(loaded["checksum"], save["checksum"])
        self.assertEqual(loaded["party"].leader_id, "vess")
        self.assertEqual(loaded["payload"]["investigation_state"]["subtlety"], 42)
        self.assertEqual(loaded["payload"]["investigation_state"]["influence"]["anael"], 30)

    def test_round_trip_text(self):
        save = FIXTURE["save"]
        envelope = serialize_save(
            save["campaign_id"], save["slot_name"], save["saved_at_utc"], payload=save["payload"])
        text = canonical_json(envelope)
        loaded = deserialize_save(text)
        again = serialize_save(
            loaded["campaign_id"], loaded["slot_name"], loaded["saved_at_utc"], payload=loaded["payload"])
        self.assertEqual(again["checksum"], envelope["checksum"])

    def test_validation_errors(self):
        with self.assertRaises(SaveLoadError) as bad:
            deserialize_save("{not json")
        self.assertEqual(bad.exception.code, "malformed_json")
        with self.assertRaises(SaveLoadError) as missing:
            deserialize_save({"schema_version": 1, "campaign_id": "x"})
        self.assertEqual(missing.exception.code, "missing_field")
        with self.assertRaises(SaveLoadError) as future:
            migrate_save_data({"schema_version": 3, "payload": {}})
        self.assertEqual(future.exception.code, "unsupported_schema")
        save = dict(FIXTURE["save"])
        envelope = serialize_save(save["campaign_id"], save["slot_name"], save["saved_at_utc"], payload=save["payload"])
        envelope["checksum"] = "0" * 64
        with self.assertRaises(SaveLoadError) as tamper:
            deserialize_save(envelope)
        self.assertEqual(tamper.exception.code, "checksum_mismatch")

    def test_v1_checksum_cannot_be_bypassed_with_migrated_from(self):
        v1 = dict(FIXTURE["legacy_v1"])
        v1["checksum"] = "f" * 64
        v1["migrated_from"] = 1
        with self.assertRaises(SaveLoadError) as tamper:
            deserialize_save(v1)
        self.assertEqual(tamper.exception.code, "checksum_mismatch")
        with self.assertRaises(SaveLoadError) as migrated:
            migrate_save_data(v1)
        self.assertEqual(migrated.exception.code, "checksum_mismatch")

    def test_stored_v1_without_checksum_is_rejected(self):
        v1 = dict(FIXTURE["legacy_v1"])
        del v1["checksum"]
        for call in (deserialize_save, migrate_save_data):
            with self.assertRaises(SaveLoadError) as missing:
                call(v1)
            self.assertEqual(missing.exception.code, "missing_field")
        for blank in ("", None):
            with self.assertRaises(SaveLoadError) as empty:
                deserialize_save({**v1, "checksum": blank})
            self.assertEqual(empty.exception.code, "missing_field")
        with self.assertRaises(SaveLoadError) as forged:
            deserialize_save({**v1, "checksum": None, "migrated_from": 0})
        self.assertEqual(forged.exception.code, "missing_field")
        self.assertEqual(deserialize_save(FIXTURE["legacy_v1"])["schema_version"], 2)
        self.assertEqual(deserialize_save(FIXTURE["legacy_v0"])["schema_version"], 2)

    def test_migration_v0_fixture(self):
        migrated = migrate_save_data(FIXTURE["legacy_v0"])
        expected = FIXTURE["migrated_v2"]
        hop = FIXTURE["migrated_v1"]
        self.assertEqual(migrated["schema_version"], 2)
        self.assertEqual(migrated["checksum"], expected["checksum"])
        self.assertEqual(migrated["payload"]["party"]["seals"], hop["seals"])
        self.assertEqual([m["id"] for m in migrated["payload"]["party"]["members"]], hop["member_ids"])
        self.assertEqual(migrated["payload"]["party"]["leader_id"], hop["leader_id"])
        self.assertEqual(canonical_json(migrated["payload"]), expected["canonical_payload"])
        self.assertEqual(migrated["payload"]["campaign"], {})
        self.assertEqual(migrated["payload"]["shell"], {})
        loaded = deserialize_save(FIXTURE["legacy_v0"])
        self.assertEqual(loaded["checksum"], expected["checksum"])
        self.assertEqual(loaded["party"].seals, 7)
        self.assertEqual(loaded["schema_version"], 2)

    def test_migration_v1_lifts_campaign_and_shell(self):
        migrated = migrate_save_data(FIXTURE["legacy_v1"])
        expected = FIXTURE["migrated_v2_from_v1"]
        self.assertEqual(migrated["schema_version"], 2)
        self.assertEqual(migrated["checksum"], expected["checksum"])
        self.assertEqual(canonical_json(migrated["payload"]), expected["canonical_payload"])
        self.assertEqual(migrated["payload"]["campaign"], expected["campaign"])
        self.assertEqual(migrated["payload"]["shell"], expected["shell"])
        self.assertEqual(migrated["payload"]["encounter_log"], expected["encounter_log"])
        self.assertFalse(any("campaign_id" in entry or "shell_screen" in entry
                             for entry in migrated["payload"]["encounter_log"] if isinstance(entry, dict)))
        loaded = deserialize_save(FIXTURE["legacy_v1"])
        self.assertEqual(loaded["schema_version"], 2)
        self.assertEqual(loaded["payload"]["campaign"]["campaign_id"], "emberreach")
        self.assertEqual(loaded["payload"]["shell"]["rng_calls"], 3)
        self.assertEqual(loaded["payload"]["encounter_log"], [{"id": "dock_fight", "rounds": 3}])

    def test_v2_round_trip_is_byte_identical(self):
        save = FIXTURE["save"]
        envelope = serialize_save(
            save["campaign_id"], save["slot_name"], save["saved_at_utc"], payload=save["payload"])
        text = canonical_json(envelope)
        loaded = deserialize_save(text)
        again = serialize_save(
            loaded["campaign_id"], loaded["slot_name"], loaded["saved_at_utc"], payload=loaded["payload"])
        self.assertEqual(canonical_json(again), text)
        self.assertEqual(loaded["payload"]["campaign"], save["payload"]["campaign"])
        self.assertEqual(loaded["payload"]["shell"], save["payload"]["shell"])

    def test_slot_name_validation(self):
        for name in FIXTURE["valid_slots"]:
            self.assertEqual(validate_slot_name(name), name)
        for name in FIXTURE["invalid_slots"]:
            with self.assertRaises(SaveLoadError) as bad:
                validate_slot_name(name)
            self.assertEqual(bad.exception.code, "invalid_slot")

    def test_disk_slot_round_trip(self):
        save = FIXTURE["save"]
        envelope = serialize_save(
            save["campaign_id"], save["slot_name"], save["saved_at_utc"], payload=save["payload"])
        with tempfile.TemporaryDirectory() as tmp:
            written = save_slot(tmp, "slot_a", envelope)
            self.assertTrue(written["ok"], written)
            listed = list_slots(tmp)
            self.assertEqual(listed["slots"], ["slot_a"])
            loaded = load_slot(tmp, "slot_a")
            self.assertTrue(loaded["ok"], loaded)
            self.assertEqual(loaded["checksum"], save["checksum"])
            blocked = save_slot(tmp, "../escape", envelope)
            self.assertFalse(blocked["ok"])
            self.assertEqual(blocked["code"], "invalid_slot")
            missing = load_slot(tmp, "nope")
            self.assertFalse(missing["ok"])
            deleted = delete_slot(tmp, "slot_a")
            self.assertTrue(deleted["ok"])
            self.assertEqual(list_slots(tmp)["slots"], [])

    def test_rejects_negative_crowns_and_huge_party(self):
        envelope = serialize_save("test", "slot_a", "2026-12-23T00:00:00Z", party={
            "max_size": 4,
            "members": [_member("vess", "Vess", crowns=-3)],
            "leader_id": "vess",
            "seals": 0,
        })
        with self.assertRaises(SaveLoadError) as ctx:
            deserialize_save(envelope)
        self.assertEqual(ctx.exception.code, "invalid_party")
        huge = serialize_save("test", "slot_a", "2026-12-23T00:00:00Z", party={
            "max_size": 4,
            "members": [_member(f"m{i}", f"M{i}") for i in range(12)],
            "leader_id": "m0",
            "seals": 0,
        })
        with self.assertRaises(SaveLoadError) as ctx:
            deserialize_save(huge)
        self.assertEqual(ctx.exception.code, "invalid_party")

    def test_string_save_slot_uses_requested_slot_name(self):
        envelope = serialize_save("test", "slot_a", "2026-12-23T00:00:00Z", party={
            "max_size": 4,
            "members": [_member("vess", "Vess")],
            "leader_id": "vess",
            "seals": 0,
        })
        text = canonical_json(envelope)
        with tempfile.TemporaryDirectory() as tmp:
            written = save_slot(tmp, "slot_b", text)
            self.assertTrue(written["ok"], written)
            loaded = load_slot(tmp, "slot_b")
            self.assertTrue(loaded["ok"], loaded)
            self.assertEqual(loaded["slot_name"], "slot_b")

    def test_default_investigation_state_has_subtlety_and_influence(self):
        state = default_investigation_state()
        self.assertEqual(state["subtlety"], 50)
        self.assertEqual(state["influence"], {})
        self.assertIn("clues", state)
        self.assertIn("leads", state)
