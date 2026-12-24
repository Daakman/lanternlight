"""Between-case downtime, safe houses, campaign hub, and parity fixtures."""
import json
import pathlib
import re
import unittest

from prototype.downtime import (
    CampaignHubState, DowntimeError, adjust_faction_standing,
    assign_downtime_action, create_hub, deserialize_hub, get_faction_tier, hub_from_save,
    install_upgrade, investigation_patch, lcg_next, load_downtime, resolve_downtime_cycle,
    serialize_hub, upgrade_safehouse, validate_downtime,
)
from prototype.party import CellParty, add_member, new_party
from prototype.save_load import serialize_save

ROOT = pathlib.Path(__file__).resolve().parents[2]
FIXTURE = json.loads((ROOT / "tests" / "downtime_parity_fixtures.json").read_text(encoding="utf-8"))
FORBIDDEN = re.compile(
    r"\b(warhammer|dark heresy|games workshop|bolter|lasgun|psyker|warp|chaos|"
    r"imperium|inquisitor|adeptus|servitor|ork|eldar|tyranid|astartes|"
    + "auto" + "gun|"
    + "data" + "slate|"
    + "tech" + "-use|"
    + "medi" + r"cae)\b",
    re.IGNORECASE,
)


def _party_from_fixture():
    party = new_party()
    for entry in FIXTURE["party_members"]:
        add_member(party, entry)
    return party


def _hub_from_setup(setup):
    party = _party_from_fixture()
    hub = create_hub(
        party,
        setup.get("investigation_state"),
        campaign_id=setup["campaign_id"],
        seed=setup["seed"],
        influence=setup["influence"],
    )
    if setup.get("upgrade_to"):
        upgrade_safehouse(hub, setup["upgrade_to"])
    for upgrade_id in setup.get("install") or []:
        install_upgrade(hub, upgrade_id)
    if setup.get("damaged_gear"):
        hub.damaged_gear = {key: list(value) for key, value in setup["damaged_gear"].items()}
    for assignment in setup.get("assignments") or []:
        assign_downtime_action(
            hub,
            assignment["member_id"],
            assignment["action_id"],
            faction_id=assignment.get("faction_id"),
            skill_id=assignment.get("skill_id"),
        )
    return party, hub


class TestDowntimeData(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = load_downtime()

    def test_catalog_counts_and_required_ids(self):
        self.assertEqual(len(self.data["safehouse_tiers"]), 4)
        self.assertEqual(len(self.data["upgrades"]), 6)
        self.assertEqual(len(self.data["actions"]), 8)
        self.assertEqual(len(self.data["factions"]), 5)
        self.assertEqual([tier["id"] for tier in self.data["safehouse_tiers"]], [
            "cellar_bolt_hole", "dockside_loft", "parish_crypt", "sanctified_manor",
        ])
        self.assertEqual({action["id"] for action in self.data["actions"]}, {
            "recuperate", "purge_taint", "steady_mind", "lay_low",
            "drill_and_study", "field_maintenance", "cultivate_contacts", "gather_rumors",
        })

    def test_original_ip_terms(self):
        blob = (ROOT / "data" / "downtime.json").read_text(encoding="utf-8")
        blob += (ROOT / "design" / "14-downtime-and-safehouse-spec.md").read_text(encoding="utf-8")
        match = FORBIDDEN.search(blob)
        self.assertIsNone(match, f"forbidden term {match.group(0) if match else ''}")

    def test_validation_rejects_missing_lcg_and_duplicate_faction(self):
        payload = json.loads((ROOT / "data" / "downtime.json").read_text(encoding="utf-8"))
        del payload["lcg"]
        with self.assertRaises(DowntimeError) as missing:
            validate_downtime(payload)
        self.assertEqual(missing.exception.code, "invalid_lcg")
        payload = json.loads((ROOT / "data" / "downtime.json").read_text(encoding="utf-8"))
        payload["factions"][1]["id"] = payload["factions"][0]["id"]
        with self.assertRaises(DowntimeError) as dup:
            validate_downtime(payload)
        self.assertEqual(dup.exception.code, "duplicate_faction")

    def test_lcg_and_faction_tier_fixtures(self):
        for case in FIXTURE["lcg_next"]:
            self.assertEqual(lcg_next(case["state"], self.data), case["expected"])
        for case in FIXTURE["faction_tiers"]:
            self.assertEqual(get_faction_tier(case["standing"], self.data)["id"], case["id"])


class TestCampaignHub(unittest.TestCase):
    def test_create_hub_from_party_fixture(self):
        spec = FIXTURE["create_hub"]
        hub = create_hub(
            _party_from_fixture(),
            spec["investigation_state"],
            campaign_id=spec["campaign_id"],
            seed=spec["seed"],
            influence=spec["influence"],
        )
        expected = spec["expected"]
        self.assertEqual(hub.safehouse_tier, expected["safehouse_tier"])
        self.assertEqual(hub.subtlety, expected["subtlety"])
        self.assertEqual(hub.heat, expected["heat"])
        self.assertEqual(hub.influence, expected["influence"])
        self.assertEqual([member["id"] for member in hub.list_members()], expected["member_ids"])

    def test_hub_member_accessors_list_lookup_and_write(self):
        hub = create_hub(_party_from_fixture())
        self.assertEqual([member["id"] for member in hub.list_members()],
                         [member.id for member in _party_from_fixture().members])
        self.assertEqual(hub.member_by_id("vess")["id"], "vess")
        self.assertIsNone(hub.member_by_id("missing"))
        rewritten = [dict(member) for member in hub.list_members()]
        rewritten[0]["name"] = "Accessor Lead"
        hub.write_members(rewritten)
        self.assertEqual(hub.member_by_id(rewritten[0]["id"])["name"], "Accessor Lead")
        self.assertEqual(len(hub.list_members()), len(rewritten))

    def test_upgrade_and_install_fixture(self):
        spec = FIXTURE["upgrade_and_install"]
        hub = create_hub(_party_from_fixture(), influence=spec["influence_start"])
        upgrade_safehouse(hub, spec["upgrade_to"])
        for upgrade_id in spec["install"]:
            install_upgrade(hub, upgrade_id)
        self.assertEqual(hub.influence, spec["expected_influence"])
        self.assertEqual(hub.safehouse_tier, spec["expected_tier"])
        self.assertEqual(hub.upgrades, spec["expected_upgrades"])
        with self.assertRaises(DowntimeError) as path:
            upgrade_safehouse(hub, "sanctified_manor")
        self.assertEqual(path.exception.code, "invalid_upgrade_path")
        with self.assertRaises(DowntimeError) as dup:
            install_upgrade(hub, "apothecary_bench")
        self.assertEqual(dup.exception.code, "duplicate_upgrade")

    def test_standing_adjust_fixtures(self):
        hub = create_hub(_party_from_fixture())
        for case in FIXTURE["standing_adjust"]:
            hub.faction_standing[case["faction_id"]] = case["start"]
            result = adjust_faction_standing(hub, case["faction_id"], case["delta"])
            self.assertEqual(result["standing"], case["standing"])
            self.assertEqual(result["tier"], case["tier"])

    def test_assign_requires_faction_for_contacts(self):
        hub = create_hub(_party_from_fixture())
        with self.assertRaises(DowntimeError) as missing:
            assign_downtime_action(hub, "vess", "cultivate_contacts")
        self.assertEqual(missing.exception.code, "invalid_faction")
        assigned = assign_downtime_action(hub, "vess", "cultivate_contacts", faction_id="ash_brokers")
        self.assertEqual(assigned["assignment"]["faction_id"], "ash_brokers")

    def test_cycle_fixtures(self):
        for case in FIXTURE["cycles"]:
            _party, hub = _hub_from_setup(case["setup"])
            result = resolve_downtime_cycle(hub)
            expected = case["expected"]
            label = case["id"]
            self.assertEqual(result["cycle"], expected["cycle"], label)
            self.assertEqual(result["upkeep_paid"], expected["upkeep_paid"], label)
            if "upkeep_unpaid" in expected:
                self.assertEqual(result["upkeep_unpaid"], expected["upkeep_unpaid"], label)
            self.assertEqual(result["heat"], expected["heat"], label)
            if "subtlety" in expected:
                self.assertEqual(result["subtlety"], expected["subtlety"], label)
            self.assertEqual(result["influence"], expected["influence"], label)
            members = {entry["member_id"]: entry for entry in result["members"]}
            if "vess_roll" in expected:
                self.assertEqual(members["vess"]["test"]["roll"], expected["vess_roll"], label)
                self.assertEqual(members["vess"]["test"]["target"], expected["vess_target"], label)
            if "vess_success" in expected:
                self.assertEqual(members["vess"]["success"], expected["vess_success"], label)
            if "vess_wounds" in expected:
                self.assertEqual(members["vess"]["wounds"], expected["vess_wounds"], label)
                self.assertEqual(members["vess"]["fatigue"], expected["vess_fatigue"], label)
                self.assertEqual(members["vess"]["healed"], expected["vess_healed"], label)
            if "anael_roll" in expected:
                self.assertEqual(members["anael"]["test"]["roll"], expected["anael_roll"], label)
            if "anael_target" in expected:
                self.assertEqual(members["anael"]["test"]["target"], expected["anael_target"], label)
            if "anael_success" in expected:
                self.assertEqual(members["anael"]["success"], expected["anael_success"], label)
            if "rumor_id" in expected:
                self.assertEqual(result["leads"][0]["rumor_id"], expected["rumor_id"], label)
                self.assertEqual(result["leads"][0]["id"], expected["lead_id"], label)
                self.assertEqual(hub.faction_standing["cinder_parishes"], expected["cinder_standing"], label)
            if "vess_corruption" in expected:
                self.assertEqual(members["vess"]["corruption"], expected["vess_corruption"], label)
                self.assertEqual(members["vess"]["reduced"], expected["vess_reduced"], label)
            if "dock_standing" in expected:
                self.assertEqual(hub.faction_standing["dock_guilds"], expected["dock_standing"], label)
                self.assertEqual(members["anael"]["tier"], expected["anael_tier"], label)
            if "anael_insanity" in expected:
                self.assertEqual(members["anael"]["insanity"], expected["anael_insanity"], label)
            if "vess_xp" in expected:
                self.assertEqual(members["vess"]["xp"], expected["vess_xp"], label)
                self.assertEqual(members["vess"]["xp_gained"], expected["vess_xp_gained"], label)
                self.assertEqual(members["vess"]["prepared_bonus"]["skill_id"], expected["prepared_skill"], label)
                self.assertEqual(members["vess"]["prepared_bonus"]["bonus"], expected["prepared_bonus"], label)
            if "repaired" in expected:
                self.assertEqual(members["anael"]["repaired"], expected["repaired"], label)
                self.assertEqual(members["anael"]["restocked"], expected["restocked"], label)
            self.assertEqual(hub.assignments, {})

    def test_missing_assignment_rejected(self):
        hub = create_hub(_party_from_fixture(), influence=40)
        assign_downtime_action(hub, "vess", "recuperate")
        with self.assertRaises(DowntimeError) as missing:
            resolve_downtime_cycle(hub)
        self.assertEqual(missing.exception.code, "missing_assignment")

    def test_json_round_trip_and_party_save_adapters(self):
        spec = FIXTURE["save_adapter"]
        party = _party_from_fixture()
        hub = create_hub(party, spec["investigation_state"], campaign_id=spec["campaign_id"], seed=spec["seed"], influence=40)
        upgrade_safehouse(hub, "dockside_loft")
        restored = deserialize_hub(json.dumps(serialize_hub(hub)))
        self.assertEqual(serialize_hub(restored), serialize_hub(hub))
        self.assertIsInstance(restored, CampaignHubState)

        save = serialize_save(
            spec["campaign_id"], spec["slot_name"], spec["saved_at_utc"],
            party=party, investigation_state=spec["investigation_state"],
        )
        from_save = hub_from_save(save, seed=spec["seed"])
        self.assertEqual([member["id"] for member in from_save.list_members()], spec["expected_member_ids"])
        self.assertEqual(from_save.subtlety, spec["expected_subtlety"])
        self.assertEqual(from_save.heat, spec["expected_heat"])
        self.assertEqual(investigation_patch(from_save)["subtlety"], spec["expected_subtlety"])

        assign_downtime_action(hub, "vess", "recuperate")
        assign_downtime_action(hub, "anael", "lay_low")
        resolve_downtime_cycle(hub)
        self.assertEqual(party.member_by_id("vess").snapshot.wounds, hub.member_by_id("vess")["snapshot"]["wounds"])
        self.assertIs(hub.party, party)
        self.assertIsInstance(party, CellParty)
