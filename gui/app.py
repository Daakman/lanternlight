"""Phase 2.5: Tkinter GUI front-end for "The Silent Bell".

Thin front-end over prototype.adventure.AdventureEngine — all rules,

clues, and combat still live in the engine. Run:
    python -m gui.app

"""

import random
import tkinter as tk

from tkinter import messagebox, scrolledtext

from gui.tk_support import ensure_tcl_tk_libraries
from prototype.adventure import AdventureEngine, load_adventure

from prototype.character import generate_character

from prototype.data_loader import load_all

class AdventureGUI(tk.Tk):
    def __init__(self, data=None, rng=None, engine=None):
        ensure_tcl_tk_libraries()
        super().__init__()
        self.title("The Silent Bell — Lanternate Acolyte")
        self.geometry("900x800")
        self.data = data or load_all()
        self.rng = rng or random.Random()
        self.engine = engine or self._new_engine()
        self._build()
        self.refresh()
    def _new_engine(self):
        adv = load_adventure(self.data, "first_case")
        specs = adv.get("party", [adv["starting_character"]])[:3]
        party = [generate_character(self.data, self.rng, s["name"],
                                    s["homeworld"], s["career"]) for s in specs]
        return AdventureEngine(self.data, self.rng, adventure_data=adv,
                               save_path="savegame.json", characters=party)
    # -- layout --------------------------------------------------------
    def _build(self):
        self.status = tk.Label(self, anchor="w", font=("Consolas", 10), wraplength=840)
        self.status.pack(fill="x", padx=8, pady=(8, 2))
        self.scene_title = tk.Label(self, font=("Georgia", 16, "bold"), anchor="w")
        self.scene_title.pack(fill="x", padx=8, pady=(6, 2))
        self.scene_text = scrolledtext.ScrolledText(self, height=8, wrap="word",
                                                    font=("Georgia", 12), state="disabled")
        self.scene_text.pack(fill="both", padx=8, pady=4)
        self.log = scrolledtext.ScrolledText(self, height=9, wrap="word",
                                             font=("Consolas", 10), state="disabled")
        self.log.pack(fill="both", padx=8, pady=4)
        btn_outer = tk.Frame(self)
        btn_outer.pack(fill="both", expand=True, padx=8, pady=6)
        self._btn_canvas = tk.Canvas(btn_outer, highlightthickness=0)
        self._btn_scroll = tk.Scrollbar(btn_outer, orient="vertical", command=self._btn_canvas.yview)
        self.buttons_frame = tk.Frame(self._btn_canvas)
        self._btn_canvas.create_window((0, 0), window=self.buttons_frame, anchor="nw", width=880)
        self._btn_canvas.configure(yscrollcommand=self._btn_scroll.set)
        self._btn_canvas.pack(side="left", fill="both", expand=True)
        self._btn_scroll.pack(side="right", fill="y")
        self.buttons_frame.bind("<Configure>", lambda e: self._btn_canvas.configure(scrollregion=self._btn_canvas.bbox("all")))
        bar = tk.Frame(self); bar.pack(fill="x", padx=8, pady=(0, 8))
        tk.Button(bar, text="New Game", command=self._on_new).pack(side="left")
        tk.Button(bar, text="Save", command=self._on_save).pack(side="left", padx=6)
        tk.Button(bar, text="Notebook", command=self._on_notebook).pack(side="left", padx=6)
        tk.Button(bar, text="Quit", command=self.destroy).pack(side="right")
        tk.Label(bar, text="Active:").pack(side="left", padx=(12, 2))
        self.active_var = tk.StringVar()
        self.active_menu = tk.OptionMenu(bar, self.active_var, "", command=self._on_active)
        self.active_menu.pack(side="left")
    def _show(self, widget, text):
        widget.config(state="normal"); widget.delete("1.0", "end")
        widget.insert("end", text); widget.config(state="disabled")
    def _log(self, text):
        self.log.config(state="normal")
        self.log.insert("end", text.rstrip() + "\n")
        self.log.see("end"); self.log.config(state="disabled")
    def _status_text(self):
        c = self.engine.character
        stats = " ".join(f"{k.upper()} {v}" for k, v in c.characteristics.items())
        return (f"{c.name}  |  {stats}  |  Wounds {max(c.wounds, 0)}/{c.max_wounds}  "
                f"Crit {c.critical_damage}/{c.max_critical_damage} ({c.condition})  "
                f"Fate {c.fate_current}  XP {c.xp}  Corruption {c.corruption}  Insanity {c.insanity}  "
                f"|  Clues: {len(self.engine.state['clues'])}/{len(self.engine.adv['clues'])}  |  {self.engine.clock_text()}")
    # -- rendering -----------------------------------------------------
    def refresh(self):
        engine = self.engine
        self.status.config(text=self._status_text())
        try:
            self.active_menu["menu"].delete(0, "end")
            for member in engine.party:
                self.active_menu["menu"].add_command(label=member.name, command=lambda n=member.name: self._on_active(n))
            self.active_var.set(engine.character.name)
        except AttributeError:
            pass
        for w in self.buttons_frame.winfo_children():
            w.destroy()
        scene_id = engine.state["scene"]
        if scene_id == "__notebook__":
            self.scene_title.config(text="Notebook")
            self._show(self.scene_text, engine.notebook_text())
            self._make_button("Back to the Safehouse", lambda: self._goto("safehouse"))
            return
        if scene_id not in engine.adv["scenes"]:
            return
        title, text, hint = engine.render_scene(scene_id)
        self.scene_title.config(text=title)
        if hint:
            text += f"\n\n>> {hint}"
        if getattr(self, "_pending_outcome", None):
            text += f"\n\n>> Result of last action:\n{self._pending_outcome}"
            self._pending_outcome = None
        self._show(self.scene_text, text)
        shown = 0
        for choice, lock in engine.available_choices(scene_id):
            if lock:
                continue  # locked options are never shown, greyed or otherwise
            shown += 1
            label, detail = engine.choice_display(choice)
            if choice.get("skill"):
                label += f"  [{choice['skill']}, {choice.get('difficulty', 'normal')}]"
            if detail:
                label += f"\n    {detail}"
            self._make_button(label, lambda cid=choice["id"]: self._on_choice(cid))
        if not shown:
            self._show(self.scene_text, text + "\n\n(No actions are available here yet.)")
    def _make_button(self, text, command, state="normal"):
        tk.Button(self.buttons_frame, text=text, anchor="w", command=command,
                  state=state, padx=10, pady=4).pack(fill="x", pady=2)
        self._btn_canvas.configure(scrollregion=self._btn_canvas.bbox("all"))
        self._btn_canvas.yview_moveto(0)
    def _goto(self, scene_id):
        self.engine.state["scene"] = scene_id
        self.refresh()
    # -- actions -------------------------------------------------------
    def _on_active(self, _name=None):
        target = _name or self.active_var.get()
        for i, member in enumerate(self.engine.party):
            if member.name == target:
                self.engine.set_active(i)
        self.refresh()
    def _on_new(self):
        self.engine = self._new_engine()
        self._log("New game started.")
        self.refresh()
    def _on_save(self):
        self.engine.save()
        messagebox.showinfo("Saved", f"Saved to {self.engine.save_path}")
    def _on_notebook(self):
        self._goto("__notebook__")
    def _on_choice(self, choice_id):
        engine = self.engine
        actor_index, assist = None, False
        _scene = engine.adv["scenes"].get(engine.state["scene"], {})
        _choice = next((c for c in _scene.get("choices", []) if c["id"] == choice_id), None)
        if _choice and _choice.get("skill") and len(engine.party) > 1:
            actor_index, assist = self._ask_who_attempts(_choice)
        result = engine.process_choice(choice_id, actor_index=actor_index, assist=assist)
        if not result.get("ok"):
            self._log(result.get("error", "That failed."))
            self.refresh(); return
        if result.get("test"):
            if result.get("success"):
                self._log(f"Test succeeded (roll {result['roll']} vs {result['target']})."
                          + (f"  [{result['assisted_by']} assisted. (+10)]" if result.get("assisted_by") else ""))
            else:
                # On failure: show only the roll and what happened in the
                # world -- never the target or the numerical penalty.
                self._log(f"Test failed (roll {result['roll']}).")
                if result.get("fail_text"):
                    self._log(result["fail_text"])
                if result.get("escalation_text"):
                    self._log(result["escalation_text"])
                if result.get("exhausted"):
                    self._log("This approach has run its course and is no longer available.")
                if result.get("alternative_hint"):
                    self._log(result["alternative_hint"])
                if engine.character.fate_current > 0:
                    if messagebox.askyesno("Fate Point", f"Spend 1 fate point to reroll? (have {engine.character.fate_current})"):
                        rerolled = engine.reroll_failed()
                        if rerolled and rerolled.get("success"):
                            self._log(f"Fate reroll succeeded (roll {rerolled['roll']} vs {rerolled['target']}).")
                            result = rerolled
                        else:
                            if rerolled:
                                self._log(f"Fate reroll failed (roll {rerolled['roll']}).")
                                if rerolled.get("escalation_text"):
                                    self._log(rerolled["escalation_text"])
                            else:
                                self._log("No reroll possible.")
        if result.get("result_text"):
            self._log(result["result_text"])
        for clue_id in result.get("new_clues", []):
            self._log(f"Clue found: {engine.adv['clues'][clue_id]['name']}")
        nxt = result["next"]
        outcome_lines = []
        if result.get("test"):
            outcome_lines.append(f"{'Succeeded' if result.get('success') else 'FAILED'} (roll {result.get('roll')}).")
        if result.get("result_text"):
            outcome_lines.append(result["result_text"])
        if result.get("fail_text"):
            outcome_lines.append(result["fail_text"])
        for clue_id in result.get("new_clues", []):
            outcome_lines.append(f"Clue found: {engine.adv['clues'][clue_id]['name']}")
        self._pending_outcome = "\n".join(outcome_lines) or None
        if nxt == "__workers_fight__":
            self._run_combat("workers")
        elif nxt == "__confrontation__":
            self._run_combat("confrontation")
        elif nxt == "__debrief__":
            self._finish_run(outcome=self._debrief_to_log())
        elif nxt == "__save_quit__":
            self._on_save(); self.destroy()
        elif nxt == "__notebook__":
            self._goto("__notebook__")
        else:
            engine.state["scene"] = nxt
            self.refresh()
    def _ask_who_attempts(self, choice):
        """Dialog for a skill test with a party: attempt as active acolyte,
        let the best other acolyte do it, or get +10 assistance.
        Returns (None, False) when prompts are disabled (headless tests)."""
        if getattr(self, "_no_prompts", False):
            return None, False
        engine = self.engine
        best = engine.best_assistant(choice)
        if best is None:
            return None, False
        dlg = tk.Toplevel(self); dlg.title(f"{choice['skill']} test")
        dlg.transient(self); dlg.grab_set()
        tk.Label(dlg, text=f"{choice['label']}\n\nActive: {engine.character.name} ({choice['skill']} bonus {engine.character.skills.get(choice['skill'], 0) + engine.character.characteristics.get('fel', 0) * 0})\nBest alternative: {best.name} ({choice['skill']} bonus {best.skills.get(choice['skill'], 0)})",
                 justify="left", padx=10, pady=8).pack()
        out = [(None, False)]
        def done(v):
            out[0] = v; dlg.destroy()
        tk.Button(dlg, text=f"{engine.character.name} attempts it", command=lambda: done((None, False))).pack(fill="x", padx=10, pady=1)
        tk.Button(dlg, text=f"{best.name} attempts it instead", command=lambda: done((engine.party.index(best), False))).pack(fill="x", padx=10, pady=1)
        tk.Button(dlg, text=f"{engine.character.name} attempts it, {best.name} assists (+10)", command=lambda: done((None, True))).pack(fill="x", padx=10, pady=1)
        self.wait_window(dlg)
        return out[0]
    def _combat_decider(self, state):
        """Modal decision dialog for one player turn. Returns a decision
        dict understood by run_party_encounter. Blocks until a button is
        pressed, so combat is never auto-played in the GUI."""
        actor = state["actor"]
        dlg = tk.Toplevel(self)
        dlg.title(f"{actor.name}'s turn — Round {state['round']}")
        dlg.transient(self); dlg.grab_set()
        result = {"action": "attack", "weapon_id": state["weapons"][0]["id"] if state["weapons"] else "combat_stick",
                  "target": state["living_enemies"][0], "aim": False}
        tk.Label(dlg, text=f"{actor.name} — Wounds {max(actor.wounds,0)}/{actor.max_wounds}, Crit {actor.critical_damage}/{actor.max_critical_damage}\n"
                           + "\n".join(f"Enemy: {e.name} — Wounds {max(e.wounds,0)}/{e.max_wounds}" for e in state["living_enemies"]),
                 justify="left", padx=10, pady=6).pack()
        aim_var = tk.BooleanVar()
        tk.Checkbutton(dlg, text="Aim (+10 to hit, target cannot dodge)", variable=aim_var).pack()
        def done():
            result["aim"] = aim_var.get(); dlg.destroy()
        for w in state["weapons"]:
            for e in state["living_enemies"]:
                tk.Button(dlg, text=f"Attack {e.name} with {w['name']} ({w['type']}, {w['damage']})",
                          command=lambda wid=w["id"], tgt=e: (result.update(weapon_id=wid, target=tgt, action="attack"), done())).pack(fill="x", padx=10, pady=1)
        tk.Button(dlg, text="Brace (halve damage until next turn)", command=lambda: (result.update(action="brace"), done())).pack(fill="x", padx=10, pady=1)
        tk.Button(dlg, text="Dodge (next attack may be dodged)", command=lambda: (result.update(action="dodge"), done())).pack(fill="x", padx=10, pady=1)
        tk.Button(dlg, text="Feint (Intimidation, Hard: hostiles -10 to hit this round)", command=lambda: (result.update(action="feint"), done())).pack(fill="x", padx=10, pady=1)
        allies = [a for a in state["allies"] if a is not actor]
        for a in allies:
            tk.Button(dlg, text=f"Chirurgy: heal {a.name} (Wounds {max(a.wounds,0)}/{a.max_wounds})",
                      command=lambda ally=a: (result.update(action="chirurgy", ally=ally), done())).pack(fill="x", padx=10, pady=1)
        tk.Button(dlg, text="Fall back (withdraw from the fight)", command=lambda: (result.update(action="fallback"), done())).pack(fill="x", padx=10, pady=1)
        dlg.bind("<Escape>", lambda _e: done())
        self.wait_window(dlg)
        return result
    def _combat_report(self, lines, text):
        lines.append(text)
        self._log(text)
        self.status.config(text=self._status_text())
        self.update_idletasks()
    def _run_combat(self, kind):
        engine = self.engine
        lines = []
        report = lambda text: self._combat_report(lines, text)
        if kind == "confrontation":
            survived = engine.run_confrontation(decider=self._combat_decider, report=report)
            if survived:
                engine.state["scene"] = "aftermath"
                self._pending_outcome = "\n".join(lines) or None
                self.refresh()
                return
            else:
                from prototype.adventure import evaluate_ending
                title, text = evaluate_ending(engine.state, engine.character)
                report(f"\n=== {title} ===\n{text}\nFinal state: {engine.character}")
            self._finish_run(outcome="\n".join(lines))
        else:
            engine.run_workers_fight(decider=self._combat_decider, report=report)
            report("\nCombat over. The docks scene is updated below — see flags/clues in the log.")
            self.refresh()
    def _debrief_to_log(self):
        lines = []
        self.engine.debrief(report=lambda text: self._combat_report(lines, text))
        return "\n".join(lines)
    def _finish_run(self, outcome=""):
        self._pending_outcome = None
        self.scene_title.config(text="Debrief")
        if outcome:
            self._show(self.scene_text, outcome)
        for w in self.buttons_frame.winfo_children():
            w.destroy()
        self._make_button("New Game", self._on_new)
        self._make_button("Quit", self.destroy)

def main():
    AdventureGUI().mainloop()
    return 0

if __name__ == "__main__":
    main()
