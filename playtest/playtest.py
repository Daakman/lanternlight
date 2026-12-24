"""Automated playtesting harness for Phase 2.

Plays "The Silent Bell" headlessly many times with different seeds and
strategies, using the real AdventureEngine (no mocks). Reports endings,
clue rates, survival, fight length, and investigation test success rates.

Usage:  python -m playtest.playtest [--seeds 20]
"""
import argparse
import contextlib
import io
import random
import sys
from collections import Counter, defaultdict
from prototype.adventure import AdventureEngine, evaluate_ending, load_adventure
from prototype.character import generate_character
from prototype.data_loader import load_all

STRATEGIES = {
    # Timer-aware thorough play: dress for undercover, work the docks, use
    # the archive, show the token at the viaduct, then confront and
    # interrogate Corva. Fits inside the 10-hour window when tests succeed.
    "thorough": ["accept_assignment", "open_wardrobe", "wear_dockhand", "wear_dockhand", "close_wardrobe", "to_docks",
                 "go_undercover", "search_crates", "bribe_workers", "to_archive",
                 "hack_ledger", "to_informant", "show_token", "confront", "charge_in",
                 "interrogate_corva"],
    # One clue, straight to the fight.
    "lazy": ["accept_assignment", "to_docks", "assert_authority", "search_crates",
             "to_archive", "to_informant", "confront", "charge_in"],
    # Explore the chapel and the knowledge plays; may run past midnight.
    "chapel_first": ["accept_assignment", "to_docks", "assert_authority",
                     "interrogate_foreman", "to_archive", "read_mark", "to_chapel",
                     "listen_at_door", "study_exterior_mark", "search_porch",
                     "to_informant", "trade_ledger", "confront", "parley"],
}


def play(data, seed, strategy_name):
    """One headless run. Returns a result dict. Stdout is silenced."""
    rng = random.Random(seed)
    adv = load_adventure(data, "first_case")
    spec = adv["starting_character"]
    char = generate_character(data, rng, spec["name"], spec["homeworld"], spec["career"])
    engine = AdventureEngine(data, rng, char, adv)
    queue = list(STRATEGIES[strategy_name])
    test_stats = defaultdict(lambda: [0, 0])  # choice_id -> [tries, successes]
    steps = 0
    with contextlib.redirect_stdout(io.StringIO()):
        while steps < 40:
            steps += 1
            if not queue:
                break
            choice_id = queue.pop(0)
            # Skip choices that are not actually available in the current scene.
            available = {c["id"] for c, _ in engine.available_choices(engine.state["scene"])}
            if choice_id not in available:
                continue
            result = engine.process_choice(choice_id)
            if not result.get("ok"):
                continue
            if result.get("test"):
                test_stats[choice_id][0] += 1
                test_stats[choice_id][1] += bool(result["success"])
                if not result["success"] and engine.character.fate_current > 0:
                    rerolled = engine.reroll_failed()
                    if rerolled and rerolled.get("success"):
                        test_stats[choice_id][1] += 1  # fate reroll counts as a save
                        result = rerolled
            if result["next"] == "__confrontation__":
                engine.run_confrontation()
                engine.state["scene"] = "aftermath"  # let the strategy play the aftermath
                continue
            if result["next"] == "__workers_fight__":
                engine.run_workers_fight()
                continue
            if result["next"] == "__debrief__":
                engine.debrief()
                break
            engine.state["scene"] = result["next"]
            if engine.state["scene"] in ("__save_quit__", "__quit__", "__notebook__"):
                break
    title, _ = evaluate_ending(engine.state, engine.character)
    return {
        "seed": seed, "strategy": strategy_name, "ending": title,
        "clues": len(engine.state["clues"]), "clue_ids": sorted(engine.state["clues"]),
        "xp": engine.character.xp, "wounds": engine.character.wounds,
        "max_wounds": engine.character.max_wounds, "crit": engine.character.critical_damage,
        "dead": engine.character.dead, "incapacitated": engine.character.incapacitated,
        "rounds": getattr(engine, "last_rounds", None),
        "test_stats": dict(test_stats),
    }


def report(data, seeds):
    for strategy in STRATEGIES:
        runs = [play(data, seed, strategy) for seed in range(1, seeds + 1)]
        print(f"\n=== Strategy: {strategy}  ({len(runs)} runs, seeds 1-{seeds}) ===")
        print("Endings:", dict(Counter(r["ending"] for r in runs)))
        print(f"Clues: avg {sum(r['clues'] for r in runs)/len(runs):.2f}  "
              f"min {min(r['clues'] for r in runs)}  max {max(r['clues'] for r in runs)}")
        print(f"XP: avg {sum(r['xp'] for r in runs)/len(runs):.1f}  "
              f"Dead: {sum(r['dead'] for r in runs)}  Down: {sum(r['incapacitated'] for r in runs)}")
        fought = [r["rounds"] for r in runs if r["rounds"]]
        if fought:
            print(f"Fights: {len(fought)}  avg rounds {sum(fought)/len(fought):.1f}  "
                  f"min {min(fought)}  max {max(fought)}")
        merged = defaultdict(lambda: [0, 0])
        for r in runs:
            for k, (tries, wins) in r["test_stats"].items():
                merged[k][0] += tries; merged[k][1] += wins
        print("Investigation test success rates:")
        for k in sorted(merged):
            tries, wins = merged[k]
            print(f"  {k:20s} {wins}/{tries}  ({wins/tries:.0%})")
        worst = min(runs, key=lambda r: r["clues"])
        best = max(runs, key=lambda r: r["clues"])
        print(f"Worst run: seed {worst['seed']} -> {worst['ending']} ({worst['clues']} clues)")
        print(f"Best run:  seed {best['seed']} -> {best['ending']} ({best['clues']} clues: {best['clue_ids']})")


def main(argv=None):
    parser = argparse.ArgumentParser(description="Playtest 'The Silent Bell'")
    parser.add_argument("--seeds", type=int, default=20)
    args = parser.parse_args(argv)
    report(load_all(), args.seeds)
    return 0


if __name__ == "__main__":
    sys.exit(main())
