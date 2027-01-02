# Stage 3 — Session subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Session extraction of Vesper Inquest. **Zero behaviour change.** This file is the implementation and test contract for Session. It does not change code, tests, or data.

Source of truth for current behaviour: the Session-owned files on `cursor/refactor-stage2-blueprint-cee8`, plus the Stage 2 blueprint `docs/refactor/stage2-blueprint.md`. Citations are `path:line` against that tree.

Game terms: Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern's Wrath, Wound Severity, Volley, Sweep.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.9)

Session is the headless campaign controller and the public `GameShell` facade. It owns:

- Screen and campaign-phase transitions.
- Wipe recovery UX, Lantern-Spark survival UX, Bren duty, arrival banner, dialogue orchestration.
- Investigation, follow-lead, requisition, and out-of-battle Focus Power rolls that consume the **Shell** RNG stream.
- Composition root: constructs Catalog, Rng streams, and the other Core subsystems. Nested controllers are gone. Session holds `BattleSession` and the chargen / loadout / progression / save-load session objects.

Public `GameShell` methods stay on Session so Godot, Playtester, and tests keep compiling.

### 1.2 What Session is not

Session does not own rules math, grid geometry, encounter turn order, case-graph resolution, save envelopes, HUD layout, input routing, or rendering. It calls those subsystems through their public surfaces.

Session must not depend on Hud, Input, Renderer, or Harness. Core Session files must not reference Godot.

### 1.3 Owned files today (blueprint §10)

| Path | Lines |
|---|---:|
| `src/VesperInquest.Core/Shell/GameShell.cs` | 1686 |
| `src/VesperInquest.Core/Shell/GameShellSystems.cs` | 383 |
| `src/VesperInquest.Core/Shell/GameShellViews.cs` | 312 |
| `src/VesperInquest.Core/Shell/ShellRuleException.cs` | 9 |
| `src/VesperInquest.Core/Shell/ShellTransitions.cs` | 74 |
| `src/VesperInquest.Core/VesperInquest.Core.csproj` | 10 |

### 1.4 Allowed dependencies (blueprint §2.9 and §3)

Session may call: Catalog, Rng, Rules, Grid, Entities, Combat, Campaign, Persistence.

Forbidden: Session → Hud, Input, Renderer, Harness. Any Core subsystem → Godot.

### 1.5 Composition after the cycle break

Today five nested controllers hold `GameShell` (`BattleController`, `CharGenController`, `SaveLoadController`, `LoadoutController`, `ProgressionController`). After Session step 9:

- Those types are standalone and do not hold `GameShell`.
- Session holds the session objects and forwards public `GameShell` methods to them.
- Persistence does not depend on Session. Session builds a `SessionSaveBlob`, calls Persistence, and applies the restored blob.
- Combat `BattleSession` exposes encounter, wipe flags, and battle actions. Session reads `PendingWipeRecovery` and `WipeFighterIds` and runs Hub wipe UX.
- Battle Focus Power still draws from the Shell stream. Session supplies `MakeShellRng()`; Combat must not be given the Encounter stream for that path.

### 1.6 Open boundary questions

These are ambiguities or conflicts in the blueprint. The assumption used by this spec is the least invasive one. The boundary is not silently changed.

**Q1. View DTO ownership.** Blueprint §3 says shared view types (`ShellScreen`, `BattleView`, `CaseView`, …) live in Catalog contracts. Blueprint §10 assigns `GameShellViews.cs` to Session.  
**Ruling (Stage 3R Session Q1, C02):** view DTOs and `ShellScreen` move to Catalog contracts in Catalog step 1 (EX-CONTRACT). Session continues to construct those DTOs. Hud and Input keep reading the same type names in namespace `VesperInquest.Core`. Session does not keep `Session/GameShellViews.cs`.

**Q2. Core project file.** Blueprint §10 assigns `VesperInquest.Core.csproj` to Session. The project is the single Core assembly for every subsystem.  
**Assumption:** Session owns the file as listed and leaves its current settings unchanged (`net10.0`, nullable, `TreatWarningsAsErrors`, no Godot reference). Session does not add package or project references.

**Q3. Nested Shell RNG types.** `GameShell.cs:1642-1685` currently defines `IShellRandom`, `ShellLcg`, `CountingRandom`, and `ShellRng`. Blueprint §2.2 assigns `ShellLcg` and `CountingRandom` to Rng. Blueprint §11.10 creates `Session/GameShellRng.cs`.  
**Assumption:** After Rng step 2 those types live in Rng. Session `GameShellRng.cs` only wraps draws, `MakeShellRng()`, `ForcedRoll` / `ForcedTarget` consumption, and stream restore. Session does not keep a second LCG implementation.

**Q4. Files missing from blueprint §11.10.** §11.10 lists nine new Session paths and says nested controller types are removed. It does not list destinations for `GameShellSystems.cs`, `GameShellViews.cs`, `ShellTransitions.cs`, or `ShellRuleException.cs`.  
**Ruling (Stage 3R Session Q4):** `GameShellSystems.cs`, `ShellTransitions.cs`, and `ShellRuleException.cs` move under `src/VesperInquest.Core/Session/` with the same type names. `GameShellViews.cs` types move to Catalog contracts. Additional Session files in §6 exist only to keep every `.cs` file ≤ 400 physical lines.

**Q5. Internal host surface.** Nested controllers currently read and write private `GameShell` fields. Persistence must not depend on Session.  
**Assumption:** Session keeps the current `internal` restore / attach methods so Harness and the load path can still pin behaviour. Standalone controllers receive snapshots and return results. Session applies those results. Controllers do not call `GameShell`.

**Q6. Wipe recovery Hub gate lives in Combat today.** `BattleController.LeaveBattle` recovers only when the return screen is Hub (`BattleController.cs:1041-1042`). Blueprint §2.6 says Combat does not own Hub wipe UX except the flags Session already reads. Blueprint §2.9 assigns wipe recovery to Session.  
**Assumption:** Session still runs `RecoverWipedRetinue` only when leave-battle lands on Hub, and `OpenHub` still always recovers then offers Sparks. Session does not recover a wipe on the Case screen. Combat continues to set `PendingWipeRecovery` and `WipeFighterIds`.

**Q7. In-battle Focus Power.** Blueprint §2.9 cites `BattleController.cs:508` as a Session must-preserve. The method body is Combat-owned.  
**Assumption:** Session `UsePower` and battle-screen `FocusPower` keep forwarding to the battle session. Session continues to expose `MakeShellRng()`. Session does not reimplement Focus Power, soak, or the `"unrestrained"` mode.

**Q8. `GameShell` partial class.** Chargen, loadout, progression, save-load, and battle methods are public on `GameShell` today and forward to nested controllers.  
**Assumption:** Those public methods stay on `GameShell` with the same signatures. Their bodies become forwards to the held session objects. Session does not redesign those subsystems.

---

## 2. Data structures

All Session types use nullable reference types. No `dynamic`. Public bags stay as they are today (`Dictionary<string, int>`, `List<T>`). New Session internals use concrete types.

### 2.1 `ShellScreen`

```csharp
public enum ShellScreen
{
    Title, CharGen, Hub, Case, Battle, Epilogue,
    Load, Save, Loadout, SpendXp, Requisition,
}
```

Defined today in `GameShellViews.cs:3-16`. Mutable? No. Owner: Catalog contracts (Stage 3R Session Q1). Session builds views that use this enum.

### 2.2 `ShellTransitionContext`

```csharp
public readonly record struct ShellTransitionContext(
    bool HasCampaign,
    string? Phase,
    bool HasActiveCase,
    bool CampaignCompleted,
    bool HasParty,
    bool HasEncounter,
    bool PendingEncounter);
```

Immutable value. Built by `GameShell.TransitionContext()` (`GameShell.cs:1181-1188`):

- `HasCampaign` = `CampaignState is not null`
- `Phase` = `CampaignState?.Phase`
- `HasActiveCase` = `CaseState is not null && CurrentCaseId is not null`
- `CampaignCompleted` = `CampaignState?.Completed == true`
- `HasParty` = `Party is not null`
- `HasEncounter` = `Encounter is not null`
- `PendingEncounter` = `CaseState?.PendingEncounter is not null`

### 2.3 `ShellRuleException`

```csharp
public sealed class ShellRuleException : InvalidOperationException
{
    public string Code { get; }
    public ShellRuleException(string code, string message);
}
```

`Code` is set at construction and never mutated. Owner: Session.

### 2.4 View DTOs

These classes are mutable bags with public get/set properties, matching `GameShellViews.cs`. Session builds a new instance per view call. Callers may mutate the returned instance; Session does not retain it.

| Type | Role |
|---|---|
| `ShellOption` | Id, Label, Detail, Enabled |
| `ShellPartyRow` | Hub / loadout / XP retinue row |
| `ShellFactionRow` | Hub faction standing |
| `ShellCaseChoice` | Case action row, including dialogue, reroll, travel |
| `ShellTile` | Battle tile view |
| `ShellInitiativeRow` | Initiative strip |
| `ShellRosterRow` | Battle roster |
| `ShellBattleAction` | Battle action button |
| `TitleView` | Title screen |
| `CharGenView` | Character creation |
| `HubView` | Safe House |
| `CaseView` | Case scene |
| `BattleView` | Battle board |
| `SpendXpView` | Experience ledger |
| `LoadoutView` | Loadout |
| `EpilogueView` | Campaign ending |

Default strings that must stay: `TitleView.Title = "Vesper Inquest"`, `TitleView.Subtitle = "The Emberreach Arc"`, `HubView.LaunchLabel = "Launch Next Case"`, `HubView.LeaveLabel = "Leave the Safe House and return to the case"`, `BattleView.LeaveLabel = "Return to Case"`, `SpendXpView.ReturnLabel = "Return to the Safe House"`, `LoadoutView.ReturnLabel = "Back"`.

### 2.5 Session-owned mutable state

Held on the `GameShell` instance. Not a public DTO. Persistence round-trips these fields through `SessionSaveBlob`; Session applies the blob.

| Field | Type | Initial | Notes |
|---|---|---|---|
| `_screen` | `ShellScreen` | `Title` | Writes go through the `Screen` setter except `RestoreScreen` |
| `LastError` | `string` | `""` | Public get, private set |
| `LastMessage` | `string` | `""` | Public get, private set |
| `Seed` | `int` | ctor seed | Public get, private set |
| `SaveDirectory` | `string` | ctor arg | Public get |
| `Party` | `RetinueParty?` | `null` | Public get, private set |
| `CampaignState` | `CampaignRunState?` | `null` | Public get, private set |
| `_rng` | Shell stream | `ShellLcg(seed)` | Persist `rng_state` or legacy `rng_calls` |
| `ForcedRoll` | `int?` | `null` | Public get/set |
| `ForcedTarget` | `int?` | `null` | Public get/set |
| `_pausedSceneId` | `string?` | `null` | Saved |
| `_pausedCaseId` | `string?` | `null` | Saved |
| `_introducedMembers` | `HashSet<string>` ordinal | empty | Empty set means every member is introduced |
| `_openDialogueNpc` | `string` | `""` | Not saved |
| `_dialogueSceneId` | `string` | `""` | Not saved |
| `_brenDutyDecided` | `bool` | `false` | Saved |
| `_arrivalSceneId` | `string` | `""` | Saved |
| `_arrivalDismissed` | `bool` | `false` | Saved |
| `_arrivalRevision` | `int` | `0` | Not saved; bumped on change / restore / reset |
| `PendingSparksMemberId` | `string?` | `null` | Saved |
| `_sparksDeclined` | `HashSet<string>` ordinal | empty | Saved |
| `_requisitionReturn` | `ShellScreen` | `Hub` | Not saved |
| `_requisitionTried` | `HashSet<string>` ordinal | empty | Saved |
| `_requisitionCaseId` | `string?` | `null` | Saved |

Held session objects (not Session-owned rules state): battle session, chargen session, loadout session, progression session, save-load session. Catalog instances loaded at construction stay on the `GameShell` instance.

Constants:

```csharp
public const string CompanionBrenId = "companion_bren";
public const string CompanionSeraId = "companion_sera";
public const string CompanionHoltId = "companion_holt";
public static readonly string[] NamedSaveSlots = ["slot_1", "slot_2", "slot_3"];
static readonly string[] CharIds = ["mel", "mrk", "str", "tgh", "agil", "int", "per", "wp", "prs"];
```

### 2.6 `SessionSaveBlob` fields Session fills and applies

Persistence owns the type (blueprint §2.8). Session maps current shell keys without renaming them:

`shell_screen`, `seed`, `rng_state` or `rng_calls`, `encounter_json`, `wipe_fighter_ids`, `pending_wipe_recovery`, `battle_return`, `skirmish_only`, `paused_scene_id`, `paused_case_id`, `introduced_members`, `battle_member_ids`, `clip_ammo`, `battle_serial`, `bren_duty_decided`, `arrival_dismissed`, `arrival_scene_id`, `sparks_declined`, `pending_sparks_member`, `requisition_tried`, `requisition_case_id`.

Session does not stamp `DateTime.UtcNow`. Persistence keeps that stamp (blueprint B35).

### 2.7 Immutability and ownership summary

- Enums, `ShellTransitionContext`, and `ShellRuleException.Code` are immutable.
- View DTOs are newly allocated, then owned by the caller.
- `GameShell` owns session fields for the lifetime of the instance.
- `Party`, `CampaignState`, and `Encounter` are live object graphs. Session mutates them in place where current code does (`SyncPartySeals`, case Heat copy, wipe wound writes, Bren `Active`).
- Catalog objects loaded in the constructor are treated as read-only by Session.

---

## 3. State machines

### 3.1 Shell screen machine

Every live `Screen` write calls `ShellTransitions.Require`. Failed writes throw `ShellRuleException("invalid_transition", reason)` and leave `_screen` unchanged. `RestoreScreen` writes `_screen` with no guard and is used only to roll back a failed load (`GameShell.cs:1211-1214`).

```mermaid
stateDiagram-v2
    [*] --> Title
    Title --> CharGen: StartNewCampaign
    Title --> Load: OpenLoad
    Title --> Battle: QuickSkirmish
    CharGen --> Case: FinishCharGen
    Case --> Hub: OpenHub
    Case --> Battle: pending encounter / EnterPendingEncounter
    Case --> Requisition: OpenRequisition
    Case --> Loadout: OpenLoadout
    Case --> Save: OpenSave
    Hub --> Case: LeaveSafehouse / LaunchNextCase when phase is case
    Hub --> Battle: StartHubSkirmish / pending encounter
    Hub --> Loadout: OpenLoadout
    Hub --> SpendXp: OpenSpendXp
    Hub --> Requisition: OpenRequisition
    Hub --> Save: OpenSave
    Hub --> Epilogue: LeaveSafehouse when phase is epilogue or complete
    Battle --> Case: LeaveBattle return case
    Battle --> Hub: LeaveBattle return hub
    Battle --> Title: LeaveBattle skirmish or title
    Battle --> Epilogue: LeaveBattle and campaign completed
    Loadout --> Hub: CloseLoadout default
    SpendXp --> Hub: CloseSpendXp default
    Requisition --> Hub: CloseRequisition default
    Save --> Hub: CloseSave default
    Load --> Title: CloseSave from Load with no campaign
    Case --> Epilogue: ContinueFromCase when ScreenForCampaign says so
    Epilogue --> Title: ReturnFromEpilogue / GoTitle
    Hub --> Title: GoTitle
    Case --> Title: GoTitle
```

`CloseLoadout`, `CloseSpendXp`, `CloseSave`, and `CloseRequisition` return to the screen that opened them, except when that stored return is the overlay screen itself, in which case they return to Hub.

| From | Event | Guard | To | On reject |
|---|---|---|---|---|
| any | `Screen` setter | `ShellTransitions.RejectReason` is null | requested screen | throw `invalid_transition`; screen unchanged |
| Title | `StartNewCampaign` | CharGen requires `!HasCampaign` | CharGen | `ShellRuleException` if a campaign is still attached |
| Title | `OpenLoad` | Load always allowed | Load | none |
| Title | `QuickSkirmish` | Battle requires encounter after start | Battle | `Fail` with the caught message |
| CharGen | `FinishCharGen` | Case requires phase `case` and active case | Case | `Fail`; stay on CharGen |
| Case / Hub / others with party | `OpenSave` | Save requires `HasParty` | Save | `Fail("nothing to save")` |
| any with campaign | `OpenHub` | Hub requires `HasCampaign` | Hub | `Fail("no campaign")` |
| Hub | `LeaveSafehouse` | Bren duty decided; Case requires active case | Case, or downtime launch, or Epilogue | `Fail` Bren message; stay |
| Case | travel choice | Bren duty decided | Case (new scene) or Battle | `Fail` Bren message |
| Battle | `LeaveBattle` | destination guard | Case / Hub / Title / Epilogue | current leave-battle behaviour |
| any | `GoTitle` | Title always allowed | Title | none |
| Epilogue | `ReturnFromEpilogue` | Title always allowed | Title | none |
| load rollback | `RestoreScreen` | none | previous screen | none |

`ShellTransitions.RejectReason` (`ShellTransitions.cs:21-34`):

| Screen | Reject when |
|---|---|
| Title, Load | never |
| CharGen | `HasCampaign` → `"character creation requires no active campaign"` |
| Hub | `!HasCampaign` → `"no campaign"` |
| Case | `!HasCampaign` → `"no campaign"`; else phase ≠ `case` or `!HasActiveCase` → `"no active case"` |
| Battle | `!HasEncounter` → `"no encounter"` |
| Epilogue | `!HasCampaign` → `"no campaign"`; else not completed and phase not `epilogue`/`complete` → `"campaign is not complete"` |
| Save | `!HasParty` → `"nothing to save"` |
| Loadout | `!HasParty` → `"no retinue"` |
| SpendXp | `!HasCampaign` → `"no campaign"` |
| Requisition | `!HasParty` → `"no retinue"` |
| other | `"unknown screen"` |

`ScreenForCampaign` (`ShellTransitions.cs:51-59`): encounter → Battle; no campaign → Title; completed or phase `epilogue`/`complete` → Epilogue; phase `downtime` → Hub; phase `case` and active case → Case; else Hub.

`CanResolveDowntime(phase)` is true only when `phase == "downtime"`.  
`CanRetryAfterDefeat` is true when campaign exists, phase is `case`, pending encounter is set, and there is no live encounter.

There is no absorbing terminal screen. Title and Epilogue are resting screens. Process exit is outside Session.

### 3.2 Dialogue machine

```mermaid
stateDiagram-v2
    [*] --> SceneActions
    SceneActions --> DialogueOpen: dialogue:open:NPC and NPC available
    DialogueOpen --> DialogueOpen: NPC case choice
    DialogueOpen --> SceneActions: dialogue:close
    DialogueOpen --> SceneActions: scene id changed
    SceneActions --> Battle: pending encounter
    DialogueOpen --> Battle: pending encounter
    SceneActions --> HubBren: dialogue:open:Acolyte Bren from Hub
```

| State | Event | Guard | Next |
|---|---|---|---|
| SceneActions | `dialogue:open:{npc}` | `DialogueNpcAvailable` | DialogueOpen; `LastMessage` cleared; screen Case |
| SceneActions | `dialogue:open:{npc}` | NPC not available | stay; `Fail("that person is not here to speak with")` |
| DialogueOpen | matching NPC choice | choice available | DialogueOpen if case not completed; else SceneActions |
| DialogueOpen | `dialogue:close` | always | SceneActions; message names the NPC or `"You step back from the conversation."` |
| DialogueOpen | `Case()` and scene id ≠ `_dialogueSceneId` | always | clear dialogue, then build SceneActions |
| any | pending encounter starts | battle start succeeds | dialogue cleared |
| Hub | `dialogue:open:Acolyte Bren` | Bren present | DialogueOpen on Case |

Bren is available only on scene `magister_briefing` when `BrenMember()` is not null (`GameShell.cs:466-471`). Other NPCs are available when any current `GetAvailableChoices` row has that `dialogue_npc`.

### 3.3 Bren duty machine

```mermaid
stateDiagram-v2
    [*] --> Unassigned
    Unassigned --> Undecided: OfferBren
    Undecided --> Accompanying: take_bren_along
    Undecided --> Staying: leave_bren_at_safehouse
    Accompanying --> Staying: leave_bren_at_safehouse / ToggleBrenAccompanying
    Staying --> Accompanying: take_bren_along / ToggleBrenAccompanying
```

| State | Meaning |
|---|---|
| Unassigned | `BrenMember()` is null |
| Undecided | Bren present and `_brenDutyDecided == false` |
| Accompanying | `_brenDutyDecided` and `bren.Active` |
| Staying | `_brenDutyDecided` and `!bren.Active` |

Travel choices and `LeaveSafehouse` require Undecided to be resolved (`GameShell.cs:1414-1418`). `OfferBren` runs at most once per retinue, skips when `Party.Members.Count >= 4`, generates the companion with `Seed + companion seed offset`, sets `_brenDutyDecided = false`, and introduces the companion (`GameShell.cs:1373-1392`).

### 3.4 Wipe and Lantern-Spark survival machine

```mermaid
stateDiagram-v2
    [*] --> NoWipe
    NoWipe --> PendingWipe: RecordWipeIfNeeded
    PendingWipe --> RecoveredOnHub: LeaveBattle lands on Hub
    PendingWipe --> PendingWipe: LeaveBattle lands on Case
    PendingWipe --> RecoveredOnHub: OpenHub
    RecoveredOnHub --> SparksOffer: OfferSparksSurvival finds Dead member with SparksMax > 0
    RecoveredOnHub --> NoOffer: no eligible Dead member
    SparksOffer --> SparksOffer: ResolveSparksChoice then next eligible
    SparksOffer --> NoOffer: ResolveSparksChoice and none remain
    SparksOffer --> SparksOffer: burn fails
```

| State | Event | Guard | Next |
|---|---|---|---|
| PendingWipe | `LeaveBattle` to Case | Hub gate | stay PendingWipe; Case recovery does not run |
| PendingWipe | `LeaveBattle` to Hub | screen is Hub | `RecoverWipedRetinue` then `OfferSparksSurvival` |
| PendingWipe | `OpenHub` | campaign exists | recover then offer |
| RecoveredOnHub | `OfferSparksSurvival` | `PendingWipeRecovery` still true or no party | `PendingSparksMemberId = null` |
| SparksOffer | `ResolveSparksChoice(true)` | pending id set | burn; on success clear pending and offer next |
| SparksOffer | `ResolveSparksChoice(false)` | pending id set | add id to declined; offer next |
| any | `ResolveSparksChoice` | no pending member | `Fail("no Lantern-Spark choice is waiting")` |

Recovery never burns a Spark (B28). Dead members stay Dead (B18).

### 3.5 Arrival banner machine

`SetArrivalState(sceneId, dismissed)` no-ops when both values are unchanged. Otherwise it stores the pair and increments `ArrivalRevision`. A new scene id with `dismissed == false` is a new banner. `RestoreArrivalState` stores the pair and increments revision without the equality short-circuit. `RollbackArrivalState` restores scene, dismissed, and revision exactly. `ResetArrivalState` clears to `""`, `false`, and increments revision.

### 3.6 Requisition attempt machine

Scope key is `downtime:{ChapterIndex}` during downtime, otherwise `CurrentCaseId` or `""` (`GameShellSystems.cs:263-265`). `OpenRequisition` clears `_requisitionTried` when the scope key changes. Each `itemId` may be attempted once per scope. A second attempt fails with `"that store has already been asked for this downtime"` or `"that store has already been asked for this case"`.

---

## 4. Invariants

These must hold after every public Session call, including failed calls that only set `LastError` / `LastMessage`.

**Session-INV-01.** `Screen` changes only through the guarded setter or `RestoreScreen`. A rejected guarded write leaves `Screen` unchanged.

**Session-INV-02.** `ShellScreen.Case` is reachable only when a campaign exists, `Phase == "case"`, and an active case is present.

**Session-INV-03.** `ShellScreen.Battle` is reachable only when `Encounter` is not null.

**Session-INV-04.** `ShellScreen.CharGen` is reachable only when `CampaignState` is null.

**Session-INV-05.** `ShellScreen.Hub` and `ShellScreen.SpendXp` are reachable only when a campaign exists.

**Session-INV-06.** `ShellScreen.Save`, `Loadout`, and `Requisition` are reachable only when `Party` is not null.

**Session-INV-07.** `Fail(message)` sets both `LastError` and `LastMessage` to `message`.

**Session-INV-08.** A successful player action that clears error sets `LastError` to `""`. Methods that currently leave `LastMessage` unchanged keep doing so.

**Session-INV-09.** Shell investigation `RollD100` is exactly one Shell-stream `Next(1, 101)` (`GameShell.cs:1203`). It is never the two-draw Dice mapping.

**Session-INV-10.** `ForcedRoll`, when set, replaces the next Session `RollD100` on case skill checks, case rerolls, and `FollowLead`. `ForcedTarget`, when set, replaces the computed target on case skill checks and case rerolls only.

**Session-INV-11.** After a case skill check or case reroll that reaches the roll block, both `ForcedRoll` and `ForcedTarget` are null (`GameShell.cs:678-679`, `:755-756`). `FollowLead` clears only `ForcedRoll` (`GameShellSystems.cs:139`).

**Session-INV-12.** Case reroll decrements the leader `SparksCurrent` by one with a floor of 0 and does not call `Sparks.SpendSparks` (`GameShell.cs:1152-1157`).

**Session-INV-13.** `CountAssistants` counts non-leader members whose skill rank is `> 0`, then caps at 2 (`GameShell.cs:1160-1164`).

**Session-INV-14.** `Case()` copies `CampaignState.Hub.Heat` onto `CaseState.Heat` before building the view (`GameShell.cs:269`).

**Session-INV-15.** `SyncPartySeals` copies `CampaignState.Seals` onto `Party.Seals` when both exist. Title skirmishes with no campaign leave party seals unchanged (`GameShell.cs:1243-1251`).

**Session-INV-16.** `OpenHub` always calls `RecoverWipedRetinue` then `OfferSparksSurvival` after switching to Hub (`GameShell.cs:908-916`).

**Session-INV-17.** Wipe recovery skips any member whose `Snapshot.Dead` is true. It never clears Dead, never burns a Spark, and never heals a Dead member (`GameShell.cs:919-947`).

**Session-INV-18.** For a recovered non-Dead wipe fighter, `Wounds = max(Wounds, 1)` and `CriticalDamage = min(CriticalDamage, max(0, MaxCriticalDamage - 1))`, and round-damage conditions are removed.

**Session-INV-19.** Leave-battle wipe recovery runs only when the post-leave screen is Hub. A Case return leaves `PendingWipeRecovery` set (B14).

**Session-INV-20.** `OfferSparksSurvival` selects the first `Party.Members` entry that is Dead, has `SparksMax > 0`, and is not in `_sparksDeclined`. If `PendingWipeRecovery` is still true, it sets `PendingSparksMemberId` to null (`GameShell.cs:953-963`).

**Session-INV-21.** Travel case choices and `LeaveSafehouse` fail with `"Decide with Acolyte Bren first: tell him to come with you or stay behind."` when Bren is assigned and duty is undecided (`GameShell.cs:1414-1418`).

**Session-INV-22.** `ChooseCase` is legal on `ShellScreen.Case`, and also on Hub when `choiceId == "dialogue:open:Acolyte Bren"` (`GameShell.cs:574-576`).

**Session-INV-23.** While `_openDialogueNpc` is set and the scene id matches, `Case()` lists only that NPC's choices, optional Bren duty rows, close, and a pending reroll row. Other scene actions are hidden.

**Session-INV-24.** `GetAvailableChoices` emptiness while a pending encounter is set is preserved. Session does not invent extra case choices to fill that list.

**Session-INV-25.** Completed case with no pending encounter shows only `continue_from_ending` (`GameShell.cs:304-313`).

**Session-INV-26.** Constructor rejects a null or whitespace `saveDirectory` with `ArgumentException` (`GameShell.cs:109-110`). Default seed is 42.

**Session-INV-27.** Constructor calls `TacticalLoop.BindDataDirectory(_dataDir)` before loading catalogs (`GameShell.cs:112`).

**Session-INV-28.** `_shellContent.AssignedCompanionId` must equal `CompanionBrenId`, otherwise the constructor throws `InvalidDataException` (`GameShell.cs:126-127`).

**Session-INV-29.** Out-of-battle `FocusPower` uses `MakeShellRng()` and the caller `mode` (default `"unrestrained"`). Battle-screen `FocusPower` forwards to battle `UsePower` and ignores the `mode` argument (`GameShellSystems.cs:57-64`).

**Session-INV-30.** In-battle Focus Power draws from the Shell stream and uses mode `"unrestrained"` (blueprint §2.9; Combat `BattleController.cs:508`).

**Session-INV-31.** `LeadTarget` is covert unless the case flags contain `"loud_arrival"` (`GameShell.cs:1068-1072`).

**Session-INV-32.** `SkillTarget` consumes a matching prepared hub bonus once, including expiry removal when `hub.Cycle > expires` (`GameShellSystems.cs:16-36`).

**Session-INV-33.** Empty `_introducedMembers` means every hub member is introduced. A non-empty set still always shows the party leader (`GameShell.cs:1468-1471`).

**Session-INV-34.** `SetArrivalState` increments `ArrivalRevision` only when scene id or dismissed flag changes (`GameShell.cs:76-84`).

**Session-INV-35.** Session never references Godot types.

**Session-INV-36.** Session does not draw Encounter, InitiativeSide, Chargen, Downtime, or BestiaryBudget streams itself. Chargen and downtime draws happen inside those subsystems when Session calls them.

**Session-INV-37.** Public `GameShell` method names, parameter lists, and default arguments stay as listed in §5.

**Session-INV-38.** Heal, shrug, initiative, and bonus-DoS Lantern-Spark spends stay unwired in the shell (B26). Session exposes no new spend APIs for them.

**Session-INV-39.** `HubView.CanLeave` is always `true` (`GameShell.cs:170`). Bren duty is enforced on leave and travel, not by flipping that flag.

**Session-INV-40.** `RestoreScreen` does not run `ShellTransitions.Require`.

---

## 5. Public API header

Namespace for current public types: `VesperInquest.Core`. After the move, new files may use folder `Session/` while `GameShell` stays in `VesperInquest.Core`.

Errors: unless noted, action methods catch `ShellRuleException` and return `false` / void after `Fail`. View methods that call `RequireCampaign` / `RequireHub` throw `ShellRuleException`. Constructor errors throw.

### 5.1 `ShellRuleException`

```csharp
public sealed class ShellRuleException : InvalidOperationException
{
    public string Code { get; }
    public ShellRuleException(string code, string message);
}
```

- Pre: `code` and `message` may be any strings; current call sites pass non-empty codes.
- Post: `Code == code`, `Message == message`.
- Raises: none.

### 5.2 `ShellTransitions`

```csharp
public static class ShellTransitions
{
    public static string? RejectReason(ShellScreen screen, ShellTransitionContext ctx);
    public static bool CanEnter(ShellScreen screen, ShellTransitionContext ctx);
    public static void Require(ShellScreen screen, ShellTransitionContext ctx);
    public static bool CanResolveDowntime(string? phase);
    public static bool CanRetryAfterDefeat(ShellTransitionContext ctx);
    public static ShellScreen ScreenForCampaign(ShellTransitionContext ctx);
}
```

- `RejectReason`: null means allowed; otherwise the reject string in §3.1.
- `CanEnter`: true iff `RejectReason` is null.
- `Require`: throws `ShellRuleException("invalid_transition", reason)` when rejected.
- `CanResolveDowntime`: true iff `phase == "downtime"`.
- `CanRetryAfterDefeat`: see §3.1.
- `ScreenForCampaign`: pure; no throw.

### 5.3 View types

All types in §2.4 are public classes or the `ShellScreen` enum, with the current public properties. No methods. No throws.

### 5.4 `GameShell` construction and properties

```csharp
public sealed partial class GameShell
{
    public const string CompanionBrenId = "companion_bren";
    public const string CompanionSeraId = "companion_sera";
    public const string CompanionHoltId = "companion_holt";
    public static readonly string[] NamedSaveSlots = ["slot_1", "slot_2", "slot_3"];

    public GameShell(string? dataDir = null, int seed = 42, string? saveDirectory = null);

    public ShellScreen Screen { get; }
    public string LastError { get; }
    public string LastMessage { get; }
    public int Seed { get; }
    public string SaveDirectory { get; }
    public RetinueParty? Party { get; }
    public CampaignRunState? CampaignState { get; }
    public TacticalEncounterState? Encounter { get; }
    public int? ForcedRoll { get; set; }
    public int? ForcedTarget { get; set; }
    public string ArrivalSceneId { get; }
    public bool ArrivalDismissed { get; }
    public int ArrivalRevision { get; }
    public string? PendingSparksMemberId { get; }
    public string? SelectedTargetId { get; }
    public bool BrenDutyDecided { get; }
}
```

**`GameShell(...)`**

- Pre: `saveDirectory` non-null and non-whitespace. `dataDir` null means `CaseEngine.DefaultDataDir()`.
- Post: catalogs loaded; Shell stream seeded; `Screen == Title`; `SaveDirectory` created; battle / chargen / save / loadout / progression sessions constructed; companion ids resolved.
- Raises: `ArgumentException` if save directory missing; `InvalidDataException` if assigned companion id mismatches; catalog / IO exceptions from loaders.

**`TransitionContext()`** — public, pure with respect to screen; reads live campaign / party / encounter.

### 5.5 Arrival

```csharp
public void SetArrivalState(string sceneId, bool dismissed);
```

- Pre: none. Null `sceneId` is stored as `""`.
- Post: Session-INV-34.
- Raises: none.

### 5.6 Views

```csharp
public TitleView Title();
public CharGenView CharGenScreen();
public HubView Hub();
public CaseView Case();
public BattleView Battle();
public EpilogueView Epilogue();
public SpendXpView SpendXp();
public LoadoutView Loadout();
```

- `Title`: always succeeds. `CanLoad` is true iff `ListSaveSlots()` is non-empty. Briefing comes from the campaign catalog root.
- `CharGenScreen`: forwards to the chargen session. Current throw / empty-view behaviour stays.
- `Hub`: requires campaign. Throws `ShellRuleException("no_campaign", "no campaign is active")` when missing. Builds the full Safe House view, including hidden unintroduced members (Session-INV-33) and `CanLeave == true`.
- `Case`: requires campaign and active case. Throws `no_campaign` or `no_active_case`. Mutates Heat copy and may repair a missing scene id. May clear stale dialogue.
- `Battle`: forwards to the battle session.
- `Epilogue`: requires campaign. Uses `CampaignState.Epilogue` or `Campaign.EvaluateEpilogue`.
- `SpendXp` / `Loadout`: forward to their sessions.

### 5.7 Campaign and screen flow

```csharp
public void GoTitle();
public void StartNewCampaign();
public void OpenLoad();
public void OpenSave();
public void CloseSave();
public void OpenHub();
public void LeaveSafehouse();
public void LaunchNextCase();
public void ContinueFromCase();
public void ReturnFromEpilogue();
public void OpenLoadout(string? memberId = null);
public void CloseLoadout();
public void OpenSpendXp(string? memberId = null);
public void CloseSpendXp();
public void OpenRequisition();
public void CloseRequisition();
```

- `GoTitle`: sets Title, clears `LastError`.
- `StartNewCampaign`: resets chargen, party, campaign, battle, session, arrival, Bren duty; screen CharGen; `LastMessage = "Magister Ivelle waits on a name."`
- `OpenHub`: no campaign → `Fail("no campaign")`. Else pause current scene / case, enter Hub, recover wipe, offer Sparks.
- `LeaveSafehouse`: no campaign → `GoTitle`. Bren gate. Downtime → `LaunchNextCase`. Case → restore paused scene if it still belongs to the current case, then Case. Epilogue / complete → Epilogue.
- `LaunchNextCase`: no campaign → Fail. Downtime → `ResolveDowntime`. Case → enter Case. Epilogue / complete → Epilogue.
- `ContinueFromCase`: null campaign → `GoTitle`. Completed case → settle, clear pause, sync seals, maybe replace `LastMessage` with meter summary. Then `ScreenForCampaign`.
- Overlay open / close: current Fail strings and return-screen rules stay.

### 5.8 Case, dialogue, Bren

```csharp
public bool ChooseCase(string choiceId);
public bool RerollCase(string choiceId);
public bool ToggleBrenAccompanying();
```

**`ChooseCase`**

- Pre: campaign in phase `case` with active case; screen Case, or Hub plus Bren open.
- Empty id → `Fail("choice is not available")`.
- Dispatches prefixes: `follow_lead:`, `focus_power:`, `continue_from_ending`, `reroll:`, Bren duty ids, `dialogue:open:`, `dialogue:close`.
- If a reroll is pending and the id is a known scene choice, declines the reroll (`settleOnComplete: false`), syncs seals, and may start battle.
- Unknown id: if the scene row exists and `min_seals` exceeds current seals, Fail with `SealStatusLabel`; else `Fail("choice is not available")`.
- Travel requires Bren duty.
- Skill check: target = `ForcedTarget ?? LeadTarget`, roll = `ForcedRoll ?? RollD100`, then both forced values cleared. Assistants from `CountAssistants`.
- Calls `Campaign.ApplyCampaignChoice(..., LeadSparks(), settleOnComplete: false)`.
- Post: seals synced; `LastMessage` formatted; dialogue kept open when the asked NPC is still in an incomplete case; pending reroll stays on Case; pending encounter starts battle.
- Returns false on Fail or battle-start `LastError`.
- Catches campaign, case, shell, tactical, and bestiary exceptions into `Fail`.

**`RerollCase`**

- Requires pending reroll, matching id if id non-empty, and `LeadSparks() >= 1`.
- Same forced / roll / assistant rules as ChooseCase, then `SpendLeadSpark`, then `Campaign.RerollCampaignChoice(..., 1, settleOnComplete: false)`.

**`ToggleBrenAccompanying`**

- No Bren → `Fail("Acolyte Bren is not assigned to this retinue")`.
- Else `SetBrenAccompanying(!bren.Active)`.

### 5.9 Hub downtime

```csharp
public bool UpgradeSafehouse();
public bool InstallUpgrade(string upgradeId);
public bool AssignDowntime(string memberId, string actionId, string? factionId = null, string? skillId = null);
public bool AssignAllDowntime(string actionId = "recuperate");
public bool ResolveDowntime();
```

- Require campaign / hub as today.
- `AssignDowntime` uses `Campaign.AssignCampaignDowntime` in downtime phase, otherwise `Downtime.AssignDowntimeAction`.
- `AssignAllDowntime` skips Dead or inactive members and already assigned members. `cultivate_contacts` passes faction `"lanternate_curia"`.
- `ResolveDowntime` requires `CanResolveDowntime`. Unassigned living active members are assigned `"recuperate"`. Then `Campaign.ResolveCampaignDowntime`. If phase becomes `case`, screen becomes Case.

### 5.10 Systems: skills, powers, requisition, leads, Sparks

```csharp
public int SkillTarget(MemberSnapshot lead, string characteristic, string skillId, int modifier = 0, bool covert = false);
public bool LearnPower(string powerId, string? memberId = null);
public bool FocusPower(string powerId, string? memberId = null, string mode = "unrestrained");
public bool RequisitionItem(string itemId, string? memberId = null, bool flashSeal = false);
public bool FollowLead(string leadId);
public bool BurnSparks(string? memberId = null);
public void OfferSparksSurvival();
public bool ResolveSparksChoice(bool burn);
public List<ShellOption> RequisitionChoices();
public List<ShellOption> LearnablePowerChoices();
public List<ShellOption> KnownPowerChoices();
public List<ShellOption> HubLeadChoices();
```

- `SkillTarget`: Heat from hub or 0; consumes prepared bonus; calls `SkillTests.Target`.
- `LearnPower`: `RequirePowerMember`; Fail on `!result.Ok`.
- `FocusPower`: battle screen → battle `UsePower(powerId, SelectedTargetId)`. Else Shell-stream `Powers.FocusPower`.
- `RequisitionItem`: requires party and Requisition screen; one attempt per item per scope; copies discretion / Heat back to hub and case; adds item to inventory and gear when successful and the item is gear.
- `FollowLead`: requires hub lead; uses Presence / `wits` plus rumour bonus; one Shell d100; removes the lead even on failure; success writes `lead_{id}` flag and clue when a case is active; failure applies `discretion_risk`.
- `BurnSparks`: default member is the first Dead or `Wounds <= 0`. Living wounded-above-zero members Fail. Calls `Sparks.BurnSparksToSurvive`. On battle screen, restores the burned member on the battle session.
- Choice list methods return empty lists when party / leads are missing.

### 5.11 Battle facade

```csharp
public void BeginPendingAction(string action);
public bool ClickTile(int x, int y);
public bool SelectTarget(string unitId);
public bool HalfMove(int x, int y);
public bool FullMove(int x, int y);
public bool Disengage(int x, int y);
public bool Aim();
public bool Attack(string? targetId = null);
public bool SemiBurst(string? targetId = null);
public bool FullBurst(string? targetId = null);
public bool Reload();
public bool ClearJam();
public bool DefensiveStance();
public bool EndTurn();
public bool UsePower(string? powerId = null, string? targetId = null);
public bool EndSustainedPower(string powerId);
public List<(int X, int Y)> ReachableMoveTiles();
public List<string> AttackableEnemyIds();
public Dictionary<string, (int Ammo, int Clip, bool Melee)> UnitAmmo();
public bool TryMoveTo(int x, int y);
public bool StepAi();
public bool StepAiUntilPlayer();
public bool AutoFight(int maxTurns = 80);
public void StartHubSkirmish();
public void LeaveBattle();
public bool EnterPendingEncounter();
public bool ResolveReaction(string choice);
public void QuickSkirmish();
```

Every method forwards to the battle session and preserves current return values, Fail strings, and screen changes. `QuickSkirmish` builds a party through chargen, clears campaign, starts the title skirmish map, and Fails on chargen / party / bestiary / grid / loop / shell exceptions.

`LeaveBattle` must still: finish / write wounds / record wipe; route skirmish to Title; route case return to Hub / Epilogue / Case as today; recover wipe only on Hub; always `OfferSparksSurvival`.

### 5.12 Chargen, loadout, progression, save facades

```csharp
public void SetCharGenName(string name);
public void SelectHomeworld(string id);
public void SelectBackground(string id);
public void SelectCareer(string id);
public void SetStatMode(string mode);
public void SelectSkill(string id);
public void SelectTalent(string id);
public void SelectLoadout(string id);
public void RollCharacteristics();
public void SetPointBuy(string characteristic, int points);
public void RollOmenPackage();
public bool AdvanceCharGen();
public void BackCharGen();
public void AddCompanion();
public bool FinishCharGen();
public bool BuyAdvance(string memberId, string kind, string advanceId);
public bool EquipWeapon(string memberId, string weaponId);
public bool EquipArmourPiece(string memberId, string armourId);
public bool UseConsumable(string memberId, string gearId);
public bool SaveGame(string slotName = "emberreach", bool overwrite = true);
public bool LoadGame(string slotName = "emberreach");
public List<string> ListSaveSlots();
```

Signatures and defaults stay. Bodies forward. `FinishCharGen` still offers Bren, starts the Emberreach campaign, and enters Case. Save / load still use Persistence behaviour, including failed-load rollback through `RestoreScreen`.

### 5.13 Internal surface retained for the port

These stay `internal` with current names and effects: `RestoreArrivalState`, `RollbackArrivalState`, `ResetArrivalState`, `RecoverWipedRetinue`, `TryBurnSparksToSurvive`, `LearnablePowers`, `KnownPowerOptions`, `RequisitionOptions`, `RestoreScreen`, `CharacteristicDisplayName`, `ResetSessionState`, `SparksDeclinedIds`, `PendingSparksMemberIdValue`, `RequisitionTriedIds`, `RequisitionCaseId`, `RestoreSparksState`, `RestoreRequisitionState`, `RestoreBrenDutyDecided`, `IsIntroducedMember`.

`MakeShellRng()` stays callable by the battle session path that currently uses it. After the cycle break, Session passes the adapter in; the adapter still maps `RandInt(min, max)` to Shell `Next(min, max + 1)`.

`CharacteristicDisplayName` strings stay exactly:

`Melee (MEL)`, `Marksmanship (MRK)`, `Strength (STR)`, `Toughness (TGH)`, `Agility (AGIL)`, `Intelligence (INT)`, `Perception (PER)`, `Willpower (WP)`, `Presence (PRS)`, else `id.ToUpperInvariant()`.

---

## 6. File plan

Hard ceiling: 400 physical lines. Estimates are post-split targets. `VesperInquest.Core.csproj` is not a `.cs` file.

| After rewrite | Responsibility | Est. lines | Mapped from |
|---|---|---:|---|
| `src/VesperInquest.Core/Session/GameShell.cs` | Facade type, ctor, properties, composition root, Title/CharGen/save forwards that belong on the root partial, `Fail`, `TransitionContext` | 280 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellState.cs` | Session-owned fields, reset / restore helpers, save-blob capture and apply | 220 | `GameShell.cs` session fields and restore methods |
| `src/VesperInquest.Core/Session/GameShellCase.cs` | `ChooseCase`, `RerollCase`, `ContinueFromCase`, outcome text, seals, assistants, travel helpers | 380 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellHub.cs` | Downtime actions, launch / leave Safe House, hub copy helpers | 260 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellViewsBuild.cs` | `Title`, `Hub`, `Case`, `Epilogue` view construction | 390 | `GameShell.cs` view methods |
| `src/VesperInquest.Core/Session/GameShellDialogue.cs` | Dialogue open / close, NPC availability, Bren offer / duty / toggle | 240 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellWipe.cs` | `OpenHub` recovery entry, `RecoverWipedRetinue`, condition clear | 90 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellSparks.cs` | Offer / resolve survival, lead spark read / spend, `BurnSparks` orchestration that Session owns | 160 | `GameShell.cs`, `GameShellSystems.cs` burn helpers |
| `src/VesperInquest.Core/Session/GameShellBattleFacade.cs` | Public battle forwards and `QuickSkirmish` | 110 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellOverlays.cs` | Chargen / loadout / XP / save public forwards | 80 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellRng.cs` | `RollD100`, `MakeShellRng`, forced-roll helpers, stream attach | 70 | `GameShell.cs:1642-1685` wrappers after Rng owns the LCG types |
| `src/VesperInquest.Core/Session/GameShellHelpers.cs` | `Pretty`, skill labels, snapshot read, armour map, lead snapshot, companion note | 200 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellArrival.cs` | Arrival banner state | 50 | `GameShell.cs` |
| `src/VesperInquest.Core/Session/GameShellSystems.cs` | Skill target, powers, requisition, follow lead, choice lists | 383 | `GameShellSystems.cs` |
| ~~`src/VesperInquest.Core/Session/GameShellViews.cs`~~ | Withdrawn in Stage 3R: view DTOs live in `Catalog/Contracts/ShellViews.cs` | — | `GameShellViews.cs` |
| `src/VesperInquest.Core/Session/ShellTransitions.cs` | Screen / phase gate | 74 | `ShellTransitions.cs` |
| `src/VesperInquest.Core/Session/ShellRuleException.cs` | Guard exception | 9 | `ShellRuleException.cs` |
| `src/VesperInquest.Core/VesperInquest.Core.csproj` | Core project settings | 10 | same path |

Blueprint §11.10 names are kept. Extra files exist only for the line ceiling. Nested controller types are not Session files.

Old paths under `Shell/` become unused after the move. Facades are not required for Session types other than keeping `GameShell` public.

Largest planned Session `.cs` file: `GameShellViewsBuild.cs` at about 390 lines.

---

## 7. Determinism

### 7.1 Streams Session touches

| Stream | Session role |
|---|---|
| `Shell` (`ShellLcg`) | Session draws and advances this stream |
| `LegacyShellRandom` (`CountingRandom`) | Session holds it when Persistence restores an old save; Session `RollD100` then uses `System.Random.Next(1, 101)` |
| `Encounter` | Session does not draw. Battle session does |
| `InitiativeSide` | Session does not draw |
| `Chargen` | Session does not draw. `OfferBren` and chargen session call Entities chargen with explicit seeds |
| `Downtime` | Session does not draw. Hub resolve calls Campaign / Downtime |
| `BestiaryBudget` | Session does not draw |
| `InjectedRandom` | Session injects `MakeShellRng()` into Powers, Investigation, and battle Focus Power |

### 7.2 Shell LCG (must stay)

```
StateValue = unchecked((uint)seed) at construction
Next: Calls++; StateValue = Lcg.LcgNext(StateValue);
      return Lcg.RangeInclusive(StateValue, minInclusive, maxExclusive - 1)
```

`RollD100()` = `_rng.Next(1, 101)` — one advance, inclusive 1..100 (`GameShell.cs:1203`, `:1656-1661`).

`MakeShellRng().RandInt(min, max)` = `Next(min, max + 1)`.

### 7.3 Exact Session draw order

Session itself draws only in these places, and only when the corresponding `ForcedRoll` is null:

1. `ChooseCase` skill check: compute target first (`ForcedTarget ?? LeadTarget`), then `ForcedRoll ?? RollD100()`. One Shell draw if unforced.
2. `RerollCase` skill check: same order, one Shell draw if unforced. Spark spend happens after the roll and draws nothing.
3. `FollowLead`: compute `SkillTarget` first (no Shell draw), then `ForcedRoll ?? RollD100()`. One Shell draw if unforced.

Session passes `MakeShellRng()` without drawing first:

4. Out-of-battle `FocusPower` → `Powers.FocusPower` consumes the Shell stream. Draw count is Rules-owned and must stay.
5. `RequisitionItem` → `Investigation.RequisitionItem` consumes the Shell stream. Draw count is Campaign-owned and must stay.
6. Battle `UsePower` / battle-screen `FocusPower` → Combat calls `MakeShellRng()` and `Powers.FocusPower(..., "unrestrained")`. Session must not add a draw before that call.

No Session draw occurs for: dialogue, Bren duty, downtime assign / resolve, requisition open, wipe recovery, Sparks offer / decline, arrival, save, load, view builds, `LearnPower`, `BurnSparks`.

`DeclineCampaignReroll` draws nothing on the Shell stream.

If `ForcedRoll` is set, the Shell stream does not advance for that test.

`FollowLead` does not read or clear `ForcedTarget`.

`ChooseCase` paths that return before the skill-check block (`follow_lead`, `focus_power`, `continue_from_ending`, Bren ids, dialogue open / close, pending-reroll decline) do not clear `ForcedRoll` or `ForcedTarget`.

Golden transcript case tests use this one-draw Shell path. Do not switch them to Dice `RollD100`.

---

## 8. Behaviour preservation

The port is a move. Every current Session behaviour stays byte-identical, including player-facing strings.

### 8.1 Constructor and catalogs

- Empty save directory throws (`GameShell.cs:109-110`).
- `TacticalLoop.BindDataDirectory` (`:112`).
- Loads chargen, downtime, bestiary, Emberreach campaign, turn order, tactical maps, `GameData`, `ShellContent` (`:116-123`).
- Companion id check (`:124-127`).
- Nested controllers constructed with the host (`:128-132`) become held sessions with the same observable results.
- `Directory.CreateDirectory(SaveDirectory)` (`:133`).

### 8.2 Screens and messages

- Guarded `Screen` setter (`:31-38`).
- `Fail` writes both strings (`:1206-1209`).
- `RestoreScreen` bypass (`:1214`).
- `GoTitle`, `StartNewCampaign` message, `ReturnFromEpilogue` (`:507-525`, `:1066`).

### 8.3 Views

- Title slots and briefing (`:136-145`).
- Hub resource line, copy fallbacks, faction rows, upgrade lock text, Bren toggle detail, `CanLeave = true` (`:149-261`).
- Case Heat copy, missing-scene repair, clue names, completed-case single choice, dialogue collapse, rumour rows, focus-power rows, reroll insert, Bren briefing insert (`:263-427`).
- Unavailable seal choices appended disabled when seals are 0 (`:1571-1592`).
- Travel labels `"[Travel → {destination}] {label}"` unless the destination is an ending (`:1508-1516`).
- Epilogue ending rows `"{case_id}: {ending_id}"` (`:494-504`).
- Debrief block text (`:1532-1567`).

### 8.4 Case flow

- Screen / phase guards and Bren-from-Hub exception (`:565-576`).
- Prefix dispatch (`:578-613`).
- Pending reroll decline of a known choice (`:615-644`).
- Seal Fail uses `SealStatusLabel` (`:654-658`).
- Covert lead target (`:1068-1072`).
- `ApplyCampaignChoice` with `settleOnComplete: false` (`:682`).
- Outcome fallback `"The choice is made, and the harbour keeps its own counsel."` (`:1094`).
- Clue sentence, discretion sentence, pending-reroll sentence, encounter sentence (`:1098-1133`).
- Discretion delta helper (`:1594-1620`). The empty discretion comment block (`:1106-1109`) stays; it must not start writing extra text.

### 8.5 Reroll and Sparks

- Reroll guards and messages (`:727-785`).
- Direct spark decrement (B25, `:1152-1157`).
- Assist cap (B21, `:1160-1164`).
- `LeadSnapshot` fallback characteristics all 30 (`:1167-1174`).
- Wipe recovery text and Dead skip (B18, B28, `:919-947`).
- Offer / resolve Sparks (`:953-985`).
- `BurnSparks` vs `TryBurnSparksToSurvive` predicates (`GameShellSystems.cs:168-204`).
- Round-damage condition clear, including fallback `"bleeding"` / `"burning"` when the id is missing from the catalog (`GameShell.cs:987-1005`).

### 8.6 Hub, downtime, Bren, arrival

- Upgrade / install / assign / resolve messages (`:804-897`).
- `AssignAllDowntime` cultivate faction (`:863`).
- `OpenHub` pause + recover + offer (`:908-916`).
- Arrival set / restore / rollback / reset (`:76-105`).
- `OfferBren` party-size gate and message (`:1373-1392`).
- Bren duty messages and Case return when legal (`:1394-1408`).
- Bren travel gate (B19, `:1414-1418`).
- `LeaveSafehouse` paused-scene restore (`:1428-1443`).
- Companion note (`:1360-1366`).
- Seal labels (`:1368-1371`).

### 8.7 Systems

- Prepared bonus consume (`GameShellSystems.cs:16-36`).
- Learn / Focus messages, including `" The Hollow answers."` (`:244-252`).
- Requisition scope, one-attempt Fail strings, inventory / gear add (`:77-124`, `:263-292`).
- Follow-lead success / failure messages (`:126-166`).
- Requisition options skip owned gear and armour, never weapons (`:362-381`).

### 8.8 RNG and forced tests

- One-draw `RollD100` (B08, `:1203`).
- Forced roll / target consumption rules in §7.3.
- Nested LCG / CountingRandom / ShellRng behaviour (`:1642-1685`) until those types move to Rng; after the move the wrappers must match.

### 8.9 Sync copies (B48)

- Case Heat copy (`:269`).
- `SyncPartySeals` (`:1243-1251`).
- `PendingSparksMemberId` (`:950-951`).
- Battle wound / seal copies that Session triggers before save stay triggered the same way.

### 8.10 Known bugs preserved (blueprint §12) that fall in Session

Do not fix these.

| Id | Bug | Evidence in Session or Session-facing call |
|---|---|---|
| B08 | Shell d100 is one draw; Dice / TurnOrder d100 is two draws | `GameShell.cs:1203` |
| B14 | Wipe recovery on leave-battle runs only when the return screen is Hub; Case return leaves `PendingWipeRecovery` | Session `OpenHub` / `RecoverWipedRetinue`; leave-battle Hub gate `BattleController.cs:1041-1042` |
| B18 | Dead stay Dead on wipe recovery | `GameShell.cs:929-947` |
| B19 | Bren duty gate blocks travel until decided | `GameShell.cs:1414-1418` |
| B21 | Assist cap 2 used by Session case tests | `GameShell.cs:1160-1164` |
| B25 | Case reroll decrements `SparksCurrent` directly | `GameShell.cs:1152-1157` |
| B26 | Heal / shrug / initiative / bonus DoS spark spends not wired in the shell | Session public API has no such spends |
| B28 | Wipe recovery never burns a Spark | `GameShell.cs:919-928` |
| B33 | Process-wide static catalogs; Session still binds the data directory | `GameShell.cs:112` |
| B48 | Duplicated seals / Heat / sparks runtime copies | `GameShell.cs:1243-1251`, `:269`, `:950-951` |

Session-facing preservation of other subsystems' bugs, without moving those bugs into Session:

- B04 / B05: Session keeps forwarding battle `UsePower` and supplying Shell RNG. Soak skip stays in Combat.
- B15: Session displays the empty choice list Campaign returns.
- B29: Session `UsePower` remains callable; text-shell omission stays in Renderer.

### 8.11 Other current quirks that must stay

- `FollowLead` ignores `ForcedTarget`.
- `Hub()` `CanLaunchCase` is true for both `case` and `downtime` phases (`:165`).
- `LaunchLabel` changes only in downtime (`:166`).
- `IsIntroduced` empty-set rule (`:1468-1471`).
- `LeadSparksSafe` swallows exceptions (`:1279-1283`).
- `TierRank` returns 0 on any throw (`:1526-1530`).
- `ChoiceTravels` treats a `next_scene` equal to the current scene as non-travel (`:1474-1486`).
- `RequirePowerMember` prefers the first member with `ChannelRating > 0`, else `Members[0]` (`GameShellSystems.cs:206-212`).
- `KnownPowerChoices` uses the first member with any known power (`:308-312`).
- `RequisitionChoices` uses `Members[0]`, not the leader id (`:295-298`).
- `CloseRequisition` maps a stored Requisition return to Hub (`:285-292`).
- Constructor default seed 42.
- `NamedSaveSlots` values `slot_1`, `slot_2`, `slot_3`.

---

## 9. Test hooks

Session is already headless. Tests construct `GameShell` with a data directory, seed, and save directory. No Godot.

### 9.1 Seams

| Seam | Use |
|---|---|
| `GameShell(dataDir, seed, saveDirectory)` | Deterministic construction |
| `ForcedRoll` / `ForcedTarget` | Pin case and follow-lead tests without consuming the Shell stream when only the roll is forced; pin target independently on case tests |
| `Seed` | Chargen / Bren / campaign seeds |
| `Screen`, `LastError`, `LastMessage` | Observe transitions and Fail strings |
| `TransitionContext()` | Drive `ShellTransitions` without a UI |
| `ShellTransitions.*` | Pure gate tests |
| `SetArrivalState` / arrival properties | Banner persistence |
| `PendingSparksMemberId`, `BrenDutyDecided` | Wipe and duty UX |
| Internal restore helpers | Save / load round-trip without opening Godot |
| Temporary save directory | Persistence IO through the facade |
| `MakeShellRng` adapter | Assert Shell `RandInt` mapping |

No new public test-only API is required. Do not add Godot references to reach these seams.

### 9.2 Pure functions

- `ShellTransitions.RejectReason`, `CanEnter`, `CanResolveDowntime`, `CanRetryAfterDefeat`, `ScreenForCampaign`
- `GameShell.CharacteristicDisplayName`
- Seal label helper (currently private; tests lock it through `Case()` / Fail strings)
- Travel / destination / ending helpers, locked through `Case()` choice labels

### 9.3 Fakes

A later Harness may fake battle / save sessions only if the public `GameShell` results stay identical. The port itself keeps real Core sessions. Catalog files stay real `data/` JSON.

### 9.4 Key behaviours a QA lead should lock

1. Constructor rejects missing save directory; default seed 42; Title after construct.
2. `ShellTransitions` table, including Case without an active case and Battle without an encounter.
3. `StartNewCampaign` → CharGen → `FinishCharGen` → Case, Bren offered, duty undecided.
4. Travel and `LeaveSafehouse` blocked until Bren duty is decided; both duty messages.
5. Dialogue open / close / scene-change clear; Magister and Bren labels.
6. Case skill check uses one Shell draw; `ForcedRoll` suppresses the draw; golden seed 42 case path stays byte-identical.
7. Failed case test with sparks offers reroll; reroll decrements `SparksCurrent` directly; decline settles the failure.
8. Assistants cap at 2; covert unless `loud_arrival`.
9. Pending encounter starts battle; `EnterPendingEncounter` retry path.
10. Leave battle to Case after a wipe does not recover; `OpenHub` recovers non-Dead fighters and leaves Dead dead; no Spark is burned by recovery.
11. Sparks survival offer order, decline memory, burn success, and battle restore.
12. `OpenHub` pauses the scene; `LeaveSafehouse` restores it when the case is unchanged.
13. Requisition one attempt per item per case / downtime scope; Heat and Discretion write back.
14. Follow-lead removes the rumour on success and failure; `ForcedTarget` unused.
15. Out-of-battle Focus Power uses Shell RNG; battle Focus Power still uses Shell RNG and `"unrestrained"`.
16. Arrival revision bumps only on change; load restore does not resurrect a dismissed banner.
17. Save / load facade still round-trips shell keys Session owns; failed load restores screen through `RestoreScreen`.
18. `QuickSkirmish` returns to Title on leave and does not create a campaign.
19. Player-facing strings listed in §8 stay exact.
20. `--check-golden` remains the byte-identity gate after Session extraction.

---

## 10. Implementation constraints

- Strict C#. Nullable enabled. 0 warnings.
- Core never references Godot.
- Keep unlicensed game terms. Say retinue.
- No personal data, secrets, timezone or location strings, or telemetry.
- Do not refresh `tests/golden/emberreach_seed42_cases3.txt`.
- Do not fix §8.10 bugs.
- After Session step 9, every Session `.cs` file is ≤ 400 physical lines.
- Nested controllers no longer hold `GameShell`.
