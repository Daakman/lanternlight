"""Between-case downtime, safe houses, and the campaign hub.

Python is the reference implementation. C# Downtime.cs must match these
APIs and the fixtures in tests/downtime_parity_fixtures.json.

This module loads data/downtime.json on its own so it does not depend on
data_loader.py. Hub member state lives on the attached CellParty and
can read a deserialized save without changing those modules.
"""
from __future__ import annotations

import json
import pathlib
from dataclasses import dataclass, field

from .corruption import reduce_corruption
from .data_loader import load_all
from .dice import characteristic_bonus, resolve_test
from .insanity import gain_insanity, reduce_insanity
from .party import CellParty, MemberSnapshot, PartyMember
from .progression import (
    award_xp,
    buy_characteristic_advance,
    buy_skill_advance,
    buy_talent,
    can_buy_characteristic_advance,
    can_buy_skill_advance,
    can_buy_talent,
    list_available_advances,
)
from .rng import fnv1a32 as _fnv1a32
from .rng import lcg_next as _lcg_next
from .rng import range_inclusive
from .save_load import default_investigation_state, deserialize_save

REQUIRED_TIER_IDS = (
    "cellar_bolt_hole",
    "dockside_loft",
    "parish_crypt",
    "sanctified_manor",
)
REQUIRED_UPGRADE_IDS = (
    "apothecary_bench",
    "warded_hearth",
    "cipher_desk",
    "armoury_locker",
    "watch_post",
    "whisper_relay",
)
REQUIRED_ACTION_IDS = (
    "recuperate",
    "purge_taint",
    "steady_mind",
    "lay_low",
    "drill_and_study",
    "field_maintenance",
    "cultivate_contacts",
    "gather_rumors",
)
REQUIRED_FACTION_IDS = (
    "lanternate_curia",
    "dock_guilds",
    "cinder_parishes",
    "ash_brokers",
    "hollow_watchers",
)
REQUIRED_REPUTATION_TIERS = (
    "hunted",
    "hostile",
    "cold",
    "wary",
    "open",
    "tolerated",
    "trusted",
    "sworn_ally",
)


class DowntimeError(ValueError):
    """Structured downtime, safe-house, or hub failure."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


def default_data_dir() -> pathlib.Path:
    return pathlib.Path(__file__).resolve().parents[1] / "data"


def _require(condition, code, message):
    if not condition:
        raise DowntimeError(code, message)


def _as_int(value, code, message):
    if isinstance(value, bool) or not isinstance(value, int):
        raise DowntimeError(code, message)
    return value


def _as_str(value, code, message):
    _require(isinstance(value, str) and value.strip(), code, message)
    return value


def _clamp(value, lo, hi):
    return max(lo, min(hi, int(value)))


def _copy_list(value):
    return list(value or [])


def _bonus_map(payload, code, message):
    _require(isinstance(payload, dict), code, message)
    out = {}
    for key, value in payload.items():
        _require(isinstance(key, str) and key, code, message)
        out[key] = _as_int(value, code, f"{message}: {key} must be an integer")
    return out


def validate_downtime(payload: dict) -> dict:
    """Raise DowntimeError on the first schema problem."""
    _require(isinstance(payload, dict), "invalid_payload", "downtime.json must be an object")
    cycle_days = _as_int(payload.get("cycle_days"), "invalid_cycle", "cycle_days must be an integer")
    _require(cycle_days > 0, "invalid_cycle", "cycle_days must be positive")

    lcg = payload.get("lcg")
    _require(isinstance(lcg, dict), "invalid_lcg", "lcg constants are required")
    for key in ("multiplier", "increment", "modulus_mask", "cycle_mix", "fnv_offset", "fnv_prime"):
        _as_int(lcg.get(key), "invalid_lcg", f"lcg.{key} must be an integer")

    defaults = payload.get("hub_defaults")
    _require(isinstance(defaults, dict), "invalid_defaults", "hub_defaults are required")
    _as_str(defaults.get("starting_tier"), "invalid_defaults", "starting_tier is required")
    for key in (
        "influence", "influence_min", "influence_max", "subtlety", "subtlety_min", "subtlety_max",
        "heat", "heat_min", "heat_max", "passive_heat_decay", "unpaid_upkeep_heat",
    ):
        _as_int(defaults.get(key), "invalid_defaults", f"hub_defaults.{key} must be an integer")
    _require(isinstance(defaults.get("over_capacity_heal_half"), bool),
             "invalid_defaults", "over_capacity_heal_half must be a boolean")

    reputation = payload.get("reputation")
    _require(isinstance(reputation, dict), "invalid_reputation", "reputation is required")
    rep_min = _as_int(reputation.get("min"), "invalid_reputation", "reputation.min must be an integer")
    rep_max = _as_int(reputation.get("max"), "invalid_reputation", "reputation.max must be an integer")
    _as_int(reputation.get("default"), "invalid_reputation", "reputation.default must be an integer")
    _require(rep_min == -100 and rep_max == 100, "invalid_reputation", "reputation must span -100..100")
    tiers = reputation.get("tiers")
    _require(isinstance(tiers, list) and len(tiers) >= 6, "invalid_reputation", "reputation needs named tiers")
    seen_rep = []
    covered_lo = None
    expected_next = rep_min
    for tier in tiers:
        _require(isinstance(tier, dict), "invalid_reputation", "reputation tiers must be objects")
        tier_id = _as_str(tier.get("id"), "invalid_reputation", "reputation tier id is required")
        _as_str(tier.get("label"), "invalid_reputation", f"{tier_id}: label is required")
        lo = _as_int(tier.get("min"), "invalid_reputation", f"{tier_id}: min must be an integer")
        hi = _as_int(tier.get("max"), "invalid_reputation", f"{tier_id}: max must be an integer")
        _require(lo <= hi, "invalid_reputation", f"{tier_id}: min must be <= max")
        _require(lo == expected_next, "invalid_reputation", f"{tier_id}: reputation bands must be contiguous")
        seen_rep.append(tier_id)
        expected_next = hi + 1
        covered_lo = lo if covered_lo is None else covered_lo
    _require(expected_next == rep_max + 1, "invalid_reputation", "reputation bands must cover -100..100")
    _require(tuple(seen_rep) == REQUIRED_REPUTATION_TIERS, "invalid_reputation",
             "reputation tiers must run from hunted to sworn_ally")

    factions = payload.get("factions")
    _require(isinstance(factions, list) and len(factions) >= 5, "invalid_factions", "five factions are required")
    faction_ids = []
    for faction in factions:
        _require(isinstance(faction, dict), "invalid_factions", "faction entries must be objects")
        faction_id = _as_str(faction.get("id"), "invalid_factions", "faction id is required")
        _as_str(faction.get("name"), "invalid_factions", f"{faction_id}: name is required")
        _as_str(faction.get("description"), "invalid_factions", f"{faction_id}: description is required")
        faction_ids.append(faction_id)
    _require(len(faction_ids) == len(set(faction_ids)), "duplicate_faction", "faction ids must be unique")
    for required in REQUIRED_FACTION_IDS:
        _require(required in faction_ids, "invalid_factions", f"missing faction {required}")

    house_tiers = payload.get("safehouse_tiers")
    _require(isinstance(house_tiers, list) and len(house_tiers) >= 4, "invalid_tiers", "four safe-house tiers are required")
    tier_ids = []
    ranks = []
    for tier in house_tiers:
        _require(isinstance(tier, dict), "invalid_tiers", "safe-house tiers must be objects")
        tier_id = _as_str(tier.get("id"), "invalid_tiers", "tier id is required")
        _as_str(tier.get("name"), "invalid_tiers", f"{tier_id}: name is required")
        rank = _as_int(tier.get("rank"), "invalid_tiers", f"{tier_id}: rank must be an integer")
        capacity = _as_int(tier.get("capacity"), "invalid_tiers", f"{tier_id}: capacity must be an integer")
        upkeep = _as_int(tier.get("upkeep_influence"), "invalid_tiers", f"{tier_id}: upkeep_influence must be an integer")
        cost = _as_int(tier.get("upgrade_cost"), "invalid_tiers", f"{tier_id}: upgrade_cost must be an integer")
        slots = _as_int(tier.get("upgrade_slots"), "invalid_tiers", f"{tier_id}: upgrade_slots must be an integer")
        _require(rank > 0 and capacity > 0 and upkeep >= 0 and cost >= 0 and slots >= 0,
                 "invalid_tiers", f"{tier_id}: rank/capacity/upkeep/cost/slots out of range")
        _bonus_map(tier.get("bonuses"), "invalid_tiers", f"{tier_id}: bonuses must be an integer map")
        _as_str(tier.get("description"), "invalid_tiers", f"{tier_id}: description is required")
        tier_ids.append(tier_id)
        ranks.append(rank)
    _require(len(tier_ids) == len(set(tier_ids)), "duplicate_tier", "safe-house tier ids must be unique")
    _require(sorted(ranks) == list(range(1, len(ranks) + 1)), "invalid_tiers", "tier ranks must be 1..n")
    for required in REQUIRED_TIER_IDS:
        _require(required in tier_ids, "invalid_tiers", f"missing safe-house tier {required}")
    _require(defaults["starting_tier"] in tier_ids, "invalid_defaults", "starting_tier must name a safe-house tier")

    upgrades = payload.get("upgrades")
    _require(isinstance(upgrades, list) and len(upgrades) >= 6, "invalid_upgrades", "six upgrades are required")
    upgrade_ids = []
    for upgrade in upgrades:
        _require(isinstance(upgrade, dict), "invalid_upgrades", "upgrade entries must be objects")
        upgrade_id = _as_str(upgrade.get("id"), "invalid_upgrades", "upgrade id is required")
        _as_str(upgrade.get("name"), "invalid_upgrades", f"{upgrade_id}: name is required")
        min_tier = _as_str(upgrade.get("min_tier"), "invalid_upgrades", f"{upgrade_id}: min_tier is required")
        _require(min_tier in tier_ids, "invalid_upgrades", f"{upgrade_id}: unknown min_tier {min_tier!r}")
        cost = _as_int(upgrade.get("influence_cost"), "invalid_upgrades", f"{upgrade_id}: influence_cost must be an integer")
        _require(cost >= 0, "invalid_upgrades", f"{upgrade_id}: influence_cost must be >= 0")
        upkeep = _as_int(upgrade.get("upkeep_influence"), "invalid_upgrades", f"{upgrade_id}: upkeep_influence must be an integer")
        _require(upkeep >= 0, "invalid_upgrades", f"{upgrade_id}: upkeep_influence must be >= 0")
        _bonus_map(upgrade.get("bonuses"), "invalid_upgrades", f"{upgrade_id}: bonuses must be an integer map")
        _as_str(upgrade.get("description"), "invalid_upgrades", f"{upgrade_id}: description is required")
        upgrade_ids.append(upgrade_id)
    _require(len(upgrade_ids) == len(set(upgrade_ids)), "duplicate_upgrade", "upgrade ids must be unique")
    for required in REQUIRED_UPGRADE_IDS:
        _require(required in upgrade_ids, "invalid_upgrades", f"missing upgrade {required}")

    actions = payload.get("actions")
    _require(isinstance(actions, list) and len(actions) >= 8, "invalid_actions", "eight downtime actions are required")
    action_ids = []
    for action in actions:
        _require(isinstance(action, dict), "invalid_actions", "action entries must be objects")
        action_id = _as_str(action.get("id"), "invalid_actions", "action id is required")
        _as_str(action.get("name"), "invalid_actions", f"{action_id}: name is required")
        _as_str(action.get("characteristic"), "invalid_actions", f"{action_id}: characteristic is required")
        _as_str(action.get("skill_id"), "invalid_actions", f"{action_id}: skill_id is required")
        _require(isinstance(action.get("requires_test"), bool), "invalid_actions", f"{action_id}: requires_test must be a boolean")
        _as_str(action.get("description"), "invalid_actions", f"{action_id}: description is required")
        action_ids.append(action_id)
    _require(len(action_ids) == len(set(action_ids)), "duplicate_action", "action ids must be unique")
    for required in REQUIRED_ACTION_IDS:
        _require(required in action_ids, "invalid_actions", f"missing action {required}")

    restock = payload.get("consumable_restock")
    _require(isinstance(restock, list) and restock, "invalid_restock", "consumable_restock must be a non-empty list")
    for item_id in restock:
        _as_str(item_id, "invalid_restock", "consumable_restock ids must be strings")

    rumors = payload.get("rumors")
    _require(isinstance(rumors, list) and rumors, "invalid_rumors", "rumors must be a non-empty list")
    rumor_ids = []
    for rumor in rumors:
        _require(isinstance(rumor, dict), "invalid_rumors", "rumor entries must be objects")
        rumor_id = _as_str(rumor.get("id"), "invalid_rumors", "rumor id is required")
        _as_str(rumor.get("title"), "invalid_rumors", f"{rumor_id}: title is required")
        _as_str(rumor.get("hook"), "invalid_rumors", f"{rumor_id}: hook is required")
        _as_str(rumor.get("threat_hint"), "invalid_rumors", f"{rumor_id}: threat_hint is required")
        faction_id = _as_str(rumor.get("faction_id"), "invalid_rumors", f"{rumor_id}: faction_id is required")
        _require(faction_id in faction_ids, "invalid_rumors", f"{rumor_id}: unknown faction {faction_id!r}")
        risk = _as_int(rumor.get("subtlety_risk"), "invalid_rumors", f"{rumor_id}: subtlety_risk must be an integer")
        _require(risk >= 0, "invalid_rumors", f"{rumor_id}: subtlety_risk must be >= 0")
        rumor_ids.append(rumor_id)
    _require(len(rumor_ids) == len(set(rumor_ids)), "duplicate_rumor", "rumor ids must be unique")
    return payload


def load_downtime(path=None) -> dict:
    """Load and validate data/downtime.json."""
    target = pathlib.Path(path) if path else default_data_dir() / "downtime.json"
    with open(target, encoding="utf-8") as handle:
        payload = json.load(handle)
    return validate_downtime(payload)


def _data(data):
    return data if data is not None else load_downtime()


def fnv1a_32(text: str, data=None) -> int:
    _data(data)
    return _fnv1a32(text)


def lcg_next(state: int, data=None) -> int:
    _data(data)
    return _lcg_next(state)


class LcgRng:
    """Deterministic RNG matching C# LcgRng. randint is inclusive."""

    def __init__(self, seed: int, data=None):
        payload = _data(data)
        self._data = payload
        self.state = int(seed) & payload["lcg"]["modulus_mask"]

    def randint(self, min_inclusive: int, max_inclusive: int) -> int:
        if max_inclusive < min_inclusive:
            raise DowntimeError("invalid_rng", "randint bounds are inverted")
        self.state = lcg_next(self.state, self._data)
        return range_inclusive(self.state, min_inclusive, max_inclusive)


def _roll_d100(rng) -> int:
    return rng.randint(0, 9) * 10 + rng.randint(1, 10)


def _cycle_seed(hub: "CampaignHubState", payload) -> int:
    lcg = payload["lcg"]
    mask = lcg["modulus_mask"]
    mixed = (int(hub.seed) & mask) ^ fnv1a_32(hub.campaign_id, payload)
    mixed ^= ((int(hub.cycle) & mask) * lcg["cycle_mix"]) & mask
    return mixed & mask


def _tier_by_id(payload, tier_id: str) -> dict:
    for tier in payload["safehouse_tiers"]:
        if tier["id"] == tier_id:
            return tier
    raise DowntimeError("unknown_tier", f"unknown safe-house tier {tier_id!r}")


def _upgrade_by_id(payload, upgrade_id: str) -> dict:
    for upgrade in payload["upgrades"]:
        if upgrade["id"] == upgrade_id:
            return upgrade
    raise DowntimeError("unknown_upgrade", f"unknown upgrade {upgrade_id!r}")


def _action_by_id(payload, action_id: str) -> dict:
    for action in payload["actions"]:
        if action["id"] == action_id:
            return action
    raise DowntimeError("unknown_action", f"unknown downtime action {action_id!r}")


def _faction_ids(payload) -> list:
    return [faction["id"] for faction in payload["factions"]]


def get_faction_tier(standing: int, data=None) -> dict:
    payload = _data(data)
    score = _as_int(standing, "invalid_standing", "standing must be an integer")
    reputation = payload["reputation"]
    score = _clamp(score, reputation["min"], reputation["max"])
    for tier in reputation["tiers"]:
        if tier["min"] <= score <= tier["max"]:
            return {"id": tier["id"], "label": tier["label"], "min": tier["min"], "max": tier["max"], "standing": score}
    raise DowntimeError("invalid_reputation", f"no tier covers standing {score}")


def _member_record(member) -> dict:
    if isinstance(member, dict):
        snapshot_payload = member.get("snapshot") or member.get("character") or {}
        if not snapshot_payload and member.get("homeworld_id"):
            snapshot_payload = member
        snapshot = MemberSnapshot.from_dict(snapshot_payload)
        name = str(member.get("name") or snapshot.name)
        if not snapshot.name:
            snapshot.name = name
        member_id = str(member.get("id") or "")
        _require(member_id, "invalid_member", "member id is required")
        return {
            "id": member_id,
            "name": name,
            "role": str(member.get("role") or "acolyte"),
            "formation_slot": str(member.get("formation_slot") or "mid"),
            "active": bool(member.get("active", True)),
            "snapshot": snapshot.to_dict(),
        }
    snapshot = member.snapshot if hasattr(member, "snapshot") else MemberSnapshot.from_dict({})
    return {
        "id": str(member.id),
        "name": str(member.name or snapshot.name),
        "role": str(getattr(member, "role", "acolyte") or "acolyte"),
        "formation_slot": str(getattr(member, "formation_slot", "mid") or "mid"),
        "active": bool(getattr(member, "active", True)),
        "snapshot": snapshot.to_dict() if hasattr(snapshot, "to_dict") else MemberSnapshot.from_dict(snapshot).to_dict(),
    }


def _snapshot_of(member: dict) -> MemberSnapshot:
    return MemberSnapshot.from_dict(member.get("snapshot") or {})


def _write_snapshot(member: dict, snapshot: MemberSnapshot) -> None:
    member["snapshot"] = snapshot.to_dict()
    if not member.get("name"):
        member["name"] = snapshot.name


@dataclass
class CampaignHubState:
    """Safe-house and between-case campaign hub."""

    campaign_id: str = "campaign"
    cycle: int = 0
    seed: int = 1
    influence: int = 25
    subtlety: int = 50
    heat: int = 0
    safehouse_tier: str = "cellar_bolt_hole"
    upgrades: list = field(default_factory=list)
    faction_standing: dict = field(default_factory=dict)
    party: CellParty = field(default_factory=CellParty)
    assignments: dict = field(default_factory=dict)
    leads: list = field(default_factory=list)
    prepared_bonuses: dict = field(default_factory=dict)
    damaged_gear: dict = field(default_factory=dict)
    upkeep_unpaid: bool = False

    @property
    def stash(self) -> list:
        return self.party.shared_stash

    @stash.setter
    def stash(self, value) -> None:
        self.party.shared_stash = list(value or [])

    @property
    def notes(self) -> str:
        return self.party.notes

    @notes.setter
    def notes(self, value) -> None:
        self.party.notes = str(value or "")

    def to_dict(self) -> dict:
        return {
            "campaign_id": self.campaign_id,
            "cycle": int(self.cycle),
            "seed": int(self.seed),
            "influence": int(self.influence),
            "subtlety": int(self.subtlety),
            "heat": int(self.heat),
            "safehouse_tier": self.safehouse_tier,
            "upgrades": list(self.upgrades),
            "faction_standing": {str(k): int(v) for k, v in self.faction_standing.items()},
            "members": [_member_record(member) for member in self.list_members()],
            "assignments": {
                str(member_id): {
                    "action_id": str(entry.get("action_id") or ""),
                    "faction_id": str(entry.get("faction_id") or ""),
                    "skill_id": str(entry.get("skill_id") or ""),
                }
                for member_id, entry in self.assignments.items()
            },
            "leads": [dict(lead) for lead in self.leads],
            "prepared_bonuses": {
                str(member_id): {
                    "skill_id": str(entry.get("skill_id") or ""),
                    "bonus": int(entry.get("bonus") or 0),
                    "expires_cycle": int(entry.get("expires_cycle") or 0),
                }
                for member_id, entry in self.prepared_bonuses.items()
            },
            "damaged_gear": {str(k): list(v) for k, v in self.damaged_gear.items()},
            "stash": list(self.stash),
            "notes": self.notes,
            "upkeep_unpaid": bool(self.upkeep_unpaid),
        }

    @classmethod
    def from_dict(cls, payload: dict | None, data=None) -> "CampaignHubState":
        catalog = _data(data)
        payload = dict(payload or {})
        defaults = catalog["hub_defaults"]
        standing = {}
        raw_standing = payload.get("faction_standing") or {}
        for faction_id in _faction_ids(catalog):
            standing[faction_id] = int(raw_standing.get(faction_id, catalog["reputation"]["default"]))
        members = [PartyMember.from_dict(_member_record(entry)) for entry in payload.get("members") or []]
        assignments = {}
        for member_id, entry in dict(payload.get("assignments") or {}).items():
            entry = dict(entry or {})
            assignments[str(member_id)] = {
                "action_id": str(entry.get("action_id") or ""),
                "faction_id": str(entry.get("faction_id") or ""),
                "skill_id": str(entry.get("skill_id") or ""),
            }
        prepared = {}
        for member_id, entry in dict(payload.get("prepared_bonuses") or {}).items():
            entry = dict(entry or {})
            prepared[str(member_id)] = {
                "skill_id": str(entry.get("skill_id") or ""),
                "bonus": int(entry.get("bonus") or 0),
                "expires_cycle": int(entry.get("expires_cycle") or 0),
            }
        damaged = {str(k): list(v or []) for k, v in dict(payload.get("damaged_gear") or {}).items()}
        leads = []
        for lead in payload.get("leads") or []:
            leads.append(dict(lead) if isinstance(lead, dict) else {"id": str(lead)})
        hub = cls(
            campaign_id=str(payload.get("campaign_id") or "campaign"),
            cycle=int(payload.get("cycle", 0) or 0),
            seed=int(payload.get("seed", 1) or 0),
            influence=int(payload.get("influence", defaults["influence"]) if payload.get("influence") is not None else defaults["influence"]),
            subtlety=int(payload.get("subtlety", defaults["subtlety"]) if payload.get("subtlety") is not None else defaults["subtlety"]),
            heat=int(payload.get("heat", defaults["heat"]) if payload.get("heat") is not None else defaults["heat"]),
            safehouse_tier=str(payload.get("safehouse_tier") or defaults["starting_tier"]),
            upgrades=_copy_list(payload.get("upgrades")),
            faction_standing=standing,
            party=CellParty(
                members=members,
                leader_id=members[0].id if members else None,
                shared_stash=_copy_list(payload.get("stash")),
                notes=str(payload.get("notes") or ""),
            ),
            assignments=assignments,
            leads=leads,
            prepared_bonuses=prepared,
            damaged_gear=damaged,
            upkeep_unpaid=bool(payload.get("upkeep_unpaid", False)),
        )
        _tier_by_id(catalog, hub.safehouse_tier)
        return hub

    def attach_party(self, party: CellParty) -> None:
        """Bind this hub to ``party`` as the sole member store."""
        if not isinstance(party, CellParty):
            raise DowntimeError("invalid_party", "party must be a CellParty")
        self.party = party

    def list_members(self) -> list:
        """Roster records currently stored on ``self.party``, in roster order.

        Each call returns fresh dictionaries converted from the live party members.
        """
        return [_member_record(member) for member in self.party.members]

    def member_by_id(self, member_id: str) -> dict | None:
        """Look up one hub member record by id."""
        member = self.party.member_by_id(member_id)
        return None if member is None else _member_record(member)

    def write_members(self, members) -> None:
        """Write ``members`` onto ``self.party``.

        Existing PartyMember instances are updated in place when ids match.
        """
        roster = members if isinstance(members, list) else list(members)
        next_members = []
        for entry in roster:
            record = _member_record(entry)
            existing = self.party.member_by_id(record["id"])
            if existing is None:
                next_members.append(PartyMember.from_dict(record))
                continue
            existing.name = record["name"]
            existing.role = record["role"]
            existing.formation_slot = record["formation_slot"]
            existing.active = bool(record["active"])
            existing.snapshot = MemberSnapshot.from_dict(record.get("snapshot") or {})
            next_members.append(existing)
        self.party.members = next_members
        if self.party.leader_id and self.party.member_by_id(self.party.leader_id) is None:
            self.party.leader_id = self.party.members[0].id if self.party.members else None
        if self.party.leader_id is None and self.party.members:
            self.party.leader_id = self.party.members[0].id


SafeHouseState = CampaignHubState


def create_hub(party=None, investigation_state=None, campaign_id: str = "campaign", seed: int = 1,
               influence=None, data=None, damaged_gear=None, notes: str = "") -> CampaignHubState:
    catalog = _data(data)
    defaults = catalog["hub_defaults"]
    investigation = default_investigation_state()
    if investigation_state:
        investigation.update(dict(investigation_state))
    if isinstance(party, CellParty):
        cell = party
    elif isinstance(party, dict):
        cell = CellParty.from_dict(party)
    else:
        cell = CellParty()
        if party is not None:
            cell.members = [PartyMember.from_dict(_member_record(member)) for member in party]
            if cell.members:
                cell.leader_id = cell.members[0].id
    if notes:
        cell.notes = str(notes)
    cell_influence = defaults["influence"] if influence is None else int(influence)
    if influence is None and cell.members:
        cell_influence = int(cell.members[0].snapshot.influence)
    standing = {faction_id: int(catalog["reputation"]["default"]) for faction_id in _faction_ids(catalog)}
    hub = CampaignHubState(
        campaign_id=str(campaign_id or "campaign"),
        cycle=0,
        seed=int(seed),
        influence=_clamp(cell_influence, defaults["influence_min"], defaults["influence_max"]),
        subtlety=_clamp(int(investigation.get("subtlety", defaults["subtlety"])), defaults["subtlety_min"], defaults["subtlety_max"]),
        heat=_clamp(int(investigation.get("heat", defaults["heat"])), defaults["heat_min"], defaults["heat_max"]),
        safehouse_tier=defaults["starting_tier"],
        faction_standing=standing,
        party=cell,
        damaged_gear={str(k): list(v) for k, v in dict(damaged_gear or {}).items()},
    )
    return hub


def hub_from_party(party, investigation_state=None, campaign_id: str = "campaign", seed: int = 1, data=None) -> CampaignHubState:
    return create_hub(party, investigation_state, campaign_id=campaign_id, seed=seed, data=data)


def hub_from_save(save, seed: int = 1, data=None, existing_hub=None) -> CampaignHubState:
    loaded = deserialize_save(save)
    party = loaded["party"]
    investigation = loaded["payload"]["investigation_state"]
    if existing_hub is None:
        return create_hub(
            party,
            investigation,
            campaign_id=str(loaded.get("campaign_id") or "campaign"),
            seed=seed,
            data=data,
        )
    hub = existing_hub if isinstance(existing_hub, CampaignHubState) else CampaignHubState.from_dict(existing_hub, data)
    hub.attach_party(party)
    defaults = _data(data)["hub_defaults"]
    hub.subtlety = _clamp(int(investigation.get("subtlety", hub.subtlety)), defaults["subtlety_min"], defaults["subtlety_max"])
    hub.heat = _clamp(int(investigation.get("heat", hub.heat)), defaults["heat_min"], defaults["heat_max"])
    hub.campaign_id = str(loaded.get("campaign_id") or hub.campaign_id)
    return hub


def investigation_patch(hub: CampaignHubState) -> dict:
    return {"subtlety": int(hub.subtlety), "heat": int(hub.heat)}


def serialize_hub(hub: CampaignHubState) -> dict:
    if not isinstance(hub, CampaignHubState):
        hub = CampaignHubState.from_dict(hub)
    return hub.to_dict()


def deserialize_hub(payload, data=None) -> CampaignHubState:
    if isinstance(payload, str):
        payload = json.loads(payload)
    return CampaignHubState.from_dict(payload, data)


def _spend_influence(hub: CampaignHubState, amount: int, defaults) -> None:
    if amount < 0:
        raise DowntimeError("invalid_influence", "cannot spend a negative Influence amount")
    if hub.influence < amount:
        raise DowntimeError("insufficient_influence", "not enough Influence")
    hub.influence = _clamp(hub.influence - amount, defaults["influence_min"], defaults["influence_max"])


def upgrade_safehouse(hub: CampaignHubState, target_tier_id: str, data=None) -> dict:
    catalog = _data(data)
    current = _tier_by_id(catalog, hub.safehouse_tier)
    target = _tier_by_id(catalog, target_tier_id)
    _require(target["rank"] == current["rank"] + 1, "invalid_upgrade_path",
             "safe house may advance only to the next tier")
    _spend_influence(hub, int(target["upgrade_cost"]), catalog["hub_defaults"])
    hub.safehouse_tier = target["id"]
    return {
        "ok": True,
        "safehouse_tier": hub.safehouse_tier,
        "influence": hub.influence,
        "capacity": target["capacity"],
        "upgrade_slots": target["upgrade_slots"],
    }


def install_upgrade(hub: CampaignHubState, upgrade_id: str, data=None) -> dict:
    catalog = _data(data)
    upgrade = _upgrade_by_id(catalog, upgrade_id)
    _require(upgrade_id not in hub.upgrades, "duplicate_upgrade", f"{upgrade_id} is already installed")
    current = _tier_by_id(catalog, hub.safehouse_tier)
    needed = _tier_by_id(catalog, upgrade["min_tier"])
    _require(current["rank"] >= needed["rank"], "tier_too_low",
             f"{upgrade_id} requires {upgrade['min_tier']}")
    _require(len(hub.upgrades) < current["upgrade_slots"], "slots_full", "no free upgrade slots")
    _spend_influence(hub, int(upgrade["influence_cost"]), catalog["hub_defaults"])
    hub.upgrades.append(upgrade_id)
    return {
        "ok": True,
        "upgrade_id": upgrade_id,
        "upgrades": list(hub.upgrades),
        "influence": hub.influence,
    }


def assign_downtime_action(hub: CampaignHubState, member_id: str, action_id: str,
                           faction_id: str | None = None, skill_id: str | None = None, data=None) -> dict:
    catalog = _data(data)
    member = hub.member_by_id(member_id)
    _require(member is not None, "unknown_member", f"no hub member {member_id}")
    action = _action_by_id(catalog, action_id)
    snapshot = _snapshot_of(member)
    _require(not snapshot.dead, "member_dead", f"{member_id} cannot take downtime actions")
    chosen_faction = str(faction_id or "")
    chosen_skill = str(skill_id or "")
    if action.get("requires_faction"):
        _require(chosen_faction in _faction_ids(catalog), "invalid_faction",
                 f"{action_id} requires a known faction_id")
    if action_id == "drill_and_study" and not chosen_skill:
        chosen_skill = str(action.get("default_skill_id") or action["skill_id"])
    hub.assignments[member_id] = {
        "action_id": action_id,
        "faction_id": chosen_faction,
        "skill_id": chosen_skill,
    }
    return {"ok": True, "member_id": member_id, "assignment": dict(hub.assignments[member_id])}


def adjust_faction_standing(hub: CampaignHubState, faction_id: str, delta: int, data=None) -> dict:
    catalog = _data(data)
    _require(faction_id in _faction_ids(catalog), "invalid_faction", f"unknown faction {faction_id!r}")
    delta = _as_int(delta, "invalid_standing", "standing delta must be an integer")
    reputation = catalog["reputation"]
    before = int(hub.faction_standing.get(faction_id, reputation["default"]))
    after = _clamp(before + delta, reputation["min"], reputation["max"])
    hub.faction_standing[faction_id] = after
    tier = get_faction_tier(after, catalog)
    return {
        "ok": True,
        "faction_id": faction_id,
        "before": before,
        "standing": after,
        "delta": after - before,
        "tier": tier["id"],
        "tier_label": tier["label"],
    }


def _paid_bonuses(hub: CampaignHubState, catalog) -> dict:
    totals = {
        "recuperate_heal": 0,
        "fatigue_clear": 0,
        "taint_reduce": 0,
        "fracture_reduce": 0,
        "heat_decay": 0,
        "subtlety_recover": 0,
        "test_modifier": 0,
        "recuperate_test": 0,
        "taint_test": 0,
        "fracture_test": 0,
        "study_test": 0,
        "rumor_test": 0,
        "study_xp": 0,
        "prepared_bonus": 0,
        "maintenance_test": 0,
        "restock_count": 0,
        "repair_count": 0,
        "lay_low_subtlety": 0,
        "lay_low_test": 0,
        "contact_test": 0,
        "influence_gain": 0,
        "standing_gain": 0,
    }
    if hub.upkeep_unpaid:
        return totals
    tier = _tier_by_id(catalog, hub.safehouse_tier)
    for key, value in tier["bonuses"].items():
        totals[key] = totals.get(key, 0) + int(value)
    for upgrade_id in hub.upgrades:
        upgrade = _upgrade_by_id(catalog, upgrade_id)
        for key, value in upgrade["bonuses"].items():
            totals[key] = totals.get(key, 0) + int(value)
    return totals


def _living_active(hub: CampaignHubState) -> list:
    living = []
    for member in hub.list_members():
        snapshot = _snapshot_of(member)
        if member.get("active", True) and not snapshot.dead:
            living.append(member)
    return living


def _char(snapshot: MemberSnapshot, cid: str) -> int:
    value = snapshot.characteristics.get(cid, 30)
    return int(value if value is not None else 30)


def _skill(snapshot: MemberSnapshot, skill_id: str) -> int:
    return int(snapshot.skills.get(skill_id, 0) or 0)


def _test_target(snapshot: MemberSnapshot, characteristic: str, skill_id: str, modifier: int) -> int:
    return _char(snapshot, characteristic) + _skill(snapshot, skill_id) + int(modifier)


def _resolve_member_test(rng, snapshot, characteristic, skill_id, modifier) -> dict:
    target = _test_target(snapshot, characteristic, skill_id, modifier)
    roll = _roll_d100(rng)
    result = resolve_test(roll, target)
    return {
        "roll": result.roll,
        "target": result.target,
        "success": result.success,
        "critical_success": result.critical_success,
        "critical_failure": result.critical_failure,
        "degrees_of_success": result.degrees_of_success,
        "degrees_of_failure": result.degrees_of_failure,
        "dramatic_success": result.dramatic_success,
        "dramatic_failure": result.dramatic_failure,
    }


def _add_influence(hub: CampaignHubState, snapshot: MemberSnapshot, amount: int, defaults) -> int:
    if amount == 0:
        return 0
    hub.influence = _clamp(hub.influence + amount, defaults["influence_min"], defaults["influence_max"])
    snapshot.influence = _clamp(snapshot.influence + amount, defaults["influence_min"], defaults["influence_max"])
    return amount


def _pick_rumor(rng, catalog) -> dict:
    rumors = sorted(catalog["rumors"], key=lambda entry: entry["id"])
    rng.state = lcg_next(rng.state, catalog)
    return rumors[range_inclusive(rng.state, 0, len(rumors) - 1)]


def resolve_downtime_cycle(hub: CampaignHubState, data=None) -> dict:
    catalog = _data(data)
    defaults = catalog["hub_defaults"]
    living = _living_active(hub)
    for member in living:
        _require(member["id"] in hub.assignments, "missing_assignment",
                 f"{member['id']} has no downtime assignment")
        action_id = hub.assignments[member["id"]].get("action_id")
        _action_by_id(catalog, action_id)

    tier = _tier_by_id(catalog, hub.safehouse_tier)
    upkeep = int(tier["upkeep_influence"])
    for upgrade_id in hub.upgrades:
        upkeep += int(_upgrade_by_id(catalog, upgrade_id)["upkeep_influence"])
    unpaid = hub.influence < upkeep
    paid = 0
    if unpaid:
        hub.upkeep_unpaid = True
        hub.heat = _clamp(hub.heat + defaults["unpaid_upkeep_heat"], defaults["heat_min"], defaults["heat_max"])
    else:
        hub.upkeep_unpaid = False
        paid = upkeep
        hub.influence = _clamp(hub.influence - upkeep, defaults["influence_min"], defaults["influence_max"])

    bonuses = _paid_bonuses(hub, catalog)
    heat_decay = defaults["passive_heat_decay"] + bonuses.get("heat_decay", 0)
    heat_before = hub.heat
    hub.heat = _clamp(hub.heat - heat_decay, defaults["heat_min"], defaults["heat_max"])
    subtlety_before = hub.subtlety
    if bonuses.get("subtlety_recover", 0):
        hub.subtlety = _clamp(hub.subtlety + bonuses["subtlety_recover"], defaults["subtlety_min"], defaults["subtlety_max"])

    rng = LcgRng(_cycle_seed(hub, catalog), catalog)
    affliction_seed = (_cycle_seed(hub, catalog) ^ fnv1a_32(f"{hub.campaign_id}:{hub.cycle}:affliction", catalog)) & catalog["lcg"]["modulus_mask"]
    affliction_rng = LcgRng(affliction_seed, catalog)
    rules = load_all(default_data_dir())
    over_capacity = len(living) > int(tier["capacity"])
    lay_low_successes = 0
    member_results = []
    generated_leads = []

    roster = hub.list_members()
    for member in roster:
        snapshot = _snapshot_of(member)
        if snapshot.dead or not member.get("active", True):
            member_results.append({
                "member_id": member["id"],
                "skipped": True,
                "reason": "dead" if snapshot.dead else "inactive",
            })
            continue
        assignment = hub.assignments[member["id"]]
        action = _action_by_id(catalog, assignment["action_id"])
        skill_id = assignment.get("skill_id") or action["skill_id"]
        if action["id"] == "drill_and_study" and assignment.get("skill_id"):
            skill_id = assignment["skill_id"]
        modifier = bonuses.get("test_modifier", 0)
        if action["id"] == "recuperate":
            modifier += bonuses.get("recuperate_test", 0)
        elif action["id"] == "purge_taint":
            modifier += bonuses.get("taint_test", 0)
        elif action["id"] == "steady_mind":
            modifier += bonuses.get("fracture_test", 0)
        elif action["id"] == "lay_low":
            modifier += bonuses.get("lay_low_test", 0)
        elif action["id"] == "drill_and_study":
            modifier += bonuses.get("study_test", 0)
        elif action["id"] == "field_maintenance":
            modifier += bonuses.get("maintenance_test", 0)
        elif action["id"] == "cultivate_contacts":
            modifier += bonuses.get("contact_test", 0)
        elif action["id"] == "gather_rumors":
            modifier += bonuses.get("rumor_test", 0)

        test = None
        if action.get("requires_test"):
            test = _resolve_member_test(rng, snapshot, action["characteristic"], skill_id, modifier)
        success = True if test is None else bool(test["success"])
        degrees = 0 if test is None else int(test["degrees_of_success"])
        outcome = {
            "member_id": member["id"],
            "action_id": action["id"],
            "skipped": False,
            "test": test,
            "success": success,
        }

        if action["id"] == "recuperate":
            heal = int(action["heal_base"] if success else action["heal_fail"])
            if success and action.get("use_toughness_bonus"):
                heal += characteristic_bonus(max(1, _char(snapshot, "tgh")))
            if success:
                heal += bonuses.get("recuperate_heal", 0) + degrees
            if over_capacity and defaults.get("over_capacity_heal_half"):
                heal = heal // 2
            before_wounds = snapshot.wounds
            if not snapshot.dead:
                snapshot.wounds = min(snapshot.max_wounds, snapshot.wounds + max(0, heal))
            fatigue_clear = bonuses.get("fatigue_clear", 0) if success else int(action.get("fatigue_clear_fail", 1))
            snapshot.fatigue = max(0, snapshot.fatigue - max(0, fatigue_clear))
            crit_reduce = int(action.get("critical_reduce_success", 0)) if success else 0
            snapshot.critical_damage = max(0, snapshot.critical_damage - crit_reduce)
            outcome.update({
                "healed": snapshot.wounds - before_wounds,
                "wounds": snapshot.wounds,
                "fatigue": snapshot.fatigue,
                "critical_damage": snapshot.critical_damage,
            })
        elif action["id"] == "purge_taint":
            if snapshot.lost_to_hollow:
                outcome.update({"success": False, "reduced": 0, "corruption": snapshot.corruption, "blocked": "lost_to_hollow"})
            else:
                reduced = 0
                insanity_event = None
                if success:
                    reduced = int(action["reduce_base"]) + degrees + bonuses.get("taint_reduce", 0)
                    reduced = int(reduce_corruption(snapshot, reduced)["removed"])
                elif test and test.get("dramatic_failure"):
                    gained = int(action.get("fail_insanity", 0))
                    if gained > 0:
                        insanity_event = gain_insanity(affliction_rng, snapshot, gained, rules)
                outcome.update({
                    "reduced": reduced,
                    "corruption": snapshot.corruption,
                    "insanity": snapshot.insanity,
                    "insanity_event": insanity_event,
                    "thresholds_crossed": list((insanity_event or {}).get("thresholds_crossed") or []),
                    "disorders": [dict(entry) for entry in snapshot.disorders],
                    "mind_shattered": snapshot.mind_shattered,
                })
        elif action["id"] == "steady_mind":
            if snapshot.mind_shattered:
                outcome.update({"success": False, "reduced": 0, "insanity": snapshot.insanity, "blocked": "mind_shattered"})
            else:
                reduced = 0
                if success:
                    reduced = int(action["reduce_base"]) + degrees + bonuses.get("fracture_reduce", 0)
                    reduced = int(reduce_insanity(snapshot, reduced)["removed"])
                outcome.update({"reduced": reduced, "insanity": snapshot.insanity})
        elif action["id"] == "lay_low":
            applied = lay_low_successes < int(action.get("stack_cap", 2))
            heat_delta = 0
            subtlety_delta = 0
            if success and applied:
                heat_delta = int(action.get("heat_decay", 0))
                subtlety_delta = int(action.get("subtlety_gain", 0)) + bonuses.get("lay_low_subtlety", 0)
                hub.heat = _clamp(hub.heat - heat_delta, defaults["heat_min"], defaults["heat_max"])
                hub.subtlety = _clamp(hub.subtlety + subtlety_delta, defaults["subtlety_min"], defaults["subtlety_max"])
                lay_low_successes += 1
            elif not success:
                subtlety_delta = -int(action.get("subtlety_fail_loss", 0))
                hub.subtlety = _clamp(hub.subtlety + subtlety_delta, defaults["subtlety_min"], defaults["subtlety_max"])
            outcome.update({"heat": hub.heat, "subtlety": hub.subtlety, "heat_delta": -heat_delta, "subtlety_delta": subtlety_delta})
        elif action["id"] == "drill_and_study":
            xp = int(action["xp_success"] if success else action["xp_fail"])
            if success:
                xp += bonuses.get("study_xp", 0)
            award_xp(snapshot, xp, rules)
            prepared = None
            if success:
                bonus = int(action.get("prepared_bonus", 0)) + bonuses.get("prepared_bonus", 0)
                prepared = {"skill_id": skill_id, "bonus": bonus, "expires_cycle": hub.cycle + 1}
                hub.prepared_bonuses[member["id"]] = prepared
            outcome.update({"xp_gained": xp, "xp": snapshot.xp, "prepared_bonus": prepared})
        elif action["id"] == "field_maintenance":
            repaired = []
            restocked = []
            if success:
                repair_count = int(action.get("repair_count", 1)) + bonuses.get("repair_count", 0)
                damaged = list(hub.damaged_gear.get(member["id"]) or [])
                while damaged and len(repaired) < repair_count:
                    repaired.append(damaged.pop(0))
                hub.damaged_gear[member["id"]] = damaged
                restock_count = int(action.get("restock_count", 1)) + bonuses.get("restock_count", 0)
                catalog_items = list(catalog["consumable_restock"])
                for index in range(restock_count):
                    item_id = catalog_items[index % len(catalog_items)]
                    snapshot.inventory.append(item_id)
                    hub.stash.append(item_id)
                    restocked.append(item_id)
            outcome.update({"repaired": repaired, "restocked": restocked, "inventory": list(snapshot.inventory)})
        elif action["id"] == "cultivate_contacts":
            faction_id = assignment.get("faction_id") or ""
            standing_delta = int(action["standing_success"] if success else action["standing_fail"])
            if success:
                standing_delta += bonuses.get("standing_gain", 0) + degrees
            standing = adjust_faction_standing(hub, faction_id, standing_delta, catalog)
            influence_gain = int(action["influence_success"] if success else action["influence_fail"])
            if success:
                influence_gain += bonuses.get("influence_gain", 0)
            _add_influence(hub, snapshot, influence_gain, defaults)
            outcome.update({
                "faction_id": faction_id,
                "standing": standing["standing"],
                "standing_delta": standing["delta"],
                "tier": standing["tier"],
                "influence_gain": influence_gain,
                "influence": hub.influence,
            })
        elif action["id"] == "gather_rumors":
            lead = None
            if success:
                rumor = _pick_rumor(rng, catalog)
                lead = {
                    "id": f"rumor_{hub.cycle}_{member['id']}_{rumor['id']}",
                    "rumor_id": rumor["id"],
                    "title": rumor["title"],
                    "hook": rumor["hook"],
                    "threat_hint": rumor["threat_hint"],
                    "faction_id": rumor["faction_id"],
                    "subtlety_risk": int(rumor["subtlety_risk"]),
                    "member_id": member["id"],
                    "cycle": hub.cycle,
                }
                hub.leads.append(lead)
                generated_leads.append(lead)
                adjust_faction_standing(hub, rumor["faction_id"], int(action.get("standing_success", 0)), catalog)
            else:
                loss = int(action.get("subtlety_fail_loss", 0))
                hub.subtlety = _clamp(hub.subtlety - loss, defaults["subtlety_min"], defaults["subtlety_max"])
            outcome.update({"lead": lead, "subtlety": hub.subtlety})

        _write_snapshot(member, snapshot)
        member_results.append(outcome)
    hub.write_members(roster)

    hub.cycle += 1
    hub.assignments = {}
    return {
        "ok": True,
        "cycle": hub.cycle,
        "upkeep_paid": paid,
        "upkeep_unpaid": unpaid,
        "heat_before": heat_before,
        "heat": hub.heat,
        "subtlety_before": subtlety_before,
        "subtlety": hub.subtlety,
        "influence": hub.influence,
        "members": member_results,
        "leads": generated_leads,
        "meter_summary": _cycle_meter_summary(member_results),
        "hub": hub.to_dict(),
    }


def _cycle_meter_summary(member_results) -> str:
    bits = []
    for entry in member_results:
        event = entry.get("insanity_event") or {}
        crossed = list(event.get("thresholds_crossed") or [])
        name = entry.get("member_id") or "retinue member"
        if crossed:
            bits.append(f"{name} crossed Mental Fracture {', '.join(str(item) for item in crossed)}")
        for trauma in event.get("events") or []:
            disorder = trauma.get("disorder") or {}
            if disorder.get("id"):
                bits.append(f"{name} gained Disorder {disorder['id']}")
        if event.get("mind_shattered"):
            bits.append(f"{name} is mind-shattered")
    return ". ".join(bits)


def _hub_member(hub: CampaignHubState, member_id: str) -> dict:
    for member in hub.list_members():
        if member.get("id") == member_id:
            return member
    raise DowntimeError("unknown_member", f"unknown retinue member: {member_id}")


def list_member_advances(hub: CampaignHubState, member_id: str, data=None) -> dict:
    """List Progression advances and talents for one retinue member."""
    rules = data or load_all(default_data_dir())
    member = _hub_member(hub, member_id)
    snapshot = _snapshot_of(member)
    if not snapshot.career_id:
        raise DowntimeError("missing_career", f"{member_id} has no career scheme")
    try:
        listing = list_available_advances(snapshot, rules)
    except KeyError as err:
        raise DowntimeError("missing_career", f"{member_id} has no career scheme") from err
    _write_snapshot(member, snapshot)
    hub.write_members(hub.list_members())
    listing["member_id"] = member_id
    listing["name"] = member.get("name") or snapshot.name
    return listing


def spend_member_xp(hub: CampaignHubState, member_id: str, kind: str, advance_id: str, data=None) -> dict:
    """Buy one characteristic, skill, or talent advance for a retinue member."""
    rules = data or load_all(default_data_dir())
    member = _hub_member(hub, member_id)
    snapshot = _snapshot_of(member)
    if not snapshot.career_id:
        raise DowntimeError("missing_career", f"{member_id} has no career scheme")
    kind = str(kind or "")
    advance_id = str(advance_id or "")
    if kind == "characteristic":
        check = can_buy_characteristic_advance(snapshot, advance_id, rules)
        buyer = lambda: buy_characteristic_advance(snapshot, advance_id, rules)
    elif kind == "skill":
        check = can_buy_skill_advance(snapshot, advance_id, rules)
        buyer = lambda: buy_skill_advance(snapshot, advance_id, rules)
    elif kind == "talent":
        check = can_buy_talent(snapshot, advance_id, rules)
        buyer = lambda: buy_talent(snapshot, advance_id, rules)
    else:
        raise DowntimeError("unknown_advance_kind", f"unknown advance kind: {kind}")
    if not check.get("ok"):
        raise DowntimeError("advance_rejected", check.get("reason") or "cannot buy that advance")
    if not buyer():
        raise DowntimeError("advance_rejected", check.get("reason") or "cannot buy that advance")
    roster = hub.list_members()
    for entry in roster:
        if entry.get("id") == member_id:
            _write_snapshot(entry, snapshot)
    hub.write_members(roster)
    return {
        "ok": True,
        "member_id": member_id,
        "kind": kind,
        "advance_id": advance_id,
        "cost": check.get("cost"),
        "xp_available": snapshot.xp_available,
        "xp_spent": snapshot.xp_spent,
        "snapshot": snapshot.to_dict(),
    }
