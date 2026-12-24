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
    return out


def main() -> None:
    print(json.dumps(run_scenarios(), sort_keys=True, separators=(",", ":")))


if __name__ == "__main__":
    main()
