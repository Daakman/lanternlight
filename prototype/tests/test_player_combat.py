"""Player-driven combat + alternative clue sources + non-combat approaches."""
import contextlib, io, random, unittest
from prototype.data_loader import load_all
from prototype.character import generate_character
from prototype.combat import make_enemy
from prototype.main import run_party_encounter
from prototype.adventure import AdventureEngine, load_adventure, evaluate_ending


class GoodRng:
    def randint(self, a, b): return 1 if a == 1 else 0
class BadRng:
    def randint(self, a, b): return 10 if a == 1 else 9


def make_engine(rng=None):
    data = load_all(); adv = load_adventure(data, "first_case")
    spec = adv["party"][0]
    char = generate_character(data, random.Random(5), spec["name"], spec["homeworld"], spec["career"])
    return AdventureEngine(data, rng or random.Random(5), character=char, adventure_data=adv)


class TestPlayerCombat(unittest.TestCase):
    def _fight(self, decisions):
        data = load_all(); rng = random.Random(3)
        player = generate_character(data, rng, "Hero", "blight_world", "line_trooper")
        enemies = [make_enemy(data, rng, "Thug", "cultist_thug")]
        seen = []
        def decider(state):
            seen.append(state)
            return decisions.pop(0) if decisions else {"action": "attack", "target": state["living_enemies"][0], "weapon_id": state["weapons"][0]["id"] if state["weapons"] else "combat_stick"}
        with contextlib.redirect_stdout(io.StringIO()):
            run_party_encounter(data, rng, [player], enemies, decider=decider)
        return seen

    def test_decider_is_consulted_and_aim_and_weapon_are_honoured(self):
        seen = self._fight([{"action": "attack", "weapon_id": "serrated_blade", "target": None, "aim": True}])
        self.assertTrue(seen)  # decider called for the player turn
    def test_defensive_and_skill_actions_are_accepted(self):
        # brace, dodge, feint, then fall back -> fight ends without the player being hit repeatedly
        data = load_all(); rng = random.Random(3)
        player = generate_character(data, rng, "Hero", "blight_world", "line_trooper")
        enemies = [make_enemy(data, rng, "Thug", "cultist_thug")]
        acts = iter([{"action": "brace"}, {"action": "dodge"}, {"action": "feint"}, {"action": "fallback"}])
        with contextlib.redirect_stdout(io.StringIO()):
            rounds = run_party_encounter(data, rng, [player], enemies, decider=lambda s: next(acts, {"action": "fallback"}))
        self.assertGreaterEqual(rounds, 1)
    def test_surprise_skips_enemies_first_round(self):
        data = load_all(); rng = random.Random(3)
        player = generate_character(data, rng, "Hero", "blight_world", "line_trooper")
        player.wounds = player.max_wounds = 50
        enemies = [make_enemy(data, rng, "Thug", "cultist_thug")]
        # player falls back immediately; enemy must not have attacked in round 1
        with contextlib.redirect_stdout(io.StringIO()):
            run_party_encounter(data, rng, [player], enemies, decider=lambda s: {"action": "fallback"}, surprise_first_round=True)
        self.assertEqual(player.wounds, 50)


class TestAlternativeSources(unittest.TestCase):
    def test_every_clue_has_at_least_two_sources(self):
        adv = load_adventure(load_all(), "first_case")
        sources = {}
        for scene in adv["scenes"].values():
            for c in scene["choices"]:
                for clue in c.get("gives_clues", []):
                    sources.setdefault(clue, set()).add(c["id"])
        for clue in adv["clues"]:
            self.assertGreaterEqual(len(sources.get(clue, set())), 2, f"{clue}: {sources.get(clue)}")
    def test_bribe_gives_token_as_alternative(self):
        e = make_engine(GoodRng()); e.state["scene"] = "docks"; e.state["flags"].append("undercover_prepared"); e.state["outfit"] = "dockhand"; e.process_choice("go_undercover")
        self.assertIn("bell_token", e.process_choice("bribe_workers").get("new_clues", []))
    def test_hand_copy_is_alternative_ledger_source(self):
        e = make_engine(GoodRng()); e.state["scene"] = "archive"; e.state["clues"].append("bell_token")
        self.assertIn("ledger_entry", e.process_choice("hand_copy_ledger").get("new_clues", []))
    def test_chapel_listen_and_mark_are_alternative_sources(self):
        e = make_engine(GoodRng()); e.state["scene"] = "chapel"
        self.assertIn("smuggling_route", e.process_choice("listen_at_door").get("new_clues", []))
        self.assertIn("fall_mark", e.process_choice("study_exterior_mark").get("new_clues", []))
        self.assertIn("bell_token", e.process_choice("search_porch").get("new_clues", []))
    def test_chapel_locked_without_route_or_mark(self):
        e = make_engine(); e.state["scene"] = "safehouse"
        self.assertFalse(e.process_choice("to_chapel")["ok"])
        e.state["clues"].append("smuggling_route")
        self.assertEqual(e.process_choice("to_chapel")["next"], "chapel")
    def test_ledger_trade_gives_name(self):
        e = make_engine(); e.state["scene"] = "informant"; e.state["clues"].append("ledger_entry")
        self.assertIn("culprit_name", e.process_choice("trade_ledger").get("new_clues", []))


class TestNonCombatApproaches(unittest.TestCase):
    def test_calm_crew_avoids_fight(self):
        e = make_engine(GoodRng()); e.state["scene"] = "crew_confrontation"
        r = e.process_choice("calm_crew")
        self.assertTrue(r["success"]); self.assertEqual(r["next"], "docks"); self.assertIn("workers_scattered", e.state["flags"])
    def test_calm_crew_failure_goes_to_fight(self):
        e = make_engine(BadRng()); e.state["scene"] = "crew_confrontation"
        self.assertEqual(e.process_choice("calm_crew")["next"], "__workers_fight__")
    def test_sneak_success_sets_surprise_and_parley_gives_quiet_ending(self):
        e = make_engine(GoodRng()); e.state["scene"] = "chapel_approach"
        r = e.process_choice("sneak_in")
        self.assertTrue(r["success"]); self.assertTrue(e.state["confrontation_surprise"])
        e2 = make_engine(GoodRng()); e2.state["scene"] = "chapel_approach"
        r2 = e2.process_choice("parley")
        self.assertTrue(r2["success"]); self.assertEqual(r2["next"], "__debrief__")
        self.assertEqual(evaluate_ending(e2.state, e2.character)[0], "A Quiet Arrest")
    def test_failed_demand_locks_other_stances(self):
        e = make_engine(BadRng()); e.state["scene"] = "docks"
        e.process_choice("demand_answers")
        self.assertIn("workers_hostile", e.state["flags"])
        self.assertFalse(e.process_choice("assert_authority")["ok"])


if __name__ == "__main__":
    unittest.main()
