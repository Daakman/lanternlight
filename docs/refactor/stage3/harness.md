# Stage 3 — Harness subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Harness slice of the Vesper Inquest clean-room port. **Zero behaviour change.** This file is the implementation contract for Harness. A later agent implements from this spec plus the current Harness-owned sources. A third agent writes tests against the numbered invariants.

Source of truth for the boundary: `docs/refactor/stage2-blueprint.md` on `cursor/refactor-stage2-blueprint-cee8`. Citations of current behaviour are `path:line` against the game tree on that branch.

Game terms: Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern's Wrath, Wound Severity, Volley, Sweep.

---

## 1. Responsibility and boundary

### 1.1 Responsibility

Harness owns headless deterministic tests, the Playtester CLI, the golden transcript, fuzz, Godot playthrough and real-input suites, and the architecture and line-ceiling gates.

Harness does **not** own rules, screens, catalogs, RNG streams, save envelopes, HUD layout, input routing, or drawing. It drives those subsystems through their public surfaces and asserts the current player-facing and rules-facing results.

### 1.2 Boundary as the blueprint draws it

From blueprint §2.13, §3, §4, §5, §9, §10, and §11.1:

- **Owns now:** every path in the blueprint Harness ownership table (`tests/`, `src/VesperInquest.Playtester/`, Godot suites and harnesses, playtest scripts).
- **Owns from creation:** `tools/check_source_line_ceiling.cs`, `tools/line_ceiling_exemptions.txt`, `tools/subsystem_graph.json`, architecture tests, and the new Godot-free Input / Hud / Rng tests listed in §11.1.
- **Owns after migration step 0:** `.github/workflows/ci.yml` and `Run All Checks.bat`. Until that edit lands, Repo still owns those two files; Harness is the only agent allowed to add the ceiling and architecture commands.
- **May depend on:** Session, and any Core subsystem under test. Godot suites may drive Renderer. Catalog is allowed by the dependency diagram.
- **Must not be referenced by Core.** Core stays BCL-only and never references Godot, Playtester, tests, or Harness.
- **Must preserve:** golden file byte-for-byte; `--check-golden`; fuzz seed 42, 8×200 strict; custom console runner (`--list`, `--filter`); Playtester still adds Enter the confrontation / Safe House when the case choice list is empty.
- **Migration:** step 0 adds gates with no gameplay moves. Step 13 splits every remaining test / Playtester / suite `.cs` file over 400 lines and empties the exemption list. After step 9, Harness splits may proceed in parallel with UI work.

Target folder / namespace from blueprint §4: `tests/`, `src/VesperInquest.Playtester/`, `godot/Scripts/Harness/`, existing namespaces. Godot node scripts stay in the global namespace.

### 1.3 What Harness is allowed to call

Public surfaces only. During the port, existing public type names remain as facades.

| Dependency | Public surface Harness uses |
|---|---|
| Session | `GameShell` constructor `(dataDir, seed, saveDirectory)`; `Screen`, `Party`, `CampaignState`, `Encounter`, `ForcedRoll`, `ForcedTarget`, `LastError`, `LastMessage`, `Seed`, `SaveDirectory`, `NamedSaveSlots`, `PendingSparksMemberId`, `BrenDutyDecided`, arrival fields; view builders `Title` / `CharGenScreen` / `Hub` / `Case` / `Battle` / `Loadout` / `SpendXp` / `Epilogue`; chargen, case, hub, loadout, save/load, and battle methods listed on the current `GameShell` public surface. |
| Catalog | `GameData.LoadFromDirectory`, `ContentValidator`, `ShellContent`, `TurnOrderRules`, `TacticalLoop.LoadTurnOrder`, `TacticalGrid.LoadTacticalMaps`, `IsoRoomCatalog` load/view types. |
| Rng | `IRng.RandInt`, `RandomRng`, `TurnOrderRng`, `Lcg`. Tests inject `StubRng` / `SeqRng`. |
| Rules | `Dice.*`, `SkillTests`, `Powers`, `Sparks`, `Conditions`, `Corruption`, `Fracture`, `TalentRules`, `TacticalLoop.ResolveAttack` / `HitLocation` / soak helpers still exposed as facades. |
| Grid | `IsoMath`, `TacticalGrid`, `IsoExploreMove`, `IsoRoomLayout` / `IsoRoomCatalog`, `ExplorePickDecider`. |
| Entities | `MemberSnapshot`, `RetinueParty`, `Party`, `Equipment`, `CharGen`, `Progression`, `Bestiary`. |
| Combat | `TacticalLoop` start / execute / serialize, `BattleView`, `BattleTargetClick`. |
| Campaign | `CaseEngine`, `Campaign`, `Downtime`, `Investigation`. |
| Persistence | `SaveLoad`, `LegacySaveDirectoryMigration`. |
| Hud (Core) | `IsoLabelLayout`, `AmmoDisplayLayout`, `IsoBoardView`. After step 10: `ITextMeasurer`, `EstimateTextMeasurer`, `TextFit`. |
| Input (Core) | After step 11: `ViewportTransform`, `IsoPicker`, `FocusSnapshot`, `FocusRouter`. |
| Renderer (Godot suites only) | `Game2D` public harness surface: `SeedOverride`, `Shell`, `Board`, `Explore`, `Hud`, `ExploreHud`, visibility flags, `ClickBoardTile`, `ClickExploreTile`, `ClickExploreWorld`, `ExploreActorUprightPoint`, `MapClickBlocked`, `FirstBlockingFullRect`, `Refresh`, `ClickTarget`, `PressHotbar`, `ResolveBoardReaction`, `OutcomeDrawerRect`, `ErrorText`. `Shell.ForcedSeed`. Scene paths `res://Shell.tscn`, `res://Game2D.tscn`. |

Harness tests may call any Core subsystem under test. That is an explicit blueprint allowance, not a cycle: nothing in Core may reference Harness.

### 1.4 Out of scope

- No bug fixes listed in blueprint §12.
- No refresh of `tests/golden/emberreach_seed42_cases3.txt`.
- No redesign of Session, Renderer, Input, Hud, or any other subsystem.
- Placeholder art stays placeholder.
- `design/19-game2d-real-input-playtest.md` stays Repo-owned. Harness implements the behaviour it already has; it does not edit that design doc.

---

## 2. Data structures

All Harness C# is nullable-enabled, strict, 0 warnings. No `dynamic`. No untyped bags as public API. Godot types stay inside Godot suite / harness files.

### 2.1 Process-owned frozen data

| Artifact | Type | Mutability | Owner |
|---|---|---|---|
| `tests/golden/emberreach_seed42_cases3.txt` | UTF-8, no BOM, LF-only, trailing newline, 396727 bytes on this tree | Frozen. Rewrite only via `--write-golden` after a deliberate gameplay change. Never during the port. | Harness |
| `tests/*parity_fixtures.json` | JSON expected values | Frozen during the port | Harness |
| `tests/prior_v1_gameshell_save.json` | One JSON object, 8085 bytes, **no trailing newline** | Frozen | Harness |
| `tools/line_ceiling_exemptions.txt` | UTF-8, one repo-relative path per line, LF | Mutable during migration; empty or deleted after step 13 | Harness |
| `tools/subsystem_graph.json` | JSON DAG | Frozen after step 0 unless the blueprint graph itself changes | Harness |

`.gitattributes` keeps `tests/golden/*.txt` on LF. That file is Repo-owned; Harness must not rewrite golden bytes to CR.

### 2.2 C# test runner records

The console runner does not use an external test framework.

```csharp
// tests/VesperInquest.Tests — registration record. Not a public library type.
// Each suite returns this list. Program concatenates them in the order in §8.3.
List<(string Name, Action Body)>
```

- `Name` is the `--list` / `--filter` key. Case-insensitive substring match.
- `Body` throws to fail. Success prints `PASS {name}`. Failure prints `FAIL {name}: {ex.Message}`.
- Current suite size: **609** registered tests. Names are unique. `--list` order is the registration order in `Program.cs` (inline tests first, then `Collect` / `RunAll` in the order listed in §8.3).

Helpers local to each suite (`Eq`, `True`, `Throws`, `ThrowsCode`) stay private to that suite. After a split they become `private` members of a `partial` suite class, or `internal` helpers in a Harness-only file. They are not a public API.

### 2.3 Test path lookup

```csharp
static class TestPaths
{
    public static string FindRepoRoot();   // walk up from AppContext.BaseDirectory until data/characteristics.json
    public static string FindDataDir();    // {root}/data
    public static string FindTestsDir();   // {root}/tests
}
```

Immutable after process start. Throws `FileNotFoundException` with message prefix `could not locate data/characteristics.json` when the marker is missing. Playtester `FindRepoRoot` also falls back to the current working directory; tests do not.

### 2.4 Injected RNG stubs (Harness-owned fakes)

```csharp
sealed class StubRng : IRng
{
    public StubRng(IEnumerable<int> values);
    public int RandInt(int minInclusive, int maxInclusive);
    // Dequeues the next value. Throws InvalidOperationException if the value is outside [min, max].
}

sealed class SeqRng : IRng   // DifferentialDump only
{
    public int Used { get; }
    public int RandInt(int minInclusive, int maxInclusive);
    // Throws if exhausted or out of range.
}
```

These fakes never advance a game LCG. They exist so Rules / Combat tests can pin exact draws.

### 2.5 Playtester action model

```csharp
namespace VesperInquest.Playtester;

static class PlayerScreen
{
    public sealed class ActionItem
    {
        public string Label { get; init; } = "";
        public string Detail { get; init; } = "";
        public Func<bool> Apply { get; init; } = () => false;
        public ShellScreen ScreenAtRender { get; set; }
        public string? ContextAtRender { get; set; }
        public bool Unavailable { get; set; }
    }

    public static string Render(GameShell shell, out List<ActionItem> actions);
}
```

- `ActionItem` is mutable only in the three stamp fields (`ScreenAtRender`, `ContextAtRender`, `Unavailable`). Label / Detail / Apply are init-only.
- `Render` always stamps every action with `ActionGuard.Context(shell)` after building the list.
- Returned text is `TrimEnd()` plus `Environment.NewLine`. Auto-transcript later forces LF.

### 2.6 Shared fuzz support (`VesperInquest.TestSupport`)

Linked into Playtester, Tests, and the Godot project. Godot-free.

```csharp
public static class VesperEnvironment
{
    // NewPrefix = "VESPER_". LegacyPrefix is the pre-rename prefix, declared once.
    public static string? Get(string suffix, Func<string, string?>? read = null);
    public static string Get(string suffix, string fallback, Func<string, string?>? read = null);
    public static int GetInt(string suffix, int fallback, Func<string, string?>? read = null);
}

public sealed class FuzzHarnessException : InvalidOperationException
{
    public FuzzHarnessException(string message);
}
public sealed class FuzzGameException : InvalidOperationException
{
    public FuzzGameException(string message, Exception? inner = null);
}
public sealed class FuzzSkipSignal : Exception
{
    public FuzzSkipSignal(string message);
}

public enum FuzzErrorKind { Harness, Game }

public static class FuzzErrorClassifier
{
    public static FuzzErrorKind Classify(Exception exception);
}

public sealed record FuzzSkip(int Step, int Seed, string Screen, string Target, string Reason);
public sealed record FuzzStepError(int Step, int Seed, string Screen, FuzzErrorKind Kind,
    string ExceptionType, string Message, string StackTrace);
public sealed record FuzzStuckReport(int Seed, int Step, string Scene, string Screen, int BattleCount,
    int StepsInScene, string Reason, List<string> RecentActions);
public sealed record FuzzProbeResult(string Name, bool Passed, string Detail,
    bool KnownIssue = false, bool SetupError = false)
{
    public bool IsUnexpected { get; }
    public string Category { get; }
}

public sealed class FuzzReportData
{
    public List<FuzzSkip> Skips { get; }
    public List<FuzzStepError> HarnessErrors { get; }
    public List<FuzzStepError> GameErrors { get; }
    public List<FuzzStuckReport> StuckReports { get; }
    public List<FuzzProbeResult> Probes { get; }
    public int HarnessErrorCount { get; }
    public int GameErrorCount { get; }
    public bool HasFailures { get; }  // game errors, harness errors, stuck reports, or InvalidActionProbes.FailsRun
    public void RecordSkip(int step, int seed, string screen, string target, string reason);
    public FuzzStepError RecordError(Exception exception, int step, int seed, string screen, FuzzErrorKind? kind = null);
}
```

Records are immutable. `FuzzReportData` lists are mutable and owned by the runner that constructed the report. `RecentActions` on a stuck report is a snapshot list, not a live queue.

### 2.7 Stuck detector state

```csharp
public sealed class StuckDetector
{
    public StuckDetector(int maxBattles = 8, int maxStepsInScene = 60, int maxRecoveries = 4);
    public static string SceneKey(GameShell shell);
    public static string CaseProgressKey(GameShell shell);
    public static string ProgressKey(GameShell shell);
    public static string CycleState(GameShell shell);
    public void Initialize(GameShell shell);
    public void NoteFailedForward();
    public FuzzStuckReport? Observe(GameShell shell, int step, int seed, string action);
    public FuzzStuckReport? Observe(int step, int seed, string scene, string screen, string action, bool battleEntry);
    public static string Describe(FuzzStuckReport report);
}
```

Owned mutable fields (not public): scene key, progress key, cycle state, encounter reference, in-battle flag, last screen, steps / battles / recoveries in scene, four “already reported” flags, awaiting-recovery flag, case-progress key, steps without case progress, watch-case-progress flag, reported-case-stall flag, recent-action queue (cap 12), screen queue (cap 16).

`SceneKey` rules:

- No campaign: `"skirmish"` if encounter exists and screen is Battle; otherwise `Screen.ToString()`.
- Campaign phase `"case"` with case state: `case:{CurrentCaseId}/{CurrentSceneId}`.
- Else: `campaign:{Phase}:{CurrentCaseId}`.

### 2.8 Probe and snapshot types

```csharp
public static class HeadlessWizard
{
    public static void Finish(GameShell shell);
    // Fixed walk: Acolyte Vale, lantern_archive, archive_copyist, case_scribe,
    // rolled characteristics, first skill, first talent, omen package,
    // enforcer_kit, FinishCharGen, ChooseCase("take_bren_along").
    // Throws FuzzGameException on any rejected step.
}

public static class GameShellStateSnapshot
{
    public static string Capture(GameShell shell);
    // JSON of Screen, CampaignState, Party, Encounter, ForcedRoll, ForcedTarget,
    // SelectedTargetId, dialogue fields, BrenDuty, RandomCalls, RandomState.
    // LastError and LastMessage are excluded on purpose.
}

public static class InvalidActionProbes
{
    public static bool FailsRun(FuzzProbeResult result);
    public static List<FuzzProbeResult> RunIsolated(string dataDir);
    public static string Describe(FuzzProbeResult result);
    public static List<FuzzProbeResult> RunAll(Func<GameShell> shellFactory);
    public static void ProbeLive(GameShell shell, FuzzReportData report, int step, int seed);
}

public sealed class ValidatedActions
{
    public ValidatedActions(GameShell shell, Action<string, string> skip);
    public bool Choose(string? choiceId, string? expectedScene = null);
    public bool OpenNpc(string? npcId, IEnumerable<(string Id, string Name)> npcs);
    public bool Travel(string? roomId, string? expectedScene = null);
    public bool UseItem(string? memberId, string? itemId);
    public bool SelectBattleTarget(string? unitId);
}
```

`KnownIssues` is currently an empty ordinal dictionary (`FuzzSupport.cs:492`). Keep it empty during the port.

### 2.9 Godot suite option and report types

These types live in `Game2DRealInputSuite.cs` today and stay Harness-owned. They are JSON-serializable POCOs with public setters because `System.Text.Json` writes `report.json`.

```csharp
sealed class PlaytestOptions
{
    public string Mode { get; set; } = "all";          // walk | fuzz | all
    public int Seed { get; set; } = 42;
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public int FuzzSeeds { get; set; } = 2;
    public int FuzzSteps { get; set; } = 36;
    public string ArtifactDir { get; set; } = "";
    public string ScreenshotDir { get; set; } = "";
    public string ReportPath { get; set; } = "";
    public List<(int Width, int Height)> Resolutions { get; set; } = [];
    public bool Valid { get; set; } = true;
    public string Error { get; set; } = "";
    public static PlaytestOptions Parse();
}

sealed class PlaytestReport { /* Status, Mode, Seed, viewport, Headless, Screenshots*, Scenarios, LayoutChecks, Fuzz, Probes, Errors */ }
sealed class ScenarioResult { /* Name, Status, Seed, viewport, Error, ErrorCategory, UiErrors */ }
sealed class FuzzSeedResult { /* Seed, Status, Steps, MaxSteps, FinalScreen, Error, coverage counts, skip/error/stuck lists */ }
sealed class FuzzCoverage { public int Exploration, Dialogue, Stations, Combat; }
sealed class ErrorCounts { public int Unhandled, Godot, Ui; public List<string> Messages; }
sealed class FuzzStepReportedException : Exception { public FuzzStepReportedException(string message, Exception inner); }

public sealed class LayoutCheckResult
{
    public string Milestone { get; set; } = "";
    public bool Passed { get; set; }
    public int CheckedControls { get; set; }
    public List<string> Issues { get; set; } = [];
}
```

`LayoutCheckResult` is public because the real-input harness and suite share it.

### 2.10 Godot harness objects

```csharp
public sealed class ShellUiHarness : IDisposable { /* drives Shell.tscn */ }
public sealed class Game2DUiHarness : IDisposable { /* drives Game2D.tscn via scene methods */ }
public sealed class Game2DRealInputHarness : IDisposable { /* drives Game2D.tscn via PushInput */ }
```

Each harness owns one live UI instance, the `GameShell` that UI holds, and a disposed flag. `Dispose` is idempotent. Suites construct a fresh harness per strategy.

`Game2DRealInputHarness.Tolerant` defaults false. Walkthrough stays strict. Fuzz sets `Tolerant = true` after coverage milestones.

### 2.11 Architecture gate data

```json
{
  "ranks": ["Catalog","Rng","Rules","Grid","Entities","Combat","Campaign","Persistence","Session","Hud","Input","Renderer","Harness"],
  "edges": [
    ["Rng","Catalog"],
    ["Rules","Catalog"], ["Rules","Rng"],
    ["Grid","Catalog"],
    ["Entities","Catalog"], ["Entities","Rng"], ["Entities","Rules"],
    ["Combat","Catalog"], ["Combat","Rng"], ["Combat","Rules"], ["Combat","Grid"], ["Combat","Entities"],
    ["Campaign","Catalog"], ["Campaign","Rng"], ["Campaign","Rules"], ["Campaign","Entities"],
    ["Persistence","Catalog"], ["Persistence","Entities"], ["Persistence","Combat"], ["Persistence","Campaign"],
    ["Session","Catalog"], ["Session","Rng"], ["Session","Rules"], ["Session","Grid"], ["Session","Entities"], ["Session","Combat"], ["Session","Campaign"], ["Session","Persistence"],
    ["Hud","Catalog"], ["Hud","Grid"],
    ["Input","Catalog"], ["Input","Grid"], ["Input","Hud"],
    ["Renderer","Catalog"], ["Renderer","Session"], ["Renderer","Input"], ["Renderer","Hud"], ["Renderer","Grid"],
    ["Harness","Catalog"], ["Harness","Session"], ["Harness","Input"], ["Harness","Hud"], ["Harness","Renderer"]
  ],
  "folders": {
    "Catalog": "src/VesperInquest.Core/Catalog/",
    "Rng": "src/VesperInquest.Core/Rng/",
    "Rules": "src/VesperInquest.Core/Rules/",
    "Grid": "src/VesperInquest.Core/Grid/",
    "Entities": "src/VesperInquest.Core/Entities/",
    "Combat": "src/VesperInquest.Core/Combat/",
    "Campaign": "src/VesperInquest.Core/Campaign/",
    "Persistence": "src/VesperInquest.Core/Persistence/",
    "Session": "src/VesperInquest.Core/Session/",
    "HudCore": "src/VesperInquest.Core/Hud/",
    "InputCore": "src/VesperInquest.Core/Input/",
    "HudGodot": "godot/Scripts/Hud/",
    "InputGodot": "godot/Scripts/Input/",
    "Renderer": "godot/Scripts/Renderer/",
    "Harness": ["tests/", "src/VesperInquest.Playtester/", "godot/Scripts/Harness/"]
  }
}
```

Until folders exist, the architecture test only checks Core ↛ Godot (blueprint §5.2). After folders exist, it also checks forbidden folder edges and DAG cycles.

Harness tests that call Rules / Combat / Grid / Entities / Campaign / Persistence public APIs remain legal: the diagram’s Harness edges are the minimum, and §2.13 allows any Core subsystem under test.

---

## 3. State machines

### 3.1 Playtester CLI

```mermaid
stateDiagram-v2
    [*] --> ParseArgs
    ParseArgs --> Help: --help / -h
    ParseArgs --> Fuzz: --fuzz and no transcript flags
    ParseArgs --> RejectFuzzMix: --fuzz combined with transcript flags
    ParseArgs --> Interactive: default
    ParseArgs --> AutoTranscript: --auto-transcript
    ParseArgs --> CheckGolden: --check-golden
    ParseArgs --> WriteGolden: --write-golden
    Help --> Exit0
    RejectFuzzMix --> Exit1
    Fuzz --> ExitFuzz
    Interactive --> ExitInteractive
    AutoTranscript --> ExitTranscript
    CheckGolden --> ForceSeed42Cases3
    WriteGolden --> ForceSeed42Cases3
    ForceSeed42Cases3 --> CompareOrWrite
    CompareOrWrite --> Exit0: bytes equal / write ok
    CompareOrWrite --> Exit1: mismatch / CR / missing file
```

| State | Event | Guard | Next | Terminal |
|---|---|---|---|---|
| ParseArgs | `--help` / `-h` | none | Help | no |
| ParseArgs | `--fuzz` | no transcript flags | Fuzz | no |
| ParseArgs | `--fuzz` | any of auto / check / write | RejectFuzzMix | no |
| ParseArgs | `--fuzz-seeds` / `--steps` | missing or `< 1` | print error, Exit1 | yes |
| ParseArgs | `--cases` | missing or non-integer | print error, Exit1 | yes |
| ParseArgs | `--cases N` | parsed | clamp to 1..3, continue | no |
| ParseArgs | `--seed N` | next arg parses as int | set seed | no |
| ParseArgs | `--seed` with unparsable next | the `when` clause fails | ignore, keep seed 42 | no |
| CheckGolden / WriteGolden | start | always | force seed 42 and 3 cases | no |
| Interactive | `q` / EOF | none | Exit0 | yes |
| Interactive | bad index | none | reprint prompt, stay | no |
| Interactive | action throws / recorded error | none | Exit1 | yes |
| Interactive | zero actions | none | print `No actions remain.`, Exit0 | yes |
| AutoTranscript | walk throws | none | Exit1 | yes |
| AutoTranscript | walk completes | none | write UTF-8 LF bytes to stdout, Exit0 | yes |
| Fuzz | `HasFailures` | none | Exit1 else Exit0 | yes |

Temp save directory: `{temp}/vesperinquest-playtester-{guid}` for transcript modes; `{temp}/vesperinquest-playtester-fuzz-{guid}` per fuzz seed. Deleted in `finally`; IO / permission failures are swallowed.

### 3.2 Auto-transcript walk

```mermaid
stateDiagram-v2
    [*] --> Title
    Title --> CharGen: Start New Emberreach
    CharGen --> Study: Begin the Emberreach Arc
    Study --> Dialogue: Speak with Magister Ivelle
    Dialogue --> Study: Step back
    Study --> SafeHouse: Safe House
    SafeHouse --> Loadout: Inspect Loadout
    Loadout --> SafeHouse: Return
    SafeHouse --> SpendXp: Spend Experience
    SpendXp --> SafeHouse: Return
    SafeHouse --> Study: Leave the Safe House
    Study --> CaseWalk: continue case
    CaseWalk --> Battle: pending encounter
    Battle --> CaseWalk: Return after AutoFight
    CaseWalk --> Hub: case complete
    Hub --> CaseWalk: cases remain, assign recuperate, resolve cycle
    Hub --> Final: caseLimit reached or not Hub
    CaseWalk --> Final: Epilogue or Hub
    Final --> [*]
```

| State | Event | Guard | Next |
|---|---|---|---|
| CaseWalk | `PendingReroll` | Case screen | pick Lantern-Spark action |
| CaseWalk | `PendingEncounter` | Case screen | `EnterPendingEncounter`; break on false |
| CaseWalk | `InDialogue` | Case screen | ask first non-meta question with `ForcedRoll = 1`, else Step back |
| CaseWalk | `Completed` | Case screen | Continue to the Safe House, break |
| CaseWalk | story choice | `fight && !fought` | prefer Kick the warehouse / Break the hymn / Break the circle |
| CaseWalk | story choice | otherwise | first non-travel, non-return, non-force label; then travel; then any remaining |
| Battle | pending reaction | Battle | Dodge or Take the Hit |
| Battle | player turn, living foe | Battle | `SelectTarget` + `Attack` |
| Battle | encounter still active | Battle | `AutoFight` |
| WalkCase | guard | 160 iterations | stop |
| After case 1 or 2 | `Screen == Hub && caseLimit` large enough | Hub | assign remaining, resolve cycle, walk next case with `fight: false` |

Every case choice in the walk sets `ForcedRoll = 1` immediately before apply (`Program.cs:417`, `:457`). Dialogue questions do the same.

### 3.3 Playtester fuzz walk

```mermaid
stateDiagram-v2
    [*] --> IsolatedProbes
    IsolatedProbes --> SeedLoop
    SeedLoop --> Walk: seed + 17*i
    Walk --> Render
    Render --> StopSeed: zero actions
    Render --> LiveProbe: step % 7 == 3
    LiveProbe --> StopSeed: game error this step
    Render --> InvalidMenuProbe: step % 13 == 5
    InvalidMenuProbe --> Pick
    LiveProbe --> Pick
    Render --> Pick
    Pick --> Apply
    Apply --> StaleReplay: chosen now stale and step % 5 == 0
    Apply --> Observe
    StaleReplay --> Observe
    Observe --> StopSeed: game error / 5 harness errors / failedForward>=3 / stuck
    Observe --> Render: steps remain
    Walk --> SeedLoop: next seed
    SeedLoop --> Summarize
    Summarize --> [*]
```

| State | Event | Guard | Next |
|---|---|---|---|
| Pick | Title | Start New Emberreach present | always pick it |
| Pick | `consecutiveDefeats >= 3` and `step % 16 != 0` | diversify list non-empty | random non-fight action |
| Pick | `rng.Next(4) != 0` | story list non-empty | prefer story; on Hub prefer Leave / Assign remaining / Resolve Cycle |
| Pick | otherwise | available non-empty | random available |
| Pick | no available | none | random of all actions, including unavailable |
| Apply | Enter the confrontation | standing retinue and battle did not start | `failedForward++` |
| Observe | 5 consecutive harness errors | none | stop seed |
| Observe | game error this step | none | stop seed |

Picker RNG is `new Random(seed)` — the fuzz picker stream, not a game stream.

### 3.4 C# console runner

```mermaid
stateDiagram-v2
    [*] --> Parse
    Parse --> DifferentialDump: --differential-dump
    Parse --> ParseFilter
    ParseFilter --> Exit1: --filter missing/empty
    ParseFilter --> Register
    Register --> List: --list
    Register --> Filter: --filter set
    Register --> RunAll: no filter
    List --> Exit0
    Filter --> Exit1: zero matches
    Filter --> RunSelected
    RunAll --> RunSelected
    RunSelected --> Exit0: zero failures
    RunSelected --> Exit1: any failure
    DifferentialDump --> Exit0
```

`--differential-dump` is checked before `--list` / `--filter`. `--list` prints names and exits 0 without running bodies.

### 3.5 Godot playthrough suite

```mermaid
stateDiagram-v2
    [*] --> Ready
    Ready --> BootHarness
    BootHarness --> RunStrategy
    RunStrategy --> RecordOk: no throw
    RunStrategy --> RecordFail: throw
    RecordOk --> Dispose
    RecordFail --> Dispose
    Dispose --> BootHarness: more strategies
    Dispose --> Quit0: failures == 0
    Dispose --> Quit1: failures > 0
```

Emberreach suite sets `Shell.ForcedSeed = 42` before the loop and frees children before quit. Game2D suite sets `SeedOverride = 42` inside `Game2DUiHarness.Boot`. Each strategy gets a fresh boot.

### 3.6 Real-input suite

```mermaid
stateDiagram-v2
    [*] --> ParseOptions
    ParseOptions --> Quit2: invalid mode or fuzz seeds
    ParseOptions --> PrepareArtifacts
    PrepareArtifacts --> WalkResolutions: mode walk or all
    WalkResolutions --> Walkthrough
    Walkthrough --> DefeatRetry
    DefeatRetry --> WalkResolutions: next resolution
    PrepareArtifacts --> IsolatedProbes: mode fuzz or all
    IsolatedProbes --> FuzzSeed: seed + 17*(i+1)
    FuzzSeed --> IsolatedProbes: next seed
    WalkResolutions --> WriteReport
    FuzzSeed --> WriteReport
    WriteReport --> Quit0: failures == 0
    WriteReport --> Quit1: otherwise
```

`--deep` raises fuzz seeds to at least 8 and steps to at least 160. `--both-resolutions` adds 1920×1080 and 1280×720 when they are not already the requested size.

### 3.7 Line-ceiling and architecture gates (step 0 onward)

```mermaid
stateDiagram-v2
    [*] --> WalkSources
    WalkSources --> SkipIgnored: bin / obj / .godot / local-feed
    WalkSources --> CheckFile: .cs .sh .ps1 .bat
    CheckFile --> Exempt: path listed in exemptions
    CheckFile --> Fail: lines > 400 and not exempt
    CheckFile --> Next
    Exempt --> Next
    Next --> WalkSources
    WalkSources --> ArchCoreGodot
    ArchCoreGodot --> Fail: Core references Godot
    ArchCoreGodot --> ArchFolders: folders exist
    ArchCoreGodot --> Pass: folders absent
    ArchFolders --> Fail: forbidden edge or cycle
    ArchFolders --> Pass
```

---

## 4. Invariants

Each invariant is always true after the port. Tests cite the id.

**Harness-INV-01.** Core assemblies never reference Godot, Playtester, tests, Renderer, or Harness.

**Harness-INV-02.** After step 13, every `.cs` / `.sh` / `.ps1` / `.bat` under `src/`, `godot/`, `tests/`, and `tools/` is ≤ 400 physical lines (`wc -l`), except paths listed in a non-empty exemption file. After step 13 the exemption file is empty or absent.

**Harness-INV-03.** `tests/golden/emberreach_seed42_cases3.txt` stays byte-identical to the current file: UTF-8 without BOM, LF-only, trailing newline, header `# Vesper Inquest blind playtest transcript`, `Seed: 42`, `Cases: 3`, `## Final screen`. No CR, no BOM, no machine-specific tokens listed in `GoldenTranscriptTests`.

**Harness-INV-04.** `--check-golden` builds the seed 42, three-case transcript in memory and compares bytes to the golden file. `--write-golden` is the only writer. The port never runs `--write-golden`.

**Harness-INV-05.** Auto-transcript stdout is raw UTF-8 without BOM, LF-only. CI `diff -u` against the golden file stays green.

**Harness-INV-06.** `--list` prints every registered test name, one per line, and exits 0 without running bodies. Current count is 609. Existing names stay identical. New architecture / Input / Hud / Rng tests may append names; they must not rename or drop an existing name.

**Harness-INV-07.** `--filter` is a case-insensitive substring of the test name. Missing value, empty value, or zero matches exits 1. A matching run prints `FILTER "{filter}": {matched} matched, {passed} passed, {failed} failed`.

**Harness-INV-08.** Unfiltered suite success prints `ALL {n} TESTS PASSED` and exits 0. Any failure exits 1.

**Harness-INV-09.** Parity fixture files and `tests/prior_v1_gameshell_save.json` stay byte-identical. The prior v1 fixture has no trailing newline.

**Harness-INV-10.** Playtester case render adds **Enter the confrontation** when `PendingEncounter` is set (`PlayerScreen.cs:263-267`) and still adds Inspect Loadout, Safe House, and Save Game (`PlayerScreen.cs:284-286`). Continue is added only when choices are empty **and** there is no pending encounter (`PlayerScreen.cs:282-283`).

**Harness-INV-11.** Playtester Hub render still offers the Acolyte Bren come-or-stay action so Leave is not a dead end (`PlayerScreen.cs:338-346`).

**Harness-INV-12.** `ActionGuard.ApplyStrict` treats `"action is unavailable"` as allowed and throws `FuzzHarnessException` on any other stale reason (`ActionGuard.cs:67-74`).

**Harness-INV-13.** Interactive mode prints only the player-facing screen and numbered actions. It does not print hidden targets or odds.

**Harness-INV-14.** Fuzz CI settings stay `--fuzz --seed 42 --fuzz-seeds 8 --steps 200` with `VESPER_FUZZ_STRICT=1`. Seed `i` is `unchecked(seed + 17 * i)`.

**Harness-INV-15.** Fuzz picker uses `new Random(seed)` and the pick order in §3.3. Game RNG stays the shell / encounter streams.

**Harness-INV-16.** Isolated probes construct shells with seed `9000 + index` and a unique temp save directory. A rejected invalid action must leave `GameShellStateSnapshot.Capture` unchanged. `LastError` / `LastMessage` are not part of that snapshot.

**Harness-INV-17.** `VESPER_*` wins; the pre-rename prefix is used only when the new name is unset or empty. The legacy prefix declaration stays on the single `LegacyPrefix` line in `FuzzSupport` / its split successor. Scripts `run_real_input_playtest.sh` and `.ps1` keep the same fallback.

**Harness-INV-18.** Stuck detector defaults stay 8 battles, 60 steps, 4 recoveries. Case-stall after failed forward is 24 steps. Screen-cycle window is 16. Recent actions cap is 12.

**Harness-INV-19.** Real-input CI stays `--mode=all --fuzz-seeds=2 --fuzz-steps=36`. Real-input fuzz seed `i` (0-based) is `options.Seed + 17 * (i + 1)`, which differs from the Playtester formula.

**Harness-INV-20.** Godot playthroughs pin seed 42 (`Shell.ForcedSeed` / `Game2D.SeedOverride`). Strategy lists and print prefixes stay: `EMBERREACH SUITE`, `GAME2D SUITE`, `GAME2D REAL INPUT`.

**Harness-INV-21.** Tests that pin current bugs keep pinning them: characteristic advance `+10` (`Program.cs:149-155`); Last Wick Alive immediately after `ResolveAttack` (`WiredSystemsTests.cs:518-538`); `critical_survive` via direct `ResolveAttack` (`TacticalLoopTests.cs:1109-1133`).

**Harness-INV-22.** `PlayerScreen.RenderBattle` still auto-steps AI with guard 32 while the encounter is active and it is not the player turn and no reaction is pending (`PlayerScreen.cs:496-501`).

**Harness-INV-23.** Golden transcript file checks in the C# suite stay independent of `--check-golden`: LF/UTF-8, seed/cases header, no machine-specific text.

**Harness-INV-24.** (amended) Architecture graph in `tools/subsystem_graph.json` stays a DAG matching reconciliation §3.2. Forbidden references in blueprint §3 stay forbidden after the port. During the port, architecture tests allow only the tracked exceptions in reconciliation §3.1.

**Harness-INV-25.** `FuzzSupport.cs` remains Godot-free and remains compiled into Playtester, Tests, and the Godot project.

**Harness-INV-26.** Playtester and Tests keep linking `FuzzSupport.cs`, and Tests keep linking `PlayerScreen.cs` and `ActionGuard.cs`.

**Harness-INV-27.** Headless real-input runs skip PNG writes when the viewport has no usable texture and still run input, layout, and fuzz assertions.

**Harness-INV-28.** Report updater exits 0 only when report status is `pass`, process status is 0, and Godot error count is 0.

**Harness-INV-29.** `Run All Checks.bat` keeps C# tests, Godot playthrough, real-input, and `--check-golden`. After step 0 it also runs the ceiling script and `--filter Architecture`.

**Harness-INV-30.** Differential dump (`--differential-dump`) stays stable JSON. Hardening test `differential dump is stable json` keeps passing.

**Harness-INV-31.** Forbidden-term scan still excludes `tests/` and still allows the single legacy env-prefix declaration. Player-facing data and docs still use **retinue**.

**Harness-INV-32.** No Harness file introduces licensed tabletop product names, personal data, secrets, timezone or location strings, or telemetry.

---

## 5. Public API header

Harness is mostly executables and Godot nodes. The public contracts below are the ones another agent must keep.

### 5.1 Playtester process

```text
dotnet run --project src/VesperInquest.Playtester
dotnet run --project src/VesperInquest.Playtester -- --auto-transcript --seed 42
dotnet run --project src/VesperInquest.Playtester -- --auto-transcript --seed 42 --cases 3
dotnet run --project src/VesperInquest.Playtester -- --check-golden
dotnet run --project src/VesperInquest.Playtester -- --write-golden
dotnet run --project src/VesperInquest.Playtester -- --fuzz --seed 42 --fuzz-seeds 8 --steps 200
```

| Entry | Preconditions | Postconditions | Errors / exit |
|---|---|---|---|
| interactive (default) | data dir found | player-facing loop | 0 on quit / no actions; 1 on render or apply error |
| `--auto-transcript` | data dir found | UTF-8 LF transcript on stdout | 1 if walk throws |
| `--check-golden` | golden file present, LF | prints `golden transcript ok` | 1 on CR, missing file, or mismatch |
| `--write-golden` | walk succeeds, LF | overwrites golden file | 1 on CR |
| `--fuzz` | not combined with transcript flags | prints probes, skips, errors, summary | 1 if `HasFailures` |
| `--help` / `-h` | none | prints help | 0 |
| missing data marker | none | throws `FileNotFoundException` | non-zero |

`--cases` without a value prints `error: --cases requires an integer from 1 to 3` and returns 1. A parsed value is clamped to 1..3, including values outside that range.

### 5.2 Test runner process

```text
dotnet run --project tests/VesperInquest.Tests
dotnet run --project tests/VesperInquest.Tests -- --list
dotnet run --project tests/VesperInquest.Tests -- --filter "d100"
dotnet run --project tests/VesperInquest.Tests -- --filter=d100
dotnet run --project tests/VesperInquest.Tests -- --differential-dump
```

| Entry | Preconditions | Postconditions | Errors / exit |
|---|---|---|---|
| default | repo data found | runs all 609 current tests | 1 if any fail |
| `--list` | none | names only | 0 |
| `--filter` | non-empty substring, ≥1 match | runs matches | 1 if no value, empty, zero matches, or any fail |
| `--differential-dump` | data found | canonical JSON on stdout | 0 unless dump throws |

### 5.3 Shared support API

See §2.6–§2.8 for signatures.

| Member | Preconditions | Postconditions | Errors |
|---|---|---|---|
| `VesperEnvironment.Get` | suffix without prefix | new name if non-empty, else legacy if non-empty, else null | none |
| `VesperEnvironment.GetInt` | same | parsed int or fallback | none |
| `FuzzErrorClassifier.Classify` | exception | Harness or Game | none |
| `StuckDetector.Observe(GameShell, …)` | `Initialize` called | null or one report; each reason fires once per scene | none |
| `HeadlessWizard.Finish` | fresh Title shell | Case screen, Bren duty chosen | `FuzzGameException` |
| `GameShellStateSnapshot.Capture` | live shell | JSON string | `FuzzHarnessException` if `_rng` field missing |
| `InvalidActionProbes.RunIsolated` | data dir | one result per probe | setup failures become failed probes |
| `InvalidActionProbes.ProbeLive` | live shell | records game error if accepted or state changed | harness error if snapshot fails |
| `ValidatedActions.*` | matching screen and live ids | true if applied; false if skipped | skip callback, no throw |
| `ActionGuard.Apply` | report owned by caller | true only if applied without throw | records skip or error, returns false |
| `ActionGuard.ApplyStrict` | action non-null | applies or throws | `FuzzHarnessException` if stale |
| `PlayerScreen.Render` | live shell | text + stamped actions | lets game exceptions escape |
| `FuzzRunner.Run` | data dir, steps ≥ 1, seeds ≥ 1 | prints summary | returns 1 on failures |

Classifier rules that must stay:

- `FuzzHarnessException` → Harness; `FuzzGameException` → Game.
- Message prefix `GAME2D REAL INPUT FAIL: ` → Game.
- Any Core stack frame → Game.
- Playtester / TestSupport / named tester types → Harness candidate.
- Godot `PushInput` / `PushUnhandledInput` / `ParseInputEvent` → Game.
- Default if a tester frame was seen: Harness; otherwise Game.

### 5.4 Godot suite entry points

| Scene | Script | Seed pin | Success print | Exit |
|---|---|---|---|---|
| `res://EmberreachPlaythroughSuite.tscn` | `EmberreachPlaythroughSuite` | `Shell.ForcedSeed = 42` | `EMBERREACH SUITE ALL PASSED` | 0 / 1 |
| `res://Game2DPlaythroughSuite.tscn` | `Game2DPlaythroughSuite` | `SeedOverride = 42` | `GAME2D SUITE ALL PASSED` | 0 / 1 |
| `res://Game2DRealInputSuite.tscn` | `Game2DRealInputSuite` | CLI / env seed, default 42 | `GAME2D REAL INPUT ALL PASSED` | 0 / 1; invalid options 2 |

Scene script paths stay as they are today so `.tscn` bindings keep working. See open question Q3.

### 5.5 Godot harness API (suite-facing)

`ShellUiHarness`:

```csharp
public static Task<ShellUiHarness> Boot(Node parent);
public GameShell Shell { get; }
public ShellScreen Screen { get; }
public string StatusText { get; }
public string ErrorText { get; }
public Task Frames(int n = 2);
public void Assert(bool cond, string msg);          // throws "EMBERREACH SUITE FAIL: " + msg
public string VisibleText();
public List<string> ButtonLabels();
public Task Press(string substring, bool required = true);
public Task FinishCharGen(string kitLabel = "Enforcer kit");
public void ForceRoll(int roll);
public Task Choose(string substring);               // ForceRoll(1), Press, FightToEnd if Battle
public Task FightToEnd();                           // guard 160; requires VICTORY/DEFEAT then Return
public void Dispose();
```

`Game2DUiHarness` adds `Ui`, `RebootFresh`, `ResizeWindow`, `ReadSaveJson`, `AssertSaveV2`, `FinishCharGenWithoutBrenDecision`, `ClickTile`, `ClickExplore`, `ClickExploreWorld`, `AssertEveryChoiceReachable`, `DismissOutcome`, `ContinueButtonCount`, `ClickTarget`, `Hotbar`, `React`, `ConfirmBattleIntro`. Assert prefix: `GAME2D SUITE FAIL: `.

`Game2DRealInputHarness` adds real mouse / keyboard: `MoveMouse`, `ClickAt`, `PressKey`, `ClickButton`, `TryClick*`, `ClickExploreTile`, `ClickExploreActor`, `ClickBoardTile`, `HoverExploreActor`, `CaptureScreenshot`, `CheckLayout`, `CheckOcclusion`, `AssertMenuLayout`, `ProgressKey`, `Tolerant`, `Skips`, `InputLog`, `Validated`. Assert prefix: `GAME2D REAL INPUT FAIL: `. Walk wait: up to 180 frames or 10 seconds.

Button match order for all three harnesses: exact ignore-case, then prefix ignore-case, then substring ignore-case. Disabled buttons are ignored.

### 5.6 Gate programs (created in step 0)

```csharp
// tools/check_source_line_ceiling.cs  — file-based `dotnet run`, no extra packages
// Walk src/, godot/, tests/, tools/.
// Skip bin/, obj/, .godot/, local-feed/.
// Fail if any .cs/.sh/.ps1/.bat has > 400 lines and is not listed in tools/line_ceiling_exemptions.txt.
// Exit non-zero on any violation.
```

```csharp
// tests/VesperInquest.Tests/Architecture/CoreGodotBanTests.cs
// Fail if VesperInquest.Core references Godot.

// tests/VesperInquest.Tests/Architecture/ArchitectureTests.cs
// After folders exist: fail on forbidden folder edges and on cycles in tools/subsystem_graph.json.
// Until folders exist: Core ↛ Godot only.
```

`--filter Architecture` must match the architecture test names. Name them so that substring hits, for example `Architecture: Core does not reference Godot`.

### 5.7 New Godot-free tests (Harness-owned, after the depended subsystem lands)

These assert current or blueprint-target behaviour. They do not redesign Input / Hud / Rng.

- `tests/VesperInquest.Tests/Rng/NamedStreamDrawOrderTests.cs` — after step 2. Pin two d100 mappings, encounter write-back, `ApplyWounds` fork, `ResolveAttack` does not write state, battle Focus Power uses Shell.
- `tests/VesperInquest.Tests/Hud/TextFitTests.cs` — after step 10. Estimate measurer matches `IsoLabelLayout.EstimateTextWidth`; fake measurer proves wrap / `maxLines`; explore top-bar wrap-off clip; ammo label two visible lines.
- `tests/VesperInquest.Tests/Input/IsoPickerZoomPanTests.cs` — after step 11. Zoom 0.55, 1.0, 1.85; pan; stretch ≠ 1.
- `tests/VesperInquest.Tests/Input/FocusRouterTests.cs` — after step 11. Modal capture, HUD Stop does not fall through, dialogue blocks map picks, battle intro no-ops tile clicks.

Until those subsystems exist, do not add failing tests that call missing types.

---

## 6. File plan

Hard ceiling: 400 physical lines. Estimates are `wc -l` targets after the rewrite. Frozen JSON / golden / `.tscn` / `.csproj` are exempt from the ceiling.

Split rule from blueprint §11.1: original stem stays; continuations are `{OriginalStem}.Part2.cs`, `.Part3.cs`, … in the same folder. Types that cross a split become `partial`.

Godot harness files stay at their current paths (Q3). `.tscn` files stay unchanged.

### 6.1 Step 0 — gates (new)

| Path | Responsibility | Est. lines |
|---|---|---:|
| `tools/check_source_line_ceiling.cs` | Walk sources, apply exemptions, exit non-zero on overflow | 120 |
| `tools/line_ceiling_exemptions.txt` | Current oversized `.cs` paths, one per line | 80 |
| `tools/subsystem_graph.json` | Declared DAG and folder map | 90 |
| `tests/VesperInquest.Tests/Architecture/CoreGodotBanTests.cs` | Core ↛ Godot | 60 |
| `tests/VesperInquest.Tests/Architecture/ArchitectureTests.cs` | Graph load, cycle check, folder edges once folders exist | 180 |
| `.github/workflows/ci.yml` | Add ceiling + `--filter Architecture` after restore/build; keep existing jobs | 140 |
| `Run All Checks.bat` | Add the same two local steps | 40 |

Step 0 exemption list must include every current `.cs` over 400, including Harness files listed in §6.4 and every oversized Core / Godot file named in blueprint §10. Each later extraction step removes the files it split. Step 13 removes the last Harness entries.

### 6.2 Step 13 — new tests (after depended steps)

| Path | Responsibility | Est. lines | After step |
|---|---|---:|---|
| `tests/VesperInquest.Tests/Rng/NamedStreamDrawOrderTests.cs` | Draw-order locks | 220 | 2 |
| `tests/VesperInquest.Tests/Hud/TextFitTests.cs` | Text-fit locks | 160 | 10 |
| `tests/VesperInquest.Tests/Input/IsoPickerZoomPanTests.cs` | Zoom / pan pick | 180 | 11 |
| `tests/VesperInquest.Tests/Input/FocusRouterTests.cs` | Focus / click-through | 200 | 11 |

These four may land earlier than step 13 if their subsystem has landed; they must exist before the final ceiling check if the blueprint’s “full CI” gate requires them.

### 6.3 Files that stay whole (already ≤ 400)

Playtester: `ActionGuard.cs` (76), `FuzzRunner.cs` (202), `VesperInquest.Playtester.csproj` (13).

Godot: `ShellUiHarness.cs` (209), `Game2DUiHarness.cs` (395), `update_real_input_report.cs` (62), `EmberreachPlaythroughSuite.cs` (314), three `.tscn`, `Run Playthrough Test.bat` (31), `Run Real Input Playtest.bat` (7), `run_real_input_playtest.ps1` (129), `run_real_input_playtest.sh` (190).

Tests project: `VesperInquest.Tests.csproj` (19), `TestPaths.cs` (22), `GoldenTranscriptTests.cs` (82), `DifferentialDump.cs` (167), `PartyHubDriftDetector.cs` (234), and every current suite file already ≤ 400: AmmoDisplayLayout, ArrivalPersistence, Audit3Fix, AuditBatchFix, Bestiary, Campaign, CaseEngine, CharGen, ClickCleanup, ContentLint, DefectFix, Downtime, EmberreachMeter, EnvVarRename, ExplorePickDecision, FuzzGameBug, FuzzHardening, Hardening, InvestigationParity, IsoMath, IsoRoomLayout, LegacySaveDirectoryMigration, NpcDialogueMenu, NpcTokenColor, PartyHubDrift, PartySave, PlaytestFix, QaPlaytestFix, ShellContent, ShellException, SparksGearParity, TacticalGrid, TransitionGuard, TurnOrderRules, UiActionGuard, WalkFix.

Frozen data: all `tests/*parity_fixtures.json`, `tests/prior_v1_gameshell_save.json`, `tests/golden/emberreach_seed42_cases3.txt`.

Each of those files keeps its current single responsibility.

### 6.4 Splits of current files over 400

| Current file | Lines | After rewrite | Est. lines | Responsibility of each piece |
|---|---:|---|---|---|
| `src/VesperInquest.Playtester/FuzzSupport.cs` | 741 | `FuzzSupport.cs` | 160 | Env, exceptions, classifier, records, report |
| | | `FuzzSupport.Part2.cs` | 270 | `StuckDetector` |
| | | `FuzzSupport.Part3.cs` | 90 | `HeadlessWizard`, `GameShellStateSnapshot` |
| | | `FuzzSupport.Part4.cs` | 190 | `InvalidActionProbes` |
| | | `FuzzSupport.Part5.cs` | 90 | `ValidatedActions` |
| `src/VesperInquest.Playtester/PlayerScreen.cs` | 652 | `PlayerScreen.cs` | 340 | Sparks prompt, Title, Load, Save, CharGen, stamp, helpers |
| | | `PlayerScreen.Part2.cs` | 330 | Case, Hub, Loadout, SpendXp, Requisition, Battle, Epilogue |
| `src/VesperInquest.Playtester/Program.cs` | 517 | `Program.cs` | 280 | Arg parse, interactive, golden check/write, help, paths |
| | | `Program.AutoTranscript.cs` | 260 | Auto-transcript walk. **Not** a `.Part2` name: this is a second compilation unit for top-level statements; keep `BuildAutoTranscript` / `WalkCase` / `IsFightChoice` together. If the implementer prefers the blueprint pattern, `Program.Part2.cs` is acceptable provided behaviour stays identical. |
| `tests/VesperInquest.Tests/Program.cs` | 865 | `Program.cs` | 220 | Arg parse, dice tests, runner, `StubRng` |
| | | `Program.Part2.cs` | 230 | Progression fixtures |
| | | `Program.Part3.cs` | 230 | Affliction and powers fixtures |
| | | `Program.Part4.cs` | 200 | Suite registration, filter, list, run |
| `tests/VesperInquest.Tests/AuditFixTests.cs` | 702 | original + `Part2` | 360 / 360 | First 13 tests / remaining tests + helpers |
| `tests/VesperInquest.Tests/AuditRegressionTests.cs` | 644 | original + `Part2` | 340 / 320 | First 4 tests / remaining + helpers |
| `tests/VesperInquest.Tests/CombatAuditFixTests.cs` | 1066 | original + `Part2` + `Part3` | 360 / 360 / 360 | Tests 1–10 / 11–20 / 21–30 + helpers |
| `tests/VesperInquest.Tests/DialogueCharacterStateTests.cs` | 550 | original + `Part2` | 280 / 280 | First 9 tests / remaining |
| `tests/VesperInquest.Tests/EmberreachPlaythroughTests.cs` | 798 | original + `Part2` | 400 / 400 | First 7 playthroughs / remaining + helpers |
| `tests/VesperInquest.Tests/ForbiddenTermsTests.cs` | 519 | original + `Part2` | 280 / 250 | Term tables and scan / matcher unit tests |
| `tests/VesperInquest.Tests/GameShellTests.cs` | 870 | original + `Part2` + `Part3` | 300 / 300 / 290 | Tests 1–11 / 12–22 / 23–33 |
| `tests/VesperInquest.Tests/LegacySaveMigrationTests.cs` | 592 | original + `Part2` | 300 / 300 | First 6 tests / remaining |
| `tests/VesperInquest.Tests/TacticalLoopTests.cs` | 1252 | original + `Part2` + `Part3` + `Part4` | 320 / 320 / 320 / 310 | Catalog+parity / locations+armour / volley+jam / wounds+crits |
| `tests/VesperInquest.Tests/WipeRecoveryTests.cs` | 456 | original + `Part2` | 240 / 230 | First 6 tests / remaining |
| `tests/VesperInquest.Tests/WiredSystemsTests.cs` | 1092 | original + `Part2` + `Part3` | 370 / 370 / 370 | Tests 1–10 / 11–20 / 21–29 |
| `godot/Game2DRealInputHarness.cs` | 974 | original + `Part2` + `Part3` | 340 / 340 / 310 | Boot, input, clicks / explore+chargen+layout / occlusion+screenshot+helpers |
| `godot/Scripts/Game2DPlaythroughSuite.cs` | 827 | original + `Part2` + `Part3` | 280 / 280 / 280 | Strategies 1–6 / 7–12 / 13–16 + `_Ready` |
| `godot/Scripts/Game2DRealInputSuite.cs` | 1763 | original + `Part2` … `Part5` | 360 / 360 / 360 / 360 / 340 | Ready+walkthrough / combat+defeat / fuzz / layout pixels / options+report types |

`Program.cs` in both executables uses top-level statements. Split helpers into partial static classes or additional files that the SDK compiles; do not introduce a second entry point.

Godot `Game2DRealInputHarness` and suite types become `partial` where a type crosses a file.

After the split, `FuzzSupport.cs` remains the file named in the Tests and Godot `Compile Include` links. Additional `FuzzSupport.PartN.cs` files must also be compiled into Tests and Godot (Q2).

### 6.5 File count after the rewrite

Current Harness-owned files on this branch: **89**. Eighteen of those are over 400 lines and are split. The other **71** stay whole.

| Group | Count |
|---|---:|
| Current Harness files kept whole | 71 |
| Split replacements (18 shortened originals + 33 part files) | 51 |
| Step 0 new gate files | 5 |
| New Input / Hud / Rng tests | 4 |
| CI files owned after step 0 | 2 |
| **Total Harness files after the rewrite** | **133** |

Largest planned file: `godot/Game2DUiHarness.cs` at **395** lines, unchanged. No planned file exceeds 400.

---

## 7. Determinism

Harness does not own a game RNG stream. It seeds and observes streams owned by Rng / Session / Combat / Campaign / Entities.

### 7.1 Streams Harness touches

| Stream | How Harness touches it | Draw order to preserve |
|---|---|---|
| Shell | `new GameShell(dataDir, seed, saveDir)`; default seed 42 | Case tests use one `Next(1, 101)`. Auto-transcript sets `ForcedRoll = 1` so the golden walk does not consume a failing shell draw on story checks. |
| Encounter | Indirect, through GameShell battles and direct `TacticalLoop` tests | Tests that call `ResolveAttack` keep constructing `TurnOrderRng(state.RngState)` and, where they already do, writing state back (`WiredSystemsTests.cs:531-532`). Do not “fix” that. |
| InitiativeSide | Indirect, Read the Room tests | Side stream stays separate. |
| Chargen | Headless wizard and playthroughs | Same seed → same rolled characteristics. |
| Downtime | Hub resolve in playthroughs | Same hub seed → same meters. |
| BestiaryBudget | Indirect | Unchanged. |
| InjectedRandom | `StubRng` / `SeqRng` / seeded `RandomRng` in unit tests | Stub queues are exact. Unseeded `RandomRng` still uses time (B34) and is not used by the golden walk. |
| Fuzz picker | `new Random(seed)` in Playtester fuzz, real-input fuzz, and HardeningTests 250-game loop | `System.Random` sequence stays. Do not replace with the game LCG. |
| LegacyShellRandom | Load of old saves that carry `rng_calls` | Unchanged. |

### 7.2 Seed table

| Path | Seed rule |
|---|---|
| Default Playtester / GameShell | 42 |
| Golden check / write | Forced 42, 3 cases, even if `--seed` says otherwise |
| Playtester fuzz seed `i` | `unchecked(seed + 17 * i)` with `i` from 0 |
| Real-input walk | `--seed`, default 42 |
| Real-input fuzz seed `i` | `seed + 17 * (i + 1)` |
| Isolated probes | `9000 + index` |
| Hardening 250-game loop | picker `new Random(42)`; shell seed `1000 + game` |
| Godot playthroughs | 42 |
| Party hub drift scripted walk | seeds 1–50 |
| Tactical d100 coverage | seeds 0..199 |
| Chargen even 2d10 | seeds 0..999 |
| `critical_survive` search | seeds 0..399 |
| Differential dump encounter | seed 0, map `pier_nine_warehouse` |

### 7.3 Forced rolls

`ForcedRoll` / `ForcedTarget` stay Session features. Harness sets `ForcedRoll = 1` on deterministic walks and `ForcedRoll = 100` when a suite needs a failed investigation. Clearing rules stay in Session: a rejected choice leaves `ForcedRoll` and RNG unchanged (`DialogueCharacterStateTests`).

### 7.4 What Harness must not do

- Do not merge streams.
- Do not unify the two d100 mappings.
- Do not make `ResolveAttack` write `state.RngState`.
- Do not route battle Focus Power onto Encounter.
- Do not replace the fuzz picker with a game stream.

---

## 8. Behaviour preservation

The port is a move / split. Public names, return values, exception codes, log strings, HUD labels, CLI text, and RNG draws stay the same.

### 8.1 Known bugs that fall in Harness

Do not fix these.

| Id | Behaviour Harness must keep | Evidence |
|---|---|---|
| B12 | Last Wick test asserts Alive immediately after `ResolveAttack`, not after `ExecuteAction`. The test also advances RNG by one throwaway `TurnOrderRng` step. | `WiredSystemsTests.cs:518-538` (blueprint cites `:531-538`) |
| B13 | Console tests pin legacy `AdvanceCharacteristic` at `+10`. Play path `+5` stays a separate API. | `tests/VesperInquest.Tests/Program.cs:149-155` |
| B16 | Playtester adds **Enter the confrontation** when a confrontation is pending, and adds Safe House (plus Inspect Loadout and Save Game) so an empty choice list is not a softlock. | `PlayerScreen.cs:263-267`, `:282-286` |
| B46 | `critical_survive` test calls `ResolveAttack` directly, so it does not see the action write-back overwrite. | `TacticalLoopTests.cs:1109-1133` |

Harness also **observes** other subsystems’ preserved bugs (wipe Hub gate, Hub wipe recovery, Bren duty, Game2D vs Shell battle lists, and so on). Those bugs live in the owning subsystem. Harness keeps asserting the current outcomes and does not change the assertions to the “fixed” behaviour.

### 8.2 Byte-identical player-facing and CI artefacts

- Golden transcript bytes.
- `--check-golden` success line `golden transcript ok`.
- CI golden job: `--auto-transcript --seed 42 --cases 3` redirected to a temp file, `diff -u` against the golden path.
- Playtester help text, including the en-dash in `clamped to 1–3`.
- Suite print prefixes and strategy names.
- Real-input `report.json` camelCase indented JSON.
- Screenshot skip messages in headless mode.

### 8.3 Test registration order

`Program.cs` registers inline tests first (dice through powers fixtures), then:

`SparksGearParity.Collect`, `InvestigationParity.Collect`, `PartySaveTests`, `LegacySaveMigrationTests`, `LegacySaveDirectoryMigrationTests`, `BestiaryTests`, `CaseEngineTests`, `CharGenTests`, `DowntimeTests`, `CampaignTests`, `TacticalGridTests`, `TacticalLoopTests`, `TurnOrderRulesTests`, `GameShellTests`, `ShellExceptionTests`, `ShellContentTests`, `ContentLintTests`, `IsoMathTests`, `AmmoDisplayLayoutTests`, `IsoRoomLayoutTests`, `EmberreachPlaythroughTests`, `PartyHubDriftTests`, `EmberreachMeterTests`, `GoldenTranscriptTests`, `AuditFixTests`, `HardeningTests`, `DefectFixTests`, `AuditRegressionTests`, `PlaytestFixTests`, `Audit3FixTests`, `WalkFixTests`, `ClickCleanupTests`, `ExplorePickDecisionTests`, `NpcDialogueMenuTests`, `NpcTokenColorTests`, `WipeRecoveryTests`, `TransitionGuardTests`, `QaPlaytestFixTests`, `FuzzHardeningTests`, `FuzzGameBugTests`, `AuditBatchFixTests`, `CombatAuditFixTests`, `UiActionGuardTests`, `DialogueCharacterStateTests`, `WiredSystemsTests`, `ForbiddenTermsTests`, `EnvVarRenameTests`, `ArrivalPersistenceTests`.

After step 0, architecture tests must be registered so `--filter Architecture` matches. Append them; do not reorder the 609.

### 8.4 Playtester screen contract

Interactive and auto-transcript output is whatever `PlayerScreen.Render` currently prints, including:

- Title actions: Start New Emberreach Campaign, Load Saved Game, Quick Tactical Skirmish.
- Chargen labels used by the golden walk: Keep the name Acolyte Vale, Lantern Archive, Archive Copyist, Case-Scribe, Roll characteristics, `{skill} and {talent}`, Roll wounds Lantern-Sparks and omen, Enforcer kit, Begin the Emberreach Arc.
- Case chrome: Discretion, SealLabel, Lantern-Sparks, Clues.
- Battle ASCII glyphs: `# H c , ! ·`.
- Battle auto AI step guard 32.
- `ApplyBattle` mapping, including `use_power:` and `end_sustain:` even though the text-shell UI omits Focus Power (B29 lives in Renderer; Playtester still applies a power action if `BattleView.Actions` lists one).
- Move actions pick the first `Reachable` tile.
- Power actions try the first living foe, then the first living ally.

### 8.5 Godot suite strategy lists

Emberreach (7): chargen kit and retinue; magister dialogue submenu; safe house return to study; loadout from case, hub, and grid; travel labels and resolved choices; tactical grid combat; cleared warehouse cannot retrigger.

Game2D (16): cold start title screen; chargen overlay and case choices; magister dialogue submenu; skill test reroll and resolved choices; save load v2 round trip; safe house hub save load v2 round trip; safe house and loadout overlays; pier nine warehouse isometric combat; disengage hotbar action; map layer exploration reachability; lantern-spark reroll survives drawer dismiss; safe house station close button; outcome drawer continue buttons stay unique; arrival banner survives drawer, tile, refresh, and save; dismissed arrival stays dismissed after fresh load; visible arrival survives fresh load.

Real-input walkthrough milestones and checks stay, including drawer click-through, defeat retry window, Focus Power cast on a Wick-Listener, exit-label pixel checks, hover plates, and layout / occlusion.

Odds-leak regex on suites stays `target\s+\d|\b\d+\s*%|\bodds\b|difficulty\s*[+\-−]?\d`.

### 8.6 Reflection seams that current tests rely on

These are current Harness behaviours. Keep them working, or keep the reflected names stable (Q4, Q5).

- `GameShellStateSnapshot` reads `GameShell._rng`, `_openDialogueNpc`, `_dialogueSceneId` (`FuzzSupport.cs:454-477`). `_rng` must keep `Calls` and `State`.
- `ShellUiHarness` reads `Shell._shell`, `_status`, `_error` (`ShellUiHarness.cs:20-42`).
- `AuditFixTests` calls non-public `TacticalLoop.ResolveTest` (`AuditFixTests.cs:184`).
- `DefectFixTests` looks up non-public `GameShell.StartBattle`.

### 8.7 Scripts and CI jobs that stay

Keep existing CI jobs: C# suite Ubuntu+Windows, golden transcript, Playtester fuzz 8×200 strict, Godot `-warnaserror`, Emberreach + Game2D playthroughs, real-input `--mode=all --fuzz-seeds=2 --fuzz-steps=36`.

`Run Playthrough Test.bat` still builds `VesperInquest.csproj` and runs both playthrough scenes headless.

Linux real-input still tees the Godot log, counts `ERROR:|SCRIPT ERROR|Unhandled exception|Failed to load script|ERR_CANT_OPEN`, and runs `update_real_input_report.cs`. Windows real-input still updates `report.json` inside the PowerShell runner.

Godot 4.8 Mono download hash in CI stays as currently pinned. Harness does not change that pin during step 0 except to add the two new commands.

### 8.8 Quirks that are not in the bug appendix but must stay

- Interactive `PlayerScreen` uses `Environment.NewLine`; golden output forces LF.
- Playtester `--seed` with a missing or unparsable value is ignored.
- `ApplyStrict` allows unavailable battle actions.
- Probe `KnownIssues` is empty.
- `prior_v1_gameshell_save.json` has no trailing newline.
- Game2D playthrough suite does not free children before quit; Emberreach suite does.
- Chargen helpers call `ChooseCase("take_bren_along")` directly after Begin.
- `Game2DUiHarness.Choose` auto-fights if the press enters Battle.
- Real-input fuzz coverage re-arms `ForcedRoll = 1` before each skill check.
- Hardening 250-game loop swallows nothing: any exception fails the test.
- Forbidden-term scan skips `tests/` on purpose.

---

## 9. Test hooks

### 9.1 Headless seams (no Godot)

| Seam | Use |
|---|---|
| `GameShell` constructor with temp `saveDirectory` | Isolate disk. Always delete the temp dir. |
| `ForcedRoll` / `ForcedTarget` | Pin case and dialogue outcomes. |
| `StubRng` / `SeqRng` | Pin Rules draws without a live LCG. |
| `IRng` injection into Powers / Sparks / Fracture / Corruption / Dice | Same. |
| `TacticalLoop.StartTacticalEncounter` + explicit roster | Combat unit tests. |
| `HeadlessWizard.Finish` | Shared chargen for probes and fuzz tests. |
| `PlayerScreen.Render` | Player-facing text without Godot. |
| `ActionGuard` | Stale / unavailable / apply. |
| `ValidatedActions` | ID-based skips. |
| `GameShellStateSnapshot` | Rejected actions leave state unchanged. |
| `VesperEnvironment` getter overload | Env tests without mutating the process, except the one real-environment probe that restores names. |
| `--differential-dump` | Stable JSON snapshot of sparks, save, and one attack. |
| `--list` / `--filter` | Select architecture tests in CI. |
| Parity fixtures | Frozen expected values. |
| Golden file + `--check-golden` | Byte identity of the seed 42 walk. |

Core tests never start Godot. Godot suites are a separate CI job.

### 9.2 Godot seams

| Seam | Use |
|---|---|
| `Shell.ForcedSeed` / `Game2D.SeedOverride` | Deterministic UI boots. |
| Harness `Press` / `ClickButton` | Drive real controls. |
| `Game2DUiHarness` scene methods | Playthrough without OS mouse. |
| `Game2DRealInputHarness` `PushInput` | Real hit-testing, hover, occlusion. |
| `ForceRoll` | Same pin as headless. |
| `ReadSaveJson` / `AssertSaveV2` | Save schema without parsing the whole game. |
| Headless display | CI default; screenshots optional. |

### 9.3 Key behaviours a QA lead should lock down

1. Golden bytes and `--check-golden` (INV-03, INV-04, INV-05).
2. `--list` still prints the 609 current names; `--filter` error rules (INV-06, INV-07).
3. Playtester pending-encounter and Safe House actions (INV-10, B16).
4. Hub Bren duty action in the Playtester (INV-11).
5. Fuzz 8×200 strict, seed formula, empty `KnownIssues` (INV-14, INV-16).
6. Env rename fallback (INV-17).
7. Stuck detector thresholds (INV-18).
8. Real-input CI seeds and modes (INV-19).
9. Godot strategy lists and seed 42 (INV-20).
10. B12, B13, B46 assertions unchanged (INV-21).
11. Battle auto-step guard 32 in Playtester (INV-22).
12. Core ↛ Godot, then folder DAG (INV-01, INV-24).
13. Ceiling after step 13 with no exemptions (INV-02).
14. Forbidden terms and retinue wording (INV-31).
15. Wipe recovery: Dead stay Dead; Hub gate; no Spark burn on wipe.
16. Two d100 mappings remain distinct; golden uses the shell path.
17. Game2D vs Shell differences stay visible in the two playthrough suites.
18. Arrival banner save / dismiss / fresh load.
19. Outcome drawer Close vs Continue uniqueness; Lantern-Spark reroll survives dismiss.
20. Real-input drawer click-through and defeat retry leave-button hide.

---

## 10. Open boundary questions

The blueprint is followed as written. These points are ambiguous. Each records the least invasive assumption used in this spec. None of them silently moves a file to another owner.

**Q1. `tools/` is missing from the §10 ownership table.**  
§11.1 assigns the new `tools/*` gate files to Harness. Assumption: `tools/` is Harness-owned from creation. No other agent writes there during the port.

**Q2. Splitting `FuzzSupport.cs` needs Godot compile includes.**  
`godot/VesperInquest.csproj` is Renderer-owned and today links only `FuzzSupport.cs`. Tests `.csproj` is Harness-owned. Ruling (Stage 3R Harness Q2, EX-23): `FuzzSupport.cs` stays the linked root; additional part files are compiled by adding `Compile Include` lines. Harness edits the Tests project. The Godot project edit is a one-file include change that Harness or Renderer lands in the same step as the split. Until that include exists, do not split `FuzzSupport.cs`.

**Q3. Blueprint §4 names `godot/Scripts/Harness/`, but §10 and the `.tscn` files use current paths.**  
Assumption: keep current paths (`godot/*.cs`, `godot/Scripts/*Suite.cs`). Moving files would require Renderer or scene edits and is not required for the port. `godot/Scripts/Harness/` stays unused unless a later stage moves files with scene updates.

**Q4. `GameShellStateSnapshot` reflects Session private fields.**  
Assumption: Session keeps instance fields named `_rng`, `_openDialogueNpc`, and `_dialogueSceneId`, and `_rng` keeps `Calls` and `State`, until Harness is given a public snapshot API. Adding that API would be a Session change and is out of scope here.

**Q5. `ShellUiHarness` reflects Renderer private fields.**  
Assumption: `Shell` keeps `_shell`, `_status`, and `_error` for the port. A public harness surface on `Shell` would be a Renderer change.

**Q6. CI files change owner at step 0.**  
Assumption: Harness step 0 may edit `.github/workflows/ci.yml` and `Run All Checks.bat` only to add the ceiling and architecture commands. After that edit those two files are Harness-owned. No other CI behaviour changes.

**Q7. New Input / Hud / Rng tests are listed without a migration step.**  
Assumption: Harness adds each file only after the depended subsystem has landed (Rng step 2, Hud step 10, Input step 11). They are Harness-owned. They assert blueprint §6 and §8 behaviour; they do not invent new rules.

**Q8. Architecture tests versus Harness calling every Core subsystem.**  
§2.13 allows Harness to depend on any Core subsystem under test. The diagram lists Catalog, Session, Input, Hud, Renderer. Assumption: tests may keep calling Dice, TacticalLoop, CaseEngine, SaveLoad, and the other current public APIs. The architecture test does not forbid Harness → Rules / Combat / Grid / Entities / Campaign / Persistence.

**Q9. `Playtester/Program.cs` split naming.**  
Top-level statements are not a type, so `{Stem}.Part2.cs` is awkward. Assumption: either `Program.Part2.cs` or `Program.AutoTranscript.cs` is acceptable if the CLI behaviour stays identical. Prefer keeping one entry point.

**Q10. Exemption list contents at step 0.**  
Assumption: the first exemption file lists every current `.cs` over 400 from blueprint §10, including files Harness does not own. Harness writes that list; other owners remove their paths when they split.

---

## 11. Implementation order for Harness

1. Step 0: add gate files, exemption list, architecture Core ↛ Godot test, CI and `Run All Checks.bat` commands. No test splits. Existing suites stay green.
2. After each Core extraction, keep tests compiling against facades. Do not refresh golden. Do not rename tests.
3. After Rng / Hud / Input land, add the matching Godot-free tests.
4. Step 13: split every Harness `.cs` still over 400, including Playtester and Godot suites. Empty the exemption list. Full CI, ceiling check with no exemptions.

Do not merge this spec as a code change. Stage 3 is documentation only.
