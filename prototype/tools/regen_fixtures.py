"""Regenerate LCG-dependent parity fixture expectations from the Python engine.

Usage:
    python -m prototype.tools.regen_fixtures
"""
from __future__ import annotations

import json
import pathlib

from prototype.bestiary import build_encounter, load_bestiary
from prototype.campaign import (
    apply_campaign_choice,
    assign_campaign_downtime,
    cell_meters,
    export_campaign_progress,
    import_campaign_progress,
    load_campaign,
    resolve_campaign_downtime,
    start_campaign,
)
from prototype.case_engine import resolve_pending_encounter
from prototype.chargen import generate_random_acolyte, load_chargen_data
from prototype.downtime import (
    assign_downtime_action,
    create_hub,
    install_upgrade,
    resolve_downtime_cycle,
    upgrade_safehouse,
)
from prototype.party import add_member, new_party
from prototype.tactical_loop import (
    TacticalLoopError,
    current_combatant,
    deserialize_encounter,
    execute_action,
    lcg_next as tactical_lcg_next,
    load_turn_order,
    run_ai_turn,
    serialize_encounter,
    start_tactical_encounter,
)
from prototype.downtime import lcg_next as downtime_lcg_next, load_downtime

ROOT = pathlib.Path(__file__).resolve().parents[2]
TESTS = ROOT / "tests"
MEMBER_KEYS = (
    "name", "homeworld_id", "career_id", "characteristics", "skills", "talents", "traits", "gear",
    "max_wounds", "wounds", "corruption", "insanity", "fate_points", "xp", "psychic", "xp_total",
    "xp_spent", "career_rank", "career_rank_title", "channel_rating", "fate_max", "fate_current",
    "inventory", "equipped_gear", "influence",
)


def _load(name: str) -> dict:
    return json.loads((TESTS / name).read_text(encoding="utf-8"))


def _dump(name: str, payload: dict) -> None:
    (TESTS / name).write_text(json.dumps(payload, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def _advance_to_player(state, catalog):
    guard = 0
    while state.status == "active" and current_combatant(state).faction != "lanternate" and guard < 8:
        run_ai_turn(state, catalog)
        guard += 1
    return state


def _advance_to_ai(state, catalog):
    guard = 0
    while state.status == "active" and current_combatant(state).faction == "lanternate" and guard < 8:
        execute_action(state, "end_turn", catalog)
        guard += 1
    return state


def _advance_until_attacker(state, catalog, target_id):
    guard = 0
    while state.status == "active" and current_combatant(state).id == target_id and guard < 8:
        if current_combatant(state).faction == "lanternate":
            execute_action(state, "end_turn", catalog)
        else:
            run_ai_turn(state, catalog)
        guard += 1
    return state


def regen_tactical_loop() -> None:
    fixture = _load("tactical_loop_parity_fixtures.json")
    catalog = load_turn_order()
    for case in fixture["lcg_next"]:
        case["expected"] = tactical_lcg_next(case["state"], catalog)

    for case in fixture["initiative"]:
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], catalog)
        scores = {}
        for unit_id, combatant in state.combatants.items():
            scores[unit_id] = {
                "roll": combatant.initiative_roll,
                "initiative": combatant.initiative,
                "agility": combatant.agility,
            }
        case["expected"] = {
            "order": list(state.initiative_order),
            "scores": scores,
            "current": current_combatant(state).id,
            "round_number": state.round_number,
            "status": state.status,
        }

    for case in fixture["action_economy"]:
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], catalog)
        _advance_to_player(state, catalog)
        expected = {
            "half_before": current_combatant(state).half_actions_left,
        }
        aim = execute_action(state, "aim_half", catalog)
        expected["aim_bonus"] = aim["aim_bonus"]
        expected["after_first_half"] = current_combatant(state).half_actions_left
        try:
            execute_action(state, "full_move", catalog, dest_x=3, dest_y=8)
            raise RuntimeError(f"{case['id']}: full_move should fail")
        except TacticalLoopError as err:
            expected["full_move_error"] = err.code
        try:
            execute_action(state, "defensive_stance", catalog)
            raise RuntimeError(f"{case['id']}: defensive_stance should fail")
        except TacticalLoopError as err:
            expected["stance_error"] = err.code
        execute_action(state, "aim_half", catalog)
        expected["after_second_half"] = current_combatant(state).half_actions_left
        try:
            execute_action(state, "standard_attack", catalog, target_id="knife_a")
            raise RuntimeError(f"{case['id']}: third action should fail")
        except TacticalLoopError as err:
            expected["third_error"] = err.code
        case["expected"] = expected

    for case in fixture["opportunity"]:
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], catalog)
        result = execute_action(
            state, case["action_id"], catalog, dest_x=case["dest_x"], dest_y=case["dest_y"])
        attacks = result.get("opportunity_attacks") or []
        expected = {
            "moved": result.get("moved"),
            "x": result.get("x"),
            "y": result.get("y"),
            "oa_count": len(attacks),
            "enemy_reaction": state.combatants["knife_a"].reaction_available,
            "player_wounds": state.combatants["acolyte_a"].wounds,
        }
        if attacks:
            expected["oa_attacker"] = attacks[0]["attacker_id"]
            expected["oa_hit"] = attacks[0]["hit"]
            expected["oa_roll"] = attacks[0]["roll"]
            expected["oa_target"] = attacks[0]["target"]
            expected["oa_damage"] = attacks[0]["damage_dealt"]
        case["expected"] = expected

    for case in fixture["ranged"]:
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], catalog)
        shot = execute_action(state, "standard_attack", catalog, target_id=case["target_id"])
        case["expected"] = {
            key: shot[key]
            for key in (
                "kind", "hit", "roll", "target", "damage_dealt", "range_band",
                "total_bs_modifier", "cover_ap", "distance", "defender_wounds", "defender_alive",
            )
        }

    for case in fixture["ai"]:
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], catalog)
        _advance_to_ai(state, catalog)
        result = run_ai_turn(state, catalog)
        expected = {
            "unit_id": result["unit_id"],
            "intent": result["intent"],
            "role": result["role"],
            "action_ids": [entry["action_id"] for entry in result["actions"]],
            "x": state.combatants[result["unit_id"]].x,
            "y": state.combatants[result["unit_id"]].y,
            "status": state.status,
        }
        if "player_wounds" in case.get("expected", {}):
            expected["player_wounds"] = state.combatants["acolyte_a"].wounds
        if "current_after" in case.get("expected", {}):
            expected["current_after"] = current_combatant(state).id if state.status == "active" else None
        case["expected"] = expected

    for case in fixture["outcome"]:
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], catalog)
        _advance_until_attacker(state, catalog, case["target_id"])
        result = execute_action(state, "standard_attack", catalog, target_id=case["target_id"])
        expected = {"hit": result["hit"], "status": state.status}
        if "enemy_alive" in case.get("expected", {}):
            expected["enemy_alive"] = state.combatants["knife_a"].alive
            expected["enemy_wounds"] = state.combatants["knife_a"].wounds
        if "player_alive" in case.get("expected", {}):
            expected["player_alive"] = state.combatants["acolyte_a"].alive
            expected["player_wounds"] = state.combatants["acolyte_a"].wounds
        case["expected"] = expected

    for case in fixture["serialization"]:
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], catalog)
        blob = serialize_encounter(state)
        restored = deserialize_encounter(blob, catalog)
        case["expected"] = {
            "round_trip_equal": serialize_encounter(restored) == blob,
            "order": list(restored.initiative_order),
            "round_number": restored.round_number,
            "status": restored.status,
            "rng_state": restored.rng_state,
            "current": current_combatant(restored).id,
            "map_id": restored.board.map_id,
            "unit_count": len(restored.board.units),
        }

    for case in fixture["turns"]:
        state = start_tactical_encounter(case["map_id"], case["combatants"], case["seed"], catalog)
        case["expected"] = {
            "order_start_current": current_combatant(state).id,
            "player_conditions": list(state.combatants["acolyte_a"].conditions),
            "status": state.status,
            "round_number": state.round_number,
        }

    _dump("tactical_loop_parity_fixtures.json", fixture)


def _party_from_fixture(fixture):
    party = new_party()
    for entry in fixture["party_members"]:
        add_member(party, entry)
    return party


def _hub_from_setup(fixture, setup):
    hub = create_hub(
        _party_from_fixture(fixture),
        setup.get("investigation_state"),
        campaign_id=setup["campaign_id"],
        seed=setup["seed"],
        influence=setup["influence"],
    )
    if setup.get("upgrade_to"):
        upgrade_safehouse(hub, setup["upgrade_to"])
    for upgrade_id in setup.get("install") or []:
        install_upgrade(hub, upgrade_id)
    if setup.get("damaged_gear"):
        hub.damaged_gear = {key: list(value) for key, value in setup["damaged_gear"].items()}
    for assignment in setup.get("assignments") or []:
        assign_downtime_action(
            hub,
            assignment["member_id"],
            assignment["action_id"],
            faction_id=assignment.get("faction_id"),
            skill_id=assignment.get("skill_id"),
        )
    return hub


def regen_downtime() -> None:
    fixture = _load("downtime_parity_fixtures.json")
    catalog = load_downtime()
    for case in fixture["lcg_next"]:
        case["expected"] = downtime_lcg_next(case["state"], catalog)

    for case in fixture["cycles"]:
        hub = _hub_from_setup(fixture, case["setup"])
        result = resolve_downtime_cycle(hub, catalog)
        members = {entry["member_id"]: entry for entry in result["members"]}
        expected = dict(case["expected"])
        expected["cycle"] = result["cycle"]
        expected["upkeep_paid"] = result["upkeep_paid"]
        if "upkeep_unpaid" in expected:
            expected["upkeep_unpaid"] = result["upkeep_unpaid"]
        expected["heat"] = result["heat"]
        if "subtlety" in expected:
            expected["subtlety"] = result["subtlety"]
        expected["influence"] = result["influence"]
        if "vess_roll" in expected:
            expected["vess_roll"] = members["vess"]["test"]["roll"]
            expected["vess_target"] = members["vess"]["test"]["target"]
        if "vess_success" in expected:
            expected["vess_success"] = members["vess"]["success"]
        if "vess_wounds" in expected:
            expected["vess_wounds"] = members["vess"]["wounds"]
            expected["vess_fatigue"] = members["vess"]["fatigue"]
            expected["vess_healed"] = members["vess"]["healed"]
        if "anael_roll" in expected:
            expected["anael_roll"] = members["anael"]["test"]["roll"]
        if "anael_target" in expected:
            expected["anael_target"] = members["anael"]["test"]["target"]
        if "anael_success" in expected:
            expected["anael_success"] = members["anael"]["success"]
        if "rumor_id" in expected:
            expected["rumor_id"] = result["leads"][0]["rumor_id"]
            expected["lead_id"] = result["leads"][0]["id"]
            expected["cinder_standing"] = hub.faction_standing["cinder_parishes"]
        if "vess_corruption" in expected:
            expected["vess_corruption"] = members["vess"]["corruption"]
            expected["vess_reduced"] = members["vess"]["reduced"]
        if "dock_standing" in expected:
            expected["dock_standing"] = hub.faction_standing["dock_guilds"]
            expected["anael_tier"] = members["anael"]["tier"]
        if "anael_insanity" in expected:
            expected["anael_insanity"] = members["anael"]["insanity"]
        if "vess_xp" in expected:
            expected["vess_xp"] = members["vess"]["xp"]
            expected["vess_xp_gained"] = members["vess"]["xp_gained"]
            expected["prepared_skill"] = members["vess"]["prepared_bonus"]["skill_id"]
            expected["prepared_bonus"] = members["vess"]["prepared_bonus"]["bonus"]
        if "repaired" in expected:
            expected["repaired"] = list(members["anael"]["repaired"])
            expected["restocked"] = list(members["anael"]["restocked"])
        case["expected"] = expected

    _dump("downtime_parity_fixtures.json", fixture)


def regen_chargen() -> None:
    fixture = _load("chargen_parity_fixtures.json")
    data = load_chargen_data()
    for case in fixture["generate_random_acolyte"]:
        got = generate_random_acolyte(data, case["name"], case["seed"])
        case["expected_member"] = {key: got["member"][key] for key in MEMBER_KEYS}
        case["expected_summary"] = got["summary"]
    _dump("chargen_parity_fixtures.json", fixture)


def regen_bestiary() -> None:
    fixture = _load("bestiary_parity_fixtures.json")
    bestiary = load_bestiary()
    for case in fixture["build_encounter"]:
        built = build_encounter(bestiary, case["faction"], case["budget"], case["seed"])
        case["adversary_ids"] = list(built["adversary_ids"])
        case["total_threat"] = built["total_threat"]
        case["remaining_budget"] = built["remaining_budget"]
    _dump("bestiary_parity_fixtures.json", fixture)


def _campaign_hub(fixture, setup):
    hub = create_hub(
        fixture["party_members"],
        {"subtlety": setup["subtlety"], "heat": 0},
        campaign_id="emberreach_arc",
        seed=setup["seed"],
        influence=setup["influence"],
    )
    if setup.get("tainted"):
        roster = hub.list_members()
        for member in roster:
            member["snapshot"]["corruption"] = 55
        hub.write_members(roster)
    return hub


def _run_campaign(fixture, play):
    campaign = load_campaign()
    hub = _campaign_hub(fixture, play)
    state = start_campaign(
        campaign, hub=hub, subtlety=play["subtlety"], seals=play["seals"],
        seed=play["seed"], influence=play["influence"],
    )
    downtime_cycles = []
    for steps in play["cases"]:
        for step in steps:
            if state.case_state is not None and state.case_state.pending_encounter is not None:
                resolve_pending_encounter(state.case_state, "victory")
            apply_campaign_choice(
                campaign, state, step["choice_id"],
                roll=step.get("roll"), target=step.get("target"),
                qualified_assistants=step.get("qualified_assistants", 0),
            )
        if state.phase == "downtime":
            for assignment in fixture["downtime_assignments"]:
                assign_campaign_downtime(
                    state, assignment["member_id"], assignment["action_id"],
                    assignment.get("faction_id"), assignment.get("skill_id"),
                )
            result = resolve_campaign_downtime(campaign, state)
            downtime_cycles.append(result["cycle"])
    return campaign, state, downtime_cycles


def _campaign_snapshot(state, downtime_cycles=None) -> dict:
    meters = cell_meters(state)
    epilogue = state.epilogue or {}
    snapshot = {
        "phase": state.phase,
        "chapter_index": state.chapter_index,
        "completed": state.completed,
        "campaign_flags": list(state.campaign_flags),
        "completed_endings": [
            {
                "case_id": entry["case_id"],
                "ending_id": entry["ending_id"],
                "ending_tier": entry["ending_tier"],
            }
            for entry in state.completed_endings
        ],
        "subtlety": state.hub.subtlety,
        "influence": state.hub.influence,
        "heat": state.hub.heat,
        "cycle": state.hub.cycle,
        "seals": state.seals,
        "corruption_total": state.corruption_total,
        "insanity_total": state.insanity_total,
        "cell_corruption": meters["corruption"],
        "cell_insanity": meters["insanity"],
        "faction_standing": dict(state.hub.faction_standing),
        "faction_standing_deltas": dict(state.faction_standing_deltas),
        "epilogue_id": None if state.epilogue is None else epilogue.get("id"),
        "epilogue_title": None if state.epilogue is None else epilogue.get("title"),
        "step_count": len(state.step_log),
    }
    if downtime_cycles is not None:
        snapshot["downtime_cycles"] = list(downtime_cycles)
    return snapshot


def regen_campaign() -> None:
    fixture = _load("campaign_parity_fixtures.json")
    campaign = load_campaign()
    play = fixture["campaign_playthroughs"][0]
    hub = _campaign_hub(fixture, play)
    state = start_campaign(
        campaign, hub=hub, subtlety=play["subtlety"], seals=play["seals"],
        seed=play["seed"], influence=play["influence"],
    )
    fixture["campaign_start"]["expected"] = {
        "phase": state.phase,
        "chapter_index": state.chapter_index,
        "current_case_id": state.current_case_id,
        "scene": state.case_state.current_scene_id,
    }

    for step in play["cases"][0]:
        if state.case_state.pending_encounter is not None:
            resolve_pending_encounter(state.case_state, "victory")
        apply_campaign_choice(
            campaign, state, step["choice_id"],
            roll=step.get("roll"), target=step.get("target"),
            qualified_assistants=step.get("qualified_assistants", 0),
        )
    after = _campaign_snapshot(state)
    after.pop("downtime_cycles", None)
    fixture["after_case1_clean"] = after

    exported = export_campaign_progress(state)
    restored = import_campaign_progress(json.loads(json.dumps(exported)))
    fixture["export_import"]["expected"] = {
        "campaign_id": restored.campaign_id,
        "chapter_index": restored.chapter_index,
        "phase": restored.phase,
        "campaign_flags": list(restored.campaign_flags),
        "completed_ending_ids": [entry["ending_id"] for entry in restored.completed_endings],
        "hub_subtlety": restored.hub.subtlety,
        "hub_influence": restored.hub.influence,
        "step_count": len(restored.step_log),
    }

    for assignment in fixture["downtime_assignments"]:
        assign_campaign_downtime(state, assignment["member_id"], assignment["action_id"])
    resolve_campaign_downtime(campaign, state)
    opened = _campaign_snapshot(state)
    opened["current_case_id"] = state.current_case_id
    opened["case_clues"] = list(state.case_state.clues_found)
    opened["case_flags"] = list(state.case_state.flags)
    opened["case_subtlety"] = state.case_state.subtlety
    fixture["after_downtime1_clean"] = opened

    for playthrough in fixture["campaign_playthroughs"]:
        _campaign, finished, cycles = _run_campaign(fixture, playthrough)
        playthrough["expected"] = _campaign_snapshot(finished, cycles)

    _dump("campaign_parity_fixtures.json", fixture)


def main() -> int:
    regen_tactical_loop()
    regen_downtime()
    regen_chargen()
    regen_bestiary()
    regen_campaign()
    print("regenerated LCG-dependent fixtures from the Python engine")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
