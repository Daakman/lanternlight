"""Phase 2 adventure engine: scene-driven investigation + confrontation.

Content lives in data/adventures/*.json; this module only interprets it.
A choice may require a skill test, a clue, or a flag; on success it grants
clues, flags, and effects (XP / corruption / insanity). Special `next`
values: __notebook__, __confrontation__, __save_quit__, __quit__.
"""
import argparse
import json
import pathlib
import random
import sys

from .character import (character_from_dict, character_to_dict,
                        generate_character)
from .combat import make_enemy
from .data_loader import by_id, load_all
from .main import run_party_encounter
from .progression import award_xp, gain_corruption, gain_insanity


def _ending_matches(condition: dict, state: dict, character, all_down: bool) -> bool:
    """All conditions present in `condition` must hold (first matching
    ending in the adventure's `endings` list wins)."""
    if condition.get("all_down") and not all_down:
        return False
    if condition.get("character_down") and not (character.dead or character.incapacitated):
        return False
    if condition.get("timeout") and not state.get("timeout"):
        return False
    flags, clues = set(state.get("flags", [])), set(state.get("clues", []))
    if not set(condition.get("flags_all", [])) <= flags:
        return False
    if not set(condition.get("clues_all", [])) <= clues:
        return False
    if condition.get("clues_any") and not set(condition["clues_any"]) & clues:
        return False
    return True


def evaluate_ending(state: dict, character, adv: dict | None = None) -> tuple[str, str]:
    """Ending depends on evidence gathered and how the retinue was handled.
    Read from the adventure's ordered `endings` list in data; `adv` defaults
    to the shipped first adventure."""
    adv = adv or load_adventure(None)
    for ending in adv.get("endings", []):
        if _ending_matches(ending.get("condition", {}), state, character, all_down=False):
            return ending["title"], ending["text"]
    return "A Messy Purge", "You emptied the store-room and left. Whatever moved through Dock 9 will find another route, and another name."


def evaluate_party_ending(state: dict, party, adv: dict | None = None) -> tuple[str, str]:
    """Phase 2.2: the retinue falls only when every acolyte is down."""
    adv = adv or load_adventure(None)
    if party and all(c.incapacitated for c in party):
        for ending in adv.get("endings", []):
            if ending.get("condition", {}).get("all_down"):
                return ending["title"], ending["text"]
    alive = next(c for c in party if not c.incapacitated)
    return evaluate_ending(state, alive, adv)


class AdventureEngine:
    def __init__(self, data, rng, character=None, adventure_data=None, state=None,
                 save_path="savegame.json", characters=None, active_index=0):
        self.data = data
        self.rng = rng
        self._party = list(characters) if characters else [character]
        self._active_index = max(0, min(active_index, len(self._party) - 1))
        self.adv = adventure_data
        self.save_path = save_path
        self.state = state or {"scene": "intro", "clues": [], "flags": [], "xp_awarded": False, "failed_attempts": {}, "hours": 0.0}
        self.state.setdefault("failed_attempts", {})
        self.state.setdefault("seen_scenes", [])
        self.state.setdefault("completed", [])
        self.state.setdefault("hours", 0.0)

    @property
    def character(self):
        """The active acolyte — the one who attempts skill tests."""
        return self._party[self._active_index]

    @character.setter
    def character(self, value):
        self._party[self._active_index] = value

    @property
    def party(self):
        return self._party

    def set_active(self, index: int) -> bool:
        if 0 <= index < len(self._party):
            self._active_index = index
            return True
        return False

    def any_alive(self) -> bool:
        return any(not c.incapacitated for c in self._party)

    def render_scene(self, scene_id: str):
        """Return (title, text, hint) for display, choosing revisit text on
        return visits and appending progress to the Safehouse."""
        scene = self.adv["scenes"][scene_id]
        seen = scene_id in self.state.get("seen_scenes", [])
        if seen and scene.get("revisit_text"):
            text, hint = scene["revisit_text"], scene.get("revisit_hint", "")
        else:
            text, hint = scene["text"], scene.get("hint", "")
        if scene_id == "safehouse":
            visits = self.site_visits()
            visited = [f for f in visits.values() if f in self.state.get("flags", [])]
            n = len(self.state.get("clues", []))
            progress = (f"\n\nProgress: {len(visited)}/{len(visits)} sites visited, {n} clue"
                        f"{'s' if n != 1 else ''} in your notebook."
                        if (visited or n) else
                        "\n\nProgress: no sites visited yet, notebook empty except your orders.")
            text += progress
        if scene_id != "intro":
            text += f"\n\n{self.clock_text()}"
        if scene_id not in self.state["seen_scenes"]:
            self.state["seen_scenes"].append(scene_id)
        return scene["title"], text, hint

    def notebook_text(self) -> str:
        """What the notebook says: orders, what I know, deductions, unknowns.
        All wording lives in the adventure's `notebook` block."""
        clues = set(self.state.get("clues", []))
        nb = self.adv.get("notebook", {})
        known = nb.get("knowledge", {})
        deductions = [d["text"] for d in nb.get("deductions", [])
                      if set(d.get("requires", [])) <= clues]
        lines = [nb.get("intro", "You open your notebook."),
                 *[f"  * {o}" for o in nb.get("orders", [])],
                 "",
                 "What I know:"]
        lines += [f"  * {known[c]}" for c in known if c in clues]
        lines += deductions or [f"  * {nb.get('no_deductions', '(Nothing yet.)')}"]
        lines.append("")
        lines.append("Still unknown:")
        unknowns = [f"  * {u['text']}" for u in nb.get("unknowns", [])
                    if u.get("requires_not") not in clues]
        lines += unknowns or [f"  * {nb.get('no_unknowns', '(Nothing outstanding.)')}"]
        lines.append("")
        lines.append("Clues found:")
        lines += [f"  * {self.adv['clues'][cid]['name']}: {self.adv['clues'][cid]['description']}"
                  for cid in self.state.get("clues", [])] or ["  * (Nothing yet.)"]
        return "\n".join(lines)

    def site_visits(self) -> dict:
        """choice id -> visited flag, from the adventure's `site_visits`."""
        return self.adv.get("site_visits", {})

    def choice_display(self, choice):
        """(label, detail) for display, marking already-visited sites so
        return trips read as revisits, not fresh leads."""
        label = choice["label"]
        detail = choice.get("detail", "")
        if choice["id"] in self.state.get("completed", []):
            label += " (done)"
        flag = self.site_visits().get(choice["id"])
        if flag and flag in self.state.get("flags", []):
            label += " (visited)"
            detail = (detail + " Revisit to try a different approach." if detail
                      else "Revisit to try a different approach.")
        return label, detail

    # -- availability ---------------------------------------------------
    def choice_locked(self, choice) -> str | None:
        if choice.get("once") and choice["id"] in self.state.get("completed", []):
            return choice.get("done_hint", "(already done)")
        if choice.get("skill") and self._test_target(choice) <= 0:
            return f"(exhausted — target {self._test_target(choice)}: further attempts are pointless)"
        if choice.get("requires_outfit") and self.state.get("outfit") != choice["requires_outfit"]:
            return choice.get("locked_hint", f"(need to be wearing: {choice['requires_outfit']})")
        if choice.get("requires_clue_count") and len(self.state.get("clues", [])) < choice["requires_clue_count"]:
            return choice.get("locked_hint", f"(need at least {choice['requires_clue_count']} clues)")
        if choice.get("requires_flag") and choice["requires_flag"] not in self.state["flags"]:
            return f"(needs flag: {choice['requires_flag']})"
        if choice.get("stance") and any(f in self.state.get("flags", [])
                                        for f in ("authority_asserted", "undercover", "workers_hostile")):
            return "(stance already chosen — a first impression cannot be taken back)"
        if choice.get("requires_any_flag") and not any(f in self.state.get("flags", []) for f in choice["requires_any_flag"]):
            return choice.get("locked_hint", "(choose a stance first)")
        if choice.get("requires_not_flag") and choice["requires_not_flag"] in self.state.get("flags", []):
            return choice.get("locked_hint", "(no longer possible)")
        if choice.get("requires_clue") and choice["requires_clue"] not in self.state["clues"]:
            return choice.get("locked_hint", f"(needs clue: {choice['requires_clue']})")
        if choice.get("requires_clue_any_of") and not any(c in self.state["clues"] for c in choice["requires_clue_any_of"]):
            return choice.get("locked_hint", f"(needs one of: {', '.join(choice['requires_clue_any_of'])})")
        if choice.get("requires_clue_any") and not self.state["clues"]:
            return choice.get("locked_hint", "(needs at least one clue)")
        unlock = choice.get("unlock")
        if unlock:
            clues = set(self.state.get("clues", []))
            has_clue = bool(clues) if unlock.get("clue_any") else False
            has_proof = any(all(c in clues for c in combo) for combo in unlock.get("any_of", []))
            has_all = all(f in self.state["flags"] for f in unlock.get("all_flags", []))
            if not (has_clue or has_proof or has_all):
                return choice.get("locked_hint", "(not ready yet)")
        return None

    def available_choices(self, scene_id):
        scene = self.adv["scenes"][scene_id]
        return [(c, self.choice_locked(c)) for c in scene["choices"]]

    # -- effects --------------------------------------------------------
    def apply_effects(self, effects):
        for key, amount in (effects or {}).items():
            if key == "xp":
                award_xp(self.character, amount, self.data)
            elif key == "corruption":
                gain_corruption(self.character, amount)
            elif key == "insanity":
                gain_insanity(self.character, amount)
            elif key == "fate":
                self.character.fate_current = max(0, self.character.fate_current + amount)
                if self.character.fate_current > self.character.fate_max:
                    self.character.fate_max = self.character.fate_current

    # -- core -----------------------------------------------------------
    def _grant(self, choice, result):
        for clue in choice.get("gives_clues", []):
            if clue not in self.state["clues"]:
                self.state["clues"].append(clue)
                result.setdefault("new_clues", []).append(clue)
        for flag in choice.get("gives_flags", []):
            if flag not in self.state["flags"]:
                self.state["flags"].append(flag)
        self.apply_effects(choice.get("effects", {}))
        if choice.get("sets_outfit"):
            previous_outfit = self.state.get("outfit")
            self.state["outfit"] = choice["sets_outfit"]
            for flag in ("outfit_dockhand", "outfit_uniform", "outfit_armour", "outfit_pilgrim"):
                if flag in self.state["flags"]:
                    self.state["flags"].remove(flag)
            self.state["flags"].append(f"outfit_{choice['sets_outfit']}")
            # Armour is a property of the outfit, not a permanent bonus.
            # Remember each member's own base separately: party members
            # start with different armour, so one shared base overwrote them.
            bases = self.state.setdefault("base_armour_by_name", {})
            current_bonus = 2 if previous_outfit == "armour" else 0
            for member in self._party:
                bases.setdefault(member.name, member.armour_rating - current_bonus)
                member.armour_rating = bases[member.name] + (2 if choice["sets_outfit"] == "armour" else 0)
        if choice.get("surprise"):
            self.state["confrontation_surprise"] = True
        if choice.get("once") and choice["id"] not in self.state.setdefault("completed", []):
            self.state["completed"].append(choice["id"])
        result["next"] = choice["next"]
        return result

    # -- time ---------------------------------------------------------
    def _time_cost(self, choice) -> float:
        # Time only advances for major things: moving between locations
        # and major actions (searching, interrogating, ...). Questions,
        # changing clothes, fate rerolls and other minor actions are free:
        # a choice costs time only when it says so explicitly.
        return float(choice.get("time_cost", 0))

    def _advance_time(self, choice):
        self.state["hours"] = round(self.state.get("hours", 0.0) + self._time_cost(choice), 2)
        return self.state["hours"]

    def time_budget(self) -> float:
        return float(self.adv.get("time_budget_hours", 8.0))

    def clock_text(self) -> str:
        start_hour = int(self.adv.get("start_hour", 16))
        t = start_hour + self.state.get("hours", 0.0)
        hh, mm = int(t) % 24, int(round((t - int(t)) * 60))
        remaining = max(0.0, self.time_budget() - self.state.get("hours", 0.0))
        return f"Time: {hh:02d}:{mm:02d} — {remaining:g} hour{'s' if remaining != 1 else ''} until midnight, when the transfer goes through the chapel store-room."

    def _penalty(self, choice) -> int:
        """Modifiers to a skill test from posture: undercover wariness,
        suspicion built by failed / overplayed knowledge use, and outfit bonuses."""
        pen = 0
        if (choice["id"] == "search_crates" and "undercover" in self.state.get("flags", [])
                and "undercover_prepared" not in self.state.get("flags", [])
                and self.state.get("outfit") != "dockhand"):
            pen -= 10
        if choice["id"] == "interrogate_foreman" and "foreman_suspicious" in self.state.get("flags", []):
            pen -= 10
        if choice["id"] in ("bribe_workers", "search_crates") and "workers_suspicious" in self.state.get("flags", []):
            pen -= 10
        if self.state.get("outfit") == "uniform" and choice["id"] == "demand_answers":
            pen += 10
        if self.state.get("outfit") == "pilgrim" and choice.get("skill") in ("lore_fall", "diplomacy"):
            pen += 10
        return pen

    def _test_target(self, choice) -> int:
        from .data_loader import by_id, difficulty_penalty
        skill = by_id(self.data["skills"]["skills"], choice["skill"], "skill")
        failed = 0 if choice.get("no_escalation") else self.state.get("failed_attempts", {}).get(choice["id"], 0)
        target = (self.character.characteristics[skill["characteristic"]]
                  + self.character.skills.get(choice["skill"], 0)
                  - difficulty_penalty(self.data, choice.get("difficulty", "normal"))
                  - 10 * failed)
        return target + self._penalty(choice)


    def best_assistant(self, choice):
        """Best other living acolyte for this skill, if any (skill bonus > 0)."""
        candidates = [m for m in self._party if m is not self.character and not m.incapacitated
                      and m.skills.get(choice.get("skill", ""), 0) > 0]
        return max(candidates, key=lambda m: m.skills.get(choice["skill"], 0), default=None)

    def _do_test(self, choice, assist=False, reroll=False):
        # Clear stale credit first: only an assist on *this* test may set it.
        self.last_assistant = None
        # A fate reroll re-rolls at the original target: no extra -10 for
        # the attempt that just failed.
        failed = 0 if (reroll or choice.get("no_escalation")) else self.state["failed_attempts"].get(choice["id"], 0)
        modifier = -10 * failed + self._penalty(choice)
        if assist:
            assistant = self.best_assistant(choice)
            if assistant is not None:
                modifier += 10
                self.last_assistant = assistant.name
        return self.character.skill_test(self.data, self.rng, choice["skill"],
                                        choice.get("difficulty", "normal"),
                                        modifiers=modifier)

    def _apply_timeout(self, result):
        """Past midnight, the night is over unless you are already moving
        on the confrontation or ending the run. Returns True if forced."""
        if self.state.get("hours", 0.0) >= self.time_budget() and result.get("next") not in (
                "__confrontation__", "__debrief__", "__save_quit__", "__quit__",
                "__notebook__", "__workers_fight__", "chapel_approach"):
            self.state["timeout"] = True
            result["timeout_text"] = self.adv.get(
                "timeout_text", "Midnight. The transfer has gone through.")
            result["next"] = "midnight"
            return True
        return False

    def _failure_feedback(self, choice, result):
        """On a failed test, describe rising suspicion instead of numbers:
        no target, no -10 note. `exhausted` marks when the approach is
        effectively dead (next target <= 0) and will stop being shown."""
        result["escalation_text"] = choice.get(
            "escalation_text",
            "Your repeated attempts are drawing notice. People are watching you more closely.")
        if self._test_target(choice) <= 0:
            result["exhausted"] = True
        return result

    def process_choice(self, choice_id: str, actor_index=None, assist=False) -> dict:
        """`actor_index` lets another acolyte take the test; `assist` lets
        the best other acolyte help (+10, if they have the skill)."""
        if actor_index is not None:
            self.set_active(actor_index)
        """Apply one choice from the current scene. Returns a result dict.
        `next` is the scene to move to, or a __special__ marker. Every
        choice consumes time; running past midnight ends the night."""
        scene = self.adv["scenes"][self.state["scene"]]
        choice = next((c for c in scene["choices"] if c["id"] == choice_id), None)
        if choice is None:
            return {"ok": False, "error": f"no choice {choice_id!r} in {self.state['scene']}"}
        if (lock := self.choice_locked(choice)) is not None:
            return {"ok": False, "error": f"locked: {lock}"}
        result = {"ok": True, "choice": choice_id}
        hours_before = self.state.get("hours", 0.0)
        self._advance_time(choice)
        hours_after = self.state.get("hours", 0.0)
        if choice.get("skill"):
            test = self._do_test(choice, assist=assist)
            if assist and getattr(self, "last_assistant", None):
                result["assisted_by"] = self.last_assistant
            result.update({"test": test, "success": test.success,
                           "roll": test.roll, "target": test.target})
            if not test.success:
                self.state["failed_attempts"][choice_id] = self.state["failed_attempts"].get(choice_id, 0) + 1
                self.last_failed_choice = choice_id
                # Remember the clock around this attempt so a fate reroll
                # can refund its time cost (a reroll is a do-over, not a
                # fresh attempt).
                self._last_failed_hours = (hours_before, hours_after)
                for flag in choice.get("on_fail_flags", []):
                    if flag not in self.state["flags"]:
                        self.state["flags"].append(flag)
                if choice.get("fail_text"):
                    result["fail_text"] = choice["fail_text"]
                self._failure_feedback(choice, result)
                if choice.get("alternative_hint"):
                    result["alternative_hint"] = choice["alternative_hint"]
                result["next"] = choice.get("on_fail_next", self.state["scene"])
                self._apply_timeout(result)
                return result
        result = self._grant(choice, result)
        self._apply_timeout(result)
        if choice.get("result_text"):
            result["result_text"] = choice["result_text"]
        return result

    def reroll_failed(self, choice_id: str | None = None) -> dict | None:
        """Spend 1 fate point to reroll the last failed test (Phase 2.1).
        Returns the new result, or None if no reroll is possible."""
        choice_id = choice_id or getattr(self, "last_failed_choice", None)
        if not choice_id or self.character.fate_current <= 0:
            return None
        scene = self.adv["scenes"][self.state["scene"]]
        choice = next((c for c in scene["choices"] if c["id"] == choice_id), None)
        if not choice or not choice.get("skill"):
            return None
        self.character.fate_current -= 1
        # A fate reroll does not consume time: refund the failed attempt's
        # cost, but only if nothing time-consuming has happened since.
        hours = getattr(self, "_last_failed_hours", None)
        self._last_failed_hours = None
        if hours is not None:
            before, after = hours
            if self.state.get("hours", 0.0) == after and not self.state.get("timeout"):
                self.state["hours"] = before
        test = self._do_test(choice, reroll=True)
        result = {"ok": True, "choice": choice_id, "rerolled": True,
                  "test": test, "success": test.success, "roll": test.roll, "target": test.target}
        if not test.success:
            self.state["failed_attempts"][choice_id] = self.state["failed_attempts"].get(choice_id, 0) + 1
            self._failure_feedback(choice, result)
            result["next"] = choice.get("on_fail_next", self.state["scene"])
            return result
        result = self._grant(choice, result)
        if choice.get("result_text"):
            result["result_text"] = choice["result_text"]
        return result

    def run_special_scene(self, key: str, decider=None, report=None) -> bool:
        """Run a data-driven special scene (`adv['special_scenes'][key]`).
        Combat scenes spawn enemies from templates and apply on_win/on_lose
        scenes and flags. Returns True on a win."""
        spec = self.adv["special_scenes"][key]
        if spec.get("type", "combat") != "combat":
            raise ValueError(f"unsupported special scene type: {spec.get('type')!r}")
        (report or print)(f"\n{spec.get('intro', '')}")
        enemies = []
        for group in spec.get("enemies", []):
            template = by_id(self.data["enemies"]["enemies"], group["template"], "enemy template")
            prefix = group.get("name_prefix") or template["name"]
            for i in range(group.get("count", 1)):
                enemies.append(make_enemy(self.data, self.rng, f"{prefix} {i + 1}", group["template"]))
        encounter = {}
        self.last_rounds = run_party_encounter(self.data, self.rng, self._party, enemies, decider=decider, report=report, result=encounter)
        branch = spec.get("on_win" if encounter.get("outcome") == "won" else "on_lose", {})
        for flag in branch.get("flags", []):
            if flag not in self.state["flags"]:
                self.state["flags"].append(flag)
        if branch.get("scene"):
            self.state["scene"] = branch["scene"]
        return encounter.get("outcome") == "won"

    def run_workers_fight(self, decider=None, report=None) -> bool:
        """Phase 2.3: demand answers failed — the dock crew attacks.
        Defined in data (special_scenes.workers_fight)."""
        return self.run_special_scene("workers_fight", decider=decider, report=report)

    def run_confrontation(self, decider=None, report=None) -> bool:
        """Returns True if any acolyte survived. `decider` chooses every
        player action; without one the fight is scripted. A successful
        sneak (state['confrontation_surprise']) makes the hostiles miss
        the first round."""
        (report or print)("\n" + self.adv["confrontation"]["intro"])
        surprise = bool(self.state.pop("confrontation_surprise", False))
        enemies = [make_enemy(self.data, self.rng, tpl["name"], tpl["id"])
                   for tpl in self.data["enemies"]["enemies"]
                   if tpl["id"] in self.adv["confrontation"]["enemy_templates"]]
        encounter = {}
        self.last_rounds = run_party_encounter(self.data, self.rng, self._party, enemies,
                                               decider=decider, surprise_first_round=surprise, report=report, result=encounter)
        # Only a won fight reaches the aftermath; a retreat is a defeat.
        return encounter.get("outcome") == "won"

    def debrief(self, report=None):
        if self.state["xp_awarded"]:
            return
        report = report or print
        self.state["xp_awarded"] = True
        payout = self.adv.get("debrief", {})
        bonus = payout.get("per_clue_xp", 20) * len(self.state["clues"])
        for member in self._party:
            award_xp(member, payout.get("base_xp", 100) + bonus, self.data)
        title, text = evaluate_party_ending(self.state, self._party, self.adv)
        report(f"\n=== Debrief: {title} ===")
        report(text)
        report(f"Clues found: {len(self.state['clues'])}/{len(self.adv['clues'])}  "
               f"XP +{payout.get('base_xp', 100) + bonus} each")
        for member in self._party:
            report(f"  {member}")

    def save(self, path=None):
        path = path or self.save_path
        pathlib.Path(path).write_text(json.dumps(
            {"party": [character_to_dict(c) for c in self._party],
             "active_index": self._active_index,
             "character": character_to_dict(self.character),  # legacy convenience
             "state": self.state},
            indent=2), encoding="utf-8")
        print(f"Saved to {path}")

    @classmethod
    def load(cls, data, path, rng=None):
        try:
            payload = json.loads(pathlib.Path(path).read_text(encoding="utf-8"))
        except json.JSONDecodeError as exc:
            raise ValueError(f"save file {path} is not valid JSON: {exc}") from exc
        if not isinstance(payload, dict) or not isinstance(payload.get("state"), dict):
            raise ValueError(f"save file {path} has no state object")
        if "party" in payload:
            if not isinstance(payload["party"], list) or not payload["party"]:
                raise ValueError(f"save file {path} has an empty or invalid party")
            party = [character_from_dict(data, c) for c in payload["party"]]
            return cls(data, rng or random.Random(), adventure_data=load_adventure(data, "first_case"),
                       state=payload["state"], save_path=path, characters=party,
                       active_index=payload.get("active_index", 0))
        if "character" not in payload:
            raise ValueError(f"save file {path} has neither 'party' nor 'character'")
        return cls(data, rng or random.Random(), character_from_dict(data, payload["character"]),
                   load_adventure(data, "first_case"), state=payload["state"], save_path=path)


def load_adventure(data, adventure_id="first_case"):
    path = pathlib.Path("data/adventures", f"{adventure_id}.json")
    try:
        adv = json.loads(path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        raise ValueError(f"adventure {adventure_id} is not valid JSON: {exc}") from exc
    validate_adventure(adv, adventure_id)
    return adv


def validate_adventure(adv, adventure_id="first_case"):
    """Raise ValueError unless `adv` has the keys the engine dereferences."""
    if not isinstance(adv, dict):
        raise ValueError(f"adventure {adventure_id} is not a JSON object")
    missing = [k for k in ("id", "title", "scenes", "clues", "confrontation") if k not in adv]
    if missing:
        raise ValueError(f"adventure {adventure_id} is missing required keys: {missing}")
    for scene_id, scene in adv["scenes"].items():
        if not isinstance(scene.get("choices"), list):
            raise ValueError(f"adventure {adventure_id}: scene {scene_id!r} has no choices list")
    return adv


def cli_combat_decider(state):
    """Prompt-based decider for the CLI: weapon, target, aim, or a
    defensive / skill / retreat action. Invalid input falls back to a
    plain attack with the first weapon against the first living enemy."""
    actor = state["actor"]
    print(f"\n  >>> {actor.name}'s turn (Round {state['round']}) "
          f"-- Wounds {max(actor.wounds,0)}/{actor.max_wounds}, Crit {actor.critical_damage}/{actor.max_critical_damage}")
    for i, e in enumerate(state["living_enemies"], 1):
        print(f"      target {i}. {e.name} (Wounds {max(e.wounds,0)}/{e.max_wounds})")
    print("      Actions: 1=Attack  2=Brace  3=Dodge  4=Feint (Intimidation)  5=Chirurgy (heal ally)  6=Fall back")
    pick = input("    Choose action [1-6, default 1]: ").strip() or "1"
    if pick == "2": return {"action": "brace"}
    if pick == "3": return {"action": "dodge"}
    if pick == "4": return {"action": "feint"}
    if pick == "6": return {"action": "fallback"}
    if pick == "5":
        allies = [a for a in state["allies"] if a is not actor]
        if not allies: return {"action": "brace"}
        for i, a in enumerate(allies, 1): print(f"      heal {i}. {a.name} (Wounds {max(a.wounds,0)}/{a.max_wounds})")
        n = input("    Heal ally [number, default 1]: ").strip()
        return {"action": "chirurgy", "ally": allies[int(n)-1] if n.isdigit() and 1 <= int(n) <= len(allies) else allies[0]}
    weapons = state["weapons"]
    if not weapons: return {"action": "brace"}
    for i, w in enumerate(weapons, 1): print(f"      weapon {i}. {w['name']} ({w['type']}, {w['damage']})")
    n = input(f"    Weapon [1-{len(weapons)}, default 1]: ").strip()
    weapon = weapons[int(n)-1] if n.isdigit() and 1 <= int(n) <= len(weapons) else weapons[0]
    n = input(f"    Target [1-{len(state['living_enemies'])}, default 1]: ").strip()
    target = state["living_enemies"][int(n)-1] if n.isdigit() and 1 <= int(n) <= len(state["living_enemies"]) else state["living_enemies"][0]
    aim = input("    Aim? (+10 to hit, target cannot dodge) [y/N]: ").strip().lower() == "y"
    return {"action": "attack", "weapon_id": weapon["id"], "target": target, "aim": aim}


def run_interactive(engine: AdventureEngine, scripted=None):
    """Main loop. `scripted` = optional list of choice ids (for demos/tests)."""
    print(f"\n=== {engine.adv['title']} ===")
    scripted = list(scripted or [])
    while True:
        scene_id = engine.state["scene"]
        if scene_id == "__party__":
            print("\n--- Retinue Roster ---  (tests use the active acolyte)")
            for i, c in enumerate(engine.party, 1):
                print(f"  {i}. {c}{'  <-- active' if i - 1 == engine._active_index else ''}")
            pick = input("Switch active acolyte [number, 0 = back]: ").strip()
            if pick.isdigit() and 1 <= int(pick) <= len(engine.party):
                engine.set_active(int(pick) - 1)
            engine.state["scene"] = "safehouse"
            continue
        if scene_id == "__notebook__":
            print("\n--- Notebook ---")
            print(engine.notebook_text())
            engine.state["scene"] = "safehouse"
            continue
        if scene_id == "__workers_fight__":
            engine.run_workers_fight(decider=None if scripted else cli_combat_decider)
            continue
        if scene_id == "__debrief__":
            engine.debrief()
            return
        if scene_id == "__confrontation__":
            if engine.run_confrontation(decider=None if scripted else cli_combat_decider):
                engine.state["scene"] = "aftermath"
                continue
            else:
                title, text = evaluate_party_ending(engine.state, engine.party, engine.adv)
                print(f"\n=== {title} ===\n{text}")
                print("\n".join(f"  {c}" for c in engine.party))
            return
        if scene_id == "__save_quit__":
            engine.save()
            print("Good hunting.")
            return
        if scene_id == "__quit__":
            print("Good hunting.")
            return
        title, text, hint = engine.render_scene(scene_id)
        print(f"\n--- {title} ---\n{text}")
        if hint:
            print(f"  >> {hint}")
        available = [(c, l) for c, l in engine.available_choices(scene_id) if not l]  # locked options are not shown at all
        for i, (choice, lock) in enumerate(available, 1):
            label, detail = engine.choice_display(choice)
            tag = f"  [{choice['skill']}, {choice.get('difficulty', 'normal')}]" if choice.get("skill") else ""
            print(f"  {i}. {label}{tag}" + (f"  {lock}" if lock else ""))
            if detail:
                print(f"       {detail}")
        if scripted:
            choice_id = scripted.pop(0)
        else:
            pick = input("Choose [number]: ").strip()
            if not pick.isdigit() or not 1 <= int(pick) <= len(available):
                print("Invalid choice.")
                continue
            choice_id = available[int(pick) - 1][0]["id"]
        assist = False
        if not scripted:
            _c = next(c for c in available if c[0]["id"] == choice_id)[0]
            if _c.get("skill") and len(engine.party) > 1:
                _alt = engine.best_assistant(_c)
                if _alt is not None:
                    assist = input(f"  Let {_alt.name} assist (+10)? [y/N]: ").strip().lower() == "y"
        result = engine.process_choice(choice_id, assist=assist)
        if not result["ok"]:
            print(f"  {result.get('error', 'That failed.')}")
            continue
        if result.get("success") is False:
            print(f"  Test failed (roll {result['roll']}).")
            if result.get("fail_text"):
                print(f"  {result['fail_text']}")
            if result.get("escalation_text"):
                print(f"  {result['escalation_text']}")
            if result.get("exhausted"):
                print("  This approach has run its course and is no longer available.")
            if result.get("alternative_hint"):
                print(f"  Alternative: {result['alternative_hint']}")
            if engine.character.fate_current > 0 and not scripted:
                if input(f"  Spend 1 fate point to reroll? (have {engine.character.fate_current}) [y/N]: ").strip().lower() == "y":
                    rerolled = engine.reroll_failed()
                    if rerolled and rerolled.get("success"):
                        print(f"  Fate reroll succeeded (roll {rerolled['roll']} vs {rerolled['target']}).")
                        result = rerolled
                    else:
                        print(f"  Fate reroll failed (roll {rerolled['roll']})." if rerolled else "  No reroll possible.")
            elif engine.character.fate_current <= 0:
                print("  (No fate points left for a reroll.)")
        if result.get("success"):
            if not result.get("rerolled") and result.get("test"):
                print(f"  Test succeeded (roll {result['roll']} vs {result['target']}).")
            if result.get("result_text"):
                print(f"  {result['result_text']}")
            for clue_id in result.get("new_clues", []):
                print(f"  Clue found: {engine.adv['clues'][clue_id]['name']}")
        engine.state["scene"] = result["next"]


def main(argv=None):
    parser = argparse.ArgumentParser(description="Phase 2 adventure: The Silent Bell")
    parser.add_argument("--seed", type=int, default=None)
    parser.add_argument("--load", help="load a save file instead of starting new")
    parser.add_argument("--save", default="savegame.json")
    parser.add_argument("--scripted", help="comma-separated choice ids (demo / testing)")
    parser.add_argument("--new", action="store_true", help="force a new game")
    parser.add_argument("--party-size", type=int, default=3, help="party size 1-4 (default 3)")
    args = parser.parse_args(argv)
    data = load_all()
    rng = random.Random(args.seed)
    if args.load:
        engine = AdventureEngine.load(data, args.load, rng)
    elif not args.new and pathlib.Path(args.save).exists() and not args.scripted:
        print(f"Existing save found ({args.save}).")
        if input("Load it? [Y/n]: ").strip().lower() in ("", "y"):
            engine = AdventureEngine.load(data, args.save, rng)
        else:
            engine = new_engine(data, rng, args.save, party_size=args.party_size)
    else:
        engine = new_engine(data, rng, args.save, party_size=args.party_size)
    scripted = args.scripted.split(",") if args.scripted else None
    run_interactive(engine, scripted=scripted)
    return 0


def new_engine(data, rng, save_path, party_size=3):
    adv = load_adventure(data, "first_case")
    specs = adv.get("party", [adv["starting_character"]])[:max(1, min(4, party_size))]
    party = [generate_character(data, rng, s["name"], s["homeworld"], s["career"]) for s in specs]
    for member in party:
        print(f"\nGenerated: {member}")
    return AdventureEngine(data, rng, adventure_data=adv, save_path=save_path, characters=party)


if __name__ == "__main__":
    sys.exit(main())
