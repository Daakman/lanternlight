"""Cross-engine differential scenarios. Python is the reference dump."""
from __future__ import annotations

import json
import pathlib
import tempfile

from prototype.character import Character
from prototype.combat import attack, hit_location, initiative, ranged_attack
from prototype.data_loader import load_all
from prototype.fate import spend_fate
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


def _char(name, wounds=12, armour=2, **overrides):
    chars = dict(DEFAULT_CHARS)
    chars.update(overrides)
    return Character(
        name=name, homeworld_id="n/a", career_id="fixture",
        characteristics=chars, skills={}, max_wounds=wounds, wounds=wounds,
        armour_rating=armour,
    )


def _attack_payload(result, defender):
    return {
        "hit": result.hit,
        "dodged": result.dodged,
        "damage_roll": result.damage_roll,
        "damage_dealt": result.damage_dealt,
        "wounds_lost": result.wounds_lost,
        "critical_gained": result.critical_gained,
        "test_roll": result.test_roll,
        "hits": result.hits,
        "hit_location": result.hit_location,
        "hit_locations": list(result.hit_locations),
        "defender_wounds": defender.wounds,
        "defender_critical": defender.critical_damage,
        "incapacitated": defender.wounds <= 0 or defender.critical_damage >= defender.max_critical_damage,
    }


def run_scenarios() -> dict:
    out = {}

    attacker = _char("Attacker")
    defender = _char("Defender", armour=1)
    rng = SeqRng([0, 1, 4])  # d100=1, damage die
    result = attack(DATA, rng, attacker, defender, "combat_stick")
    out["single_attack"] = _attack_payload(result, defender)
    out["single_attack"]["rng_used"] = rng.index
    out["hit_location_01"] = hit_location(DATA, 1)
    out["hit_location_50"] = hit_location(DATA, 50)

    attacker = _char("Gunner")
    defender = _char("Target", wounds=20, armour=0)
    rng = SeqRng([0, 1, 3, 5, 2, 4, 6])
    burst = ranged_attack(DATA, rng, attacker, defender, "autorifle", fire_mode="semi")
    out["burst_attack"] = _attack_payload(burst, defender)
    out["burst_attack"]["ammo_spent"] = burst.ammo_spent
    out["burst_attack"]["rng_used"] = rng.index

    actor = _char("Sparked")
    actor.fate_max = 2
    actor.fate_current = 2
    actor.wounds = 4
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

    lead = _char("Lead")
    rng = SeqRng([7])
    out["initiative"] = {"score": initiative(rng, lead), "rng_used": rng.index}

    wounded = _char("Fallen", wounds=8)
    wounded.wounds = 0
    out["incapacitation"] = {
        "wounds": wounded.wounds,
        "incapacitated": wounded.wounds <= 0,
    }

    xp_char = _char("Scholar")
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
