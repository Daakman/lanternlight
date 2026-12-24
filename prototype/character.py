"""Character generation and state. Data-driven: everything comes from data/*.json."""
from dataclasses import dataclass, field

from .data_loader import by_id, difficulty_penalty
from .dice import characteristic_bonus, roll_die, roll_test, TestResult


@dataclass(frozen=True)
class DamageOutcome:
    """Result of one hit (Phase 1.1): damage past remaining wounds spills
    into the separate critical-damage pool instead of killing outright."""
    wounds_lost: int
    critical_gained: int
    critical_damage: int        # new total in the critical pool
    incapacitated: bool
    dead: bool


def starting_wounds(data, rng, toughness_value: int, modifier: int = 0) -> int:
    """Phase 1.1 wounds-buffer: base + toughness bonus + dice + modifier.
    Roughly 8-16 at creation instead of a d5-only 1-7 model."""
    cfg = data["combat"]["starting_wounds"]
    total = cfg["base"] + cfg["per_toughness_bonus"] * characteristic_bonus(toughness_value)
    for _ in range(cfg.get("die_count", 1)):
        total += roll_die(rng, cfg["die_sides"])
    return max(cfg.get("modifier_floor", 1), total + modifier)


@dataclass
class Character:
    name: str
    homeworld_id: str
    career_id: str
    characteristics: dict          # id -> int (percentage)
    skills: dict                   # id -> bonus (multiple of 10)
    talents: list = field(default_factory=list)
    traits: list = field(default_factory=list)
    gear: list = field(default_factory=list)
    max_wounds: int = 1
    wounds: int = 1
    critical_damage: int = 0          # Phase 1.1 pool; >= max_critical_damage = dead
    max_critical_damage: int = 10
    corruption: int = 0
    insanity: int = 0
    xp: int = 0
    armour_rating: int = 0
    # Optional per-location armour (location -> rating); a location absent
    # here falls back to armour_rating when a hit lands on it.
    armour_by_location: dict = field(default_factory=dict)
    psychic: bool = False
    characteristic_advances: dict = field(default_factory=dict)
    skill_advances: dict = field(default_factory=dict)
    characteristic_id_by_name: dict = field(default_factory=dict, repr=False)
    xp_total: int = 0
    xp_spent: int = 0
    career_rank: int = 1
    career_rank_title: str = ""
    skill_tiers: dict = field(default_factory=dict)
    talent_counts: dict = field(default_factory=dict)
    blights: list = field(default_factory=list)
    disorders: list = field(default_factory=list)
    lost_to_hollow: bool = False
    mind_shattered: bool = False
    channel_rating: int = 0
    known_powers: list = field(default_factory=list)
    sustained_powers: list = field(default_factory=list)
    fate_max: int = 2
    fate_current: int = 2
    fatigue: int = 0
    conditions: dict = field(default_factory=dict)
    inventory: list = field(default_factory=list)
    equipped_armour: list = field(default_factory=list)
    equipped_gear: list = field(default_factory=list)
    crowns: int = 0
    consumable_uses: dict = field(default_factory=dict)
    influence: int = 25

    @property
    def xp_available(self) -> int:
        return max(0, self.xp_total - self.xp_spent)

    @property
    def dead(self) -> bool:
        return self.critical_damage >= self.max_critical_damage

    @property
    def incapacitated(self) -> bool:
        return self.wounds <= 0 or self.dead

    @property
    def condition(self) -> str:
        """Phase 1.1 simple effects (full crit tables are Phase 2+)."""
        if self.dead:
            return "dead"
        if self.wounds <= 0:
            return "down"
        if self.critical_damage >= 5:
            return "severely wounded"
        if self.critical_damage > 0 or self.wounds < self.max_wounds:
            return "wounded"
        return "unhurt"

    def bonus(self, characteristic_id: str) -> int:
        return characteristic_bonus(self.characteristics[characteristic_id])

    def skill_test(self, data, rng, skill_id: str, difficulty: str = "normal",
                   modifiers: int = 0, assisted: bool = False) -> TestResult:
        skill = by_id(data["skills"]["skills"], skill_id, "skill")
        target = (self.characteristics[skill["characteristic"]]
                  + self.skills.get(skill_id, 0)
                  - difficulty_penalty(data, difficulty)
                  + modifiers
                  + (10 if assisted else 0))
        return roll_test(rng, target)

    def take_damage(self, amount: int) -> DamageOutcome:
        """Apply post-armour damage. Damage up to remaining wounds reduces
        wounds; any excess fills the critical-damage pool (capped)."""
        if amount <= 0:
            return DamageOutcome(0, 0, self.critical_damage, self.incapacitated, self.dead)
        wounds_lost = min(amount, max(self.wounds, 0))
        excess = amount - wounds_lost
        self.wounds = max(0, self.wounds - wounds_lost)
        gained = min(excess, max(self.max_critical_damage - self.critical_damage, 0))
        self.critical_damage += gained
        return DamageOutcome(wounds_lost, gained, self.critical_damage,
                             self.incapacitated, self.dead)

    def __str__(self):
        stats = " ".join(f"{k.upper()} {v}" for k, v in self.characteristics.items())
        return (f"{self.name} — {self.career_id} ({self.homeworld_id}) | {stats} | "
                f"Wounds {max(self.wounds, 0)}/{self.max_wounds} | Crit {self.critical_damage}/{self.max_critical_damage} ({self.condition}) | "
                f"Fate {self.fate_current}/{self.fate_max} | Corruption {self.corruption} | Insanity {self.insanity}")


def character_to_dict(character: Character) -> dict:
    """JSON-serialisable snapshot for save/load (Phase 2)."""
    return {
        "name": character.name, "homeworld_id": character.homeworld_id,
        "career_id": character.career_id,
        "characteristics": dict(character.characteristics),
        "skills": dict(character.skills), "talents": list(character.talents),
        "traits": list(character.traits), "gear": list(character.gear),
        "max_wounds": character.max_wounds, "wounds": character.wounds,
        "critical_damage": character.critical_damage,
        "max_critical_damage": character.max_critical_damage,
        "corruption": character.corruption, "insanity": character.insanity,
        "xp": character.xp,
        "armour_rating": character.armour_rating,
        "armour_by_location": dict(character.armour_by_location), "psychic": character.psychic,
        "characteristic_advances": dict(character.characteristic_advances),
        "skill_advances": dict(character.skill_advances),
        "xp_total": character.xp_total, "xp_spent": character.xp_spent,
        "career_rank": character.career_rank, "career_rank_title": character.career_rank_title,
        "skill_tiers": dict(character.skill_tiers),
        "talent_counts": dict(character.talent_counts),
        "blights": list(character.blights),
        "disorders": [dict(entry) if isinstance(entry, dict) else entry for entry in character.disorders],
        "lost_to_hollow": bool(character.lost_to_hollow),
        "mind_shattered": bool(character.mind_shattered),
        "channel_rating": int(getattr(character, "channel_rating", 0) or 0),
        "known_powers": list(getattr(character, "known_powers", []) or []),
        "sustained_powers": list(getattr(character, "sustained_powers", []) or []),
        "fate_max": int(getattr(character, "fate_max", 2) or 0),
        "fate_current": int(getattr(character, "fate_current", 2) or 0),
        "fatigue": int(getattr(character, "fatigue", 0) or 0),
        "conditions": dict(getattr(character, "conditions", {}) or {}),
        "inventory": list(getattr(character, "inventory", []) or []),
        "equipped_armour": list(getattr(character, "equipped_armour", []) or []),
        "equipped_gear": list(getattr(character, "equipped_gear", []) or []),
        "crowns": int(getattr(character, "crowns", 0) or 0),
        "consumable_uses": dict(getattr(character, "consumable_uses", {}) or {}),
        "influence": int(getattr(character, "influence", 25) or 0),
    }


def fate_from_payload(payload: dict | None, default: int = 2) -> tuple[int, int]:
    """Read Lantern-Sparks from a serialized character or snapshot.

    Older payloads that only have ``fate_points`` hydrate both current and
    max from that legacy pool. New payloads use ``fate_current`` / ``fate_max``.
    """
    payload = dict(payload or {})
    has_max = "fate_max" in payload and payload.get("fate_max") is not None
    has_current = "fate_current" in payload and payload.get("fate_current") is not None
    has_legacy = "fate_points" in payload and payload.get("fate_points") is not None
    if has_max:
        fate_max = int(payload.get("fate_max") or 0)
    elif not has_current and has_legacy:
        fate_max = int(payload.get("fate_points") or 0)
    else:
        fate_max = default
    if has_current:
        fate_current = int(payload.get("fate_current") or 0)
    elif has_max:
        fate_current = fate_max
    elif has_legacy:
        fate_current = int(payload.get("fate_points") or 0)
    else:
        fate_current = default
    return max(0, fate_max), max(0, fate_current)


def character_from_dict(data, payload: dict) -> Character:
    payload = dict(payload)
    fate_max, fate_current = fate_from_payload(payload)
    payload.pop("fate_points", None)
    payload["fate_max"] = fate_max
    payload["fate_current"] = fate_current
    character = Character(
        **{k: payload[k] for k in payload if k != "characteristic_id_by_name"},
        characteristic_id_by_name={c["abbr"]: c["id"] for c in data["characteristics"]["characteristics"]},
    )
    from .progression import ensure_progression_state
    from .corruption import ensure_affliction_state
    from .powers import ensure_powers_state
    from .fate import ensure_fate_state
    from .conditions import ensure_condition_state
    from .equipment import ensure_equipment_state
    from .investigation import ensure_investigation_state
    ensure_progression_state(character, data)
    ensure_affliction_state(character)
    ensure_powers_state(character)
    ensure_fate_state(character, data)
    ensure_condition_state(character)
    ensure_equipment_state(character)
    ensure_investigation_state(character, data)
    return character


def default_allocation(data, homeworld, career):
    """Six +5s: two each to the two most-modified characteristics, one each
    to the next two. Deterministic and sensible for demos/tests."""
    totals = {}
    for src in (homeworld, career):
        for cid, mod in src.get("characteristic_modifiers", {}).items():
            totals[cid] = totals.get(cid, 0) + mod
    ranked = sorted(totals, key=lambda cid: totals[cid], reverse=True)
    # Keep only real characteristic ids (all modifiers in data are valid).
    valid = {c["id"] for c in data["characteristics"]["characteristics"]}
    ranked = [cid for cid in ranked if cid in valid]
    for cid in ("ws", "bs", "agil", "per", "wp", "fel", "str", "tgh", "int"):
        if cid not in ranked:
            ranked.append(cid)
    allocation = []
    for cid in ranked[:2]:
        allocation += [cid, cid]
    for cid in ranked[2:4]:
        allocation.append(cid)
    return allocation[:6]


def generate_character(data, rng, name, homeworld_id, career_id, allocations=None) -> Character:
    homeworld = by_id(data["homeworlds"]["homeworlds"], homeworld_id, "homeworld")
    career = by_id(data["careers"]["careers"], career_id, "career")
    if allocations is None:
        allocations = default_allocation(data, homeworld, career)
    if len(allocations) != data["characteristics"]["allocation_points"]:
        raise ValueError(f"need exactly {data['characteristics']['allocation_points']} allocations")
    from collections import Counter
    counts = Counter(allocations)
    for cid, n in counts.items():
        if n * data["characteristics"]["allocation_step"] > data["characteristics"]["max_allocation_per_characteristic"]:
            raise ValueError(f"too many allocations to {cid} (max +{data['characteristics']['max_allocation_per_characteristic']})")

    chars = {c["id"]: data["characteristics"]["base_value"] for c in data["characteristics"]["characteristics"]}
    for src in (homeworld, career):
        for cid, mod in src.get("characteristic_modifiers", {}).items():
            chars[cid] += mod
    for cid in allocations:
        chars[cid] += data["characteristics"]["allocation_step"]

    skills = dict(homeworld.get("starting_skills", {}))
    for skill_id, bonus in career.get("starting_skills", {}).items():
        skills[skill_id] = max(skills.get(skill_id, 0), bonus)

    max_wounds = starting_wounds(data, rng, chars["tgh"], homeworld.get("wounds_modifier", 0))
    armour = 0
    for item in career.get("starting_gear", []):
        armour = max(armour, data["weapons"]["armour_ratings"].get(item, {}).get("rating", 0))

    character = Character(
        name=name, homeworld_id=homeworld_id, career_id=career_id,
        characteristics=chars, skills=skills,
        talents=list(dict.fromkeys(career.get("starting_talents", []))),
        traits=list(homeworld.get("traits", [])),
        gear=list(career.get("starting_gear", [])),
        max_wounds=max_wounds, wounds=max_wounds,
        max_critical_damage=data["combat"]["critical_damage"]["max"],
        fate_max=int(data["fate"].get("starting_fate_max", 2) or 0),
        fate_current=int(data["fate"].get("starting_fate_max", 2) or 0),
        armour_rating=armour, psychic=bool(career.get("psychic", False)),
        characteristic_id_by_name={c["abbr"]: c["id"] for c in data["characteristics"]["characteristics"]},
    )
    from .progression import ensure_progression_state
    from .corruption import ensure_affliction_state
    from .powers import ensure_powers_state
    from .fate import ensure_fate_state
    from .conditions import ensure_condition_state
    from .equipment import ensure_equipment_state
    from .investigation import ensure_investigation_state
    ensure_progression_state(character, data)
    ensure_affliction_state(character)
    ensure_powers_state(character)
    ensure_fate_state(character, data)
    ensure_condition_state(character)
    ensure_equipment_state(character)
    ensure_investigation_state(character, data)
    return character
