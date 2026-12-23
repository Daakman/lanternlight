"""Narrative case / mission engine for Lanternfall investigations.

Python is the reference implementation. C# CaseEngine.cs must match these
APIs and the fixtures in tests/case_engine_parity_fixtures.json.

This module loads case JSON on its own so it does not depend on
data_loader.py. Bestiary checks import prototype.bestiary only when asked.
"""
from __future__ import annotations

import copy
import json
import pathlib
from dataclasses import dataclass, field

from .dice import resolve_test

ASSIST_BONUS_PER = 10
ASSIST_CAP = 2
ASSIST_BONUS_MAX = 20
SUBTLETY_MIN = 0
SUBTLETY_MAX = 100
SUBTLETY_DEFAULT = 50
SEALS_MIN = 0
DIFFICULTIES = ("routine", "standard", "perilous", "deadly")
class CaseEngineError(ValueError):
    """Structured case-load, gating, or progress failure."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code
        self.message = message


def default_data_dir() -> pathlib.Path:
    return pathlib.Path(__file__).resolve().parents[1] / "data"


def _require(condition, code, message):
    if not condition:
        raise CaseEngineError(code, message)


def _as_int(value, code, message):
    if isinstance(value, bool) or not isinstance(value, int):
        raise CaseEngineError(code, message)
    return value


def _as_str(value, code, message):
    _require(isinstance(value, str) and value.strip(), code, message)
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


def _assistant_count(qualified_assistants) -> int:
    if qualified_assistants is None:
        return 0
    if isinstance(qualified_assistants, int):
        return max(0, qualified_assistants)
    return len(list(qualified_assistants))


def assist_bonus(qualified_assistants=0) -> int:
    counted = min(ASSIST_CAP, _assistant_count(qualified_assistants))
    return min(ASSIST_BONUS_MAX, counted * ASSIST_BONUS_PER)


def resolve_case_test(roll: int, target: int) -> dict:
    """d100 roll-under with 01 auto-success and 100 auto-failure."""
    _require(isinstance(roll, int) and not isinstance(roll, bool) and 1 <= roll <= 100,
             "invalid_roll", "roll must be 1..100")
    _require(isinstance(target, int) and not isinstance(target, bool),
             "invalid_target", "target must be an integer")
    if roll == 1:
        return {
            "roll": 1,
            "target": target,
            "success": True,
            "critical_success": True,
            "critical_failure": False,
            "degrees_of_success": max(0, (target - 1) // 10) if target >= 1 else 0,
            "degrees_of_failure": 0,
        }
    if roll == 100:
        return {
            "roll": 100,
            "target": target,
            "success": False,
            "critical_success": False,
            "critical_failure": True,
            "degrees_of_success": 0,
            "degrees_of_failure": max(0, (100 - target) // 10) if target < 100 else 0,
        }
    result = resolve_test(roll, target)
    return {
        "roll": result.roll,
        "target": result.target,
        "success": result.success,
        "critical_success": result.critical_success,
        "critical_failure": result.critical_failure,
        "degrees_of_success": result.degrees_of_success,
        "degrees_of_failure": result.degrees_of_failure,
    }


@dataclass
class CaseRunState:
    case_id: str
    current_scene_id: str
    visited_scenes: list = field(default_factory=list)
    flags: list = field(default_factory=list)
    clues_found: list = field(default_factory=list)
    subtlety: int = SUBTLETY_DEFAULT
    seals: int = 0
    influence_delta: int = 0
    corruption_delta: int = 0
    insanity_delta: int = 0
    pending_encounter: dict | None = None
    completed: bool = False
    ending_id: str | None = None
    debrief: dict | None = None
    step_log: list = field(default_factory=list)
    resolved_choices: dict = field(default_factory=dict)
    pending_reroll: dict | None = None
    rerolled_choices: list = field(default_factory=list)
    resolved_encounters: list = field(default_factory=list)
    resolved_conflicts: list = field(default_factory=list)

    def to_dict(self) -> dict:
        return export_case_progress(self)


def _choice_targets(choice: dict) -> list[str]:
    targets = []
    if choice.get("next_scene"):
        targets.append(choice["next_scene"])
    for branch_name in ("on_success", "on_failure"):
        branch = choice.get(branch_name)
        if isinstance(branch, dict) and branch.get("next_scene"):
            targets.append(branch["next_scene"])
    return targets


def _validate_optional_text(value, path):
    if value is None:
        return
    _as_str(value, "invalid_narrative", f"{path} must be a non-empty string")


def choice_narrative(choice: dict, success=None) -> str:
    """Player-facing outcome prose for a resolved choice. Empty if the case omitted it."""
    if choice.get("skill_check") is not None:
        branch = choice.get("on_success") if success else choice.get("on_failure")
        if isinstance(branch, dict):
            text = branch.get("text")
            if isinstance(text, str) and text.strip():
                return text.strip()
        return ""
    text = choice.get("outcome_text")
    if isinstance(text, str) and text.strip():
        return text.strip()
    effects = choice.get("effects")
    if isinstance(effects, dict):
        nested = effects.get("text")
        if isinstance(nested, str) and nested.strip():
            return nested.strip()
    return ""


def _validate_effects(effects, scene_ids, path):
    if effects is None:
        return
    _require(isinstance(effects, dict), "invalid_effects", f"{path} effects must be an object")
    for key in ("add_flags", "remove_flags", "add_clues"):
        if key in effects:
            _as_str_list(effects[key], "invalid_effects", f"{path}.{key} must be a string list")
    for key in ("subtlety_delta", "seals_delta", "influence_delta", "corruption_delta", "insanity_delta"):
        if key in effects:
            _as_int(effects[key], "invalid_effects", f"{path}.{key} must be an integer")
    if "next_scene" in effects and effects["next_scene"] is not None:
        nxt = _as_str(effects["next_scene"], "invalid_next_scene", f"{path}.next_scene must be a scene id")
        _require(nxt in scene_ids, "unknown_next_scene", f"{path} points to unknown scene {nxt!r}")
    encounter = effects.get("encounter")
    if encounter is not None:
        _require(isinstance(encounter, dict), "invalid_encounter", f"{path}.encounter must be an object")
        _as_str(encounter.get("encounter_id"), "invalid_encounter", f"{path}.encounter needs encounter_id")
        ids = _as_str_list(encounter.get("adversary_ids"), "invalid_encounter",
                           f"{path}.encounter.adversary_ids must be a string list")
        _require(ids, "invalid_encounter", f"{path}.encounter needs adversary_ids")
        difficulty = encounter.get("difficulty", "standard")
        _require(difficulty in DIFFICULTIES, "invalid_encounter",
                 f"{path}.encounter.difficulty must be one of {DIFFICULTIES}")


def _validate_choice(choice, scene_ids, seen_choices, path):
    _require(isinstance(choice, dict), "invalid_choice", f"{path} must be an object")
    choice_id = _as_str(choice.get("id"), "missing_choice_id", f"{path} needs an id")
    _require(choice_id not in seen_choices, "duplicate_choice", f"duplicate choice id {choice_id!r}")
    seen_choices.add(choice_id)
    _as_str(choice.get("label"), "missing_choice_label", f"choice {choice_id!r} needs a label")
    for key in ("requires_flags", "forbids_flags", "requires_clues", "forbids_clues"):
        if key in choice:
            _as_str_list(choice[key], "invalid_gating", f"choice {choice_id!r}.{key} must be a string list")
    for key in ("min_subtlety", "min_seals"):
        if key in choice:
            value = _as_int(choice[key], "invalid_gating", f"choice {choice_id!r}.{key} must be an integer")
            _require(value >= 0, "invalid_gating", f"choice {choice_id!r}.{key} must be >= 0")
    skill = choice.get("skill_check")
    if skill is not None:
        _require(isinstance(skill, dict), "invalid_skill_check", f"choice {choice_id!r} skill_check must be an object")
        _as_str(skill.get("skill"), "invalid_skill_check", f"choice {choice_id!r} skill_check needs skill")
        if "modifier" in skill:
            _as_int(skill["modifier"], "invalid_skill_check", f"choice {choice_id!r} modifier must be an integer")
        _require(isinstance(choice.get("on_success"), dict), "missing_branch",
                 f"choice {choice_id!r} needs on_success")
        _require(isinstance(choice.get("on_failure"), dict), "missing_branch",
                 f"choice {choice_id!r} needs on_failure")
        _as_str(choice["on_success"].get("next_scene"), "missing_next_scene",
                f"choice {choice_id!r} on_success needs next_scene")
        _as_str(choice["on_failure"].get("next_scene"), "missing_next_scene",
                f"choice {choice_id!r} on_failure needs next_scene")
        _validate_effects(choice["on_success"], scene_ids, f"choice {choice_id!r}.on_success")
        _validate_effects(choice["on_failure"], scene_ids, f"choice {choice_id!r}.on_failure")
        _validate_optional_text(choice["on_success"].get("text"), f"choice {choice_id!r}.on_success.text")
        _validate_optional_text(choice["on_failure"].get("text"), f"choice {choice_id!r}.on_failure.text")
    else:
        nxt = _as_str(choice.get("next_scene"), "missing_next_scene",
                      f"choice {choice_id!r} needs next_scene")
        _require(nxt in scene_ids, "unknown_next_scene",
                 f"choice {choice_id!r} points to unknown scene {nxt!r}")
        _validate_effects(choice.get("effects"), scene_ids, f"choice {choice_id!r}")
        _validate_optional_text(choice.get("outcome_text"), f"choice {choice_id!r}.outcome_text")
    for nxt in _choice_targets(choice):
        _require(nxt in scene_ids, "unknown_next_scene",
                 f"choice {choice_id!r} points to unknown scene {nxt!r}")


def validate_case(payload: dict) -> dict:
    """Raise CaseEngineError on the first schema or graph problem."""
    _require(isinstance(payload, dict), "invalid_payload", "case file must be an object")
    _as_str(payload.get("id"), "missing_id", "case needs an id")
    _as_str(payload.get("title"), "missing_title", "case needs a title")
    start = _as_str(payload.get("start_scene"), "missing_start_scene", "case needs start_scene")
    scenes = payload.get("scenes")
    _require(isinstance(scenes, dict) and scenes, "invalid_scenes", "scenes must be a non-empty object")
    scene_ids = set()
    for key, scene in scenes.items():
        _require(isinstance(key, str) and key.strip(), "invalid_scene", "scene keys must be ids")
        _require(isinstance(scene, dict), "invalid_scene", f"scene {key!r} must be an object")
        scene_id = scene.get("id", key)
        _require(scene_id == key, "scene_id_mismatch", f"scene key {key!r} must match id {scene_id!r}")
        _require(scene_id not in scene_ids, "duplicate_scene", f"duplicate scene id {scene_id!r}")
        scene_ids.add(scene_id)
    _require(start in scene_ids, "unknown_start_scene", f"start_scene {start!r} does not exist")

    clues = payload.get("clues", {})
    _require(isinstance(clues, dict), "invalid_clues", "clues must be an object")
    for clue_id, clue in clues.items():
        _require(isinstance(clue_id, str) and clue_id.strip(), "invalid_clue", "clue ids must be strings")
        _require(isinstance(clue, dict), "invalid_clue", f"clue {clue_id!r} must be an object")

    seen_choices = set()
    endings = []
    for scene_id, scene in scenes.items():
        _as_str(scene.get("title"), "missing_scene_title", f"scene {scene_id!r} needs a title")
        _as_str(scene.get("text"), "missing_scene_text", f"scene {scene_id!r} needs text")
        ending = bool(scene.get("ending"))
        choices = scene.get("choices", [])
        _require(isinstance(choices, list), "invalid_choices", f"scene {scene_id!r} choices must be a list")
        if ending:
            endings.append(scene_id)
            debrief = scene.get("debrief")
            _require(isinstance(debrief, dict), "invalid_debrief", f"ending {scene_id!r} needs a debrief")
            _as_int(debrief.get("xp_reward"), "invalid_debrief", f"ending {scene_id!r} needs xp_reward")
            _as_int(debrief.get("influence_reward"), "invalid_debrief",
                    f"ending {scene_id!r} needs influence_reward")
            _as_str(debrief.get("ending_tier"), "invalid_debrief", f"ending {scene_id!r} needs ending_tier")
            _as_str(debrief.get("summary"), "invalid_debrief", f"ending {scene_id!r} needs summary")
            _require(not choices, "ending_has_choices", f"ending {scene_id!r} must not offer choices")
        else:
            _require(choices, "scene_without_choices", f"scene {scene_id!r} needs at least one choice")
            for index, choice in enumerate(choices):
                _validate_choice(choice, scene_ids, seen_choices, f"scene {scene_id!r} choice {index}")
    _require(endings, "no_ending", "case needs at least one terminal ending")
    return payload


def load_case(path=None) -> dict:
    """Load and validate a case JSON file."""
    target = pathlib.Path(path) if path else default_data_dir() / "cases" / "ash_ledger.json"
    with open(target, encoding="utf-8") as handle:
        payload = json.load(handle)
    return validate_case(payload)


def _bestiary_ids(bestiary) -> set[str]:
    if bestiary is None:
        from .bestiary import load_bestiary
        bestiary = load_bestiary()
    if isinstance(bestiary, dict):
        adversaries = bestiary.get("adversaries", [])
        return {entry["id"] for entry in adversaries}
    adversaries = getattr(bestiary, "adversaries", None) or getattr(bestiary, "Adversaries", None)
    _require(adversaries is not None, "invalid_bestiary", "bestiary must list adversaries")
    ids = set()
    for entry in adversaries:
        if isinstance(entry, dict):
            ids.add(entry["id"])
        else:
            ids.add(getattr(entry, "id", None) or getattr(entry, "Id"))
    return ids


def _iter_encounters(case_def: dict):
    for scene in case_def["scenes"].values():
        for choice in scene.get("choices") or []:
            blobs = [choice.get("effects"), choice.get("on_success"), choice.get("on_failure")]
            for blob in blobs:
                if isinstance(blob, dict) and blob.get("encounter"):
                    yield choice.get("id"), blob["encounter"]


def validate_case_against_bestiary(case_def: dict, bestiary=None) -> dict:
    """Verify every encounter adversary_id exists in the bestiary."""
    case_def = validate_case(case_def)
    known = _bestiary_ids(bestiary)
    for choice_id, encounter in _iter_encounters(case_def):
        for adversary_id in encounter.get("adversary_ids") or []:
            _require(adversary_id in known, "unknown_adversary",
                     f"choice {choice_id!r} references unknown adversary {adversary_id!r}")
    return case_def


def start_case(case_def: dict, subtlety: int = SUBTLETY_DEFAULT, seals: int = 0) -> CaseRunState:
    case_def = validate_case(case_def)
    subtlety = _clamp(_as_int(subtlety, "invalid_subtlety", "subtlety must be an integer"),
                      SUBTLETY_MIN, SUBTLETY_MAX)
    seals = max(SEALS_MIN, _as_int(seals, "invalid_seals", "seals must be an integer"))
    start = case_def["start_scene"]
    return CaseRunState(
        case_id=case_def["id"],
        current_scene_id=start,
        visited_scenes=[start],
        subtlety=subtlety,
        seals=seals,
    )


def _scene(case_def, scene_id):
    scene = case_def["scenes"].get(scene_id)
    _require(scene is not None, "unknown_scene", f"unknown scene {scene_id!r}")
    return scene


def scene_text(scene: dict, state: CaseRunState) -> str:
    """Return the live scene prose, including post-combat text variants."""
    flags = set(state.flags)
    clues = set(state.clues_found)
    for variant in scene.get("text_variants") or []:
        if not isinstance(variant, dict):
            continue
        if not set(variant.get("requires_flags") or []) <= flags:
            continue
        if set(variant.get("forbids_flags") or []) & flags:
            continue
        if not set(variant.get("requires_clues") or []) <= clues:
            continue
        text = variant.get("text")
        if isinstance(text, str) and text.strip():
            return text
    return str(scene.get("text") or "")


def _choice_available(choice: dict, state: CaseRunState) -> bool:
    flags = set(state.flags)
    clues = set(state.clues_found)
    if not set(choice.get("requires_flags") or []) <= flags:
        return False
    if set(choice.get("forbids_flags") or []) & flags:
        return False
    if not set(choice.get("requires_clues") or []) <= clues:
        return False
    if set(choice.get("forbids_clues") or []) & clues:
        return False
    if state.subtlety < int(choice.get("min_subtlety") or 0):
        return False
    if state.seals < int(choice.get("min_seals") or 0):
        return False
    return True


def _resolved_ids(state: CaseRunState, scene_id: str) -> set[str]:
    stored = state.resolved_choices.get(scene_id) or []
    return {str(choice_id) for choice_id in stored}


def _mark_resolved(state: CaseRunState, scene_id: str, choice_id: str):
    bucket = state.resolved_choices.setdefault(scene_id, [])
    if choice_id not in bucket:
        bucket.append(choice_id)


def _is_navigation_choice(choice: dict, scene_id: str) -> bool:
    """Scene-transition choices stay available so returning never soft-locks."""
    return any(target != scene_id for target in _choice_targets(choice))


def get_pending_reroll(state: CaseRunState) -> dict | None:
    """Return the deferred failed test that may still spend a Lantern-Spark."""
    if not state.pending_reroll:
        return None
    return copy.deepcopy(state.pending_reroll)


def get_available_choices(case_def: dict, state: CaseRunState) -> list:
    """Return choices in the current scene whose prerequisites are satisfied."""
    if state.completed:
        return []
    if state.pending_encounter is not None:
        return []
    scene = _scene(case_def, state.current_scene_id)
    if scene.get("ending"):
        return []
    resolved = _resolved_ids(state, state.current_scene_id)
    pending_id = None
    if state.pending_reroll and state.pending_reroll.get("scene_id") == state.current_scene_id:
        pending_id = state.pending_reroll.get("choice_id")
    available = []
    for choice in scene.get("choices") or []:
        if not _choice_available(choice, state):
            continue
        choice_id = choice.get("id")
        if choice_id == pending_id:
            continue
        if choice_id in resolved and not _is_navigation_choice(choice, state.current_scene_id):
            continue
        if _choice_starts_resolved_fight(choice, state):
            continue
        available.append(choice)
    return available


def _encounter_resolved(state: CaseRunState, encounter: dict | None) -> bool:
    if not encounter:
        return False
    encounter_id = encounter.get("encounter_id")
    conflict_id = encounter.get("conflict_id") or encounter_id
    return encounter_id in (state.resolved_encounters or []) or conflict_id in (state.resolved_conflicts or [])


def _choice_starts_resolved_fight(choice: dict, state: CaseRunState) -> bool:
    if choice.get("skill_check") is not None:
        return False
    encounter = (choice.get("effects") or {}).get("encounter")
    return _encounter_resolved(state, encounter)


def resolve_pending_encounter(state: CaseRunState, outcome: str = "victory") -> dict:
    """Clear a pending encounter only after victory. Defeat leaves it unresolved."""
    _require(state.pending_encounter is not None, "no_pending_encounter", "no encounter is pending")
    _require(outcome in ("victory", "defeat", "retreated"), "invalid_outcome",
             "outcome must be victory, defeat, or retreated")
    if outcome == "victory":
        pending = state.pending_encounter or {}
        encounter_id = pending.get("encounter_id")
        conflict_id = pending.get("conflict_id") or encounter_id
        if encounter_id and encounter_id not in state.resolved_encounters:
            state.resolved_encounters.append(encounter_id)
        if conflict_id and conflict_id not in state.resolved_conflicts:
            state.resolved_conflicts.append(conflict_id)
        state.pending_encounter = None
    return {
        "ok": True,
        "outcome": outcome,
        "pending_encounter": copy.deepcopy(state.pending_encounter),
        "resolved_encounters": list(state.resolved_encounters),
        "resolved_conflicts": list(state.resolved_conflicts),
    }


def _find_choice(case_def, state, choice_id):
    scene = _scene(case_def, state.current_scene_id)
    for choice in scene.get("choices") or []:
        if choice.get("id") == choice_id:
            return choice
    raise CaseEngineError("unknown_choice", f"choice {choice_id!r} is not in scene {state.current_scene_id!r}")


def _add_unique(items: list, values):
    for value in values or []:
        if value not in items:
            items.append(value)


def _apply_effects(state: CaseRunState, effects: dict | None):
    effects = effects or {}
    _add_unique(state.flags, effects.get("add_flags"))
    remove = set(effects.get("remove_flags") or [])
    if remove:
        state.flags = [flag for flag in state.flags if flag not in remove]
    _add_unique(state.clues_found, effects.get("add_clues"))
    if "subtlety_delta" in effects:
        state.subtlety = _clamp(state.subtlety + int(effects["subtlety_delta"]), SUBTLETY_MIN, SUBTLETY_MAX)
    if "seals_delta" in effects:
        state.seals = max(SEALS_MIN, state.seals + int(effects["seals_delta"]))
    state.influence_delta += int(effects.get("influence_delta") or 0)
    state.corruption_delta += int(effects.get("corruption_delta") or 0)
    state.insanity_delta += int(effects.get("insanity_delta") or 0)
    encounter = effects.get("encounter")
    if encounter and not _encounter_resolved(state, encounter):
        state.pending_encounter = {
            "encounter_id": encounter["encounter_id"],
            "adversary_ids": list(encounter["adversary_ids"]),
            "difficulty": encounter.get("difficulty", "standard"),
            "conflict_id": encounter.get("conflict_id") or encounter["encounter_id"],
        }
        if encounter.get("map_id"):
            state.pending_encounter["map_id"] = encounter["map_id"]


def _enter_scene(case_def, state: CaseRunState, scene_id: str):
    state.current_scene_id = scene_id
    if scene_id not in state.visited_scenes:
        state.visited_scenes.append(scene_id)
    scene = _scene(case_def, scene_id)
    if scene.get("ending"):
        state.completed = True
        state.ending_id = scene_id
        debrief = dict(scene["debrief"])
        state.debrief = {
            "xp_reward": int(debrief["xp_reward"]),
            "influence_reward": int(debrief["influence_reward"]),
            "ending_tier": debrief["ending_tier"],
            "summary": debrief["summary"],
        }


def _resolve_skill_test(choice: dict, choice_id: str, roll, target, qualified_assistants) -> dict:
    skill = choice.get("skill_check") or {}
    _require(roll is not None, "missing_roll", f"choice {choice_id!r} needs a d100 roll")
    _require(target is not None, "missing_target", f"choice {choice_id!r} needs a target")
    modifier = int(skill.get("modifier") or 0)
    bonus = assist_bonus(qualified_assistants)
    final_target = int(target) + modifier + bonus
    test = resolve_case_test(int(roll), final_target)
    test["lead_target"] = int(target)
    test["modifier"] = modifier
    test["assist_bonus"] = bonus
    test["assistants_counted"] = min(ASSIST_CAP, _assistant_count(qualified_assistants))
    return test


def _commit_choice(case_def, state: CaseRunState, choice: dict, choice_id: str, from_scene: str,
                   success, test, sparks_spent: int = 0) -> dict:
    if choice.get("skill_check") is not None:
        branch = choice["on_success"] if success else choice["on_failure"]
        next_scene = branch["next_scene"]
        _apply_effects(state, branch)
    else:
        next_scene = choice["next_scene"]
        _apply_effects(state, choice.get("effects"))
    narrative = choice_narrative(choice, success)

    if next_scene == from_scene and not _is_navigation_choice(choice, from_scene):
        _mark_resolved(state, from_scene, choice_id)

    _enter_scene(case_def, state, next_scene)
    entry = {
        "choice_id": choice_id,
        "from_scene": from_scene,
        "next_scene": next_scene,
        "success": success,
        "roll": None if test is None else test["roll"],
        "target": None if test is None else test["target"],
        "assist_bonus": 0 if test is None else test["assist_bonus"],
        "pending_encounter": copy.deepcopy(state.pending_encounter),
        "completed": state.completed,
        "ending_id": state.ending_id,
        "rerolled": sparks_spent > 0,
    }
    state.step_log.append(entry)
    return {
        "ok": True,
        "choice_id": choice_id,
        "from_scene": from_scene,
        "next_scene": next_scene,
        "success": success,
        "test": test,
        "narrative": narrative,
        "pending_reroll": False,
        "sparks_spent": sparks_spent,
        "state": state,
    }


def decline_reroll(case_def: dict, state: CaseRunState) -> dict:
    """Accept a deferred failure and apply its branch."""
    pending = state.pending_reroll
    _require(pending is not None, "no_pending_reroll", "no failed test is waiting for a reroll")
    choice_id = pending["choice_id"]
    from_scene = pending["scene_id"]
    _require(state.current_scene_id == from_scene, "choice_unavailable",
             f"pending reroll {choice_id!r} is not in scene {state.current_scene_id!r}")
    choice = _find_choice(case_def, state, choice_id)
    test = pending.get("test")
    state.pending_reroll = None
    return _commit_choice(case_def, state, choice, choice_id, from_scene, False, test, sparks_spent=0)


def reroll_choice(case_def: dict, state: CaseRunState, roll=None, target=None,
                  qualified_assistants=0, lantern_sparks=0) -> dict:
    """Spend the offered Lantern-Spark reroll on the deferred failed test."""
    pending = state.pending_reroll
    _require(pending is not None, "no_pending_reroll", "no failed test is waiting for a reroll")
    _require(int(lantern_sparks) >= 1, "no_lantern_sparks", "a Lantern-Spark reroll needs at least 1 Spark")
    choice_id = pending["choice_id"]
    from_scene = pending["scene_id"]
    _require(choice_id not in state.rerolled_choices, "reroll_spent",
             f"choice {choice_id!r} already spent a Lantern-Spark reroll")
    _require(state.current_scene_id == from_scene, "choice_unavailable",
             f"pending reroll {choice_id!r} is not in scene {state.current_scene_id!r}")
    choice = _find_choice(case_def, state, choice_id)
    test = _resolve_skill_test(choice, choice_id, roll, target if target is not None else pending.get("lead_target"),
                               qualified_assistants)
    state.pending_reroll = None
    if choice_id not in state.rerolled_choices:
        state.rerolled_choices.append(choice_id)
    return _commit_choice(case_def, state, choice, choice_id, from_scene, test["success"], test, sparks_spent=1)


def apply_choice(case_def: dict, state: CaseRunState, choice_id: str, roll=None, target=None,
                 qualified_assistants=0, lantern_sparks=0) -> dict:
    """Apply one available choice, resolving a skill check when the choice has one."""
    _require(not state.completed, "case_completed", "case is already completed")
    if state.pending_reroll:
        pending_id = state.pending_reroll.get("choice_id")
        _require(choice_id != pending_id, "choice_unavailable",
                 f"choice {choice_id!r} is waiting for a Lantern-Spark reroll")
        decline_reroll(case_def, state)
        _require(not state.completed, "case_completed", "case is already completed")

    choice = _find_choice(case_def, state, choice_id)
    available_ids = {entry["id"] for entry in get_available_choices(case_def, state)}
    _require(choice_id in available_ids, "choice_unavailable",
             f"choice {choice_id!r} is not available in scene {state.current_scene_id!r}")

    from_scene = state.current_scene_id
    skill = choice.get("skill_check")
    test = None
    success = None
    if skill is not None:
        test = _resolve_skill_test(choice, choice_id, roll, target, qualified_assistants)
        success = test["success"]
        can_reroll = (
            not success
            and int(lantern_sparks) >= 1
            and choice_id not in state.rerolled_choices
        )
        if can_reroll:
            state.pending_reroll = {
                "scene_id": from_scene,
                "choice_id": choice_id,
                "label": choice.get("label") or choice_id,
                "roll": test["roll"],
                "target": test["target"],
                "lead_target": test["lead_target"],
                "qualified_assistants": _assistant_count(qualified_assistants),
                "test": copy.deepcopy(test),
            }
            return {
                "ok": True,
                "choice_id": choice_id,
                "from_scene": from_scene,
                "next_scene": from_scene,
                "success": False,
                "test": test,
                "narrative": choice_narrative(choice, False),
                "pending_reroll": True,
                "sparks_spent": 0,
                "state": state,
            }
    return _commit_choice(case_def, state, choice, choice_id, from_scene, success, test)


def export_case_progress(state: CaseRunState) -> dict:
    """Serialize CaseRunState to a JSON-ready dict."""
    return {
        "case_id": state.case_id,
        "current_scene_id": state.current_scene_id,
        "visited_scenes": list(state.visited_scenes),
        "flags": list(state.flags),
        "clues_found": list(state.clues_found),
        "subtlety": int(state.subtlety),
        "seals": int(state.seals),
        "influence_delta": int(state.influence_delta),
        "corruption_delta": int(state.corruption_delta),
        "insanity_delta": int(state.insanity_delta),
        "pending_encounter": copy.deepcopy(state.pending_encounter),
        "completed": bool(state.completed),
        "ending_id": state.ending_id,
        "debrief": copy.deepcopy(state.debrief),
        "step_log": copy.deepcopy(state.step_log),
        "resolved_choices": copy.deepcopy(state.resolved_choices),
        "pending_reroll": copy.deepcopy(state.pending_reroll),
        "rerolled_choices": list(state.rerolled_choices),
        "resolved_encounters": list(state.resolved_encounters),
        "resolved_conflicts": list(state.resolved_conflicts),
    }


def import_case_progress(data: dict) -> CaseRunState:
    """Restore CaseRunState from export_case_progress output."""
    _require(isinstance(data, dict), "invalid_progress", "progress payload must be an object")
    for field_name in ("case_id", "current_scene_id"):
        _as_str(data.get(field_name), "invalid_progress", f"progress needs {field_name}")
    subtlety = _clamp(_as_int(data.get("subtlety", SUBTLETY_DEFAULT), "invalid_progress",
                              "subtlety must be an integer"), SUBTLETY_MIN, SUBTLETY_MAX)
    seals = max(SEALS_MIN, _as_int(data.get("seals", 0), "invalid_progress", "seals must be an integer"))
    pending = data.get("pending_encounter")
    if pending is not None:
        _require(isinstance(pending, dict), "invalid_progress", "pending_encounter must be an object or null")
        pending = {
            "encounter_id": pending["encounter_id"],
            "adversary_ids": list(pending.get("adversary_ids") or []),
            "difficulty": pending.get("difficulty", "standard"),
            "conflict_id": pending.get("conflict_id") or pending["encounter_id"],
        }
    debrief = data.get("debrief")
    if debrief is not None:
        _require(isinstance(debrief, dict), "invalid_progress", "debrief must be an object or null")
        debrief = dict(debrief)
    pending_reroll = data.get("pending_reroll")
    if pending_reroll is not None:
        _require(isinstance(pending_reroll, dict), "invalid_progress", "pending_reroll must be an object or null")
        pending_reroll = dict(pending_reroll)
    resolved = data.get("resolved_choices") or {}
    _require(isinstance(resolved, dict), "invalid_progress", "resolved_choices must be an object")
    return CaseRunState(
        case_id=data["case_id"],
        current_scene_id=data["current_scene_id"],
        visited_scenes=list(data.get("visited_scenes") or []),
        flags=list(data.get("flags") or []),
        clues_found=list(data.get("clues_found") or []),
        subtlety=subtlety,
        seals=seals,
        influence_delta=int(data.get("influence_delta") or 0),
        corruption_delta=int(data.get("corruption_delta") or 0),
        insanity_delta=int(data.get("insanity_delta") or 0),
        pending_encounter=pending,
        completed=bool(data.get("completed")),
        ending_id=data.get("ending_id"),
        debrief=debrief,
        step_log=list(data.get("step_log") or []),
        resolved_choices={
            str(scene_id): [str(choice_id) for choice_id in (choice_ids or [])]
            for scene_id, choice_ids in dict(data.get("resolved_choices") or {}).items()
        },
        pending_reroll=copy.deepcopy(data.get("pending_reroll")),
        rerolled_choices=list(data.get("rerolled_choices") or []),
        resolved_encounters=list(data.get("resolved_encounters") or []),
        resolved_conflicts=list(data.get("resolved_conflicts") or []),
    )
