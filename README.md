# Project: Working Title — "Lanternfall" (placeholder)

A PC, turn-based tactical RPG: a grimdark, investigation-driven game of
d100 roll-under tests, careers, and lethal tactical combat, with an entirely
original setting.
See `design/03-ip-and-naming.md` — all names, factions, and text are
original; no third-party IP is used.

## Status

**Phase 0 — Design & data (in progress).** No playable game yet.
Next: Phase 1 — Python rules-engine prototype (see `design/04-roadmap.md`).

## Decisions locked

| Decision | Choice |
|---|---|
| Players | 1–4 (solo first; hot-seat / local co-op later, online out of scope) |
| Combat | Turn-based tactical, tabletop-style |
| Fidelity | Faithful mechanics, renamed setting |
| Platform | PC only |
| Engine | TBD — Godot 4 recommended; decide at end of Phase 1 (see `design/01-design-doc.md`) |

## Layout

```
design/   Design docs, mechanics spec, IP/naming guide, roadmap, decisions log
data/     Data-driven game definitions (JSON) — the source of truth for Phase 1+
prototype/ Phase 1 Python rules engine (not yet created)
game/     Engine project (Godot 4, Phase 3) (not yet created)
```

## How to work in this project

1. Read `design/01-design-doc.md` and `design/02-mechanics-spec.md` first.
2. Change rules in `data/*.json` first; code reads data, never hard-codes stats.
3. Every mechanics change gets a line in `design/00-decisions.md`.
