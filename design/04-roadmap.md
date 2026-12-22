# Roadmap

## Phase 0 — Design & data DONE
- [x] Decisions locked (players, combat, fidelity, platform)
- [x] Design doc, mechanics spec, IP/naming guide
- [x] Starter data: characteristics, skills, homeworlds, careers, weapons
- [ ] Review pass with the project owner; resolve open questions in
      `00-decisions.md`

## Phase 1 — Python rules engine DONE
- [x] Dice engine (d100, crits, dramatic results, assistance)
- [x] Character generation from `data/*.json`
- [x] Skill tests + Degrees of Difficulty
- [x] Turn-based combat resolution (initiative, hit tests, dodge, damage/armour)
- [x] Wounds, corruption/insanity, fate points, XP/advances
- [x] Automated tests: 22 passing; demo CLI `python -m prototype.main --demo --seed 42`

## Phase 1.1 — wounds-buffer model + critical damage DONE
- [x] Starting wounds: `6 + TGH bonus + d5 + homeworld modifier` (~8-16)
- [x] Critical-damage pool (cap 10): overkill spills in; simple conditions
- [x] New tests: 29 total passing; demo shows overkill (crit +3) and survival
- Open playtest note: weak enemies now deal 0 damage often vs high TGH +
  light armour (pre-existing armour/Toughness stacking). Enemy/weapon
  tuning is a Phase 2 playtest task.

## Phase 2 — First playable adventure (2D/text) DONE
- [x] "The Silent Bell": hub (safehouse) + 3 investigation sites + confrontation
- [x] Data-driven scene/clue/flag system, skill-test choices, notebook
- [x] Save/load (JSON) with full character + adventure state round-trip
- [x] Debrief with 5 endings based on clues/condition; XP per clue
- [x] 36 tests passing; scripted playthrough verified end-to-end
## Phase 2.1 — Balance fixes from playtesting DONE
- [x] Fate-point rerolls on failed investigation tests (interactive prompt)
- [x] First checks at each site softened; Trooper gains Tech-Use / Lore
- [x] Retries allowed, each prior failure -10 to the target
- [x] Confrontation unlocks with 1 clue OR all three sites visited
- [x] Combat pacing: enforcer rifle (pen 1), stronger enemies, player +20 hit
- Playtest (20 seeds, thorough): clues 0.85 -> 1.75, fights 12/20 -> 20/20,
  hack_ledger 0% -> 40%, down 2/20 (old, toothless) -> 5/20 (real damage)
## Phase 2.2 — Party of 1-4 DONE
- [x] Party roster (4 templates: Trooper / Scholar / Lawkeeper / Runner)
- [x] Active-acolyte switching (CLI roster menu + GUI dropdown); tests use active
- [x] Multi-ally combat via run_party_encounter (shared initiative)
- [x] Party saves (legacy single-character saves still load); party debrief
- [x] 52 tests passing; party playthrough + GUI switch verified

## Phase 2.5 - Tkinter GUI front-end DONE
- [x] gui/app.py: status bar, scene text, choice buttons, notebook, fate reroll dialog
- [x] Combat/debrief output captured into the GUI log; save/new-game controls
- [x] Smoke test: window builds and drives the engine headlessly

## Phase 3 — 2D top-down/isometric (Godot 4, decision confirmed) IN PROGRESS (engine port done; converted from 3D prototype)
- [x] Godot 4.8 (Mono) + .NET 10 SDK installed; `godot/` project builds
      and runs headless. Godot.NET.Sdk/GodotSharp vendored in
      `godot/local-feed` (offline restore); `nuget.config` pins it.
- [x] Phase 1 port, part 1: dice + character generation in
      `src/Lanternfall.Core` (BCL-only, no Godot deps). 15 console tests
      in `tests/Lanternfall.Tests` ported from test_dice/test_character.
      Data stays single-source in repo-root `data/` (unchanged).
- [x] Phase 1 port, part 2: combat (damage expressions, initiative,
      hit/dodge, Toughness/armour/braced, MakeEnemy) + progression
      (XP advances, fate, corruption/insanity). 35 console tests total.
- [x] Phase 2 port: adventure engine (scenes/clues/flags, time clock,
      wardrobe, knowledge plays, party assistance) + Godot UI
      (`AdventureData`/`AdventureEngine`/`EncounterRunner` in
      `src/Lanternfall.Core`). "The Silent Bell"
      is playable end-to-end in the Godot build.
- [x] C# playthrough harness (3 strategies x 20 seeds) mirroring
      `playtest/playtest.py`; 66 console tests total (incl. parity fixtures
      and P2 fixes, see below)
- [x] Phase 3a: 2D top-down world (5 procedural zones: safehouse, Dock 9,
      archive, viaduct, chapel) + third-person controller + hotspot
      interaction (gates fire travel choices; NPCs/props open the scene
      panel); fate-reroll button in the panel; builds clean (0 warnings)
      and runs headless. Launchers fixed (FOR /R discovery).
- [x] Automated UI playthrough suite (`godot/PlaythroughSuite.cs` +
      `godot/UiHarness.cs`, `godot/Run Playthrough Test.bat`): 10
      strategy runs through the real UI headlessly (stances, routes,
      approaches, failure branches, timeouts); caught and fixed the
      log-freeze and a Debrief crash (GetArrayLength on the clues
      object).
- [ ] Phase 3b: tile-tactical combat on the isometric grid (grid, movement, range
      bands, cover, initiative UI, enemy AI) replacing the auto-fight

## Post-review hardening (P1/P2 fixes from external review)
- [x] CLI shows failed tests and offers fate rerolls (was dead code behind
      an `ok` check); retreat no longer counts as a win in either engine;
      Phase 1 demo crash on enemy hits fixed.
- [x] Fate reroll re-rolls at the original target (no extra −10);
      `assisted_by` credit cleared per test; outfit armour tracked per
      party member instead of one shared base.
- [x] Adventure content moved out of the engines: endings, special
      scenes, notebook, site visits, debrief payout, timeout text all live
      in `data/adventures/first_case.json` (Python + C#).
- [x] Data and save validation in `load_all` / `AdventureEngine.load`;
      shared `tests/parity_fixtures.json` checked by both test suites.
- [x] GUI: reroll crash when no reroll is possible, `alternative_hint`
      key, mojibake and blank-line cleanup.
- [x] Hygiene: LICENSE, CI (pytest + dotnet), launchers use
      `%USERPROFILE%`, `nuget.config` falls back to nuget.org.
- Current counts: **139 Python tests, 66 C# tests** (all passing locally;
  C# suite runs in CI).

## Phase 4 — Depth
- Seer powers + Hollow backlash, party of 4, more careers/homeworlds,
  multiple linked investigations, reputation, multiple endings
