"""Cross-file reference checks for case JSON."""
from __future__ import annotations

import json
import pathlib

from .bestiary import load_bestiary
from .case_engine import validate_case, validate_case_against_bestiary

def _ids(path: pathlib.Path, key: str) -> set[str]:
    payload = json.loads(path.read_text(encoding="utf-8"))
    return {entry["id"] for entry in payload[key]}


def validate_data_directory(data_dir) -> None:
    root = pathlib.Path(data_dir)
    skills = _ids(root / "skills.json", "skills")
    bestiary = load_bestiary(root / "bestiary.json")
    adversary_ids = {entry["id"] for entry in bestiary["adversaries"]}
    campaign_clues = _campaign_clue_ids(root)
    for path in sorted((root / "cases").glob("*.json")):
        validate_case_file(path, skills, adversary_ids, bestiary, campaign_clues)


def _campaign_clue_ids(root: pathlib.Path) -> set[str]:
    ids: set[str] = set()
    for path in (root / "cases").glob("*.json"):
        payload = json.loads(path.read_text(encoding="utf-8"))
        ids.update((payload.get("clues") or {}).keys())
    campaign_path = root / "campaigns" / "emberreach_arc.json"
    if campaign_path.is_file():
        _collect_bonus_clues(json.loads(campaign_path.read_text(encoding="utf-8")), ids)
    return ids


def _collect_bonus_clues(value, ids: set[str]) -> None:
    if isinstance(value, dict):
        for clue_id in value.get("bonus_clues") or []:
            ids.add(clue_id)
        for child in value.values():
            _collect_bonus_clues(child, ids)
    elif isinstance(value, list):
        for child in value:
            _collect_bonus_clues(child, ids)


def validate_case_file(path, skills, adversary_ids, bestiary=None, known_clues=None) -> None:
    payload = json.loads(pathlib.Path(path).read_text(encoding="utf-8"))
    case_def = validate_case(payload)
    validate_case_against_bestiary(case_def, bestiary)
    clue_ids = set(known_clues or (case_def.get("clues") or {}))
    for scene in case_def["scenes"].values():
        for choice in scene.get("choices") or []:
            for key in ("requires_clues", "forbids_clues"):
                for clue_id in choice.get(key) or []:
                    if clue_id not in clue_ids:
                        raise ValueError(f"{path}: choice {choice.get('id')!r} references unknown clue {clue_id!r}")
            skill = (choice.get("skill_check") or {}).get("skill")
            if skill and skill not in skills:
                raise ValueError(f"{path}: choice {choice.get('id')!r} references unknown skill {skill!r}")
            for blob_name in ("effects", "on_success", "on_failure"):
                blob = choice.get(blob_name)
                if not isinstance(blob, dict):
                    continue
                for clue_id in blob.get("add_clues") or []:
                    if clue_id not in clue_ids:
                        raise ValueError(f"{path}: choice {choice.get('id')!r} adds unknown clue {clue_id!r}")
                encounter = blob.get("encounter")
                if not isinstance(encounter, dict):
                    continue
                for adversary_id in encounter.get("adversary_ids") or []:
                    if adversary_id not in adversary_ids:
                        raise ValueError(
                            f"{path}: choice {choice.get('id')!r} references unknown enemy {adversary_id!r}"
                        )
