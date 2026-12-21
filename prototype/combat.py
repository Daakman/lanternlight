"""Turn-based tactical combat resolution (Phase 1: single-target, no grid yet).

Flow: initiative -> hit test (WS/BS) -> optional dodge (Agility, Hard)
-> damage roll -> Toughness bonus -> armour vs penetration -> wounds.
The grid, movement, range bands and cover become modifiers passed in as
`modifiers` when Phase 3 lands; the resolution itself does not change.
"""
import re
from dataclasses import dataclass

from .character import Character, starting_wounds
from .data_loader import by_id, difficulty_penalty
from .dice import characteristic_bonus, roll_die, roll_d100, resolve_test

_DAMAGE_RE = re.compile(r"^(\d+)d(\d+)([+-]\d+)?$")


def roll_damage(rng, expression: str) -> int:
    m = _DAMAGE_RE.match(expression.strip())
    if not m:
        raise ValueError(f"bad damage expression: {expression!r}")
    count, sides, mod = int(m.group(1)), int(m.group(2)), int(m.group(3) or 0)
    return sum(roll_die(rng, sides) for _ in range(count)) + mod


def initiative(rng, character) -> int:
    return characteristic_bonus(character.characteristics["agil"]) * 10 + roll_die(rng, 10)


def resolve_initiative(rng, combatants):
    return sorted(combatants, key=lambda c: initiative(rng, c), reverse=True)


@dataclass
class AttackResult:
    hit: bool
    dodged: bool = False
    damage_roll: int = 0
    damage_dealt: int = 0
    wounds_lost: int = 0
    critical_gained: int = 0        # Phase 1.1: overkill spilled into crit pool
    test_roll: int = 0
    test_target: int = 0


def attack(data, rng, attacker: Character, defender: Character, weapon_id: str,
           modifiers: int = 0, defender_dodges: bool = False,
           defender_modifier: int = 0, defender_braced: bool = False) -> AttackResult:
    weapon = by_id(data["weapons"]["weapons"], weapon_id, "weapon")
    char_id = "ws" if weapon["type"] == "melee" else "bs"
    target = attacker.characteristics[char_id] - difficulty_penalty(data, "normal") + modifiers + defender_modifier
    result = resolve_test(roll_d100(rng), target)
    if not result.success:
        return AttackResult(hit=False, test_roll=result.roll, test_target=target)
    if defender_dodges:
        dodge_target = defender.characteristics["agil"] - difficulty_penalty(data, "hard")
        if roll_d100(rng) <= dodge_target:
            return AttackResult(hit=False, dodged=True, test_roll=result.roll, test_target=target)
    raw = roll_damage(rng, weapon["damage"])
    if weapon["type"] == "melee":
        raw += characteristic_bonus(attacker.characteristics["str"])
    raw -= characteristic_bonus(defender.characteristics["tgh"])
    if weapon["penetration"] < defender.armour_rating:
        raw -= defender.armour_rating - weapon["penetration"]
    damage = max(0, raw)
    if defender_braced and damage:
        damage = max(0, damage // 2)  # braced: absorb half, rounded down
    outcome = defender.take_damage(damage)
    return AttackResult(hit=True, damage_roll=raw, damage_dealt=damage,
                        wounds_lost=outcome.wounds_lost,
                        critical_gained=outcome.critical_gained,
                        test_roll=result.roll, test_target=target)


def make_enemy(data, rng, name, template_id: str) -> Character:
    template = by_id(data["enemies"]["enemies"], template_id, "enemy template")
    chars = dict(template["characteristics"])
    max_wounds = starting_wounds(data, rng, chars["tgh"], template.get("wounds_modifier", 0))
    return Character(
        name=name, homeworld_id="n/a", career_id=template_id,
        characteristics=chars, skills={}, gear=list(template.get("gear", [])),
        max_wounds=max_wounds, wounds=max_wounds,
        max_critical_damage=data["combat"]["critical_damage"]["max"],
        fate_points=0, armour_rating=template.get("armour_rating", 0),
    )
