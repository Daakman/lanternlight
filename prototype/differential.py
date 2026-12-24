"""Cross-engine differential scenarios. Python is the reference dump."""
from __future__ import annotations

import json
import pathlib
import tempfile

from prototype.data_loader import load_all
from prototype.fate import spend_fate
from prototype.party import MemberSnapshot
from prototype.progression import award_xp
from prototype.save_load import deserialize_save, save_slot, serialize_save
from prototype.tactical_grid import load_tactical_maps
from prototype.tactical_loop import (
    LcgRng, hit_location, load_turn_order, resolve_attack, start_tactical_encounter,
)

DATA = load_all()
DEFAULT_CHARS = {
    "ws": 40, "bs": 40, "str": 30, "tgh": 30, "agil": 40,
    "int": 30, "per": 30, "wp": 30, "fel": 30,
}


class SeqRng:
    def __init__(self, values):
        self.values = list(values)
        self.index = 0

    def randint(self, a, b):
        if self.index >= len(self.values):
            raise AssertionError(f"rng exhausted at call {self.index}")
        value = self.values[self.index]
        self.index += 1
        if value < a or value > b:
            raise AssertionError(f"rng value {value} outside [{a}, {b}]")
        return value


def run_scenarios() -> dict:
    out = {}

    actor = MemberSnapshot(
        name="Sparked", homeworld_id="n/a", career_id="fixture",
        characteristics=dict(DEFAULT_CHARS), max_wounds=12, wounds=4,
        fate_max=2, fate_current=2,
    )
    rng = SeqRng([3])
    fate = spend_fate(rng, actor, "heal_d5_wounds", DATA)
    out["fate_heal"] = {
        "ok": fate["ok"],
        "healed": fate.get("healed"),
        "heal_roll": fate.get("heal_roll"),
        "fate_current": actor.fate_current,
        "wounds": actor.wounds,
        "rng_used": rng.index,
    }

    wounded = MemberSnapshot(name="Fallen", max_wounds=8, wounds=0)
    out["incapacitation"] = {
        "wounds": wounded.wounds,
        "incapacitated": wounded.incapacitated,
    }

    xp_char = MemberSnapshot(name="Scholar", career_id="case_scribe", max_wounds=12, wounds=12)
    award_xp(xp_char, 40, DATA)
    out["xp"] = {"xp_total": xp_char.xp_total, "xp": xp_char.xp, "career_rank": xp_char.career_rank}

    envelope = serialize_save(
        "emberreach_arc", "slot_a", "2026-12-23T00:00:00Z",
        party={
            "max_size": 4,
            "members": [{
                "id": "lead", "name": "Acolyte Vale", "role": "acolyte",
                "formation_slot": "front", "active": True,
                "snapshot": {"name": "Acolyte Vale", "max_wounds": 12, "wounds": 9, "xp_total": 40},
            }],
            "leader_id": "lead",
            "seals": 1,
        },
    )
    with tempfile.TemporaryDirectory() as tmp:
        written = save_slot(tmp, "slot_a", envelope)
        loaded = deserialize_save((pathlib.Path(tmp) / "slot_a.json").read_text(encoding="utf-8"))
    out["save_load"] = {
        "ok": written["ok"],
        "checksum": loaded["checksum"],
        "wounds": loaded["party"].members[0].snapshot.wounds,
        "xp_total": loaded["party"].members[0].snapshot.xp_total,
        "leader_id": loaded["party"].leader_id,
    }

    catalog = load_turn_order()
    grid = load_tactical_maps()
    spread = {
        "head": 0, "right_arm": 1, "left_arm": 1, "body": 8,
        "right_leg": 0, "left_leg": 0,
    }
    roster = [
        {
            "id": "acolyte_a", "faction": "lanternate", "agility": 40, "ws": 40, "bs": 99,
            "tgh": 35, "wounds": 20, "wounds_max": 20, "armour": 0,
            "weapon_damage_sides": 10, "weapon_bonus": 4, "weapon_pen": 3, "weapon_range": 24,
            "weapon_clip": 10, "ammo": 10, "reload_actions": 1,
            "x": 3, "y": 5, "facing": "n",
        },
        {
            "id": "mark_a", "faction": "opposition", "agility": 20, "ws": 20, "bs": 20,
            "tgh": 11, "wounds": 40, "wounds_max": 40, "armour": 0,
            "armour_by_location": spread,
            "weapon_damage_sides": 10, "weapon_bonus": 0, "weapon_pen": 0, "weapon_range": 1,
            "x": 3, "y": 2, "facing": "s",
        },
    ]
    state = start_tactical_encounter("pier_nine_warehouse", roster, 0, catalog)
    rng = LcgRng(state.rng_state, catalog)
    shot = resolve_attack(state, "acolyte_a", "mark_a", rng, catalog, grid, melee=False, reaction="")
    out["tactical_hit_location"] = {
        "mapping": {str(roll): hit_location(roll) for roll in (1, 10, 11, 20, 21, 30, 31, 70, 71, 85, 86, 100)},
        "hit": shot["hit"],
        "roll": shot["roll"],
        "hit_location": shot["hit_location"],
        "location_ap": shot["location_ap"],
        "soak": shot["soak"],
        "damage_dealt": shot["damage_dealt"],
        "defender_wounds": shot["defender_wounds"],
        "cover_ap": shot["cover_ap"],
    }
    return out


def main() -> None:
    print(json.dumps(run_scenarios(), sort_keys=True, separators=(",", ":")))


if __name__ == "__main__":
    main()
