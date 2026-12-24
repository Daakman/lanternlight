"""XP advances, career ranks, talents, fate points, and corruption/insanity meters."""
from .data_loader import by_id

CORRUPTION_THRESHOLDS = (10, 20, 30, 40, 50, 60, 70, 80, 90, 100)
INSANITY_THRESHOLDS = CORRUPTION_THRESHOLDS

_FALLBACK_RANKS = (
    (1, 0, 499), (2, 500, 999), (3, 1000, 1999), (4, 2000, 2999),
    (5, 3000, 5999), (6, 6000, 7999), (7, 8000, 9999), (8, 10000, None),
)


def _next_threshold(data, advance_count: int):
    thresholds = data["careers"]["advance_thresholds_xp"]
    return thresholds[advance_count] if advance_count < len(thresholds) else None


def _norm(value: str) -> str:
    return "".join(ch for ch in str(value).lower() if ch.isalnum())


def _progression(data):
    if data and "progression" in data:
        return data["progression"]
    from .data_loader import load_all
    return load_all()["progression"]


def _talents(data):
    if data and "talents" in data:
        return data["talents"]["talents"]
    from .data_loader import load_all
    return load_all()["talents"]["talents"]


def _rank_bands(data=None):
    if data and "progression" in data:
        return [(b["rank"], b["xp_min"], b.get("xp_max")) for b in data["progression"]["career_ranks"]]
    try:
        prog = _progression(data)
        return [(b["rank"], b["xp_min"], b.get("xp_max")) for b in prog["career_ranks"]]
    except (FileNotFoundError, KeyError, OSError):
        return list(_FALLBACK_RANKS)


def _sync_xp_books(character):
    xp = getattr(character, "xp", 0) or 0
    spent = getattr(character, "xp_spent", 0) or 0
    total = getattr(character, "xp_total", 0) or 0
    if total < xp + spent:
        total = xp + spent
    available = max(0, total - spent)
    if xp > available:
        total = xp + spent
        available = xp
    character.xp_total = total
    character.xp_spent = spent
    character.xp = available


def _infer_skill_tier(bonus: int, present: bool) -> int:
    if bonus >= 20:
        return 3
    if bonus >= 10:
        return 2
    if present or bonus > 0:
        return 1
    return 0


def _talent_lookup(data):
    catalog = _talents(data)
    by_key = {}
    for talent in catalog:
        by_key[_norm(talent["id"])] = talent
        by_key[_norm(talent["name"])] = talent
    return catalog, by_key


def _owned_talent_count(character, talent, data) -> int:
    counts = getattr(character, "talent_counts", {}) or {}
    if talent["id"] in counts:
        return counts[talent["id"]]
    names = {_norm(t) for t in character.talents}
    if _norm(talent["id"]) in names or _norm(talent["name"]) in names:
        return 1
    return 0


def _has_skill(character, skill_id: str) -> bool:
    tiers = getattr(character, "skill_tiers", {}) or {}
    if tiers.get(skill_id, 0) >= 1:
        return True
    return skill_id in character.skills


def _scheme(data, career_id):
    return _progression(data)["career_schemes"][career_id]


def _unlocked(scheme, rank: int, key: str):
    unlocked = []
    seen = set()
    ranks = scheme["ranks"]
    for r in range(1, rank + 1):
        for item in ranks[str(r)].get(key, []):
            if item not in seen:
                seen.add(item)
                unlocked.append(item)
    return unlocked


def _aptitude(scheme, char_id: str) -> str:
    if char_id in scheme.get("primary_characteristics", []):
        return "primary"
    if char_id in scheme.get("secondary_characteristics", []):
        return "secondary"
    return "unaligned"


def ensure_progression_state(character, data=None):
    """Fill additive progression fields on new or legacy characters."""
    if not hasattr(character, "xp_total"):
        character.xp_total = 0
    if not hasattr(character, "xp_spent"):
        character.xp_spent = 0
    if not hasattr(character, "career_rank"):
        character.career_rank = 1
    if not hasattr(character, "career_rank_title"):
        character.career_rank_title = ""
    if not hasattr(character, "skill_tiers") or character.skill_tiers is None:
        character.skill_tiers = {}
    if not hasattr(character, "talent_counts") or character.talent_counts is None:
        character.talent_counts = {}
    _sync_xp_books(character)
    for skill_id, bonus in character.skills.items():
        character.skill_tiers.setdefault(skill_id, _infer_skill_tier(bonus, True))
    if data is not None:
        _, lookup = _talent_lookup(data)
        for entry in character.talents:
            talent = lookup.get(_norm(entry))
            key = talent["id"] if talent else entry
            character.talent_counts.setdefault(key, 1)
    else:
        for entry in character.talents:
            character.talent_counts.setdefault(entry, 1)
    rank_info = get_career_rank(character.xp_total, character.career_id, data)
    character.career_rank = rank_info["rank"]
    character.career_rank_title = rank_info["title"]
    return character


def get_career_rank(xp_total: int, career_id=None, data=None):
    """Return rank number and career-specific title for a lifetime XP total."""
    if xp_total < 0:
        raise ValueError("xp_total must be >= 0")
    rank = 1
    xp_min, xp_max = 0, 499
    for band_rank, band_min, band_max in _rank_bands(data):
        if xp_total >= band_min and (band_max is None or xp_total <= band_max):
            rank, xp_min, xp_max = band_rank, band_min, band_max
            break
        if band_max is None and xp_total >= band_min:
            rank, xp_min, xp_max = band_rank, band_min, band_max
    title = f"Rank {rank}"
    if career_id and data and "progression" in data:
        titles = data["progression"]["rank_titles"].get(career_id)
        if titles:
            title = titles[rank - 1]
    elif career_id:
        try:
            titles = _progression(data)["rank_titles"].get(career_id)
            if titles:
                title = titles[rank - 1]
        except (FileNotFoundError, KeyError, OSError):
            pass
    return {"rank": rank, "title": title, "xp_min": xp_min, "xp_max": xp_max, "xp_total": xp_total}


def advance_characteristic(data, character, characteristic_id: str) -> bool:
    ensure_progression_state(character, data)
    count = character.characteristic_advances.get(characteristic_id, 0)
    cost = _next_threshold(data, count)
    if cost is None or character.xp < cost:
        return False
    character.xp -= cost
    character.xp_spent += cost
    character.characteristics[characteristic_id] += 10
    character.characteristic_advances[characteristic_id] = count + 1
    return True


def advance_skill(data, character, skill_id: str) -> bool:
    by_id(data["skills"]["skills"], skill_id, "skill")
    ensure_progression_state(character, data)
    count = character.skill_advances.get(skill_id, 0)
    cost = _next_threshold(data, count)
    if cost is None or character.xp < cost:
        return False
    character.xp -= cost
    character.xp_spent += cost
    character.skills[skill_id] = character.skills.get(skill_id, 0) + 10
    character.skill_advances[skill_id] = count + 1
    character.skill_tiers[skill_id] = _infer_skill_tier(character.skills[skill_id], True)
    return True


def award_xp(character, amount: int, data=None) -> None:
    if amount < 0:
        raise ValueError("xp award must be >= 0")
    ensure_progression_state(character, data)
    character.xp_total += amount
    character.xp = character.xp_total - character.xp_spent
    rank_info = get_career_rank(character.xp_total, character.career_id, data)
    character.career_rank = rank_info["rank"]
    character.career_rank_title = rank_info["title"]


def _check(ok, reason="", cost=None, **extra):
    result = {"ok": ok, "reason": reason, "cost": cost}
    result.update(extra)
    return result


def can_buy_characteristic_advance(character, char_id, data):
    ensure_progression_state(character, data)
    chars = {c["id"] for c in data["characteristics"]["characteristics"]}
    if char_id not in chars:
        return _check(False, f"unknown characteristic: {char_id}")
    scheme = _scheme(data, character.career_id)
    unlocked = _unlocked(scheme, character.career_rank, "characteristics")
    if char_id not in unlocked:
        return _check(False, f"{char_id} is not unlocked at rank {character.career_rank}")
    cfg = data["progression"]["characteristic_advance"]
    count = character.characteristic_advances.get(char_id, 0)
    if count >= cfg["max_advances"]:
        return _check(False, f"{char_id} already has the maximum {cfg['max_advances']} advances")
    aptitude = _aptitude(scheme, char_id)
    cost = cfg["costs"][aptitude][count]
    tier = cfg["tiers"][count]
    if character.xp_available < cost:
        return _check(False, "insufficient XP", cost=cost, aptitude=aptitude, tier=tier["id"])
    return _check(True, "", cost=cost, aptitude=aptitude, tier=tier["id"], bonus=cfg["bonus_per_advance"])


def buy_characteristic_advance(character, char_id, data) -> bool:
    check = can_buy_characteristic_advance(character, char_id, data)
    if not check["ok"]:
        return False
    cost = check["cost"]
    character.xp_spent += cost
    character.xp = character.xp_total - character.xp_spent
    bonus = data["progression"]["characteristic_advance"]["bonus_per_advance"]
    character.characteristics[char_id] += bonus
    character.characteristic_advances[char_id] = character.characteristic_advances.get(char_id, 0) + 1
    return True


def can_buy_skill_advance(character, skill_id, data, tier=None):
    ensure_progression_state(character, data)
    try:
        by_id(data["skills"]["skills"], skill_id, "skill")
    except KeyError:
        return _check(False, f"unknown skill: {skill_id}")
    scheme = _scheme(data, character.career_id)
    unlocked = _unlocked(scheme, character.career_rank, "skills")
    if skill_id not in unlocked:
        return _check(False, f"{skill_id} is not unlocked at rank {character.career_rank}")
    current = character.skill_tiers.get(skill_id, 0)
    max_tier = data["progression"]["skill_training"]["max_tier"]
    next_tier = current + 1
    if current >= max_tier:
        return _check(False, f"{skill_id} is already at +20")
    if tier is not None and tier != next_tier:
        return _check(False, "must buy skill tiers in order (Trained, then +10, then +20)")
    career_skill = skill_id in unlocked
    cost_key = "career" if career_skill else "non_career"
    cost = data["progression"]["skill_training"]["costs"][cost_key][next_tier - 1]
    tier_info = data["progression"]["skill_training"]["tiers"][next_tier - 1]
    if character.xp_available < cost:
        return _check(False, "insufficient XP", cost=cost, next_tier=next_tier, tier_name=tier_info["name"])
    return _check(True, "", cost=cost, next_tier=next_tier, tier_name=tier_info["name"], bonus=tier_info["bonus"])


def buy_skill_advance(character, skill_id, data, tier=None) -> bool:
    check = can_buy_skill_advance(character, skill_id, data, tier=tier)
    if not check["ok"]:
        return False
    cost = check["cost"]
    next_tier = check["next_tier"]
    character.xp_spent += cost
    character.xp = character.xp_total - character.xp_spent
    character.skill_tiers[skill_id] = next_tier
    if next_tier == 1:
        character.skills.setdefault(skill_id, 0)
    else:
        character.skills[skill_id] = character.skills.get(skill_id, 0) + 10
    character.skill_advances[skill_id] = next_tier
    return True


def _meets_talent_prereqs(character, talent, data):
    prereq = talent.get("prerequisites") or {}
    min_rank = prereq.get("min_rank")
    if min_rank and character.career_rank < min_rank:
        return f"requires rank {min_rank}"
    for cid, minimum in (prereq.get("characteristics") or {}).items():
        if character.characteristics.get(cid, 0) < minimum:
            return f"requires {cid} {minimum}"
    for skill_id in prereq.get("skills") or []:
        if not _has_skill(character, skill_id):
            return f"requires skill {skill_id}"
    _, lookup = _talent_lookup(data)
    for req in prereq.get("talents") or []:
        needed = lookup.get(_norm(req))
        if needed is None or _owned_talent_count(character, needed, data) < 1:
            return f"requires talent {req}"
    return None


def can_buy_talent(character, talent_id, data):
    ensure_progression_state(character, data)
    catalog, lookup = _talent_lookup(data)
    talent = lookup.get(_norm(talent_id))
    if talent is None:
        return _check(False, f"unknown talent: {talent_id}")
    scheme = _scheme(data, character.career_id)
    unlocked = _unlocked(scheme, character.career_rank, "talents")
    if talent["id"] not in unlocked:
        return _check(False, f"{talent['id']} is not unlocked at rank {character.career_rank}")
    owned = _owned_talent_count(character, talent, data)
    if owned and not talent["repeatable"]:
        return _check(False, f"{talent['id']} is already owned")
    max_ranks = talent.get("max_ranks")
    if talent["repeatable"] and max_ranks is not None and owned >= max_ranks:
        return _check(False, f"{talent['id']} already at max ranks ({max_ranks})")
    missing = _meets_talent_prereqs(character, talent, data)
    if missing:
        return _check(False, missing, cost=talent["xp_cost"])
    if character.xp_available < talent["xp_cost"]:
        return _check(False, "insufficient XP", cost=talent["xp_cost"])
    return _check(True, "", cost=talent["xp_cost"], talent=talent["id"], repeatable=talent["repeatable"])


def _apply_talent_effects(character, talent):
    effects = talent.get("effects") or {}
    wounds = effects.get("max_wounds")
    if isinstance(wounds, int) and wounds:
        character.max_wounds += wounds
        character.wounds += wounds
    bonuses = effects.get("skill_bonus") or {}
    for skill_id, bonus in bonuses.items():
        character.skills[skill_id] = character.skills.get(skill_id, 0) + bonus
        character.skill_tiers[skill_id] = max(character.skill_tiers.get(skill_id, 0),
                                              _infer_skill_tier(character.skills[skill_id], True))


def buy_talent(character, talent_id, data) -> bool:
    check = can_buy_talent(character, talent_id, data)
    if not check["ok"]:
        return False
    catalog, lookup = _talent_lookup(data)
    talent = lookup[_norm(talent_id)]
    cost = talent["xp_cost"]
    character.xp_spent += cost
    character.xp = character.xp_total - character.xp_spent
    count = _owned_talent_count(character, talent, data) + 1
    character.talent_counts[talent["id"]] = count
    if talent["id"] not in character.talents and talent["name"] not in character.talents:
        character.talents.append(talent["id"])
    _apply_talent_effects(character, talent)
    return True


def list_available_advances(character, data):
    """Structured buy list for a future character-sheet / level-up UI."""
    ensure_progression_state(character, data)
    scheme = _scheme(data, character.career_id)
    characteristics = []
    for char_id in _unlocked(scheme, character.career_rank, "characteristics"):
        check = can_buy_characteristic_advance(character, char_id, data)
        characteristics.append({
            "id": char_id,
            "advances": character.characteristic_advances.get(char_id, 0),
            "aptitude": _aptitude(scheme, char_id),
            "cost": check.get("cost"),
            "tier": check.get("tier"),
            "eligible": check["ok"],
            "reason": check["reason"],
        })
    skills = []
    for skill_id in _unlocked(scheme, character.career_rank, "skills"):
        check = can_buy_skill_advance(character, skill_id, data)
        skills.append({
            "id": skill_id,
            "tier": character.skill_tiers.get(skill_id, 0),
            "next_tier": check.get("next_tier"),
            "next_tier_name": check.get("tier_name"),
            "cost": check.get("cost"),
            "eligible": check["ok"],
            "reason": check["reason"],
        })
    talents = []
    catalog, _ = _talent_lookup(data)
    by_id_map = {t["id"]: t for t in catalog}
    for talent_id in _unlocked(scheme, character.career_rank, "talents"):
        check = can_buy_talent(character, talent_id, data)
        talent = by_id_map[talent_id]
        talents.append({
            "id": talent_id,
            "name": talent["name"],
            "cost": talent["xp_cost"],
            "owned": _owned_talent_count(character, talent, data),
            "repeatable": talent["repeatable"],
            "eligible": check["ok"],
            "reason": check["reason"],
        })
    return {
        "career_id": character.career_id,
        "career_rank": character.career_rank,
        "career_rank_title": character.career_rank_title,
        "xp_total": character.xp_total,
        "xp_spent": character.xp_spent,
        "xp_available": character.xp_available,
        "characteristics": characteristics,
        "skills": skills,
        "talents": talents,
    }


def spend_fate(character) -> bool:
    if character.fate_current <= 0:
        return False
    character.fate_current -= 1
    return True


def _apply_meter(character, attr, amount, thresholds):
    if amount < 0:
        raise ValueError("meter gain must be >= 0")
    old = getattr(character, attr)
    new = min(100, old + amount)
    setattr(character, attr, new)
    return [t for t in thresholds if old < t <= new]


def gain_corruption(character, amount: int):
    """Returns thresholds crossed (each triggers a consequence in Phase 2+)."""
    return _apply_meter(character, "corruption", amount, CORRUPTION_THRESHOLDS)


def gain_insanity(character, amount: int):
    return _apply_meter(character, "insanity", amount, INSANITY_THRESHOLDS)
