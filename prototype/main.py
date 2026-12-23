"""Phase 1 demo: generate an acolyte, run skill tests, fight an encounter.

Usage:
    python -m prototype.main --demo --seed 42     # scripted, reproducible
    python -m prototype.main                      # interactive prompts
"""
import argparse
import random
import sys
from .data_loader import by_id, load_all
from .character import generate_character
from .combat import (CombatState, clear_jam, make_enemy, melee_attack,
                     ranged_attack, reload, resolve_initiative, start_turn,
                     weapon_clip)
from .progression import award_xp, gain_corruption


def _combat_state_for(states, actor):
    key = id(actor)
    if key not in states:
        states[key] = CombatState()
    return states[key]


def _weapon_record(data, weapon_id):
    return by_id(data["weapons"]["weapons"], weapon_id, "weapon")


def resolve_live_attack(data, rng, attacker, defender, weapon_id, attacker_state,
                        defender_state=None, modifiers=0, defender_dodges=False,
                        defender_modifier=0, defender_braced=False, fire_mode="single"):
    """Live adventure combat: melee uses melee_attack; ranged uses
    ranged_attack so firing modes, ammo and jams apply. A jammed weapon
    is cleared instead of firing; an empty clip is reloaded instead of
    firing. Returns (result_or_None, status) where status is
    'attack', 'cleared_jam', or 'reloaded'."""
    weapon = _weapon_record(data, weapon_id)
    if weapon["type"] == "ranged":
        if attacker_state.is_jammed(weapon_id):
            clear_jam(attacker_state, weapon_id)
            return None, "cleared_jam"
        capacity = weapon_clip(weapon)
        if capacity > 0 and attacker_state.ammo_in_clip(weapon_id, capacity) <= 0:
            reload(data, attacker_state, weapon_id)
            return None, "reloaded"
        return ranged_attack(
            data, rng, attacker, defender, weapon_id,
            attacker_state=attacker_state, defender_state=defender_state,
            fire_mode=fire_mode, modifiers=modifiers + defender_modifier,
            defender_dodges=defender_dodges, defender_braced=defender_braced,
        ), "attack"
    return melee_attack(
        data, rng, attacker, defender, weapon_id,
        attacker_state=attacker_state, defender_state=defender_state,
        modifiers=modifiers + defender_modifier, defender_dodges=defender_dodges,
        defender_braced=defender_braced,
    ), "attack"


def _live_attack_status_text(status, actor_name, target_name, weapon_id):
    if status == "cleared_jam":
        return f"  {actor_name} clears a jam on {weapon_id} instead of attacking {target_name}."
    if status == "reloaded":
        return f"  {actor_name} reloads {weapon_id} instead of attacking {target_name}."
    return None


def pick_weapon(character, data):
    for item in character.gear:
        try:
            if item in {w["id"] for w in data["weapons"]["weapons"]}:
                return item
        except KeyError:
            pass
    return data["weapons"]["weapons"][0]["id"]


def run_encounter(data, rng, player, enemies, interactive=False, player_hit_modifier=20):
    """Simple auto/interactive loop. Player attacks living enemies;
    each living enemy attacks the player. Returns rounds fought.
    Phase 2.1: player attacks get +20 (first-fight pacing)."""
    round_no = 0
    combat_states = {}
    while not player.incapacitated and any(not e.incapacitated for e in enemies):
        round_no += 1
        order = resolve_initiative(rng, [player, *enemies])
        print(f"\n-- Round {round_no} -- initiative: " + ", ".join(c.name for c in order))
        for actor in order:
            if actor.incapacitated:
                continue
            start_turn(_combat_state_for(combat_states, actor))
            if actor is player:
                living = [e for e in enemies if not e.incapacitated]
                if not living:
                    break
                if interactive:
                    for i, e in enumerate(living, 1):
                        print(f"  {i}. {e} (weapon: {next((w for w in e.gear if w in {x['id'] for x in data['weapons']['weapons']}), 'combat_stick')})")
                    choice = input(f"Attack target [1-{len(living)}] (default 1): ").strip()
                    target = living[int(choice) - 1] if choice.isdigit() and 1 <= int(choice) <= len(living) else living[0]
                else:
                    target = living[0]
                weapon_id = pick_weapon(player, data)
                res, status = resolve_live_attack(
                    data, rng, player, target, weapon_id,
                    _combat_state_for(combat_states, player),
                    defender_state=_combat_state_for(combat_states, target),
                    modifiers=player_hit_modifier, defender_dodges=True)
                skip = _live_attack_status_text(status, player.name, target.name, weapon_id)
                if skip:
                    print(skip)
                    continue
                outcome = ("JAMMED" if res.jammed else "EMPTY" if res.empty_clip
                           else "DODGED" if res.dodged else "HIT" if res.hit else "miss")
                print(f"  {player.name} attacks {target.name}: roll {res.test_roll} vs {res.test_target} "
                      f"-> {outcome}"
                      + (f" damage {res.damage_dealt} (wounds {res.wounds_lost}, crit +{res.critical_gained}, {target.name} now {max(target.wounds, 0)}/{target.max_wounds} wounds)" if res.hit else ""))
            else:
                weapon_id = next((w for w in actor.gear if w in {x["id"] for x in data["weapons"]["weapons"]}), "combat_stick")
                res, status = resolve_live_attack(
                    data, rng, actor, player, weapon_id,
                    _combat_state_for(combat_states, actor),
                    defender_state=_combat_state_for(combat_states, player),
                    defender_dodges=False)
                skip = _live_attack_status_text(status, actor.name, player.name, weapon_id)
                if skip:
                    print(skip)
                    continue
                outcome = ("JAMMED" if res.jammed else "EMPTY" if res.empty_clip
                           else "HIT" if res.hit else "miss")
                print(f"  {actor.name} attacks {player.name}: roll {res.test_roll} vs {res.test_target} "
                      f"-> {outcome}"
                      + (f" damage {res.damage_dealt} (wounds {res.wounds_lost}, crit +{res.critical_gained}, {player.name} now {max(player.wounds, 0)}/{player.max_wounds} wounds)" if res.hit else ""))
    print("\nOutcome:", ("Player dead." if player.dead else "Player down." if player.incapacitated else "All hostiles down."))
    return round_no


def main(argv=None):
    parser = argparse.ArgumentParser(description="Phase 1 rules engine demo")
    parser.add_argument("--demo", action="store_true", help="scripted, non-interactive run")
    parser.add_argument("--seed", type=int, default=None)
    args = parser.parse_args(argv)
    rng = random.Random(args.seed)
    data = load_all()

    if args.demo:
        homeworld_id, career_id, allocations = "blight_world", "line_trooper", None
        name = "Acolyte Vess"
    else:
        print("Homeworlds:", ", ".join(h["id"] for h in data["homeworlds"]["homeworlds"]))
        homeworld_id = input("Homeworld: ").strip() or "blight_world"
        print("Careers:", ", ".join(c["id"] for c in data["careers"]["careers"]))
        career_id = input("Career: ").strip() or "line_trooper"
        name = input("Name [Acolyte Vess]: ").strip() or "Acolyte Vess"
        allocations = None

    player = generate_character(data, rng, name, homeworld_id, career_id, allocations)
    print("\nGenerated character:")
    print(" ", player)
    print("  Skills:", player.skills)
    print("  Gear:", player.gear, "| Talents:", player.talents)

    print("\nSkill tests:")
    for skill_id, difficulty in (("awareness", "normal"), ("artifice", "hard"), ("interrogation", "normal")):
        r = player.skill_test(data, rng, skill_id, difficulty)
        print(f"  {skill_id} ({difficulty}): roll {r.roll} vs {r.target} -> "
              f"{'SUCCESS' if r.success else 'FAILURE'}"
              + (" [critical success]" if r.critical_success else "")
              + (" [dramatic failure]" if r.dramatic_failure else ""))

    enemies = [make_enemy(data, rng, "Cultist Thug", "cultist_thug"),
               make_enemy(data, rng, "Armed Enforcer", "armed_enforcer")]
    print("\nEncounter vs:", ", ".join(e.name for e in enemies))
    run_encounter(data, rng, player, enemies, interactive=not args.demo)

    if not player.incapacitated:
        award_xp(player, 100)
        print(f"\nDebrief: +100 XP (now {player.xp}). Wounds {max(player.wounds,0)}/{player.max_wounds}, crit {player.critical_damage}/{player.max_critical_damage} ({player.condition}).")
        crossed = gain_corruption(player, 10)
        if crossed:
            print(f"  Witnessing the aftermath: corruption +10 -> {player.corruption} (thresholds crossed: {crossed})")
    return 0


if __name__ == "__main__":
    sys.exit(main())


def player_weapons(data, character):
    """Weapons this character actually carries (gear), in data order."""
    ids = [w["id"] for w in data["weapons"]["weapons"] if w["id"] in character.gear]
    return [w for w in data["weapons"]["weapons"] if w["id"] in ids]


def _enemy_weapon_id(data, actor):
    gear_ids = {w["id"] for w in data["weapons"]["weapons"]}
    return next((w for w in actor.gear if w in gear_ids), "combat_stick")


def _default_decision(data, actor, living_enemies):
    return {"action": "attack", "weapon_id": pick_weapon(actor, data),
            "target": living_enemies[0], "aim": False}


def run_party_encounter(data, rng, players, enemies, interactive=False, player_hit_modifier=20,
                         decider=None, surprise_first_round=False, report=None, result=None):
    """Turn-based tactical combat. When `decider` is given, EVERY player
    action is chosen by the caller (GUI dialog / CLI prompts): attack
    (weapon, target, aim), brace, dodge, feint (Intimidation), chirurgy
    (heal an ally) or fall back (withdraw). With no decider the fight is
    a scripted auto-fight (first weapon, first target, +modifier) so
    playtests and demos stay reproducible. Enemies pick the weakest
    living, non-withdrawn ally. Returns rounds fought.
    Decider receives a dict: actor, players, enemies, round, weapons
    (list of weapon dicts the actor carries), living_enemies, allies,
    dodging, braced, intimidated. It must return one of the decision
    dicts above (target/ally given as a Character object)."""
    if decider is None and interactive:
        raise ValueError("interactive=True needs a decider; use run_interactive_combat_decider")
    manual = decider is not None
    if not manual:
        decider = lambda state: _default_decision(data, state["actor"], state["living_enemies"])
    if report is None:
        report = print
    dodging, braced, withdrawn, intimidated = set(), set(), set(), set()
    combat_states = {}
    report("Facing: " + "; ".join(
        f"{e.name} ({_enemy_weapon_id(data, e)}, Wounds {e.max_wounds})" for e in enemies) + ".")
    report("Your retinue: " + "; ".join(f"{pl.name} (Wounds {pl.max_wounds})" for pl in players) + ".")
    round_no = 0
    while (any(not pl.incapacitated and pl.name not in withdrawn for pl in players)
           and any(not e.incapacitated for e in enemies)):
        round_no += 1
        intimidated.clear()  # feints only last for the rest of the round
        order = resolve_initiative(rng, [*players, *enemies])
        report(f"\n-- Round {round_no} -- initiative: " + ", ".join(c.name for c in order)
              + (" (SURPRISE: hostiles miss this round)" if surprise_first_round and round_no == 1 else ""))
        for actor in order:
            if actor.incapacitated or actor.name in withdrawn:
                continue
            start_turn(_combat_state_for(combat_states, actor))
            if actor in players:
                braced.discard(actor.name)  # a brace protects only until your next turn
                living = [e for e in enemies if not e.incapacitated]
                if not living:
                    break
                state = {"actor": actor, "players": players, "enemies": enemies, "round": round_no,
                         "weapons": player_weapons(data, actor), "living_enemies": living,
                         "allies": [pl for pl in players if not pl.incapacitated and pl.name not in withdrawn],
                         "dodging": set(dodging), "braced": set(braced)}
                try:
                    decision = decider(state) or {}
                except Exception:
                    decision = {}
                action = decision.get("action", "attack")
                if action == "attack":
                    target = decision.get("target") if decision.get("target") in living else living[0]
                    weapon_id = decision.get("weapon_id")
                    if weapon_id not in {w["id"] for w in state["weapons"]}:
                        weapon_id = pick_weapon(actor, data)
                    fire_mode = decision.get("fire_mode", "single")
                    res, status = resolve_live_attack(
                        data, rng, actor, target, weapon_id,
                        _combat_state_for(combat_states, actor),
                        defender_state=_combat_state_for(combat_states, target),
                        modifiers=(0 if manual else player_hit_modifier) + (10 if decision.get("aim") else 0),
                        defender_dodges=decision.get("aim") is not True,
                        defender_braced=target.name in braced,
                        fire_mode=fire_mode)
                    skip = _live_attack_status_text(status, actor.name, target.name, weapon_id)
                    if skip:
                        report(skip)
                    else:
                        outcome = ("JAMMED" if res.jammed else "EMPTY" if res.empty_clip
                                   else "DODGED" if res.dodged else "HIT" if res.hit else "miss")
                        report(f"  {actor.name} attacks {target.name} [{weapon_id}"
                              f"{', aimed' if decision.get('aim') else ''}]: roll {res.test_roll} vs {res.test_target} "
                              f"-> {outcome}"
                              + (f" damage {res.damage_dealt} (wounds {res.wounds_lost}, crit +{res.critical_gained}, {target.name} now {max(target.wounds, 0)}/{target.max_wounds} wounds)" if res.hit else ""))
                elif action == "brace":
                    braced.add(actor.name)
                    report(f"  {actor.name} braces: damage taken is halved until their next turn.")
                elif action == "dodge":
                    dodging.add(actor.name)
                    report(f"  {actor.name} drops into a dodge stance: the next attack against them may be dodged.")
                elif action == "feint":
                    test = actor.skill_test(data, rng, "intimidation", "hard")
                    report(f"  {actor.name} feints and shouts (Intimidation, hard): roll {test.roll} vs {test.target} -> "
                          f"{'SUCCESS: hostiles hesitate (-10 to hit) for the rest of the round' if test.success else 'FAILURE: no one is fooled'}")
                    if test.success:
                        intimidated.update(e.name for e in enemies if not e.incapacitated)
                elif action == "chirurgy":
                    ally = decision.get("ally") if decision.get("ally") in state["allies"] else state["allies"][0]
                    test = actor.skill_test(data, rng, "chirurgy", "hard")
                    if test.success and ally.wounds < ally.max_wounds:
                        ally.wounds = min(ally.max_wounds, ally.wounds + 2)
                        report(f"  {actor.name} patches up {ally.name} (Chirurgy, hard: roll {test.roll} vs {test.target}): +2 wounds (now {ally.wounds}/{ally.max_wounds}).")
                    else:
                        report(f"  {actor.name} tries Chirurgy on {ally.name} (hard: roll {test.roll} vs {test.target}) -> no effect.")
                elif action == "fallback":
                    withdrawn.add(actor.name)
                    report(f"  {actor.name} falls back and withdraws from the fight.")
                else:
                    report(f"  {actor.name} hesitates and does nothing.")
            else:
                if surprise_first_round and round_no == 1:
                    report(f"  {actor.name} is caught flat-footed and misses the surprise round.")
                    continue
                living_players = [pl for pl in players if not pl.incapacitated and pl.name not in withdrawn]
                if not living_players:
                    break
                target = min(living_players, key=lambda pl: pl.wounds)  # weakest ally
                was_dodging = target.name in dodging
                dodging.discard(target.name)  # a dodge stance is spent on one attack
                enemy_weapon = _enemy_weapon_id(data, actor)
                res, status = resolve_live_attack(
                    data, rng, actor, target, enemy_weapon,
                    _combat_state_for(combat_states, actor),
                    defender_state=_combat_state_for(combat_states, target),
                    defender_dodges=was_dodging,
                    defender_modifier=-10 if actor.name in intimidated else 0,
                    defender_braced=target.name in braced)
                if target.name in braced:
                    braced.discard(target.name)
                skip = _live_attack_status_text(status, actor.name, target.name, enemy_weapon)
                if skip:
                    report(skip)
                else:
                    outcome = ("JAMMED" if res.jammed else "EMPTY" if res.empty_clip
                               else "DODGED" if res.dodged else "HIT" if res.hit else "miss")
                    report(f"  {actor.name} attacks {target.name} (weakest ally): roll {res.test_roll} vs {res.test_target} "
                          f"-> {outcome}"
                          + (f" damage {res.damage_dealt} (wounds {res.wounds_lost}, crit +{res.critical_gained}, {target.name} now {max(target.wounds, 0)}/{target.max_wounds} wounds)" if res.hit else ""))
    if all(e.incapacitated for e in enemies):
        outcome = "won"
    elif all(pl.incapacitated for pl in players):
        outcome = "lost"
    else:
        outcome = "retreated"  # every standing ally withdrew; enemies still up
    report("\nOutcome: " + ("All hostiles down." if outcome == "won"
                            else "All allies down." if outcome == "lost"
                            else "The retinue falls back."))
    if result is not None:
        result["rounds"] = round_no
        result["outcome"] = outcome
    return round_no
