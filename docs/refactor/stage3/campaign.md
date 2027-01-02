# Stage 3 — Campaign subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Campaign slice of the Vesper Inquest clean-room port. **Zero behaviour change.** This file is the implementation and test contract for Campaign. It does not change code, tests, data, or any other subsystem.

Inputs: `docs/refactor/stage2-blueprint.md` and the Campaign-owned sources `Campaign.cs`, `CaseEngine.cs`, `Downtime.cs`, `Investigation.cs`, plus the public surfaces Campaign already calls on Catalog, Rng, Rules, and Entities.

Game terms: Hollow-Taint, Mental Fracture, Lantern-Sparks, Discretion, Sway, Heat, Seals, retinue, Acolyte, Magister, Safe House.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.7, unchanged)

Campaign owns:

- Case graph, choices, pending Lantern-Spark reroll, pending encounter, clues, and flags (`CaseEngine`).
- Emberreach chapter runner, endings, epilogue, and hub attach (`Campaign`).
- Safe House downtime (`Downtime`, `CampaignHubState`).
- Investigation / requisition model (`Investigation`).

Campaign does **not** own: JSON catalog files, named RNG stream types after the Rng extraction, dice/soak/power math, character-sheet rules, tactical encounters, save envelopes, screen transitions, or UI.

### 1.2 Allowed dependencies (blueprint §2.7 and §3)

Campaign may call only **Catalog**, **Rng**, **Rules**, and **Entities**.

Forbidden: Combat, Session, Persistence, Hud, Input, Renderer, Harness, Godot.

Persistence may call Campaign export/import. Session may call Campaign. Campaign must not call either.

### 1.3 What Campaign currently does that sits on the boundary

These facts are recorded so the port can keep behaviour. They are not a licence to move ownership.

| Current call | Current file | Blueprint owner of the callee | Port rule |
|---|---|---|---|
| `CaseEngine.LoadCase`, `Campaign.LoadCampaign`, `Downtime.LoadDowntime` / `Validate*` | Campaign sources | Catalog owns load/validate halves | Public loader signatures stay as facades. Bodies call Catalog. |
| `Lcg`, `IRng` | Rng | Rng | Campaign consumes `IRng` / `Lcg`. |
| `LcgRng` type currently declared in `Downtime.cs` | Rng owns downtime `LcgRng` | Type name and `RandInt` stay. Declaration moves to Rng. Campaign constructs it. |
| `Dice.ResolveTest` / `RollTest` / `CharacteristicBonus` | Rules | Campaign keeps calling them. |
| `SkillTests.Target`, `Conditions.GetConditionTestModifier` | Rules | Same. |
| `Corruption.GainCorruption` / `ReduceCorruption` | Rules | Same. |
| `Fracture.GainFracture` / `ReduceFracture` | Rules | Same. |
| `MemberSnapshot`, `RetinueParty`, `PartyMember`, `Party.NewParty` | Entities | Same. |
| `Progression.AwardXp` / buy / list | Entities | Same. Hub XP spend stays a Campaign entry point that calls Entities. |
| `Bestiary.LoadBestiary` / `BestiaryCatalog` | Entities (loader half Catalog) | Campaign validation still checks adversary ids. |
| `GameData`, `JsonHelpers` | Catalog | Same. |
| `SaveLoad.Str/Int/Bool/StrList/FromJsonElement/ParseObject/CanonicalJson/DefaultInvestigationState/DeserializeSave` and internal `NormalizeLegacyId` / `RenameLegacyKeys` | Persistence | See Open boundary questions. Behaviour of those helpers stays byte-identical. |

### 1.4 What Session / Combat / Persistence still do outside Campaign

These stay outside Campaign. Campaign must keep the hooks they already call.

- Session supplies case `roll` and `target`. Campaign never draws the shell d100.
- Session copies hub Heat onto the case view (`GameShell.cs:269` per blueprint). Campaign also writes `CaseState.Heat = Hub.Heat` inside `ApplyCampaignChoice` (`Campaign.cs:648`).
- Session starts tactical battles from `CaseRunState.PendingEncounter`. Campaign only stores and resolves that pending record.
- Combat / Session call `CaseEngine.ResolvePendingEncounter`.
- Persistence calls `ExportCampaignProgress` / `ImportCampaignProgress` and hub serialize.

### 1.5 Namespace and folder

Target folder: `src/VesperInquest.Core/Campaign/`.  
Target namespace for new files: `VesperInquest.Core.Campaign`.  
During the port, existing public type names stay reachable as `VesperInquest.Core.*` through facades so current tests compile.

Core never references Godot. Nullable enabled. 0 warnings. No `dynamic`. Existing `object` / `Dictionary<string, object?>` public parameters stay; they are current API, not new escape hatches.

---

## 2. Data structures

All types below are **mutable classes** unless marked `record`. Callers own instances. Campaign methods mutate the state objects they are given. Returned dictionaries are fresh snapshots, not live views, except where noted.

Ownership: Campaign owns these types. Catalog owns `GameData`, `JsonElement` catalogs, and snapshot contracts. Entities owns `MemberSnapshot` / `RetinueParty`. Rng owns `IRng`.

### 2.1 Exceptions

```csharp
public sealed class CaseEngineException : InvalidOperationException
{
    public string Code { get; }
    public CaseEngineException(string code, string message);
}

public sealed class CampaignException : InvalidOperationException
{
    public string Code { get; }
    public CampaignException(string code, string message);
}

public sealed class DowntimeException : InvalidOperationException
{
    public string Code { get; }
    public DowntimeException(string code, string message);
}
```

`Code` is the stable machine id. Message text stays byte-identical to current throws.

Investigation throws `InvalidOperationException` (no Discretion band), `KeyNotFoundException` (unknown lead / item), and `ArgumentException` from `GameData.DifficultyPenalty`. Those stay.

### 2.2 Catalogs

```csharp
public sealed class CampaignCatalog
{
    public JsonElement Root { get; }                          // cloned campaign JSON
    public Dictionary<string, JsonElement> Cases { get; }     // case_id -> validated case JSON
    public string DataDir { get; }
    public CampaignCatalog(JsonElement root, Dictionary<string, JsonElement> cases, string? dataDir = null);
}

public sealed class DowntimeCatalog
{
    public JsonElement Root { get; }
    public DowntimeCatalog(JsonElement root);
}
```

`CampaignCatalog` constructor: blank `dataDir` becomes `Campaign.DefaultDataDir()`.  
Catalog JSON is treated as immutable after load. Campaign does not rewrite catalog files.

Case graphs remain `JsonElement` documents. Campaign does not introduce a typed case AST during the port.

### 2.3 Case runtime

```csharp
public sealed class CaseEncounter
{
    public string EncounterId { get; set; } = "";
    public List<string> AdversaryIds { get; set; } = [];
    public string Difficulty { get; set; } = "standard";
    public string ConflictId { get; set; } = "";
    public string MapId { get; set; } = "";
}

public sealed class CaseDebrief
{
    public int XpReward { get; set; }
    public int SwayReward { get; set; }
    public string EndingTier { get; set; } = "";
    public string Summary { get; set; } = "";
}

public sealed class CaseStepLogEntry
{
    public string ChoiceId { get; set; } = "";
    public string FromScene { get; set; } = "";
    public string NextScene { get; set; } = "";
    public bool? Success { get; set; }
    public int? Roll { get; set; }
    public int? Target { get; set; }
    public int AssistBonus { get; set; }
    public CaseEncounter? PendingEncounter { get; set; }
    public bool Completed { get; set; }
    public string? EndingId { get; set; }
    public bool Rerolled { get; set; }
}

public sealed class CasePendingReroll
{
    public string SceneId { get; set; } = "";
    public string ChoiceId { get; set; } = "";
    public string Label { get; set; } = "";
    public int Roll { get; set; }
    public int Target { get; set; }
    public int LeadTarget { get; set; }
    public int QualifiedAssistants { get; set; }
    public CaseTestResult? Test { get; set; }
}

public sealed class CaseTestResult
{
    public int Roll { get; set; }
    public int Target { get; set; }
    public bool Success { get; set; }
    public bool CriticalSuccess { get; set; }
    public bool CriticalFailure { get; set; }
    public int DegreesOfSuccess { get; set; }
    public int DegreesOfFailure { get; set; }
    public int LeadTarget { get; set; }
    public int Modifier { get; set; }
    public int AssistBonus { get; set; }
    public int AssistantsCounted { get; set; }
}

public sealed class CaseChoiceResult
{
    public bool Ok { get; set; } = true;
    public string ChoiceId { get; set; } = "";
    public string FromScene { get; set; } = "";
    public string NextScene { get; set; } = "";
    public bool? Success { get; set; }
    public CaseTestResult? Test { get; set; }
    public string Narrative { get; set; } = "";
    public CaseRunState State { get; set; } = new();
    public bool PendingReroll { get; set; }
    public int SparksSpent { get; set; }
}

public sealed class CaseRunState
{
    public string CaseId { get; set; } = "";
    public string CurrentSceneId { get; set; } = "";
    public List<string> VisitedScenes { get; set; } = [];
    public List<string> Flags { get; set; } = [];
    public List<string> CluesFound { get; set; } = [];
    public int Discretion { get; set; } = 50;
    public int Heat { get; set; }
    public int Seals { get; set; }
    public int SwayDelta { get; set; }
    public int CorruptionDelta { get; set; }
    public int FractureDelta { get; set; }
    public CaseEncounter? PendingEncounter { get; set; }
    public bool Completed { get; set; }
    public string? EndingId { get; set; }
    public CaseDebrief? Debrief { get; set; }
    public List<CaseStepLogEntry> StepLog { get; set; } = [];
    public Dictionary<string, List<string>> ResolvedChoices { get; set; } = new(StringComparer.Ordinal);
    public CasePendingReroll? PendingReroll { get; set; }
    public List<string> RerolledChoices { get; set; } = [];
    public List<string> ResolvedEncounters { get; set; } = [];
    public List<string> ResolvedConflicts { get; set; } = [];
}
```

`CaseChoiceResult.State` is the same mutated `CaseRunState` instance passed in, not a clone.

`GetPendingReroll` returns a clone. Live `CaseRunState.PendingReroll` remains the engine’s copy.

### 2.4 Hub and campaign runtime

```csharp
public sealed class CampaignHubState
{
    public string CampaignId { get; set; } = "campaign";
    public int Cycle { get; set; }
    public int Seed { get; set; } = 1;
    public int Sway { get; set; } = 25;
    public int Discretion { get; set; } = 50;
    public int Heat { get; set; }
    public string SafehouseTier { get; set; } = "cellar_bolt_hole";
    public List<string> Upgrades { get; set; } = [];
    public Dictionary<string, int> FactionStanding { get; set; } = [];
    public RetinueParty Party { get; set; } = new();
    public Dictionary<string, Dictionary<string, string>> Assignments { get; set; } = [];
    public List<Dictionary<string, object?>> Leads { get; set; } = [];
    public Dictionary<string, Dictionary<string, object?>> PreparedBonuses { get; set; } = [];
    public Dictionary<string, List<string>> DamagedGear { get; set; } = [];
    public List<string> Stash { get; set; }  // aliases Party.SharedStash
    public string Notes { get; set; }        // aliases Party.Notes
    public bool UpkeepUnpaid { get; set; }

    public void AttachParty(RetinueParty party);
    public IReadOnlyList<Dictionary<string, object?>> ListMembers();
    public Dictionary<string, object?>? MemberById(string memberId);
    public void WriteMembers(IEnumerable<Dictionary<string, object?>> members);
    public Dictionary<string, object?> ToDict();
    public static CampaignHubState FromDict(IDictionary<string, object?>? payload, DowntimeCatalog? data = null, string? dataDir = null);
}

public sealed class CampaignRunState
{
    public string CampaignId { get; set; } = "";
    public int ChapterIndex { get; set; }
    public string Phase { get; set; } = "case";
    public string? CurrentCaseId { get; set; }
    public CaseRunState? CaseState { get; set; }
    public List<Dictionary<string, object?>> CompletedEndings { get; set; } = [];
    public List<string> CampaignFlags { get; set; } = [];
    public Dictionary<string, int> FactionStandingDeltas { get; set; } = [];
    public CampaignHubState Hub { get; set; } = new();
    public int CorruptionTotal { get; set; }
    public int FractureTotal { get; set; }
    public int Seals { get; set; }
    public Dictionary<string, object?>? Epilogue { get; set; }
    public bool Completed { get; set; }
    public List<Dictionary<string, object?>> StepLog { get; set; } = [];
}
```

`CampaignHubState.Party` is the sole member store. `ListMembers()` rebuilds dictionaries from live `PartyMember` snapshots on every call. `Stash` / `Notes` read and write through `Party`.

`AttachParty(null)` throws `DowntimeException("invalid_party", ...)`.

### 2.5 Investigation / requisition

```csharp
public sealed class Clue
{
    public required string Id { get; set; }
    public string Title { get; set; } = "";
    public string Category { get; set; } = "physical";
    public string Source { get; set; } = "";
    public List<string> LinkedLeadIds { get; set; } = [];
}

public sealed class Lead
{
    public required string Id { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = "uninvestigated";
    public int RequiredClueCount { get; set; } = 1;
    public List<string> PrerequisiteClueIds { get; set; } = [];
    public bool Covert { get; set; }
    public string SkillId { get; set; } = "awareness";
    public string? ClueOnSuccess { get; set; }
    public string? InsightClueId { get; set; }
}

public sealed class HeatEvent
{
    public string EventId { get; set; } = "";
    public int Delta { get; set; }
    public string Reason { get; set; } = "";
    public int Heat { get; set; }
    public int Clock { get; set; }
    public int Discretion { get; set; }
}

public sealed class InvestigationState
{
    public int Discretion { get; set; } = 50;
    public List<Clue> Clues { get; set; } = [];
    public List<Lead> Leads { get; set; } = [];
    public List<HeatEvent> HeatEvents { get; set; } = [];
    public int Heat { get; set; }
    public int Clock { get; set; }
    public string CaseId { get; set; } = "";
    public string ConclusionLeadId { get; set; } = "";
    public List<string> RequiredLeadIds { get; set; } = [];
    public List<Clue> ClueCatalog { get; set; } = [];
}

public sealed record DiscretionBand(
    string Id, string Label, int Min, int Max,
    int CovertModifier, int RequisitionModifier, int Discretion);

public sealed record DiscretionAdjustResult(
    int Old, int Discretion, int Delta, string BandId, string BandLabel,
    int CovertModifier, int RequisitionModifier, string Reason,
    string? EventId = null, int Heat = 0, int Clock = 0);

public sealed record RequisitionResult(
    bool Success, int Roll, int Target, int Dos, int Dof,
    string ItemId, int DiscretionDelta, int PeerBonus, int StreetwiseBonus,
    string Availability, int AvailabilityModifier, int SealBonus,
    int ScrutinyModifier, int CraftsmanshipModifier, int QuantityModifier,
    IReadOnlyList<string> Inventory);

public sealed record CaseProgress(
    int ClueCount,
    IReadOnlyList<string> ClueIds,
    IReadOnlyList<string> ResolvedLeads,
    IReadOnlyList<string> ActiveLeads,
    IReadOnlyList<string> UninvestigatedLeads,
    IReadOnlyList<string> DeadEndLeads,
    bool RequiredResolved,
    bool ConclusionUnlocked,
    bool CaseComplete,
    int Heat, int Clock, int Discretion);

public sealed record InvestigationResult(
    bool Success, int Roll, int Target, int Dos, int Dof,
    string LeadId, string SkillId, string LeadStatus,
    string? ClueId, string? InsightClueId,
    int CovertModifier, int ConditionModifier,
    CaseProgress Progress);
```

`InvestigationState` is a separate board from `CaseRunState`. The port keeps both. It does not merge them.

### 2.6 Constants (public, current values)

`CaseEngine`: `AssistBonusPer = 10`, `AssistCap = 2`, `AssistBonusMax = 20`, `DiscretionMin = 0`, `DiscretionMax = 100`, `DiscretionDefault = 50`, `SealsMin = 0`. Difficulties: `routine`, `standard`, `perilous`, `deadly`.

`Campaign`: `DiscretionMin/Max = 0/100`, `SwayMin/Max = 0/100`, `HeatMin/Max = 0/20`, `MeterMin/Max = 0/100`, `SealsMin = 0`. Chapter types: `case`, `downtime`, `epilogue`. Phases: those plus `complete`. Expected chapter order: case, downtime, case, downtime, case, epilogue. Factions: `lanternate_curia`, `dock_guilds`, `cinder_parishes`, `ash_brokers`, `hollow_watchers`.

### 2.7 Private RNG helper owned by Campaign

```csharp
// Campaign.cs today; stays Campaign-private after the split.
sealed class MeterLcg : IRng
{
    public uint State { get; set; }
    public MeterLcg(uint seed);
    public int RandInt(int minInclusive, int maxInclusive);
}
```

`MeterLcg` is **not** `LcgRng`. It stores the seed unmasked and advances with `Lcg.LcgNext`. Inverted bounds throw `CampaignException("invalid_rng", ...)`.

### 2.8 Immutability summary

| Object | Mutability | Who mutates |
|---|---|---|
| Catalog `JsonElement` / `CampaignCatalog` / `DowntimeCatalog` | Immutable after load | Nobody in Campaign |
| `CaseRunState` and nested case objects | Mutable | `CaseEngine` |
| `CampaignRunState` | Mutable | `Campaign` |
| `CampaignHubState` and nested hub collections | Mutable | `Downtime` and `Campaign` |
| `InvestigationState` and nested clue/lead objects | Mutable | `Investigation` |
| Result records (`DiscretionBand`, `RequisitionResult`, …) | Immutable records | Constructed, not edited |
| `CaseChoiceResult` / `CaseTestResult` | Mutable classes (current) | Constructed by CaseEngine; keep mutable |

---

## 3. State machines

### 3.1 Case run

```mermaid
stateDiagram-v2
    [*] --> InScene: StartCase
    InScene --> InScene: ApplyChoice non-skill / success / fail committed
    InScene --> PendingReroll: ApplyChoice failed skill and lanternSparks >= 1 and choice not in RerolledChoices
    PendingReroll --> InScene: DeclineReroll
    PendingReroll --> InScene: RerollChoice
    PendingReroll --> PendingReroll: ApplyChoice same pending choiceId / choice_unavailable
    PendingReroll --> InScene: ApplyChoice other choice auto-declines then applies
    InScene --> PendingEncounter: committed effects start unresolved encounter
    PendingEncounter --> PendingEncounter: GetAvailableChoices returns empty
    PendingEncounter --> InScene: ResolvePendingEncounter victory
    PendingEncounter --> PendingEncounter: ResolvePendingEncounter defeat or retreated
    InScene --> Completed: EnterScene ending
    PendingReroll --> Completed: decline/reroll lands on ending
    Completed --> [*]
```

| State | Meaning | Events | Guard | Next |
|---|---|---|---|---|
| `InScene` | `Completed == false`, `PendingReroll == null`, `PendingEncounter == null` | `ApplyChoice` | choice available | `InScene`, `PendingReroll`, `PendingEncounter`, or `Completed` |
| `PendingReroll` | `PendingReroll != null` | `DeclineReroll` | pending scene equals current scene | commit failure branch |
| `PendingReroll` | same | `RerollChoice` | `lanternSparks >= 1`; choice not already rerolled; pending scene equals current | commit new test |
| `PendingReroll` | same | `ApplyChoice(pending.ChoiceId)` | always | stay; `choice_unavailable` |
| `PendingReroll` | same | `ApplyChoice(other)` | other choice available after auto-decline | decline first, then apply |
| `PendingEncounter` | `PendingEncounter != null` | `GetAvailableChoices` | always | `[]` |
| `PendingEncounter` | same | `ResolvePendingEncounter("victory")` | pending set; outcome legal | clear pending; record encounter/conflict ids |
| `PendingEncounter` | same | `ResolvePendingEncounter("defeat"\|"retreated")` | pending set; outcome legal | pending stays |
| `Completed` | `Completed == true` | `ApplyChoice` | always | `case_completed` |
| `Completed` | same | `GetAvailableChoices` | always | `[]` |

Terminal case state: `Completed == true` with `EndingId` and `Debrief` set. Ending scenes offer no choices.

`ApplyChoice` does **not** itself reject a pending encounter before looking up the choice; availability is empty, so the later `choice_unavailable` guard fires if the choice is otherwise found.

Skill checks require caller-supplied `roll` and `target`. Missing either throws `missing_roll` / `missing_target`. Campaign does not roll.

### 3.2 Campaign chapter runner

```mermaid
stateDiagram-v2
    [*] --> CasePhase: StartCampaign / BeginCurrentCase
    CasePhase --> CasePhase: ApplyCampaignChoice / Decline / Reroll with settleOnComplete false or case incomplete
    CasePhase --> DowntimePhase: SettleCompletedCase after case 1 or 2
    CasePhase --> EpilogueEval: SettleCompletedCase after case 3
    DowntimePhase --> DowntimePhase: AssignCampaignDowntime
    DowntimePhase --> CasePhase: ResolveCampaignDowntime after first downtime
    DowntimePhase --> CasePhase: ResolveCampaignDowntime after second downtime
    EpilogueEval --> Complete: EvaluateEpilogue
    Complete --> [*]
```

| State (`Phase`) | Guard to enter | Events | Next |
|---|---|---|---|
| `case` | chapter type `case`; campaign not completed | `BeginCurrentCase` | stays `case`; creates `CaseState` if missing or previous case completed |
| `case` | `CaseState` active | `ApplyCampaignChoice` / `DeclineCampaignReroll` / `RerollCampaignChoice` | stays `case` unless settle runs |
| `case` | `CaseState.Completed` | `SettleCompletedCase` | chapter++ ; next type |
| `downtime` | chapter type `downtime` | `AssignCampaignDowntime` | stays `downtime` |
| `downtime` | every living active member assigned | `ResolveCampaignDowntime` | chapter++; next `case` |
| `epilogue` | chapter type `epilogue`; `CompletedEndings.Count >= 3` | `EvaluateEpilogue` (also auto-run by `AdvanceChapter`) | `complete` |
| `complete` | `Completed == true` | any mutating campaign call | `campaign_completed` |

Terminal campaign state: `Phase == "complete"` and `Completed == true`. Epilogue evaluation sets both even if `ChapterIndex` still points at the epilogue chapter.

`StartCampaign` always calls `BeginCurrentCase` after building the hub.

If `BeginCurrentCase` finds a non-completed `CaseState`, it returns that state and does not restart the case.

### 3.3 Downtime cycle (hub, not campaign phase)

Hub cycle is independent of campaign `Phase` when `Downtime.ResolveDowntimeCycle` is called directly. Campaign wraps it with phase guards.

```mermaid
stateDiagram-v2
    [*] --> HubIdle: CreateHub
    HubIdle --> HubAssigned: AssignDowntimeAction
    HubAssigned --> HubAssigned: AssignDowntimeAction another member
    HubAssigned --> HubIdle: ResolveDowntimeCycle
    HubIdle --> HubIdle: UpgradeSafehouse / InstallUpgrade / SpendMemberXp
```

| State | Guard | Event | Result |
|---|---|---|---|
| HubIdle | member exists, not Dead | `AssignDowntimeAction` | assignment stored |
| HubAssigned | every living active member has an assignment | `ResolveDowntimeCycle` | upkeep, heat decay, member actions, `Cycle += 1`, assignments cleared |
| HubAssigned | any living active member missing assignment | `ResolveDowntimeCycle` | `missing_assignment`; no mutation of cycle |

Dead members cannot be assigned (`member_dead`). Resolve skips Dead or inactive members with `skipped: true`.

---

## 4. Invariants

Tests may cite these ids.

**Campaign-INV-01.** `GetAvailableChoices` returns `[]` when `CaseRunState.Completed` is true. (`CaseEngine.cs:528`)

**Campaign-INV-02.** `GetAvailableChoices` returns `[]` while `PendingEncounter` is set. (`CaseEngine.cs:526-529`, blueprint B15)

**Campaign-INV-03.** `GetAvailableChoices` returns `[]` on an ending scene.

**Campaign-INV-04.** A choice is omitted when any `requires_flags` / `requires_clues` is missing, any `forbids_flags` / `forbids_clues` is present, `Discretion < min_discretion`, `Seals < min_seals`, `Heat < min_heat`, or `Heat > max_heat`.

**Campaign-INV-05.** The pending-reroll choice id is omitted from `GetAvailableChoices` while that pending reroll belongs to the current scene. (`CaseEngine.cs:537-545`)

**Campaign-INV-06.** A resolved non-navigation choice is omitted. A resolved navigation choice (any target scene other than the current scene) stays available. (`CaseEngine.cs:520-547`)

**Campaign-INV-07.** A non-skill choice whose encounter is already in `ResolvedEncounters` or `ResolvedConflicts` is omitted. Skill-check choices are never hidden by this rule. (`CaseEngine.cs:626-633`)

**Campaign-INV-08.** Assist bonus is `min(20, min(2, max(0, qualifiedAssistants)) * 10)`. (`CaseEngine.cs:168-172`)

**Campaign-INV-09.** Case test roll `1` always succeeds and is a critical success. Roll `100` always fails and is a critical failure. Other rolls use `Dice.ResolveTest`. Rolls outside `1..100` throw `invalid_roll`. (`CaseEngine.cs:174-210`)

**Campaign-INV-10.** Final case-test target is `callerTarget + skill_check.modifier (default 0) + AssistBonus`. (`CaseEngine.cs:691-698`)

**Campaign-INV-11.** A failed skill check with `lanternSparks >= 1` and the choice not in `RerolledChoices` sets `PendingReroll` and does **not** apply branch effects or leave the scene. Narrative is the failure text. (`CaseEngine.cs:838-862`)

**Campaign-INV-12.** `RerollChoice` requires `lanternSparks >= 1`, a pending reroll, matching scene, and an unused reroll for that choice. It spends exactly 1 spark in the result (`SparksSpent = 1`) and does **not** decrement any `MemberSnapshot.SparksCurrent`. (`CaseEngine.cs:797-814`)

**Campaign-INV-13.** `DeclineReroll` commits the stored failure test. (`CaseEngine.cs:783-794`)

**Campaign-INV-14.** Choosing a different choice while a reroll is pending auto-declines first, then applies the new choice. (`CaseEngine.cs:821-826`)

**Campaign-INV-15.** Case Discretion stays in `0..100`. Seals never go below 0. Heat on `StartCase` is `max(0, heat)` with no upper clamp. (`CaseEngine.cs:439-448`)

**Campaign-INV-16.** Case effects never write `CaseRunState.Heat`. Heat gates use the value already on the case state.

**Campaign-INV-17.** `ApplyEffects` starts a pending encounter only when that encounter/conflict is not already resolved. (`CaseEngine.cs:655-657`)

**Campaign-INV-18.** `ResolvePendingEncounter` accepts only `victory`, `defeat`, `retreated`. Only `victory` clears pending and records ids. Defeat and retreat leave the encounter pending. (`CaseEngine.cs:555-571`)

**Campaign-INV-19.** Entering an ending scene sets `Completed`, `EndingId`, and `Debrief` from that scene. (`CaseEngine.cs:666-678`)

**Campaign-INV-20.** A non-navigation choice that stays on the same scene is marked resolved. (`CaseEngine.cs:752-753`)

**Campaign-INV-21.** `SceneText` returns the first `text_variants` entry whose flag/clue gates pass; otherwise the scene `text`. Non-object variants are skipped. (`CaseEngine.cs:459-478`)

**Campaign-INV-22.** Emberreach catalogs must chain exactly `case, downtime, case, downtime, case, epilogue`. (`Campaign.cs:186-202`)

**Campaign-INV-23.** Each campaign case needs at least three endings and at least nine scenes. (`Campaign.cs:214-215`)

**Campaign-INV-24.** Epilogue tiers need at least four outcomes, exactly one fallback, and at least four distinct titles. (`Campaign.cs:254-275`)

**Campaign-INV-25.** `StartCampaign` clamps Discretion to `0..100`, Seals to `>= 0`, Heat starts at 0 when Campaign creates the hub, and every faction id is present in `FactionStanding` and `FactionStandingDeltas`. (`Campaign.cs:524-561`)

**Campaign-INV-26.** `BeginCurrentCase` copies campaign flags onto the case, applies previous-ending `bonus_clues` / `add_flags` / `discretion_shift` / `sway_stipend`, starts the case with hub Heat and campaign Seals, then writes case Discretion back to the hub. (`Campaign.cs:499-521`)

**Campaign-INV-27.** After `ApplyCampaignChoice`, hub Discretion equals case Discretion, case Heat equals hub Heat, and campaign Seals equal case Seals. (`Campaign.cs:647-649`)

**Campaign-INV-28.** After `DeclineCampaignReroll` or `RerollCampaignChoice`, hub Discretion and campaign Seals are copied; case Heat is **not** overwritten. (`Campaign.cs:671-672`, `:694-695`)

**Campaign-INV-29.** Default `settleOnComplete` is true on the three campaign choice methods. When true and the case is completed, `SettleCompletedCase` runs before return.

**Campaign-INV-30.** Settling writes hub Discretion from the case, adds `debrief.SwayReward + case.SwayDelta` to hub Sway clamped `0..100`, applies ending `heat_delta` clamped `0..20`, applies faction deltas through `Downtime.AdjustFactionStanding`, adds case corruption/fracture deltas to campaign totals, runs `ApplyCaseMeters`, awards debrief XP to every hub member, copies case Seals, appends `case_settled`, then advances the chapter. (`Campaign.cs:581-636`)

**Campaign-INV-31.** `ApplyCaseMeters` walks hub members in `ListMembers` order. Positive deltas call Rules gain methods with one shared `MeterLcg`. Negative deltas call Rules reduce methods and draw nothing. (`Campaign.cs:331-380`)

**Campaign-INV-32.** `MeterSeed` is `((uint)hub.Seed) XOR Fnv1a32("{CampaignId}:{Cycle}:case_meters")` with **no** modulus mask. (`Campaign.cs:382-383`)

**Campaign-INV-33.** `CellMeters` reports the max of campaign totals and every member snapshot’s corruption/fracture, plus whether any member is Lost-to-Hollow or mind-shattered. (`Campaign.cs:476-496`)

**Campaign-INV-34.** Epilogue is locked until three endings exist (`epilogue_locked`). If any member is lost or shattered, or retinue corruption `>= 50`, or retinue fracture `>= 50`, the forced id is `hollow_collapse` when corruption `>= 50` or lost, otherwise `hollow_collapse_fracture`. Missing forced id falls back to `epilogue_tiers[0]`. (`Campaign.cs:780-808`)

**Campaign-INV-35.** Otherwise epilogue tiers are ranked by priority descending, then id ordinal ascending. Fallback tiers match. Non-fallback tiers fail if lost/shattered. First match wins. No match throws `epilogue_unresolved`. (`Campaign.cs:741-825`)

**Campaign-INV-36.** Assign/resolve campaign downtime require `Phase == "downtime"` and a living campaign.

**Campaign-INV-37.** Hub Sway, Discretion, and Heat stay inside catalog min/max after downtime spends, recoveries, and cycle resolution.

**Campaign-INV-38.** Safe House upgrade may advance only to the next rank. Installed upgrades must be unique, meet `min_tier`, and fit free slots. (`Downtime.cs:687-724`)

**Campaign-INV-39.** Unpaid upkeep sets `UpkeepUnpaid`, adds `unpaid_upkeep_heat`, and grants **no** tier/upgrade bonuses that cycle. Paid upkeep clears the flag and subtracts upkeep from Sway. (`Downtime.cs:871-887`, `:786`)

**Campaign-INV-40.** Passive heat decay always applies, including unpaid cycles: `passive_heat_decay + heat_decay bonus`. (`Downtime.cs:890-892`)

**Campaign-INV-41.** Downtime d100 is two draws: `RandInt(0,9)*10 + RandInt(1,10)`. (`Downtime.cs:815`)

**Campaign-INV-42.** Cycle RNG seed is masked CycleSeed. Affliction RNG seed is `CycleSeed XOR Fnv1a32("{CampaignId}:{Cycle}:affliction")`, then constructed as `LcgRng`. (`Downtime.cs:488-494`, `:897-899`)

**Campaign-INV-43.** `PickRumor` sorts rumor ids ordinal, advances LCG once, maps inclusive `0..count-1`. (`Downtime.cs:845-850`)

**Campaign-INV-44.** `LcgRng.RandInt` advances then maps. Seed is `(uint)seed & modulus_mask`. (`Downtime.cs:22-34`)

**Campaign-INV-45.** `Downtime.Fnv1a32` / `LcgNext` ignore catalog constants after resolving the catalog; they call `Lcg.*`. (`Downtime.cs:474-483`)

**Campaign-INV-46.** Investigation requisition target is `Sway + availability + talent + seal + scrutiny + craftsmanship + quantity + modifier`. Success adds the item only if it is not already in inventory. (`Investigation.cs:249-253`)

**Campaign-INV-47.** Official channel talent bonus is peer+street; street channel uses street only. Both peer and street totals are still reported. (`Investigation.cs:405-420`)

**Campaign-INV-48.** Covert lead failure adds `failed_covert_heat` (default 1). `DegreesOfFailure >= 3` marks the lead `dead_end`. (`Investigation.cs:356-362`)

**Campaign-INV-49.** Insight clue is granted only on success with `DegreesOfSuccess >= extra_insight_dos` (default 2) and a non-empty `InsightClueId`. (`Investigation.cs:348-351`)

**Campaign-INV-50.** `AddClue` is idempotent by clue id. `CheckCaseProgress` may flip a lead to `resolved` when prerequisites and linked-clue counts are met. (`Investigation.cs:260-301`)

**Campaign-INV-51.** Export/import of case and campaign progress round-trips every current key listed in §5. Import applies the same legacy-id rewrite the current `SaveLoad.NormalizeLegacyId` path applies. (`CaseEngine.cs:990-1108`, `Campaign.cs:878-948`)

**Campaign-INV-52.** `ExportCaseProgressJson` uses `JsonSerializer.Serialize`. `ExportCampaignProgressJson` uses `SaveLoad.CanonicalJson`. Those two encodings stay different. (`CaseEngine.cs:987-988`, `Campaign.cs:875-876`)

**Campaign-INV-53.** `CaseEngine.StartCase` / loaders do not draw RNG. Case tests consume caller-supplied rolls only.

**Campaign-INV-54.** Campaign never starts a tactical encounter and never writes encounter RNG.

**Campaign-INV-55.** `ResolveMemberTest` loads rules with `ResolveRules(null)` and therefore ignores the `dataDir` argument passed to `ResolveDowntimeCycle`. (`Downtime.cs:817-819`)

**Campaign-INV-56.** Recuperate on a Dead snapshot does not change wounds. Fatigue and critical damage still update. (`Downtime.cs:964-970`)

**Campaign-INV-57.** `lay_low` success stacks at most `stack_cap` (default 2) times per cycle. Further successes apply nothing. Failure always applies `discretion_fail_loss`. (`Downtime.cs:1035-1051`)

**Campaign-INV-58.** `field_maintenance` restock walks `consumable_restock` by `index % count` and adds each id to both member inventory and hub stash. (`Downtime.cs:1090-1097`)

**Campaign-INV-59.** `CreateHub` with a null party builds `Party.NewParty()`. If `sway` is null and the retinue has members, hub Sway starts from `Members[0].Snapshot.Sway`. (`Downtime.cs:616-630`)

**Campaign-INV-60.** Public method `Campaign.CellMeters` keeps that exact name and return keys `corruption`, `fracture`, `lost_to_hollow`, `mind_shattered`.

---

## 5. Public API header

Unless noted, methods mutate the state argument and throw the listed exception types. Preconditions that fail throw; they do not return error dictionaries, except where the current method returns a dictionary that includes `"ok": true`.

Shared postcondition: on throw, callers must not assume partial mutation is rolled back. Current code does not snapshot-rollback. Keep that.

### 5.1 CaseEngine

```csharp
public static string DefaultDataDir();
```
- Pre: a parent of `AppContext.BaseDirectory` contains `data/cases/ash_ledger.json`.
- Post: returns that `data` directory.
- Errors: `FileNotFoundException` with the current message.

```csharp
public static int AssistBonus(int qualifiedAssistants);
```
- Post: Campaign-INV-08. No throw.

```csharp
public static CaseTestResult ResolveCaseTest(int roll, int target);
```
- Pre: none beyond roll range.
- Post: Campaign-INV-09. Does not fill LeadTarget / Modifier / Assist fields (those stay 0).
- Errors: `CaseEngineException("invalid_roll")`.

```csharp
public static string ChoiceNarrative(JsonElement choice, bool? success);
```
- Post: skill check → trimmed branch `text` or `""`; else trimmed `outcome_text`; else trimmed `effects.text`; else `""`.

```csharp
public static JsonElement ValidateCase(JsonElement payload);
public static JsonElement LoadCase(string? path = null);
public static JsonElement ValidateCaseAgainstBestiary(JsonElement caseDef, BestiaryCatalog? bestiary = null);
```
- Pre: payload is a case object with id, title, start_scene, scenes.
- Post: returns the same payload element after validation. Load reads `path` or `data/cases/ash_ledger.json`.
- Errors: `CaseEngineException` codes currently thrown, including `invalid_payload`, `missing_id`, `missing_title`, `missing_start_scene`, `invalid_scenes`, `invalid_scene`, `scene_id_mismatch`, `duplicate_scene`, `unknown_start_scene`, `invalid_clues`, `invalid_clue`, `missing_scene_title`, `missing_scene_text`, `invalid_choices`, `invalid_debrief`, `ending_has_choices`, `scene_without_choices`, `invalid_choice`, `missing_choice_id`, `duplicate_choice`, `missing_choice_label`, `invalid_gating`, `invalid_skill_check`, `missing_branch`, `missing_next_scene`, `unknown_next_scene`, `invalid_effects`, `invalid_encounter`, `invalid_narrative`, `no_ending`, `unknown_adversary`.
- `ValidateCaseAgainstBestiary`: null bestiary loads `Bestiary.LoadBestiary()`.

```csharp
public static CaseRunState StartCase(JsonElement caseDef, int discretion = 50, int seals = 0, int heat = 0);
```
- Pre: case validates.
- Post: current scene = start; visited = [start]; Discretion clamped; Seals floored at 0; Heat = max(0, heat); empty flags/clues/logs.
- Errors: validation codes.

```csharp
public static string SceneText(JsonElement scene, CaseRunState state);
```
- Post: Campaign-INV-21. Does not mutate state.

```csharp
public static CasePendingReroll? GetPendingReroll(CaseRunState state);
```
- Post: null or a deep clone.

```csharp
public static List<JsonElement> GetAvailableChoices(JsonElement caseDef, CaseRunState state);
```
- Post: Campaign-INV-01 through INV-07. Order follows scene choice array order.
- Errors: `unknown_scene`.

```csharp
public static Dictionary<string, object?> ResolvePendingEncounter(CaseRunState state, string outcome = "victory");
```
- Pre: pending set; outcome in {victory, defeat, retreated}.
- Post: Campaign-INV-18. Return keys: `ok`, `outcome`, `pending_encounter`, `resolved_encounters`, `resolved_conflicts`.
- Errors: `no_pending_encounter`, `invalid_outcome`.

```csharp
public static CaseChoiceResult ApplyChoice(JsonElement caseDef, CaseRunState state, string choiceId,
    int? roll = null, int? target = null, int qualifiedAssistants = 0, int lanternSparks = 0);
```
- Pre: case not completed.
- Post: Campaign-INV-10, INV-11, INV-14, INV-17, INV-19, INV-20. Result.State is the mutated state.
- Errors: `case_completed`, `choice_unavailable`, `unknown_choice`, `unknown_scene`, `missing_roll`, `missing_target`, `invalid_roll`.

```csharp
public static CaseChoiceResult DeclineReroll(JsonElement caseDef, CaseRunState state);
```
- Errors: `no_pending_reroll`, `choice_unavailable`, `unknown_choice`.

```csharp
public static CaseChoiceResult RerollChoice(JsonElement caseDef, CaseRunState state, int? roll = null, int? target = null,
    int qualifiedAssistants = 0, int lanternSparks = 0);
```
- If `target` is null, uses `pending.LeadTarget`.
- Errors: `no_pending_reroll`, `no_lantern_sparks`, `reroll_spent`, `choice_unavailable`, `missing_roll`, `missing_target`, `invalid_roll`.

```csharp
public static Dictionary<string, object?> ExportCaseProgress(CaseRunState state);
public static string ExportCaseProgressJson(CaseRunState state);
public static CaseRunState ImportCaseProgress(JsonElement data);
public static CaseRunState ImportCaseProgressJson(string json);
```
- Export keys, in current insertion order: `case_id`, `current_scene_id`, `visited_scenes`, `flags`, `clues_found`, `discretion`, `heat`, `seals`, `sway_delta`, `corruption_delta`, `fracture_delta`, `pending_encounter`, `completed`, `ending_id`, `debrief`, `step_log`, `resolved_choices`, `pending_reroll`, `rerolled_choices`, `resolved_encounters`, `resolved_conflicts`.
- Encounter dict omits `map_id` when empty. Conflict id falls back to encounter id.
- Import defaults: missing discretion → 50 clamped; missing seals → 0; missing heat → 0; heat floored at 0.
- Errors: `invalid_progress`. JSON parse errors propagate.

### 5.2 Campaign

```csharp
public static string DefaultDataDir(); // CaseEngine.DefaultDataDir()
public static CampaignCatalog ValidateCampaign(JsonElement payload, string? dataDir = null, BestiaryCatalog? bestiary = null);
public static CampaignCatalog LoadCampaign(string? path = null, string? dataDir = null, BestiaryCatalog? bestiary = null);
```
- Load default path: `{dataDir}/campaigns/emberreach_arc.json`.
- Errors: `CampaignException` codes including `invalid_payload`, `missing_id`, `missing_title`, `invalid_chapters`, `invalid_chapter`, `missing_chapter_id`, `duplicate_chapter`, `missing_chapter_type`, `invalid_chapter_type`, `invalid_chapter_order`, `missing_case_id`, `missing_case_path`, `missing_case_file`, `case_id_mismatch`, `invalid_case_endings`, `invalid_case_scenes`, `duplicate_case`, `invalid_outcomes`, `missing_outcomes`, `missing_ending_outcome`, `invalid_modifiers`, `invalid_epilogue`, `duplicate_epilogue`. CaseEngine / bestiary errors propagate.

```csharp
public static JsonElement CurrentChapter(CampaignCatalog campaign, CampaignRunState state);
```
- Errors: `invalid_chapter` if index out of range.

```csharp
public static Dictionary<string, object?> ApplyCaseMeters(CampaignHubState hub, int corruptionDelta, int fractureDelta, string? dataDir = null);
```
- Post: Campaign-INV-31, INV-32. Return keys: `corruption_delta`, `fracture_delta`, `members`, `summary`.
- Reloads `GameData` from `dataDir` or default.

```csharp
public static Dictionary<string, object?> CellMeters(CampaignRunState state);
```
- Post: Campaign-INV-33, INV-60.

```csharp
public static CaseRunState BeginCurrentCase(CampaignCatalog campaign, CampaignRunState state);
```
- Errors: `campaign_completed`, `not_case_chapter`, `invalid_chapter`, `invalid_modifiers`.

```csharp
public static CampaignRunState StartCampaign(CampaignCatalog campaign, CampaignHubState? hub = null, int discretion = 50,
    int seals = 0, int seed = 1, int? sway = null, object? party = null, string? campaignId = null, string? dataDir = null);
```
- Re-validates `campaign.Root`. Loads bestiary and downtime from `dataDir`.
- `party` may be `RetinueParty`, `Dictionary<string, object?>`, or other values accepted by `Downtime.CreateHub`.
- If `hub` is non-null, it is round-tripped through serialize/deserialize, then party attach may replace `Party`.
- Post: chapter 0, phase `case`, first case begun.

```csharp
public static Dictionary<string, object?> SettleCompletedCase(CampaignCatalog campaign, CampaignRunState state);
```
- Errors: `no_active_case`, `case_incomplete`.
- Post: Campaign-INV-30. Returns the ending record, including `meter_events` and `meter_summary`.

```csharp
public static Dictionary<string, object?> ApplyCampaignChoice(..., bool settleOnComplete = true);
public static Dictionary<string, object?> DeclineCampaignReroll(..., bool settleOnComplete = true);
public static Dictionary<string, object?> RerollCampaignChoice(..., bool settleOnComplete = true);
```
- Errors: `campaign_completed`, `not_case_chapter`, `no_active_case`, plus CaseEngine errors.
- Apply return keys: `ok`, `choice_id`, `narrative`, `settled`, `pending_reroll`, `state`.
- Decline return keys: `ok`, `choice_id`, `narrative`, `settled`, `state`.
- Reroll return keys: `ok`, `choice_id`, `narrative`, `settled`, `sparks_spent`, `state`.
- `state` is the same `CampaignRunState` instance.

```csharp
public static Dictionary<string, object?> AssignCampaignDowntime(CampaignRunState state, string memberId, string actionId,
    string? factionId = null, string? skillId = null, string? dataDir = null);
public static Dictionary<string, object?> ResolveCampaignDowntime(CampaignCatalog campaign, CampaignRunState state);
```
- Resolve appends `downtime_resolved` then advances the chapter.

```csharp
public static Dictionary<string, object?> EvaluateEpilogue(CampaignCatalog campaign, CampaignRunState state);
```
- Errors: `epilogue_locked`, `epilogue_unresolved`.
- Post: Campaign-INV-34, INV-35. Sets `Epilogue`, `Phase = complete`, `Completed = true`.

```csharp
public static Dictionary<string, object?> ExportCampaignProgress(CampaignRunState state);
public static string ExportCampaignProgressJson(CampaignRunState state);
public static CampaignRunState ImportCampaignProgress(JsonElement data, string? dataDir = null);
public static CampaignRunState ImportCampaignProgressJson(string json, string? dataDir = null);
```
- Export keys: `campaign_id`, `chapter_index`, `phase`, `current_case_id`, `case_progress`, `completed_endings`, `campaign_flags`, `faction_standing_deltas`, `hub`, `corruption_total`, `fracture_total`, `seals`, `epilogue`, `completed`, `step_log`.
- Import: unknown phase rejected; chapter_index `>= 0`; missing totals → 0; seals floored at 0; missing faction deltas filled with 0 for the five faction ids; extra faction keys in the payload are kept.
- `dataDir` null → downtime catalog default path inside `DeserializeHub`.

### 5.3 Downtime / hub

```csharp
public static string DefaultDataDir();
public static DowntimeCatalog LoadDowntime(string? path = null);
public static DowntimeCatalog LoadDowntimeFromDirectory(string dataDir);
internal static DowntimeCatalog ResolveCatalog(DowntimeCatalog? data, string? dataDir = null);
public static DowntimeCatalog ValidateDowntime(JsonElement payload);
```
- Keep `ResolveCatalog` internal.

```csharp
public static uint Fnv1a32(string text, DowntimeCatalog? data = null, string? dataDir = null);
public static uint LcgNext(uint state, DowntimeCatalog? data = null, string? dataDir = null);
public static int LcgNext(int state, DowntimeCatalog? data = null);
public static JsonElement TierById(DowntimeCatalog catalog, string tierId);
public static List<string> FactionIds(DowntimeCatalog catalog);
public static Dictionary<string, object?> GetFactionTier(int standing, DowntimeCatalog? data = null, string? dataDir = null);
public static Dictionary<string, object?> MemberRecord(object member);
```
- `MemberRecord` accepts `PartyMember` or `Dictionary<string, object?>`. Snapshot source order: `snapshot`, else `character`, else the payload if it contains `homeworld_id`, else empty. Default role `acolyte`, formation `mid`, active true.
- Errors: `invalid_member`, `unknown_tier`, `invalid_reputation`.

```csharp
public static CampaignHubState CreateHub(object? party = null, IDictionary<string, object?>? investigationState = null,
    string campaignId = "campaign", int seed = 1, int? sway = null, DowntimeCatalog? data = null,
    IDictionary<string, List<string>>? damagedGear = null, string notes = "", string? dataDir = null);

public static CampaignHubState HubFromSave(object save, int seed = 1, DowntimeCatalog? data = null,
    CampaignHubState? existingHub = null, string? dataDir = null);

public static Dictionary<string, object?> InvestigationPatch(CampaignHubState hub);
public static Dictionary<string, object?> SerializeHub(CampaignHubState hub);
public static CampaignHubState DeserializeHub(object payload, DowntimeCatalog? data = null, string? dataDir = null);
```
- `InvestigationPatch` returns `{ discretion, heat }` only.
- `DeserializeHub` accepts a dictionary or a JSON object string.
- `HubFromSave` currently calls Persistence deserialize. Keep the public signature. See open questions.

```csharp
public static Dictionary<string, object?> UpgradeSafehouse(...);
public static Dictionary<string, object?> InstallUpgrade(...);
public static Dictionary<string, object?> AssignDowntimeAction(CampaignHubState hub, string memberId, string actionId,
    string? factionId = null, string? skillId = null, DowntimeCatalog? data = null, string? dataDir = null);
public static Dictionary<string, object?> AdjustFactionStanding(...);
public static Dictionary<string, object?> ResolveDowntimeCycle(CampaignHubState hub, DowntimeCatalog? data = null, string? dataDir = null);
public static Dictionary<string, object> ListMemberAdvances(...);
public static Dictionary<string, object?> SpendMemberXp(CampaignHubState hub, string memberId, string kind, string advanceId,
    GameData? data = null, string? dataDir = null);
```
- Assign: `drill_and_study` fills empty skill from `default_skill_id` or action `skill_id`. `cultivate_contacts` requires a known faction (`requires_faction`).
- Spend kinds: `characteristic`, `skill`, `talent`. Characteristic buy uses the Entities play-path API (`BuyCharacteristicAdvance`), not legacy `AdvanceCharacteristic`.
- Errors: `unknown_member`, `member_dead`, `unknown_action`, `invalid_faction`, `invalid_upgrade_path`, `insufficient_sway`, `invalid_sway`, `duplicate_upgrade`, `unknown_upgrade`, `tier_too_low`, `slots_full`, `missing_assignment`, `missing_career`, `unknown_advance_kind`, `advance_rejected`, `invalid_payload`, plus catalog validation codes.

`LcgRng` public surface stays:

```csharp
public sealed class LcgRng : IRng
{
    public uint State { get; set; }
    public LcgRng(int seed, DowntimeCatalog catalog);
    public int RandInt(int minInclusive, int maxInclusive);
}
```

After Rng extraction the type lives in Rng; Campaign still constructs `new LcgRng(seed, catalog)`.

### 5.4 Investigation

```csharp
public static string Norm(string value);
public static void EnsureInvestigationState(MemberSnapshot character, GameData? data = null);
public static bool OwnedTalent(MemberSnapshot character, string talentId, string talentName);
public static InvestigationState NewInvestigationState(GameData data, JsonElement? caseTemplate = null, int? discretion = null);
public static DiscretionBand GetDiscretionBand(int discretion, GameData data);
public static DiscretionAdjustResult AdjustDiscretion(InvestigationState investigationState, int delta, GameData data, string reason = "");
public static DiscretionAdjustResult ApplyDiscretionEvent(InvestigationState investigationState, string eventId, GameData data);
public static RequisitionResult RequisitionItem(IRng rng, MemberSnapshot character, string itemId, GameData data,
    InvestigationState? investigationState = null, bool flashSeal = false, int modifier = 0,
    string? craftsmanship = null, string? quantity = null, string channel = "official");
public static CaseProgress AddClue(InvestigationState investigationState, Clue clue);
public static CaseProgress CheckCaseProgress(InvestigationState investigationState);
public static InvestigationResult InvestigateLead(IRng rng, MemberSnapshot character, InvestigationState investigationState,
    string leadId, string skillId, string difficulty, GameData data, object? clueOnSuccess = null, int modifier = 0);
```

- `Norm`: lower-invariant letters and digits only.
- `EnsureInvestigationState`: clamp `character.Sway`; null inventory becomes `[]`. If `data` is null, Sway clamps to `0..100`.
- `GetDiscretionBand`: clamp score, first matching band; else `InvalidOperationException`.
- `AdjustDiscretion`: clamp, log a heat event with heat delta 0.
- `ApplyDiscretionEvent`: apply event delta; if event heat ≠ 0, log a second heat event.
- `RequisitionItem` / `InvestigateLead`: draw `Dice.RollTest` (two-draw d100) from the caller RNG.
- `InvestigateLead`: unknown lead → `KeyNotFoundException`; dead end or missing prereqs → `InvalidOperationException`; uninvestigated becomes `active` before the roll.
- `clueOnSuccess` may be a `Clue`, a string id, or null (then `lead.ClueOnSuccess`).
- `InvestigateLead` computes `conditionModifier` via `Conditions.GetConditionTestModifier` and stores it on the result. Target assembly still goes through `SkillTests.Target`, which already includes the condition modifier. Do not add it twice.

### 5.5 Current exception codes (complete for Campaign-owned throws)

CaseEngine: listed in §5.1.  
Campaign: listed in §5.2 plus `invalid_rng`.  
Downtime: listed in §5.3 plus validation codes `invalid_cycle`, `invalid_lcg`, `invalid_defaults`, `invalid_reputation`, `invalid_factions`, `duplicate_faction`, `invalid_tiers`, `duplicate_tier`, `invalid_upgrades`, `duplicate_upgrade`, `invalid_actions`, `duplicate_action`, `invalid_restock`, `invalid_rumors`, `duplicate_rumor`, `invalid_rng`, `invalid_party`.

---

## 6. File plan

Hard ceiling: 400 physical lines (`wc -l`) per `.cs` file. Estimates below are post-split targets.

Facades at the old paths stay until Session/Harness stop needing them. Each facade file is Campaign-owned and must also stay ≤ 400.

| New file | Responsibility | Est. lines | Maps from |
|---|---|---:|---|
| `Campaign/CaseEngineGraph.cs` | Case JSON validate/load, bestiary encounter check, scene lookup, `DefaultDataDir` | 380 | `CaseEngine.cs:1-8`, `:109-166`, `:212-229`, `:249-434` |
| `Campaign/CaseEngineChoices.cs` | StartCase, SceneText, availability, Apply/Decline/Reroll, choice commit | 390 | `CaseEngine.cs:436-552`, `:583-600`, `:734-868` |
| `Campaign/CaseEngineEffects.cs` | Effects, encounters, clones, export/import | 370 | `CaseEngine.cs:555-581`, `:602-679`, `:681-690`, `:870-1123` |
| `Campaign/CaseEngineTests.cs` | Case types, AssistBonus, ResolveCaseTest, skill-test assembly, ChoiceNarrative | 220 | `CaseEngine.cs:11-107`, `:168-210`, `:231-247`, `:691-732` |
| `Campaign/CampaignRunner.cs` | Catalog validate/load, start, begin case, chapter advance, choice wrappers, settle, downtime wrappers | 390 | `Campaign.cs:45-277`, `:287-327`, `:499-731` |
| `Campaign/CampaignEndings.cs` | Epilogue match/force, `CellMeters` | 180 | `Campaign.cs:476-497`, `:733-851` |
| `Campaign/CampaignHubAttach.cs` | Run-state types, ApplyCaseMeters, MeterLcg, XP award, export/import | 360 | `Campaign.cs:5-43`, `:329-474`, `:853-963` |
| `Campaign/DowntimeHub.cs` | Hub state, create/serialize/deserialize, HubFromSave, member record | 390 | `Downtime.cs:5-15`, `:42-250`, `:545-678` |
| `Campaign/DowntimeCatalog.cs` | **Not in blueprint §11.8.** See open questions. If the senior architect keeps the 14-file list, fold this into `DowntimeHub` only if the combined file stays ≤ 400; otherwise this extra file is required. | 220 | `Downtime.cs:252-472` |
| `Campaign/DowntimeAssign.cs` | Assign action, cycle upkeep/heat, member loop dispatch | 280 | `Downtime.cs:727-753`, `:776-807`, `:859-953`, `:1154-1177` |
| `Campaign/DowntimeUpgrades.cs` | Tier/upgrade/standing, XP list/spend | 250 | `Downtime.cs:497-543`, `:680-725`, `:755-774`, `:1222-1295` |
| `Campaign/DowntimeRumors.cs` | CycleSeed, LCG wrappers, PickRumor, gather_rumors outcome | 160 | `Downtime.cs:474-495`, `:845-851`, `:1122-1151` |
| `Campaign/DowntimeMeters.cs` | CycleSeed consumers’ action bodies for recuperate/purge/steady/lay_low/study/maintenance/contacts; cycle meter summary | 340 | `Downtime.cs:809-843`, `:897-899`, `:954-1120`, `:1179-1220` |
| `Campaign/InvestigationModel.cs` | Investigation types, Discretion, clues/leads, InvestigateLead | 340 | `Investigation.cs:1-71`, `:92-170`, `:172-217`, `:260-370`, `:423-462` |
| `Campaign/Requisition.cs` | RequisitionItem and item/talent lookup | 160 | `Investigation.cs:74-90`, `:123-148`, `:219-258`, `:384-421` |
| `Campaign.cs` facade | Forwards public Campaign API | 80 | current `Campaign.cs` public surface |
| `CaseEngine.cs` facade | Forwards public CaseEngine API | 80 | current `CaseEngine.cs` public surface |
| `Downtime.cs` facade | Forwards public Downtime API; `LcgRng` type forwards to Rng | 90 | current `Downtime.cs` public surface |
| `Investigation.cs` facade | Forwards public Investigation API | 50 | current `Investigation.cs` public surface |

Largest planned Campaign gameplay file: **390** lines (`CaseEngineChoices.cs`, `CampaignRunner.cs`, `DowntimeHub.cs`).

`LcgRng` declaration moves to Rng in migration step 2. Campaign step 7 must not keep a second implementation.

Load/validate facades remain public on Campaign types even though Catalog owns the loader bodies.

---

## 7. Determinism

Campaign touches these RNG streams. It must not merge them, remask them, or change draw counts.

### 7.1 Streams

| Stream | Who constructs | Seed | Used by Campaign for |
|---|---|---|---|
| Downtime `LcgRng` (cycle) | Campaign | `CycleSeed(hub)` | downtime member tests; rumor pick |
| Downtime `LcgRng` (affliction) | Campaign | `CycleSeed XOR Fnv("{id}:{cycle}:affliction")` | `Fracture.GainFracture` on purge_taint dramatic failure |
| Campaign `MeterLcg` | Campaign | unmasked `MeterSeed(..., "case_meters")` | `Corruption.GainCorruption` / `Fracture.GainFracture` in `ApplyCaseMeters` |
| Caller `IRng` | Session / tests | caller | `Investigation.InvestigateLead`, `Investigation.RequisitionItem` |
| Shell stream | Session, not Campaign | shell seed | Session’s own case/requisition rolls. Campaign must not draw it. |
| Encounter / InitiativeSide / Chargen / BestiaryBudget | other subsystems | — | Campaign touches none |

CaseEngine draws **nothing**.

### 7.2 LCG rules Campaign must keep

```
state = 1664525 * state + 1013904223   // uint, mod 2^32
inclusive map: min + ((state * span) >> 32)
```

Advance **then** map.

`LcgRng` constructor masks the seed. `MeterLcg` does not.

### 7.3 Exact draw order

**A. `ApplyCaseMeters`**

1. Build one `MeterLcg(MeterSeed(hub, "case_meters"))`.
2. For each member in `hub.ListMembers()` order:
   1. If `corruptionDelta > 0`: `Corruption.GainCorruption(meterRng, snapshot, delta, data)` — Rules draws.
   2. Else if `corruptionDelta < 0`: `Corruption.ReduceCorruption` — no draw.
   3. If `fractureDelta > 0`: `Fracture.GainFracture(meterRng, snapshot, delta, data)` — Rules draws.
   4. Else if `fractureDelta < 0`: `Fracture.ReduceFracture` — no draw.
3. Do not construct a fresh RNG per member. Do not reset state between corruption and fracture.

**B. `ResolveDowntimeCycle`**

1. Pay or fail upkeep. Apply heat decay. Optional discretion recover. **No draws.**
2. `cycleRng = LcgRng((int)CycleSeed, catalog)`.
3. `afflictionRng = LcgRng((int)(CycleSeed XOR Fnv("{CampaignId}:{Cycle}:affliction")), catalog)`.
4. Walk `ListMembers()` order, not the living-only list:
   - Dead or inactive: skip, **no draws**.
   - If action `requires_test`: `RollD100` = `RandInt(0,9)` then `RandInt(1,10)` on `cycleRng`. Then `Dice.ResolveTest`. Target uses `SkillTests.Target` with **no** heat and **no** prepared bonus (`Downtime.cs:817-821`).
   - `recuperate` / `steady_mind` / `lay_low` / `drill_and_study` / `field_maintenance` / `cultivate_contacts`: no extra draws after the test.
   - `purge_taint` dramatic failure with `fail_fracture > 0`: `Fracture.GainFracture(afflictionRng, ...)` — affliction stream only.
   - `gather_rumors` success: `PickRumor` advances `cycleRng` once more and picks by ordinal rumor id.
5. `Cycle += 1`. Assignments cleared. RNG objects discarded. Hub seed/cycle persist; LCG state does not.

**C. Investigation / requisition**

One `Dice.RollTest` per call = two `RandInt`s on the injected RNG. No further Campaign draws.

**D. Case tests**

Zero Campaign draws. Preserve whatever roll Session already produced, including Session’s one-draw shell d100.

### 7.4 What Campaign must not do

- Do not switch downtime or investigation tests to the shell one-draw mapping.
- Do not switch Session case tests to two-draw mapping.
- Do not mask `MeterLcg` seeds.
- Do not feed `ApplyCaseMeters` the downtime cycle stream.
- Do not persist downtime LCG state; reseeding from hub seed/cycle is current behaviour.

---

## 8. Behaviour preservation

The port is a move. Public names, return values, exception codes, dictionary keys, log strings, and RNG draws stay the same.

### 8.1 Blueprint known bugs / quirks that fall in Campaign

| Id | Behaviour to keep | Evidence |
|---|---|---|
| B15 | Pending encounter clears case choices | `CaseEngine.cs:526-529` |
| B08 (Campaign half) | Downtime and Investigation use two-draw d100; Campaign does not “fix” Session’s one-draw case tests | `Downtime.cs:815`; `Investigation.cs:251`, `:328`; blueprint `GameShell.cs:1203` |
| B21 (Campaign half) | Case assist cap 2, +10 each, max +20 | `CaseEngine.cs:113-115`, `:168-172` |
| B48 (Campaign half) | Case Heat is a separate field; `ApplyCampaignChoice` copies hub Heat onto the case after the choice | `Campaign.cs:648`; case Heat gates `CaseEngine.cs:497-499` |
| Named-stream lock | Downtime meter/rumor LCG stays on the Downtime stream | blueprint §2.7, §6.2 |

B16 (Playtester adds Enter the confrontation / Safe House) is Harness, not Campaign. Campaign still returns `[]` so that Harness workaround remains necessary.

### 8.2 Current Campaign behaviours that must stay byte-identical

1. CaseEngine loads case JSON itself today; public `LoadCase` / `ValidateCase` stay.
2. Campaign loads campaign JSON and nested cases itself today; public `LoadCampaign` / `ValidateCampaign` stay.
3. Downtime loads `downtime.json` itself today; public loaders stay.
4. `JsonDocument.Parse(...).RootElement.Clone()` remains the load pattern so catalogs outlive the document.
5. Choice ids are unique across the whole case, not per scene. (`CaseEngine.cs:282-283`)
6. Skill-check validation does not require `next_scene` on the choice itself; branches require it. (`CaseEngine.cs:295-307`)
7. Non-skill choices require `next_scene` on the choice. (`CaseEngine.cs:316-318`)
8. `ValidateEffects` allows a missing effects object. Encounter difficulty defaults to `standard`.
9. `StartCase` does not copy campaign flags; `BeginCurrentCase` does.
10. `BeginCurrentCase` applies `sway_stipend` even when the case is freshly started, including stipend `0` as a no-op (`if (stipend != 0)`).
11. Previous-ending modifiers apply only from `CompletedEndings[^1]`. Empty history → no modifiers. (`Campaign.cs:295-306`)
12. `ApplyCampaignChoice` default settle is true; Session may pass false. Both paths stay.
13. Campaign choice methods copy Discretion from the case even when a reroll is pending and the scene did not change.
14. Decline/Reroll campaign wrappers omit the Heat copy. Do not add it.
15. `RerollChoice` ignores the pending stored roll; it requires a new caller roll. Target defaults to stored `LeadTarget`. Assistants are the new argument, not the stored count.
16. Pending reroll stores `QualifiedAssistants = max(0, qualifiedAssistants)` without applying the cap; the cap is applied when the test is resolved.
17. Failed reroll-eligible checks still compute failure narrative, but do not write a step-log row until the choice commits.
18. Step log `Rerolled` is true only when `sparksSpent > 0`. Decline is not marked rerolled.
19. `ResolvePendingEncounter` default outcome is `victory`.
20. Victory records encounter id and conflict id (conflict falls back to encounter id) without duplicates.
21. Defeat/retreat return `ok: true` and leave pending in place.
22. Import rewrites legacy ids on scenes, flags, choices, encounters, endings, and campaign flags. Clue ids are **not** rewritten. (`CaseEngine.cs:1090-1092`)
23. Import of `resolved_choices` skips non-array values instead of throwing. (`CaseEngine.cs:1065`)
24. `ReadStringArray` uses `item.GetString()!` and does not skip non-strings. (`CaseEngine.cs:1118-1122`)
25. Campaign import `completed` is true only when the JSON value is boolean true, not merely present.
26. Campaign import missing hub becomes an empty object deserialized as a hub.
27. `ExportCampaignProgress` shallow-copies ending records, epilogue, and step-log rows.
28. `AwardCaseXp` no-ops when amount `<= 0`. It awards every hub member, including inactive/dead, because it walks `ListMembers` with no skip. (`Campaign.cs:315-327`)
29. `ApplyCaseMeters` also walks every hub member with no Dead skip.
30. Meter summary strings stay exactly: `"{name} crossed Hollow-Taint {n}"`, `"{name} gained Blight {id}"`, `"{name} is Lost-to-Hollow"`, `"{name} crossed Mental Fracture {n}"`, `"{name} suffered Trauma {trauma}"`, `"{name} gained Disorder {id}"`, `"{name} is mind-shattered"`. Bits join with `". "`. Member summaries join with space. (`Campaign.cs:431-460`, `:377-378`)
31. Forced epilogue still reads title/summary/priority from the matched tier element, or from tier `[0]` if the forced id is missing. The returned `id` remains the forced id even when the element fell back. (`Campaign.cs:801-808`)
32. Non-forced epilogue writes `retinue_corruption` / `retinue_fracture` from `CellMeters`, not from the raw campaign totals alone.
33. `EvaluateEpilogue` does not require `Phase == "epilogue"`. It only requires three completed endings.
34. `AdvanceChapter` past the last chapter sets complete without calling `EvaluateEpilogue`. Normal Emberreach flow hits epilogue as chapter type and evaluates there. (`Campaign.cs:564-578`)
35. Hub `FromDict` leader id becomes the first member, discarding a stored leader. (`Downtime.cs:239-244`)
36. Hub `WriteMembers` repairs a missing leader to the first remaining member. (`CampaignHubState` `:115-118`)
37. `CreateHub` investigation overlay copies every key from the caller dictionary onto `SaveLoad.DefaultInvestigationState()`.
38. `HubFromSave` with an existing hub updates party, Discretion, Heat, and CampaignId only.
39. `AssignDowntimeAction` overwrites a previous assignment for that member.
40. Dead members cannot assign; inactive living members can assign, then resolve skips them.
41. Resolve requires assignments only for living **active** members. (`Downtime.cs:863-868`)
42. `PaidBonuses` returns zeros when `UpkeepUnpaid`. (`Downtime.cs:786`)
43. Over-capacity recuperate halves heal with integer division when the catalog flag is true. (`Downtime.cs:962-963`)
44. Recuperate heal uses `Dice.CharacteristicBonus(max(1, tgh))`.
45. Lost-to-Hollow blocks purge; mind-shattered blocks steady_mind. Those set `success: false` and a `blocked` reason.
46. Purge dramatic failure is the only downtime path that uses `afflictionRng`.
47. `drill_and_study` writes `PreparedBonuses[memberId]` with `expires_cycle = hub.Cycle + 1`. Resolve does not itself expire old bonuses.
48. `cultivate_contacts` changes faction standing even on failure (`standing_fail`).
49. `gather_rumors` success adds standing to the **rumor’s** faction, not the assignment faction.
50. Cycle result `cycle` is the incremented value. Campaign step log stores that value.
51. `ResolveMemberTest` always loads default `GameData`, ignoring `dataDir`. Cycle affliction rules use `dataDir`. Keep both.
52. `Downtime.LcgNext` / `Fnv1a32` still resolve the catalog (and can throw on missing files) even though the math ignores catalog constants.
53. Investigation `LogHeat` always appends an event, even when heat delta is 0. Clock moves only when heat delta ≠ 0. Heat floors at 0; clock clamps `0..clock_max`.
54. `CheckCaseProgress` clue id list is ordinal-sorted. Lead lists follow lead-array order.
55. Required leads default to every lead except the conclusion lead when `RequiredLeadIds` is empty.
56. Unknown catalog clue synthesizes `{ id, title=id, category=physical, source=leadId, linked=[leadId] }`.
57. Requisition looks up armour first, then gear. Unknown item → `KeyNotFoundException`.
58. Flash seal with a null investigation state still adds sway bonus, but does not change Discretion.
59. Flash seal with a state applies `seal_trade.discretion_delta` through `AdjustDiscretion`.
60. `OwnedTalent` matches talent id counts first, then normalized names.
61. `MemberRecord` throws if the member is neither dict nor `PartyMember`.
62. Public dictionaries keep current key names, including `sway_delta` on case export and `xp_reward` / `sway_reward` on debrief.
63. Exception message strings stay unchanged, including interpolated ids.
64. `Campaign.StartCampaign` parameter `object? party` stays.
65. No behaviour in this list is a bug-fix candidate during the port.

### 8.3 Strings and keys that golden / parity tests already see

Keep player-facing downtime/campaign/case strings that Campaign itself emits (meter summaries, exception messages). Session/Playtester own most HUD prose. Campaign must not rewrite catalog narrative text.

Parity fixtures that pin this subsystem: `tests/case_engine_parity_fixtures.json`, `tests/campaign_parity_fixtures.json`, `tests/downtime_parity_fixtures.json`, `tests/investigation_parity_fixtures.json`. The port must keep those expected values. Harness owns the fixture files; Campaign must not require fixture edits.

---

## 9. Test hooks

Campaign is already headless. After the port it stays headless: no Godot, no Session required for unit tests.

### 9.1 Seams

| Seam | How to use it |
|---|---|
| Caller-supplied case `roll` / `target` | Drive success, failure, crit 1/100, assist, reroll, without RNG. |
| Injected `IRng` | Investigation and requisition. Use a scripted `IRng` that records `RandInt` calls. |
| Hub `Seed` + `Cycle` + `CampaignId` | Rebuild downtime and meter streams. Assert draw counts by wrapping `IRng` or by comparing resulting state. |
| `DowntimeCatalog` / `CampaignCatalog` / `JsonElement` case | Pass in-memory catalogs; no need to go through Session. |
| `dataDir` | Point loaders at the repo `data/` tree or a temp copy. |
| `settleOnComplete` | Test case completion without chapter advance. |
| `BestiaryCatalog` argument | Validate encounters without reloading bestiary. |
| Export/import JSON | Round-trip fixtures byte-for-byte where CanonicalJson is used; case JSON uses `JsonSerializer`. |
| Mutable state objects | Assert fields directly after each call. |

Fakes:

- Scripted `IRng` with a queue of inclusive results.
- Minimal valid case JSON with two scenes and one ending for unit tests; full Emberreach catalogs for parity.
- Hub with two members, one Dead, one inactive, to lock skip/assign rules.

Pure functions (no IO, no RNG): `AssistBonus`, `ResolveCaseTest`, `ChoiceNarrative`, `SceneText`, `GetAvailableChoices`, `CellMeters`, `GetDiscretionBand`, `CheckCaseProgress`, `Norm`, `OwnedTalent`.

### 9.2 Key behaviours QA should lock

1. B15: pending encounter ⇒ empty choices; victory restores choices; defeat does not.
2. Pending reroll hides that choice; same-id apply throws; other-id apply auto-declines.
3. Reroll requires a spark count `>= 1` but does not decrement sheet sparks.
4. Crit 1 / 100 ignore target.
5. Assist 0/1/2/3 → +0/+10/+20/+20.
6. Flag, clue, Discretion, Seals, min/max Heat gates.
7. Resolved stay-choices disappear; navigation choices remain.
8. Resolved encounter choices disappear.
9. Emberreach start lands in case 1 with hub Heat copied into the case.
10. Settle after case 1 enters downtime; downtime resolve enters case 2; third settle evaluates epilogue.
11. ApplyCampaignChoice copies Heat; Decline/Reroll do not.
12. `settleOnComplete: false` leaves the completed case in place.
13. Case meter seed and member-order draws match current `ApplyCaseMeters` output for a fixed hub.
14. Downtime cycle seed, two-draw tests, rumor pick, and affliction fork match current resolve output.
15. Unpaid upkeep skips bonuses and still decays heat.
16. Lay-low stack cap 2.
17. Dead member cannot assign; resolve skips dead/inactive.
18. Safe House next-tier-only upgrade and slot limits.
19. Investigation covert fail heat, DoF ≥ 3 dead end, insight at DoS threshold.
20. Requisition success does not duplicate inventory ids; official vs street talent channels.
21. Case import rewrites legacy ids; clue ids unchanged.
22. Campaign CanonicalJson export vs case `JsonSerializer` export.
23. `ResolveMemberTest` ignores a custom `dataDir` (Campaign-INV-55).
24. Forced collapse epilogue vs ranked fallback.
25. Golden transcript `--check-golden` stays byte-identical. Do not refresh it.

Existing Harness tests to keep green: `CaseEngineTests`, `CampaignTests`, `DowntimeTests`, `InvestigationParity`, Emberreach playthrough, GameShell case flow.

---

## 10. Open boundary questions

The blueprint boundary is kept. These are ambiguities or live DAG conflicts. Each item records the least invasive assumption used in this spec.

**Q1. Persistence helpers inside Campaign.**  
`CaseEngine`, `Campaign`, and `Downtime` call `SaveLoad` helpers, including internal `NormalizeLegacyId` / `RenameLegacyKeys`. `Downtime.HubFromSave` calls `SaveLoad.DeserializeSave`. Blueprint §3 forbids Campaign → Persistence.  
**Ruling (Stage 3R Campaign Q1, EX-13):** public signatures stay. Helper behaviour stays. Campaign must not add a Campaign → Persistence folder edge. During the port, calls may hit the public `SaveLoad` facade. After step 8b, pure helpers live on Catalog `SaveCoerce`. Persistence may pass already-parsed dictionaries into Campaign import. `HubFromSave(object)` still accepts the current inputs and produces the same hub.

**Q2. Catalog loaders vs Campaign public loaders.**  
Blueprint §2.1 gives Catalog the load/validate halves of Campaign and Downtime. Blueprint §2.7 says keep `CaseEngine.StartCase`, `Campaign.StartCampaign`, `Downtime.CreateHub`. Current public `LoadCase` / `LoadCampaign` / `LoadDowntime` are Campaign methods.  
**Assumption:** keep those public loader methods as facades. Catalog owns the bodies after step 1. Campaign step 7 does not delete the facades.

**Q3. `LcgRng` declaration site.**  
The type currently lives in `Downtime.cs`. Blueprint §2.2 assigns downtime `LcgRng` to Rng.  
**Assumption:** Rng owns the type after step 2. Campaign constructs it. Public name `LcgRng` stays.

**Q4. `MeterLcg` is absent from the named-stream table.**  
Blueprint §6.2 lists Downtime for “Rumors, meters”. Case-meter application uses a different unmasked `MeterLcg`.  
**Assumption:** keep `MeterLcg` as a Campaign-private `IRng`. Do not fold it into `LcgRng`. Do not mask its seed.

**Q5. Blueprint §11.8 file list vs 400-line ceiling.**  
`Downtime.cs` is 1296 lines. Catalog validation alone is ~157 lines; hub state is ~209. The five listed downtime files can hold runtime logic, but load/validate plus hub state do not fit in `DowntimeHub.cs` under 400 lines.  
**Ruling (Stage 3R Campaign Q5):** add `Campaign/DowntimeCatalog.cs` for hub-side catalog helpers that are not load/validate. Catalog owns `Catalog/DowntimeCatalogLoad.cs`. Every Campaign `.cs` stays ≤ 400.

**Q6. Two investigation models.**  
`CaseEngine` clues/flags and `InvestigationState` boards both exist. Session uses both in different paths.  
**Assumption:** keep both. Do not merge.

**Q7. `object` parameters.**  
`StartCampaign(..., object? party)`, `MemberRecord(object member)`, `InvestigateLead(..., object? clueOnSuccess)`, `HubFromSave(object save)`, `DeserializeHub(object payload)` are untyped. Blueprint §0.4 wants no untyped bags as **new** public API.  
**Assumption:** keep the current signatures for the port.

**Q8. Session Heat copy vs Campaign Heat copy.**  
Blueprint §2.7 says the case-view Heat copy lives in Session. Campaign also copies hub Heat onto `CaseState` in `ApplyCampaignChoice`.  
**Assumption:** keep both copies. Campaign does not remove `Campaign.cs:648`.

**Q9. Campaign XP spend vs Entities progression.**  
`Downtime.SpendMemberXp` buys advances through Entities APIs, including the +5 characteristic play path.  
**Assumption:** the hub entry point stays in Campaign; the math stays in Entities.

**Q10. `data/*.json` ownership.**  
Catalog owns `data/cases/*`, `data/campaigns/*`, `data/downtime.json`, `data/investigation.json`. Campaign reads them through catalogs.  
**Assumption:** Campaign extraction does not edit those files.

No other boundary change is proposed.

---

## 11. Implementation order inside Campaign (step 7)

1. Keep facades compiling.
2. Split CaseEngine into the four CaseEngine files; lock case tests and B15.
3. Split Investigation / Requisition; lock two-draw injected RNG.
4. Move `LcgRng` consumption to the Rng type; split Downtime; lock cycle draw order.
5. Split Campaign runner / endings / hub attach; lock settle, meters, epilogue, export/import.
6. Every Campaign `.cs` file ≤ 400 lines.
7. C# suite, case/campaign/downtime/investigation fixtures, `--check-golden`.

Do not refresh the golden transcript. Do not fix §8 bugs.
