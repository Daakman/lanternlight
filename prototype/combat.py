"""Turn-based tactical combat resolution (Phase 1: single-target, no grid yet).

Flow: initiative -> hit test (WS/BS) -> optional dodge (Agility, Hard)
-> damage roll -> Toughness bonus -> armour vs penetration -> wounds.
The grid, movement, range bands and cover become modifiers passed in as
`modifiers` when Phase 3 lands; the resolution itself does not change.

Weapon/tactical upgrade (see design/02-mechanics-spec.md, section 6):
  * `attack()` stays the single-shot, no-ammo path for existing callers;
    it now also applies Lantern's Wrath on maximum damage dice and
    honours optional combat-state flags (aim, all-out, defensive stance).
  * `ranged_attack()` handles firing modes, ammo and jams.
  * `melee_attack()`, `half_aim()`, `full_aim()`, `all_out_attack()`,
    `defensive_stance()`, `suppressive_fire()`, `reload()`, `clear_jam()`
    and `rally()` cover the tactical actions.
Burst hits: dodge is attempted once, against the whole burst. If the
dodge succeeds no hit lands; otherwise every hit in the burst lands
(extra hits are not individually dodged). This keeps burst dice
consumption simple and identical in both engines.
"""
import re
from dataclasses import dataclass, field

from .character import Character, starting_wounds
from .data_loader import by_id, difficulty_penalty
from .dice import characteristic_bonus, roll_die, roll_d100, resolve_test, roll_test

_DAMAGE_RE = re.compile(r"^(\d+)d(\d+)([+-]\d+)?$")

_DEFAULT_FIRING_MODES = {
    "single": {"modifier": 0, "dos_per_extra_hit": 0, "jam_threshold": 96},
    "semi": {"modifier": 10, "dos_per_extra_hit": 2, "jam_threshold": 94},
    "full": {"modifier": 20, "dos_per_extra_hit": 1, "jam_threshold": 94},
}
_DEFAULT_TACTICAL = {
    "half_aim": {"bonus": 10},
    "full_aim": {"bonus": 20},
    "all_out_attack": {"bonus": 20},
    "defensive_stance": {"modifier": -20},
    "suppressive_fire": {"bs_modifier": -20, "wp_modifier": -20},
    "rally": {"modifier": 0},
}
# Hit-location bands over the reversed d100 roll, and burst progression
# tokens ("arm"/"leg" resolve to the starting side, else the right side).
# Mirrors data/combat.json; used only when that data is missing.
_DEFAULT_HIT_LOCATIONS = [
    {"min": 1, "max": 6, "location": "head"},
    {"min": 7, "max": 18, "location": "right_arm"},
    {"min": 19, "max": 30, "location": "left_arm"},
    {"min": 31, "max": 64, "location": "body"},
    {"min": 65, "max": 82, "location": "right_leg"},
    {"min": 83, "max": 100, "location": "left_leg"},
]
_DEFAULT_BURST_PROGRESSION = {
    "head": ["head", "body", "arm", "body", "leg", "body"],
    "right_arm": ["arm", "body", "head", "body", "arm", "leg"],
    "left_arm": ["arm", "body", "head", "body", "arm", "leg"],
    "body": ["body", "arm", "body", "leg", "head", "body"],
    "right_leg": ["leg", "body", "arm", "body", "head", "leg"],
    "left_leg": ["leg", "body", "arm", "body", "head", "leg"],
}


def roll_damage(rng, expression: str) -> int:
    m = _DAMAGE_RE.match(expression.strip())
    if not m:
        raise ValueError(f"bad damage expression: {expression!r}")
    count, sides, mod = int(m.group(1)), int(m.group(2)), int(m.group(3) or 0)
    return sum(roll_die(rng, sides) for _ in range(count)) + mod


def _parse_damage(expression: str):
    m = _DAMAGE_RE.match(expression.strip())
    if not m:
        raise ValueError(f"bad damage expression: {expression!r}")
    return int(m.group(1)), int(m.group(2)), int(m.group(3) or 0)


def lanterns_wrath_config(data):
    """(enabled, max_extra_dice) from data; missing section means disabled,
    so behaviour matches the pre-Wrath engine."""
    if not isinstance(data, dict):
        return False, 5
    section = data.get("combat", {}).get("lanterns_wrath")
    if not isinstance(section, dict):
        return False, 5
    return bool(section.get("enabled", True)), int(section.get("max_extra_dice", 5))


def roll_damage_with_wrath(rng, expression: str, target: int, enabled: bool = True,
                           max_extra_dice: int = 5):
    """Roll damage, exploding maximum dice as Lantern's Wrath.

    Each maximum die prompts a d100 confirmation against `target` (the
    attack target). On success one extra die of the same size is added
    (before Toughness/armour, like the base roll) and the chain repeats
    while dice keep coming up maximum, up to `max_extra_dice` extra dice
    for the whole roll. Returns (total including expression modifier,
    number of extra dice rolled). With `enabled` false no confirmation
    rolls are consumed at all.
    """
    count, sides, mod = _parse_damage(expression)
    total = mod
    extra = 0
    for _ in range(count):
        die = roll_die(rng, sides)
        total += die
        if not enabled:
            continue
        while die == sides and extra < max_extra_dice:
            if not resolve_test(roll_d100(rng), target).success:
                break
            die = roll_die(rng, sides)
            total += die
            extra += 1
    return total, extra


def initiative(rng, character) -> int:
    return characteristic_bonus(character.characteristics["agil"]) * 10 + roll_die(rng, 10)


def resolve_initiative(rng, combatants):
    return sorted(combatants, key=lambda c: initiative(rng, c), reverse=True)


@dataclass
class CombatState:
    """Per-combatant tactical state: aim, defensive flags, pinning, and
    per-weapon ammo/jam tracking. A fresh state has full clips and no
    flags; `ammo_in_clip` reports capacity until a weapon is first fired
    or reloaded."""
    aim_bonus: int = 0
    all_out_bonus: int = 0
    cannot_defend: bool = False
    defensive_stance: bool = False
    pinned: bool = False
    ammo_by_weapon: dict = field(default_factory=dict)   # weapon_id -> rounds in clip
    jammed_weapons: set = field(default_factory=set)     # weapon_ids currently jammed

    def ammo_in_clip(self, weapon_id: str, clip_capacity: int = 0) -> int:
        if weapon_id in self.ammo_by_weapon:
            return self.ammo_by_weapon[weapon_id]
        return clip_capacity

    def is_jammed(self, weapon_id: str) -> bool:
        return weapon_id in self.jammed_weapons

    def start_turn(self) -> None:
        """Clear 'until next turn' flags at the start of a combatant's turn.
        Pinned and jammed state persist until rally / clear_jam."""
        self.cannot_defend = False
        self.defensive_stance = False
        self.all_out_bonus = 0

    def clear_turn_flags(self) -> None:
        self.start_turn()


# -- data helpers (read from data/*.json, defaults only if data is missing) --
def _firing_mode_config(data, mode: str) -> dict:
    section = data.get("combat", {}).get("firing_modes") if isinstance(data, dict) else None
    if isinstance(section, dict) and isinstance(section.get(mode), dict):
        merged = dict(_DEFAULT_FIRING_MODES.get(mode, _DEFAULT_FIRING_MODES["single"]))
        merged.update(section[mode])
        return merged
    return dict(_DEFAULT_FIRING_MODES.get(mode, _DEFAULT_FIRING_MODES["single"]))


def _tactical_config(data, action: str) -> dict:
    section = data.get("combat", {}).get("tactical_actions") if isinstance(data, dict) else None
    if isinstance(section, dict) and isinstance(section.get(action), dict):
        merged = dict(_DEFAULT_TACTICAL.get(action, {}))
        merged.update(section[action])
        return merged
    return dict(_DEFAULT_TACTICAL.get(action, {}))


def weapon_rof(weapon, mode: str) -> int:
    rof = weapon.get("rof") if isinstance(weapon, dict) else None
    if isinstance(rof, dict):
        return int(rof.get(mode, 0) or 0)
    return 1 if mode == "single" else 0


def weapon_clip(weapon) -> int:
    return int(weapon.get("clip", 0) or 0)


def weapon_reload_actions(weapon) -> int:
    return int(weapon.get("reload_actions", 1) or 0) if weapon.get("reload_actions") is not None else 1


def _consume_aim(state) -> int:
    if state is None:
        return 0
    bonus = state.aim_bonus
    state.aim_bonus = 0
    return bonus


def _consume_all_out_bonus(state) -> int:
    if state is None:
        return 0
    bonus = getattr(state, "all_out_bonus", 0) or 0
    state.all_out_bonus = 0
    return bonus


def _dodge_succeeds(rng, dodge_target: int) -> bool:
    """Dodge uses the same 01/100 crit rules as every other d100 test."""
    return resolve_test(roll_d100(rng), dodge_target).success


def _hit_location_bands(data):
    section = data.get("combat", {}).get("hit_locations") if isinstance(data, dict) else None
    if isinstance(section, list) and section:
        return section
    return _DEFAULT_HIT_LOCATIONS


def hit_location(data, roll: int) -> str:
    """Location hit by a d100 attack roll: reverse the two digits of the
    roll (1 -> "01" -> 10, 27 -> 72, 100 -> "00" -> 00, counted as 100)
    and look the reversed value up in the data bands. Identical in both
    engines; consumes no dice."""
    if not 1 <= roll <= 100:
        raise ValueError("roll must be 1..100")
    two_digits = "00" if roll == 100 else f"{roll:02d}"  # 100 counts as 00
    reversed_digits = two_digits[::-1]
    value = 100 if reversed_digits == "00" else int(reversed_digits)
    for band in _hit_location_bands(data):
        if int(band["min"]) <= value <= int(band["max"]):
            return str(band["location"])
    return "body"


def _resolve_burst_token(token: str, starting_location: str) -> str:
    if token == "arm":
        return starting_location if starting_location in ("right_arm", "left_arm") else "right_arm"
    if token == "leg":
        return starting_location if starting_location in ("right_leg", "left_leg") else "right_leg"
    return token


def burst_hit_locations(data, starting_location: str, hit_count: int) -> list:
    """Ordered locations for hits 1..hit_count of a burst starting at
    `starting_location`, from data/combat.json progression. Past the end
    of the list the burst stays on the last listed location. An empty
    progression list is treated as missing data and uses the default
    progression for the starting location."""
    if hit_count <= 0:
        return []
    section = data.get("combat", {}).get("burst_location_progression") if isinstance(data, dict) else None
    progression = None
    if isinstance(section, dict) and isinstance(section.get(starting_location), list):
        progression = section[starting_location]
    # An empty list is treated as missing data: both engines fall back
    # to the default progression for the starting location.
    if not progression:
        progression = _DEFAULT_BURST_PROGRESSION.get(starting_location, [starting_location])
    resolved = [_resolve_burst_token(str(token), starting_location) for token in progression]
    if hit_count <= len(resolved):
        return resolved[:hit_count]
    return resolved + [resolved[-1]] * (hit_count - len(resolved))


@dataclass(frozen=True)
class CriticalInjury:
    """One critical-injury table entry triggered by a hit (see
    data/criticals.json). `fatal` reports the entry's instant_death flag;
    combat applies that flag by killing the defender immediately."""
    severity: int
    location: str
    damage_type: str
    description: str
    effects: dict = field(default_factory=dict)
    fatal: bool = False

    @property
    def instant_death(self) -> bool:
        return self.fatal


def lookup_critical_injury(data, damage_type: str, location: str, severity: int):
    """Table entry for (damage_type, location, severity clamped to 1..10),
    or None when the data has no such entry."""
    if not isinstance(data, dict):
        return None
    entries = data.get("criticals", {}).get("critical_injuries") if isinstance(data.get("criticals"), dict) else None
    if not isinstance(entries, list):
        return None
    severity = min(10, max(1, int(severity)))
    for entry in entries:
        if (entry.get("damage_type") == damage_type and entry.get("location") == location
                and entry.get("severity") == severity):
            return CriticalInjury(
                severity=severity, location=location, damage_type=damage_type,
                description=str(entry.get("description", "")),
                effects=dict(entry.get("effects", {}) or {}),
                fatal=bool(entry.get("instant_death", False)))
    return None


def _armour_for(defender: Character, location: str) -> int:
    by_location = getattr(defender, "armour_by_location", None)
    if isinstance(by_location, dict) and location in by_location:
        return int(by_location[location])
    return defender.armour_rating


def _apply_single_hit(rng, data, attacker, defender, weapon, target, defender_braced,
                      location: str = "body"):
    """One damage roll + Toughness/armour/brace reduction. Returns
    (raw, damage, outcome, wrath_extra_dice, critical_injury_or_None).
    Armour is per-location when the defender has one for `location`.
    When the hit adds critical damage, a critical-injury entry is looked
    up by damage_type/location and the defender's cumulative critical
    total (clamped to 1..10). An instant_death entry kills the defender."""
    enabled, cap = lanterns_wrath_config(data)
    raw, extra = roll_damage_with_wrath(rng, weapon["damage"], target, enabled, cap)
    if weapon["type"] == "melee":
        raw += characteristic_bonus(attacker.characteristics["str"])
    raw -= characteristic_bonus(defender.characteristics["tgh"])
    armour_rating = _armour_for(defender, location)
    if weapon["penetration"] < armour_rating:
        raw -= armour_rating - weapon["penetration"]
    damage = max(0, raw)
    if defender_braced and damage:
        damage = max(0, damage // 2)  # braced: absorb half, rounded down
    outcome = defender.take_damage(damage)
    injury = None
    if outcome.critical_gained > 0:
        injury = lookup_critical_injury(data, str(weapon.get("damage_type", "impact")),
                                        location, outcome.critical_damage)
        if injury is not None and injury.fatal:
            outcome = _apply_instant_death(defender, outcome)
    return raw, damage, outcome, extra, injury


def _apply_instant_death(defender: Character, outcome):
    """Fill the critical pool and drop wounds so a fatal injury kills now."""
    defender.wounds = 0
    defender.critical_damage = defender.max_critical_damage
    return type(outcome)(
        outcome.wounds_lost, outcome.critical_gained, defender.critical_damage,
        True, True,
    )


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
    lanterns_wrath_extra_dice: int = 0
    hits: int = 0
    ammo_spent: int = 0
    jammed: bool = False
    empty_clip: bool = False
    hit_location: str = ""          # first hit's location; "" on a miss/dodge
    hit_locations: list = field(default_factory=list)   # one per hit, in order
    critical_injuries: list = field(default_factory=list)  # CriticalInjury entries triggered


def attack(data, rng, attacker: Character, defender: Character, weapon_id: str,
           modifiers: int = 0, defender_dodges: bool = False,
           defender_modifier: int = 0, defender_braced: bool = False,
           attacker_state: "CombatState | None" = None,
           defender_state: "CombatState | None" = None,
           all_out: bool = False) -> AttackResult:
    weapon = by_id(data["weapons"]["weapons"], weapon_id, "weapon")
    char_id = "ws" if weapon["type"] == "melee" else "bs"
    aim = _consume_aim(attacker_state)
    stored_all_out = _consume_all_out_bonus(attacker_state)
    all_out_bonus = 0
    if all_out or stored_all_out:
        if weapon["type"] != "melee":
            raise ValueError("all-out attack is melee only")
        all_out_bonus = stored_all_out or _tactical_config(data, "all_out_attack").get("bonus", 20)
        if attacker_state is not None:
            attacker_state.cannot_defend = True
    target = (attacker.characteristics[char_id] - difficulty_penalty(data, "normal")
              + modifiers + defender_modifier + aim + all_out_bonus
              + (_tactical_config(data, "defensive_stance").get("modifier", -20)
                 if defender_state is not None and defender_state.defensive_stance else 0))
    result = resolve_test(roll_d100(rng), target)
    if not result.success:
        return AttackResult(hit=False, test_roll=result.roll, test_target=target)
    if defender_dodges and not (defender_state is not None and defender_state.cannot_defend):
        dodge_target = defender.characteristics["agil"] - difficulty_penalty(data, "hard")
        if _dodge_succeeds(rng, dodge_target):
            return AttackResult(hit=False, dodged=True, test_roll=result.roll, test_target=target)
    location = hit_location(data, result.roll)
    raw, damage, outcome, extra, injury = _apply_single_hit(
        rng, data, attacker, defender, weapon, target, defender_braced, location)
    return AttackResult(hit=True, damage_roll=raw, damage_dealt=damage,
                        wounds_lost=outcome.wounds_lost,
                        critical_gained=outcome.critical_gained,
                        test_roll=result.roll, test_target=target,
                        lanterns_wrath_extra_dice=extra, hits=1,
                        hit_location=location, hit_locations=[location],
                        critical_injuries=[injury] if injury is not None else [])


def melee_attack(data, rng, attacker: Character, defender: Character, weapon_id: str,
                 attacker_state: "CombatState | None" = None,
                 defender_state: "CombatState | None" = None,
                 modifiers: int = 0, defender_dodges: bool = False,
                 defender_braced: bool = False, all_out: bool = False) -> AttackResult:
    weapon = by_id(data["weapons"]["weapons"], weapon_id, "weapon")
    if weapon["type"] != "melee":
        raise ValueError(f"melee_attack needs a melee weapon, not {weapon_id!r}")
    return attack(data, rng, attacker, defender, weapon_id, modifiers=modifiers,
                  defender_dodges=defender_dodges, defender_braced=defender_braced,
                  attacker_state=attacker_state, defender_state=defender_state, all_out=all_out)


def ranged_attack(data, rng, attacker: Character, defender: Character, weapon_id: str,
                  attacker_state: "CombatState | None" = None,
                  defender_state: "CombatState | None" = None,
                  fire_mode: str = "single", modifiers: int = 0,
                  defender_dodges: bool = False, defender_braced: bool = False) -> AttackResult:
    """Ranged attack with firing modes, ammo and jams.

    Single: 1 hit, 1 round. Semi/full: extra hits from degrees of
    success (see data/combat.json), capped at min(RoF, ammo spent), costing
    the RoF in rounds (or whatever remains). A natural roll at or above
    the mode's jam threshold jams the weapon (ammo still spent, no hits).
    Dodge is attempted once per burst; extra hits are not dodged
    individually. Aim is consumed when an attack roll is made.
    """
    weapon = by_id(data["weapons"]["weapons"], weapon_id, "weapon")
    if weapon["type"] != "ranged":
        raise ValueError(f"ranged_attack needs a ranged weapon, not {weapon_id!r}")
    mode = str(fire_mode).lower()
    rof = weapon_rof(weapon, mode)
    if rof <= 0:
        raise ValueError(f"weapon {weapon_id!r} does not support firing mode {fire_mode!r}")
    if attacker_state is None:
        attacker_state = CombatState()
    capacity = weapon_clip(weapon)
    # Clip 0 on a ranged weapon means a legacy/unlimited weapon: no ammo
    # tracking and never an empty clip.
    unlimited = capacity <= 0
    # Clip 0 never runs dry, but a jam still blocks fire until cleared.
    if attacker_state.is_jammed(weapon_id):
        return AttackResult(hit=False, jammed=True, test_roll=0, test_target=0)
    ammo = capacity if unlimited else attacker_state.ammo_in_clip(weapon_id, capacity)
    if not unlimited and ammo <= 0:
        return AttackResult(hit=False, empty_clip=True, test_roll=0, test_target=0)
    cfg = _firing_mode_config(data, mode)
    wanted = 1 if mode == "single" else rof
    spent = wanted if unlimited else min(wanted, ammo)
    if not unlimited:
        attacker_state.ammo_by_weapon[weapon_id] = ammo - spent
    aim = _consume_aim(attacker_state)
    target = (attacker.characteristics["bs"] - difficulty_penalty(data, "normal")
              + int(cfg.get("modifier", 0)) + modifiers + aim
              + (_tactical_config(data, "defensive_stance").get("modifier", -20)
                 if defender_state is not None and defender_state.defensive_stance else 0))
    result = resolve_test(roll_d100(rng), target)
    if result.roll >= int(cfg.get("jam_threshold", 96)):
        attacker_state.jammed_weapons.add(weapon_id)
        return AttackResult(hit=False, jammed=True, ammo_spent=spent,
                            test_roll=result.roll, test_target=target)
    if not result.success:
        return AttackResult(hit=False, ammo_spent=spent,
                            test_roll=result.roll, test_target=target)
    per = int(cfg.get("dos_per_extra_hit", 0) or 0)
    hits = 1 if mode == "single" or per <= 0 else min(rof, spent, 1 + result.degrees_of_success // per)
    if defender_dodges and not (defender_state is not None and defender_state.cannot_defend):
        dodge_target = defender.characteristics["agil"] - difficulty_penalty(data, "hard")
        if _dodge_succeeds(rng, dodge_target):
            return AttackResult(hit=False, dodged=True, ammo_spent=spent,
                                test_roll=result.roll, test_target=target)
    starting_location = hit_location(data, result.roll)
    locations = burst_hit_locations(data, starting_location, hits)
    total_raw = total_damage = total_wounds = total_crit = total_extra = 0
    injuries = []
    for location in locations:
        raw, damage, outcome, extra, injury = _apply_single_hit(
            rng, data, attacker, defender, weapon, target, defender_braced, location)
        total_raw += raw; total_damage += damage
        total_wounds += outcome.wounds_lost; total_crit += outcome.critical_gained
        total_extra += extra
        if injury is not None:
            injuries.append(injury)
    return AttackResult(hit=True, damage_roll=total_raw, damage_dealt=total_damage,
                        wounds_lost=total_wounds, critical_gained=total_crit,
                        test_roll=result.roll, test_target=target,
                        lanterns_wrath_extra_dice=total_extra, hits=hits, ammo_spent=spent,
                        hit_location=starting_location, hit_locations=locations,
                        critical_injuries=injuries)


def reload(data, state: "CombatState | None", weapon_id: str) -> int:
    """Refill a weapon's clip to capacity. Returns the action cost in
    reload_actions (recorded by the caller). Melee / unlimited weapons
    cost nothing. Does not clear a jam."""
    weapon = by_id(data["weapons"]["weapons"], weapon_id, "weapon")
    capacity = weapon_clip(weapon)
    if capacity <= 0 or state is None:
        return 0
    state.ammo_by_weapon[weapon_id] = capacity
    return weapon_reload_actions(weapon)


def clear_jam(state: "CombatState | None", weapon_id: str) -> bool:
    """Clear a weapon jam. Returns True if the weapon was jammed."""
    if state is None:
        return False
    was_jammed = weapon_id in state.jammed_weapons
    state.jammed_weapons.discard(weapon_id)
    return was_jammed


def half_aim(data, state: CombatState) -> int:
    bonus = _tactical_config(data, "half_aim").get("bonus", 10)
    state.aim_bonus = bonus
    return bonus


def full_aim(data, state: CombatState) -> int:
    bonus = _tactical_config(data, "full_aim").get("bonus", 20)
    state.aim_bonus = bonus
    return bonus


def all_out_attack(data, state: CombatState) -> int:
    """Melee only: +bonus on the attack and the attacker cannot dodge or
    parry until their next turn (CombatState.cannot_defend)."""
    bonus = _tactical_config(data, "all_out_attack").get("bonus", 20)
    state.cannot_defend = True
    state.all_out_bonus = bonus
    return bonus


def defensive_stance(data, state: CombatState) -> int:
    """Incoming attacks against this combatant suffer the stance
    modifier until their next turn. Returns the modifier."""
    modifier = _tactical_config(data, "defensive_stance").get("modifier", -20)
    state.defensive_stance = True
    return modifier


def start_turn(state: CombatState) -> None:
    state.start_turn()


def rally(data, rng, character: Character, state: "CombatState | None" = None):
    """Rally action: a Willpower test. Success clears the pinned flag."""
    modifier = _tactical_config(data, "rally").get("modifier", 0)
    result = roll_test(rng, character.characteristics["wp"] + modifier)
    if result.success and state is not None:
        state.pinned = False
    return result


@dataclass
class SuppressiveFireResult:
    success: bool = False
    jammed: bool = False
    empty_clip: bool = False
    ammo_spent: int = 0
    test_roll: int = 0
    test_target: int = 0
    pinned_targets: list = field(default_factory=list)  # names pinned by this action


def suppressive_fire(data, rng, attacker: Character, weapon_id: str,
                     attacker_state: "CombatState | None" = None,
                     targets=None, target_states=None, modifiers: int = 0) -> SuppressiveFireResult:
    """Suppressive fire with a full-auto-capable weapon: consumes the
    full-auto RoF (or remaining clip), BS test at the configured
    penalty; each target then makes a Willpower test at the configured
    penalty or becomes pinned. Jams apply exactly as for a burst."""
    weapon = by_id(data["weapons"]["weapons"], weapon_id, "weapon")
    if weapon["type"] != "ranged":
        raise ValueError(f"suppressive_fire needs a ranged weapon, not {weapon_id!r}")
    if weapon_rof(weapon, "full") <= 0:
        raise ValueError(f"weapon {weapon_id!r} does not support suppressive fire (no full-auto RoF)")
    if attacker_state is None:
        attacker_state = CombatState()
    targets = list(targets or [])
    if target_states is None:
        target_states = [None] * len(targets)
    else:
        target_states = list(target_states)
        if len(target_states) != len(targets):
            raise ValueError("suppressive_fire targets and target_states length mismatch")
    capacity = weapon_clip(weapon)
    unlimited = capacity <= 0
    if attacker_state.is_jammed(weapon_id):
        return SuppressiveFireResult(jammed=True)
    ammo = capacity if unlimited else attacker_state.ammo_in_clip(weapon_id, capacity)
    if not unlimited and ammo <= 0:
        return SuppressiveFireResult(empty_clip=True)
    cfg = _firing_mode_config(data, "full")
    spent = weapon_rof(weapon, "full") if unlimited else min(weapon_rof(weapon, "full"), ammo)
    if not unlimited:
        attacker_state.ammo_by_weapon[weapon_id] = ammo - spent
    sup = _tactical_config(data, "suppressive_fire")
    target_num = attacker.characteristics["bs"] + int(sup.get("bs_modifier", -20)) + modifiers
    result = resolve_test(roll_d100(rng), target_num)
    if result.roll >= int(cfg.get("jam_threshold", 94)):
        attacker_state.jammed_weapons.add(weapon_id)
        return SuppressiveFireResult(jammed=True, ammo_spent=spent,
                                     test_roll=result.roll, test_target=target_num)
    if not result.success:
        return SuppressiveFireResult(success=False, ammo_spent=spent,
                                     test_roll=result.roll, test_target=target_num)
    pinned = []
    for target_char, t_state in zip(targets, target_states):
        wp_target = target_char.characteristics["wp"] + int(sup.get("wp_modifier", -20))
        if not resolve_test(roll_d100(rng), wp_target).success and t_state is not None:
            t_state.pinned = True
            pinned.append(target_char.name)
    return SuppressiveFireResult(success=True, ammo_spent=spent,
                                 test_roll=result.roll, test_target=target_num,
                                 pinned_targets=pinned)


def _location_armour_from_template(data, template) -> dict:
    locations = []
    for band in data.get("combat", {}).get("hit_locations") or []:
        location = band.get("location") if isinstance(band, dict) else None
        if location and location not in locations:
            locations.append(location)
    if not locations:
        locations = ["head", "right_arm", "left_arm", "body", "right_leg", "left_leg"]
    raw = template.get("armour_by_location")
    rating = int(template.get("armour_rating", 0) or 0)
    if isinstance(raw, dict) and raw:
        return {location: int(raw.get(location, rating) or 0) for location in locations}
    return {location: rating for location in locations}


def make_enemy(data, rng, name, template_id: str) -> Character:
    template = by_id(data["enemies"]["enemies"], template_id, "enemy template")
    chars = dict(template["characteristics"])
    max_wounds = starting_wounds(data, rng, chars["tgh"], template.get("wounds_modifier", 0))
    by_location = _location_armour_from_template(data, template)
    rating = int(template.get("armour_rating", by_location.get("body", 0)) or 0)
    return Character(
        name=name, homeworld_id="n/a", career_id=template_id,
        characteristics=chars, skills={}, gear=list(template.get("gear", [])),
        max_wounds=max_wounds, wounds=max_wounds,
        max_critical_damage=data["combat"]["critical_damage"]["max"],
        fate_max=0, fate_current=0, armour_rating=rating, armour_by_location=by_location,
    )
