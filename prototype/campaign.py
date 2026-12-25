"""Three-case campaign arc runner for Lanternfall.

Python is the reference implementation. C# Campaign.cs must match these
APIs and the fixtures in tests/campaign_parity_fixtures.json.

This module loads campaign JSON on its own. Case graphs stay in
prototype.case_engine; between-case hubs stay in prototype.downtime.
"""
from __future__ import annotations

import copy
import json
import pathlib
from dataclasses import dataclass, field

from .bestiary import load_bestiary
from .case_engine import (
    apply_choice,
    export_case_progress,
    import_case_progress,
    load_case,
    start_case,
    validate_case_against_bestiary,
)
from .corruption import gain_corruption, reduce_corruption
from .data_loader import load_all
from .downtime import (
    CampaignHubState,
    adjust_faction_standing,
    assign_downtime_action,
    create_hub,
    deserialize_hub,
    load_downtime,
    resolve_downtime_cycle,
    serialize_hub,
)
from .insanity import gain_insanity, reduce_insanity
from .party import CellParty, MemberSnapshot
from .progression import award_xp
from .rng import fnv1a32, lcg_next, range_inclusive

CHAPTER_TYPES = ("case", "downtime", "epilogue")
PHASES = ("case", "downtime", "epilogue", "complete")
EXPECTED_CHAPTER_TYPES = ("case", "downtime", "case", "downtime", "case", "epilogue")
SUBTLETY_MIN = 0
SUBTLETY_MAX = 100
INFLUENCE_MIN = 0
INFLUENCE_MAX = 100
HEAT_MIN = 0
HEAT_MAX = 20
METER_MIN = 0
METER_MAX = 100
SEALS_MIN = 0
FACTION_IDS = (
    "lanternate_curia",
    "dock_guilds",
    "cinder_parishes",
    "ash_brokers",
    "hollow_watchers",
)


class CampaignError(ValueError):
    """Structured campaign-load, chapter, or progress failure."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


def default_data_dir() -> pathlib.Path:
    return pathlib.Path(__file__).resolve().parents[1] / "data"


def _require(condition, code, message):
    if not condition:
        raise CampaignError(code, message)


def _as_int(value, code, message):
    if isinstance(value, bool) or not isinstance(value, int):
        raise CampaignError(code, message)
    return value


def _as_str(value, code, message):
    _require(isinstance(value, str) and value.strip(), code, message)
    return value


def _current_case_id(value):
    if value is None:
        return None
    _require(isinstance(value, str), "invalid_progress", "current_case_id must be a string")
    return value


def _as_str_list(value, code, message):
    if value is None:
        return []
    _require(isinstance(value, list), code, message)
    out = []
    for item in value:
        _require(isinstance(item, str) and item.strip(), code, message)
        out.append(item)
    return out


def _clamp(value, lo, hi):
    return max(lo, min(hi, int(value)))


def _add_unique(items: list, values):
    for value in values or []:
        if value not in items:
            items.append(value)


@dataclass
class CampaignRunState:
    campaign_id: str
    chapter_index: int = 0
    phase: str = "case"
    current_case_id: str | None = None
    case_state: object | None = None
    completed_endings: list = field(default_factory=list)
    campaign_flags: list = field(default_factory=list)
    faction_standing_deltas: dict = field(default_factory=dict)
    hub: CampaignHubState | None = None
    corruption_total: int = 0
    insanity_total: int = 0
    seals: int = 0
    epilogue: dict | None = None
    completed: bool = False
    step_log: list = field(default_factory=list)

    def to_dict(self) -> dict:
        return export_campaign_progress(self)


def _ending_ids(case_def: dict) -> list[str]:
    return [scene_id for scene_id, scene in case_def["scenes"].items() if scene.get("ending")]


def _case_path(data_dir: pathlib.Path, case_path: str) -> pathlib.Path:
    target = pathlib.Path(case_path)
    if target.is_absolute():
        return target
    return data_dir / case_path


def _validate_modifiers(modifiers, case_ids, path):
    if modifiers is None:
        return
    _require(isinstance(modifiers, dict), "invalid_modifiers", f"{path} must be an object")
    for next_case, blob in modifiers.items():
        _require(next_case in case_ids, "invalid_modifiers", f"{path} names unknown case {next_case!r}")
        _require(isinstance(blob, dict), "invalid_modifiers", f"{path}.{next_case} must be an object")
        _as_str_list(blob.get("bonus_clues"), "invalid_modifiers", f"{path}.{next_case}.bonus_clues must be a string list")
        _as_str_list(blob.get("add_flags"), "invalid_modifiers", f"{path}.{next_case}.add_flags must be a string list")
        if "subtlety_shift" in blob:
            _as_int(blob["subtlety_shift"], "invalid_modifiers", f"{path}.{next_case}.subtlety_shift must be an integer")
        if "influence_stipend" in blob:
            stipend = _as_int(blob["influence_stipend"], "invalid_modifiers",
                              f"{path}.{next_case}.influence_stipend must be an integer")
            _require(stipend >= 0, "invalid_modifiers", f"{path}.{next_case}.influence_stipend must be >= 0")


def _validate_requires(requires, case_endings, path):
    _require(isinstance(requires, dict), "invalid_epilogue", f"{path} must be an object")
    endings = requires.get("endings")
    if endings is not None:
        _require(isinstance(endings, dict), "invalid_epilogue", f"{path}.endings must be an object")
        for case_id, ending_id in endings.items():
            _require(case_id in case_endings, "invalid_epilogue", f"{path} names unknown case {case_id!r}")
            _require(ending_id in case_endings[case_id], "invalid_epilogue",
                     f"{path} names unknown ending {ending_id!r}")
    forbid = requires.get("forbid_endings")
    if forbid is not None:
        _require(isinstance(forbid, dict), "invalid_epilogue", f"{path}.forbid_endings must be an object")
        for case_id, ending_id in forbid.items():
            _require(case_id in case_endings, "invalid_epilogue", f"{path} names unknown case {case_id!r}")
            _require(ending_id in case_endings[case_id], "invalid_epilogue",
                     f"{path} names unknown ending {ending_id!r}")
    standing = requires.get("min_standing")
    if standing is not None:
        _require(isinstance(standing, dict), "invalid_epilogue", f"{path}.min_standing must be an object")
        for faction_id, value in standing.items():
            _require(faction_id in FACTION_IDS, "invalid_epilogue", f"{path} names unknown faction {faction_id!r}")
            _as_int(value, "invalid_epilogue", f"{path}.min_standing.{faction_id} must be an integer")
    for key in (
        "min_subtlety", "max_subtlety", "min_cell_corruption", "max_cell_corruption",
        "min_cell_insanity", "max_cell_insanity",
    ):
        if key in requires:
            _as_int(requires[key], "invalid_epilogue", f"{path}.{key} must be an integer")


def validate_campaign(payload: dict, data_dir=None, bestiary=None) -> dict:
    """Raise CampaignError on the first schema, chapter, or case problem."""
    _require(isinstance(payload, dict), "invalid_payload", "campaign file must be an object")
    _as_str(payload.get("id"), "missing_id", "campaign needs an id")
    _as_str(payload.get("title"), "missing_title", "campaign needs a title")
    chapters = payload.get("chapters")
    _require(isinstance(chapters, list) and chapters, "invalid_chapters", "chapters must be a non-empty list")
    _require(len(chapters) == len(EXPECTED_CHAPTER_TYPES), "invalid_chapters",
             "campaign must chain case, downtime, case, downtime, case, epilogue")
    root = pathlib.Path(data_dir) if data_dir else default_data_dir()
    catalog = bestiary if bestiary is not None else load_bestiary(root / "bestiary.json")
    seen_chapters = set()
    case_ids = []
    case_endings = {}
    loaded_cases = {}
    for index, chapter in enumerate(chapters):
        _require(isinstance(chapter, dict), "invalid_chapter", f"chapter {index} must be an object")
        chapter_id = _as_str(chapter.get("id"), "missing_chapter_id", f"chapter {index} needs an id")
        _require(chapter_id not in seen_chapters, "duplicate_chapter", f"duplicate chapter id {chapter_id!r}")
        seen_chapters.add(chapter_id)
        chapter_type = _as_str(chapter.get("type"), "missing_chapter_type", f"chapter {chapter_id!r} needs a type")
        _require(chapter_type in CHAPTER_TYPES, "invalid_chapter_type",
                 f"chapter {chapter_id!r} type must be one of {CHAPTER_TYPES}")
        _require(chapter_type == EXPECTED_CHAPTER_TYPES[index], "invalid_chapter_order",
                 f"chapter {index} must be {EXPECTED_CHAPTER_TYPES[index]}")
        if chapter_type == "case":
            case_id = _as_str(chapter.get("case_id"), "missing_case_id", f"chapter {chapter_id!r} needs case_id")
            case_path = _as_str(chapter.get("case_path"), "missing_case_path", f"chapter {chapter_id!r} needs case_path")
            target = _case_path(root, case_path)
            _require(target.is_file(), "missing_case_file", f"case file {case_path!r} does not exist")
            case_def = load_case(target)
            _require(case_def["id"] == case_id, "case_id_mismatch",
                     f"chapter {chapter_id!r} case_id {case_id!r} does not match file id {case_def['id']!r}")
            validate_case_against_bestiary(case_def, catalog)
            endings = _ending_ids(case_def)
            _require(len(endings) >= 3, "invalid_case_endings", f"case {case_id!r} needs at least three endings")
            _require(len(case_def["scenes"]) >= 9, "invalid_case_scenes", f"case {case_id!r} needs at least nine scenes")
            case_ids.append(case_id)
            case_endings[case_id] = endings
            loaded_cases[case_id] = case_def
    _require(len(case_ids) == len(set(case_ids)), "duplicate_case", "campaign case ids must be unique")

    outcomes = payload.get("ending_outcomes")
    _require(isinstance(outcomes, dict), "invalid_outcomes", "ending_outcomes must be an object")
    for case_id in case_ids:
        _require(case_id in outcomes, "missing_outcomes", f"ending_outcomes needs case {case_id!r}")
        case_outcomes = outcomes[case_id]
        _require(isinstance(case_outcomes, dict), "invalid_outcomes", f"ending_outcomes.{case_id} must be an object")
        for ending_id in case_endings[case_id]:
            _require(ending_id in case_outcomes, "missing_ending_outcome",
                     f"ending_outcomes.{case_id} needs ending {ending_id!r}")
            blob = case_outcomes[ending_id]
            _require(isinstance(blob, dict), "invalid_outcomes",
                     f"ending_outcomes.{case_id}.{ending_id} must be an object")
            _as_str_list(blob.get("flags"), "invalid_outcomes",
                         f"ending_outcomes.{case_id}.{ending_id}.flags must be a string list")
            if "heat_delta" in blob:
                _as_int(blob["heat_delta"], "invalid_outcomes",
                        f"ending_outcomes.{case_id}.{ending_id}.heat_delta must be an integer")
            deltas = blob.get("faction_deltas") or {}
            _require(isinstance(deltas, dict), "invalid_outcomes",
                     f"ending_outcomes.{case_id}.{ending_id}.faction_deltas must be an object")
            for faction_id, delta in deltas.items():
                _require(faction_id in FACTION_IDS, "invalid_outcomes",
                         f"ending_outcomes.{case_id}.{ending_id} names unknown faction {faction_id!r}")
                _as_int(delta, "invalid_outcomes",
                        f"ending_outcomes.{case_id}.{ending_id}.{faction_id} must be an integer")
            _validate_modifiers(blob.get("next_case_modifiers"), case_ids,
                                f"ending_outcomes.{case_id}.{ending_id}.next_case_modifiers")

    tiers = payload.get("epilogue_tiers")
    _require(isinstance(tiers, list) and len(tiers) >= 4, "invalid_epilogue",
             "epilogue_tiers needs at least four outcomes")
    seen_tiers = set()
    fallbacks = 0
    distinct_titles = set()
    for index, tier in enumerate(tiers):
        _require(isinstance(tier, dict), "invalid_epilogue", f"epilogue tier {index} must be an object")
        tier_id = _as_str(tier.get("id"), "invalid_epilogue", f"epilogue tier {index} needs an id")
        _require(tier_id not in seen_tiers, "duplicate_epilogue", f"duplicate epilogue tier {tier_id!r}")
        seen_tiers.add(tier_id)
        _as_int(tier.get("priority"), "invalid_epilogue", f"epilogue {tier_id!r} needs an integer priority")
        title = _as_str(tier.get("title"), "invalid_epilogue", f"epilogue {tier_id!r} needs a title")
        _as_str(tier.get("summary"), "invalid_epilogue", f"epilogue {tier_id!r} needs a summary")
        distinct_titles.add(title)
        if tier.get("fallback"):
            fallbacks += 1
        _validate_requires(tier.get("requires") or {}, case_endings, f"epilogue {tier_id!r}.requires")
    _require(fallbacks == 1, "invalid_epilogue", "epilogue_tiers needs exactly one fallback")
    _require(len(distinct_titles) >= 4, "invalid_epilogue", "epilogue_tiers needs at least four distinct titles")
    payload = dict(payload)
    payload["_loaded_cases"] = loaded_cases
    return payload


def load_campaign(path=None, data_dir=None, bestiary=None) -> dict:
    """Load and validate a campaign JSON file plus every referenced case."""
    root = pathlib.Path(data_dir) if data_dir else default_data_dir()
    target = pathlib.Path(path) if path else root / "campaigns" / "emberreach_arc.json"
    with open(target, encoding="utf-8") as handle:
        payload = json.load(handle)
    return validate_campaign(payload, data_dir=root, bestiary=bestiary)


def _public_campaign(campaign_def: dict) -> dict:
    return {key: value for key, value in campaign_def.items() if key != "_loaded_cases"}


def _cases_of(campaign_def: dict) -> dict:
    loaded = campaign_def.get("_loaded_cases")
    if loaded:
        return loaded
    validated = validate_campaign(_public_campaign(campaign_def))
    return validated["_loaded_cases"]


def current_chapter(campaign_def: dict, state: CampaignRunState) -> dict:
    chapters = campaign_def["chapters"]
    _require(0 <= state.chapter_index < len(chapters), "invalid_chapter", "chapter index is out of range")
    return chapters[state.chapter_index]


def _chapter_case(campaign_def: dict, chapter: dict) -> dict:
    return _cases_of(campaign_def)[chapter["case_id"]]


def _previous_case_ending(state: CampaignRunState, case_id: str) -> dict | None:
    for record in reversed(state.completed_endings):
        if record.get("case_id") == case_id:
            return record
    return None


def _entry_modifiers(campaign_def: dict, state: CampaignRunState, next_case_id: str) -> dict:
    if not state.completed_endings:
        return {}
    previous = state.completed_endings[-1]
    outcomes = campaign_def["ending_outcomes"][previous["case_id"]][previous["ending_id"]]
    modifiers = (outcomes.get("next_case_modifiers") or {}).get(next_case_id) or {}
    return dict(modifiers)


def _apply_influence(hub: CampaignHubState, amount: int) -> None:
    hub.influence = _clamp(hub.influence + int(amount), INFLUENCE_MIN, INFLUENCE_MAX)


def _apply_heat(hub: CampaignHubState, amount: int) -> None:
    hub.heat = _clamp(hub.heat + int(amount), HEAT_MIN, HEAT_MAX)


class _MeterRng:
    """Shared 32-bit LCG used for campaign meter threshold tests."""

    def __init__(self, seed: int):
        self.state = int(seed) & 0xFFFFFFFF

    def randint(self, min_inclusive: int, max_inclusive: int) -> int:
        if max_inclusive < min_inclusive:
            raise CampaignError("invalid_rng", "randint bounds are inverted")
        self.state = lcg_next(self.state)
        return range_inclusive(self.state, min_inclusive, max_inclusive)


def _meter_seed(hub: CampaignHubState, tag: str) -> int:
    return (int(hub.seed) ^ fnv1a32(f"{hub.campaign_id}:{hub.cycle}:{tag}")) & 0xFFFFFFFF


def _rules_data(data_dir=None):
    return load_all(data_dir or default_data_dir())


def _corruption_event(result: dict) -> dict:
    return {
        "old": result["old"],
        "new": result["new"],
        "gained": result.get("gained", 0),
        "thresholds_crossed": list(result.get("thresholds_crossed") or []),
        "blights_gained": list(result.get("blights_gained") or []),
        "lost_to_hollow": bool(result.get("lost_to_hollow")),
        "tests": list(result.get("tests") or []),
    }


def _insanity_event(result: dict) -> dict:
    events = []
    for entry in result.get("events") or []:
        disorder = entry.get("disorder") or {}
        trauma = entry.get("trauma") or {}
        events.append({
            "threshold": entry.get("threshold"),
            "stage_id": entry.get("stage_id"),
            "trauma_id": trauma.get("id"),
            "trauma_name": trauma.get("name"),
            "disorder_id": disorder.get("id"),
            "disorder_severity": disorder.get("severity"),
            "disorder_escalated": bool(disorder.get("escalated")),
        })
    return {
        "old": result["old"],
        "new": result["new"],
        "gained": result.get("gained", 0),
        "requested": result.get("requested", result.get("gained", 0)),
        "thresholds_crossed": list(result.get("thresholds_crossed") or []),
        "mind_shattered": bool(result.get("mind_shattered")),
        "disorders": [dict(entry) for entry in (result.get("disorders") or [])],
        "events": events,
    }


def _meter_summary(name: str, corruption, insanity) -> str:
    bits = []
    if corruption:
        crossed = list(corruption.get("thresholds_crossed") or [])
        if crossed:
            bits.append(f"{name} crossed Hollow-Taint {', '.join(str(item) for item in crossed)}")
        gained = list(corruption.get("blights_gained") or [])
        if gained:
            bits.append(f"{name} gained Blight {', '.join(gained)}")
        if corruption.get("lost_to_hollow"):
            bits.append(f"{name} is Lost-to-Hollow")
    if insanity:
        crossed = list(insanity.get("thresholds_crossed") or [])
        if crossed:
            bits.append(f"{name} crossed Mental Fracture {', '.join(str(item) for item in crossed)}")
        for entry in insanity.get("events") or []:
            if entry.get("trauma_name"):
                bits.append(f"{name} suffered Trauma {entry['trauma_name']}")
            if entry.get("disorder_id"):
                bits.append(f"{name} gained Disorder {entry['disorder_id']}")
        if insanity.get("mind_shattered"):
            bits.append(f"{name} is mind-shattered")
    return ". ".join(bits)


def _award_case_xp(hub: CampaignHubState, amount: int, data_dir=None) -> None:
    if amount <= 0:
        return
    data = _rules_data(data_dir)
    roster = hub.list_members()
    for member in roster:
        snapshot = MemberSnapshot.from_dict(member.get("snapshot") or {})
        award_xp(snapshot, int(amount), data)
        member["snapshot"] = snapshot.to_dict()
    hub.write_members(roster)


def apply_case_meters(hub: CampaignHubState, corruption_delta: int, insanity_delta: int, data_dir=None) -> dict:
    """Apply case Hollow-Taint and Mental Fracture deltas through Corruption and Insanity."""
    data = _rules_data(data_dir)
    rng = _MeterRng(_meter_seed(hub, "case_meters"))
    events = []
    roster = hub.list_members()
    for member in roster:
        snapshot = MemberSnapshot.from_dict(member.get("snapshot") or {})
        name = member.get("name") or snapshot.name
        corruption = None
        insanity = None
        if corruption_delta > 0:
            corruption = _corruption_event(gain_corruption(rng, snapshot, int(corruption_delta), data))
        elif corruption_delta < 0:
            corruption = reduce_corruption(snapshot, -int(corruption_delta))
        if insanity_delta > 0:
            insanity = _insanity_event(gain_insanity(rng, snapshot, int(insanity_delta), data))
        elif insanity_delta < 0:
            insanity = reduce_insanity(snapshot, -int(insanity_delta))
        member["snapshot"] = snapshot.to_dict()
        events.append({
            "member_id": member["id"],
            "name": name,
            "corruption": snapshot.corruption,
            "insanity": snapshot.insanity,
            "lost_to_hollow": snapshot.lost_to_hollow,
            "mind_shattered": snapshot.mind_shattered,
            "blights": list(snapshot.blights),
            "disorders": [dict(entry) for entry in snapshot.disorders],
            "corruption_event": corruption,
            "insanity_event": insanity,
            "summary": _meter_summary(name, corruption, insanity),
        })
    hub.write_members(roster)
    return {
        "corruption_delta": int(corruption_delta),
        "insanity_delta": int(insanity_delta),
        "members": events,
        "summary": " ".join(entry["summary"] for entry in events if entry["summary"]),
    }


def _apply_case_meters(hub: CampaignHubState, corruption_delta: int, insanity_delta: int, data_dir=None) -> dict:
    return apply_case_meters(hub, corruption_delta, insanity_delta, data_dir)


def cell_meters(state: CampaignRunState) -> dict:
    """Return cell Hollow-Taint / Mental Fracture used by the epilogue."""
    corruption = int(state.corruption_total)
    insanity = int(state.insanity_total)
    lost = False
    shattered = False
    hub = state.hub
    if hub is not None:
        for member in hub.list_members():
            snapshot = member.get("snapshot") or {}
            corruption = max(corruption, int(snapshot.get("corruption") or 0))
            insanity = max(insanity, int(snapshot.get("insanity") or 0))
            lost = lost or bool(snapshot.get("lost_to_hollow"))
            shattered = shattered or bool(snapshot.get("mind_shattered"))
    return {
        "corruption": corruption,
        "insanity": insanity,
        "lost_to_hollow": lost,
        "mind_shattered": shattered,
    }


def begin_current_case(campaign_def: dict, state: CampaignRunState):
    """Open the current case chapter, applying ending-driven entry modifiers."""
    _require(not state.completed, "campaign_completed", "campaign is already completed")
    chapter = current_chapter(campaign_def, state)
    _require(chapter["type"] == "case", "not_case_chapter", "current chapter is not a case")
    if state.case_state is not None and not state.case_state.completed:
        return state.case_state
    case_def = _chapter_case(campaign_def, chapter)
    modifiers = _entry_modifiers(campaign_def, state, case_def["id"])
    subtlety = _clamp(int(state.hub.subtlety) + int(modifiers.get("subtlety_shift") or 0),
                      SUBTLETY_MIN, SUBTLETY_MAX)
    case_state = start_case(case_def, subtlety=subtlety, seals=state.seals)
    _add_unique(case_state.flags, state.campaign_flags)
    _add_unique(case_state.flags, modifiers.get("add_flags"))
    _add_unique(case_state.clues_found, modifiers.get("bonus_clues"))
    stipend = int(modifiers.get("influence_stipend") or 0)
    if stipend:
        _apply_influence(state.hub, stipend)
    state.current_case_id = case_def["id"]
    state.case_state = case_state
    state.phase = "case"
    state.hub.subtlety = case_state.subtlety
    return case_state


def start_campaign(campaign_def: dict, hub=None, subtlety: int = 50, seals: int = 0, seed: int = 1,
                   influence=None, party=None, campaign_id: str | None = None, data_dir=None) -> CampaignRunState:
    campaign_def = validate_campaign(
        _public_campaign(campaign_def) if "_loaded_cases" in campaign_def else campaign_def,
        data_dir=data_dir,
    )
    seals = max(SEALS_MIN, _as_int(seals, "invalid_seals", "seals must be an integer"))
    subtlety = _clamp(_as_int(subtlety, "invalid_subtlety", "subtlety must be an integer"),
                      SUBTLETY_MIN, SUBTLETY_MAX)
    if hub is None:
        hub = create_hub(
            party,
            {"subtlety": subtlety, "heat": 0},
            campaign_id=campaign_id or campaign_def["id"],
            seed=seed,
            influence=influence,
        )
    elif not isinstance(hub, CampaignHubState):
        hub = deserialize_hub(hub)
    else:
        hub = deserialize_hub(serialize_hub(hub))
    if isinstance(party, CellParty):
        hub.attach_party(party)
    elif isinstance(party, dict):
        hub.attach_party(CellParty.from_dict(party))
    hub.subtlety = subtlety
    standing = {faction_id: 0 for faction_id in FACTION_IDS}
    standing.update({str(key): int(value) for key, value in (hub.faction_standing or {}).items()})
    hub.faction_standing = standing
    state = CampaignRunState(
        campaign_id=campaign_def["id"],
        chapter_index=0,
        phase="case",
        hub=hub,
        seals=seals,
        faction_standing_deltas={faction_id: 0 for faction_id in FACTION_IDS},
    )
    begin_current_case(campaign_def, state)
    return state


def _advance_chapter(campaign_def: dict, state: CampaignRunState) -> None:
    state.chapter_index += 1
    state.case_state = None
    state.current_case_id = None
    if state.chapter_index >= len(campaign_def["chapters"]):
        state.phase = "complete"
        state.completed = True
        return
    chapter = current_chapter(campaign_def, state)
    state.phase = chapter["type"]
    if chapter["type"] == "case":
        begin_current_case(campaign_def, state)
    elif chapter["type"] == "epilogue":
        evaluate_epilogue(campaign_def, state)


def settle_completed_case(campaign_def: dict, state: CampaignRunState) -> dict:
    """Carry a finished case into the hub, flags, standings, and next chapter."""
    _require(state.case_state is not None, "no_active_case", "no case is active")
    _require(state.case_state.completed, "case_incomplete", "case is not completed")
    case_state = state.case_state
    ending_id = case_state.ending_id
    case_id = case_state.case_id
    outcome = campaign_def["ending_outcomes"][case_id][ending_id]
    debrief = dict(case_state.debrief or {})
    record = {
        "case_id": case_id,
        "ending_id": ending_id,
        "ending_tier": debrief.get("ending_tier"),
        "xp_reward": int(debrief.get("xp_reward") or 0),
        "influence_reward": int(debrief.get("influence_reward") or 0),
        "summary": debrief.get("summary") or "",
        "subtlety": int(case_state.subtlety),
        "seals": int(case_state.seals),
        "influence_delta": int(case_state.influence_delta),
        "corruption_delta": int(case_state.corruption_delta),
        "insanity_delta": int(case_state.insanity_delta),
        "clues_found": list(case_state.clues_found),
        "flags": list(case_state.flags),
    }
    state.completed_endings.append(record)
    _add_unique(state.campaign_flags, outcome.get("flags"))
    state.hub.subtlety = _clamp(case_state.subtlety, SUBTLETY_MIN, SUBTLETY_MAX)
    _apply_influence(state.hub, int(debrief.get("influence_reward") or 0) + int(case_state.influence_delta))
    _apply_heat(state.hub, int(outcome.get("heat_delta") or 0))
    for faction_id, delta in (outcome.get("faction_deltas") or {}).items():
        result = adjust_faction_standing(state.hub, faction_id, int(delta))
        state.faction_standing_deltas[faction_id] = int(state.faction_standing_deltas.get(faction_id) or 0) + int(result["delta"])
    state.corruption_total += int(case_state.corruption_delta)
    state.insanity_total += int(case_state.insanity_delta)
    meters = apply_case_meters(state.hub, case_state.corruption_delta, case_state.insanity_delta)
    record["meter_events"] = meters["members"]
    record["meter_summary"] = meters["summary"]
    _award_case_xp(state.hub, int(debrief.get("xp_reward") or 0))
    state.seals = int(case_state.seals)
    state.step_log.append({
        "event": "case_settled",
        "case_id": case_id,
        "ending_id": ending_id,
        "chapter_index": state.chapter_index,
        "meter_events": meters["members"],
        "meter_summary": meters["summary"],
    })
    _advance_chapter(campaign_def, state)
    return record


def apply_campaign_choice(campaign_def: dict, state: CampaignRunState, choice_id: str, roll=None, target=None,
                          qualified_assistants=0, settle_on_complete=True) -> dict:
    """Apply one case choice and settle the case when it reaches an ending."""
    _require(not state.completed, "campaign_completed", "campaign is already completed")
    _require(state.phase == "case", "not_case_chapter", "current chapter is not a case")
    _require(state.case_state is not None, "no_active_case", "no case is active")
    case_def = _cases_of(campaign_def)[state.current_case_id]
    result = apply_choice(
        case_def, state.case_state, choice_id,
        roll=roll, target=target, qualified_assistants=qualified_assistants,
    )
    state.hub.subtlety = state.case_state.subtlety
    state.seals = state.case_state.seals
    settled = None
    if settle_on_complete and state.case_state.completed:
        settled = settle_completed_case(campaign_def, state)
    return {
        "ok": True,
        "choice_id": choice_id,
        "case_result": result,
        "narrative": result.get("narrative") or "",
        "settled": settled,
        "state": state,
    }


def assign_campaign_downtime(state: CampaignRunState, member_id: str, action_id: str,
                             faction_id: str | None = None, skill_id: str | None = None) -> dict:
    _require(not state.completed, "campaign_completed", "campaign is already completed")
    _require(state.phase == "downtime", "not_downtime_chapter", "current chapter is not downtime")
    return assign_downtime_action(state.hub, member_id, action_id, faction_id=faction_id, skill_id=skill_id)


def resolve_campaign_downtime(campaign_def: dict, state: CampaignRunState) -> dict:
    """Resolve one downtime cycle and open the following chapter."""
    _require(not state.completed, "campaign_completed", "campaign is already completed")
    _require(state.phase == "downtime", "not_downtime_chapter", "current chapter is not downtime")
    result = resolve_downtime_cycle(state.hub)
    state.step_log.append({
        "event": "downtime_resolved",
        "cycle": result.get("cycle"),
        "chapter_index": state.chapter_index,
    })
    _advance_chapter(campaign_def, state)
    return result


def _ending_map(state: CampaignRunState) -> dict:
    return {record["case_id"]: record["ending_id"] for record in state.completed_endings}


def _tier_matches(tier: dict, state: CampaignRunState) -> bool:
    if tier.get("fallback"):
        return True
    requires = tier.get("requires") or {}
    endings = _ending_map(state)
    for case_id, ending_id in (requires.get("endings") or {}).items():
        if endings.get(case_id) != ending_id:
            return False
    for case_id, ending_id in (requires.get("forbid_endings") or {}).items():
        if endings.get(case_id) == ending_id:
            return False
    subtlety = int(state.hub.subtlety)
    if "min_subtlety" in requires and subtlety < int(requires["min_subtlety"]):
        return False
    if "max_subtlety" in requires and subtlety > int(requires["max_subtlety"]):
        return False
    meters = cell_meters(state)
    if meters["lost_to_hollow"] or meters["mind_shattered"]:
        return False
    if "min_cell_corruption" in requires and meters["corruption"] < int(requires["min_cell_corruption"]):
        return False
    if "max_cell_corruption" in requires and meters["corruption"] > int(requires["max_cell_corruption"]):
        return False
    if "min_cell_insanity" in requires and meters["insanity"] < int(requires["min_cell_insanity"]):
        return False
    if "max_cell_insanity" in requires and meters["insanity"] > int(requires["max_cell_insanity"]):
        return False
    for faction_id, minimum in (requires.get("min_standing") or {}).items():
        if int(state.hub.faction_standing.get(faction_id) or 0) < int(minimum):
            return False
    return True


def evaluate_epilogue(campaign_def: dict, state: CampaignRunState) -> dict:
    """Pick the highest-priority matching epilogue tier."""
    _require(len(state.completed_endings) >= 3, "epilogue_locked", "epilogue needs three completed cases")
    meters = cell_meters(state)
    if meters["lost_to_hollow"] or meters["mind_shattered"] or meters["corruption"] >= 50 or meters["insanity"] >= 50:
        forced = None
        for tier in campaign_def["epilogue_tiers"]:
            if tier["id"] in ("hollow_collapse", "hollow_collapse_fracture"):
                forced = tier
                break
        if forced is None:
            forced = {
                "id": "hollow_collapse",
                "title": "The Hollow Takes the Retinue",
                "summary": "Hollow-Taint or Mental Fracture has gone too far.",
            }
        chosen = {
            "id": "hollow_collapse" if meters["corruption"] >= 50 or meters["lost_to_hollow"] else "hollow_collapse_fracture",
            "title": forced["title"],
            "summary": forced["summary"],
            "priority": int(forced.get("priority") or 100),
        }
    else:
        ranked = sorted(campaign_def["epilogue_tiers"], key=lambda tier: (-int(tier["priority"]), tier["id"]))
        chosen_tier = None
        for tier in ranked:
            if _tier_matches(tier, state):
                chosen_tier = tier
                break
        _require(chosen_tier is not None, "epilogue_unresolved", "no epilogue tier matched")
        chosen = {
            "id": chosen_tier["id"],
            "title": chosen_tier["title"],
            "summary": chosen_tier["summary"],
            "priority": int(chosen_tier["priority"]),
        }
    chosen["subtlety"] = int(state.hub.subtlety)
    chosen["influence"] = int(state.hub.influence)
    chosen["heat"] = int(state.hub.heat)
    chosen["cell_corruption"] = meters["corruption"]
    chosen["cell_insanity"] = meters["insanity"]
    chosen["faction_standing"] = {key: int(value) for key, value in state.hub.faction_standing.items()}
    chosen["endings"] = _ending_map(state)
    state.epilogue = chosen
    state.phase = "complete"
    state.completed = True
    state.step_log.append({
        "event": "epilogue",
        "epilogue_id": chosen["id"],
        "chapter_index": state.chapter_index,
    })
    return chosen


def export_campaign_progress(state: CampaignRunState) -> dict:
    """Serialize CampaignRunState to a JSON-ready dict."""
    return {
        "campaign_id": state.campaign_id,
        "chapter_index": int(state.chapter_index),
        "phase": state.phase,
        "current_case_id": state.current_case_id,
        "case_progress": None if state.case_state is None else export_case_progress(state.case_state),
        "completed_endings": copy.deepcopy(state.completed_endings),
        "campaign_flags": list(state.campaign_flags),
        "faction_standing_deltas": {str(key): int(value) for key, value in state.faction_standing_deltas.items()},
        "hub": serialize_hub(state.hub),
        "corruption_total": int(state.corruption_total),
        "insanity_total": int(state.insanity_total),
        "seals": int(state.seals),
        "epilogue": copy.deepcopy(state.epilogue),
        "completed": bool(state.completed),
        "step_log": copy.deepcopy(state.step_log),
    }


def import_campaign_progress(data: dict, data_dir=None) -> CampaignRunState:
    """Restore CampaignRunState from export_campaign_progress output."""
    _require(isinstance(data, dict), "invalid_progress", "progress payload must be an object")
    _as_str(data.get("campaign_id"), "invalid_progress", "progress needs campaign_id")
    phase = _as_str(data.get("phase"), "invalid_progress", "progress needs phase")
    _require(phase in PHASES, "invalid_progress", f"unknown phase {phase!r}")
    chapter_index = _as_int(data.get("chapter_index"), "invalid_progress", "chapter_index must be an integer")
    _require(chapter_index >= 0, "invalid_progress", "chapter_index must be >= 0")
    case_progress = data.get("case_progress")
    case_state = None if case_progress is None else import_case_progress(case_progress)
    hub = deserialize_hub(data.get("hub") or {}, data=load_downtime(
        None if data_dir is None else pathlib.Path(data_dir) / "downtime.json"
    ))
    endings = []
    for record in data.get("completed_endings") or []:
        _require(isinstance(record, dict), "invalid_progress", "completed_endings entries must be objects")
        endings.append(dict(record))
    epilogue = data.get("epilogue")
    if epilogue is not None:
        _require(isinstance(epilogue, dict), "invalid_progress", "epilogue must be an object or null")
        epilogue = dict(epilogue)
    deltas = {faction_id: 0 for faction_id in FACTION_IDS}
    for key, value in dict(data.get("faction_standing_deltas") or {}).items():
        deltas[str(key)] = int(value)
    return CampaignRunState(
        campaign_id=data["campaign_id"],
        chapter_index=chapter_index,
        phase=phase,
        current_case_id=_current_case_id(data.get("current_case_id")),
        case_state=case_state,
        completed_endings=endings,
        campaign_flags=list(data.get("campaign_flags") or []),
        faction_standing_deltas=deltas,
        hub=hub,
        corruption_total=int(data.get("corruption_total") or 0),
        insanity_total=int(data.get("insanity_total") or 0),
        seals=max(SEALS_MIN, int(data.get("seals") or 0)),
        epilogue=epilogue,
        completed=bool(data.get("completed")),
        step_log=list(data.get("step_log") or []),
    )
