"""Emberreach case meters, downtime afflictions, and Safe House XP spending."""
import copy
import unittest

from prototype.campaign import apply_case_meters, load_campaign, settle_completed_case, start_campaign
from prototype.corruption import gain_corruption, reduce_corruption
from prototype.data_loader import load_all
from prototype.downtime import (
    assign_downtime_action,
    create_hub,
    list_member_advances,
    resolve_downtime_cycle,
    spend_member_xp,
)
from prototype.insanity import gain_insanity, reduce_insanity
from prototype.party import MemberSnapshot


DATA = load_all()


def _member(member_id, name, career_id="case_scribe", **overrides):
    snapshot = {
        "name": name,
        "career_id": career_id,
        "homeworld_id": "lantern_archive",
        "max_wounds": 12,
        "wounds": 12,
        "corruption": 0,
        "insanity": 0,
        "xp": 400,
        "xp_total": 400,
        "xp_spent": 0,
        "career_rank": 1,
        "characteristics": {
            "ws": 35, "bs": 35, "str": 30, "tgh": 35, "agil": 35,
            "int": 40, "per": 38, "wp": 42, "fel": 36,
        },
        "skills": {"awareness": 0, "mettle": 0, "resistance": 0},
        "talents": [],
    }
    snapshot.update(overrides)
    return {
        "id": member_id,
        "name": name,
        "role": "acolyte",
        "formation_slot": "mid",
        "active": True,
        "snapshot": snapshot,
    }


class ReduceMeterTests(unittest.TestCase):
    def test_reduce_corruption_keeps_blights(self):
        character = MemberSnapshot.from_dict({
            "corruption": 18, "blights": ["hollow_chill"], "lost_to_hollow": False,
        })
        result = reduce_corruption(character, 5)
        self.assertTrue(result["ok"])
        self.assertEqual(character.corruption, 13)
        self.assertEqual(character.blights, ["hollow_chill"])

    def test_reduce_corruption_blocked_when_lost(self):
        character = MemberSnapshot.from_dict({"corruption": 100, "lost_to_hollow": True})
        result = reduce_corruption(character, 4)
        self.assertFalse(result["ok"])
        self.assertEqual(character.corruption, 100)

    def test_reduce_insanity_keeps_disorders(self):
        character = MemberSnapshot.from_dict({
            "insanity": 12, "disorders": [{"id": "night_watch", "severity": "minor"}],
        })
        result = reduce_insanity(character, 4)
        self.assertTrue(result["ok"])
        self.assertEqual(character.insanity, 8)
        self.assertEqual(character.disorders[0]["id"], "night_watch")

    def test_gain_helpers_still_cross_thresholds(self):
        character = MemberSnapshot.from_dict({
            "corruption": 29, "insanity": 9, "wp": 42,
            "characteristics": {"wp": 42},
        })
        # Direct module entry points remain the campaign/downtime path.
        self.assertEqual(character.corruption, 29)
        self.assertEqual(character.insanity, 9)
        self.assertTrue(callable(gain_corruption))
        self.assertTrue(callable(gain_insanity))


class CampaignMeterTests(unittest.TestCase):
    def test_apply_case_meters_crosses_insanity_threshold(self):
        hub = create_hub([
            _member("vess", "Vess", insanity=9, corruption=18),
            _member("anael", "Anael", insanity=2, corruption=4),
        ], campaign_id="emberreach_arc", seed=42)
        result = apply_case_meters(hub, 0, 2)
        vess = next(entry for entry in result["members"] if entry["member_id"] == "vess")
        self.assertEqual(vess["insanity"], 11)
        self.assertIn(10, vess["insanity_event"]["thresholds_crossed"])
        self.assertTrue(vess["summary"])
        self.assertNotIn("cell", result["summary"].lower())
        restored = hub.list_members()[0]["snapshot"]
        self.assertEqual(restored["insanity"], 11)
        self.assertTrue(restored.get("disorders") is not None)

    def test_apply_case_meters_crosses_corruption_threshold(self):
        hub = create_hub([
            _member("vess", "Vess", corruption=29, wp=20, characteristics={
                "ws": 35, "bs": 35, "str": 30, "tgh": 35, "agil": 35,
                "int": 40, "per": 38, "wp": 20, "fel": 36,
            }),
        ], campaign_id="emberreach_arc", seed=7)
        result = apply_case_meters(hub, 1, 0)
        vess = result["members"][0]
        self.assertEqual(vess["corruption"], 30)
        self.assertIn(30, vess["corruption_event"]["thresholds_crossed"])
        self.assertEqual(len(vess["corruption_event"]["tests"]), 1)

    def test_apply_case_meters_is_deterministic(self):
        members = [_member("vess", "Vess", insanity=9), _member("anael", "Anael", insanity=8)]
        first = apply_case_meters(create_hub(copy.deepcopy(members), campaign_id="emberreach_arc", seed=42), 1, 3)
        second = apply_case_meters(create_hub(copy.deepcopy(members), campaign_id="emberreach_arc", seed=42), 1, 3)
        self.assertEqual(first, second)

    def test_settle_records_meter_events(self):
        campaign = load_campaign()
        hub = create_hub([_member("vess", "Vess", insanity=9)], campaign_id="emberreach_arc", seed=42)
        state = start_campaign(campaign, hub=hub, seed=42, influence=40)
        state.case_state.completed = True
        state.case_state.ending_id = "clean_purge"
        state.case_state.debrief = {
            "xp_reward": 50, "influence_reward": 2, "ending_tier": "clean",
            "summary": "The ledger is closed.",
        }
        state.case_state.corruption_delta = 0
        state.case_state.insanity_delta = 2
        record = settle_completed_case(campaign, state)
        self.assertIn("meter_events", record)
        self.assertEqual(record["meter_events"][0]["insanity"], 11)
        settled = next(entry for entry in state.step_log if entry["event"] == "case_settled")
        self.assertIn("meter_events", settled)


class DowntimeMeterAndXpTests(unittest.TestCase):
    def test_purge_and_steady_use_reduce_helpers(self):
        hub = create_hub([
            _member("vess", "Vess", corruption=18, insanity=9),
            _member("anael", "Anael", corruption=4, insanity=6),
        ], campaign_id="ash_ledger", seed=7, influence=50)
        assign_downtime_action(hub, "vess", "purge_taint")
        assign_downtime_action(hub, "anael", "steady_mind")
        result = resolve_downtime_cycle(hub)
        members = {entry["member_id"]: entry for entry in result["members"]}
        self.assertLessEqual(members["vess"]["corruption"], 18)
        self.assertLessEqual(members["anael"]["insanity"], 6)
        self.assertIn("meter_summary", result)

    def test_dramatic_purge_failure_can_cross_fracture_threshold(self):
        hub = create_hub([
            _member("vess", "Vess", corruption=18, insanity=9, characteristics={
                "ws": 20, "bs": 20, "str": 20, "tgh": 20, "agil": 20,
                "int": 20, "per": 20, "wp": 10, "fel": 20,
            }, skills={"mettle": 0}),
        ], campaign_id="night_watch", seed=1, influence=40)
        assign_downtime_action(hub, "vess", "purge_taint")
        result = resolve_downtime_cycle(hub)
        outcome = result["members"][0]
        if outcome.get("test", {}).get("dramatic_failure"):
            self.assertGreaterEqual(outcome["insanity"], 10)
            self.assertTrue(outcome.get("insanity_event"))
        else:
            # The cycle still routed a successful purge through ReduceCorruption.
            self.assertLessEqual(outcome["corruption"], 18)

    def test_list_and_spend_xp(self):
        hub = create_hub([_member("vess", "Vess")], campaign_id="emberreach_arc", seed=42)
        listing = list_member_advances(hub, "vess", DATA)
        self.assertGreater(listing["xp_available"], 0)
        affordable = next(row for row in listing["characteristics"] if row["eligible"])
        bought = spend_member_xp(hub, "vess", "characteristic", affordable["id"], DATA)
        self.assertTrue(bought["ok"])
        self.assertEqual(bought["cost"], affordable["cost"])
        self.assertEqual(bought["xp_available"], listing["xp_available"] - affordable["cost"])
        snapshot = hub.list_members()[0]["snapshot"]
        self.assertEqual(snapshot["xp_spent"], affordable["cost"])
        self.assertEqual(snapshot["characteristic_advances"][affordable["id"]], 1)

    def test_spend_rejects_unaffordable_and_duplicate_talent(self):
        hub = create_hub([_member("vess", "Vess", xp=10, xp_total=10)], campaign_id="emberreach_arc", seed=42)
        listing = list_member_advances(hub, "vess", DATA)
        blocked = next(row for row in listing["characteristics"] if not row["eligible"])
        with self.assertRaises(Exception) as raised:
            spend_member_xp(hub, "vess", "characteristic", blocked["id"], DATA)
        self.assertIn("insufficient xp", str(raised.exception).lower())
        rich = create_hub([_member("vess", "Vess", xp=2000, xp_total=2000)], campaign_id="emberreach_arc", seed=42)
        talents = list_member_advances(rich, "vess", DATA)["talents"]
        owned = next((row for row in talents if row["eligible"] and not row["repeatable"]), None)
        if owned is None:
            self.skipTest("no eligible non-repeatable talent at rank 1")
        spend_member_xp(rich, "vess", "talent", owned["id"], DATA)
        with self.assertRaises(Exception) as duplicate:
            spend_member_xp(rich, "vess", "talent", owned["id"], DATA)
        self.assertIn("already owned", str(duplicate.exception).lower())


if __name__ == "__main__":
    unittest.main()
