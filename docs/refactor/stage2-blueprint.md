# Vesper Inquest — Stage 2 subsystem decomposition blueprint

Doc-only design for the clean-room port of Vesper Inquest into subsystems. **Zero behaviour change.** Bugs, dual APIs, unused data, and RNG quirks listed in the Stage 1 audit stay exactly as they are. Later stages extract files; a still later stage may fix bugs.

This document is self-contained. A later agent that sees only this blueprint plus the existing code of its own subsystem can extract that subsystem without opening another agent's files.

**Source of truth for current behaviour:** `docs/refactor/stage1-audit.md` (Stage 1, commit `bbc0ef6` on `cursor/refactor-stage1-audit-defa`, game tree `61f7c47`). Citations below are `path:line` against that game tree. A small number of audit citations were re-checked against source; corrections are in §0.3.

Placeholder geometric tiles and tokens stay intentional. Art is out of scope.

Game terms used throughout: Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern's Wrath, Wound Severity, Volley, Sweep.

---

## 0. Mandate, constraints, and audit corrections

### 0.1 What this stage does

- Define an acyclic subsystem graph covering the whole live tree.
- Give each subsystem a single responsibility, public C# surface, owned state, and allowed dependencies.
- Assign every existing tracked text file, and every file the port will create, to exactly one owner.
- Set a 400 physical-line ceiling and the CI gates that enforce it.
- Specify how named RNG streams preserve the **current** draw order so the golden transcript and existing tests stay byte-identical.
- List every known bug that the port must preserve.
- Give a migration order that keeps `main` green.

### 0.2 What this stage does not do

- No code, test, data, or design-doc edits.
- No bug fixes, no unifying the two d100 mappings, no merging RNG streams, no implementing Lantern's Wrath.
- No refresh of `tests/golden/emberreach_seed42_cases3.txt`.

### 0.3 Audit facts confirmed or corrected

Confirmed against source (selected):

- Lantern's Wrath is enabled in `data/combat.json:59-62` and unread by C#. Damage dice do not explode (`TacticalLoopAttack.cs:239-240`).
- `combat.json` `tactical_actions` is unread by any C# file under `src/`.
- Shell investigation d100 is one draw: `GameShell.RollD100` → `_rng.Next(1, 101)` (`GameShell.cs:1203`). Dice / TurnOrder d100 is two draws (`Dice.cs:49`, `TacticalLoopTypes.cs:41`).
- Three power paths: `Powers.FocusPower` (`Powers.cs:184`), battle `UsePower` (`BattleController.cs:508-526`), tactical `use_power` (`TacticalLoopActions.cs:270-281`).
- Battle Focus Power subtracts wounds with no soak (`BattleController.cs:519-526`).
- `ApplyWounds` forks `state.RngState` for `critical_survive` (`TacticalLoopCombat.cs:225-227`); `ExecuteAction` later writes the action RNG back (`TacticalLoopActions.cs:312`).
- Last Wick Alive is undone by `SyncPositions` (`TacticalLoop.cs:370`); `AdvanceIfCurrentDown` / `NextLivingIndex` require `Wounds > 0` (`TacticalLoopTurns.cs:212`, `:225`).
- Play-path characteristic buy uses `bonus_per_advance` 5 (`Progression.cs:260-261`, `data/progression.json:47`); legacy `AdvanceCharacteristic` adds 10 (`Progression.cs:197`); tests pin +10 (`tests/VesperInquest.Tests/Program.cs:149-155`).
- Wipe recovery on leave-battle runs only when the return screen is Hub (`BattleController.cs:1041-1042`).
- Core has no Godot reference (`src/VesperInquest.Core/VesperInquest.Core.csproj`). Godot scripts compile in the global namespace.

Corrections (use these, not the audit wording):

1. **Playtester pending-encounter actions.** The audit cites `PlayerScreen.cs:282-285` for “Enter confrontation / Safe House”. Confirmed source: **Enter the confrontation** is added at `PlayerScreen.cs:263-267`. Lines `282-286` add Continue (only when there is no pending encounter), Inspect Loadout, Safe House, and Save Game.
2. **`ignore_armour`.** The audit says backlash JSON `ignore_armour: true` is never read. Confirmed: the key exists on Hollow Backlash rows in `data/perils.json`; no C# file under `src/` reads it. Backlash damage still goes through `MemberSnapshot.TakeDamage` with no armour (`Powers.cs:399-404`).
3. **Audit snapshot vs this branch.** Stage 1 audited `main` at `61f7c47`. This blueprint is based on `cursor/refactor-stage1-audit-defa` at `bbc0ef6`, which adds only `docs/refactor/stage1-audit.md`. Game code is the same tree.

No other audit fact used here was found to be wrong.

### 0.4 Language and build rules for the port

- Strict C#. Nullable enabled. No `dynamic`, no untyped bags as public API, no warning suppressions that hide real issues.
- Core stays BCL-only. `VesperInquest.Core` must never reference Godot.
- 0 warnings. Core already has `TreatWarningsAsErrors`. Godot and Playtester CI already pass `-warnaserror`.
- Keep the game's own unlicensed terms. Do not introduce licensed tabletop product names.
- Say **retinue**, never the other collective noun.
- No personal data, secrets, timezone or location strings, or telemetry in new code or docs. Save envelopes already stamp `DateTime.UtcNow` (`SaveLoadController.cs:91`); that timestamp is not used for rules and must stay as-is during the port.

---

## 1. Why the suggested nine subsystems were adjusted

The Stage 2 brief suggested nine subsystems. The live tree cannot be owned that way without cycles or mixed files:

| Suggested | Decision | Why |
|---|---|---|
| Pure headless rules engine | Keep as **Rules** | Matches the brief. |
| Isometric grid, projection, pathfinding, LOS/cover | Keep as **Grid** | Already mostly in Core (`IsoMath`, `TacticalGrid`, `IsoExploreMove`). |
| Combat and turn state machine | Keep as **Combat** | `TacticalLoop` + battle orchestration. |
| Entities, character sheet, inventory, and save/load | Split: **Entities** keeps sheet/inventory/chargen/progression; **Persistence** owns save/load | Save/load serializes combat, campaign, and session. If Entities owned save/load it would depend upward and cycle. |
| Campaign, case, and downtime | Keep as **Campaign** | |
| Input and UI focus router | Keep as **Input** | Must be testable without Godot. |
| HUD layout and text geometry | Keep as **Hud** | |
| Placeholder isometric renderer | Keep as **Renderer** | Includes the text-shell adapter `Shell.cs` as a second front end. |
| Headless deterministic test harness | Keep as **Harness** | Tests, Playtester, Godot suites. |
| *(added)* **Catalog** | New | Audit §2.3: `GameData` loads 20 catalogs; `GameShell` ctor loads seven more; `TacticalLoop` / `TacticalGrid` keep process-wide caches. One loader owner stops every subsystem from reading JSON. |
| *(added)* **Rng** | New | Brief item 5: one seeded model with named streams. Streams today live in GameShell, TacticalLoop, CharGen, Downtime, Bestiary. |
| *(added)* **Session** | New | Audit §6.4: five `GameShell` ↔ nested-controller cycles. Session is the composition root and the public `GameShell` facade. Controllers stop holding `GameShell`. |
| *(added)* **Persistence** | New | Envelope, checksum, v0/v1→v2 migration, slot IO. Depends on serializable snapshots; Session calls it. |
| *(added)* **Repo** | Ownership bucket, not a runtime subsystem | Design docs, CI, README, solution file. No parallel gameplay agent edits these during extraction except Harness, which owns CI gate updates. |

Runtime subsystems: **13**. Repo is a file-ownership bucket so nothing is unowned.

---

## 2. Subsystem catalog

Dependency rule: a subsystem may call only subsystems listed in its **May depend on** row. Same-assembly calls are still subsystem calls. Godot types stay inside Renderer, Hud (Godot chrome files), Input (camera node), and Harness (suites).

Public `GameShell` methods stay on Session so Godot, Playtester, and tests keep compiling. Internals move behind the interfaces below. During the port, existing public type names (`Dice`, `TacticalLoop`, `GameShell`, …) remain as facades that forward to the new types, so tests do not need a flag day.

### 2.1 Catalog

**Responsibility.** Load, clone, and validate every `data/*.json` catalog. Hand typed or `JsonElement` views to other subsystems. No rules math. No RNG draws.

**Owns.** All files under `data/`. Loaders: `GameData`, `ContentValidator`, `ShellContent`, `TurnOrderRules`, plus the load/validate halves currently inside `CharGen`, `Downtime`, `Bestiary`, `Campaign`, `TacticalLoop`, `TacticalGrid`, `IsoRoomCatalog`. Instance-scoped catalog objects. Process-wide static caches (`TacticalLoop._cached`, `TacticalGrid._cached`) are wrapped, not deleted, until a later bug-fix stage; during the port they must keep the same bind/load behaviour (`GameShell.cs:112`, `TacticalLoop.cs:44-47`, `TacticalGrid.cs:230`).

**May depend on.** Nothing in this graph.

**Public interface (target).**

```csharp
namespace VesperInquest.Core.Catalog;

public sealed class CatalogSet
{
    public GameData GameData { get; }
    public CharGenCatalog CharGen { get; }
    public DowntimeCatalog Downtime { get; }
    public BestiaryCatalog Bestiary { get; }
    public CampaignCatalog Campaign { get; }
    public TurnOrderCatalog TurnOrder { get; }
    public JsonElement TacticalMaps { get; }
    public ShellContent ShellContent { get; }
    public JsonElement IsoRooms { get; }
}

public static class CatalogLoader
{
    public static CatalogSet LoadFromDirectory(string dataDir);
}

public static class ContentValidator
{
    public static void ValidateDataDirectory(string dataDir);
}
```

Existing public loaders (`GameData.LoadFromDirectory`, `CharGen.LoadChargenData`, `TacticalLoop.LoadTurnOrder`, `TacticalGrid.LoadTacticalMaps`, `IsoRoomCatalog.Load`, …) remain as thin facades.

**Must preserve.** `GameData.LoadFromDirectory` still loads the 20 keys listed at `GameData.cs:30`. `combat.starting_wounds` is still validated (`GameData.cs:119-121`) and still unused to build characters. `combat.tactical_actions` and `lanterns_wrath` stay unread. LCG blocks in catalogs still validate against `Lcg` constants (`TacticalLoop.cs:239-244`) and execution still uses `Lcg.*`.

### 2.2 Rng

**Responsibility.** One seeded LCG model and named, explicit streams. Map inclusive ranges. Do not change draw counts.

**Owns.** `Lcg`, `IRng`, `RandomRng`, `TurnOrderRng`, `ShellLcg`, `CountingRandom`, downtime `LcgRng`, chargen LCG helpers. Stream state values that saves persist (`shell.rng_state` / legacy `rng_calls`, encounter `rng_state`).

**May depend on.** Catalog (only to read `modulus_mask` the way `TurnOrderRng` already does).

**Public interface (target).**

```csharp
namespace VesperInquest.Core.Rng;

public enum RngStreamId
{
    Shell,
    Encounter,
    InitiativeSide,
    Chargen,
    Downtime,
    BestiaryBudget,
    LegacyShellRandom, // CountingRandom / System.Random, old saves only
    InjectedRandom     // RandomRng; unseeded ctor uses time — keep
}

public interface IRng
{
    int RandInt(int minInclusive, int maxInclusive);
}

public interface INamedRng : IRng
{
    RngStreamId StreamId { get; }
    uint? LcgState { get; }
    int Calls { get; }
}

public static class Lcg
{
    public const uint Multiplier = 1664525;
    public const uint Increment = 1013904223;
    public const uint FnvOffset = 2166136261;
    public const uint FnvPrime = 16777619;
    public static uint LcgNext(uint state);
    public static uint Fnv1a32(string text);
    public static int RangeInclusive(uint state, int minInclusive, int maxInclusive);
}

public sealed class TurnOrderRng : INamedRng { /* current TacticalLoopTypes implementation */ }
public sealed class ShellLcg : INamedRng { /* current GameShell.ShellLcg; Next(min, maxExclusive) */ }
public sealed class CountingRandom : INamedRng { /* legacy saves */ }
public sealed class LcgRng : INamedRng { /* downtime */ }
public sealed class RandomRng : IRng { /* optional seed; unseeded uses time */ }
```

`IRng` stays in a Core namespace that existing tests already import. Do not replace `IRng` with a new shape that changes `RandInt`.

### 2.3 Rules

**Responsibility.** Pure headless rules: d100 roll-under, degrees of success and failure, hit locations, armour and Toughness soak, wound severity and crits, Volley and Sweep math, Hollow Ripples / Hollow Backlash, Lantern-Sparks spend/burn math, skill-test target assembly, Hollow-Taint, Fracture, conditions. No screen state. No Godot.

**Owns.** `Dice.ResolveTest` / `RollD100` / `CharacteristicBonus` / `RollDamage` (moved from `Dice.cs` while `IRng` stays in Rng), `SkillTests`, `TalentRules`, `Powers`, `Sparks`, `Conditions`, `Corruption`, `Fracture`, attack resolution currently in `TacticalLoopAttack.cs` and `TacticalLoopCombat.cs`.

**May depend on.** Catalog (including snapshot contracts), Rng. Rules must not depend on Entities behaviour, Combat, Session, Campaign, Persistence, or any UI subsystem.

**Public interface (target).** Keep current static entry points. Representative surface:

```csharp
namespace VesperInquest.Core.Rules;

public sealed record TestResult(
    int Roll, int Target, bool Success,
    bool CriticalSuccess = false, bool CriticalFailure = false,
    bool DramaticSuccess = false, bool DramaticFailure = false)
{
    public int Margin => Target - Roll;
    public int DegreesOfSuccess => Success ? Math.Max(0, (Target - Roll) / 10) : 0;
    public int DegreesOfFailure => !Success ? Math.Max(0, (Roll - Target) / 10) : 0;
}

public static class Dice
{
    public static int RollDie(IRng rng, int sides);
    public static int RollD100(IRng rng); // tens 0-9 + units 1-10
    public static int CharacteristicBonus(int value);
    public static TestResult ResolveTest(int roll, int target);
    public static TestResult RollTest(IRng rng, int target);
    public static int RollDamage(IRng rng, string expression);
}

public static class SkillTests
{
    public static int Target(MemberSnapshot character, string characteristic, string skillId,
        GameData data, int modifier = 0, int heat = 0, bool covert = false, int preparedBonus = 0);
}

public static class Powers
{
    public static FocusPowerResult FocusPower(IRng rng, MemberSnapshot character, string powerId,
        GameData data, string mode = "unrestrained", int overdriveBonus = 0, int modifier = 0,
        MemberSnapshot? target = null);
}

public static class Sparks
{
    public static SparksBurnResult BurnSparksToSurvive(MemberSnapshot character, GameData? data = null);
}

public static class CombatResolution
{
    public static string HitLocation(int d10);
    public static string ShiftHitLocation(string rolled, string chosen, int steps = 1);
    public static List<string> BurstHitLocations(string startingLocation, int hitCount);
    public static int JamThresholdFor(LoopCombatant combatant, string mode);
    // Soak / ApplyWounds / Wound Severity stay callable from Combat with the same RNG fork.
}
```

**Must preserve.** 01 always succeeds, 100 always fails (`Dice.cs:59-72`). Volley/Sweep extra hits use raw margin, not DoS (`TacticalLoopAttack.cs:95-98`). Weapon soak order: roll damage → soak → clamp to minimum → apply wounds (`TacticalLoopAttack.cs:236-243`). Lantern's Wrath stays unimplemented. Three damage pipelines stay distinct (weapon soak, backlash `TakeDamage`, battle power wound subtract, tactical `use_power` unsunk `ApplyWounds`).

### 2.4 Grid

**Responsibility.** Tactical grid occupancy, Dijkstra pathing, Bresenham LoS, cover, range bands, melee/gang geometry, opportunity geometry, blast/cone. Isometric projection and inverse pick. Exploration walkability and path. Exploration pick order (diamond interactable/actor, then upright silhouettes, then floor).

**Owns.** `TacticalGrid`, `IsoMath`, `IsoExploreMove`, `IsoRoomLayout` / `IsoRoomCatalog` view+pick (catalog JSON load moves to Catalog; room view build stays here), `ExplorePickDecider`.

**May depend on.** Catalog.

**Public interface (target).**

```csharp
namespace VesperInquest.Core.Grid;

public static class IsoMath
{
    public const float DefaultTileWidth = 64f;
    public const float DefaultTileHeight = 32f;
    public readonly record struct Point(float X, float Y);
    public static Point TileToScreen(int tileX, int tileY, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight);
    public static bool TryScreenToTile(float screenX, float screenY, int width, int height,
        out int tileX, out int tileY, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight);
    public static Point ClampCamera(Point camera, float zoom, float viewWidth, float viewHeight,
        int boardWidth, int boardHeight, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight, float padding = 48f);
}

public static class TacticalGrid
{
    public static bool HasLineOfSight(TacticalBoard board, int x0, int y0, int x1, int y1, JsonElement? catalog = null);
    public static CoverResult EvaluateCover(TacticalBoard board, GridUnit attacker, GridUnit defender, JsonElement? catalog = null);
    public static RangedShotContext EvaluateRangedShot(TacticalBoard board, string attackerId, string defenderId, JsonElement? catalog = null);
    public static MeleeEngagementContext EvaluateMeleeEngagement(TacticalBoard board, string attackerId, string defenderId, JsonElement? catalog = null);
}

public static class IsoRoomCatalog
{
    public static IsoRoomPick? PickExplore(float screenX, float screenY, IsoRoomView view);
}

public static class ExplorePickDecider
{
    public static ExplorePickDecision Decide(IsoRoomView view, IsoRoomPick pick, IsoRoomActor? walker, bool hasActions, bool isWalking);
}
```

**Must preserve.** Projection centre `((x-y)*halfW, (x+y)*halfH)`, default tile 64×32 (`IsoMath.cs:14-18`). Inverse + 3×3 diamond pick (`IsoMath.cs:55-84`). LoS ignores endpoints; units do not block LoS (`TacticalGrid.cs:643-654`). Cover: defender tile + three front-arc neighbours (`TacticalGrid.cs:666-698`). Bren anchor special cases (`IsoRoomLayout.cs:551-554`).

### 2.5 Entities

**Responsibility.** Character sheet, retinue roster, inventory and per-location armour, chargen, progression, bestiary templates as combatant sources. Member state mutations that are not a tactical encounter.

**Owns.** `Party` / `MemberSnapshot` / `RetinueParty`, `Equipment`, `CharGen`, `Progression`, `Bestiary`, `CharGenController`, `LoadoutController`, `ProgressionController`. Controllers become standalone types that receive snapshots and catalogs; they do not hold `GameShell`.

**May depend on.** Catalog, Rng, Rules.

**Public interface (target).**

```csharp
namespace VesperInquest.Core.Entities;

public sealed class MemberSnapshot
{
    public DamageOutcome TakeDamage(int amount); // already-soaked damage; no talent / Last Wick / injury table
    public bool Dead { get; }
    public bool Incapacitated { get; }
}

public static class Party
{
    public const int AssistBonusPer = 10;
    public const int AssistCap = 2;
    public const int AssistBonusMax = 20;
    public static AssistTestResult ResolveAssistedTest(int leadTarget, int roll, object? qualifiedAssistants = null, int modifier = 0);
}

public static class CharGen { /* current public wizard API */ }
public static class Progression
{
    public static bool AdvanceCharacteristic(GameData data, MemberSnapshot character, string characteristicId); // +10
    public static bool BuyCharacteristicAdvance(/* ... */); // +5 from progression.json
}
public static class Equipment { public static readonly string[] HitLocations = ["head", "right_arm", "left_arm", "body", "right_leg", "left_leg"]; }
public static class Bestiary { /* current public API */ }
```

**Must preserve.** Assist cap 2 (`Party.cs:354-356`). `LightlyWounded` hardcodes critical `< 5` (`Party.cs:69`). Dual advance APIs. Chargen wounds from `chargen.json`, not `combat.starting_wounds`. Bestiary budget LCG stays its own stream.

### 2.6 Combat

**Responsibility.** Encounter state, initiative, turn order, action economy, reactions, AI, Volley/Sweep application, encounter serialize/deserialize. Battle session glue currently in `BattleController` that talks to the grid and `TacticalLoop`. Does not own Hub wipe UX (Session) except the flags Session already reads.

**Owns.** `TacticalLoop` partials except attack/combat resolution moved to Rules, `TacticalLoopTypes` except `TurnOrderRng` moved to Rng, `TacticalLoopResults`, `BattleController` (no longer nested; no `_host`), `BattleTargetClick`.

**May depend on.** Catalog, Rng, Rules, Grid, Entities.

**Public interface (target).**

```csharp
namespace VesperInquest.Core.Combat;

public static class TacticalLoop
{
    public static TacticalEncounterState StartTacticalEncounter(
        string mapId, IEnumerable<JsonElement> combatants, int seed,
        TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null);
    public static ActionResult ExecuteAction(TacticalEncounterState state, string actionId, /* current args */);
    public static AttackResult ResolveAttack(/* current args */);
    public static string SerializeEncounter(TacticalEncounterState state);
    public static TacticalEncounterState DeserializeEncounter(string json, TurnOrderCatalog catalog, JsonElement maps, string dataDir);
}

public sealed class BattleSession
{
    public TacticalEncounterState? Encounter { get; }
    public bool PendingWipeRecovery { get; }
    public IReadOnlyList<string> WipeFighterIds { get; }
    public BattleView BuildView();
    public bool ExecutePlayerAction(/* ... */);
    public bool StepAi();
    public bool StepAiUntilPlayer();
    public void RecordWipeIfNeeded(RetinueParty party);
}
```

**Must preserve.** Encounter seed mix `(seed XOR FNV1a(mapId))` (`TacticalLoop.cs:337-340`). Battle seed `Seed + chapter + battleSerial` (`BattleController.cs:1148`). Initiative side stream does not advance encounter state (`TacticalLoop.cs:466-473`). `ExecuteAction` builds RNG from `state.RngState` then writes it back, then `SyncPositions` (`TacticalLoopActions.cs:202`, `:312-313`). `ResolveAttack` still does not write `state.RngState` itself. Pending reaction blocks other actions (`BattleController.cs:1089`). Game2D tile-click interpretation stays in Renderer; Shell still sends every tile to `ClickTile`.

### 2.7 Campaign

**Responsibility.** Case graph, choices, pending reroll, pending encounter, clues/flags. Emberreach chapter runner, endings, hub attach. Safe House downtime. Investigation / requisition model.

**Owns.** `CaseEngine`, `Campaign`, `Downtime`, `Investigation`.

**May depend on.** Catalog, Rng, Rules, Entities.

**Public interface (target).** Keep current static APIs: `CaseEngine.StartCase`, `GetAvailableChoices`, `Campaign.StartCampaign`, `ApplyCampaignChoice`, `Downtime.CreateHub`, `Investigation` types.

**Must preserve.** `GetAvailableChoices` returns `[]` while `PendingEncounter` is set (`CaseEngine.cs:526-529`). Downtime meter LCG stays on the Downtime stream. Case view still copies hub Heat (`GameShell.cs:269`) — that copy lives in Session, which calls Campaign.

### 2.8 Persistence

**Responsibility.** v2 envelope, checksum, v0/v1→v2 migration, slot IO, one-time save-directory copy. Assemble and restore payloads. Does not decide screens except by returning saved fields for Session to remap.

**Owns.** `SaveLoad`, `LegacySaveDirectoryMigration`, `SaveLoadController` (standalone; no `_host`).

**May depend on.** Catalog, Entities, Combat (encounter serialize), Campaign (export/import). Must not depend on Session. Session passes a `SessionSaveBlob` in and applies the restored blob.

**Public interface (target).**

```csharp
namespace VesperInquest.Core.Persistence;

public sealed class SessionSaveBlob
{
    public string ShellScreen { get; init; } = "";
    public int Seed { get; init; }
    public uint? ShellRngState { get; init; }
    public int? ShellRngCalls { get; init; }
    public string? EncounterJson { get; init; }
    public IReadOnlyList<string> WipeFighterIds { get; init; } = [];
    public bool PendingWipeRecovery { get; init; }
    // remaining current shell keys unchanged
}

public static class SaveLoad
{
    public static Dictionary<string, object?> SerializeSave(/* current args */);
    public static Dictionary<string, object?> SaveSlot(string directory, string slotName, Dictionary<string, object?> envelope);
}

public sealed class SaveLoadSession
{
    public bool SaveGame(string slotName, SessionSaveBlob blob, /* party, campaign */);
    public LoadResult LoadGame(string slotName);
    public List<string> ListSaveSlots();
}
```

**Must preserve.** Double encounter deserialize on load (`SaveLoadController.cs:175-178` and `:440-447`). Screen remap heuristics (`:455-481`). Failed load rollback. Catalog validation may unequip gear with notices. `DateTime.UtcNow` stamp. Legacy `encounter_log` mining. `tests/prior_v1_gameshell_save.json`.

### 2.9 Session

**Responsibility.** Headless campaign controller and public facade. Screen and phase transitions. Wipe recovery, Lantern-Spark survival UX, Bren duty, arrival banner, dialogue orchestration, investigation rolls on the shell stream. Composition root: constructs Catalog, Rng streams, and the other Core subsystems.

**Owns.** `GameShell` public API, `GameShellSystems`, `GameShellViews`, `ShellTransitions`, `ShellRuleException`. Nested controllers are gone; Session holds `BattleSession`, chargen/loadout/progression/saveload session objects.

**May depend on.** Catalog, Rng, Rules, Grid, Entities, Combat, Campaign, Persistence. Must not depend on Hud, Input, Renderer, or Harness.

**Public interface.** The current `GameShell` public surface stays, including:

```csharp
public sealed class GameShell
{
    public GameShell(string? dataDir = null, int seed = 42, string? saveDirectory = null);
    public ShellScreen Screen { get; }
    public RetinueParty? Party { get; }
    public CampaignRunState? CampaignState { get; }
    public TacticalEncounterState? Encounter { get; }
    public int? ForcedRoll { get; set; }
    public int? ForcedTarget { get; set; }
    public TitleView Title();
    public CharGenView CharGenScreen();
    public HubView Hub();
    public CaseView Case();
    public BattleView Battle();
    public bool ChooseCase(string choiceId);
    public bool Attack(string? targetId = null);
    public bool UsePower(string? powerId = null, string? targetId = null);
    public void OpenHub();
    public bool SaveGame(string slotName = "emberreach", bool overwrite = true);
    public bool LoadGame(string slotName = "emberreach");
    // remaining current public methods unchanged
}
```

**Must preserve.** Shell `RollD100` one draw. `ForcedRoll` / `ForcedTarget`. Case reroll decrements leader `SparksCurrent` directly (`GameShell.cs:1152-1157`). `OpenHub` always recovers then offers Sparks (`GameShell.cs:908-916`). Dead stay Dead (`GameShell.cs:929-947`). Wipe recovery Hub gate. `SyncPartySeals` (`GameShell.cs:1243-1251`). In-battle Focus Power uses shell RNG and mode `"unrestrained"` (`BattleController.cs:508`).

### 2.10 Hud

**Responsibility.** HUD layout and text geometry. Godot-free measurement and placement math in Core. Godot chrome nodes that draw combat/exploration HUD, buttons, and labels.

**Owns.** Core: `IsoLabelLayout`, `AmmoDisplayLayout`, `IsoBoardView`. Godot: `CombatHud2D`, `ExplorationHud2D`, `ButtonStyles`, `Game2DWidgets`.

**May depend on.** Catalog (view DTOs and snapshot contracts), Grid (projection for label rects). Godot Hud files may use Godot types. Core Hud files must not. Hud must not depend on Session.

**Public interface (Godot-free).**

```csharp
namespace VesperInquest.Core.Hud;

public interface ITextMeasurer
{
    float MeasureWidth(string text, int fontSize);
    float LineHeight(int fontSize);
}

public sealed class EstimateTextMeasurer : ITextMeasurer
{
    // current IsoLabelLayout.EstimateTextWidth: Math.Max(24f, text.Length * size * 0.62f + 4f)
    public float MeasureWidth(string text, int fontSize);
    public float LineHeight(int fontSize);
}

public static class IsoLabelLayout
{
    public static float EstimateTextWidth(string text, int size);
    public static IReadOnlyList<IsoScreenRect> TokenLabelRects(IsoRoomActor actor, Func<string, int, float>? measure = null);
}

public static class AmmoDisplayLayout
{
    public static AmmoDisplay Layout(int ammo, int clip);
}

public static class IsoBoardView
{
    public static IsoBoardViewModel FromBattle(BattleView view, /* current args */);
}

public readonly record struct TextFitResult(bool Fits, int VisibleLines, float UsedWidth, float UsedHeight);

public static class TextFit
{
    public static TextFitResult Measure(string text, int fontSize, float maxWidth, int maxLines, ITextMeasurer measurer);
}
```

**Must preserve.** Estimate width formula (`IsoLabelLayout.cs:25-26`). Ammo pip layout. Game2D hotbar filter and **Overwatch** rename (`CombatHud2D.cs:423-452`). Explore top-bar `AutowrapMode.Off` (`ExplorationHud2D.cs:83-86`). Outcome drawer click-through (`ExplorationHud2D.cs:224-231`).

### 2.11 Input

**Responsibility.** UI input and focus routing without Godot: who receives a click, modal/tooltip capture, HUD vs map, screen-to-tile picking at arbitrary zoom and pan. Godot camera node stays here because it is input+clamp, not drawing.

**Owns.** New Core files listed in §11.12. Godot: `IsoCamera2D`.

**May depend on.** Catalog (view DTOs), Grid, Hud (hit rects / text plates). Must not depend on Session behaviour or Renderer.

**Public interface (Godot-free).** See §8.

### 2.12 Renderer

**Responsibility.** Placeholder isometric drawing, token/prop nodes, Game2D lifecycle, text-shell adapter. Translates Godot events into Input calls and paints Hud/Grid views. Does not own rules.

**Owns.** `Game2D` partials, boards, tokens, props, `Shell.cs`, scenes, `project.godot`, Godot csproj.

**May depend on.** Session, Input, Hud, Grid. May reference Core. Must not be referenced by Core.

**Must preserve.** Game2D vs Shell battle/power/fielding differences (`Shell.cs:720-735` omits `use_power`; Game2D exposes Focus Power). Game2D tile clicks interpret foe / reachable / disengage (`Game2DCombat.cs:124-154`). Explore walk speed `delta * 6f` (`Game2DExploration.cs:545`). `_Process` AI step (`Game2D.cs:218-224`) and RenderBattle guard of 32 (`Game2DCombat.cs:223-228`). Dead `RenderCase` stays uncalled (`Game2DScreens.cs:282`, `Game2D.cs:407-422`). Condition labels hardcoded in `Game2DCombat.UnitStatus` (`Game2DCombat.cs:14-29`).

### 2.13 Harness

**Responsibility.** Headless deterministic tests, Playtester CLI, golden transcript, fuzz, Godot playthrough and real-input suites. Architecture and line-ceiling gates.

**Owns.** `tests/`, `src/VesperInquest.Playtester/`, Godot suites and harnesses, playtest scripts.

**May depend on.** Session and any Core subsystem under test. Godot suites may drive Renderer. Harness must not be referenced by Core.

**Must preserve.** Golden file byte-for-byte. `--check-golden`. Fuzz seed 42, 8×200 strict. Custom console runner (`--list`, `--filter`). Playtester still adds Enter the confrontation / Safe House when the case choice list is empty.

### 2.14 Repo (ownership bucket)

Design docs, CI workflow, solution, README, launch scripts. Extraction agents do not edit these except Harness when adding CI steps. Stage 2 adds only this blueprint.

---

## 3. Dependency diagram (acyclic)

Edges point from depender to dependency. Every edge goes downward in the rank list. There is no path back up, so the graph is a DAG.

Rank (low to high): Catalog → Rng → Rules → Grid → Entities → Combat → Campaign → Persistence → Session → Hud → Input → Renderer → Harness.

```mermaid
flowchart BT
  Catalog[Catalog]
  Rng[Rng]
  Rules[Rules]
  Grid[Grid]
  Entities[Entities]
  Combat[Combat]
  Campaign[Campaign]
  Persistence[Persistence]
  Session[Session]
  Hud[Hud]
  Input[Input]
  Renderer[Renderer]
  Harness[Harness]

  Rng --> Catalog
  Rules --> Catalog
  Rules --> Rng
  Grid --> Catalog
  Entities --> Catalog
  Entities --> Rng
  Entities --> Rules
  Combat --> Catalog
  Combat --> Rng
  Combat --> Rules
  Combat --> Grid
  Combat --> Entities
  Campaign --> Catalog
  Campaign --> Rng
  Campaign --> Rules
  Campaign --> Entities
  Persistence --> Catalog
  Persistence --> Entities
  Persistence --> Combat
  Persistence --> Campaign
  Session --> Catalog
  Session --> Rng
  Session --> Rules
  Session --> Grid
  Session --> Entities
  Session --> Combat
  Session --> Campaign
  Session --> Persistence
  Hud --> Catalog
  Hud --> Grid
  Input --> Catalog
  Input --> Grid
  Input --> Hud
  Renderer --> Catalog
  Renderer --> Session
  Renderer --> Input
  Renderer --> Hud
  Renderer --> Grid
  Harness --> Catalog
  Harness --> Session
  Harness --> Input
  Harness --> Hud
  Harness --> Renderer
```

**Cycle break (mandatory).** Shared snapshot and view types (`MemberSnapshot`, `RetinueParty`, `LoopCombatant` field bags, `GameData`, `ShellScreen`, `BattleView`, `CaseView`, …) live in Catalog contracts under `src/VesperInquest.Core/Catalog/Contracts/`. Rules reads those contracts and does not call Entities behaviour. Hud and Input read view DTOs from Catalog, not from Session. Session still builds the views.

**Harness → Renderer** exists only for Godot suites. Core tests depend on Session.

Every edge points to a lower rank:

| From | To |
|---|---|
| Rng | Catalog |
| Rules | Catalog, Rng |
| Grid | Catalog |
| Entities | Catalog, Rng, Rules |
| Combat | Catalog, Rng, Rules, Grid, Entities |
| Campaign | Catalog, Rng, Rules, Entities |
| Persistence | Catalog, Entities, Combat, Campaign |
| Session | Catalog, Rng, Rules, Grid, Entities, Combat, Campaign, Persistence |
| Hud | Catalog, Grid |
| Input | Catalog, Grid, Hud |
| Renderer | Catalog, Session, Input, Hud, Grid |
| Harness | Catalog, Session, Input, Hud, Renderer (suites) |

Topological order exists. **The graph is acyclic.**

Forbidden references (architecture test):

- Any Core subsystem → Godot, Playtester, tests, Renderer, Hud Godot files, Input Godot camera.
- Catalog → anything else in this graph.
- Rules → Entities behaviour, Combat, Session, Campaign, Persistence, UI.
- Grid → Combat, Session, UI.
- Entities → Combat, Campaign, Session, Persistence.
- Combat → Campaign, Session, Persistence, UI.
- Campaign → Combat, Session, Persistence, UI.
- Persistence → Session, UI.
- Session → Hud, Input, Renderer, Harness.
- Hud → Input, Renderer, Combat behaviour.
- Input → Renderer.
- Renderer → Harness.

---

## 4. Folder and namespace layout

Keep one Core assembly during the port so Godot and tests keep a single `ProjectReference`. Folders and namespaces enforce ownership. A later stage may split assemblies; this stage does not require that.

| Subsystem | Target folder | Namespace |
|---|---|---|
| Catalog | `src/VesperInquest.Core/Catalog/` | `VesperInquest.Core.Catalog` |
| Catalog contracts | `src/VesperInquest.Core/Catalog/Contracts/` | `VesperInquest.Core` (keep current type names) |
| Rng | `src/VesperInquest.Core/Rng/` | `VesperInquest.Core.Rng` |
| Rules | `src/VesperInquest.Core/Rules/` | `VesperInquest.Core.Rules` |
| Grid | `src/VesperInquest.Core/Grid/` | `VesperInquest.Core.Grid` |
| Entities | `src/VesperInquest.Core/Entities/` | `VesperInquest.Core.Entities` |
| Combat | `src/VesperInquest.Core/Combat/` | `VesperInquest.Core.Combat` |
| Campaign | `src/VesperInquest.Core/Campaign/` | `VesperInquest.Core.Campaign` |
| Persistence | `src/VesperInquest.Core/Persistence/` | `VesperInquest.Core.Persistence` |
| Session | `src/VesperInquest.Core/Session/` | `VesperInquest.Core` (`GameShell` stays) |
| Hud Core | `src/VesperInquest.Core/Hud/` | `VesperInquest.Core.Hud` |
| Input Core | `src/VesperInquest.Core/Input/` | `VesperInquest.Core.Input` |
| Hud Godot | `godot/Scripts/Hud/` | global (Godot nodes) |
| Input Godot | `godot/Scripts/Input/` | global |
| Renderer | `godot/Scripts/Renderer/` | global |
| Harness | `tests/`, `src/VesperInquest.Playtester/`, `godot/Scripts/Harness/` | existing |

During the port, existing public types may keep `namespace VesperInquest.Core` via facades so tests compile. New files use the namespaces above. Architecture tests key off **folder**, not namespace, until facades are retired.

Godot node scripts stay in the global namespace. Changing that would break `.tscn` bindings and is not required for the port.

---

## 5. Line-count ceiling and CI enforcement

**Hard ceiling: 400 physical lines per source file**, including tests. Physical lines = `wc -l` (code + comments + blanks).

Applies to: `*.cs`, `*.sh`, `*.ps1`, `*.bat`.

Does not apply to: `data/*.json`, `tests/*parity_fixtures.json`, `tests/golden/*.txt`, `tests/prior_v1_gameshell_save.json`, Markdown, `.tscn`, `.csproj`, `.json` catalogs. Splitting those would change frozen expected values or data format. The golden transcript must remain byte-identical.

Until a subsystem is extracted, its current files may still exceed 400. The extracting agent must leave every file it owns at ≤ 400 before that step merges. After the last extraction step, every `.cs` file in the repo is ≤ 400.

### 5.1 Check script (created by Harness in migration step 0)

`tools/check_source_line_ceiling.cs` — a file-based `dotnet run` program, no extra packages:

- Walk `src/`, `godot/`, `tests/`, `tools/`.
- Skip `bin/`, `obj/`, `.godot/`, `local-feed/`.
- Fail if any `.cs` / `.sh` / `.ps1` / `.bat` has more than 400 lines, except files listed in `tools/line_ceiling_exemptions.txt`.
- During migration, exemptions list current oversized files. Each extraction step removes the files it split. The last step deletes the exemption file or leaves it empty.
- Exit non-zero on any violation.

### 5.2 Architecture test (created by Harness in migration step 0)

`tests/VesperInquest.Tests/Architecture/ArchitectureTests.cs` (and splits if needed, each ≤ 400):

- Fail if `VesperInquest.Core` references Godot.
- Fail if a Core folder references a forbidden folder (table in §3).
- Fail if a file under a subsystem folder is edited in a way that `using`s another subsystem's internal namespace except allowed edges. Until folders exist, the test only checks Core ↛ Godot.
- Fail on cycles in the declared subsystem graph (the graph is data in `tools/subsystem_graph.json`, owned by Harness).

### 5.3 CI wiring (Harness)

Add to `.github/workflows/ci.yml` job `dotnet`, after restore/build:

```
dotnet run tools/check_source_line_ceiling.cs
dotnet run --project tests/VesperInquest.Tests -- --filter Architecture
```

Keep existing jobs: C# suite Ubuntu+Windows, golden transcript, Playtester fuzz 8×200 strict, Godot `-warnaserror`, Emberreach + Game2D playthroughs, real-input `--mode=all --fuzz-seeds=2 --fuzz-steps=36`.

`Run All Checks.bat` gains the line-ceiling and architecture steps in the same Harness change.

---

## 6. Determinism: named streams and current draw order

Headless seeded play of `GameShell` + `TacticalLoop` is deterministic if the same code paths run (audit §3.4). The port must not change d100 mapping, merge streams, or “fix” the `ApplyWounds` fork.

### 6.1 LCG

```
state = 1664525 * state + 1013904223   // uint overflow, mod 2^32
inclusive map: min + ((state * span) >> 32)
```

`TurnOrderRng.RandInt` advances **then** maps (`TacticalLoopTypes.cs:34-38`). `ShellLcg.Next` does the same, with exclusive max (`GameShell.cs:1656-1661`).

### 6.2 Named streams (do not merge)

| Stream id | Current type | Seed / advance | Consumers | Persist |
|---|---|---|---|---|
| `Shell` | `ShellLcg` | ctor seed; `shell.rng_state` | Case tests (`RollD100` **one** draw `Next(1,101)`), follow-lead, requisition, **in-battle Focus Power** via `MakeShellRng()` | yes |
| `LegacyShellRandom` | `CountingRandom` = `System.Random` | `rng_calls` skip | Old saves only | `rng_calls` |
| `Encounter` | `TurnOrderRng` | `MixSeed(seed, mapId)`; battle uses `Seed + chapter + battleSerial` | Initiative, attacks, reactions, hazards, conditions, AI | encounter `rng_state` |
| `InitiativeSide` | `TurnOrderRng(MixSeed(seed, mapId:id:read_the_room))` | does not advance Encounter | `read_the_room` / reroll initiative; **three** side `Die` calls, keep the third (`TacticalLoop.cs:468-473`) | no |
| `Chargen` | FNV + LCG from `chargen.json` | `Seed + offset` / draft roll seed | Acolyte generation | draft as today |
| `Downtime` | `LcgRng` | hub/cycle seed | Rumors, meters | as today |
| `BestiaryBudget` | local LCG | faction/budget/seed | Roster build; shell battles use fixed adversary ids | as today |
| `InjectedRandom` | `RandomRng` | optional seed; unseeded uses time | Powers/Sparks/Fracture/Corruption when callers inject it. Shell injects `ShellRng` instead | no |
| Fuzz picker | `new Random(seed)` | seed | Chooses which action to try; game RNG remains seeded | no |

### 6.3 Two d100 mappings (keep both)

- Dice / TurnOrder / Powers / Downtime / Fracture / Corruption: `RandInt(0,9)*10 + RandInt(1,10)` → two inclusive draws.
- Shell investigation / case tests: one `Next(1, 101)`.
- Same seed does **not** produce the same percentile on both paths. Golden transcript uses the shell path for case tests.

### 6.4 Draw-order locks the port must keep

1. `ExecuteAction` constructs `TurnOrderRng(state.RngState)` at `TacticalLoopActions.cs:202` and writes `rng.State` back at `:312`.
2. Mid-attack `ApplyWounds` constructs a **new** `TurnOrderRng(state.RngState)` for `critical_survive` (`TacticalLoopCombat.cs:225-227`) **before** the action writes back. The survive roll uses the **pre-action** state. Then `ExecuteAction` overwrites `state.RngState` with the action rng, discarding the survive-roll advance.
3. The same fork happens if `BeginTurn` ticks call `ApplyWounds` before `BeginTurn` writes state (`TacticalLoopTurns.cs:113-121`).
4. `ResolveAttack` does not write `state.RngState`. Callers that forget to copy `rng.State` replay dice. Tests that advance state by one throwaway step (`WiredSystemsTests.cs:531-532`) stay as they are.
5. Attack draw order after a non-evaded hit: separate d10 location (`TacticalLoopAttack.cs:217-220`), then damage dice (`:239-240`). Jam is checked on the natural d100 before hit/miss (`:87-92`).
6. Reaction d100 uses the same encounter RNG passed into `ResolveAttack`. Extra dodge talent may roll a second d100 (`TacticalLoopReactions.cs:30-37`).
7. Initiative: lexicographical unit id order; optional talent reroll uses the side stream only.
8. Battle Focus Power draws from the **Shell** stream, not Encounter (`BattleController.cs:508`).
9. Tactical `use_power` draws WP d100 then `1d10` from Encounter (`TacticalLoopActions.cs:274-279`).

### 6.5 How the port preserves order

- Wrap existing types; do not replace the LCG or the range map.
- Named stream objects are facades over the current types. `RngStreamId.Shell.RollD100Shell()` calls `Next(1,101)`. `RngStreamId.Encounter.RollD100Dice()` calls two `RandInt`s.
- Do not route battle Focus Power onto Encounter.
- Do not make `ApplyWounds` use the action RNG.
- Do not make `ResolveAttack` write `state.RngState`.
- Golden, parity fixtures, and `--check-golden` are the byte-identity gate after every step.

---

## 7. Zero behaviour change

Every extraction is a move. Public method names, return values, exception codes, log strings, HUD labels, and RNG draws stay the same.

Forbidden during the port:

- Implementing Lantern's Wrath or `combat.tactical_actions`.
- Unifying d100 mappings or power paths.
- Making Battle Focus Power apply soak, location, or the crit pool.
- Changing +5 vs +10 advances.
- Making `SyncPositions` honour Last Wick.
- Making `critical_survive` use the post-attack RNG.
- Recovering a wipe on the Case screen.
- Routing case reroll through `Sparks.SpendSparks`.
- Calling `RenderCase`.
- Adding `use_power` to the text-shell battle action list.
- Refreshing the golden transcript.

Allowed:

- File moves, splits, and facades.
- New architecture tests and Godot-free Input/Hud tests that assert **current** behaviour.
- Instance-scoped catalog wrappers that still call `BindDataDirectory` the same way.

---

## 8. Godot-free testable interfaces

These live in Core (`Input` and `Hud`). Tests construct them with plain floats and view DTOs. No Godot runtime.

### 8.1 Viewport transform (zoom and pan)

Godot currently picks with `GetGlobalTransformWithCanvas().AffineInverse()` (`TacticalBoard2D.cs:57-61`, `Game2D.PointerWorld` `Game2D.cs:464-468`). Stretch mode is `canvas_items` / aspect `keep` (`project.godot`). Camera zoom is `[0.55, 1.85]` (`IsoCamera2D.cs:7-8`).

```csharp
namespace VesperInquest.Core.Input;

public readonly record struct ScreenPoint(float X, float Y);
public readonly record struct WorldPoint(float X, float Y);

public readonly record struct ViewportTransform(
    float CameraX,
    float CameraY,
    float Zoom,
    float ViewportWidth,
    float ViewportHeight,
    float StretchScaleX,
    float StretchScaleY,
    float StretchOffsetX,
    float StretchOffsetY)
{
    public WorldPoint ScreenToWorld(ScreenPoint screen);
    public ScreenPoint WorldToScreen(WorldPoint world);
}

public static class IsoPicker
{
    public static bool TryPickCombatTile(
        ScreenPoint screen, ViewportTransform view, int boardWidth, int boardHeight,
        out int tileX, out int tileY);

    public static IsoRoomPick? PickExplore(
        ScreenPoint screen, ViewportTransform view, IsoRoomView room);
}
```

`TryPickCombatTile` converts screen → world with the viewport transform, then calls `IsoMath.TryScreenToTile`. Tests cover zoom 0.55, 1.0, 1.85, pan offsets, and stretch scale ≠ 1.

Exploration pick keeps current order: diamond interactable/actor first, then upright silhouettes, then floor (`IsoRoomLayout.cs:211+`).

### 8.2 Focus router (no HUD click-through, modal and tooltip capture)

```csharp
namespace VesperInquest.Core.Input;

public enum PointerTargetKind { None, HudControl, Modal, Tooltip, Map, Overlay }

public readonly record struct HitRect(float X, float Y, float Width, float Height, bool BlocksPointer, int Layer);

public sealed class FocusSnapshot
{
    public ShellScreen Screen { get; init; }
    public bool TransitionModalVisible { get; init; }
    public bool ReactionModalVisible { get; init; }
    public bool SparksPromptVisible { get; init; }
    public bool DialogueOpen { get; init; }
    public bool TooltipVisible { get; init; }
    public bool ExplorePopupVisible { get; init; }
    public IReadOnlyList<HitRect> HudRects { get; init; } = [];
    public IReadOnlyList<HitRect> ModalRects { get; init; } = [];
    public IReadOnlyList<HitRect> TooltipRects { get; init; } = [];
}

public readonly record struct PointerRoute(
    PointerTargetKind Kind,
    bool MapClickAllowed,
    string? BlockingControlId);

public static class FocusRouter
{
    public static PointerRoute RouteClick(ScreenPoint screen, FocusSnapshot snapshot);
    public static bool MapClickBlocked(FocusSnapshot snapshot, ScreenPoint viewCentre, float viewWidth, float viewHeight);
}
```

Current rules the router must reproduce:

- Layer stack: background −1; combat HUD 0; narrative overlay 10 (12 for sparks, `Game2DScreens.cs:411-418`); exploration HUD 11 (`ExplorationHud2D.cs:65`).
- Explore HUD root `MouseFilter.Ignore`; notice Ignore except Dismiss; outcome drawer Ignore (`ExplorationHud2D.cs:66-68`, `:224-231`).
- Overlay Ignore while exploring (`Game2D.cs:444-450`).
- Boards use unhandled input so Stop controls eat clicks first.
- Battle tile clicks no-op while the transition modal is visible (`Game2DCombat.cs:126`).
- Dialogue open blocks map picks (`Game2DExploration.cs:396-397`).
- Sparks survival prompt is modal; Game2D raises overlay to layer 12.
- `MapClickBlocked` / `FirstBlockingFullRect` fail if a full-rect Stop control covers the view (`Game2D.cs:248-280`).
- HUD click must not fall through onto the map when the control is Stop.

Godot adapters in Renderer/Hud fill `FocusSnapshot` from live controls. Core tests feed synthetic rects.

### 8.3 Text-fit measurement

```csharp
// Hud.TextFit.Measure — see §2.10
```

Tests:

- Estimate measurer matches `IsoLabelLayout.EstimateTextWidth`.
- A fake measurer with fixed glyph width proves wrap and `maxLines` without Godot.
- Explore top-bar titles with wrap off: `Fits == false` when width exceeds the bar (current clip behaviour).
- Ammo label: two visible lines (`CombatHud2D.cs:100-101`).

---

## 9. Migration order (main always green)

Each step is one PR. Golden `--check-golden`, C# suite, Playtester fuzz 8×200 strict, Godot playthroughs, and real-input must pass. Do not refresh golden.

Parallel agents may start only after step 0 lands, and only on subsystems whose files are already disjoint. Mixed god files are extracted by **one** owner at a time.

| Step | Owner | Work | Gate |
|---|---|---|---|
| 0 | Harness | Add line-ceiling script, exemption list of current oversized `.cs` files, architecture test (Core ↛ Godot), CI wiring. No gameplay moves. | Existing suites + new gates pass. |
| 1 | Catalog | Move loaders into `Catalog/`. Facades remain. Instance catalog set; keep static cache behaviour. Split `GameData.cs` and `TurnOrderRules.cs` to ≤ 400. | C# suite, golden, content lint. |
| 2 | Rng | Move `Lcg`, `IRng`, stream types into `Rng/`. Facades remain. Do not change draw order. | Dice/parity tests, golden. |
| 3 | Rules | Move dice resolution, soak, locations, powers, sparks, afflictions. Keep three power paths and two d100 mappings. Split `Powers.cs`. | Parity fixtures, golden. |
| 4 | Grid | Move grid/iso/explore pick. Split `TacticalGrid.cs` and `IsoRoomLayout.cs`. | Grid parity, IsoMath tests, golden. |
| 5 | Entities | Move party, equipment, chargen, progression, bestiary. Un-nest chargen/loadout/progression controllers. Split oversized files. Keep +5/+10 dual APIs. | Chargen/party/progression fixtures, golden. |
| 6 | Combat | Move `TacticalLoop` remainder and `BattleController`. Un-nest battle controller. Split `BattleController.cs`, `TacticalLoop.cs`, `TacticalLoopResults.cs`. Preserve RNG fork and Last Wick sync. | Tactical loop parity, wipe tests, golden. |
| 7 | Campaign | Move case/campaign/downtime/investigation. Split those four files. Keep pending-encounter empty choices. | Case/campaign/downtime fixtures, golden. |
| 8 | Persistence | Move save/load. Un-nest save controller. Split `SaveLoad.cs` and `SaveLoadController.cs`. Keep double deserialize and screen remap. | Save tests, golden. |
| 9 | Session | Break remaining host cycles. `GameShell` becomes facade. Split `GameShell.cs`. Keep Hub wipe gate, shell d100, Bren duty, sparks UX. | GameShell tests, Emberreach playthrough, golden, fuzz. |
| 10 | Hud | Move layout math and HUD nodes. Split `CombatHud2D` / `ExplorationHud2D`. Add Godot-free text-fit tests. | Ammo/label tests, Game2D suite. |
| 11 | Input | Add Core picker, viewport transform, focus router. Move camera. Tests for click-through, modal capture, zoom/pan pick. | New Input tests, real-input suite. |
| 12 | Renderer | Move Game2D/Shell into `Renderer/`. Split oversized Game2D/Shell/board files. Keep Game2D vs Shell differences. | Godot playthroughs, real-input. |
| 13 | Harness | Split every remaining test/playtester/suite file over 400. Empty the line-ceiling exemption list. | Full CI. Ceiling check with no exemptions. |

After step 9, Session files are disjoint and UI agents can work in parallel on Hud / Input / Renderer, provided they do not touch Session. Harness splits can proceed in parallel with UI work after step 9, because Harness owns only test files.

**Mixed-file rule until a file is split:** the current owner in §10 may edit it. No other subsystem agent may. `BattleController.cs` is Combat. `GameShell.cs` is Session. `CharGenController.cs` is Entities even though it is nested today; Session step 9 only removes the nest after Entities has extracted the controller body.

---

## 10. Strict disjoint file ownership

Rule: every tracked text file has exactly one owner. Parallel agents must never touch another owner's files. `.uid` / `.import` / vendored nupkgs / `icon.svg` follow the owner of their sibling source or scene; they are not listed.

When a current file is split, the **current path** stays owned by the subsystem named below until the split lands. New paths in §11 are owned by the named subsystem from creation.

`docs/refactor/stage2-blueprint.md` is owned by Repo.

The tables below list every tracked text file on this branch except this blueprint.


### Ownership exceptions for gate files

Harness owns the **content** of architecture gates. Repo still owns the files until step 0:

- Step 0 (Harness) may edit `.github/workflows/ci.yml` and `Run All Checks.bat` to add the ceiling and architecture commands. After that edit, those two files stay Harness-owned for the rest of the port.
- `docs/refactor/stage1-audit.md` stays Repo. Later extraction agents do not edit it.

Physical line counts are `wc -l` on the Stage 1 snapshot plus this Stage 2 document’s parent tree. JSON catalogs, parity fixtures, and the golden transcript are listed for ownership; the 400-line ceiling applies to `.cs` and scripts, not to those frozen data files.

### Catalog

| Path | Lines | Ceiling applies |
|---|---:|---|
| `data/armour.json` | 162 | no |
| `data/bestiary.json` | 670 | no |
| `data/campaigns/emberreach_arc.json` | 291 | no |
| `data/careers.json` | 197 | no |
| `data/cases/ash_ledger.json` | 924 | no |
| `data/cases/cinder_choir.json` | 1152 | no |
| `data/cases/lantern_vault.json` | 1223 | no |
| `data/characteristics.json` | 79 | no |
| `data/chargen.json` | 807 | no |
| `data/combat.json` | 145 | no |
| `data/conditions.json` | 123 | no |
| `data/corruption.json` | 176 | no |
| `data/criticals.json` | 119 | no |
| `data/downtime.json` | 471 | no |
| `data/fracture.json` | 372 | no |
| `data/gear.json` | 212 | no |
| `data/homeworlds.json` | 118 | no |
| `data/investigation.json` | 294 | no |
| `data/iso_rooms.json` | 2000 | no |
| `data/perils.json` | 251 | no |
| `data/powers.json` | 320 | no |
| `data/progression.json` | 894 | no |
| `data/shell_content.json` | 76 | no |
| `data/skills.json` | 127 | no |
| `data/sparks.json` | 54 | no |
| `data/tactical_maps.json` | 469 | no |
| `data/talents.json` | 436 | no |
| `data/turn_order.json` | 310 | no |
| `data/weapons.json` | 189 | no |
| `src/VesperInquest.Core/ContentValidator.cs` | 125 | yes |
| `src/VesperInquest.Core/GameData.cs` | 1060 | yes |
| `src/VesperInquest.Core/ShellContent.cs` | 117 | yes |
| `src/VesperInquest.Core/TurnOrderRules.cs` | 588 | yes |

### Rng

| Path | Lines | Ceiling applies |
|---|---:|---|
| `src/VesperInquest.Core/Dice.cs` | 89 | yes |
| `src/VesperInquest.Core/Lcg.cs` | 29 | yes |

### Rules

| Path | Lines | Ceiling applies |
|---|---:|---|
| `src/VesperInquest.Core/Conditions.cs` | 199 | yes |
| `src/VesperInquest.Core/Corruption.cs` | 308 | yes |
| `src/VesperInquest.Core/Fracture.cs` | 341 | yes |
| `src/VesperInquest.Core/Powers.cs` | 457 | yes |
| `src/VesperInquest.Core/SkillTests.cs` | 123 | yes |
| `src/VesperInquest.Core/Sparks.cs` | 187 | yes |
| `src/VesperInquest.Core/TacticalLoopAttack.cs` | 391 | yes |
| `src/VesperInquest.Core/TacticalLoopCombat.cs` | 331 | yes |
| `src/VesperInquest.Core/TalentRules.cs` | 150 | yes |

### Grid

| Path | Lines | Ceiling applies |
|---|---:|---|
| `src/VesperInquest.Core/ExplorePickDecider.cs` | 110 | yes |
| `src/VesperInquest.Core/IsoExploreMove.cs` | 138 | yes |
| `src/VesperInquest.Core/IsoMath.cs` | 142 | yes |
| `src/VesperInquest.Core/IsoRoomLayout.cs` | 1169 | yes |
| `src/VesperInquest.Core/TacticalGrid.cs` | 811 | yes |

### Entities

| Path | Lines | Ceiling applies |
|---|---:|---|
| `src/VesperInquest.Core/Bestiary.cs` | 557 | yes |
| `src/VesperInquest.Core/CharGen.cs` | 720 | yes |
| `src/VesperInquest.Core/Equipment.cs` | 257 | yes |
| `src/VesperInquest.Core/Party.cs` | 570 | yes |
| `src/VesperInquest.Core/Progression.cs` | 478 | yes |
| `src/VesperInquest.Core/Shell/CharGenController.cs` | 499 | yes |
| `src/VesperInquest.Core/Shell/LoadoutController.cs` | 287 | yes |
| `src/VesperInquest.Core/Shell/ProgressionController.cs` | 181 | yes |

### Combat

| Path | Lines | Ceiling applies |
|---|---:|---|
| `src/VesperInquest.Core/BattleTargetClick.cs` | 14 | yes |
| `src/VesperInquest.Core/Shell/BattleController.cs` | 1990 | yes |
| `src/VesperInquest.Core/TacticalLoop.cs` | 517 | yes |
| `src/VesperInquest.Core/TacticalLoopActions.cs` | 320 | yes |
| `src/VesperInquest.Core/TacticalLoopAi.cs` | 379 | yes |
| `src/VesperInquest.Core/TacticalLoopReactions.cs` | 130 | yes |
| `src/VesperInquest.Core/TacticalLoopResults.cs` | 675 | yes |
| `src/VesperInquest.Core/TacticalLoopTurns.cs` | 319 | yes |
| `src/VesperInquest.Core/TacticalLoopTypes.cs` | 389 | yes |

### Campaign

| Path | Lines | Ceiling applies |
|---|---:|---|
| `src/VesperInquest.Core/Campaign.cs` | 964 | yes |
| `src/VesperInquest.Core/CaseEngine.cs` | 1124 | yes |
| `src/VesperInquest.Core/Downtime.cs` | 1296 | yes |
| `src/VesperInquest.Core/Investigation.cs` | 462 | yes |

### Persistence

| Path | Lines | Ceiling applies |
|---|---:|---|
| `src/VesperInquest.Core/LegacySaveDirectoryMigration.cs` | 88 | yes |
| `src/VesperInquest.Core/SaveLoad.cs` | 986 | yes |
| `src/VesperInquest.Core/Shell/SaveLoadController.cs` | 529 | yes |

### Session

| Path | Lines | Ceiling applies |
|---|---:|---|
| `src/VesperInquest.Core/Shell/GameShell.cs` | 1686 | yes |
| `src/VesperInquest.Core/Shell/GameShellSystems.cs` | 383 | yes |
| `src/VesperInquest.Core/Shell/GameShellViews.cs` | 312 | yes |
| `src/VesperInquest.Core/Shell/ShellRuleException.cs` | 9 | yes |
| `src/VesperInquest.Core/Shell/ShellTransitions.cs` | 74 | yes |
| `src/VesperInquest.Core/VesperInquest.Core.csproj` | 10 | no |

### Hud

| Path | Lines | Ceiling applies |
|---|---:|---|
| `godot/Scripts/Game2D/ButtonStyles.cs` | 62 | yes |
| `godot/Scripts/Game2D/CombatHud2D.cs` | 505 | yes |
| `godot/Scripts/Game2D/ExplorationHud2D.cs` | 436 | yes |
| `godot/Scripts/Game2D/Game2DWidgets.cs` | 111 | yes |
| `src/VesperInquest.Core/AmmoDisplayLayout.cs` | 76 | yes |
| `src/VesperInquest.Core/IsoBoardView.cs` | 137 | yes |
| `src/VesperInquest.Core/IsoLabelLayout.cs` | 166 | yes |

### Input

| Path | Lines | Ceiling applies |
|---|---:|---|
| `godot/Scripts/Game2D/IsoCamera2D.cs` | 114 | yes |

### Renderer

| Path | Lines | Ceiling applies |
|---|---:|---|
| `godot/Game2D.tscn` | 6 | no |
| `godot/Scripts/Game2D/ExplorationBoard2D.cs` | 600 | yes |
| `godot/Scripts/Game2D/ExplorationToken2D.cs` | 75 | yes |
| `godot/Scripts/Game2D/Game2D.cs` | 523 | yes |
| `godot/Scripts/Game2D/Game2DCombat.cs` | 247 | yes |
| `godot/Scripts/Game2D/Game2DExploration.cs` | 702 | yes |
| `godot/Scripts/Game2D/Game2DScreens.cs` | 453 | yes |
| `godot/Scripts/Game2D/IsoProp2D.cs` | 32 | yes |
| `godot/Scripts/Game2D/TacticalBoard2D.cs` | 172 | yes |
| `godot/Scripts/Game2D/UnitToken2D.cs` | 78 | yes |
| `godot/Scripts/Shell.cs` | 818 | yes |
| `godot/Shell.tscn` | 12 | no |
| `godot/VesperInquest.csproj` | 23 | no |
| `godot/nuget.config` | 22 | no |
| `godot/project.godot` | 28 | no |

### Harness

| Path | Lines | Ceiling applies |
|---|---:|---|
| `godot/EmberreachPlaythroughSuite.tscn` | 12 | no |
| `godot/Game2DPlaythroughSuite.tscn` | 12 | no |
| `godot/Game2DRealInputHarness.cs` | 974 | yes |
| `godot/Game2DRealInputSuite.tscn` | 6 | no |
| `godot/Game2DUiHarness.cs` | 395 | yes |
| `godot/Run Playthrough Test.bat` | 31 | yes |
| `godot/Run Real Input Playtest.bat` | 7 | yes |
| `godot/Scripts/EmberreachPlaythroughSuite.cs` | 314 | yes |
| `godot/Scripts/Game2DPlaythroughSuite.cs` | 827 | yes |
| `godot/Scripts/Game2DRealInputSuite.cs` | 1763 | yes |
| `godot/ShellUiHarness.cs` | 209 | yes |
| `godot/run_real_input_playtest.ps1` | 129 | yes |
| `godot/run_real_input_playtest.sh` | 190 | yes |
| `godot/update_real_input_report.cs` | 62 | yes |
| `src/VesperInquest.Playtester/ActionGuard.cs` | 76 | yes |
| `src/VesperInquest.Playtester/FuzzRunner.cs` | 202 | yes |
| `src/VesperInquest.Playtester/FuzzSupport.cs` | 741 | yes |
| `src/VesperInquest.Playtester/PlayerScreen.cs` | 652 | yes |
| `src/VesperInquest.Playtester/Program.cs` | 517 | yes |
| `src/VesperInquest.Playtester/VesperInquest.Playtester.csproj` | 13 | no |
| `tests/VesperInquest.Tests/AmmoDisplayLayoutTests.cs` | 92 | yes |
| `tests/VesperInquest.Tests/ArrivalPersistenceTests.cs` | 173 | yes |
| `tests/VesperInquest.Tests/Audit3FixTests.cs` | 279 | yes |
| `tests/VesperInquest.Tests/AuditBatchFixTests.cs` | 364 | yes |
| `tests/VesperInquest.Tests/AuditFixTests.cs` | 702 | yes |
| `tests/VesperInquest.Tests/AuditRegressionTests.cs` | 644 | yes |
| `tests/VesperInquest.Tests/BestiaryTests.cs` | 231 | yes |
| `tests/VesperInquest.Tests/CampaignTests.cs` | 364 | yes |
| `tests/VesperInquest.Tests/CaseEngineTests.cs` | 359 | yes |
| `tests/VesperInquest.Tests/CharGenTests.cs` | 275 | yes |
| `tests/VesperInquest.Tests/ClickCleanupTests.cs` | 132 | yes |
| `tests/VesperInquest.Tests/CombatAuditFixTests.cs` | 1066 | yes |
| `tests/VesperInquest.Tests/ContentLintTests.cs` | 237 | yes |
| `tests/VesperInquest.Tests/DefectFixTests.cs` | 274 | yes |
| `tests/VesperInquest.Tests/DialogueCharacterStateTests.cs` | 550 | yes |
| `tests/VesperInquest.Tests/DifferentialDump.cs` | 167 | yes |
| `tests/VesperInquest.Tests/DowntimeTests.cs` | 345 | yes |
| `tests/VesperInquest.Tests/EmberreachMeterTests.cs` | 245 | yes |
| `tests/VesperInquest.Tests/EmberreachPlaythroughTests.cs` | 798 | yes |
| `tests/VesperInquest.Tests/EnvVarRenameTests.cs` | 96 | yes |
| `tests/VesperInquest.Tests/ExplorePickDecisionTests.cs` | 222 | yes |
| `tests/VesperInquest.Tests/ForbiddenTermsTests.cs` | 519 | yes |
| `tests/VesperInquest.Tests/FuzzGameBugTests.cs` | 250 | yes |
| `tests/VesperInquest.Tests/FuzzHardeningTests.cs` | 304 | yes |
| `tests/VesperInquest.Tests/GameShellTests.cs` | 870 | yes |
| `tests/VesperInquest.Tests/GoldenTranscriptTests.cs` | 82 | yes |
| `tests/VesperInquest.Tests/HardeningTests.cs` | 377 | yes |
| `tests/VesperInquest.Tests/InvestigationParity.cs` | 234 | yes |
| `tests/VesperInquest.Tests/IsoMathTests.cs` | 162 | yes |
| `tests/VesperInquest.Tests/IsoRoomLayoutTests.cs` | 359 | yes |
| `tests/VesperInquest.Tests/LegacySaveDirectoryMigrationTests.cs` | 198 | yes |
| `tests/VesperInquest.Tests/LegacySaveMigrationTests.cs` | 592 | yes |
| `tests/VesperInquest.Tests/NpcDialogueMenuTests.cs` | 313 | yes |
| `tests/VesperInquest.Tests/NpcTokenColorTests.cs` | 87 | yes |
| `tests/VesperInquest.Tests/PartyHubDriftDetector.cs` | 234 | yes |
| `tests/VesperInquest.Tests/PartyHubDriftTests.cs` | 390 | yes |
| `tests/VesperInquest.Tests/PartySaveTests.cs` | 362 | yes |
| `tests/VesperInquest.Tests/PlaytestFixTests.cs` | 252 | yes |
| `tests/VesperInquest.Tests/Program.cs` | 865 | yes |
| `tests/VesperInquest.Tests/QaPlaytestFixTests.cs` | 218 | yes |
| `tests/VesperInquest.Tests/ShellContentTests.cs` | 225 | yes |
| `tests/VesperInquest.Tests/ShellExceptionTests.cs` | 278 | yes |
| `tests/VesperInquest.Tests/SparksGearParity.cs` | 292 | yes |
| `tests/VesperInquest.Tests/TacticalGridTests.cs` | 323 | yes |
| `tests/VesperInquest.Tests/TacticalLoopTests.cs` | 1252 | yes |
| `tests/VesperInquest.Tests/TestPaths.cs` | 22 | yes |
| `tests/VesperInquest.Tests/TransitionGuardTests.cs` | 214 | yes |
| `tests/VesperInquest.Tests/TurnOrderRulesTests.cs` | 264 | yes |
| `tests/VesperInquest.Tests/UiActionGuardTests.cs` | 237 | yes |
| `tests/VesperInquest.Tests/VesperInquest.Tests.csproj` | 19 | no |
| `tests/VesperInquest.Tests/WalkFixTests.cs` | 247 | yes |
| `tests/VesperInquest.Tests/WipeRecoveryTests.cs` | 456 | yes |
| `tests/VesperInquest.Tests/WiredSystemsTests.cs` | 1092 | yes |
| `tests/bestiary_parity_fixtures.json` | 429 | no |
| `tests/campaign_parity_fixtures.json` | 1729 | no |
| `tests/case_engine_parity_fixtures.json` | 584 | no |
| `tests/chargen_parity_fixtures.json` | 1433 | no |
| `tests/corruption_fracture_parity_fixtures.json` | 296 | no |
| `tests/downtime_parity_fixtures.json` | 430 | no |
| `tests/golden/emberreach_seed42_cases3.txt` | 5215 | no |
| `tests/investigation_parity_fixtures.json` | 258 | no |
| `tests/parity_fixtures.json` | 319 | no |
| `tests/party_save_parity_fixtures.json` | 877 | no |
| `tests/powers_parity_fixtures.json` | 237 | no |
| `tests/prior_v1_gameshell_save.json` | 1 | no |
| `tests/progression_parity_fixtures.json` | 520 | no |
| `tests/sparks_gear_parity_fixtures.json` | 316 | no |
| `tests/tactical_grid_parity_fixtures.json` | 1939 | no |
| `tests/tactical_loop_parity_fixtures.json` | 1941 | no |

### Repo

| Path | Lines | Ceiling applies |
|---|---:|---|
| `.gitattributes` | 3 | no |
| `.github/dependabot.yml` | 14 | no |
| `.github/workflows/ci.yml` | 126 | no |
| `.gitignore` | 24 | no |
| `CLAUDE.md` | 55 | no |
| `LICENSE` | 29 | no |
| `README.md` | 77 | no |
| `Run All Checks.bat` | 24 | yes |
| `SBOM.md` | 15 | no |
| `Start Local Coder.bat` | 15 | yes |
| `THIRD_PARTY_NOTICES.md` | 31 | no |
| `VesperInquest.sln` | 71 | no |
| `design/00-decisions.md` | 1064 | no |
| `design/01-design-doc.md` | 65 | no |
| `design/02-mechanics-spec.md` | 258 | no |
| `design/03-ip-and-naming.md` | 59 | no |
| `design/04-roadmap.md` | 126 | no |
| `design/05-progression-spec.md` | 157 | no |
| `design/06-corruption-and-fracture-spec.md` | 141 | no |
| `design/07-powers-and-perils-spec.md` | 123 | no |
| `design/08-sparks-conditions-and-gear-spec.md` | 103 | no |
| `design/09-investigation-and-requisition-spec.md` | 119 | no |
| `design/10-party-and-save-load-spec.md` | 163 | no |
| `design/11-bestiary-and-encounters-spec.md` | 135 | no |
| `design/12-narrative-case-engine-spec.md` | 187 | no |
| `design/13-character-creation-spec.md` | 190 | no |
| `design/14-downtime-and-safehouse-spec.md` | 189 | no |
| `design/15-campaign-arc-spec.md` | 188 | no |
| `design/16-tactical-grid-and-cover-spec.md` | 188 | no |
| `design/17-tactical-turn-order-spec.md` | 266 | no |
| `design/18-godot-ui-shell-spec.md` | 68 | no |
| `design/19-game2d-real-input-playtest.md` | 110 | no |
| `design/IP-PROVENANCE.md` | 12 | no |
| `docs/refactor/stage1-audit.md` | 1055 | no |
| `global.json` | 7 | no |
| `godot/Launch Godot Editor.bat` | 34 | yes |
| `godot/Launch Vesper Inquest.bat` | 34 | yes |

---

## 11. Files to be created

Every path below is new. Each has exactly one owner. Each `.cs` file must be ≤ 400 physical lines. Facades may remain at the old paths until the owning step deletes them; a deleted path is no longer owned.

### 11.1 Harness (step 0 and step 13)

| Path | Owner |
|---|---|
| `tools/check_source_line_ceiling.cs` | Harness |
| `tools/line_ceiling_exemptions.txt` | Harness |
| `tools/subsystem_graph.json` | Harness |
| `tests/VesperInquest.Tests/Architecture/ArchitectureTests.cs` | Harness |
| `tests/VesperInquest.Tests/Architecture/CoreGodotBanTests.cs` | Harness |
| `tests/VesperInquest.Tests/Input/FocusRouterTests.cs` | Harness |
| `tests/VesperInquest.Tests/Input/IsoPickerZoomPanTests.cs` | Harness |
| `tests/VesperInquest.Tests/Hud/TextFitTests.cs` | Harness |
| `tests/VesperInquest.Tests/Rng/NamedStreamDrawOrderTests.cs` | Harness |

Harness also creates split replacements for every current test / Playtester / suite `.cs` file over 400 lines (step 13). Split names: `{OriginalStem}.Part2.cs`, `.Part3.cs`, … in the same folder. The original file is shortened in place and stays Harness-owned.

### 11.2 Catalog (step 1)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Catalog/CatalogSet.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/CatalogLoader.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataLoad.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataValidateCatalog.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataValidateProgression.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataValidateAffliction.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataValidatePowers.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataValidateSparksGear.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataValidateInvestigation.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataValidateShell.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/GameDataValidateIsoRooms.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/TurnOrderRulesParse.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/TurnOrderRulesCombat.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/ChargenCatalogLoad.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/DowntimeCatalogLoad.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/BestiaryCatalogLoad.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/CampaignCatalogLoad.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/TurnOrderCatalogLoad.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/TacticalMapsLoad.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/IsoRoomsLoad.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/Contracts/MemberSnapshot.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/Contracts/RetinueParty.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/Contracts/LoopCombatant.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/Contracts/ShellViews.cs` | Catalog |
| `src/VesperInquest.Core/Catalog/Contracts/GameData.cs` | Catalog |

`GameData.cs`, `TurnOrderRules.cs`, `ContentValidator.cs`, `ShellContent.cs` become facades or move into `Catalog/` and are split until each file is ≤ 400.

### 11.3 Rng (step 2)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Rng/RngStreamId.cs` | Rng |
| `src/VesperInquest.Core/Rng/INamedRng.cs` | Rng |
| `src/VesperInquest.Core/Rng/TurnOrderRng.cs` | Rng |
| `src/VesperInquest.Core/Rng/ShellLcg.cs` | Rng |
| `src/VesperInquest.Core/Rng/CountingRandom.cs` | Rng |
| `src/VesperInquest.Core/Rng/DowntimeLcgRng.cs` | Rng |
| `src/VesperInquest.Core/Rng/ChargenLcg.cs` | Rng |
| `src/VesperInquest.Core/Rng/BestiaryBudgetLcg.cs` | Rng |
| `src/VesperInquest.Core/Rng/ShellRngAdapter.cs` | Rng |

`Lcg.cs` and the `IRng` / `RandomRng` half of `Dice.cs` move to `Rng/`. `Dice.ResolveTest` moves to Rules in step 3.

### 11.4 Rules (step 3)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Rules/Dice.cs` | Rules |
| `src/VesperInquest.Core/Rules/CombatResolution.cs` | Rules |
| `src/VesperInquest.Core/Rules/HitLocations.cs` | Rules |
| `src/VesperInquest.Core/Rules/Soak.cs` | Rules |
| `src/VesperInquest.Core/Rules/Wounds.cs` | Rules |
| `src/VesperInquest.Core/Rules/WoundSeverity.cs` | Rules |
| `src/VesperInquest.Core/Rules/VolleySweep.cs` | Rules |
| `src/VesperInquest.Core/Rules/PowersFocus.cs` | Rules |
| `src/VesperInquest.Core/Rules/PowersRipples.cs` | Rules |
| `src/VesperInquest.Core/Rules/PowersBacklash.cs` | Rules |
| `src/VesperInquest.Core/Rules/PowersTables.cs` | Rules |

Existing Rules files move into `Rules/` and `Powers.cs` is split.

### 11.5 Grid (step 4)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Grid/TacticalGridBoard.cs` | Grid |
| `src/VesperInquest.Core/Grid/TacticalGridPath.cs` | Grid |
| `src/VesperInquest.Core/Grid/TacticalGridLos.cs` | Grid |
| `src/VesperInquest.Core/Grid/TacticalGridCover.cs` | Grid |
| `src/VesperInquest.Core/Grid/TacticalGridMelee.cs` | Grid |
| `src/VesperInquest.Core/Grid/IsoRoomView.cs` | Grid |
| `src/VesperInquest.Core/Grid/IsoRoomPick.cs` | Grid |
| `src/VesperInquest.Core/Grid/IsoRoomFallback.cs` | Grid |
| `src/VesperInquest.Core/Grid/IsoRoomBindings.cs` | Grid |

### 11.6 Entities (step 5)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Entities/MemberSnapshotCore.cs` | Entities |
| `src/VesperInquest.Core/Entities/MemberSnapshotSerialize.cs` | Entities |
| `src/VesperInquest.Core/Entities/PartyRoster.cs` | Entities |
| `src/VesperInquest.Core/Entities/PartyAssist.cs` | Entities |
| `src/VesperInquest.Core/Entities/CharGenWizard.cs` | Entities |
| `src/VesperInquest.Core/Entities/CharGenRoll.cs` | Entities |
| `src/VesperInquest.Core/Entities/CharGenLoadouts.cs` | Entities |
| `src/VesperInquest.Core/Entities/ProgressionBuy.cs` | Entities |
| `src/VesperInquest.Core/Entities/ProgressionLegacy.cs` | Entities |
| `src/VesperInquest.Core/Entities/BestiaryTemplates.cs` | Entities |
| `src/VesperInquest.Core/Entities/BestiaryBudget.cs` | Entities |
| `src/VesperInquest.Core/Entities/CharGenSession.cs` | Entities |
| `src/VesperInquest.Core/Entities/LoadoutSession.cs` | Entities |
| `src/VesperInquest.Core/Entities/ProgressionSession.cs` | Entities |

### 11.7 Combat (step 6)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Combat/TacticalLoopStart.cs` | Combat |
| `src/VesperInquest.Core/Combat/TacticalLoopCatalogCache.cs` | Combat |
| `src/VesperInquest.Core/Combat/TacticalLoopSerialize.cs` | Combat |
| `src/VesperInquest.Core/Combat/EncounterResults.cs` | Combat |
| `src/VesperInquest.Core/Combat/AttackResults.cs` | Combat |
| `src/VesperInquest.Core/Combat/ActionResults.cs` | Combat |
| `src/VesperInquest.Core/Combat/BattleSession.cs` | Combat |
| `src/VesperInquest.Core/Combat/BattleStart.cs` | Combat |
| `src/VesperInquest.Core/Combat/BattleActions.cs` | Combat |
| `src/VesperInquest.Core/Combat/BattleAi.cs` | Combat |
| `src/VesperInquest.Core/Combat/BattlePower.cs` | Combat |
| `src/VesperInquest.Core/Combat/BattleLog.cs` | Combat |
| `src/VesperInquest.Core/Combat/BattleWipeFlags.cs` | Combat |
| `src/VesperInquest.Core/Combat/BattleSync.cs` | Combat |

### 11.8 Campaign (step 7)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Campaign/CaseEngineGraph.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/CaseEngineChoices.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/CaseEngineEffects.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/CaseEngineTests.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/CampaignRunner.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/CampaignEndings.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/CampaignHubAttach.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/DowntimeHub.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/DowntimeAssign.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/DowntimeUpgrades.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/DowntimeRumors.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/DowntimeMeters.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/InvestigationModel.cs` | Campaign |
| `src/VesperInquest.Core/Campaign/Requisition.cs` | Campaign |

### 11.9 Persistence (step 8)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Persistence/SaveEnvelope.cs` | Persistence |
| `src/VesperInquest.Core/Persistence/SaveChecksum.cs` | Persistence |
| `src/VesperInquest.Core/Persistence/SaveMigrateV0.cs` | Persistence |
| `src/VesperInquest.Core/Persistence/SaveMigrateV1.cs` | Persistence |
| `src/VesperInquest.Core/Persistence/SaveSlots.cs` | Persistence |
| `src/VesperInquest.Core/Persistence/SessionSaveBlob.cs` | Persistence |
| `src/VesperInquest.Core/Persistence/SaveLoadSession.cs` | Persistence |
| `src/VesperInquest.Core/Persistence/SaveLoadRestore.cs` | Persistence |
| `src/VesperInquest.Core/Persistence/SaveLoadScreenRemap.cs` | Persistence |

### 11.10 Session (step 9)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Session/GameShell.cs` | Session |
| `src/VesperInquest.Core/Session/GameShellCase.cs` | Session |
| `src/VesperInquest.Core/Session/GameShellHub.cs` | Session |
| `src/VesperInquest.Core/Session/GameShellBattleFacade.cs` | Session |
| `src/VesperInquest.Core/Session/GameShellWipe.cs` | Session |
| `src/VesperInquest.Core/Session/GameShellSparks.cs` | Session |
| `src/VesperInquest.Core/Session/GameShellDialogue.cs` | Session |
| `src/VesperInquest.Core/Session/GameShellRng.cs` | Session |
| `src/VesperInquest.Core/Session/GameShellViewsBuild.cs` | Session |

`GameShell` type name and public methods stay. Nested controller types are removed.

### 11.11 Hud (step 10)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Hud/ITextMeasurer.cs` | Hud |
| `src/VesperInquest.Core/Hud/EstimateTextMeasurer.cs` | Hud |
| `src/VesperInquest.Core/Hud/TextFit.cs` | Hud |
| `godot/Scripts/Hud/CombatHud2D.cs` | Hud |
| `godot/Scripts/Hud/CombatHudHotbar.cs` | Hud |
| `godot/Scripts/Hud/CombatHudModals.cs` | Hud |
| `godot/Scripts/Hud/ExplorationHud2D.cs` | Hud |
| `godot/Scripts/Hud/ExplorationHudPanels.cs` | Hud |

### 11.12 Input (step 11)

| Path | Owner |
|---|---|
| `src/VesperInquest.Core/Input/ViewportTransform.cs` | Input |
| `src/VesperInquest.Core/Input/IsoPicker.cs` | Input |
| `src/VesperInquest.Core/Input/FocusSnapshot.cs` | Input |
| `src/VesperInquest.Core/Input/FocusRouter.cs` | Input |
| `godot/Scripts/Input/IsoCamera2D.cs` | Input |
| `godot/Scripts/Input/GodotFocusSnapshot.cs` | Input |

### 11.13 Renderer (step 12)

| Path | Owner |
|---|---|
| `godot/Scripts/Renderer/Game2D.cs` | Renderer |
| `godot/Scripts/Renderer/Game2DCombat.cs` | Renderer |
| `godot/Scripts/Renderer/Game2DExploration.cs` | Renderer |
| `godot/Scripts/Renderer/Game2DExploreWalk.cs` | Renderer |
| `godot/Scripts/Renderer/Game2DExplorePick.cs` | Renderer |
| `godot/Scripts/Renderer/Game2DScreens.cs` | Renderer |
| `godot/Scripts/Renderer/Game2DScreenChargen.cs` | Renderer |
| `godot/Scripts/Renderer/ExplorationBoard2D.cs` | Renderer |
| `godot/Scripts/Renderer/ExplorationBoardDraw.cs` | Renderer |
| `godot/Scripts/Renderer/TacticalBoard2D.cs` | Renderer |
| `godot/Scripts/Renderer/UnitToken2D.cs` | Renderer |
| `godot/Scripts/Renderer/ExplorationToken2D.cs` | Renderer |
| `godot/Scripts/Renderer/IsoProp2D.cs` | Renderer |
| `godot/Scripts/Renderer/Shell.cs` | Renderer |
| `godot/Scripts/Renderer/ShellBattle.cs` | Renderer |
| `godot/Scripts/Renderer/ShellScreens.cs` | Renderer |

Scenes stay at `godot/Game2D.tscn` and `godot/Shell.tscn`; Renderer updates script paths when files move.

---

## 12. Appendix — known bugs preserved, fix later

Do not fix these during the port. Citations are the Stage 1 audit, with the §0.3 corrections applied.

| Id | Bug / inconsistency | Evidence |
|---|---|---|
| B01 | Lantern's Wrath enabled in data, absent from code; damage dice do not explode | `data/combat.json:59-62`; `TacticalLoopAttack.cs:239-240` |
| B02 | `combat.tactical_actions` all-out / suppress / rally unimplemented; unread by C# | audit §2.1; grep of `src/` finds no `tactical_actions` reader |
| B03 | Aim bonuses live in `turn_order.json`; unread `combat.json` `tactical_actions.half_aim/full_aim` | audit §2.1 |
| B04 | Three power paths: `FocusPower`, battle `UsePower`, tactical `use_power` | `Powers.cs:184`; `BattleController.cs:508-526`; `TacticalLoopActions.cs:270-281` |
| B05 | Battle Focus Power damage skips soak, location, and crit pool | `BattleController.cs:519-526` |
| B06 | Tactical `use_power`: WP d100, `1d10` to body, no Focus/Ripples/Backlash, no soak | `TacticalLoopActions.cs:270-281` |
| B07 | Hollow Backlash uses `TakeDamage` with no armour; `ignore_armour` unread | `Powers.cs:399-404`; `data/perils.json` |
| B08 | Two d100 mappings: Dice/TurnOrder two-draw vs shell one-draw | `Dice.cs:49`; `TacticalLoopTypes.cs:41`; `GameShell.cs:1203` |
| B09 | `ApplyWounds` `critical_survive` reads stale `state.RngState`, then action write-back discards the survive advance | `TacticalLoopCombat.cs:225-227`; `TacticalLoopActions.cs:202`, `:312`; `TacticalLoopTurns.cs:113-121` |
| B10 | `ResolveAttack` does not write `state.RngState` | audit §3.4 item 2 |
| B11 | Last Wick Alive undone by `SyncPositions`; turn advance requires `Wounds > 0` | `TacticalLoopCombat.cs:193`; `TacticalLoop.cs:370`; `TacticalLoopTurns.cs:212`, `:225` |
| B12 | Last Wick test asserts Alive immediately after `ResolveAttack`, not after `ExecuteAction` | `WiredSystemsTests.cs:531-538` |
| B13 | Characteristic advance +5 play path vs +10 legacy API; tests pin +10 | `Progression.cs:260-261`; `data/progression.json:47`; `Progression.cs:197`; `tests/VesperInquest.Tests/Program.cs:149-155` |
| B14 | Wipe recovery Hub-gated on leave-battle; Case return leaves `PendingWipeRecovery` | `BattleController.cs:1041-1042`; `Game2DCombat.cs:55-56` |
| B15 | Pending encounter clears case choices | `CaseEngine.cs:526-529` |
| B16 | Playtester adds Enter the confrontation and Safe House so the empty choice list is not a softlock | `PlayerScreen.cs:263-267`, `:285` |
| B17 | `StartBattle` refuses empty standing roster | `BattleController.cs:1112-1118` |
| B18 | Dead stay Dead on wipe recovery | `GameShell.cs:929-947` |
| B19 | Bren duty gate blocks travel until decided | `GameShell.cs:1414-1418` |
| B20 | Pending reaction blocks other actions | `BattleController.cs:1089` |
| B21 | Assist cap 2, +10 each, max +20 | `Party.cs:354-356`; `GameShell.cs:1160-1164` |
| B22 | `Party.LightlyWounded` hardcodes critical `< 5`; `combat.severe_threshold` unread by combat | `Party.cs:69`; `data/combat.json:11` |
| B23 | `combat.starting_wounds` validated, unused to build characters | `GameData.cs:119-121` |
| B24 | Two condition catalogs (`conditions.json` vs `turn_order.json`) | audit §2.1 |
| B25 | Case reroll decrements `SparksCurrent` directly; does not call `Sparks.SpendSparks` | `GameShell.cs:1152-1157` |
| B26 | Heal / shrug / initiative / bonus DoS spark spends not wired in the shell | audit §5.10 |
| B27 | `Progression.SpendSparks` is a bare decrement | `Progression.cs:453-458` |
| B28 | Wipe recovery never burns a Spark | `GameShell.cs:919-928` |
| B29 | Shell battle actions omit `use_power`; Game2D exposes Focus Power | `Shell.cs:720-735`; `Game2DCombat.cs:93-107` |
| B30 | Game2D hotbar hides unavailable burst/jam; stance labelled Overwatch only in Game2D | `CombatHud2D.cs:445-449` |
| B31 | Game2D vs Shell tile clicks differ | `Game2DCombat.cs:124-154`; `Shell.cs:515-523` |
| B32 | Dead `RenderCase` never called | `Game2DScreens.cs:282`; `Game2D.cs:407-422` |
| B33 | Process-wide static catalogs | `TacticalLoop.cs:44-47`; `TacticalGrid.cs:230`; `GameShell.cs:112` |
| B34 | Unseeded `RandomRng` uses time | `Dice.cs:14` |
| B35 | Save envelope `DateTime.UtcNow` | `SaveLoadController.cs:91` |
| B36 | Encounter deserialized twice on load | `SaveLoadController.cs:175-178`, `:440-447` |
| B37 | Screen remap heuristics can diverge from `ShellTransitions.ScreenForCampaign` | `SaveLoadController.cs:455-481` |
| B38 | Duplicate characteristic-bonus implementations | `Dice.cs:52-56`; `TacticalLoop.cs:107-110` |
| B39 | Four damage-expression parsers | audit §2.1 |
| B40 | Hardcoded hit-location / firing-mode / burst fallbacks on `IOException` | `TacticalLoop.cs:23-42`; `TacticalLoopCombat.cs:13-27` |
| B41 | Game2D `_Process` AI step plus RenderBattle guard of 32 | `Game2D.cs:218-224`; `Game2DCombat.cs:223-228` |
| B42 | Battle intro modal: tile clicks no-op while transition visible | `Game2DCombat.cs:126` |
| B43 | Explore walk speed `delta * 6f` lives in Game2D | `Game2DExploration.cs:545` |
| B44 | `Game2DCombat.UnitStatus` hardcodes condition labels | `Game2DCombat.cs:14-29` |
| B45 | Explore top-bar labels wrap off; long titles can clip | `ExplorationHud2D.cs:83-86` |
| B46 | `critical_survive` test calls `ResolveAttack` directly, so it does not see the RNG write-back overwrite | audit §7.3 |
| B47 | Clip ammo persisted separately from encounter combatant | `SaveLoadController.cs:72` |
| B48 | Duplicated seals / Heat / wounds / sparks runtime copies | `GameShell.cs:1243-1251`, `:269`; `BattleController.cs:106-119`; `GameShell.cs:950-951` |

---

## 13. Instructions for later extraction agents

1. Read this blueprint. Read only the current files your subsystem owns (§10) plus Catalog contracts once they exist.
2. Do not edit another subsystem's files. If a facade in another folder must change, stop and leave that for the facade owner (Session for `GameShell`, Harness for tests).
3. Preserve every row in §12.
4. Keep golden byte-identical. Do not run `--write-golden`.
5. Leave every `.cs` file you own at ≤ 400 physical lines.
6. Core must not reference Godot.
7. After your step: C# suite, `--check-golden`, Playtester fuzz CI settings, and the Godot suites that CI already runs.

---

## 14. Stage 2 close

This PR adds only this document. No game code, tests, or data change. Do not merge as part of Stage 2.
