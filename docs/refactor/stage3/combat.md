# Stage 3 — Combat subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Combat extract. **Zero behaviour change.** Implementers port; they do not fix bugs, unify power paths, or refresh `tests/golden/emberreach_seed42_cases3.txt`.

**Inputs.** Stage 2 blueprint `docs/refactor/stage2-blueprint.md` on `cursor/refactor-stage2-blueprint-cee8`, plus the Combat-owned sources listed in blueprint §10. Citations are `path:line` against that tree.

**Game terms.** Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern's Wrath, Wound Severity, Volley, Sweep.

**Language.** Strict C#. Nullable enabled. No `dynamic`. 0 warnings. Core never references Godot. Say **retinue**.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.6)

Combat owns:

- Encounter state, initiative, turn order, action economy, reactions, AI.
- Volley / Sweep *application* at the encounter (calling Rules for the math).
- Encounter serialize / deserialize.
- Battle session glue currently in nested `GameShell.BattleController`: start, player actions, tile clicks, AI stepping, auto-fight, battle Focus Power application onto combatants, log formatting, wound/ammo/gear sync with the retinue, wipe *flags*.

Combat does **not** own:

- Hub wipe recovery UX, Lantern-Spark survival prompts, screen transitions (`Session`).
- Attack resolution math, soak, hit locations, `ApplyWounds`, Wound Severity (`Rules`; today `TacticalLoopAttack.cs` / `TacticalLoopCombat.cs`).
- Grid pathing, LoS, cover (`Grid`).
- Character sheet / loadout lookup (`Entities`).
- Catalog JSON load (`Catalog`), except the process-wide bind/cache wrappers Combat still exposes.
- `TurnOrderRng` (`Rng`).
- Save envelope (`Persistence`). Persistence *calls* Combat serialize.
- Game2D tile-click interpretation (`Renderer`). Shell still sends every tile to `ClickTile`.

### 1.2 Allowed dependencies (blueprint §2.6, §3)

Combat may call **Catalog, Rng, Rules, Grid, Entities**.

Combat must not call Campaign, Session, Persistence, Hud, Input, Renderer, or Harness.

During the port, existing public type names stay in `namespace VesperInquest.Core` as facades. New files live under `src/VesperInquest.Core/Combat/` in namespace `VesperInquest.Core.Combat`. Architecture tests key off **folder**.

### 1.3 Owned files today (blueprint §10 Combat)

| Path | Lines |
|---|---:|
| `src/VesperInquest.Core/BattleTargetClick.cs` | 14 |
| `src/VesperInquest.Core/Shell/BattleController.cs` | 1990 |
| `src/VesperInquest.Core/TacticalLoop.cs` | 517 |
| `src/VesperInquest.Core/TacticalLoopActions.cs` | 320 |
| `src/VesperInquest.Core/TacticalLoopAi.cs` | 379 |
| `src/VesperInquest.Core/TacticalLoopReactions.cs` | 130 |
| `src/VesperInquest.Core/TacticalLoopResults.cs` | 675 |
| `src/VesperInquest.Core/TacticalLoopTurns.cs` | 319 |
| `src/VesperInquest.Core/TacticalLoopTypes.cs` | 389 |

Rules-owned files Combat currently shares as `TacticalLoop` partials (Combat **calls**, does not move): `TacticalLoopAttack.cs`, `TacticalLoopCombat.cs`.

### 1.4 Session / Persistence / Entities call sites Combat must keep serving

These live in other owners. Combat exposes the same operations; Session/Persistence/Entities keep their files.

- Session `GameShell` forwards every battle method (`GameShell.cs:1018-1064`).
- Persistence reads/writes `Encounter`, `BattleReturn`, `SkirmishOnly`, `BattleMemberIds`, `ClipAmmo`, `BattleSerial`, `WipeFighterIds`, `PendingWipeRecovery` (`SaveLoadController.cs:65-75`, `:413-446`).
- Entities loadout calls `SyncMemberWoundsFromBattle` and `ApplyConsumableWounds`.
- Session sparks calls `RestoreBurnedMember`.

### 1.5 Open boundary questions

The blueprint is the authority. Each item records the **least invasive assumption** used in this spec. Do not silently move the boundary.

**Q1. `TacticalLoopCombat.cs` mixes Rules math with Combat turn helpers.**  
Blueprint §10 assigns the whole file to Rules. The same file currently holds `CurrentCombatant`, `RefreshStatus`, `CanMove`, `RefreshLife`, `HalfMovePoints`, `CanAct`, `DropLastWick`, `ReadyWeapon` callers, plus `ApplyWounds`. Combat partials call those helpers.  
**Ruling (Stage 3R Combat Q1):** Combat owns `CurrentCombatant`, `Living`, `RefreshStatus`, `HalfMovePoints`, `CanAct`, and `CanMove`. Rules owns `ApplyWounds` / `ResolveCriticalHit` / hit-location / soak / `RefreshLife`. Combat extraction (step 6) does not copy the math. Combat keeps `SyncPositions`, `BeginTurn`, `AdvanceTurn`, `ExecuteAction`.

**Q2. `TurnOrderCatalog` and `ValidateTurnOrder` live in Combat-owned files today.**  
Catalog owns load/validate halves of `TacticalLoop` (blueprint §2.1). `TacticalLoopTypes.cs:12-21` and `TacticalLoop.cs:235-332` currently define them.  
**Assumption.** After Catalog step 1, Combat facades call Catalog. Combat still exposes `TacticalLoop.LoadTurnOrder`, `ValidateTurnOrder`, `Catalog`, `BindDataDirectory` with the same signatures and cache behaviour (B33).

**Q3. `LoopCombatant` is a Catalog contract (blueprint §3, §11.2) and is also serialized by Combat.**  
**Assumption.** The type stays in `VesperInquest.Core` with the current public fields. Combat owns `ToDictionary` / `FromJson` behaviour (keys, legacy `ws`/`bs`, injury migration). Catalog may hold the field bag; Combat serialize files own the dictionary shape.

**Q4. `BattleController` is nested in `GameShell` and reads `_host`.**  
Combat must not depend on Session.  
**Assumption.** `BattleSession` is constructed with a `BattleSessionPorts` bag (catalogs, party, loadout lookup, shell RNG factory, seed, chapter index, last-message strings). Session fills the bag. Combat never takes `GameShell`. Screen changes, `CaseEngine.ResolvePendingEncounter`, `RecoverWipedRetinue`, and `OfferSparksSurvival` stay in Session. `LeaveBattle` on Combat writes wounds, records wipe flags, and clears the encounter; Session applies the rest in the same order as `BattleController.cs:1022-1044`.

**Q5. `BattleController` throws and catches `ShellRuleException` (Session-owned).**  
**Assumption.** `BattleSession` methods that today return `bool` keep returning `bool` and set `LastError` / `LastMessage`. They do not throw `ShellRuleException`. `TacticalLoopException` and `TacticalGridException` stay. Session facade maps `LastError` onto `GameShell.LastError` exactly as `_host.Fail` does today.

**Q6. `ReachableMoveTiles` / `AttackableEnemyIds` gate on `_host.Screen != ShellScreen.Battle` (`BattleController.cs:799`, `:819`).**  
**Assumption.** Session facade keeps the screen gate. `BattleSession` assumes it is only queried while a battle is the active shell screen, matching current results when Session calls it.

**Q7. `StartHubSkirmish` / `EnterPendingEncounter` read Campaign and shell content.**  
Combat must not call Campaign.  
**Assumption.** Session resolves map id, adversary ids, return screen, and intro, then calls `BattleSession.StartBattle(...)`. Public `GameShell.StartHubSkirmish` / `EnterPendingEncounter` stay on Session and keep current fail strings.

**Q8. `LoopCombatant.FromJson` and encounter log parse call `SaveLoad.FromJsonElement` (`TacticalLoopTypes.cs:266`, `:362`).**  
Combat must not call Persistence.  
**Assumption.** Combat uses a local converter that produces the same `Dictionary<string, object?>` / list tree `SaveLoad.FromJsonElement` produces today. Persistence keeps its own copy. Byte-identical encounter JSON is the gate.

**Q9. `LocationArmourOf` and `CharIds` live on `GameShell`.**  
**Assumption.** Session/Entities pass the per-location armour map and the fallback characteristic id list into `PlayerCombatant`. Values stay identical to `GameShell.LocationArmourOf` and `CharIds`.

**Q10. Battle Focus Power draws the Shell stream (`BattleController.cs:508`).**  
**Assumption.** Session injects `Func<IRng>` that returns the same shell RNG `MakeShellRng()` returns today. Combat must not construct an Encounter RNG for Focus Power.

**Q11. `Pretty` is `GameShell.Pretty` (`GameShell.cs:1223-1224`).**  
**Assumption.** Combat log formatting copies that exact transform: split on `_`, drop empties, upper-case the first char of each part, join with spaces.

**Q12. Wipe recovery Hub gate is in `LeaveBattle` (`BattleController.cs:1041-1042`) and Session `RecoverWipedRetinue`.**  
Blueprint: Combat does not own Hub wipe UX except flags Session already reads.  
**Assumption.** Combat still sets `PendingWipeRecovery` and `WipeFighterIds` in `RecordWipeIfNeeded`. Session still recovers only when the return screen is Hub. Case return still leaves the flag set (B14).

**Q13. `Conditions.EnsureConditionState` is Rules; Combat sync calls it.**  
**Assumption.** Combat may call that Rules/Entities public helper. Behaviour of the call stays.

---

## 2. Data structures

All encounter types below are **mutable** unless marked otherwise. Combat owns the encounter instance for the life of a battle. Session holds the `BattleSession`. Persistence snapshots JSON; it does not own live combatants.

### 2.1 `TacticalLoopException`

```csharp
public sealed class TacticalLoopException : InvalidOperationException
{
    public string Code { get; }
    public TacticalLoopException(string code, string message);
}
```

Immutable after construction. `Code` is the machine token (`encounter_over`, `pending_reaction`, …). `Message` is the current English text.

### 2.2 `TurnOrderRng` (owned by Rng after step 2; Combat constructs it)

Mutable `State`. `RandInt` advances then maps. `D100()` = `RandInt(0,9)*10 + RandInt(1,10)`. `Die(sides)` = `RandInt(1, sides)`. Combat must keep constructing `new TurnOrderRng(state.RngState, catalog)` at the same call sites.

### 2.3 `LoopCombatant` (mutable field bag)

Ownership: one instance per unit id inside `TacticalEncounterState.Combatants`. Not shared across encounters.

| Field | Type | Default / notes |
|---|---|---|
| `Id` | `string` | required |
| `Faction` | `string` | `"lanternate"` players, `"opposition"` foes in shell battles |
| `Agility`, `Melee`, `Marksmanship`, `Tgh`, `Wp` | `int` | `Wp` default 30 on the type; shell player uses snapshot `wp` or 35 |
| `Wounds`, `WoundsMax` | `int` | |
| `Armour` | `int` | body fallback |
| `WeaponDamageCount` | `int` | default 1, serialized only if `> 1` |
| `WeaponDamageSides`, `WeaponBonus`, `WeaponPen`, `WeaponRange` | `int` | |
| `HalfActionsLeft` | `int` | default 2 |
| `ReactionAvailable` | `bool` | default true |
| `AimBonus` | `int` | |
| `DefensiveStance` | `bool` | |
| `Conditions` | `List<string>` | |
| `Alive` | `bool` | default true |
| `AiRole`, `TemplateId` | `string` | |
| `Talents` | `List<string>` | |
| `Surprised` | `bool` | |
| `Initiative`, `InitiativeRoll`, `InitiativeReroll` | `int` | |
| `Delayed` | `bool` | |
| `WeaponSpent` | `bool` | |
| `WeaponClip`, `Ammo` | `int` | |
| `ReloadActions` | `int` | default 2 |
| `WeaponRofSingle/Semi/Full` | `int` | |
| `WeaponTraits` | `List<string>` | |
| `Jammed` | `bool` | |
| `ArmourByLocation` | `Dictionary<string,int>` ordinal | serialized only if count > 0 |
| `ConditionRounds` | `Dictionary<string,int>` ordinal | |
| `WeaponDamageType` | `string` | default `"impact"` |
| `CriticalDamage` | `int` | |
| `MaxCriticalDamage` | `int` | default 10 |
| `Fatigue` | `int` | |
| `CriticalInjuries` | `List<Dictionary<string,object?>>` | |
| `DisabledLimbs` | `List<string>` | |
| `Dead` | `bool` | |
| `OpeningTurnDone` | `bool` | |
| `CarriedDamageConditions` | `List<string>` | |
| `MovedThisRound`, `ExtraDodgeUsed`, `WarrantRefused` | `bool` | |
| `SustainedDefenceBonus` | `int` | |
| `X`, `Y` | `int` | |
| `Facing` | `string` | default `"n"` |

`ToDictionary` key order and omissions stay as `TacticalLoopTypes.cs:111-174`. `FromJson` keeps legacy keys `ws`/`bs`, ammo fallback, and Wound Severity migration (`:176-292`).

### 2.4 `TacticalEncounterState` (mutable; Combat owns)

| Field | Type | Notes |
|---|---|---|
| `RoundNumber` | `int` | starts at 1 |
| `TurnIndex` | `int` | index into `InitiativeOrder` |
| `InitiativeOrder` | `List<string>` | unit ids |
| `Board` | `TacticalBoard` | Grid type; Combat mutates occupancy via Grid APIs |
| `Combatants` | `Dictionary<string, LoopCombatant>` ordinal | |
| `CombatLog` | `List<Dictionary<string,object?>>` | append-only during a fight |
| `Status` | `string` | `active` / `victory` / `defeat` / `retreated` |
| `RngState` | `uint` | Encounter stream |
| `TurnBegun` | `bool` | |
| `MapId` | `string` | |
| `Seed` | `int` | original start seed, not mixed |
| `InteractivePlayerReactions` | `bool` | shell battles set true |
| `PendingReaction` | `PendingReactionState?` | |

Serialize keys: `TacticalLoopTypes.cs:311-331`. `interactive_player_reactions` and `pending_reaction` omitted when unset/false.

Deserialize requires every combatant id on the board, every initiative id in combatants, `status` in `Statuses`, `rng_state` uint32 (`:334-388`). On load, `unit.Fighting = combatant.Alive && combatant.Wounds > 0 && !combatant.Dead` — this does **not** honour `last_wick_standing`.

### 2.5 Result types (immutable after return except noted)

Keep current types and `ToDictionary` shapes in `TacticalLoopResults.cs`:

- `PathPoint` record `(int X, int Y)`
- `CriticalInjuryEffects`, `CriticalInjuryResult` (`Clone`, `FromDictionary`)
- `ReactionResult`
- `HitDetail`
- `PendingReactionState` (legacy `ws_bonus` / `total_bs_modifier`)
- `AttackResult` — `Choice` and `Advance` are settable
- `MoveActionResult`
- `BeginTurnResult`, `BeginTurnOutcome`
- `AdvanceTurnResult`
- `ActionResult` — most fields settable; computed `Kind`/`RangeBand`/`CoverAp`/`Distance`/`DefenderAlive`/`TotalMarksmanshipModifier` read `Shot`
- `AiActionRecord`, `AiTurnResult`
- `RetreatResult`
- `LoopResultConvert` stays internal to Combat results

`AttackResult.ToDictionary` pending shape vs finished shape stays (`:306-383`). `ActionResult.ToDictionary` merge rules stay (`:525-568`): shot keys overlay; `ammo`/`weapon_clip`/`jammed`/`hit`/`roll`/`target`/`damage_dealt`/`defender_wounds` omitted when `Shot` is set; `advance` placement depends on `Delayed`.

### 2.6 `BattleSession` owned state (mutable)

Replaces nested `BattleController` fields. No `GameShell` reference.

| Field | Type | Persist |
|---|---|---|
| `Encounter` | `TacticalEncounterState?` | encounter JSON |
| `PendingBattleAction` | `string` | no |
| `SelectedTargetIdValue` | `string?` | no |
| `SelectedX`, `SelectedY` | `int?` | no |
| `SkirmishOnly` | `bool` | yes |
| `BattleReturn` | `string` | yes (`case`/`hub`/`title`) |
| `BattleIntro` | `string` | no |
| `LeadUnitId` | `string` | no |
| `UnitNames` | `Dictionary<string,string>` ordinal | rebuilt |
| `ShellLog` | `List<string>` | no |
| `BattleMemberIds` | `Dictionary<string,string>` ordinal | yes |
| `ClipAmmo` | `Dictionary<string,int>` ordinal | yes (B47: keyed by **member** id) |
| `BattleSerial` | `int` | yes |
| `WipeFighterIds` | `List<string>` | yes |
| `PendingWipeRecovery` | `bool` | yes |
| `LastError` | `string` | no |
| `LastMessage` | `string` | no |

`ResetForNewCampaign` clears encounter, skirmish, wipe flags, clip ammo, serial, member ids, names, selection, pending action, shell log (`BattleController.cs:83-98`).

### 2.7 `BattleSessionPorts` (immutable bag, Session fills)

```csharp
public sealed class BattleSessionPorts
{
    public required TurnOrderCatalog TurnOrder { get; init; }
    public required JsonElement Maps { get; init; }
    public required GameData GameData { get; init; }
    public required BestiaryCatalog Bestiary { get; init; }
    public required RetinueParty? Party { get; init; }          // Session updates when party changes
    public required int Seed { get; init; }
    public required int ChapterIndex { get; init; }             // CampaignState?.ChapterIndex ?? 0
    public required Func<IRng> MakeShellRng { get; init; }      // Shell stream
    public required Func<MemberSnapshot, JsonElement?> FindWeapon { get; init; }
    public required Func<MemberSnapshot, Dictionary<string, int>> LocationArmourOf { get; init; }
    public required Func<MemberSnapshot, string> LoadoutSummary { get; init; }
    public required Func<string> LeadLoadoutSummary { get; init; }
    public required IReadOnlyList<string> CharacteristicIds { get; init; } // current CharIds
}
```

`Party` is a live Entities object. Combat mutates member snapshots during wound sync, matching today.

### 2.8 `BattleLeaveResult` (immutable; Session consumes)

```csharp
public sealed record BattleLeaveResult(
    string? Status,
    bool SkirmishOnly,
    string BattleReturn,
    bool VictoryResolvedPendingEncounter);
```

Session uses this to set `Screen` and call Campaign. Combat does not set `Screen`.

### 2.9 View DTOs

`BattleView`, `ShellTile`, `ShellInitiativeRow`, `ShellRosterRow`, `ShellBattleAction` stay Catalog contracts. Combat fills them. Field set stays `GameShellViews.cs:64-115` and `:229-276`.

### 2.10 `BattleTargetClick`

Static, stateless. Inputs: `BattleView`, attackable ids, unit id. Output: bool.

---

## 3. State machines

### 3.1 Encounter status

```mermaid
stateDiagram-v2
    [*] --> active: StartTacticalEncounter
    active --> victory: RefreshStatus no living foes and some living players
    active --> defeat: RefreshStatus no living players
    active --> retreated: RetreatEncounter
    victory --> [*]
    defeat --> [*]
    retreated --> [*]
```

| State | Events | Guard | Next |
|---|---|---|---|
| `active` | `RefreshStatus` | `Status != "retreated"`; living = `Alive && (Wounds > 0 \|\| last_wick_standing)` (`TacticalLoopCombat.cs:128-133`) | `victory` / `defeat` / `active` |
| `active` | `RetreatEncounter` | none | `retreated`; `TurnBegun = false`; log `retreated` |
| `active` | `ExecuteAction` / `BeginTurn` / `RunAiTurn` | `Status == "active"` else `TacticalLoopException` `encounter_over` | same or terminal via `RefreshStatus` |
| `victory` / `defeat` / `retreated` | any action | — | reject `encounter_over` |
| `retreated` | `RefreshStatus` | — | stays `retreated` |

Terminal: `victory`, `defeat`, `retreated`.

Living for **status** includes Last Wick. Living for **turn advance** requires `Alive && Wounds > 0` (`TacticalLoopTurns.cs:225`). That split is B11 and stays.

### 3.2 Turn loop

```mermaid
stateDiagram-v2
    [*] --> NeedBegin: Start / AdvanceTurn sets TurnBegun false
    NeedBegin --> Begun: BeginTurn success
    NeedBegin --> NeedBegin: BeginTurn skipped actor then AdvanceTurn
    Begun --> Begun: ExecuteAction non-delay non-end
    Begun --> NeedBegin: delay / end_turn / current down
    Begun --> WaitReaction: pending player reaction
    WaitReaction --> Begun: ResolvePendingReaction
    Begun --> Terminal: RefreshStatus leaves active
```

| State | Event | Guard | Next |
|---|---|---|---|
| NeedBegin (`TurnBegun == false`) | `ExecuteAction` | status active, no pending reaction | calls `BeginTurn`; if status not active returns `EncounterStopped` |
| NeedBegin | `BeginTurn` | current exists; if already begun and current dead, advance | Begun or skip-advance |
| Begun | `ExecuteAction` | `CanAct`; action known; preconditions; half-actions | Begun; maybe `AdvanceIfCurrentDown` |
| Begun | `delay` / `end_turn` | — | write RNG, `AdvanceTurn` |
| Begun | actor `!Alive` after begin already true | — | `TurnBegun = false`, `AdvanceTurn` |
| WaitReaction | `ExecuteAction` | `PendingReaction is not null` | throw `pending_reaction` |
| WaitReaction | `ResolvePendingReaction` | choice `dodge`/`parry`/`take_hit`; parry only vs melee | clear pending; maybe advance if current down |
| any active | `AdvanceIfCurrentDown` | pending reaction set | return null (do not advance) |

`BeginTurn` resets `HalfActionsLeft` to 2, `ReactionAvailable` true, clears stance and delayed, sets movement points, ticks hazards then conditions, writes `RngState`, sets `TurnBegun = true`, `SyncPositions`. If `!CanAct`, immediately `AdvanceTurn`.

Round wrap (`AdvanceTurn`): increment `RoundNumber`, clear `Delayed` (only on natural wrap past last index), `MovedThisRound`, `ExtraDodgeUsed`, `DropLastWick`. Delay-from-last also increments round. If `NextLivingIndex` wraps (`livingIndex < nextIndex`), increment round again and drop Last Wick / extra dodge / moved flags **without** clearing delayed on that second wrap path (`TacticalLoopTurns.cs:285-294`).

### 3.3 Pending reaction (shell battles)

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Waiting: hit on player defender and InteractivePlayerReactions and reaction arg null
    Waiting --> Idle: ResolvePendingReaction
    Waiting --> Waiting: any other battle action Fail
```

| State | Event | Guard | Next |
|---|---|---|---|
| Idle | attack hits player | `InteractivePlayerReactions && requested is null && defender.ReactionAvailable && defender.Alive && player defender && non-player attacker` | Waiting; `AttackResult.PendingReaction = true` |
| Waiting | `ExecuteBattle` / `UsePower` / `TryMoveTo` | — | Fail `"resolve the waiting reaction first"`; return false |
| Waiting | `TacticalLoop.ExecuteAction` | — | throw `pending_reaction` |
| Waiting | `ResolveReaction` | pending present | FinishAttack; `StepAiUntilPlayer` |
| Waiting | `StepAi` / `StepAiUntilPlayer` | pending present | return true without running AI |

Opportunity attacks do not pause (`ShouldPausePlayerReaction` is skipped when `opportunity` is true — Rules attack path). AI auto-react still applies when interactive pause does not.

### 3.4 Battle session

```mermaid
stateDiagram-v2
    [*] --> NoEncounter
    NoEncounter --> Active: StartBattle standing roster nonempty
    NoEncounter --> NoEncounter: StartBattle empty roster Fail B17
    Active --> Active: player action / AI / reaction
    Active --> Over: status victory defeat retreated
    Over --> NoEncounter: LeaveBattle clears encounter
    Active --> NoEncounter: LeaveBattle
```

| State | Event | Guard | Next |
|---|---|---|---|
| NoEncounter | `StartBattle` | at least one active member with `Wounds > 0` and not incapacitated | Active; `InteractivePlayerReactions = true`; `StepAiUntilPlayer`; default target nearest foe |
| NoEncounter | `StartBattle` | empty standing roster | Fail B17 strings; stay |
| Active | `ExecuteBattle` | `StepAiUntilPlayer` first; pending reaction blocks (B20) | Active or Over |
| Over | `FinishBattleIfOver` | status terminal | `WriteBattleWounds`; set victory/defeat message |
| any with encounter | `LeaveBattle` | — | write wounds, record wipe, Session changes screen, clear encounter |

`retryPending` increments `BattleSerial` **before** seed mix (`BattleController.cs:1147-1148`).

---

## 4. Invariants

Tests may cite these ids.

**Combat-INV-01.** `TacticalEncounterState.Status` is one of `active`, `victory`, `defeat`, `retreated`.

**Combat-INV-02.** Every `InitiativeOrder` id exists in `Combatants`, and every combatant id exists on `Board.Units`.

**Combat-INV-03.** Combatant ids in one encounter are unique (`duplicate_id`).

**Combat-INV-04.** `StartTacticalEncounter` rejects an empty roster (`invalid_roster`).

**Combat-INV-05.** Encounter RNG seed is `((uint)seed & mask) XOR Fnv1a32(mapId)` (`TacticalLoop.cs:337-340`). Stored `Seed` is the unmixed argument.

**Combat-INV-06.** Initiative rolls walk combatants in ordinal unit-id order. Each combatant draws one `Die(10)` from the Encounter RNG. Optional `reroll_initiative` uses a **side** `TurnOrderRng` seeded with `mapId:id:read_the_room`, draws **three** dice, keeps the third, and replaces the roll only when the third is strictly greater (`TacticalLoop.cs:462-474`). Side draws do not change Encounter `RngState` except through the first die already taken.

**Combat-INV-07.** Initiative sort is initiative desc, agility desc, player faction first, unit id ordinal (`TacticalLoop.cs:403-411`). Tie-break list in catalog validation stays locked (`:256-258`).

**Combat-INV-08.** `ExecuteAction` builds `TurnOrderRng(state.RngState)` at `TacticalLoopActions.cs:202` and writes `rng.State` back at `:312` (or `:296` / `:303` for delay/end). Then `SyncPositions`.

**Combat-INV-09.** `ResolveAttack` does not write `state.RngState` (B10). Callers that pass a live action RNG must write back; `ExecuteAction` does.

**Combat-INV-10.** `ApplyWounds` `critical_survive` constructs a **new** `TurnOrderRng(state.RngState)` and writes that survive state onto `state.RngState` (`TacticalLoopCombat.cs:225-227`). A later `ExecuteAction` / `BeginTurn` write-back **overwrites** that survive advance (B09). Combat must not “fix” this.

**Combat-INV-11.** `BeginTurn` writes `state.RngState` only after hazard and condition ticks (`TacticalLoopTurns.cs:113-121`).

**Combat-INV-12.** `SyncPositions` copies board x/y/facing, then `Dead |= CriticalDamage >= MaxCriticalDamage`, then `Alive = Alive && !Dead && Wounds > 0` (`TacticalLoop.cs:361-373`). Last Wick `Alive` set by `RefreshLife` is undone here (B11). `unit.Alive = !Dead`; `unit.Fighting = Alive`.

**Combat-INV-13.** `AdvanceIfCurrentDown` returns null when status is not active **or** a reaction is pending. It advances when current is missing or `!(Alive && Wounds > 0)`.

**Combat-INV-14.** `NextLivingIndex` skips units that fail `Alive && Wounds > 0`.

**Combat-INV-15.** Half-actions per turn = 2. Full action cost = 2. Reactions per round = 1. Reload cost is 1 if `ReloadActions <= 1`, else 2 (`TacticalLoopTurns.cs:164`).

**Combat-INV-16.** `SpendActions` runs **before** the action body and **before** the action RNG is built (`TacticalLoopActions.cs:199-202`). A later throw still spent the actions only if the throw happens after spend; precondition failures happen before spend.

**Combat-INV-17.** Delay and end_turn do not append an `action` log line (`TacticalLoopActions.cs:200-201`). Other successful pre-body actions do, with `ok: true`, even if the body later fails (for example opportunity down).

**Combat-INV-18.** Move / disengage / charge opportunity: if the mover is not `Alive` after opportunity attacks, the result is `Ok = false`, `Reason = downed_by_opportunity`, `Moved = false`, and the unit does not move (`TacticalLoopActions.cs:150-160`).

**Combat-INV-19.** `use_power` tests WP with Encounter `D100`, on success rolls `Die(DamageSides ?? 10) + DamageBonus`, applies unsunk `ApplyWounds` to body, damage type `"energy"` (`TacticalLoopActions.cs:270-289`). No Focus, Ripples, Backlash, or soak (B06).

**Combat-INV-20.** Reaction d100 uses the RNG passed into the attack. Failed dodge with unused extra-dodge talent draws a second d100 and sets `ExtraDodgeUsed` (`TacticalLoopReactions.cs:30-37`). Reaction availability is consumed even on failure (`:39`).

**Combat-INV-21.** `ResolvePendingReaction` accepts only `dodge`, `parry`, `take_hit`. Parry requires pending `Kind == "melee"`. Writes `RngState` after `FinishAttack`.

**Combat-INV-22.** Opportunity attackers spend `ReactionAvailable` **before** `ResolveAttack` (`TacticalLoopReactions.cs:123-124`). Loop stops when the mover is not `Alive`.

**Combat-INV-23.** Shell `StartBattle` sets `Encounter.InteractivePlayerReactions = true` (`BattleController.cs:1149`).

**Combat-INV-24.** Battle start seed is `Seed + ChapterIndex + BattleSerial` (`BattleController.cs:1148`).

**Combat-INV-25.** Pending reaction blocks `ExecuteBattle`, `UsePower`, and `TryMoveTo` with `"resolve the waiting reaction first"` (B20).

**Combat-INV-26.** `ExecuteBattle` maps UI `"attack"` to loop `"standard_attack"`; `"aim"` maps to `"aim_half"` (`BattleController.cs:364`, `:401`).

**Combat-INV-27.** After `end_turn`, `ExecuteBattle` calls `StepAiUntilPlayer` (`BattleController.cs:1095`).

**Combat-INV-28.** `StepAiUntilPlayer` guard is 32 iterations (`BattleController.cs:935`).

**Combat-INV-29.** `AutoFight` default `maxTurns` is 80. Auto reaction is parry if pending kind is melee, else dodge (`:1693-1694`).

**Combat-INV-30.** Empty standing roster refuses start with the two B17 strings (`BattleController.cs:1112-1118`). Dead vs downed wording stays distinct.

**Combat-INV-31.** Player combatants use faction `"lanternate"`. Foes use `"opposition"`. Foe ranged clip/ammo is 8. Empty adversary list becomes `["gutter_knife_pack"]`.

**Combat-INV-32.** `WriteBattleWounds` copies wounds, crit, fatigue, conditions except `"downed"`, and stores clip ammo under **member** id (B47, B48).

**Combat-INV-33.** `RecordWipeIfNeeded` runs only for status `defeat` or `retreated`, and only when every mapped fighter has `Wounds <= 0` or `Dead`.

**Combat-INV-34.** Battle Focus Power uses Shell RNG, mode `"unrestrained"`, subtracts `result.Damage` from foe wounds with no soak/location/crit (B05). Failed `FocusPower` does not spend half-actions.

**Combat-INV-35.** `BattleTargetClick.ShouldAttack` is true only when `PlayerTurn && !PendingReaction && Status == "active"` and the unit is attackable and the `"attack"` action is enabled (`BattleTargetClick.cs:10-13`).

**Combat-INV-36.** `ClickTile` always records selected x/y; occupant sets selected target; pending move executes; pending `use_power:` uses occupant; pending attack/burst requires living foe (`BattleController.cs:345-368`). Shell sends every tile here (blueprint §2.6).

**Combat-INV-37.** Characteristic bonus duplicate: `TacticalLoop.CharacteristicBonus` requires `value >= 1` and returns `(value - 1) / 10` (B38). `BattleController.MoveBudget` uses `Dice.CharacteristicBonus` with `Math.Max(1, bonus)` (`:1593-1595`). Loop `HalfMovePoints` uses `TacticalLoop.CharacteristicBonus` and `max(minimum_points, bonus)`.

**Combat-INV-38.** Process-wide caches `_cached`, `_combatCatalog`, `_boundDataDir` keep current bind/load behaviour (B33).

**Combat-INV-39.** `SerializeEncounter` is `JsonSerializer.Serialize(state.ToDictionary())`. Combatant list is ordinal id order. Log dictionaries are shallow-copied.

**Combat-INV-40.** Deserialize accepts missing `map_id` (falls back to board) and missing `seed` (0). `turn_begun` uses `GetBoolean()` when present.

**Combat-INV-41.** Callsigns: lead player is `YOU`; later allies `A2`, `A3`, …; foes `E1`, `E2`, … in initiative-then-remaining-id order (`BattleController.cs:1333-1365`). Ally index starts at 1 and increments **before** labelling a non-lead ally, so the first non-lead ally is `A2`.

**Combat-INV-42.** Cover labels: high 4 AP, low 2 AP, wall/difficult/hazard/open 0 (`:1377-1384`).

**Combat-INV-43.** `HasAttackableTarget` for burst skips distance `<= MeleeRange`. LoS is required only when `dist > 1`. Range test is `dist <= max(1, WeaponRange)`.

**Combat-INV-44.** `Attack` with no target picks selected or nearest; if still empty or no attackable ids, Fail `"No hostile is in range."`

**Combat-INV-45.** AI `RunAiTurn` refuses a player-faction current unit (`not_ai`). Failed actions are recorded with `Ok = false` and `Reason = ex.Code`; the turn continues. If a reaction becomes pending, AI returns without `end_turn`. Otherwise if the same unit still acts, AI ends the turn.

**Combat-INV-46.** Condition ticks on the opening carried-damage skip: if `CarriedDamageConditions.Count > 0`, damage / damage_die ticks whose id is in that list are skipped once, then the list is cleared (`TacticalLoopTurns.cs:51-54`, `:117-119`).

**Combat-INV-47.** Hazard tick runs only when `ApplyOnTurnStart` and the tile terrain `hazard` is true. Damage expression uses Encounter RNG; toughness soak uses `CharacteristicBonus(Tgh)` when flagged. Crit location is body.

**Combat-INV-48.** `RetreatEncounter` does not call `RefreshStatus`. Status stays `retreated`.

**Combat-INV-49.** `LookupCriticalInjury` returns null on `IOException` from catalog load. `MaxCriticalDamage` falls back to 10 on `IOException`.

**Combat-INV-50.** `ValidateInt32Tree` rejects `long` outside int32 and `uint > int.MaxValue` with `invalid_state`.

**Combat-INV-51.** Game2D vs Shell action-list differences are **not** Combat: Combat `BattleActions` includes Focus Power and Drop sustain. Text-shell omission is Renderer (B29).

**Combat-INV-52.** `TacticalLoop.RequiredActions` stays the 15 ids in `TacticalLoop.cs:11-15`. `combat.tactical_actions` stays unread (B02). Lantern's Wrath stays unimplemented (B01) — damage explosion is Rules, Combat must not add it.

---

## 5. Public API header

Facades keep these signatures in `VesperInquest.Core`. New Combat types may live in `VesperInquest.Core.Combat` and be forwarded.

Errors: `TacticalLoopException` unless noted. Grid failures wrap as `TacticalLoopException` with the grid code (`TacticalLoopActions.cs:17`, `:164`).

### 5.1 `TacticalLoop` constants and catalog

```csharp
public static readonly string[] RequiredActions;      // 15 ids
public static readonly string[] RequiredReactions;    // dodge, parry, opportunity_attack
public static readonly string[] RequiredAiRoles;      // skirmisher, bruiser, marksman, acolyte_caster
public static readonly string[] Statuses;             // active, victory, defeat, retreated
public static readonly string[] RequiredConditions;   // burning, bleeding, stunned, pinned
public static readonly string[] HitLocations;         // head, right_arm, left_arm, body, right_leg, left_leg
public static readonly string[] DamageTypes;          // impact, rending, energy, explosive
public const string DefaultDamageType;                // impact

public static void Require(bool condition, string code, string message);
// Post: throws TacticalLoopException(code, message) when condition is false.

internal static void ValidateInt32Tree(object? value, string path);

public static int AsInt(JsonElement obj, string name, string code, string message);
public static int AsIntOr(JsonElement obj, string name, int fallback);
public static int AsIntLegacy(JsonElement obj, string current, string legacy, string code, string message);
public static bool AsBoolOr(JsonElement obj, string name, bool fallback);

public static int CharacteristicBonus(int value);
// Pre: value >= 1 else invalid_characteristic.

public static string DefaultDataDir();
// Post: directory containing data/turn_order.json walking up from BaseDirectory.
// Error: FileNotFoundException.

public static TurnOrderCatalog LoadTurnOrder(string? path = null);
// Post: path is null caches _cached.

public static TurnOrderCatalog Catalog(TurnOrderCatalog? catalog);
public static void BindDataDirectory(string? dataDir);
// Post: clears combat catalog cache.

public static JsonElement BoundMaps();
public static TacticalCombatCatalog CombatCatalog(string? dataDir = null);

public static string NormalizeDamageType(string? damageType);
public static int MaxCriticalDamage();
public static int ClampCriticalSeverity(int severity);
public static CriticalInjuryResult? LookupCriticalInjury(string damageType, string location, int severity);

public static uint LcgMask(TurnOrderCatalog catalog);
public static uint LcgNext(uint state, TurnOrderCatalog? catalog = null);
public static uint LcgNext(long state, TurnOrderCatalog? catalog = null);
public static uint Fnv1a32(string text, TurnOrderCatalog? catalog = null);

public static TurnOrderCatalog ValidateTurnOrder(JsonElement payload);
// Errors: invalid_payload, invalid_schema, invalid_lcg, invalid_factions, invalid_statuses,
// invalid_initiative, invalid_economy, invalid_movement, invalid_actions, invalid_reactions,
// invalid_combat, invalid_conditions, invalid_hazards, invalid_ai.

public static bool IsPlayerFaction(string faction, TurnOrderCatalog? catalog = null);
```

Rules-owned methods that remain on the `TacticalLoop` facade (Combat does not reimplement):  
`HitLocation`, `ShiftHitLocation`, `UniformLocationArmour`, `FiringModeConfig`, `BurstHitLocations`, `JamThresholdFor`, `WeaponRof`, `ArmourFor`, `ResolveAttack`, `CurrentCombatant`, `RefreshStatus`, `CanMove`, `RefreshLife`.

### 5.2 Encounter lifetime

```csharp
public static TacticalEncounterState StartTacticalEncounter(
    string mapId, IEnumerable<JsonElement> combatants, int seed,
    TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null);

public static TacticalEncounterState StartTacticalEncounter(
    string mapId, IReadOnlyList<LoopCombatant> combatants, int seed,
    TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null);
// Pre: combatants.Count > 0; unique ids; map exists.
// Post: Round 1, TurnIndex 0, Status refreshed, BeginTurn if still active.
// Errors: invalid_roster, duplicate_id, plus Grid placement errors wrapped or thrown as Grid throws today.

public static string SerializeEncounter(TacticalEncounterState state);

public static TacticalEncounterState DeserializeEncounter(
    string blob, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null, string? dataDir = null);
// Errors: invalid_state, duplicate_id, unknown_unit, invalid_status, invalid_combatant.

public static RetreatResult RetreatEncounter(TacticalEncounterState state);
```

### 5.3 Turns, actions, reactions, AI

```csharp
public static BeginTurnOutcome BeginTurn(
    TacticalEncounterState state, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null);
// Pre: Status == active; current combatant exists.
// Errors: encounter_over, no_actor.

public static int ReloadCost(LoopCombatant combatant);

public static AdvanceTurnResult? AdvanceIfCurrentDown(
    TacticalEncounterState state, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null);

public static AdvanceTurnResult AdvanceTurn(
    TacticalEncounterState state, TurnOrderCatalog? catalog = null, JsonElement? gridCatalog = null,
    string? skippedFrom = null);

public static ActionResult ExecuteAction(
    TacticalEncounterState state, string actionId, TurnOrderCatalog? catalog = null,
    JsonElement? gridCatalog = null, int? destX = null, int? destY = null,
    string? targetId = null, string? reaction = null);
// Pre: Status active; no pending reaction; actor CanAct; action known; preconditions.
// Post: RNG written back except EncounterStopped early return after BeginTurn ends the fight
//       (that path returns before building the action RNG).
// Errors: encounter_over, pending_reaction, no_actor, cannot_act, unknown_action,
//         insufficient_actions, missing_destination, missing_target, unknown_unit,
//         friendly_fire, cannot_move, same_tile, no_path / grid reasons, insufficient_mp,
//         not_engaged, out_of_range, weapon_jammed, weapon_spent, burst_requires_ranged,
//         fire_mode_unavailable, invalid_charge, cannot_reload, cannot_clear_jam, not_jammed.

public static AttackResult ResolvePendingReaction(
    TacticalEncounterState state, string choice, TurnOrderCatalog? catalog = null);
// Errors: no_pending_reaction, invalid_reaction.

public static AiTurnResult RunAiTurn(
    TacticalEncounterState state, TurnOrderCatalog? catalog = null,
    JsonElement? gridCatalog = null, BestiaryCatalog? bestiary = null);
// Errors: encounter_over, no_actor, not_ai.
```

`ResolveAttack` signature stays:

```csharp
public static AttackResult ResolveAttack(
    TacticalEncounterState state, string attackerId, string defenderId, TurnOrderRng rng,
    TurnOrderCatalog catalog, JsonElement grid, bool? melee = null, int meleeBonus = 0,
    string? reaction = null, bool opportunity = false, string fireMode = "single",
    string? aimedLocation = null);
```

### 5.4 `BattleTargetClick`

```csharp
public static bool ShouldAttack(BattleView battle, IReadOnlyCollection<string> attackableIds, string unitId);
```

No throws. Pure.

### 5.5 `BattleSession`

Constructor: `BattleSession(BattleSessionPorts ports)`.

```csharp
public TacticalEncounterState? Encounter { get; set; }
public bool PendingWipeRecovery { get; set; }
public IReadOnlyList<string> WipeFighterIds { get; }  // live list also writable internally
public string LastError { get; }
public string LastMessage { get; set; }
public string? SelectedTargetId { get; }

public void ResetForNewCampaign();
public void ClearEncounter();

public BattleView BuildView(); // today Battle()
// Pre: Encounter != null else Session maps no_encounter. Combat may throw InvalidOperation
//      or return via Session; current code throws ShellRuleException("no_encounter", "no active encounter").
// Assumption Q5: Session facade throws/fails with that message if Encounter is null.
// Post: AdvanceIfCurrentDown first; current treated missing if !Alive || Wounds <= 0.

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
public bool ResolveReaction(string choice);

public List<(int X, int Y)> ReachableMoveTiles();
public List<string> AttackableEnemyIds();
public Dictionary<string, (int Ammo, int Clip, bool Melee)> UnitAmmo();
public bool TryMoveTo(int x, int y);

public bool StepAi();
public bool StepAiUntilPlayer();
public bool AutoFight(int maxTurns = 80);

public void StartBattle(string mapId, IReadOnlyList<string> adversaryIds, string returnTo,
    string intro = "", bool retryPending = false);
// Fail strings: B17. Does not set Screen (Session does).

public BattleLeaveResult LeaveBattle();
// Post: FinishBattleIfOver, WriteBattleWounds, RecordWipeIfNeeded, clear encounter and member ids.
// Session then sets Screen, resolves pending encounter on case victory, Hub wipe, sparks offer.

public void RecordWipeIfNeeded(RetinueParty party); // party argument matches blueprint; today uses host party
public void WriteBattleWounds();
public void SyncMemberWoundsFromBattle(string memberId);
public void ApplyConsumableWounds(string memberId, int wounds);
public void RestoreBurnedMember(string memberId);
public void SyncCombatantGearFromParty();
public void RefreshSustainedEffects();
public void RemapBattleMembers(Dictionary<string, object?>? shellBlob = null);
public void RestoreClipAmmo(Dictionary<string, object?>? shellBlob);

internal LoopCombatant PlayerCombatant(JsonElement spawn, PartyMember? member, int index);
internal LoopCombatant FoeCombatant(JsonElement spawn, string templateId, int index);
```

Bool methods: `true` means the shell continues; `false` means `LastError` is set (or battle finished via `FinishBattleIfOver` returning true — current `FinishBattleIfOver() || true` means a finished battle still returns true from `ExecuteBattle`). Preserve that: `ExecuteBattle` returns true even when the fight ends (`BattleController.cs:1096`).

`StartBattle` is void; failure is `LastError` and `Encounter` left unset.

Persistence still needs writable `BattleSerial`, `SkirmishOnly`, `BattleReturn`, `ClipAmmo`, `BattleMemberIds`. Expose the same internal/public shape Session uses today so Persistence extraction can keep compiling. Prefer:

```csharp
public int BattleSerial { get; set; }
public bool SkirmishOnly { get; set; }
public string BattleReturn { get; set; }
public Dictionary<string, int> ClipAmmo { get; }
public Dictionary<string, string> BattleMemberIds { get; }
public List<string> WipeFighterIdsMutable { get; } // same list Session/Persistence mutate today
```

---

## 6. File plan

Hard ceiling **400 physical lines**. Estimates are targets; split further if a file would exceed 400. Facades at old paths may remain until Session/Harness stop referencing them; facade files also stay ≤ 400.

Namespace for new files: `VesperInquest.Core.Combat`, with type-forwarding facades in `VesperInquest.Core` as needed.

| New / kept path | Responsibility | Est. lines | Maps from |
|---|---|---:|---|
| `src/VesperInquest.Core/TacticalLoop.cs` | Public facade forwarding to Combat/Rules/Catalog/Rng | 80 | `TacticalLoop.cs` |
| `src/VesperInquest.Core/Combat/TacticalLoopCatalogCache.cs` | Combat facades for Bind, DefaultDataDir, BoundMaps, CombatCatalog, LoadTurnOrder; Catalog owns the cache wrap | 80 | `TacticalLoop.cs:44-163` |
| `src/VesperInquest.Core/Combat/TacticalLoopValidate.cs` | `ValidateTurnOrder` until Catalog owns the body; then thin facade | 120 | `TacticalLoop.cs:235-332` |
| `src/VesperInquest.Core/Combat/TacticalLoopParse.cs` | Require, AsInt*, CharacteristicBonus, damage parse, LCG wrappers, NormalizeDamageType, LookupCriticalInjury facades | 180 | `TacticalLoop.cs:49-233` |
| `src/VesperInquest.Core/Combat/TacticalLoopStart.cs` | MixSeed, initiative, StartTacticalEncounter, SyncPositions, Retreat | 220 | `TacticalLoop.cs:337-516` |
| `src/VesperInquest.Core/Combat/TacticalLoopSerialize.cs` | SerializeEncounter, DeserializeEncounter, encounter FromJson | 160 | `TacticalLoop.cs:501-508`, `TacticalLoopTypes.cs:295-388` |
| `src/VesperInquest.Core/Combat/LoopCombatantSerialize.cs` | LoopCombatant ToDictionary/FromJson | 220 | `TacticalLoopTypes.cs:111-292` |
| `src/VesperInquest.Core/Combat/TacticalLoopActions.cs` | ExecuteAction, move, preconditions | 330 | `TacticalLoopActions.cs` |
| `src/VesperInquest.Core/Combat/TacticalLoopTurns.cs` | BeginTurn, ticks, AdvanceTurn, ReadyWeapon, SpendAmmo | 330 | `TacticalLoopTurns.cs` |
| `src/VesperInquest.Core/Combat/TacticalLoopReactions.cs` | MaybeReact, pending, opportunity | 140 | `TacticalLoopReactions.cs` |
| `src/VesperInquest.Core/Combat/TacticalLoopAi.cs` | RunAiTurn and targeting helpers | 390 | `TacticalLoopAi.cs` |
| `src/VesperInquest.Core/Combat/EncounterResults.cs` | Combat serialize helpers for encounter DTOs; type declarations live in Catalog contracts | 80 | `TacticalLoopResults.cs` |
| `src/VesperInquest.Core/Combat/AttackResults.cs` | Combat helpers around attack DTOs; type declarations live in Catalog contracts | 80 | `TacticalLoopResults.cs` |
| `src/VesperInquest.Core/Combat/ActionResults.cs` | `LoopResultConvert` and action serialize helpers | 120 | `TacticalLoopResults.cs` |
| `src/VesperInquest.Core/Combat/TacticalLoopException.cs` | Exception type | 20 | `TacticalLoopTypes.cs:6-10` |
| `src/VesperInquest.Core/BattleTargetClick.cs` | Facade or stay | 14 | same |
| `src/VesperInquest.Core/Combat/BattleTargetClick.cs` | ShouldAttack | 20 | `BattleTargetClick.cs` |
| `src/VesperInquest.Core/Combat/BattleSession.cs` | Ports, fields, reset, error/message | 180 | `BattleController.cs:1-104` |
| `src/VesperInquest.Core/Combat/BattleViewBuild.cs` | BuildView / Battle() | 280 | `BattleController.cs:156-337` |
| `src/VesperInquest.Core/Combat/BattleActions.cs` | Clicks, attacks, ExecuteBattle, reactions, TryMoveTo | 320 | `BattleController.cs:339-471`, `:870-903`, `:1082-1102`, `:1670-1695` |
| `src/VesperInquest.Core/Combat/BattlePower.cs` | UsePower, sustained effects, EndSustainedPower | 320 | `BattleController.cs:473-736` |
| `src/VesperInquest.Core/Combat/BattleStart.cs` | StartBattle, PlayerCombatant, FoeCombatant, weapon parsers | 340 | `BattleController.cs:1104-1265`, `:1579-1590`, `:1658-1668`, `:1876-1898`, `:1954-1978` |
| `src/VesperInquest.Core/Combat/BattleAi.cs` | StepAi, StepAiUntilPlayer, AutoFight, BestStepToward | 280 | `BattleController.cs:905-1012`, `:1304-1331` |
| `src/VesperInquest.Core/Combat/BattleLog.cs` | Callsigns, FormatLog, turn log order | 360 | `BattleController.cs:1333-1577`, `:1859-1874`, `:1900-1969` |
| `src/VesperInquest.Core/Combat/BattleHudText.cs` | BattleActions list, prompts, loadout summary, tooltips, cover | 280 | `BattleController.cs:1377-1403`, `:1697-1857` |
| `src/VesperInquest.Core/Combat/BattleQuery.cs` | Reachable, attackable, ammo, nearest, TargetIsLivingFoe | 160 | `BattleController.cs:796-868`, `:1280-1302` |
| `src/VesperInquest.Core/Combat/BattleSync.cs` | Wound/gear/condition/clip/remap/restore burned | 280 | `BattleController.cs:106-154`, `:738-793`, `:1598-1656`, `:1980-1988` |
| `src/VesperInquest.Core/Combat/BattleWipeFlags.cs` | RecordWipeIfNeeded, LeaveBattle combat half, FinishBattleIfOver | 80 | `BattleController.cs:1022-1061`, `:1267-1278` |
| `src/VesperInquest.Core/Shell/BattleController.cs` | Temporary nested facade forwarding to BattleSession until Session step 9 deletes the nest | 200 | `BattleController.cs` |

`TacticalLoopTypes.cs` `TurnOrderRng` moves to Rng. `TurnOrderCatalog` moves to Catalog. Remaining type shells may sit in Catalog contracts.

Largest planned file: `TacticalLoopAi.cs` at **390** estimated lines.

Blueprint §11.7 names are included (`TacticalLoopStart`, `TacticalLoopCatalogCache`, `TacticalLoopSerialize`, `EncounterResults`, `AttackResults`, `ActionResults`, `BattleSession`, `BattleStart`, `BattleActions`, `BattleAi`, `BattlePower`, `BattleLog`, `BattleWipeFlags`, `BattleSync`). Extra files exist only to keep the 400-line ceiling.

---

## 7. Determinism

### 7.1 Streams Combat touches

| Stream | How Combat uses it |
|---|---|
| **Encounter** (`TurnOrderRng` / `state.RngState`) | Initiative, attacks, reactions, opportunity, hazards, condition dice, AI actions, tactical `use_power`, pending reaction finish |
| **InitiativeSide** | `reroll_initiative` only; three `Die` calls; does not advance Encounter |
| **Shell** | Battle `UsePower` → `Powers.FocusPower(MakeShellRng(), …)` |

Combat does **not** draw Chargen, Downtime, BestiaryBudget, LegacyShellRandom, or InjectedRandom, except insofar as injected Shell RNG is the shell LCG.

### 7.2 Draw order to preserve

1. Start: mix seed; for each combatant in ordinal id order, Encounter `Die(10)`; optional side stream three dice.
2. `BeginTurn`: one Encounter RNG from `state.RngState`; hazard `RollExpression` dice in expression order; condition `damage_die` one `Die(sides)` per such condition in current `Conditions` list order; write state.
3. `ExecuteAction`: spend actions; log; new RNG from `state.RngState`; body draws; write `rng.State`; `SyncPositions`.
4. Attack (Rules, Combat must pass the action RNG): jam uses natural d100 **before** hit/miss; after a non-evaded hit, separate d10 location, then damage dice. Volley/Sweep extra hits use raw margin, not DoS. Burst extra location dice follow Rules `ResolveAttack` order. Combat must not reorder those calls.
5. Reaction d100 on the same attack RNG; extra dodge may draw a second d100.
6. Opportunity attacks use the same move-action RNG, threatening ids in Grid order.
7. `use_power`: `D100` then, on success, `Die(sides)`.
8. `ResolvePendingReaction`: new RNG from current `state.RngState` (the attack already wrote back via `ExecuteAction` **before** the player chooses — preserve that: pause happens inside `ResolveAttack` after the attack roll, and `ExecuteAction` still writes the action RNG at `:312` even when the shot is pending). Implementers must keep that write-back so the pending finish continues from the post-roll state, not the pre-action state.
9. `critical_survive` fork (B09): survive roll uses **pre-write-back** `state.RngState`; then action/begin write-back discards the survive advance.
10. Battle Focus Power: Shell stream only.
11. `ResolveAttack` never writes `state.RngState`.

Do not merge streams. Do not unify d100 mappings. Do not route Focus Power onto Encounter.

---

## 8. Behaviour preservation (port, zero change)

Keep every current player-visible string, exception code, log dictionary, and RNG draw. Known bugs in Combat-owned evidence:

| Id | Preserve | Evidence |
|---|---|---|
| B04 | Three power paths stay distinct. Combat owns battle `UsePower` and tactical `use_power`. | `BattleController.cs:508-526`; `TacticalLoopActions.cs:270-281` |
| B05 | Battle Focus Power subtracts wounds, no soak/location/crit pool. | `BattleController.cs:519-526` |
| B06 | Tactical `use_power`: WP d100, `1d10` body, no soak/Focus/Ripples/Backlash. | `TacticalLoopActions.cs:270-281` |
| B08 | TurnOrder d100 is two draws. | `TacticalLoopTypes.cs:41` (moves with Rng; Combat still calls `D100`) |
| B09 | Survive fork then write-back discard. Combat write-back sites stay. | `TacticalLoopActions.cs:202`, `:312`; `TacticalLoopTurns.cs:113-121` |
| B10 | `ResolveAttack` does not write `RngState`. Combat callers keep today’s write-back pattern. | blueprint §6.4 item 4 |
| B11 | `SyncPositions` clears Last Wick Alive; advance requires `Wounds > 0`. | `TacticalLoop.cs:370`; `TacticalLoopTurns.cs:212`, `:225` |
| B14 | Leave-battle Hub gate: Combat records flags; Session recovers only on Hub. Case return leaves `PendingWipeRecovery`. | `BattleController.cs:1041-1042` |
| B17 | Empty standing roster refuse strings. | `BattleController.cs:1112-1118` |
| B20 | Pending reaction blocks other actions. | `BattleController.cs:1089` |
| B33 | Static catalogs. | `TacticalLoop.cs:44-47` |
| B38 | Duplicate characteristic bonus. | `TacticalLoop.cs:107-110` |
| B40 | Hardcoded hit-location / firing-mode / burst fallbacks on `IOException` in Combat-owned `TacticalLoop.cs`. | `TacticalLoop.cs:23-42` |
| B47 | Clip ammo persisted separately from encounter combatant; Combat owns the dictionary. | `BattleController.cs:26`, `:1621`; save key written by Persistence |
| B48 | Duplicated wounds/crit/conditions copies between combatant and snapshot. | `BattleController.cs:106-119` |

Also preserve, even when the evidence line sits in a Rules file Combat calls:

- B01 Lantern's Wrath unread; Combat must not add explode-on-damage.
- B02 / B03 unread `combat.tactical_actions`; aim bonuses stay on `turn_order` actions.
- B12 / B46 tests that miss the write-back stay Harness; Combat behaviour stays.

### 8.1 Other current behaviours that must stay byte-identical

- Required action / reaction / AI / status / condition lists and catalog validation locks (`TacticalLoop.cs:11-19`, `:235-332`).
- `FromJson` alive rule `alive && wounds > 0` (`TacticalLoopTypes.cs:215`); later `Dead` from crit (`:244-246`).
- Start: `MaxCriticalDamage <= 0` filled from catalog; damage type normalized; `Wounds <= 0` adds `downed`; carried damage conditions collected; `ReadyWeapon`; board `Alive = !Dead`, `Fighting = Alive` (`TacticalLoop.cs:438-460`).
- Encounter start log `{type, map_id, seed, order}` (`:494`).
- Charge: move then melee attack with `meleeBonus` if mover alive and target not dead (`TacticalLoopActions.cs:240-246`).
- Reload fills ammo to clip when clip > 0 (`:253-261`).
- Aim sets `AimBonus` from action rules (`:227-230`).
- Defensive stance sets flag (`:248-251`).
- Clear jam logs `clear_jam` (`:263-268`).
- Move budget for shell UI uses `Dice.CharacteristicBonus` min 1 (`BattleController.cs:1593-1595`); loop uses catalog minimum points.
- `TryMoveTo`: occupied tile fails `"that tile is occupied"`; prefers half move if reachable and half-actions ≥ 1, else full move; else `"that tile is out of reach"` (`:882-896`).
- `SelectTarget` requires `Alive && Wounds > 0`; message `Target selected: {callsign} ({name}).`
- Hostile power targeting and self-only rules (`:496-505`).
- Power fail messages listed in `UsePower`.
- Landed power copies snapshot wounds/fatigue/conditions onto caster (`:512-516`).
- Healing copies ally snapshot wounds (`:530-538`).
- Sustained armour/veil marks `sustained_armour_` / `sustained_veil_`; strip restores armour (`:670-722`).
- Downed or dead casters clear `SustainedPowers` (`:644-646`, `:673-676`).
- `RestoreBurnedMember` sets wounds `max(1, snapshot)`, clears dead/downed (`:738-751`).
- `ApplyConsumableWounds` writes combatant wounds, drops required conditions the snapshot no longer has, `RefreshLife`, `RefreshStatus` (`:134-153`).
- Gear sync rebuilds weapon/armour from party, clamps ammo, reapplies sustain (`:754-792`).
- `FinishBattleIfOver` messages: victory `VICTORY — All hostiles neutralized!`; otherwise `DEFEAT — Fall back to the Safe House` (also used for retreated).
- Leave labels: case / Safe House / Title (`:188`).
- Status banners and objectives (`:201-211`).
- Turn order strip uses `down` when `!Alive \|\| Wounds <= 0` (`:217`).
- Combat help string (`:237`).
- Legend strings (`:190-192`).
- Log format strings in `FormatLog` (`:1453-1576`), including jam, miss, soak sentence, Volley/Sweep labels, incoming_attack prompt.
- Newest action blocks first; `takes a turn` header pinned (`:1417-1424`).
- Intro shell log prepended only when the scan start is 0 (`:1417-1418`).
- `ParseDamage` loose regex; failure leaves `1d10+0` (`:1579-1590`).
- Range bands: melee 1; `normal` aliases `standard`; fallbacks short 6, long 24, else 12 (`:1658-1667`).
- Foe default weapon `1d10`; player unarmed `1d5`.
- `swift_chamber` reload override (`:1201-1202`).
- Auto-fight: jam then reload then attack twice if half-actions remain; else half-move toward enemy (`:979-1006`).
- AI intents and tile tie-breaks: Y then X; nearest foe ordinal id (`TacticalLoopAi.cs`).
- `channel_unlight` may `use_power` twice.
- `PrepareAiShot` clears jam then reloads.
- Reaction prompt `{atk} hits {def}. Choose a Reaction.`
- Action labels: Attack / Volley / Sweep / Clear Jam / Aim / Half Move / Full Move / Reload / Stance / Disengage / End Turn; Focus `{name}`; Drop `{name}`.
- Reload cost label Half vs Full from `ReloadCost`.
- `Battle()` LoS from current unit to every other occupied tile (`:293-294`).
- Deserialize fighting flag ignores Last Wick (`TacticalLoopTypes.cs:350`).

Golden transcript, tactical loop parity fixtures, wipe tests, and GameShell battle strings are the byte-identity gate.

---

## 9. Test hooks

Headless. No Godot.

### 9.1 Seams

- Construct `TacticalEncounterState` via `StartTacticalEncounter` with explicit catalog, maps, seed, and combatant list.
- Inject `TurnOrderCatalog` and `JsonElement` maps; do not require process cwd if catalogs are passed.
- `BattleSession` constructed with `BattleSessionPorts` and a fake `IRng` for Shell Focus Power; Encounter RNG stays the LCG.
- `BattleTargetClick.ShouldAttack` is pure.
- Result `ToDictionary` methods are pure snapshots for golden-like asserts.
- `SerializeEncounter` / `DeserializeEncounter` round-trip.
- `Forced` shell rolls are Session; Combat tests drive loop APIs directly.
- Fake ports: in-memory `RetinueParty`, stub `FindWeapon` / `LocationArmourOf`.

### 9.2 QA lock-down list

1. Seed mix and initiative order for a fixed map and roster.
2. `reroll_initiative` side stream does not change the next Encounter draw vs a roster without the talent, except the kept roll.
3. `ExecuteAction` RNG write-back; `ResolveAttack` alone leaves `RngState` unchanged.
4. `critical_survive` through `ExecuteAction` shows discarded survive advance (B09); through bare `ResolveAttack` shows the fork write (B46 stays a Harness fact).
5. Last Wick: `Alive` true after Rules apply, false after `ExecuteAction` `SyncPositions` (B11).
6. Pending reaction pause, illegal parry vs ranged, take_hit, and B20 block strings.
7. Volley/Sweep jam, ammo, extra hits, Sweep spill log text.
8. Opportunity attack on disengage; mover down skips the move.
9. Tactical `use_power` unsunk damage (B06).
10. Battle Focus Power Shell RNG and unsunk subtract (B05); half-actions spent only on `Ok`.
11. Empty roster B17 strings.
12. Wipe flags on defeat/retreat; Hub vs Case leave is Session, but flags must match B14 inputs.
13. Clip ammo keyed by member id across `WriteBattleWounds` / `StartingAmmo`.
14. `StepAiUntilPlayer` stops on player turn or pending reaction; guard 32.
15. Serialize round-trip including pending reaction and interactive flag.
16. `BattleTargetClick` false when attack action disabled (jam/spent).
17. Callsign sequence `YOU`, `A2`, `E1`.
18. Log strings for hit, miss, jam, hazard, power, retreat.
19. AI `not_ai` on player faction; `channel_unlight` double power attempt.
20. Golden `--check-golden` unchanged.

Existing suites to keep green: `TacticalLoopTests`, `CombatAuditFixTests`, `WipeRecoveryTests`, `WiredSystemsTests`, tactical loop parity fixtures, GameShell battle tests, Emberreach playthrough, Playtester golden.

---

## 10. Implementation notes for the extract agent

1. Port only. No bug fixes from §8.
2. Un-nest `BattleController`; Session step 9 removes the nest. Until then a thin nested facade may forward.
3. Do not edit Rules, Grid, Catalog, Rng, Entities, Session, Persistence, or Harness files. If a facade in another folder must change, stop.
4. Every Combat `.cs` file ≤ 400 lines before the step merges.
5. Core must not reference Godot.
6. After the step: C# suite, `--check-golden`, Playtester fuzz, Godot playthroughs.

Do not merge this spec as a behaviour change. It is documentation only.
