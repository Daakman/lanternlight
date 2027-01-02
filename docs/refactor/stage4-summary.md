# Stage 4 — combined test suites

Mechanical merge of the 13 Stage 4 characterization suites onto `refactor/stage3-reconciled`. No game code, data, or golden transcript changed. Existing tests were not deleted or weakened.

Combined C# harness: **609 existing + 783 new = 1392 tests**.

Godot-headless Stage 4 suites that sit outside the C# harness: Hud 24, Input 33, Renderer 12.

## Merge notes

Head branches were merged in this order: Catalog, Rng, Rules, Grid, Entities, Combat, Campaign, Persistence, Session, Hud, Input, Renderer (latest commit `a78b9dc`), Harness.

Expected conflict: every suite added one registration line to `tests/VesperInquest.Tests/Program.cs`. All 13 lines were kept.

Input also added the Godot Input suite to `.github/workflows/ci.yml`. That step was kept.

Non-trivial resolution: Campaign registered `CampaignRefactorSuite.RunAll()` immediately after `CampaignTests.RunAll()`, which shifted the original 609-name `--list` prefix that Harness-INV-06 pins. The Campaign line was kept and moved into the appended Stage 4 block, in merge order after Combat and before Persistence. Campaign test bodies are unchanged.

No two suites defined the same type or test name. No rename was required.

## Per subsystem

### Catalog (#45)

- New tests: 65 C#
- Coverage: 54 / 55
- Uncovered / deferred: **Catalog-INV-53** — Catalog `.cs` files do not exist yet; current `GameData.cs` / `TurnOrderRules.cs` exceed 400 lines. Also deferred until extraction: `CatalogLoader` / `CatalogSet` halves of INV-46 and INV-47, `CatalogPaths.DefaultDataDir`, `CatalogStaticCache`.
- Preserved bugs pinned: B01, B02, B03, B07, B22, B23, B24, B33, B40

### Rng (#48)

- New tests: 56 C#
- Coverage: 32 / 32 through surviving public APIs. INV-28 is pinned by the legacy `CountingRandom.Skip` restore path (`Rng-INV-14` tests), not by a public `CountingRandom` constructor.
- Deferred to Stage 6: direct constructors for `ShellLcg`, `CountingRandom`, `ShellRng`, `INamedRng`, and the named seed-mix types.
- Preserved bugs pinned: B08, B09, B10, B34, B38, B46

### Rules (#44)

- New tests: 94 C#
- Coverage: 80 / 80
- Uncovered / deferred: none of the invariants. After `CombatResolution.ApplyWounds` is public, Stage 6 may add a direct call; current tests pin that math through `TacticalLoop.ResolveAttack`.
- Preserved bugs pinned: B01, B02, B04, B07, B08, B09, B10, B11, B24, B38, B39, B40

### Grid (#42)

- New tests: 58 C#
- Coverage: 54 / 55
- Uncovered / deferred: **Grid-INV-53** — current `TacticalGrid.cs` (811) and `IsoRoomLayout.cs` (1169) still exceed 400 lines; the ceiling applies after extraction.
- Preserved bugs pinned: B33

### Entities (#43)

- New tests: 74 C#
- Coverage: 59 / 60
- Uncovered / deferred: **Entities-INV-56** — current Entities-owned files still exceed 400 lines (`CharGen.cs` 720, `Party.cs` 570, `Bestiary.cs` 557, `CharGenController.cs` 499, `Progression.cs` 478). Standalone `CharGenSession` / `LoadoutSession` / `ProgressionSession` do not exist yet.
- Preserved bugs pinned: B13, B21, B22, B23, B27

### Combat (#54)

- New tests: 71 C# (includes the 2,000-encounter fuzzer)
- Coverage: 52 / 52
- Deferred to Stage 6: `BattleSession(BattleSessionPorts)` and `BattleLeaveResult` do not exist yet; battle invariants are pinned through `GameShell` and `TacticalLoop`. Internal `PlayerCombatant` / `FoeCombatant` are observed through battle start results.
- Preserved bugs pinned: B01, B02, B05, B06, B08, B09, B10, B11, B14, B17, B20, B33, B38, B40, B47, B48

### Campaign (#50)

- New tests: 70 C#
- Coverage: **60 / 60**. Counted from cited `Campaign-INV-xx` ids in `tests/VesperInquest.Tests/Refactor/Campaign/`. INV-01 through INV-59 appear as `Campaign-INV-xx`. INV-60 is cited on the same test as INV-33: `Campaign-INV-33 INV-60 cell meters report max totals and flags`. The Campaign PR body did not state a coverage fraction.
- Uncovered / deferred: none of the 60 Campaign invariants. Session-style facades that Campaign calls stay pinned through current public Campaign / CaseEngine / Downtime / Investigation APIs.
- Preserved bugs pinned: B08, B15, B21, B48

### Persistence (#46)

- New tests: 74 C#
- Coverage: 46 / 48
- Uncovered / deferred: **Persistence-INV-02** (`SaveLoadSession` does not exist; Persistence still talks to `GameShell` through the surviving facade). **Persistence-INV-40** (400-line ceiling after the Persistence split). Also deferred: INV-32 double-deserialize count until `LoadResult`, pure `SaveLoadScreenRemap.Remap` table, injected `SavedAtUtc`, `SessionSaveBlob` key set.
- Preserved bugs pinned: B35, B36, B37, B47

### Session (#49)

- New tests: 68 C#
- Coverage: 40 / 40
- Deferred to Stage 6: internal `RestoreScreen` / `RestoreArrivalState` / `RollbackArrivalState` / `ResetArrivalState`, `MakeShellRng()`, unknown-id `CharacteristicDisplayName`, `RecoverWipedRetinue`, private `_rng.Calls`.
- Preserved bugs pinned: B08, B14, B18, B19, B21, B25, B26, B28, B33, B48

### Hud (#47)

- New tests: 44 C# + 24 Godot-headless = 68
- Coverage: 66 / 70 (INV-01–04, 06–58, 62–70)
- Uncovered / deferred: **Hud-INV-05** (`EstimateTextMeasurer`), **Hud-INV-59** (post-extraction 400-line ceiling), **Hud-INV-60** and **Hud-INV-61** (`TextFit.Measure`). Those APIs do not exist on this branch.
- Preserved bugs pinned: B30, B45

### Input (#53)

- New tests: 18 C# + 33 Godot-headless = 51
- Coverage: 39 / 40 cited `Input-INV-xx` ids (INV-01–35, INV-37–40). The Input PR body claimed all 40 through surviving surfaces.
- Uncovered / deferred: **Input-INV-36** (`FocusSnapshot` list properties are never null). `FocusSnapshot` does not exist on this branch, and no Stage 4 test cites INV-36. Stage 6 should add Core API tests for `ViewportTransform`, `IsoPicker`, `FocusRouter`, `IsoCameraModel`, and `GodotFocusSnapshot`.
- Preserved bugs pinned: B42

### Renderer (#51)

- New tests: 42 C# + 12 Godot-headless = 54
- Coverage: 58 / 60 as stated by the Renderer PR. Test files cite 51 `Renderer-INV-xx` ids directly. INV-17, INV-19, INV-23, and INV-25 are pinned by preserved-bug / live click tests (B29, B31, B43, B14) without the INV id in the name. INV-56 is exercised by `ClickExploreWorld` in the Godot explore case. INV-58 is cited as `Renderer-INV-18/58`.
- Uncovered / deferred: **Renderer-INV-02** (400-line ceiling after the file move). **Renderer-INV-53** (`Game2D.tscn` / `Shell.tscn` script paths after the move to `Scripts/Renderer/`). **Renderer-INV-32** (`ShowExploreNotice` is a no-op while arrival is shown or pending) is not cited by any Stage 4 Renderer test.
- Preserved bugs pinned: B14, B29, B31, B32, B41, B42, B43, B44

### Harness (#52)

- New tests: 49 C#
- Coverage: 29 / 32 fully. INV-02, INV-24, and INV-29 are partial.
- Uncovered / deferred: **Harness-INV-02** (ceiling checker `tools/check_source_line_ceiling.cs` does not exist yet). **Harness-INV-24** folder DAG injection. **Harness-INV-29** step-0 ceiling / Architecture commands. Optional Godot Mono playthrough runtime for INV-20 / INV-27; current C# suite pins the surviving source contracts.
- Preserved bugs pinned: B12, B13, B16, B46
- Harness-INV-06 requires the original 609 names to stay the `--list` prefix. That is why the Campaign registration line was appended after the original suites.

## Combined deferred-to-Stage-6 list

| Id | Why it waits |
|---|---|
| Catalog-INV-53 | Catalog files are not extracted; current catalog sources exceed 400 lines. |
| Catalog-INV-46 / INV-47 (`CatalogLoader`, `CatalogSet`) | Types are not on this branch. |
| `CatalogPaths.DefaultDataDir`, `CatalogStaticCache` | New APIs. |
| Rng extracted constructors (`ShellLcg`, `CountingRandom`, `ShellRng`, `INamedRng`, seed-mix types) | Still private / nested on surviving facades. |
| Grid-INV-53 | Grid-owned files still exceed 400 lines. |
| Entities-INV-56 | Entities-owned files still exceed 400 lines. |
| Combat `BattleSession` / `BattleLeaveResult` | Types do not exist yet. |
| Persistence-INV-02 | Persistence still holds `GameShell` through the surviving facade. |
| Persistence-INV-32 double-deserialize | `LoadResult` does not exist yet. |
| Persistence-INV-34 pure remap | `SaveLoadScreenRemap.Remap` does not exist yet. |
| Persistence-INV-40 | Persistence files are not split yet. |
| Persistence `SavedAtUtc`, `SessionSaveBlob` | New APIs. |
| Session internal restore / RNG / wipe helpers | Not visible until Harness can see the retained internal surface. |
| Hud-INV-05, INV-59, INV-60, INV-61 | `EstimateTextMeasurer` / `TextFit` and the post-extraction ceiling. |
| Input-INV-36 and Core Input types | `FocusSnapshot` and the other extracted Input types do not exist yet. |
| Renderer-INV-02, INV-53 | Ceiling and post-move scene script paths. |
| Renderer-INV-32 | Arrival-gated `ShowExploreNotice` is not pinned by the current Renderer suite. |
| Harness-INV-02, INV-24, INV-29 | Ceiling script, folder DAG, and step-0 check commands do not exist yet. |

## Combined verification on this branch

- Core, Tests, Playtester, and Godot builds with `-warnaserror`: 0 warnings.
- Full C# suite three times: `ALL 1392 TESTS PASSED`. PASS/FAIL lines were identical. The Combat fuzzer prints elapsed milliseconds, which differed across runs.
- `--check-golden`: `golden transcript ok`.
- Godot-headless Input suite three times: `ALL 33 INPUT TESTS PASSED`, identical stdout.
- Godot-headless Renderer suite three times: `RENDERER SUITE ALL PASSED: 12`, identical stdout.
- Harness retinue wording (Harness-INV-31) and licensed-term checks (repo-wide forbidden-term scan, Harness-INV-32): passed.
