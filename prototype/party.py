"""Cell party / squad management: roster, assist and group tests, rest.

Python is the reference implementation. C# Party.cs must match these APIs
and the fixtures in tests/party_save_parity_fixtures.json.

Member state is stored as MemberSnapshot records so this module can read
Character fields without changing character.py.
"""
from __future__ import annotations

import math
from dataclasses import dataclass, field

from .dice import resolve_test

FORMATION_SLOTS = ("front", "mid", "rear")
MIN_PARTY_SIZE = 1
MAX_PARTY_SIZE = 6
DEFAULT_PARTY_SIZE = 4
ASSIST_BONUS_PER = 10
ASSIST_CAP = 2
ASSIST_BONUS_MAX = 20
REST_KINDS = ("short", "long")


class PartyError(ValueError):
    """Structured roster or rest failure."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


def _copy_map(value):
    return dict(value or {})


def _copy_list(value):
    return list(value or [])


@dataclass
class MemberSnapshot:
    """Self-contained serialized character state."""

    name: str
    homeworld_id: str = ""
    career_id: str = ""
    characteristics: dict = field(default_factory=dict)
    skills: dict = field(default_factory=dict)
    talents: list = field(default_factory=list)
    traits: list = field(default_factory=list)
    gear: list = field(default_factory=list)
    max_wounds: int = 1
    wounds: int = 1
    critical_damage: int = 0
    max_critical_damage: int = 10
    corruption: int = 0
    insanity: int = 0
    fate_points: int = 3
    xp: int = 0
    armour_rating: int = 0
    armour_by_location: dict = field(default_factory=dict)
    psychic: bool = False
    xp_total: int = 0
    xp_spent: int = 0
    career_rank: int = 1
    career_rank_title: str = ""
    blights: list = field(default_factory=list)
    disorders: list = field(default_factory=list)
    lost_to_hollow: bool = False
    mind_shattered: bool = False
    channel_rating: int = 0
    known_powers: list = field(default_factory=list)
    sustained_powers: list = field(default_factory=list)
    fate_max: int = 2
    fate_current: int = 2
    fatigue: int = 0
    conditions: dict = field(default_factory=dict)
    inventory: list = field(default_factory=list)
    equipped_armour: list = field(default_factory=list)
    equipped_gear: list = field(default_factory=list)
    equipped_weapon: str = ""
    consumable_uses: dict = field(default_factory=dict)
    crowns: int = 0
    influence: int = 25

    def to_dict(self) -> dict:
        payload = {
            "name": self.name,
            "homeworld_id": self.homeworld_id,
            "career_id": self.career_id,
            "characteristics": _copy_map(self.characteristics),
            "skills": _copy_map(self.skills),
            "talents": _copy_list(self.talents),
            "traits": _copy_list(self.traits),
            "gear": _copy_list(self.gear),
            "max_wounds": int(self.max_wounds),
            "wounds": int(self.wounds),
            "critical_damage": int(self.critical_damage),
            "max_critical_damage": int(self.max_critical_damage),
            "corruption": int(self.corruption),
            "insanity": int(self.insanity),
            "fate_points": int(self.fate_points),
            "xp": int(self.xp),
            "armour_rating": int(self.armour_rating),
            "psychic": bool(self.psychic),
            "xp_total": int(self.xp_total),
            "xp_spent": int(self.xp_spent),
            "career_rank": int(self.career_rank),
            "career_rank_title": self.career_rank_title,
            "blights": _copy_list(self.blights),
            "disorders": [dict(entry) if isinstance(entry, dict) else entry for entry in self.disorders],
            "lost_to_hollow": bool(self.lost_to_hollow),
            "mind_shattered": bool(self.mind_shattered),
            "channel_rating": int(self.channel_rating),
            "known_powers": _copy_list(self.known_powers),
            "sustained_powers": _copy_list(self.sustained_powers),
            "fate_max": int(self.fate_max),
            "fate_current": int(self.fate_current),
            "fatigue": int(self.fatigue),
            "conditions": {str(k): int(v) for k, v in _copy_map(self.conditions).items()},
            "inventory": _copy_list(self.inventory),
            "equipped_armour": _copy_list(self.equipped_armour),
            "equipped_gear": _copy_list(self.equipped_gear),
            "crowns": int(self.crowns),
            "influence": int(self.influence),
        }
        if self.armour_by_location:
            payload["armour_by_location"] = {str(k): int(v) for k, v in _copy_map(self.armour_by_location).items()}
        if self.equipped_weapon:
            payload["equipped_weapon"] = str(self.equipped_weapon)
        if self.consumable_uses:
            payload["consumable_uses"] = {str(k): int(v) for k, v in dict(self.consumable_uses).items()}
        return payload

    @classmethod
    def from_dict(cls, payload: dict | None) -> "MemberSnapshot":
        payload = dict(payload or {})
        disorders = []
        for entry in payload.get("disorders") or []:
            disorders.append(dict(entry) if isinstance(entry, dict) else entry)
        return cls(
            name=str(payload.get("name") or ""),
            homeworld_id=str(payload.get("homeworld_id") or ""),
            career_id=str(payload.get("career_id") or ""),
            characteristics=_copy_map(payload.get("characteristics")),
            skills=_copy_map(payload.get("skills")),
            talents=_copy_list(payload.get("talents")),
            traits=_copy_list(payload.get("traits")),
            gear=_copy_list(payload.get("gear")),
            max_wounds=int(payload.get("max_wounds", 1) or 1),
            wounds=int(payload.get("wounds", payload.get("max_wounds", 1)) or 0),
            critical_damage=int(payload.get("critical_damage", 0) or 0),
            max_critical_damage=int(payload.get("max_critical_damage", 10) or 10),
            corruption=int(payload.get("corruption", 0) or 0),
            insanity=int(payload.get("insanity", 0) or 0),
            fate_points=int(payload.get("fate_points", 3) or 0),
            xp=int(payload.get("xp", 0) or 0),
            armour_rating=int(payload.get("armour_rating", 0) or 0),
            armour_by_location={str(k): int(v) for k, v in dict(payload.get("armour_by_location") or {}).items()},
            psychic=bool(payload.get("psychic", False)),
            xp_total=int(payload.get("xp_total", 0) or 0),
            xp_spent=int(payload.get("xp_spent", 0) or 0),
            career_rank=int(payload.get("career_rank", 1) or 1),
            career_rank_title=str(payload.get("career_rank_title") or ""),
            blights=_copy_list(payload.get("blights")),
            disorders=disorders,
            lost_to_hollow=bool(payload.get("lost_to_hollow", False)),
            mind_shattered=bool(payload.get("mind_shattered", False)),
            channel_rating=int(payload.get("channel_rating", 0) or 0),
            known_powers=_copy_list(payload.get("known_powers")),
            sustained_powers=_copy_list(payload.get("sustained_powers")),
            fate_max=int(payload.get("fate_max", 2) or 0),
            fate_current=int(payload.get("fate_current", payload.get("fate_max", 2)) or 0),
            fatigue=max(0, int(payload.get("fatigue", 0) or 0)),
            conditions={str(k): int(v) for k, v in dict(payload.get("conditions") or {}).items()},
            inventory=_copy_list(payload.get("inventory")),
            equipped_armour=_copy_list(payload.get("equipped_armour")),
            equipped_gear=_copy_list(payload.get("equipped_gear")),
            equipped_weapon=str(payload.get("equipped_weapon") or ""),
            consumable_uses={str(k): int(v) for k, v in dict(payload.get("consumable_uses") or {}).items()},
            crowns=int(payload.get("crowns", 0) or 0),
            influence=int(payload.get("influence", 25) if payload.get("influence") is not None else 25),
        )

    @classmethod
    def from_character(cls, character) -> "MemberSnapshot":
        """Read an existing Character without editing Character."""
        disorders = []
        for entry in getattr(character, "disorders", []) or []:
            disorders.append(dict(entry) if isinstance(entry, dict) else entry)
        return cls(
            name=character.name,
            homeworld_id=getattr(character, "homeworld_id", "") or "",
            career_id=getattr(character, "career_id", "") or "",
            characteristics=_copy_map(getattr(character, "characteristics", {})),
            skills=_copy_map(getattr(character, "skills", {})),
            talents=_copy_list(getattr(character, "talents", [])),
            traits=_copy_list(getattr(character, "traits", [])),
            gear=_copy_list(getattr(character, "gear", [])),
            max_wounds=int(getattr(character, "max_wounds", 1) or 1),
            wounds=int(getattr(character, "wounds", 1) or 0),
            critical_damage=int(getattr(character, "critical_damage", 0) or 0),
            max_critical_damage=int(getattr(character, "max_critical_damage", 10) or 10),
            corruption=int(getattr(character, "corruption", 0) or 0),
            insanity=int(getattr(character, "insanity", 0) or 0),
            fate_points=int(getattr(character, "fate_points", 3) or 0),
            xp=int(getattr(character, "xp", 0) or 0),
            armour_rating=int(getattr(character, "armour_rating", 0) or 0),
            armour_by_location=_copy_map(getattr(character, "armour_by_location", {})),
            psychic=bool(getattr(character, "psychic", False)),
            xp_total=int(getattr(character, "xp_total", 0) or 0),
            xp_spent=int(getattr(character, "xp_spent", 0) or 0),
            career_rank=int(getattr(character, "career_rank", 1) or 1),
            career_rank_title=str(getattr(character, "career_rank_title", "") or ""),
            blights=_copy_list(getattr(character, "blights", [])),
            disorders=disorders,
            lost_to_hollow=bool(getattr(character, "lost_to_hollow", False)),
            mind_shattered=bool(getattr(character, "mind_shattered", False)),
            channel_rating=int(getattr(character, "channel_rating", 0) or 0),
            known_powers=_copy_list(getattr(character, "known_powers", [])),
            sustained_powers=_copy_list(getattr(character, "sustained_powers", [])),
            fate_max=int(getattr(character, "fate_max", 2) or 0),
            fate_current=int(getattr(character, "fate_current", 2) or 0),
            fatigue=max(0, int(getattr(character, "fatigue", 0) or 0)),
            conditions={str(k): int(v) for k, v in dict(getattr(character, "conditions", {}) or {}).items()},
            inventory=_copy_list(getattr(character, "inventory", [])),
            equipped_armour=_copy_list(getattr(character, "equipped_armour", [])),
            equipped_gear=_copy_list(getattr(character, "equipped_gear", [])),
            crowns=int(getattr(character, "crowns", 0) or 0),
            influence=int(getattr(character, "influence", 25) if getattr(character, "influence", 25) is not None else 25),
        )

    def apply_to_character(self, character):
        """Write snapshot fields back onto an existing Character instance."""
        character.wounds = self.wounds
        character.max_wounds = self.max_wounds
        character.critical_damage = self.critical_damage
        character.fatigue = self.fatigue
        character.fate_max = self.fate_max
        character.fate_current = self.fate_current
        character.inventory = list(self.inventory)
        character.influence = self.influence
        character.armour_rating = int(self.armour_rating)
        character.armour_by_location = dict(self.armour_by_location)
        if hasattr(character, "conditions"):
            character.conditions = dict(self.conditions)
        return character

    @property
    def dead(self) -> bool:
        return self.critical_damage >= self.max_critical_damage

    @property
    def incapacitated(self) -> bool:
        return self.wounds <= 0 or self.dead

    @property
    def lightly_wounded(self) -> bool:
        return (not self.incapacitated) and self.wounds < self.max_wounds and self.critical_damage < 5


@dataclass
class PartyMember:
    id: str
    name: str
    role: str = "acolyte"
    formation_slot: str = "mid"
    active: bool = True
    snapshot: MemberSnapshot = field(default_factory=lambda: MemberSnapshot(name=""))

    def to_dict(self) -> dict:
        return {
            "id": self.id,
            "name": self.name,
            "role": self.role,
            "formation_slot": self.formation_slot,
            "active": bool(self.active),
            "snapshot": self.snapshot.to_dict(),
        }

    @classmethod
    def from_dict(cls, payload: dict) -> "PartyMember":
        snapshot_payload = payload.get("snapshot") or payload.get("character") or {}
        if not snapshot_payload and payload.get("homeworld_id"):
            snapshot_payload = payload
        snapshot = MemberSnapshot.from_dict(snapshot_payload)
        name = str(payload.get("name") or snapshot.name)
        if not snapshot.name:
            snapshot.name = name
        return cls(
            id=str(payload.get("id") or ""),
            name=name,
            role=str(payload.get("role") or "acolyte"),
            formation_slot=str(payload.get("formation_slot") or "mid"),
            active=bool(payload.get("active", True)),
            snapshot=snapshot,
        )


@dataclass
class CellParty:
    max_size: int = DEFAULT_PARTY_SIZE
    members: list = field(default_factory=list)
    leader_id: str | None = None
    seals: int = 0
    shared_stash: list = field(default_factory=list)
    notes: str = ""
    flags: list = field(default_factory=list)

    def to_dict(self) -> dict:
        return {
            "max_size": int(self.max_size),
            "members": [member.to_dict() for member in self.members],
            "leader_id": self.leader_id,
            "seals": int(self.seals),
            "shared_stash": list(self.shared_stash),
            "notes": self.notes,
            "flags": list(self.flags),
        }

    @classmethod
    def from_dict(cls, payload: dict | None) -> "CellParty":
        payload = dict(payload or {})
        members = [PartyMember.from_dict(entry) for entry in payload.get("members") or []]
        party = cls(
            max_size=int(payload.get("max_size", DEFAULT_PARTY_SIZE) or DEFAULT_PARTY_SIZE),
            members=members,
            leader_id=payload.get("leader_id"),
            seals=max(0, int(payload.get("seals", 0) or 0)),
            shared_stash=_copy_list(payload.get("shared_stash")),
            notes=str(payload.get("notes") or ""),
            flags=_copy_list(payload.get("flags")),
        )
        if party.leader_id and party.member_by_id(party.leader_id) is None:
            party.leader_id = party.members[0].id if party.members else None
        if party.leader_id is None and party.members:
            party.leader_id = party.members[0].id
        return party

    def member_by_id(self, member_id: str) -> PartyMember | None:
        for member in self.members:
            if member.id == member_id:
                return member
        return None

    def index_of(self, member_id: str) -> int:
        for index, member in enumerate(self.members):
            if member.id == member_id:
                return index
        return -1


def new_party(max_size: int = DEFAULT_PARTY_SIZE, seals: int = 0, notes: str = "") -> CellParty:
    size = int(max_size)
    if size < MIN_PARTY_SIZE or size > MAX_PARTY_SIZE:
        raise PartyError("invalid_max_size", f"max_size must be {MIN_PARTY_SIZE}..{MAX_PARTY_SIZE}")
    if int(seals) < 0:
        raise PartyError("invalid_seals", "seals must be >= 0")
    return CellParty(max_size=size, seals=int(seals), notes=str(notes or ""))


def _require_slot(slot: str) -> str:
    if slot not in FORMATION_SLOTS:
        raise PartyError("invalid_formation", f"formation_slot must be one of {FORMATION_SLOTS}")
    return slot


def _require_member(party: CellParty, member_id: str) -> PartyMember:
    member = party.member_by_id(member_id)
    if member is None:
        raise PartyError("unknown_member", f"no party member {member_id}")
    return member


def add_member(party: CellParty, member: PartyMember | dict, formation_slot: str | None = None) -> dict:
    if isinstance(member, dict):
        member = PartyMember.from_dict(member)
    if not member.id:
        raise PartyError("invalid_member", "member id is required")
    if party.member_by_id(member.id) is not None:
        raise PartyError("duplicate_member", f"member {member.id} is already on the roster")
    if len(party.members) >= party.max_size:
        raise PartyError("party_full", f"party is full ({party.max_size})")
    slot = formation_slot or member.formation_slot or "mid"
    member.formation_slot = _require_slot(slot)
    if not member.name:
        member.name = member.snapshot.name
    if not member.snapshot.name:
        member.snapshot.name = member.name
    party.members.append(member)
    if not party.leader_id:
        party.leader_id = member.id
    return {"ok": True, "member_id": member.id, "leader_id": party.leader_id, "size": len(party.members)}


def remove_member(party: CellParty, member_id: str) -> dict:
    index = party.index_of(member_id)
    if index < 0:
        raise PartyError("unknown_member", f"no party member {member_id}")
    party.members.pop(index)
    reassigned = False
    if party.leader_id == member_id:
        party.leader_id = party.members[0].id if party.members else None
        reassigned = True
    return {
        "ok": True,
        "removed_id": member_id,
        "leader_id": party.leader_id,
        "leader_reassigned": reassigned,
        "size": len(party.members),
    }


def set_leader(party: CellParty, member_id: str) -> dict:
    _require_member(party, member_id)
    party.leader_id = member_id
    return {"ok": True, "leader_id": party.leader_id}


def set_formation(party: CellParty, member_id: str, formation_slot: str) -> dict:
    member = _require_member(party, member_id)
    member.formation_slot = _require_slot(formation_slot)
    return {"ok": True, "member_id": member_id, "formation_slot": member.formation_slot}


def swap_order(party: CellParty, index_a: int, index_b: int) -> dict:
    size = len(party.members)
    if not (0 <= int(index_a) < size and 0 <= int(index_b) < size):
        raise PartyError("invalid_index", "swap indices must be on the roster")
    index_a, index_b = int(index_a), int(index_b)
    party.members[index_a], party.members[index_b] = party.members[index_b], party.members[index_a]
    return {"ok": True, "order": [member.id for member in party.members]}


def add_seals(party: CellParty, amount: int) -> dict:
    if int(amount) < 0:
        raise PartyError("invalid_seals", "cannot add a negative seal amount")
    party.seals += int(amount)
    return {"ok": True, "seals": party.seals, "delta": int(amount)}


def spend_seals(party: CellParty, amount: int) -> dict:
    if int(amount) < 0:
        raise PartyError("invalid_seals", "cannot spend a negative seal amount")
    if party.seals < int(amount):
        raise PartyError("insufficient_seals", "not enough seals")
    party.seals -= int(amount)
    return {"ok": True, "seals": party.seals, "delta": -int(amount)}


def _inventory_of(party: CellParty, holder: str | None) -> list:
    if holder in (None, "", "stash"):
        return party.shared_stash
    return _require_member(party, holder).snapshot.inventory


def transfer_stash_item(party: CellParty, item_id: str, from_holder: str | None = "stash",
                        to_holder: str | None = None) -> dict:
    if not item_id:
        raise PartyError("invalid_item", "item id is required")
    if to_holder is None:
        raise PartyError("invalid_holder", "destination holder is required")
    source = _inventory_of(party, from_holder)
    dest = _inventory_of(party, to_holder)
    if item_id not in source:
        raise PartyError("missing_item", f"{item_id} is not held by {from_holder or 'stash'}")
    source.remove(item_id)
    dest.append(item_id)
    return {
        "ok": True,
        "item_id": item_id,
        "from_holder": from_holder or "stash",
        "to_holder": to_holder,
        "shared_stash": list(party.shared_stash),
    }


def _assistant_count(qualified_assistants) -> int:
    if qualified_assistants is None:
        return 0
    if isinstance(qualified_assistants, int):
        return max(0, qualified_assistants)
    return len(list(qualified_assistants))


def _test_outcome(roll: int, target: int) -> dict:
    result = resolve_test(int(roll), int(target))
    return {
        "roll": result.roll,
        "target": result.target,
        "success": result.success,
        "critical_success": result.critical_success,
        "critical_failure": result.critical_failure,
        "degrees_of_success": result.degrees_of_success,
        "degrees_of_failure": result.degrees_of_failure,
    }


def resolve_assisted_test(lead_target: int, roll: int, qualified_assistants=None, modifier: int = 0) -> dict:
    counted = min(ASSIST_CAP, _assistant_count(qualified_assistants))
    assist_bonus = min(ASSIST_BONUS_MAX, counted * ASSIST_BONUS_PER)
    target = int(lead_target) + int(modifier) + assist_bonus
    outcome = _test_outcome(roll, target)
    outcome.update({
        "lead_target": int(lead_target),
        "modifier": int(modifier),
        "assist_bonus": assist_bonus,
        "assistants_counted": counted,
    })
    return outcome


def resolve_group_test(member_targets, rolls, modifier: int = 0) -> dict:
    targets = list(member_targets)
    roll_list = list(rolls)
    if len(targets) != len(roll_list):
        raise PartyError("mismatched_rolls", "each member needs a target and a roll")
    if not targets:
        raise PartyError("empty_group", "group test needs at least one member")
    members = []
    pass_count = 0
    net_degrees = 0
    for index, (target, roll) in enumerate(zip(targets, roll_list)):
        outcome = _test_outcome(roll, int(target) + int(modifier))
        outcome["index"] = index
        members.append(outcome)
        if outcome["success"]:
            pass_count += 1
        net_degrees += outcome["degrees_of_success"] - outcome["degrees_of_failure"]
    required = math.ceil(len(targets) / 2)
    return {
        "success": pass_count >= required,
        "pass_count": pass_count,
        "required_count": required,
        "member_count": len(targets),
        "net_degrees": net_degrees,
        "modifier": int(modifier),
        "members": members,
    }


def apply_rest(party: CellParty, kind: str, tending_success: bool = False) -> dict:
    if kind not in REST_KINDS:
        raise PartyError("invalid_rest", "rest kind must be short or long")
    tending = bool(tending_success) or ("tending_success" in party.flags)
    results = []
    for member in party.members:
        if not member.active:
            continue
        snap = member.snapshot
        before = {
            "fatigue": snap.fatigue,
            "wounds": snap.wounds,
            "fate_current": snap.fate_current,
            "fate_max": snap.fate_max,
        }
        healed = 0
        if kind == "short":
            snap.fatigue = max(0, int(snap.fatigue) - 1)
        else:
            snap.fatigue = 0
            if snap.lightly_wounded:
                heal = 2 if tending else 1
                new_wounds = min(snap.max_wounds, snap.wounds + heal)
                healed = new_wounds - snap.wounds
                snap.wounds = new_wounds
            snap.fate_current = snap.fate_max
        results.append({
            "member_id": member.id,
            "fatigue_before": before["fatigue"],
            "fatigue": snap.fatigue,
            "wounds_before": before["wounds"],
            "wounds": snap.wounds,
            "healed": healed,
            "fate_current_before": before["fate_current"],
            "fate_current": snap.fate_current,
            "fate_max": snap.fate_max,
        })
    return {
        "ok": True,
        "kind": kind,
        "tending_success": tending,
        "members": results,
    }
