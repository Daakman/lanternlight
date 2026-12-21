# Decisions Log

Record every locked decision here, newest first. Format: date — decision — why.

## 2026-12-20 — Phase 1.1 balance patch
- **Adopt a wounds buffer.** Starting wounds `6 + TGH bonus + d5 +
  homeworld modifier` (roughly 8-16) instead of a plain `d5 + modifier`
  (1-7), and a separate critical-damage pool (cap 10) for overkill.
  Rationale: a d5-only model made one lucky hit lethal; a wounds buffer
  fixes exactly this while keeping the grimdark lethality. Everything else
  stays faithful to the d100 system.

## 2026-12-19 — Phase 0 started
- **Scope: 1–4 players.** Solo is the Phase 2 target; 2–4 hot-seat/local co-op
  is a Phase 4 goal. Online play is out of scope.
- **Combat: turn-based tactical**, tabletop-style. Rejected real-time action
  for v1: it would require throwing away the dice-driven resolution that
  defines the source system.
- **Fidelity: faithful mechanics, renamed setting.** Keep the d100
  roll-under system, 9 characteristics, careers, corruption/insanity.
  Rename every faction, place, organisation, and proper noun (see
  `03-ip-and-naming.md`).
- **Platform: PC only.**
- **Engine: undecided.** Godot 4 recommended over Unity (free, open-source,
  no licensing friction, sufficient 3D); final call after the Phase 1
  prototype proves the rules feel right. Both run the same data files.

## Phase 0 open questions (resolve before Phase 2)
1. Working title: "Lanternfall" is a placeholder only.
2. Original setting name for the sector/home system (proposed: the
   *Emberreach Sector* — confirm or replace).
3. Starting party size for the first adventure: 1 solo acolyte or 4?
   (Leaning 1, expandable — decision needed when writing the adventure.)
4. Do we keep the 9-characteristic names/abbreviations (WS, BS, STR, TGH,
   AGIL, INT, PER, WP, FEL) — they are generic enough to keep; confirm.
