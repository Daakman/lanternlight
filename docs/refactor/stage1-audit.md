# Vesper Inquest — Stage 1 codebase and gameplay audit

Blind, read-only audit of repository `Daakman/lanternlight` at commit `61f7c47720c331a9e74d1a5c94c3340469102478` (`main`, “UI polish pass: banners, buttons, ammo, labels, NPC colors, arrival banner, combat log (#24)”).

This document is the only artefact of Stage 1. No game code, tests, data, or design files were changed. A later agent that has never seen the tree is expected to design a clean-room architecture from this text alone. Citations are `path:line` against that commit. **Current implemented behaviour is the spec.** Design docs are cited only when they diverge from code.

Placeholder geometric tiles and tokens are intentional. Art is out of scope.

The game’s own terms are used throughout: Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern’s Wrath, Wound Severity, Volley, Sweep.

---

## 0. Scope, method, and verification evidence

### 0.1 What was inspected

| Requested tree | Present at `61f7c47`? | Notes |
|---|---|---|
| `src/` | yes | `src/VesperInquest.Core/` (BCL-only rules + shell) and `src/VesperInquest.Playtester/` |
| `godot/` | yes | Godot 4.8 Mono project; default scene `Game2D.tscn` |
| `tests/` | yes | Custom console harness + parity fixtures + golden transcript |
| `tools/playtester` | **no** | The playtester lives at `src/VesperInquest.Playtester/` |
| `prototype/` | **no** | Retired Python prototype is only in git history at tag `python-prototype-final` |
| `data/` schemas | yes | 29 JSON catalogs; see §2 and §5 |

There is no GDScript and no Python in the live tree.

### 0.2 Commands run (read-only)

Environment: .NET SDK 10.0.405; Godot 4.8 Mono (`4.8.stable.mono.official.6b1d9928d`). The image `godot` on `PATH` is the non-Mono build and cannot load `.cs` scripts; suites were run with the Mono binary.

| Check | Result |
|---|---|
| `dotnet build VesperInquest.sln` | succeeded, 0 warnings |
| `dotnet build src/VesperInquest.Playtester/VesperInquest.Playtester.csproj -warnaserror` | succeeded |
| `dotnet build godot/VesperInquest.csproj -warnaserror` | succeeded |
| `dotnet run --project tests/VesperInquest.Tests` | **ALL 609 TESTS PASSED** |
| `dotnet run --project src/VesperInquest.Playtester -- --check-golden` | `golden transcript ok` |
| Playtester fuzz `--seed 42 --fuzz-seeds 8 --steps 200` with `VESPER_FUZZ_STRICT=1` | exit 0; 319 skips; 0 harness errors; 0 game errors; 0 stuck; probes 26/26 |
| Godot headless `EmberreachPlaythroughSuite.tscn` | `EMBERREACH SUITE ALL PASSED` |
| Godot headless `Game2DPlaythroughSuite.tscn` | `GAME2D SUITE ALL PASSED` |
| `godot/run_real_input_playtest.sh --mode=all --fuzz-seeds=2 --fuzz-steps=36` | `GAME2D REAL INPUT ALL PASSED` |

Passing suites do **not** mean the fragile flows in §4 are gone. Several current-behaviour bugs are untested or only exercised on a side path.

### 0.3 Repository line counts

Counted with **cloc 1.98**. `tokei` was not installed.

**Excluded:** `.git`, `bin/`, `obj/`, `godot/.godot/`, `godot/local-feed/` (vendored NuGet packages), `godot/.nuget-packages/`, `playtest-artifacts/`, `*.uid`, images, `.import`, and other binaries.

**Repo total (cloc):** 223 files; **82,062 code lines**; 1,113 comment; 5,200 blank; **88,375 physical lines** (code + comment + blank).

Tracked text files via `git ls-files` excluding binaries/`.uid`/`.import`: 227 files, 88,459 physical lines. The small gap versus cloc is classification (cloc skipped some non-language files such as `LICENSE`).

#### By language (cloc)

| Language | Files | Blank | Comment | Code |
|---|---:|---:|---:|---:|
| C# | 131 | 3,503 | 1,076 | 49,705 |
| JSON | 45 | 0 | 0 | 23,977 |
| Text (golden transcript) | 1 | 923 | 0 | 4,292 |
| Markdown | 25 | 728 | 0 | 3,361 |
| Bourne Shell | 1 | 14 | 5 | 171 |
| YAML | 2 | 7 | 2 | 131 |
| DOS Batch | 6 | 5 | 13 | 127 |
| PowerShell | 1 | 9 | 5 | 115 |
| Visual Studio Solution | 1 | 1 | 1 | 69 |
| MSBuild script | 4 | 0 | 8 | 57 |
| Godot Scene | 5 | 10 | 0 | 38 |
| XML (`godot/nuget.config`) | 1 | 0 | 3 | 19 |
| GDScript | 0 | 0 | 0 | 0 |
| Python | 0 | 0 | 0 | 0 |
| **SUM** | **223** | **5,200** | **1,113** | **82,062** |

#### By top-level folder (cloc code lines)

| Folder | Files | Code | Physical (tracked text) |
|---|---:|---:|---:|
| `src/` | 59 | 23,518 | 25,650 |
| `godot/` | 35 | 9,021 | 10,018 |
| `tests/` | 69 | 33,260 | 35,728 |
| `data/` | 29 | 12,661 | 12,661 |
| `design/` | 21 | 3,223 | 3,911 |
| `.github/` | 2 | 131 | 140 |
| repo root | 8–11 | ~248 | 351 |
| `docs/` | 0 at audit start | 0 | 0 |
| `tools/` | absent | — | — |
| `prototype/` | absent | — | — |

`src/` splits further: Core C# 52 files / 21,501 code; Playtester C# 5 files / 1,994 code.

#### Source-only vs test-only (cloc)

Definitions used here:

- **Source-only:** `src/VesperInquest.Core/` + Godot game UI (`godot/Scripts/Game2D/`, `godot/Scripts/Shell.cs`, `Game2D.tscn`, `Shell.tscn`, `project.godot`, `godot/VesperInquest.csproj`) + `data/`. This is the playable rules + presentation + catalogs.
- **Test-only:** `tests/` + `src/VesperInquest.Playtester/` + Godot suites/harnesses (`EmberreachPlaythroughSuite`, `Game2DPlaythroughSuite`, `Game2DRealInputSuite`, `*Harness.cs`, `update_real_input_report.cs`, suite `.tscn` files).

| Bucket | Files | Code | Blank | Comment |
|---|---:|---:|---:|---:|
| Source-only (Core + Godot game + data) | 100 | **38,633** | 1,845 | 601 |
| — Core only | 53 | 21,511 | 1,518 | 420 |
| — Godot game UI only | 18 | 4,461 | 327 | 181 |
| — `data/` | 29 | 12,661 | 0 | 0 |
| Test-only (C# tests + fixtures + golden + Playtester + Godot suites) | 85 | **39,429** | 2,591 | 483 |
| — `tests/` | 69 | 33,260 | 2,183 | 285 |
| — Playtester | 6 | 2,007 | 133 | 61 |
| — Godot suites/harnesses | 10 | 4,162 | 275 | 137 |

Playtester is grouped with tests because it is a headless audit CLI, not the shipping game. `data/` is grouped with source because it is the rules catalog.

C# physical lines in the per-file table below are `wc -l` (includes blanks and comments). cloc “code” is lower.

---

## 1. God files

**God-file definition used here:** a production C# file of **≥ 500 physical lines** under `src/VesperInquest.Core/` or the Godot game UI (`godot/Scripts/`), excluding test suites, harnesses, and the Playtester. **God-file count: 21.**

Partial types that were already split still count as god files when a single file remains ≥ 500 lines **or** when the partial aggregate is a single controller. Aggregates:

| Aggregate | Files | Physical lines |
|---|---|---:|
| `Game2D` partial | `Game2D.cs` + `Game2DCombat.cs` + `Game2DExploration.cs` + `Game2DScreens.cs` + `Game2DWidgets.cs` | 523+247+702+453+111 = **2,036** |
| `TacticalLoop` partial | `TacticalLoop.cs` + Types + Combat + Attack + Reactions + Actions + Turns + Ai + Results | 517+389+331+391+130+320+319+379+675 = **3,451** |
| `GameShell` + nested controllers | `GameShell.cs` + Systems + Views + Battle/CharGen/SaveLoad/Loadout/Progression controllers + Transitions + Exception | 1,686+383+312+1,990+499+529+287+181+74+9 = **5,950** |

The 21 files that should be split:

| File | Lines | Responsibilities | Split? |
|---|---:|---|---|
| `src/VesperInquest.Core/Shell/BattleController.cs` | 1990 | Nested `GameShell` type. Encounter start/leave, combatant factory, AI stepping, reactions, ammo, battle log formatting, wipe flags, power-in-battle (`Powers.FocusPower` on the **shell** RNG), wound sync. | **yes** |
| `src/VesperInquest.Core/Shell/GameShell.cs` | 1686 | Facade, screen setter, case/hub orchestration, dialogue, Bren duty, arrival banner, wipe recovery, Lantern-Spark survival UX, `ShellLcg`, investigation `RollD100`. | **yes** |
| `src/VesperInquest.Core/Downtime.cs` | 1296 | Safe House catalog, hub state, assignments, upgrades, rumors, meter LCG, XP spend bridge. | **yes** |
| `src/VesperInquest.Core/IsoRoomLayout.cs` | 1169 | Iso room catalog load/validate, fallback generation, explore pick, view build, NPC colours, Bren special cases. | **yes** |
| `src/VesperInquest.Core/CaseEngine.cs` | 1124 | Case graph, choices, skill tests, pending reroll, pending encounter, clues/flags. | **yes** |
| `src/VesperInquest.Core/GameData.cs` | 1060 | Loads 20 JSON catalogs and validates them. Does **not** load `chargen`, `downtime`, `bestiary`, campaign, cases, `turn_order`, `tactical_maps`. | **yes** |
| `src/VesperInquest.Core/SaveLoad.cs` | 986 | Envelope, checksum, v0/v1→v2 migration, slot IO. | **yes** |
| `src/VesperInquest.Core/Campaign.cs` | 964 | Emberreach chapter runner, endings, hub attach, case advance. | **yes** |
| `godot/Scripts/Shell.cs` | 818 | Entire text-shell UI: every screen, battle button grid, action dispatch. | **yes** |
| `src/VesperInquest.Core/TacticalGrid.cs` | 811 | Maps, terrain, occupancy, Dijkstra pathing, Bresenham LoS, cover, range bands, melee/gang, opportunity geometry, blast/cone. | **yes** (already a focused engine, but large) |
| `src/VesperInquest.Core/CharGen.cs` | 720 | Chargen catalog, rolled/point-buy, wounds/sparks/omen, loadouts. Own data loader. | **yes** |
| `godot/Scripts/Game2D/Game2DExploration.cs` | 702 | Hub/Case iso bind, walk animation, pick→popup, arrival/notice, Bren/NPC action wiring. | **yes** |
| `src/VesperInquest.Core/TacticalLoopResults.cs` | 675 | Attack/action/encounter DTOs and serialization helpers. | maybe (DTO dump) |
| `godot/Scripts/Game2D/ExplorationBoard2D.cs` | 600 | Floor draw, tokens/props, label plates, explore pick input. | **yes** |
| `src/VesperInquest.Core/TurnOrderRules.cs` | 588 | Typed parse of `turn_order.json` plus combat/criticals/fatigue catalog. | maybe |
| `src/VesperInquest.Core/Party.cs` | 570 | `MemberSnapshot`, retinue, assist/group tests, `TakeDamage`. | **yes** |
| `src/VesperInquest.Core/Bestiary.cs` | 557 | Adversary templates, AI intent, encounter-budget LCG. Own loader. | maybe |
| `src/VesperInquest.Core/Shell/SaveLoadController.cs` | 529 | Slot listing, v2 payload assembly, RNG restore, screen remap, catalog checks. | **yes** |
| `godot/Scripts/Game2D/Game2D.cs` | 523 | Lifecycle, shell boot, overlay chrome, render router, pointer, Escape, map-block probe. | **yes** (with other Game2D partials) |
| `src/VesperInquest.Core/TacticalLoop.cs` | 517 | Catalog cache, encounter start, initiative, seed mix, serialize/retreat, hardcoded fallback tables. | **yes** (hub of the partial) |
| `godot/Scripts/Game2D/CombatHud2D.cs` | 505 | Combat chrome, reaction modal, transition modal, hotbar filter/rename. | **yes** |

Near-god files just under 500 that still mix concerns: `CharGenController.cs` (499), `Progression.cs` (478), `Investigation.cs` (462), `Powers.cs` (457), `Game2DScreens.cs` (453), `ExplorationHud2D.cs` (436).

Large **non-production** files (not in the 21): `Game2DRealInputSuite.cs` 1763, `TacticalLoopTests.cs` 1252, `WiredSystemsTests.cs` 1092, `CombatAuditFixTests.cs` 1066, `Game2DRealInputHarness.cs` 974, `GameShellTests.cs` 870, tests `Program.cs` 865, `Game2DPlaythroughSuite.cs` 827, `FuzzSupport.cs` 741, `PlayerScreen.cs` 652.

### 1.1 Responsibilities of remaining production files

| File | Lines | Role |
|---|---:|---|
| `TacticalLoopAttack.cs` | 391 | `ResolveAttack` / `FinishAttack`, soak, Volley/Sweep |
| `TacticalLoopTypes.cs` | 389 | `TurnOrderRng`, `LoopCombatant`, catalogs, exceptions |
| `GameShellSystems.cs` | 383 | Powers / requisition / follow-lead / burn sparks |
| `TacticalLoopAi.cs` | 379 | Role/intent AI |
| `Fracture.cs` | 341 | Fracture gain, trauma, disorders, fear, shock |
| `TacticalLoopCombat.cs` | 331 | Hit location, burst progression, jam, `ApplyWounds`, injuries |
| `TacticalLoopActions.cs` | 320 | Action dispatch |
| `TacticalLoopTurns.cs` | 319 | Begin/advance turn, hazard/condition ticks, ammo |
| `GameShellViews.cs` | 312 | `ShellScreen` and view DTOs |
| `Corruption.cs` | 308 | Hollow-Taint gain, blights, purify |
| `LoadoutController.cs` | 287 | Loadout screen |
| `Equipment.cs` | 257 | Per-location armour, encumbrance, consumables |
| `Conditions.cs` | 199 | Out-of-combat member conditions/fatigue |
| `Sparks.cs` | 187 | Spend / burn / refresh Lantern-Sparks |
| `ProgressionController.cs` | 181 | Spend XP screen |
| `IsoLabelLayout.cs` | 166 | Exploration label geometry |
| `TalentRules.cs` | 150 | Talent ownership and combat/test effects |
| `IsoMath.cs` | 142 | Diamond projection, pick, camera clamp |
| `IsoExploreMove.cs` | 138 | Exploration walkability/path (not combat grid) |
| `IsoBoardView.cs` | 137 | Combat board view-model |
| `TacticalLoopReactions.cs` | 130 | Dodge/parry/OA, pending reaction resume |
| `ContentValidator.cs` | 125 | Case ↔ skills/bestiary/clue refs |
| `SkillTests.cs` | 123 | Non-combat skill target assembly |
| `ShellContent.cs` | 117 | Typed `shell_content.json` |
| `ExplorePickDecider.cs` | 110 | Explore click decision tree |
| `Dice.cs` | 89 | `IRng`, d100, `ResolveTest`, damage expressions |
| `LegacySaveDirectoryMigration.cs` | 88 | One-time save-directory copy |
| `AmmoDisplayLayout.cs` | 76 | Ammo pip layout math |
| `ShellTransitions.cs` | 74 | Only gate for screen/phase changes |
| `Lcg.cs` | 29 | Shared 32-bit LCG, FNV-1a, high-bit range map |
| `BattleTargetClick.cs` | 14 | Whether a target click should attack |
| `ShellRuleException.cs` | 9 | Expected shell rejection |
| `godot/.../Game2DCombat.cs` | 247 | Hotbar, tile/target clicks, AI-until-player |
| `godot/.../TacticalBoard2D.cs` | 172 | Combat diamonds, `_UnhandledInput` pick |
| `godot/.../IsoCamera2D.cs` | 114 | Pan/zoom/clamp/focus |
| `godot/.../Game2DWidgets.cs` | 111 | Labels/buttons/data-dir helpers |
| `godot/.../UnitToken2D.cs` | 78 | Combat token draw |
| `godot/.../ExplorationToken2D.cs` | 75 | Explore token draw |
| `godot/.../ButtonStyles.cs` | 62 | Shared button theme |
| `godot/.../IsoProp2D.cs` | 32 | Prop diamond |

Playtester: `Program.cs` 517 (CLI modes), `PlayerScreen.cs` 652 (player-facing actions), `FuzzSupport.cs` 741 (shared Godot-free fuzz), `FuzzRunner.cs` 202, `ActionGuard.cs` 76.

### 1.2 Full tracked-file table (physical `wc -l`, descending)

Design docs and scripts are included so a clean-room reader can see the whole tree. Binary/` .uid` / `.import` omitted.

| Lines | Path |
|---:|---|
| 5215 | `tests/golden/emberreach_seed42_cases3.txt` |
| 2000 | `data/iso_rooms.json` |
| 1990 | `src/VesperInquest.Core/Shell/BattleController.cs` |
| 1941 | `tests/tactical_loop_parity_fixtures.json` |
| 1939 | `tests/tactical_grid_parity_fixtures.json` |
| 1763 | `godot/Scripts/Game2DRealInputSuite.cs` |
| 1729 | `tests/campaign_parity_fixtures.json` |
| 1686 | `src/VesperInquest.Core/Shell/GameShell.cs` |
| 1433 | `tests/chargen_parity_fixtures.json` |
| 1296 | `src/VesperInquest.Core/Downtime.cs` |
| 1252 | `tests/VesperInquest.Tests/TacticalLoopTests.cs` |
| 1223 | `data/cases/lantern_vault.json` |
| 1169 | `src/VesperInquest.Core/IsoRoomLayout.cs` |
| 1152 | `data/cases/cinder_choir.json` |
| 1124 | `src/VesperInquest.Core/CaseEngine.cs` |
| 1092 | `tests/VesperInquest.Tests/WiredSystemsTests.cs` |
| 1066 | `tests/VesperInquest.Tests/CombatAuditFixTests.cs` |
| 1064 | `design/00-decisions.md` |
| 1060 | `src/VesperInquest.Core/GameData.cs` |
| 986 | `src/VesperInquest.Core/SaveLoad.cs` |
| 974 | `godot/Game2DRealInputHarness.cs` |
| 964 | `src/VesperInquest.Core/Campaign.cs` |
| 924 | `data/cases/ash_ledger.json` |
| 894 | `data/progression.json` |
| 877 | `tests/party_save_parity_fixtures.json` |
| 870 | `tests/VesperInquest.Tests/GameShellTests.cs` |
| 865 | `tests/VesperInquest.Tests/Program.cs` |
| 827 | `godot/Scripts/Game2DPlaythroughSuite.cs` |
| 818 | `godot/Scripts/Shell.cs` |
| 811 | `src/VesperInquest.Core/TacticalGrid.cs` |
| 807 | `data/chargen.json` |
| 798 | `tests/VesperInquest.Tests/EmberreachPlaythroughTests.cs` |
| 741 | `src/VesperInquest.Playtester/FuzzSupport.cs` |
| 720 | `src/VesperInquest.Core/CharGen.cs` |
| 702 | `godot/Scripts/Game2D/Game2DExploration.cs` |
| 702 | `tests/VesperInquest.Tests/AuditFixTests.cs` |
| 675 | `src/VesperInquest.Core/TacticalLoopResults.cs` |
| 670 | `data/bestiary.json` |
| 652 | `src/VesperInquest.Playtester/PlayerScreen.cs` |
| 644 | `tests/VesperInquest.Tests/AuditRegressionTests.cs` |
| 600 | `godot/Scripts/Game2D/ExplorationBoard2D.cs` |
| 592 | `tests/VesperInquest.Tests/LegacySaveMigrationTests.cs` |
| 588 | `src/VesperInquest.Core/TurnOrderRules.cs` |
| 584 | `tests/case_engine_parity_fixtures.json` |
| 570 | `src/VesperInquest.Core/Party.cs` |
| 557 | `src/VesperInquest.Core/Bestiary.cs` |
| 550 | `tests/VesperInquest.Tests/DialogueCharacterStateTests.cs` |
| 529 | `src/VesperInquest.Core/Shell/SaveLoadController.cs` |
| 523 | `godot/Scripts/Game2D/Game2D.cs` |
| 520 | `tests/progression_parity_fixtures.json` |
| 519 | `tests/VesperInquest.Tests/ForbiddenTermsTests.cs` |
| 517 | `src/VesperInquest.Core/TacticalLoop.cs` |
| 517 | `src/VesperInquest.Playtester/Program.cs` |
| 505 | `godot/Scripts/Game2D/CombatHud2D.cs` |
| 499 | `src/VesperInquest.Core/Shell/CharGenController.cs` |
| 478 | `src/VesperInquest.Core/Progression.cs` |
| 471 | `data/downtime.json` |
| 469 | `data/tactical_maps.json` |
| 462 | `src/VesperInquest.Core/Investigation.cs` |
| 457 | `src/VesperInquest.Core/Powers.cs` |
| 456 | `tests/VesperInquest.Tests/WipeRecoveryTests.cs` |
| 453 | `godot/Scripts/Game2D/Game2DScreens.cs` |
| 436 | `data/talents.json` |
| 436 | `godot/Scripts/Game2D/ExplorationHud2D.cs` |
| 430 | `tests/downtime_parity_fixtures.json` |
| 429 | `tests/bestiary_parity_fixtures.json` |
| 395 | `godot/Game2DUiHarness.cs` |
| 391 | `src/VesperInquest.Core/TacticalLoopAttack.cs` |
| 390 | `tests/VesperInquest.Tests/PartyHubDriftTests.cs` |
| 389 | `src/VesperInquest.Core/TacticalLoopTypes.cs` |
| 383 | `src/VesperInquest.Core/Shell/GameShellSystems.cs` |
| 379 | `src/VesperInquest.Core/TacticalLoopAi.cs` |
| 377 | `tests/VesperInquest.Tests/HardeningTests.cs` |
| 372 | `data/fracture.json` |
| 364 | `tests/VesperInquest.Tests/AuditBatchFixTests.cs` |
| 364 | `tests/VesperInquest.Tests/CampaignTests.cs` |
| 362 | `tests/VesperInquest.Tests/PartySaveTests.cs` |
| 359 | `tests/VesperInquest.Tests/CaseEngineTests.cs` |
| 359 | `tests/VesperInquest.Tests/IsoRoomLayoutTests.cs` |
| 345 | `tests/VesperInquest.Tests/DowntimeTests.cs` |
| 341 | `src/VesperInquest.Core/Fracture.cs` |
| 331 | `src/VesperInquest.Core/TacticalLoopCombat.cs` |
| 323 | `tests/VesperInquest.Tests/TacticalGridTests.cs` |
| 320 | `data/powers.json` |
| 320 | `src/VesperInquest.Core/TacticalLoopActions.cs` |
| 319 | `src/VesperInquest.Core/TacticalLoopTurns.cs` |
| 319 | `tests/parity_fixtures.json` |
| 316 | `tests/sparks_gear_parity_fixtures.json` |
| 314 | `godot/Scripts/EmberreachPlaythroughSuite.cs` |
| 313 | `tests/VesperInquest.Tests/NpcDialogueMenuTests.cs` |
| 312 | `src/VesperInquest.Core/Shell/GameShellViews.cs` |
| 310 | `data/turn_order.json` |
| 308 | `src/VesperInquest.Core/Corruption.cs` |
| 304 | `tests/VesperInquest.Tests/FuzzHardeningTests.cs` |
| 296 | `tests/corruption_fracture_parity_fixtures.json` |
| 294 | `data/investigation.json` |
| 292 | `tests/VesperInquest.Tests/SparksGearParity.cs` |
| 291 | `data/campaigns/emberreach_arc.json` |
| 287 | `src/VesperInquest.Core/Shell/LoadoutController.cs` |
| 279 | `tests/VesperInquest.Tests/Audit3FixTests.cs` |
| 278 | `tests/VesperInquest.Tests/ShellExceptionTests.cs` |
| 275 | `tests/VesperInquest.Tests/CharGenTests.cs` |
| 274 | `tests/VesperInquest.Tests/DefectFixTests.cs` |
| 266 | `design/17-tactical-turn-order-spec.md` |
| 264 | `tests/VesperInquest.Tests/TurnOrderRulesTests.cs` |
| 258 | `design/02-mechanics-spec.md` |
| 258 | `tests/investigation_parity_fixtures.json` |
| 257 | `src/VesperInquest.Core/Equipment.cs` |
| 252 | `tests/VesperInquest.Tests/PlaytestFixTests.cs` |
| 251 | `data/perils.json` |
| 250 | `tests/VesperInquest.Tests/FuzzGameBugTests.cs` |
| 247 | `godot/Scripts/Game2D/Game2DCombat.cs` |
| 247 | `tests/VesperInquest.Tests/WalkFixTests.cs` |
| 245 | `tests/VesperInquest.Tests/EmberreachMeterTests.cs` |
| 237 | `tests/VesperInquest.Tests/ContentLintTests.cs` |
| 237 | `tests/VesperInquest.Tests/UiActionGuardTests.cs` |
| 237 | `tests/powers_parity_fixtures.json` |
| 234 | `tests/VesperInquest.Tests/InvestigationParity.cs` |
| 234 | `tests/VesperInquest.Tests/PartyHubDriftDetector.cs` |
| 231 | `tests/VesperInquest.Tests/BestiaryTests.cs` |
| 225 | `tests/VesperInquest.Tests/ShellContentTests.cs` |
| 222 | `tests/VesperInquest.Tests/ExplorePickDecisionTests.cs` |
| 218 | `tests/VesperInquest.Tests/QaPlaytestFixTests.cs` |
| 214 | `tests/VesperInquest.Tests/TransitionGuardTests.cs` |
| 212 | `data/gear.json` |
| 209 | `godot/ShellUiHarness.cs` |
| 202 | `src/VesperInquest.Playtester/FuzzRunner.cs` |
| 199 | `src/VesperInquest.Core/Conditions.cs` |
| 198 | `tests/VesperInquest.Tests/LegacySaveDirectoryMigrationTests.cs` |
| 197 | `data/careers.json` |
| 190 | `design/13-character-creation-spec.md` |
| 190 | `godot/run_real_input_playtest.sh` |
| 189 | `data/weapons.json` |
| 189 | `design/14-downtime-and-safehouse-spec.md` |
| 188 | `design/15-campaign-arc-spec.md` |
| 188 | `design/16-tactical-grid-and-cover-spec.md` |
| 187 | `design/12-narrative-case-engine-spec.md` |
| 187 | `src/VesperInquest.Core/Sparks.cs` |
| 181 | `src/VesperInquest.Core/Shell/ProgressionController.cs` |
| 176 | `data/corruption.json` |
| 173 | `tests/VesperInquest.Tests/ArrivalPersistenceTests.cs` |
| 172 | `godot/Scripts/Game2D/TacticalBoard2D.cs` |
| 167 | `tests/VesperInquest.Tests/DifferentialDump.cs` |
| 166 | `src/VesperInquest.Core/IsoLabelLayout.cs` |
| 163 | `design/10-party-and-save-load-spec.md` |
| 162 | `data/armour.json` |
| 162 | `tests/VesperInquest.Tests/IsoMathTests.cs` |
| 157 | `design/05-progression-spec.md` |
| 150 | `src/VesperInquest.Core/TalentRules.cs` |
| 145 | `data/combat.json` |
| 142 | `src/VesperInquest.Core/IsoMath.cs` |
| 141 | `design/06-corruption-and-fracture-spec.md` |
| 138 | `src/VesperInquest.Core/IsoExploreMove.cs` |
| 137 | `src/VesperInquest.Core/IsoBoardView.cs` |
| 135 | `design/11-bestiary-and-encounters-spec.md` |
| 132 | `tests/VesperInquest.Tests/ClickCleanupTests.cs` |
| 130 | `src/VesperInquest.Core/TacticalLoopReactions.cs` |
| 129 | `godot/run_real_input_playtest.ps1` |
| 127 | `data/skills.json` |
| 126 | `.github/workflows/ci.yml` |
| 126 | `design/04-roadmap.md` |
| 125 | `src/VesperInquest.Core/ContentValidator.cs` |
| 123 | `data/conditions.json` |
| 123 | `design/07-powers-and-perils-spec.md` |
| 123 | `src/VesperInquest.Core/SkillTests.cs` |
| 119 | `data/criticals.json` |
| 119 | `design/09-investigation-and-requisition-spec.md` |
| 118 | `data/homeworlds.json` |
| 117 | `src/VesperInquest.Core/ShellContent.cs` |
| 114 | `godot/Scripts/Game2D/IsoCamera2D.cs` |
| 111 | `godot/Scripts/Game2D/Game2DWidgets.cs` |
| 110 | `design/19-game2d-real-input-playtest.md` |
| 110 | `src/VesperInquest.Core/ExplorePickDecider.cs` |
| 103 | `design/08-sparks-conditions-and-gear-spec.md` |
| 96 | `tests/VesperInquest.Tests/EnvVarRenameTests.cs` |
| 92 | `tests/VesperInquest.Tests/AmmoDisplayLayoutTests.cs` |
| 89 | `src/VesperInquest.Core/Dice.cs` |
| 88 | `src/VesperInquest.Core/LegacySaveDirectoryMigration.cs` |
| 87 | `tests/VesperInquest.Tests/NpcTokenColorTests.cs` |
| 82 | `tests/VesperInquest.Tests/GoldenTranscriptTests.cs` |
| 79 | `data/characteristics.json` |
| 78 | `godot/Scripts/Game2D/UnitToken2D.cs` |
| 77 | `README.md` |
| 76 | `data/shell_content.json` |
| 76 | `src/VesperInquest.Core/AmmoDisplayLayout.cs` |
| 76 | `src/VesperInquest.Playtester/ActionGuard.cs` |
| 75 | `godot/Scripts/Game2D/ExplorationToken2D.cs` |
| 74 | `src/VesperInquest.Core/Shell/ShellTransitions.cs` |
| 71 | `VesperInquest.sln` |
| 68 | `design/18-godot-ui-shell-spec.md` |
| 65 | `design/01-design-doc.md` |
| 62 | `godot/Scripts/Game2D/ButtonStyles.cs` |
| 62 | `godot/update_real_input_report.cs` |
| 59 | `design/03-ip-and-naming.md` |
| 55 | `CLAUDE.md` |
| 54 | `data/sparks.json` |
| 34 | `godot/Launch Godot Editor.bat` |
| 34 | `godot/Launch Vesper Inquest.bat` |
| 32 | `godot/Scripts/Game2D/IsoProp2D.cs` |
| 31 | `THIRD_PARTY_NOTICES.md` |
| 31 | `godot/Run Playthrough Test.bat` |
| 29 | `LICENSE` |
| 29 | `src/VesperInquest.Core/Lcg.cs` |
| 28 | `godot/project.godot` |
| 24 | `.gitignore` |
| 24 | `Run All Checks.bat` |
| 23 | `godot/VesperInquest.csproj` |
| 22 | `godot/nuget.config` |
| 22 | `tests/VesperInquest.Tests/TestPaths.cs` |
| 19 | `tests/VesperInquest.Tests/VesperInquest.Tests.csproj` |
| 15 | `SBOM.md` |
| 15 | `Start Local Coder.bat` |
| 14 | `.github/dependabot.yml` |
| 14 | `src/VesperInquest.Core/BattleTargetClick.cs` |
| 13 | `src/VesperInquest.Playtester/VesperInquest.Playtester.csproj` |
| 12 | `design/IP-PROVENANCE.md` |
| 12 | `godot/EmberreachPlaythroughSuite.tscn` |
| 12 | `godot/Game2DPlaythroughSuite.tscn` |
| 12 | `godot/Shell.tscn` |
| 10 | `src/VesperInquest.Core/VesperInquest.Core.csproj` |
| 9 | `src/VesperInquest.Core/Shell/ShellRuleException.cs` |
| 7 | `global.json` |
| 7 | `godot/Run Real Input Playtest.bat` |
| 6 | `godot/Game2D.tscn` |
| 6 | `godot/Game2DRealInputSuite.tscn` |
| 3 | `.gitattributes` |
| 1 | `tests/prior_v1_gameshell_save.json` |

Test C# files not already described in §7 are regression pins; see §7 for coverage.

---

## 2. Duplicated rules and state

**Authoritative copies** are named. When two copies disagree, the live play path wins for a zero-regression refactor.

### 2.1 Rules tables and constants

| Concern | Copies | Authoritative live copy |
|---|---|---|
| Hit-location d10 chart | `data/combat.json` `hit_locations` (lines 63–94); `TacticalLoop.DefaultHitLocations` (`TacticalLoop.cs:23–27`); ordered ids `TacticalLoop.HitLocations` (`TacticalLoop.cs:20`); `Equipment.HitLocations` (`Equipment.cs:37`); `data/criticals.json` `locations` | `combat.json` when the combat catalog loads; hardcoded defaults if `IOException` (`TacticalLoopCombat.cs:13–27`) |
| Firing modes | `combat.json` `firing_modes`; `TacticalLoop.DefaultFiringModes` (`TacticalLoop.cs:28–33`) | JSON via `FiringModeConfig` (`TacticalLoopCombat.cs:47–61`) |
| Burst location progression | `combat.json` `burst_location_progression`; `DefaultBurstProgression` (`TacticalLoop.cs:34–42`) | JSON, else defaults (`TacticalLoopCombat.cs:70–87`) |
| Aim +10 / +20 | `turn_order.json` `actions.aim_half/aim_full.aim_bonus`; unread `combat.json` `tactical_actions.half_aim/full_aim` | **`turn_order.json`**. `combat.tactical_actions` is not read by any C# file |
| All-out attack, suppressive fire, rally | `combat.json` `tactical_actions` (lines 38–57); design `02-mechanics-spec.md` §10a | **Not implemented.** Data only |
| Lantern’s Wrath | `combat.json` `lanterns_wrath` enabled, `max_extra_dice` 5 (`combat.json:59–62`); design §10a | **Not implemented.** Damage dice never explode (`TacticalLoopAttack.cs:239–240`) |
| LCG constants | `Lcg.cs:6–9`; `turn_order.json` `lcg`; chargen/downtime/bestiary `lcg` blocks | Execution always uses `Lcg.*`. Catalogs **validate** equality (`TacticalLoop.cs:239–244`) then ignore the JSON values except `modulus_mask` |
| Characteristic bonus `(value-1)/10` | `Dice.CharacteristicBonus` (`Dice.cs:52–56`); `TacticalLoop.CharacteristicBonus` (`TacticalLoop.cs:107–110`); `Party.Bonus` delegates to Dice | Same formula, two implementations |
| Damage expression regex | `Dice.RollDamage`; `TacticalLoop.ParseDamage`; `Powers.RollExpression`; `Conditions` | Four parsers |
| Critical pool max 10 | `combat.json` `critical_damage.max`; fallbacks in loop/party | JSON when catalog bound |
| `severe_threshold` 5 | `combat.json:11`; `Party.LightlyWounded` hardcodes `< 5` (`Party.cs:69`) | Hardcoded 5; JSON field unread by combat |
| Starting wounds | `combat.json` `starting_wounds`; CharGen uses `chargen.json` homeworld `wounds_base` + die | **Chargen path.** `combat.starting_wounds` is validated (`GameData.cs:119–121`) but not used to build characters |
| Characteristic advance bonus | Play path `BuyCharacteristicAdvance` reads `progression.json` `bonus_per_advance` **5** (`Progression.cs:260–261`, `data/progression.json:47`); legacy `AdvanceCharacteristic` hardcodes **+10** (`Progression.cs:197`) | **Play path: +5.** Tests still pin +10 (`tests/.../Program.cs:149–155`) |
| Skill untrained/trained | `skills.json`; `SkillTests` fallbacks −20 / 10 (`SkillTests.cs:12–16`) | JSON with code fallbacks |
| Sparks default max 2 | `sparks.json` `starting_sparks_max`; `Sparks.ReadSparks` default 2 (`Sparks.cs:44`) | JSON when `GameData` passed |
| Conditions | `data/conditions.json` (member/skill path) vs `data/turn_order.json` `conditions` (tactical can_act / tick / attack_modifier) | Two schemas, overlapping ids |
| Assist | Design says one assistant. Live: `AssistCap = 2`, `+10` each, max `+20` (`Party.cs:354–356`, `GameShell.CountAssistants` `GameShell.cs:1160–1164`) | **Code: up to two assistants** |
| d100 generation | `Dice.RollD100` = tens 0–9 + units 1–10 (`Dice.cs:48–49`); `TurnOrderRng.D100` same (`TacticalLoopTypes.cs:41`); `GameShell.RollD100` = one `Next(1,101)` (`GameShell.cs:1203`) | Path-dependent. Investigation/case tests use the one-draw shell roll |
| Fatigue test modifier | `conditions.json`; fallback −10 (`TacticalLoopTurns.cs:193–198`) | JSON with fallback |

Python prototype tables are **not** in the live tree. Parity fixtures still say “Python/C# parity”; they are frozen expected values, not a second engine.

Godot does **not** reimplement combat math. It does reimplement screen chrome twice (`Game2DScreens` vs `Shell.cs`) and keeps a dead `RenderCase` (`Game2DScreens.cs:282`) that `Game2D.Render` never calls (`Game2D.cs:407–422`).

### 2.2 Duplicated runtime state

| State | Locations | Notes |
|---|---|---|
| Party roster | `GameShell.Party` and `CampaignHubState.Party` | Intended same instance after `AttachParty` |
| Seals | `Party.Seals`, `CampaignRunState.Seals`, `CaseRunState.Seals` | `SyncPartySeals` (`GameShell.cs:1243–1251`) |
| Heat / Discretion | Hub + case state | Case view copies hub Heat (`GameShell.cs:269`) |
| Wounds / conditions | `MemberSnapshot` ↔ `LoopCombatant` | `WriteBattleWounds` / sync from battle (`BattleController.cs:106–119`) |
| Sparks | snapshot currents + shell pending/declined sets | Decline set is shell-only (`GameShell.cs:950–951`) |
| Screen | `_screen` vs saved `shell_screen` vs campaign phase | Load remaps (`SaveLoadController.cs:455–481`) |
| Clip ammo | encounter combatant vs `BattleController.ClipAmmo` | Persisted separately (`SaveLoadController.cs:72`) |
| RNG | shell LCG, encounter `rng_state`, chargen LCG, downtime LCG | Independent streams (§3) |

### 2.3 Data loaders (not one catalog)

`GameData.LoadFromDirectory` loads: characteristics, skills, homeworlds, careers, weapons, combat, talents, progression, corruption, fracture, powers, perils, sparks, conditions, armour, gear, investigation, criticals, shell_content, iso_rooms (`GameData.cs:30`).

Loaded separately by `GameShell` ctor (`GameShell.cs:116–122`): `chargen.json`, `downtime.json`, `bestiary.json`, `campaigns/emberreach_arc.json`, `cases/*.json`, `turn_order.json`, `tactical_maps.json`.

`TacticalLoop` and `TacticalGrid` also self-load via process-wide static caches (`TacticalLoop.cs:44–47`, `TacticalGrid.cs:230`).

Top-level keys of every `data/*.json` file are listed in §5.13.

---

## 3. Tangling, headless execution, RNG, nondeterminism

### 3.1 Core is BCL-only

`VesperInquest.Core.csproj` has no Godot reference. Grep finds no `using Godot` under `src/`. Comments mention Godot only as the consumer (`IsoMath.cs:4`, `ExplorePickDecider.cs:43–46`). Godot references Core as a separate assembly (`godot/VesperInquest.csproj`).

Presentation helpers that are already in Core (floats, not Godot types): `IsoMath`, `IsoBoardView`, `IsoExploreMove`, `ExplorePickDecider`, `BattleTargetClick`, `AmmoDisplayLayout`, `IsoLabelLayout`, `IsoRoomCatalog`.

### 3.2 Where UI still owns rule-adjacent logic

These are Godot-side, not Core leakage, but they affect behaviour:

- `Game2DCombat.UnitStatus` hardcodes condition labels (`Game2DCombat.cs:14–29`).
- `CombatHud2D.HotbarActions` filters/reorders actions and renames Defensive Stance to **Overwatch** (`CombatHud2D.cs:423–452`).
- `Game2DExploration.ActionsForPick` string-matches NPC names / Bren choice ids (`Game2DExploration.cs:594–659`). Core also special-cases Bren ids (`IsoRoomLayout.cs:551–554`).
- Explore walk speed `delta * 6f` lives in Game2D (`Game2DExploration.cs:545`). Pathfinding is Core.
- Game2D battle tile clicks interpret foe / reachable / disengage (`Game2DCombat.cs:124–154`). Shell sends every tile to `ClickTile` (`Shell.cs:515–523`).
- Shell battle actions omit `use_power` (`Shell.cs:720–735`). Game2D exposes Focus Power (`Game2DCombat.cs:93–107`).

The full ruleset and combat loop **already run headless** through `GameShell` and `TacticalLoop` (C# tests, Playtester, golden transcript). Godot is not required for rules.

### 3.3 RNG streams

| Stream | Type | Seed / advance | Consumers |
|---|---|---|---|
| Shell | `ShellLcg` over `Lcg` (`GameShell.cs:1649–1661`) | ctor seed; persisted `shell.rng_state` | Case tests (`RollD100` one draw), follow-lead, requisition, **in-battle Focus Power** via `MakeShellRng()` |
| Legacy shell | `CountingRandom` = `System.Random` (`GameShell.cs:1664–1679`) | `rng_calls` skip | Old saves only |
| Encounter | `TurnOrderRng` (`TacticalLoopTypes.cs:23–49`) | `MixSeed(seed, mapId)` = `(seed XOR FNV1a(mapId))` (`TacticalLoop.cs:337–340`); battle uses `Seed + chapter + battleSerial` (`BattleController.cs:1148`) | Initiative, attacks, reactions, hazards, conditions, AI |
| Initiative side stream | `TurnOrderRng(MixSeed(seed, mapId:id:read_the_room))` | Does not advance encounter state (`TacticalLoop.cs:466–473`) | `read_the_room` / reroll initiative |
| Chargen | FNV + LCG from `chargen.json` | `Seed + offset` / draft roll seed | Acolyte generation |
| Downtime | `LcgRng` (`Downtime.cs:17–30`) | hub/cycle seed | Rumors, meters |
| Bestiary budget | local LCG | faction/budget/seed | Roster build; shell battles use fixed adversary ids |
| `RandomRng` | `System.Random` (`Dice.cs:11–15`) | optional seed; **unseeded ctor uses time** | Powers/Sparks/Fracture/Corruption when callers inject it. Shell injects `ShellRng` instead |
| Fuzz action picker | `new Random(seed)` (`FuzzRunner.cs:49`, `Game2DRealInputSuite.cs:778`) | seed | Chooses which action to try; game RNG remains seeded |

`Dice.RollD100` consumes **two** inclusive draws. `GameShell.RollD100` consumes **one**. Same seed therefore does **not** produce the same percentile on both paths.

### 3.4 Hidden nondeterminism and stream bugs (current behaviour)

1. **`ApplyWounds` forks the encounter RNG.** `ExecuteAction` builds `rng` from `state.RngState` (`TacticalLoopActions.cs:202`) and writes `rng.State` back at the end (`:312`). Mid-attack, `ApplyWounds` builds a **new** `TurnOrderRng(state.RngState)` for `critical_survive` (`TacticalLoopCombat.cs:225–227`) **before** the action writes back. The survive roll therefore uses the **pre-action** state, not the state after attack/reaction/damage dice. Then `ExecuteAction` overwrites `state.RngState` with the action rng, discarding the survive-roll advance. The same fork happens if `BeginTurn` ticks call `ApplyWounds` before `BeginTurn` writes state (`TacticalLoopTurns.cs:113–121`). Live path still “works”; the stream is not the one the comments describe (`TacticalLoopAttack.cs:217–219`).

2. **`ResolveAttack` does not write `state.RngState`.** Callers that forget to copy `rng.State` back replay the same dice. Tests sometimes advance state by constructing a throwaway `TurnOrderRng` and reading `.State` after **one** step (`WiredSystemsTests.cs:531–532`), which is not the number of draws an attack consumes.

3. **Process-wide static catalogs.** `TacticalLoop._cached`, `_combatCatalog`, `_boundDataDir` (`TacticalLoop.cs:44–47`, `137–162`) and `TacticalGrid._cached` (`TacticalGrid.cs:230`). Two shells with different data dirs in one process can see stale catalogs unless `BindDataDirectory` is called (`GameShell.cs:112`).

4. **`DateTime.UtcNow` in save envelopes** (`SaveLoadController.cs:91`) — timestamp only; not used for rules. Golden transcript does not include save files.

5. **Unseeded `RandomRng`** if a caller omits a seed (`Dice.cs:14`). Shell play does not use that ctor.

6. **Godot `_Process` AI step** (`Game2D.cs:218–224`) plus `RenderBattle` guard loop of 32 (`Game2DCombat.cs:223–228`). Order is deterministic given encounter state, but UI timing can change when the player sees a frame.

Headless seeded play of GameShell + TacticalLoop is deterministic **if** the same code paths run. Changing d100 mapping, merging RNG streams, or fixing the `ApplyWounds` fork **will** change golden/parity outcomes.

---

## 4. Broken or fragile flows

Evidence is from code, tests, and the runs in §0.2. Suites passed; these are still current risks or confirmed inconsistencies.

### 4.1 Gameplay / campaign

| Flow | Evidence | Risk |
|---|---|---|
| Pending encounter clears case choices | `CaseEngine.GetAvailableChoices` returns `[]` (`CaseEngine.cs:526–529`) | Softlock unless UI offers Enter confrontation / Safe House. Playtester adds those (`PlayerScreen.cs:282–285`) |
| Wipe recovery only on Hub | `LeaveBattle` recovers immediately only if return screen is Hub (`BattleController.cs:1041–1042`). Typical case return leaves `PendingWipeRecovery`. `StartBattle` refuses empty standing roster (`:1112–1118`) | Player must open Safe House. Game2D label: “Retinue down: recover at the Safe House” (`Game2DCombat.cs:55–56`) |
| Dead stay Dead | `RecoverWipedRetinue` skips `Snapshot.Dead` (`GameShell.cs:929–947`) | Matches design after #25 |
| Bren duty gate | Travel blocked until decided (`GameShell.cs:1414–1418`) | Softlock if UI hides the choice |
| Pending Lantern-Spark reroll | Failed test holds the choice; other choices decline it | Drawer dismiss must still expose reroll (Game2D HUD button) |
| Characteristic advance +5 vs +10 | Play uses `BuyCharacteristicAdvance` (+5). `AdvanceCharacteristic` still +10 | Dual APIs; tests pin the unused +10 path |

### 4.2 Combat and turn order

| Flow | Evidence | Risk |
|---|---|---|
| Pending reaction | Actions fail with “resolve the waiting reaction first” (`BattleController.cs:1089`) | Softlock if UI omits Dodge/Parry/Take the Hit |
| `last_wick_standing` vs `SyncPositions` | `RefreshLife` allows Alive at 0 wounds with the condition (`TacticalLoopCombat.cs:193`). `ExecuteAction` then `SyncPositions` forces `Alive && Wounds > 0` (`TacticalLoop.cs:370`). `AdvanceIfCurrentDown` / `NextLivingIndex` also require `Wounds > 0` (`TacticalLoopTurns.cs:212`, `:225`) | Last Wick may not keep a turn after the next action sync. Test only checks Alive immediately after `ResolveAttack` (`WiredSystemsTests.cs:537–538`) |
| AI step guards | Game2D loops ≤32 (`Game2DCombat.cs:223–228`); `_Process` also steps AI (`Game2D.cs:218–224`) | If AI cannot finish in 32 steps, battle UI stalls until next process tick |
| Battle intro modal | Tile clicks no-op while transition visible (`Game2DCombat.cs:126`) | Missing confirm = no combat input |
| Power damage in battle | `BattleController.UsePower` subtracts `result.Damage` from foe wounds directly (`BattleController.cs:519–526`) — no Toughness, armour, hit location, or crit pool | Different from weapon hits |
| Tactical `use_power` | WP d100, `1d10` to body, no Focus/Ripples/Backlash (`TacticalLoopActions.cs:270–289`) | Third power path; Shell UI does not expose it |

### 4.3 Action economy

Live costs come from `turn_order.json`: 2 Half Actions, 1 Reaction per turn (`turn_order.json:23–27`). Volley (`semi_burst`) Half, Sweep (`full_burst`) Full, Clear Jam Half. Reload cost follows weapon `reload_actions` (`TacticalLoopTurns.cs:164`). Empty clip / jam reject before dice (`TacticalLoopAttack.cs:32–40`). Rejected actions must change nothing (`ValidateActionPreconditions` then `SpendActions`, `TacticalLoopActions.cs:198–199`).

Fragile: Game2D hotbar hides unavailable burst/jam buttons (`CombatHud2D.cs:445–447`); Shell lists actions differently. Stance labelled Overwatch only in Game2D.

### 4.4 Grid, isometric projection, tile picking, camera

Projection (`IsoMath.cs:14–18`): centre `((x-y)*halfW, (x+y)*halfH)`, default tile 64×32. Inverse + 3×3 diamond pick (`IsoMath.cs:55–84`). Depth `x+y` (`:87`).

Combat pick: `TacticalBoard2D.TryPick` → `IsoMath.TryScreenToTile` (`TacticalBoard2D.cs:57–58`). Explore pick: `IsoRoomCatalog.PickExplore` (`IsoRoomLayout.cs:211+`) — diamond interactable/actor first, then upright silhouettes, then floor.

Camera (`IsoCamera2D.cs`): zoom `[0.55, 1.85]`, wheel ×1.08, WASD/arrows, MMB/RMB drag, lerp focus. Exploration uses `instant: true` so label pixel checks stay stable (`Game2DExploration.cs:56–61`).

Fragile: hover uses `PointerWorld` with canvas inverse (`Game2D.cs:464–468`). Stretch mode `canvas_items` / aspect `keep` (`project.godot`). Suites cover 1280 and some 1920 paths; no aspect-ratio matrix.

### 4.5 Line of sight and cover

LoS: Bresenham; endpoints ignored; intermediate `blocks_los` breaks the ray (`TacticalGrid.cs:643–654`). Units do not block LoS.

Cover: defender tile + three front-arc neighbours toward attacker; best `cover_rank`, then worse MRK modifier, then terrain id (`TacticalGrid.cs:666–698`). Occupying low cover counts. High cover is impassable and applies only when peeked from an adjacent front-arc tile.

Ranged shot fails on no LoS, same tile, dead unit, or distance outside bands (`TacticalGrid.cs:701–722`).

### 4.6 UI focus, click-through, modals, tooltips, HUD clipping

Layer stack: background −1; combat HUD default 0; narrative overlay 10 (12 for sparks, `Game2DScreens.cs:411–418`); exploration HUD 11 (`ExplorationHud2D.cs:65`).

Designed click-through: explore HUD root `MouseFilter.Ignore` (`ExplorationHud2D.cs:66–68`); notice Ignore except Dismiss; outcome drawer Ignore (`:224–231`); overlay Ignore while exploring (`Game2D.cs:444–450`). Boards use `_UnhandledInput` so Stop controls eat clicks first.

`MapClickBlocked` / `FirstBlockingFullRect` fail suites if a full-rect Stop control covers the view (`Game2D.cs:248–280`).

HUD clipping mitigations: combat log in `ScrollContainer` (`CombatHud2D.cs:76–90`); ammo `MaxLinesVisible = 2` (`:100–101`); explore top-bar labels `AutowrapMode.Off` (`ExplorationHud2D.cs:83–86`) — long titles can clip horizontally. Real-input harness asserts unclipped outcome actions and layout (`Game2DRealInputHarness.cs`).

Fragile historical bugs still encoded as tests: outcome drawer click-through; stale Return under wipe retry; reroll after Close; label plates buried if drawn in parent `_Draw`.

### 4.7 Save / load

v2 envelope: `schema_version`, checksum, payload party / investigation / campaign / shell (`SaveLoad.cs`). Shell blob includes encounter JSON, wipe flags, arrival, sparks declined, `rng_state` or legacy `rng_calls` (`SaveLoadController.cs:61–87`).

Fragile:

- Legacy `encounter_log` mining when campaign/shell empty.
- Encounter deserialized twice on load (`SaveLoadController.cs:175–193` and `:440–447`).
- Screen remap heuristics (`:455–481`) can diverge from `ShellTransitions.ScreenForCampaign`.
- Failed load rollback (`FailLoad`) restores many fields by keeping the previous object graph.
- Catalog validation may unequip gear with notices rather than fail the load.
- `tests/prior_v1_gameshell_save.json` is a one-line legacy fixture with pre-rename keys.

Arrival banner persistence is pinned by `ArrivalPersistenceTests` and Game2D suite.

### 4.8 Softlock risks (summary)

1. Pending reaction with no reaction UI.
2. Wipe on Case screen until Hub recovery.
3. Pending encounter with empty choice list.
4. Battle intro not confirmed.
5. Sparks survival prompt (must be modal; Game2D raises overlay to layer 12).
6. Explore walk not completing (harness timeout 180 frames / 10s).
7. Dialogue open blocking map picks (`Game2DExploration.cs:396–397`).
8. Real-input fuzz: 18 unchanged progress keys → recover → else `"softlock: state did not change"` (`Game2DRealInputSuite.cs:889–901`). CI fuzz did not hit this.

---

## 5. Rules as actually implemented

Design docs are **not** authoritative when they disagree. Formulas below are what the code does at `61f7c47`.

### 5.1 d100 roll-under

`Dice.ResolveTest` (`Dice.cs:59–72`):

- Roll must be 1..100.
- Success iff `roll == 1` **or** (`roll != 100` **and** `roll <= target`).
- 01 always succeeds; 100 always fails; even if target ≤ 0 or ≥ 100.
- Dramatic success: success and `target - roll >= 10`.
- Dramatic failure: failure and `roll - target >= 10`.

Percentile construction on Dice / TurnOrder / Powers / Downtime / Fracture / Corruption: `RandInt(0,9)*10 + RandInt(1,10)` → 1..100 (`Dice.cs:48–49`, `TacticalLoopTypes.cs:41`).

LCG step: `state = 1664525 * state + 1013904223` (mod 2^32 via uint overflow) (`Lcg.cs:11`). Inclusive map: `min + ((state * span) >> 32)` (`Lcg.cs:24–28`). `TurnOrderRng.RandInt` advances **then** maps (`TacticalLoopTypes.cs:34–38`).

**Shell investigation rolls** use `ShellLcg.Next(1, 101)` — one draw, not tens+units (`GameShell.cs:1203`, `:1656–1661`). `ForcedRoll` can override (`GameShell.cs:47`, `:675`).

Skill target (`SkillTests.Target`, `SkillTests.cs:88–108`):

`characteristic + skill contribution + gear + talent skill + Presence bonus + prepared + Heat + modifier + condition test mods`.

Untrained penalty default −20; trained default +10 if stored skill is 0 (`SkillTests.cs:12–25`).

Assisted tests: up to 2 assistants, +10 each, cap +20 (`Party.cs:354–356`, `486–491`).

### 5.2 Degrees of success and failure

`DegreesOfSuccess = Success ? max(0, (Target-Roll)/10) : 0`  
`DegreesOfFailure = !Success ? max(0, (Roll-Target)/10) : 0`  
(`Dice.cs:33–36`). Integer division. Margin 0–9 on a success → DoS 0.

Volley/Sweep extra hits use **raw margin** `max(0, target-roll)`, not DoS (`TacticalLoopAttack.cs:95–98`).

### 5.3 Hit locations (d10 + aim)

After a hit that is not evaded, a **separate** encounter d10 is rolled (`TacticalLoopAttack.cs:217–220`). Chart (`data/combat.json:63–94`):

| d10 | Location |
|---|---|
| 1 | head |
| 2 | right_arm |
| 3 | left_arm |
| 4–6 | body |
| 7–8 | right_leg |
| 9–10 | left_leg |

Aim: if `AimBonus > 0`, shift one step along `head, right_arm, left_arm, body, right_leg, left_leg` toward the chosen location; default chosen = `head` (`TacticalLoopAttack.cs:221–231`, `TacticalLoopCombat.cs:35–42`). Misses, jams, and successful reactions report no location.

### 5.4 Armour and Toughness soak

Per hit (`TacticalLoopAttack.cs:236–243`):

```
damage_roll = WeaponBonus + sum(WeaponDamageCount dice of WeaponDamageSides)
              [+ talent ranged_damage_bonus if primary and aim used]
locationAP  = ArmourByLocation[location] else scalar Armour
coverAp     = shot cover AP if turn_order.combat.cover_adds_armour (true) and ranged
soak        = TB(Tgh) + max(0, locationAP + coverAp - WeaponPen)
damage      = max(minimum_damage, damage_roll - soak)   # minimum_damage = 0
```

`TB = (value-1)/10`. Cover AP applies to ranged hits only. Equipment sums equipped armour per location (`Equipment.cs`).

**Order:** roll damage → soak → clamp to minimum → apply wounds.

Out-of-combat `MemberSnapshot.TakeDamage` applies already-soaked damage into wounds then the crit pool (`Party.cs:75–85`) with **no** talent / Last Wick / injury table.

Hollow Backlash damage uses `TakeDamage` with **no** armour (`Powers.cs:399–404`). JSON `ignore_armour: true` on backlash rows (`data/perils.json`) is never read.

Battle Focus Power damage subtracts wounds only (`BattleController.cs:519–526`).

Tactical `use_power` applies `1d10` via `ApplyWounds` with **no** soak (`TacticalLoopActions.cs:277–281`).

### 5.5 Wounds, critical damage pool, Wound Severity

`ApplyWounds` (`TacticalLoopCombat.cs:203–234`):

1. Damage fills remaining wounds first.
2. Excess fills `CriticalDamage` up to `MaxCriticalDamage` (default `combat.critical_damage.max` = 10).
3. If pool ≥ max and talent `critical_survive` and not yet used: one Toughness d100; success clamps pool to max−1 (`:221–230`). Uses the forked RNG in §3.4.
4. Wounds ≤ 0 → `downed`. Talent `survive_on_zero_wounds` / `last_wick` can add `last_wick_standing` once (`:211–217`).
5. Dead iff `CriticalDamage >= MaxCriticalDamage` (`RefreshLife`, `:185`).

When a hit **adds** critical damage, Wound Severity uses the **cumulative** pool, clamped 1..10 (`TacticalLoop.cs:176–214`, `data/criticals.json`):

| Band | Pool | Instant death |
|---|---|---|
| Staggered | 1–3 | no |
| Maimed | 4–6 | no |
| Critical | 7–9 | no |
| Slain | 10+ | yes |

Location selects the effect; damage type adds at most one rider: rending→bleeding, energy→burning, explosive→concussed, impact→none (`criticals.json:113–118`). Slain sets wounds 0 and fills the pool (`TacticalLoopCombat.cs:313–318`).

A later hit on a downed combatant adds full post-soak damage to the crit pool (wounds already 0).

### 5.6 Volley and Sweep

Internal ids: Volley = `semi_burst` / fire mode `semi`; Sweep = `full_burst` / `full` (`TacticalLoopActions.cs:232–237`).

| Mode | MRK mod | Extra hits | Jam if natural roll ≥ | Cost |
|---|---:|---|---:|---|
| single | 0 | none | 96 | Half |
| semi (Volley) | +5 | 1 + floor(margin/20) | 94 | Half |
| full (Sweep) | 0 | 1 + floor(margin/15) | 94 | Full |

Hits capped at `min(RoF, ammo spent)` (`TacticalLoopAttack.cs:98`). Reliable sets jam threshold 100; Unreliable −5 (`TacticalLoopCombat.cs:90–111`). Jam is checked on the **natural** roll before hit/miss (`TacticalLoopAttack.cs:87–92`): jam ⇒ no hits, ammo still spent. Melee ignores jam. Burst requires not engaged in melee (`:36`).

Defender reacts **once** against the whole burst (`FinishAttack` → `MaybeReact`). Success cancels every hit.

Volley: all hits on primary; locations from `BurstHitLocations`; stop if primary wounds ≤ 0 or Dead (`:298–305`).

Sweep: hit 1 on primary (aimed + progression). Extra hits round-robin living hostiles at Chebyshev **exactly 1** from primary, ordered by unit id, then primary while alive (`:266–293`, `SweepCandidates` `:172–188`). Secondary hits roll their own d10. No adjacent hostiles ⇒ extras stay on primary.

Clip 0 means unlimited (`SpendAmmo` returns wanted rounds, `TacticalLoopTurns.cs:168`).

### 5.7 Cover, LoS, range, melee

Chebyshev distance. Range bands from `tactical_maps.json`: Point-Blank 1–2 +30; Short 3–6 +10; Standard 7–12 +0; Long 13–24 −10; Extreme 25–99 −30. Distance 0 illegal. Distance > weapon range illegal (`TacticalLoopAttack.cs:59`).

Ranged target = Marksmanship + range MRK + cover MRK + Aim + fire-mode mod + talents + condition mods + defender stance (`:62–76`).

Melee requires living fighters at distance 1. Gang bonus +10 at 2 allies engaging, +20 at 3+ (`TacticalGrid.cs:725–750`). Charge adds melee bonus from action JSON.

Dodge: Agility −20. Parry: Melee, melee only (`TacticalLoopReactions.cs:8–38`). AI auto-reacts if `ai_auto_react` (`turn_order.json:165`). Player faction with `InteractivePlayerReactions` pauses in `pending_reaction` (`TacticalLoopAttack.cs:103–164`).

Opportunity attacks: leaving adjacency without Disengage; reactors in unit-id order (`TacticalLoopReactions.cs:110–128`).

### 5.8 Lantern’s Wrath (game’s exploding-damage rule)

Specified in design and **enabled in** `data/combat.json:59–62`. **No C# reader.** Current behaviour: damage dice do not explode. A zero-regression refactor must keep dice non-exploding unless a deliberate gameplay change is approved.

### 5.9 Hollow Ripples and Hollow Backlash

`Powers.FocusPower` (`Powers.cs:184–300`):

1. Channeler with `ChannelRating > 0` and known power.
2. Effective rating by mode (`perils.json` `casting_modes`): Restrained `ceil(available/2)` min 1, never ripples; Steady/unrestrained full rating, ripples on doubles `{11,22,…,99,100}`; Overdriven rating + 1..3, ripples always, +10 per overdrive, escalate if ripple total ≥ 75.
3. Focus target = `WP + 5*rating + power.focus_modifier + modifier`.
4. `Dice.RollTest`. On success: damage/heal/opposed/sustain as the power defines.
5. If ripples trigger: d100 + bonus on `hollow_ripples`. Non-escalating ripple effects are **returned, not applied** to state.
6. Escalate → d100 on `hollow_backlash` → `ApplyPerilEffects`: damage via `TakeDamage` (no armour), stun, fatigue, Hollow-Taint, Fracture, fear (`Powers.cs:392–439`).

Out of battle, `GameShell.FocusPower` uses shell RNG (`GameShellSystems.cs:57–64`). In battle, `BattleController.UsePower` also calls `Powers.FocusPower` with **shell** RNG, always mode `"unrestrained"` (`BattleController.cs:508`), then copies snapshot wounds onto the combatant.

### 5.10 Lantern-Sparks

`data/sparks.json`: start max 2; spend cost 1. Uses: reroll (token only), +1 DoS, heal d5, shrug stun/fatigue, auto-win initiative token. Burn: `sparks_max -= 1`, wounds = 1, clear fatal crit to max−1, clear bleeding/stunned (`Sparks.cs:148–178`). Refresh: current = max.

Live shell spends:

- Case reroll decrements leader `SparksCurrent` directly (`GameShell.SpendLeadSpark`, `:1152–1157`) — does **not** call `Sparks.SpendSparks`.
- Death survival calls `Sparks.BurnSparksToSurvive` (`GameShellSystems.cs:168–188`).
- Heal / shrug / initiative / bonus DoS spends are **not** wired in the shell.
- `Progression.SpendSparks` is a bare decrement (`Progression.cs:453–458`).

Wipe recovery never burns a Spark (`GameShell.cs:919–928`). Dead with `SparksMax > 0` get `OfferSparksSurvival` (`:953–963`).

### 5.11 Wipe recovery

1. On leave battle, if status `defeat` or `retreated` and **no** fighter has wounds > 0 and not Dead → record wipe ids, `PendingWipeRecovery = true` (`BattleController.cs:1046–1060`).
2. If return screen is Hub, recover immediately (`:1041–1042`).
3. `OpenHub` always recovers then offers Sparks (`GameShell.cs:908–916`).
4. Recovery: skip Dead; `Wounds = max(Wounds, 1)`; crit capped at max−1; clear round DoT conditions (`:929–947`).
5. Persisted: `wipe_fighter_ids`, `pending_wipe_recovery`.

### 5.12 Initiative and turns

Start (`TacticalLoop.cs:414–488`):

- Mix seed with map id; roll initiative in lexicographical unit id order.
- Score = d10 + Agility bonus (if catalog flag) + talent modifiers (`wick_reflex` +3, `snap_draw` +2 from `turn_order.json:17–19`) + surprise −10.
- Optional talent reroll uses the side stream; keep the higher d10.
- Sort: Initiative desc, Agility desc, player faction first, unit id asc (`:403–411`).

Turn (`TacticalLoopTurns.cs:89–137`):

- Refresh 2 Half Actions, 1 Reaction, movement points = max(1, Agility bonus).
- Hazard tick if standing on hazard (profile damage; toughness soak only if catalog says so), then condition ticks.
- Skip turn if stunned / downed / cannot act.
- `delay` moves the unit to the end of the order.
- Round wrap clears delayed / moved / extra-dodge and drops `last_wick_standing`.

Condition ticks (`turn_order.json` + `TacticalLoopTurns.cs:40–86`): burning `1d10` wounds; bleeding 1 wound; stunned/concussed decrement rounds; pinned/prone cannot move; fatigue applies test modifier; 0 wounds skip.

Victory: no living opposition. Defeat: no living player-faction combatant (`TacticalLoopCombat.cs:136–145`). Downed (0 wounds, not Dead) stay on the board.

### 5.13 Data schemas (top-level keys → consumer)

| File | Top-level keys | Primary consumer |
|---|---|---|
| `characteristics.json` | base_value, allocation_*, characteristics[], difficulty | CharGen, SkillTests, Progression |
| `skills.json` | untrained_penalty, trained_bonus, skills[] | SkillTests, cases |
| `homeworlds.json` | homeworlds[] | CharGen (also duplicated in chargen.json) |
| `careers.json` | starting_xp/sparks, advance_thresholds_xp, careers[] | CharGen, legacy Advance* |
| `chargen.json` | characteristic_ids, skill_ids, talent_ids, gear_ids, field_issue, starting_loadouts, lcg, rules, homeworlds, backgrounds, careers, omens | CharGen |
| `weapons.json` | armour_ratings, weapons[] | Equipment, battle, loadout |
| `armour.json` | locations, armour[] | Equipment |
| `gear.json` | encumbrance, gear[] | Equipment, SkillTests |
| `combat.json` | starting_wounds, critical_damage, firing_modes, weapon_qualities, tactical_actions, lanterns_wrath, hit_locations, burst_location_progression | TacticalLoop (partial) |
| `criticals.json` | damage_types, locations, wound_severity_bands, location_effects, damage_type_riders | TacticalLoop |
| `talents.json` | talents[] | TalentRules, Progression |
| `progression.json` | career_ranks, characteristic_advance, skill_training, rank_titles, career_schemes | Buy* path |
| `corruption.json` | meter, min, max, thresholds, lost_at, stages, blights, … | Corruption, Campaign |
| `fracture.json` | meter, thresholds, trauma, disorders, fear_ratings, shock, … | Fracture |
| `powers.json` | disciplines, powers[] | Powers |
| `perils.json` | sustained_penalty_per_power, focus_bonus_per_rating, doubles, casting_modes, hollow_ripples, hollow_backlash | Powers |
| `sparks.json` | starting_sparks_max, spend_cost, uses[], burn | Sparks |
| `conditions.json` | fatigue, conditions[] | Conditions (member path) |
| `investigation.json` | heat_bands, discretion, sway, requisition, … | Investigation, SkillTests Heat |
| `downtime.json` | cycle_days, lcg, hub_copy, tiers, upgrades, actions, factions, rumors, … | Downtime |
| `bestiary.json` | factions, adversaries, encounter_budget, lcg, ai_*, … | Bestiary |
| `turn_order.json` | lcg, initiative, action_economy, movement, actions, reactions, combat, conditions, hazards, ai | TacticalLoop |
| `tactical_maps.json` | coordinate_system, movement, facings, terrain, range_bands, flanking, cover_rules, maps[] | TacticalGrid |
| `iso_rooms.json` | safehouse_id, rooms[], bindings[] | IsoRoomCatalog / Game2D |
| `shell_content.json` | schema_version, maps, dialogue, skirmishes, companions | ShellContent |
| `campaigns/emberreach_arc.json` | id, briefing, chapters, ending_outcomes, epilogue_tiers | Campaign |
| `cases/*.json` | id, title, briefing, start_scene, clues{}, scenes{} | CaseEngine |

Case choice keys include `skill_check`, `effects`, `on_success` / `on_failure`, gates (`min_seals`, `requires_*`). Encounter effects carry `adversary_ids`.

### 5.14 Cross-path inconsistencies (must preserve or explicitly change)

1. Shell d100 one draw vs Dice two-draw percentile.
2. Three power systems: `FocusPower`, battle `UsePower` (FocusPower + unsunk wound subtract), tactical `use_power`.
3. Weapon soak vs backlash `TakeDamage` vs power wound subtract.
4. `RefreshLife` vs `SyncPositions` vs `NextLivingIndex` on Last Wick.
5. `ApplyWounds` RNG fork vs action RNG.
6. Characteristic +5 buy vs +10 legacy advance.
7. Assist cap 2 vs design cap 1.
8. `combat.json` Lantern’s Wrath / tactical_actions / starting_wounds unused by live combat/chargen.
9. Two condition catalogs.
10. Game2D vs Shell battle/power/fielding UI differences over the same `GameShell`.

---

## 6. Dependency graph and cycles

### 6.1 Assemblies / folders

```
data/*.json  (catalogs)
    ^
    | load
src/VesperInquest.Core          BCL only, namespace VesperInquest.Core
    ^                 ^
    |                 |
src/VesperInquest.Playtester    Godot project (global namespace)
    ^                 ^
    |                 |
tests/VesperInquest.Tests       (links Playtester FuzzSupport, PlayerScreen, ActionGuard)
                      |
              Godot suites also compile FuzzSupport
```

No project reference from Core to Godot, Playtester, or tests. Playtester and Godot and tests all reference Core. Tests and Godot compile-link Playtester support files.

### 6.2 Namespaces

| Namespace | Where |
|---|---|
| `VesperInquest.Core` | all Core `.cs` including `Shell/` |
| `VesperInquest.Playtester` | Playtester except FuzzSupport |
| `VesperInquest.TestSupport` | `FuzzSupport.cs` |
| global | Godot scripts, C# tests, Playtester `Program.cs` |

No namespace cycle: Core does not import Playtester, TestSupport, or Godot.

### 6.3 Runtime construction

```
GameShell ctor
  loads CharGen, Downtime, Bestiary, Campaign(+cases), TurnOrder, Maps, GameData, ShellContent
  new BattleController(this)
  new CharGenController(this)
  new SaveLoadController(this)
  new LoadoutController(this)
  new ProgressionController(this)

CharGenController.FinishCharGen -> Downtime.CreateHub -> Campaign.StartCampaign -> CaseEngine.StartCase
BattleController.StartBattle -> Bestiary + TacticalLoop.StartTacticalEncounter
SaveLoadController -> SaveLoad + Campaign export/import + TacticalLoop serialize
Godot Game2D / Shell -> GameShell public API
```

Static engines (`CaseEngine`, `Campaign`, `Downtime`, `Party`, `Sparks`, `TacticalLoop`, `TacticalGrid`) do not construct `GameShell`.

### 6.4 Cycles found: 5

Each nested controller is a `sealed` type inside `partial GameShell` holding `GameShell _host`:

1. `GameShell` ↔ `BattleController`
2. `GameShell` ↔ `CharGenController`
3. `GameShell` ↔ `SaveLoadController`
4. `GameShell` ↔ `LoadoutController`
5. `GameShell` ↔ `ProgressionController`

Examples: Battle writes `_host.Screen` and calls `_host.RecoverWipedRetinue` (`BattleController.cs:1022–1043`); GameShell forwards battle API to `_battle` and reads `_battle.PendingWipeRecovery` (`GameShell.cs:929–943`); SaveLoad reads host + battle internals (`SaveLoadController.cs:52–83`); Loadout syncs wounds from battle.

No construct cycle among `CaseEngine` / `Campaign` / `Downtime` (Campaign calls the others one way). `Investigation` is a parallel model; the shell mostly uses CaseEngine flags/clues.

Godot: `Game2D` owns boards, HUDs, camera, and `GameShell`. Suites drive scenes through harnesses. No cycle back into Core.

**Cycle count for the refactor: 5** (the host↔controller pairs). They form one strongly connected component around `GameShell`.

---

## 7. Existing test coverage

### 7.1 Harness

Custom console runner, not xUnit (`tests/VesperInquest.Tests/Program.cs:1–14`). `--list`, `--filter`. 609 tests. Determinism via `StubRng`, `GameShell.ForcedRoll`, fixed seeds. `TreatWarningsAsErrors` on Core.

CI (`.github/workflows/ci.yml`): Ubuntu+Windows C# suite + golden + Playtester fuzz 8×200 strict; Godot C# `-warnaserror`; headless Emberreach + Game2D playthroughs; real-input `--mode=all --fuzz-seeds=2 --fuzz-steps=36`.

### 7.2 What is covered well

- Dice, progression fixtures, corruption/fracture, powers, sparks/gear, investigation, party/save, chargen, downtime, bestiary, case engine, campaign, tactical grid, tactical loop — each has `*_parity_fixtures.json`.
- GameShell integration: chargen → cases → hub → battle → save/load (`GameShellTests`, `EmberreachPlaythroughTests`).
- Wipe / death / Spark survival (`WipeRecoveryTests`, `CombatAuditFixTests`).
- Save schema, checksum, v0/v1 migration, arrival persistence.
- Godot-free iso math, room catalog, explore pick, walk geometry, ammo layout.
- Content lint, forbidden terms, NPC dialogue menus.
- Fuzz classifier / stuck detector.

Golden file `tests/golden/emberreach_seed42_cases3.txt` (5215 lines) pins Playtester player-facing stdout for seed 42, 3 cases, byte for byte. C# `GoldenTranscriptTests` only checks file shape, not equality.

### 7.3 Weak, mocked, or fixture-only

- No mocking library. Parity fixtures are frozen I/O tables.
- Many `*FixTests` / `Audit*` files pin historical bugs, not full APIs.
- `ContentLintTests` hardcodes catalog counts and thresholds.
- `Program.cs` “advance … adds 10” (`:149–155`) pins the legacy +10 API, not the play +5 path.
- Last Wick test does not run `ExecuteAction` before asserting Alive (`WiredSystemsTests.cs:531–538`).
- `critical_survive` test calls `ResolveAttack` directly (`TacticalLoopTests.cs:1109–1132`), not `ExecuteAction`, so it does not see the RNG write-back overwrite.
- Godot rendering: no pixel goldens in CI unless `--visual`.
- C# suite never drives Godot input, camera UX, or HUD clipping.

### 7.4 Untested or lightly tested

- Real `InputEvent` pipeline (Godot suites only).
- Camera inertia / edge cases beyond clamp math.
- General HUD overlap at arbitrary resolutions.
- Pixel-perfect upright hitboxes.
- Text-shell keyboard focus.
- Lantern’s Wrath (unimplemented).
- `combat.tactical_actions` all-out / suppress / rally (unimplemented).
- Shell `Sparks.SpendSparks` uses other than reroll/burn.
- Multiplayer, performance, memory.

### 7.5 Fuzzers

Shared `FuzzSupport`: env prefix fallback, error classifier, stuck detector, invalid-action probes.

Playtester fuzz (CI): seed 42, 8 seeds, 200 steps, strict. This audit: 0 game errors, 0 stuck.

Godot real-input (CI): 2 seeds × 36 steps plus walk. This audit: passed.

Fuzz checks softlocks and illegal acceptance, not rule math.

---

## 8. Candidate subsystem seams (observations only)

These are observations, not a design.

1. **Dice / RNG façade** — one percentile mapping; explicit named streams (shell, encounter, chargen, downtime); persist each stream’s state.
2. **Catalog** — one loader for every `data/*.json`; kill process-static caches or make them instance-scoped.
3. **Member / retinue** — single `MemberSnapshot` authority; battle combatants as a projection.
4. **Skill tests** — target assembly + roll + assist + sparks reroll.
5. **Chargen** — already a catalog + wizard; extract from GameShell controller cycle.
6. **Progression** — one advance API; retire or wrap `AdvanceCharacteristic` +10.
7. **Afflictions** — Hollow-Taint, Fracture, conditions, fatigue; unify the two condition catalogs.
8. **Powers / Hollow Backlash** — one Focus path for hub and battle; decide soak rules.
9. **Lantern-Sparks** — route every spend through `Sparks`; shell currently decrements directly.
10. **Tactical grid** — already a positioning oracle; keep LoS/cover/path here.
11. **Tactical loop** — encounter state, initiative, actions, reactions, AI; split DTOs from rules.
12. **Combat resolution** — attack, soak, locations, Volley/Sweep, Wound Severity; one damage pipeline including powers.
13. **Case engine** — scene graph, pending reroll/encounter.
14. **Campaign / downtime** — chapter phase machine and Safe House.
15. **Investigation / requisition** — currently split between Investigation and CaseEngine.
16. **Save/load** — envelope + migrations; stop double encounter deserialize.
17. **Shell session** — screens, transitions, wipe recovery, sparks offers; invert `_host` cycles.
18. **Iso presentation math** — already in Core; keep Godot as draw/input only.
19. **Game2D exploration** — walk FSM, arrival, popup actions.
20. **Game2D combat adapter** — hotbar, picking, reaction modal.
21. **Text shell adapter** — keep as a second front end; battle/power gaps are current behaviour.
22. **Playtester / fuzz / golden** — keep as behavioural oracle; do not refresh golden during a refactor.

---

## 9. Top findings (for the Stage 1 report)

1. **21 production god files**; `GameShell`+controllers ≈ 5,950 lines; `TacticalLoop` partial ≈ 3,451; `Game2D` partial ≈ 2,036.
2. **Five host↔controller cycles** around nested `GameShell` types.
3. **Lantern’s Wrath is enabled in data and absent from code.** Same for `combat.tactical_actions`.
4. **Three power-resolution paths** and **two d100 mappings** (shell one-draw vs Dice two-draw).
5. **`ApplyWounds` reads stale `state.RngState`** during `critical_survive`, then the action overwrites the stream.
6. **Last Wick Alive flag is undone by `SyncPositions`** after `ExecuteAction`.
7. **Battle Focus Power damage ignores soak, location, and the crit pool.**
8. **Characteristic advances are +5 on the play path and +10 on a legacy API** still pinned by tests.
9. **Wipe recovery is Hub-gated**; pending encounters empty the case choice list — softlock unless the UI offers Safe House / Enter.
10. **Rules already run headless and seeded**, but static catalogs, RNG forks, and dual loaders block a clean deterministic core.

God-file count: **21**. Cycles found: **5**.

Repo line count (cloc 1.98, exclusions in §0.3): **82,062 code / 88,375 physical** across 223 files. Source-only code **38,633**. Test-only code **39,429**.
