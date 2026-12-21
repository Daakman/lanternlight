"""Load and validate data/*.json. Code must read stats from here, never hard-code them."""
import json, pathlib


def load_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def load_all(data_dir="data"):
    d = pathlib.Path(data_dir)
    return {
        "characteristics": load_json(d / "characteristics.json"),
        "skills": load_json(d / "skills.json"),
        "homeworlds": load_json(d / "homeworlds.json"),
        "careers": load_json(d / "careers.json"),
        "weapons": load_json(d / "weapons.json"),
        "enemies": load_json(d / "enemies.json"),
        "combat": load_json(d / "combat.json"),
    }


def by_id(collection, entry_id, kind="entry"):
    for item in collection:
        if item["id"] == entry_id:
            return item
    raise KeyError(f"unknown {kind}: {entry_id!r}")


def difficulty_penalty(data, difficulty: str) -> int:
    try:
        return data["characteristics"]["difficulty"][difficulty.lower()]["penalty"]
    except KeyError:
        raise ValueError(f"unknown difficulty: {difficulty!r}") from None
