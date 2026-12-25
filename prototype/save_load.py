"""Versioned save/load serialization for Lanternfall campaigns.

Python is the reference implementation. C# SaveLoad.cs must match these
APIs and the fixtures in tests/party_save_parity_fixtures.json.
"""
from __future__ import annotations

import hashlib
import json
import os
import re
import tempfile
from pathlib import Path

from .party import CellParty, MemberSnapshot, PartyMember

CURRENT_SCHEMA_VERSION = 2
MAX_RNG_CALLS = 250_000
MAX_RNG_STATE = 0xFFFFFFFF
SLOT_NAME_RE = re.compile(r"^[a-zA-Z0-9_-]{1,48}\Z")
REQUIRED_ENVELOPE_FIELDS = (
    "schema_version",
    "campaign_id",
    "slot_name",
    "saved_at_utc",
    "checksum",
    "payload",
)
REQUIRED_PAYLOAD_FIELDS = (
    "party",
    "investigation_state",
    "world_flags",
    "encounter_log",
    "campaign",
    "shell",
)


class SaveLoadError(ValueError):
    """Structured save/load failure."""

    def __init__(self, code: str, message: str, field: str | None = None):
        super().__init__(message)
        self.code = code
        self.message = message
        self.field = field

    def to_dict(self) -> dict:
        payload = {"ok": False, "code": self.code, "error": self.message}
        if self.field:
            payload["field"] = self.field
        return payload


def _canonicalize(value):
    if value is None or isinstance(value, (str, bool)):
        return value
    if isinstance(value, int) and not isinstance(value, bool):
        return int(value)
    if isinstance(value, float):
        raise SaveLoadError("invalid_payload", "canonical payload numbers must be integers")
    if isinstance(value, dict):
        return {str(key): _canonicalize(value[key]) for key in value}
    if isinstance(value, (list, tuple)):
        return [_canonicalize(item) for item in value]
    raise SaveLoadError("invalid_payload", f"unsupported canonical value type {type(value).__name__}")


def canonical_json(value) -> str:
    """Deterministic JSON: sorted keys, no extra whitespace, UTF-8 text."""
    return json.dumps(
        _canonicalize(value),
        sort_keys=True,
        separators=(",", ":"),
        ensure_ascii=False,
    )


def payload_checksum(payload) -> str:
    encoded = canonical_json(payload).encode("utf-8")
    return hashlib.sha256(encoded).hexdigest()


def default_investigation_state() -> dict:
    return {
        "subtlety": 50,
        "influence": {},
        "clues": [],
        "leads": [],
        "heat_events": [],
        "heat": 0,
        "clock": 0,
        "case_id": "",
        "conclusion_lead_id": "",
        "required_lead_ids": [],
    }


def _slug_id(name: str, index: int) -> str:
    slug = "".join(ch.lower() if ch.isalnum() else "_" for ch in str(name or "")).strip("_")
    return slug or f"member_{index + 1}"


def _legacy_member(entry, index: int) -> dict:
    if isinstance(entry, dict) and entry.get("id") and entry.get("snapshot"):
        return PartyMember.from_dict(entry).to_dict()
    snapshot_src = entry.get("snapshot") if isinstance(entry, dict) and "snapshot" in entry else entry
    snapshot = MemberSnapshot.from_dict(snapshot_src if isinstance(snapshot_src, dict) else {})
    member_id = ""
    if isinstance(entry, dict):
        member_id = str(entry.get("id") or "")
    if not member_id:
        member_id = _slug_id(snapshot.name, index)
    return PartyMember(
        id=member_id,
        name=snapshot.name or member_id,
        role=str((entry or {}).get("role") or "acolyte") if isinstance(entry, dict) else "acolyte",
        formation_slot=str((entry or {}).get("formation_slot") or "mid") if isinstance(entry, dict) else "mid",
        active=bool((entry or {}).get("active", True)) if isinstance(entry, dict) else True,
        snapshot=snapshot,
    ).to_dict()


def _migrate_v0_to_v1(data: dict) -> dict:
    source = dict(data)
    payload_src = source.get("payload") if isinstance(source.get("payload"), dict) else {}
    characters = (
        source.get("characters")
        or source.get("party")
        or payload_src.get("characters")
        or payload_src.get("party")
        or []
    )
    if isinstance(characters, dict) and "members" in characters:
        party = CellParty.from_dict(characters)
    else:
        if not isinstance(characters, list):
            raise SaveLoadError("missing_field", "legacy save needs a characters or party list", "characters")
        members = [_legacy_member(entry, index) for index, entry in enumerate(characters)]
        seals = source.get("currency", source.get("seals", payload_src.get("seals", 0)))
        party = CellParty.from_dict({
            "max_size": source.get("max_size", max(4, len(members) or 4)),
            "members": members,
            "leader_id": source.get("leader_id") or (members[0]["id"] if members else None),
            "seals": int(seals or 0),
            "shared_stash": source.get("shared_stash") or payload_src.get("shared_stash") or [],
            "notes": source.get("notes") or "",
            "flags": source.get("flags") or [],
        })
        if party.max_size < len(party.members):
            party.max_size = min(6, max(len(party.members), 1))
    investigation = (
        source.get("investigation_state")
        or payload_src.get("investigation_state")
        or default_investigation_state()
    )
    if isinstance(investigation, dict):
        merged = default_investigation_state()
        merged.update(investigation)
        investigation = merged
    world_flags = source.get("world_flags") or payload_src.get("world_flags") or source.get("flags") or []
    encounter_log = source.get("encounter_log") or payload_src.get("encounter_log") or []
    campaign_id = str(source.get("campaign_id") or payload_src.get("campaign_id") or "legacy")
    slot_name = str(source.get("slot_name") or "legacy")
    saved_at = str(source.get("saved_at_utc") or "1970-01-01T00:00:00Z")
    migrated_payload = {
        "party": party.to_dict(),
        "investigation_state": investigation,
        "world_flags": list(world_flags),
        "encounter_log": list(encounter_log),
    }
    return {
        "schema_version": 1,
        "campaign_id": campaign_id,
        "slot_name": slot_name,
        "saved_at_utc": saved_at,
        "checksum": payload_checksum(migrated_payload),
        "payload": migrated_payload,
        "migrated_from": 0,
    }


def _as_object(value, fallback=None):
    if isinstance(value, dict):
        return dict(value)
    return {} if fallback is None else fallback


def _lift_v1_stash(encounter_log):
    remaining = []
    campaign = None
    shell = None
    for entry in encounter_log or []:
        if isinstance(entry, dict) and campaign is None and "campaign_id" in entry and "shell_screen" not in entry:
            campaign = dict(entry)
            continue
        if isinstance(entry, dict) and shell is None and "shell_screen" in entry:
            shell = dict(entry)
            continue
        remaining.append(entry)
    return remaining, campaign or {}, shell or {}


def _migrate_v1_to_v2(data: dict) -> dict:
    source = dict(data)
    if "payload" not in source or not isinstance(source.get("payload"), dict):
        raise SaveLoadError("missing_field", "missing required field payload", "payload")
    payload_src = source["payload"]
    encounter_log = payload_src.get("encounter_log") or source.get("encounter_log") or []
    remaining, lifted_campaign, lifted_shell = _lift_v1_stash(encounter_log)
    campaign = _as_object(payload_src.get("campaign"), lifted_campaign) if payload_src.get("campaign") else lifted_campaign
    shell = _as_object(payload_src.get("shell"), lifted_shell) if payload_src.get("shell") else lifted_shell
    migrated_payload = {
        "party": payload_src.get("party") or {},
        "investigation_state": payload_src.get("investigation_state") or default_investigation_state(),
        "world_flags": list(payload_src.get("world_flags") or []),
        "encounter_log": remaining,
        "campaign": campaign,
        "shell": shell,
    }
    return {
        "schema_version": CURRENT_SCHEMA_VERSION,
        "campaign_id": str(source.get("campaign_id") or payload_src.get("campaign_id") or "legacy"),
        "slot_name": str(source.get("slot_name") or "legacy"),
        "saved_at_utc": str(source.get("saved_at_utc") or "1970-01-01T00:00:00Z"),
        "checksum": payload_checksum(migrated_payload),
        "payload": migrated_payload,
        "migrated_from": int(source.get("migrated_from") or 1),
    }


def _verify_legacy_checksum(data: dict) -> None:
    # Stored v1 saves were always written with a checksum, so a missing or
    # empty one means the file is damaged. Only an in-memory v0 hop skips this.
    stored = data.get("checksum")
    if "checksum" not in data or stored is None or stored == "":
        raise SaveLoadError("missing_field", "missing required field checksum", "checksum")
    payload = data.get("payload")
    if not isinstance(payload, dict):
        raise SaveLoadError("missing_field", "missing required field payload", "payload")
    expected = payload_checksum(payload)
    actual = str(data.get("checksum") or "")
    if actual != expected:
        raise SaveLoadError("checksum_mismatch", "save checksum does not match payload")


def migrate_save_data(data) -> dict:
    if isinstance(data, str):
        try:
            data = json.loads(data)
        except json.JSONDecodeError as exc:
            raise SaveLoadError("malformed_json", f"save text is not valid JSON: {exc}") from exc
    if not isinstance(data, dict):
        raise SaveLoadError("malformed_json", "save data must be a JSON object")
    version = data.get("schema_version", 0)
    try:
        version = int(version)
    except (TypeError, ValueError) as exc:
        raise SaveLoadError("unsupported_schema", "schema_version must be an integer") from exc
    if version > CURRENT_SCHEMA_VERSION:
        raise SaveLoadError("unsupported_schema", f"schema version {version} is newer than {CURRENT_SCHEMA_VERSION}")
    if version == CURRENT_SCHEMA_VERSION:
        return dict(data)
    was_migrated_from_v0 = False
    if version <= 0:
        data = _migrate_v0_to_v1(data)
        version = 1
        was_migrated_from_v0 = True
    if version == 1:
        # Only an in-memory v0 hop may skip checksum verification. A stored
        # migrated_from key on disk is untrusted and cannot bypass it.
        if not was_migrated_from_v0:
            _verify_legacy_checksum(data)
        return _migrate_v1_to_v2(data)
    raise SaveLoadError("unsupported_schema", f"no migration path from schema version {version}")


def _require_fields(payload: dict, fields, prefix: str = "") -> None:
    for field in fields:
        if field not in payload:
            name = f"{prefix}{field}" if not prefix else f"{prefix}.{field}"
            raise SaveLoadError("missing_field", f"missing required field {name}", name)


def default_campaign_section() -> dict:
    return {}


def default_shell_section() -> dict:
    return {}


def _normalize_payload(payload: dict) -> dict:
    normalized = dict(payload)
    if "campaign" not in normalized or not isinstance(normalized.get("campaign"), dict):
        normalized["campaign"] = default_campaign_section()
    if "shell" not in normalized or not isinstance(normalized.get("shell"), dict):
        normalized["shell"] = default_shell_section()
    return normalized


def build_payload(party, investigation_state=None, world_flags=None, encounter_log=None,
                  campaign=None, shell=None) -> dict:
    if isinstance(party, CellParty):
        party_dict = party.to_dict()
    elif isinstance(party, dict):
        party_dict = CellParty.from_dict(party).to_dict()
    else:
        raise SaveLoadError("invalid_payload", "party must be a CellParty or dict")
    investigation = default_investigation_state()
    if investigation_state:
        investigation.update(dict(investigation_state))
    return {
        "party": party_dict,
        "investigation_state": investigation,
        "world_flags": list(world_flags or []),
        "encounter_log": list(encounter_log or []),
        "campaign": dict(campaign or default_campaign_section()),
        "shell": dict(shell or default_shell_section()),
    }


def serialize_save(campaign_id: str, slot_name: str, saved_at_utc: str, payload=None, *,
                   party=None, investigation_state=None, world_flags=None, encounter_log=None,
                   campaign=None, shell=None) -> dict:
    if payload is None:
        payload = build_payload(party, investigation_state, world_flags, encounter_log, campaign, shell)
    elif not isinstance(payload, dict):
        raise SaveLoadError("invalid_payload", "payload must be an object")
    payload = _normalize_payload(payload)
    _require_fields(payload, REQUIRED_PAYLOAD_FIELDS)
    envelope = {
        "schema_version": CURRENT_SCHEMA_VERSION,
        "campaign_id": str(campaign_id),
        "slot_name": str(slot_name),
        "saved_at_utc": str(saved_at_utc),
        "checksum": payload_checksum(payload),
        "payload": _canonicalize(payload),
    }
    return envelope


def serialize_save_text(campaign_id: str, slot_name: str, saved_at_utc: str, payload=None, **kwargs) -> str:
    return canonical_json(serialize_save(campaign_id, slot_name, saved_at_utc, payload, **kwargs))


def deserialize_save(data) -> dict:
    if isinstance(data, (bytes, bytearray)):
        data = data.decode("utf-8")
    if isinstance(data, str):
        try:
            parsed = json.loads(data)
        except json.JSONDecodeError as exc:
            raise SaveLoadError("malformed_json", f"save text is not valid JSON: {exc}") from exc
    else:
        parsed = data
    if not isinstance(parsed, dict):
        raise SaveLoadError("malformed_json", "save data must be a JSON object")
    migrated = migrate_save_data(parsed)
    _require_fields(migrated, REQUIRED_ENVELOPE_FIELDS)
    payload = migrated["payload"]
    if not isinstance(payload, dict):
        raise SaveLoadError("missing_field", "payload must be an object", "payload")
    _require_fields(payload, REQUIRED_PAYLOAD_FIELDS, "payload")
    expected = payload_checksum(payload)
    actual = str(migrated.get("checksum") or "")
    if actual != expected:
        raise SaveLoadError("checksum_mismatch", "save checksum does not match payload")
    party = CellParty.from_dict(payload["party"])
    _validate_party_ranges(party)
    _validate_encounter_log(payload.get("encounter_log") or [])
    campaign = payload.get("campaign")
    shell = payload.get("shell")
    if not isinstance(campaign, dict):
        raise SaveLoadError("missing_field", "payload.campaign must be an object", "payload.campaign")
    if not isinstance(shell, dict):
        raise SaveLoadError("missing_field", "payload.shell must be an object", "payload.shell")
    _validate_shell_rng(shell)
    return {
        "schema_version": int(migrated["schema_version"]),
        "campaign_id": str(migrated["campaign_id"]),
        "slot_name": str(migrated["slot_name"]),
        "saved_at_utc": str(migrated["saved_at_utc"]),
        "checksum": expected,
        "payload": {
            "party": party.to_dict(),
            "investigation_state": dict(payload["investigation_state"]),
            "world_flags": list(payload["world_flags"]),
            "encounter_log": list(payload["encounter_log"]),
            "campaign": dict(campaign),
            "shell": dict(shell),
        },
        "party": party,
    }


def _validate_party_ranges(party: CellParty) -> None:
    from .party import MAX_PARTY_SIZE, MIN_PARTY_SIZE
    if party.max_size < MIN_PARTY_SIZE or party.max_size > MAX_PARTY_SIZE:
        raise SaveLoadError("invalid_party", f"max_size must be {MIN_PARTY_SIZE}..{MAX_PARTY_SIZE}", "payload.party.max_size")
    if len(party.members) < 1 or len(party.members) > MAX_PARTY_SIZE:
        raise SaveLoadError("invalid_party", f"party size must be 1..{MAX_PARTY_SIZE}", "payload.party.members")
    if int(party.seals) < 0:
        raise SaveLoadError("invalid_party", "seals must be >= 0", "payload.party.seals")
    for member in party.members:
        snap = member.snapshot
        if int(snap.crowns) < 0:
            raise SaveLoadError("invalid_party", "crowns must be >= 0", "payload.party.members.snapshot.crowns")
        if int(snap.max_wounds) < 1 or int(snap.max_wounds) > 100:
            raise SaveLoadError("invalid_party", "max_wounds must be 1..100", "payload.party.members.snapshot.max_wounds")
        if int(snap.wounds) < 0 or int(snap.wounds) > int(snap.max_wounds):
            raise SaveLoadError("invalid_party", "wounds must be 0..max_wounds", "payload.party.members.snapshot.wounds")
        if int(snap.influence) < 0 or int(snap.influence) > 100:
            raise SaveLoadError("invalid_party", "influence must be 0..100", "payload.party.members.snapshot.influence")
        for key, value in dict(snap.characteristics or {}).items():
            if int(value) < 1 or int(value) > 100:
                raise SaveLoadError("invalid_party", "characteristics must be 1..100", "payload.party.members.snapshot.characteristics")
        if int(getattr(snap, "corruption", 0) or 0) < 0 or int(getattr(snap, "corruption", 0) or 0) > 100:
            raise SaveLoadError("invalid_party", "corruption must be 0..100", "payload.party.members.snapshot.corruption")
        if int(getattr(snap, "insanity", 0) or 0) < 0 or int(getattr(snap, "insanity", 0) or 0) > 100:
            raise SaveLoadError("invalid_party", "insanity must be 0..100", "payload.party.members.snapshot.insanity")
        fate_max = int(getattr(snap, "fate_max", 2) or 0)
        fate_current = int(getattr(snap, "fate_current", 0) or 0)
        if fate_max < 0 or fate_max > 20 or fate_current < 0 or fate_current > fate_max:
            raise SaveLoadError("invalid_party", "fate values are out of range", "payload.party.members.snapshot.fate_current")
        if int(getattr(snap, "xp", 0) or 0) < 0 or int(getattr(snap, "xp_total", 0) or 0) < 0 or int(getattr(snap, "xp_spent", 0) or 0) < 0:
            raise SaveLoadError("invalid_party", "xp values must be >= 0", "payload.party.members.snapshot.xp")
        rank = int(getattr(snap, "career_rank", 1) or 1)
        if rank < 1 or rank > 20:
            raise SaveLoadError("invalid_party", "career_rank must be 1..20", "payload.party.members.snapshot.career_rank")
        if not str(member.id or "").strip():
            raise SaveLoadError("invalid_party", "member id is required", "payload.party.members.id")
    if party.leader_id and party.member_by_id(party.leader_id) is None:
        raise SaveLoadError("invalid_party", "leader_id must name a roster member", "payload.party.leader_id")
    ids = [member.id for member in party.members]
    if len(ids) != len(set(ids)):
        raise SaveLoadError("invalid_party", "member ids must be unique", "payload.party.members.id")


def _validate_encounter_log(encounter_log) -> None:
    for entry in encounter_log:
        if not isinstance(entry, dict) or "rng_calls" not in entry:
            continue
        try:
            calls = int(entry.get("rng_calls") or 0)
        except (TypeError, ValueError) as exc:
            raise SaveLoadError("invalid_save", "rng_calls must be an integer", "payload.encounter_log.rng_calls") from exc
        if calls < 0 or calls > MAX_RNG_CALLS:
            raise SaveLoadError("invalid_save", f"rng_calls must be 0..{MAX_RNG_CALLS}", "payload.encounter_log.rng_calls")


def _validate_shell_rng(shell: dict) -> None:
    if "rng_calls" in shell:
        try:
            calls = int(shell.get("rng_calls") or 0)
        except (TypeError, ValueError) as exc:
            raise SaveLoadError("invalid_save", "rng_calls must be an integer", "payload.shell.rng_calls") from exc
        if calls < 0 or calls > MAX_RNG_CALLS:
            raise SaveLoadError("invalid_save", f"rng_calls must be 0..{MAX_RNG_CALLS}", "payload.shell.rng_calls")
    if "rng_state" in shell:
        try:
            state = int(shell.get("rng_state") or 0)
        except (TypeError, ValueError) as exc:
            raise SaveLoadError("invalid_save", "rng_state must be an integer", "payload.shell.rng_state") from exc
        if state < 0 or state > MAX_RNG_STATE:
            raise SaveLoadError("invalid_save", f"rng_state must be 0..{MAX_RNG_STATE}", "payload.shell.rng_state")


def validate_slot_name(slot_name: str) -> str:
    name = str(slot_name or "")
    if not SLOT_NAME_RE.fullmatch(name):
        raise SaveLoadError("invalid_slot", "slot name must match ^[a-zA-Z0-9_-]{1,48}$", "slot_name")
    return name


def _slot_path(directory, slot_name: str) -> Path:
    slot = validate_slot_name(slot_name)
    root = Path(directory).resolve()
    path = (root / f"{slot}.json").resolve()
    if path.parent != root:
        raise SaveLoadError("invalid_slot", "slot path escaped the save directory", "slot_name")
    return path


def _fail(exc: Exception) -> dict:
    if isinstance(exc, SaveLoadError):
        return exc.to_dict()
    return {"ok": False, "code": "io_error", "error": str(exc)}


def save_slot(directory, slot_name: str, envelope) -> dict:
    try:
        path = _slot_path(directory, slot_name)
        Path(directory).mkdir(parents=True, exist_ok=True)
        loaded = deserialize_save(envelope)
        checksum = payload_checksum(loaded["payload"])
        text = canonical_json({
            "schema_version": loaded["schema_version"],
            "campaign_id": loaded["campaign_id"],
            "slot_name": slot_name,
            "saved_at_utc": loaded["saved_at_utc"],
            "checksum": checksum,
            "payload": loaded["payload"],
        })
        fd, tmp_name = tempfile.mkstemp(prefix=f".{slot_name}.", suffix=".tmp", dir=str(Path(directory)))
        try:
            with os.fdopen(fd, "w", encoding="utf-8", newline="\n") as handle:
                handle.write(text)
                handle.flush()
                os.fsync(handle.fileno())
            os.replace(tmp_name, path)
        except Exception:
            try:
                os.unlink(tmp_name)
            except OSError:
                pass
            raise
        return {"ok": True, "slot_name": slot_name, "path": str(path), "checksum": checksum}
    except Exception as exc:
        return _fail(exc)


def load_slot(directory, slot_name: str) -> dict:
    try:
        path = _slot_path(directory, slot_name)
        if not path.is_file():
            return {"ok": False, "code": "missing_slot", "error": f"slot {slot_name} does not exist"}
        text = path.read_text(encoding="utf-8")
        loaded = deserialize_save(text)
        loaded["ok"] = True
        loaded["path"] = str(path)
        return loaded
    except Exception as exc:
        return _fail(exc)


def list_slots(directory) -> dict:
    try:
        root = Path(directory)
        if not root.exists():
            return {"ok": True, "slots": []}
        slots = []
        for path in sorted(root.glob("*.json")):
            name = path.stem
            if not SLOT_NAME_RE.fullmatch(name):
                continue
            slots.append(name)
        return {"ok": True, "slots": slots}
    except Exception as exc:
        return _fail(exc)


def delete_slot(directory, slot_name: str) -> dict:
    try:
        path = _slot_path(directory, slot_name)
        if not path.is_file():
            return {"ok": False, "code": "missing_slot", "error": f"slot {slot_name} does not exist"}
        path.unlink()
        return {"ok": True, "slot_name": slot_name}
    except Exception as exc:
        return _fail(exc)


# Re-export party constructor for callers that build a save from a blank cell.
__all__ = [
    "CURRENT_SCHEMA_VERSION",
    "MAX_RNG_CALLS",
    "MAX_RNG_STATE",
    "SaveLoadError",
    "default_investigation_state",
    "default_campaign_section",
    "default_shell_section",
    "build_payload",
    "canonical_json",
    "payload_checksum",
    "migrate_save_data",
    "serialize_save",
    "serialize_save_text",
    "deserialize_save",
    "save_slot",
    "load_slot",
    "list_slots",
    "delete_slot",
    "validate_slot_name",
]
