# Vesper Inquest — Stage 3 Rules subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Rules subsystem of the clean-room port. **Zero behaviour change.** This file is the implementation and test contract for Rules. A later agent implements from this file plus the current Rules-owned sources. A third agent writes tests from this file without seeing design notes.

**Inputs.** Stage 2 blueprint `docs/refactor/stage2-blueprint.md` on `cursor/refactor-stage2-blueprint-cee8` (PR #27). Current sources assigned to Rules in blueprint §10, plus the Catalog and Rng public surfaces the blueprint defines.

**Game terms.** Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern's Wrath, Wound Severity, Volley, Sweep.

**Language.** Strict C#. Nullable enabled. No `dynamic`. Core never references Godot. 0 warnings.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.3, unchanged)

Rules is the pure headless rules engine:

- d100 roll-under, degrees of success and failure
- hit locations, armour and Toughness soak
- wound severity and crits
- Volley and Sweep math
- Hollow Ripples and Hollow Backlash
- Lantern-Sparks spend and burn math
- skill-test target assembly
- Hollow-Taint, Fracture, conditions

No screen state. No Godot.

### 1.2 Owns (blueprint §2.3 and §10)

Current files (until the split lands, these paths stay Rules-owned):

| Path | Lines |
|---|---:|
| `src/VesperInquest.Core/Conditions.cs` | 199 |
| `src/VesperInquest.Core/Corruption.cs` | 308 |
| `src/VesperInquest.Core/Fracture.cs` | 341 |
| `src/VesperInquest.Core/Powers.cs` | 457 |
| `src/VesperInquest.Core/SkillTests.cs` | 123 |
| `src/VesperInquest.Core/Sparks.cs` | 187 |
| `src/VesperInquest.Core/TacticalLoopAttack.cs` | 391 |
| `src/VesperInquest.Core/TacticalLoopCombat.cs` | 331 |
| `src/VesperInquest.Core/TalentRules.cs` | 150 |

Also owned after the move: `Dice.ResolveTest` / `RollD100` / `CharacteristicBonus` / `RollDamage` / `RollDie` / `RollTest` and `TestResult`, currently in Rng-owned `Dice.cs`. `IRng` and `RandomRng` stay in Rng.

After the rewrite, Rules owns every file listed in §6.

### 1.3 May depend on

Catalog (including snapshot contracts: `MemberSnapshot`, `LoopCombatant`, `TacticalEncounterState`, `GameData`, `TurnOrderCatalog`, `TacticalCombatCatalog`, `JsonHelpers`) and Rng (`IRng`, `TurnOrderRng`, `Lcg`).

Rules must not depend on Entities behaviour, Combat, Session, Campaign, Persistence, Grid, or any UI subsystem.

### 1.4 Does not own

- Catalog JSON and loaders (`data/*.json`, `GameData`, `TacticalCombatCatalog.Load`)
- Rng streams and LCG constants
- Grid LoS, cover, range, melee engagement, Chebyshev distance
- Combat turn order, action economy, reactions (`MaybeReact`), ammo spend, `ExecuteAction` RNG write-back, `SyncPositions`
- Entities chargen, progression buy, roster, `MemberSnapshot.TakeDamage` implementation (the method lives on the Catalog contract; Rules may call it)
- Session shell d100, case reroll Spark decrement, Hub Sparks UX
- Persistence save envelopes

### 1.5 Public facade rule

During the port, existing public type names stay in `namespace VesperInquest.Core` as facades that forward to `VesperInquest.Core.Rules`. Tests keep compiling. Architecture tests key off **folder**. New implementation files live under `src/VesperInquest.Core/Rules/`.

### 1.6 Open boundary questions

The blueprint is internally tense. Each item records the conflict and the least invasive assumption this spec uses. The boundary is not silently changed.

**Rules-OBQ-01. `Dice.cs` ownership.** Blueprint §10 assigns `Dice.cs` to Rng. §2.3 and §11.3–§11.4 move dice resolution to Rules and leave `IRng` in Rng. **Assumption:** Rng keeps `IRng` / `RandomRng`. Rules owns `TestResult` and the six `Dice` methods. A Core-namespace `Dice` facade remains so existing callers compile.

**Rules-OBQ-02. `ResolveAttack` calls Grid and Combat helpers.** `TacticalLoopAttack.cs` is Rules-owned, but `ResolveAttack` calls `TacticalGrid.ChebyshevDistance`, `EvaluateMeleeEngagement`, `EvaluateRangedShot`, `ReadyWeapon`, `SpendAmmo`, `AttackModifierFromConditions`, `ShouldPausePlayerReaction`, `MaybeReact`, and `Log`. Rules may not depend on Grid or Combat. Combat’s public surface still lists `TacticalLoop.ResolveAttack`. **Assumption:** Rules owns the resolution math listed in §2.3 `CombatResolution` (locations, jam, Volley/Sweep hit counts, soak, `ApplyWounds`, Wound Severity, Last Wick, `critical_survive` fork). Combat keeps `TacticalLoop.ResolveAttack` / `FinishAttack` as the encounter orchestrator that gathers Grid results, spends ammo, pauses or rolls reactions, then calls Rules. Until Combat step 6, the current `TacticalLoopAttack.cs` body stays byte-identical behind the `TacticalLoop` facade. Rules extraction must not change draw order or log strings.

**Rules-OBQ-03. Encounter helpers inside `TacticalLoopCombat.cs`.** That Rules-owned file also contains `CurrentCombatant`, `Living`, `RefreshStatus`, `HalfMovePoints`, `CanAct`, `CanMove`, which match Combat’s turn-loop responsibility. **Ruling (Stage 3R Rules-OBQ-03):** those helpers stay callable on `TacticalLoop` with current signatures. Combat implements `CurrentCombatant`, `Living`, `RefreshStatus`, `HalfMovePoints`, `CanAct`, and `CanMove`. Rules implements `RefreshLife`, `DropLastWick`, and `ApplyWounds`. Behaviour of Last Wick vs `Wounds > 0` stays as today (B11).

**Rules-OBQ-04. Wound Severity lookup lives in Combat-owned `TacticalLoop.cs`.** `LookupCriticalInjury`, `CombatCatalog`, `HitLocations`, and the B40 default tables currently sit in `TacticalLoop.cs`. Blueprint §2.3 assigns Wound Severity to Rules and §11.4 creates `Rules/WoundSeverity.cs` and `Rules/HitLocations.cs`. **Assumption:** Rules owns hit-location tables, firing-mode fallbacks, burst progression fallbacks, jam thresholds, and Wound Severity lookup. `TacticalLoop.HitLocation` / `LookupCriticalInjury` remain facades. Catalog still loads `TacticalCombatCatalog`. Process-wide `_combatCatalog` bind behaviour stays (B33).

**Rules-OBQ-05. Result DTOs live in Combat-owned `TacticalLoopResults.cs`.** `AttackResult`, `HitDetail`, `CriticalInjuryResult`, `ReactionResult`, `PendingReactionState` are constructed by Rules-owned attack code. **Ruling (Stage 3R Rules-OBQ-05):** those types become Catalog contracts (same names, same fields, same `ToDictionary` keys and order). Rules may construct them. Combat still serializes encounters. Combat does not own the type declarations.

**Rules-OBQ-06. Calls into Entities and Persistence.** `Corruption.PurifyCorruption`, `Corruption.CleanseBlight`, `Powers.CanLearnPower`, and `Powers.LearnPower` call `Progression.EnsureProgressionState`. `Sparks.ReadSparks` calls `SaveLoad.Int`. Rules may not depend on Entities or Persistence. **Assumption:** observable snapshot mutations and integer parsing stay identical. Implementation reads Catalog contracts and inlines the same field updates / integer conversions. It does not call `Progression` or `SaveLoad` after the Rules folder exists. Callers that already ensured progression keep doing so.

**Rules-OBQ-07. `ApplyWounds` visibility.** Today `ApplyWounds` is `private` on `TacticalLoop`. Blueprint §2.3 says soak / `ApplyWounds` / Wound Severity stay callable from Combat with the same RNG fork. **Assumption:** Rules exposes `CombatResolution.ApplyWounds` (or equivalent) for Combat. The `TacticalLoop` private method becomes a forwarder. The fork (`new TurnOrderRng(state.RngState)` then write `state.RngState`) stays inside that function.

**Rules-OBQ-08. `TalentRules.CombatEffectInt` loads catalogs from disk.** It walks parents for `data/talents.json` and calls `GameData.LoadFromDirectory`. Catalog owns loaders. **Assumption:** preserve the walk, the load, and the no-multiply-by-count sum. After Catalog step 1, the load goes through the Catalog facade `GameData.LoadFromDirectory`. Rules does not add a new cache.

**Rules-OBQ-09. Two condition catalogs (B24).** Sheet conditions use `conditions.json` via `Conditions`. Tactical conditions use `turn_order.json` via `TurnOrderCatalog`. **Assumption:** Rules keeps both paths. It does not merge catalogs.

**Rules-OBQ-10. `MemberSnapshot.TakeDamage`.** Blueprint §2.5 lists `TakeDamage` on Entities’ `MemberSnapshot`. §3 places `MemberSnapshot` in Catalog contracts. **Assumption:** Rules calls the contract method `TakeDamage` for backlash and sheet condition ticks. Rules does not reimplement Entities roster logic.

**Rules-OBQ-11. Grid types on encounter state.** `TacticalEncounterState.Board` is a Grid type. `ApplyWounds` / `RefreshLife` write `Board.Units[id].Alive` and `Fighting`. **Ruling (Stage 3R Rules-OBQ-11):** those writes stay. `GridUnit` / `TacticalBoard` field bags live in Catalog contracts. Rules does not call pathing, LoS, or cover.

---

## 2. Data structures

All records below are immutable after construction unless noted. Dictionaries returned to callers are snapshots (`new Dictionary<...>(source)`), except where current code returns the live `character.Blights` list (preserve that).

Ownership: Rules creates result objects. Callers own `MemberSnapshot`, `LoopCombatant`, and `TacticalEncounterState` instances. Rules mutates those instances in place, matching today.

### 2.1 Dice

```csharp
public sealed record TestResult(
    int Roll,
    int Target,
    bool Success,
    bool CriticalSuccess = false,
    bool CriticalFailure = false,
    bool DramaticSuccess = false,
    bool DramaticFailure = false)
{
    public int Margin => Target - Roll;
    public int DegreesOfSuccess => Success ? Math.Max(0, (Target - Roll) / 10) : 0;
    public int DegreesOfFailure => !Success ? Math.Max(0, (Roll - Target) / 10) : 0;
}
```

`TestResult` is a value. `ResolveTest` does not clamp `Target`.

### 2.2 Conditions (sheet)

```csharp
public sealed record ConditionTickEvent(
    string Id, string Tick, int Damage, int? DamageRoll, int Rounds, bool Expired);

public sealed record ConditionTickResult(
    IReadOnlyList<ConditionTickEvent> Events,
    IReadOnlyList<string> Expired,
    int Damage,
    int Wounds,
    int CriticalDamage,
    IReadOnlyDictionary<string, int> Conditions,
    bool Dead);

public sealed record FatigueResult(
    int Fatigue,
    int Threshold,
    bool Unconscious,
    IReadOnlyDictionary<string, int> Conditions,
    int TestModifier);
```

`ApplyCondition` / `RemoveCondition` return `Dictionary<string, object>` with keys `id`, `rounds` or `removed`, and `conditions` (copied map).

Sheet `MemberSnapshot.Conditions` is `Dictionary<string, int>` (condition id → rounds). `Fatigue` is `int`.

### 2.3 Hollow-Taint

```csharp
public sealed record CorruptionStage(
    string Id, string Label, int Min, int Max, int? Threshold,
    string? BlightSeverity, bool WillpowerTest, bool LostToHollow, int Corruption);

public sealed record CorruptionThresholdTest(
    int Threshold, string StageId, string BlightSeverity,
    int Target, int Roll, bool Success,
    string? BlightId, int? BlightRoll, bool DuplicateResolved);

public sealed record CorruptionResult(
    int Old, int New, int Gained,
    IReadOnlyList<int> ThresholdsCrossed,
    IReadOnlyList<CorruptionThresholdTest> Tests,
    IReadOnlyList<string> BlightsGained,
    IReadOnlyList<string> Blights,
    bool LostToHollow,
    CorruptionStage Stage);
```

`ReduceCorruption` / `PurifyCorruption` / `CleanseBlight` return `Dictionary<string, object?>` with the current keys (see §5). Blights persist across reduction.

Hardcoded severity fallback: `{ 30: "minor", 60: "major", 90: "severe" }` used only when the stage row has no `blight_severity`.

### 2.4 Fracture

```csharp
public sealed class DisorderState
{
    public required string Id { get; set; }
    public string Severity { get; set; } = "minor";
}

public sealed record FractureStage(
    string Id, string Label, int Min, int Max, int? Threshold,
    string? TraumaSeverity, string? DisorderSeverity,
    bool EscalateExisting, bool WillpowerTest, bool MindShattered, int Fracture);

public sealed record TraumaOutcome(
    int Roll, string Id, string Name, bool WillpowerTest, bool Mitigated,
    int? TestRoll, int? TestTarget, bool? TestSuccess, int FracturePoints);

public sealed record DisorderChange(
    string Id, string Severity, bool Escalated,
    string? Previous, string? RolledId, int? Roll);

public sealed record FractureThresholdEvent(
    int Threshold, string StageId, string? TraumaSeverity, TraumaOutcome Trauma,
    int DisorderTestRoll, int DisorderTestTarget, bool DisorderTestSuccess,
    DisorderChange? Disorder);

public sealed record FractureResult(
    int Old, int New, int Gained, int Requested,
    IReadOnlyList<int> ThresholdsCrossed,
    IReadOnlyList<FractureThresholdEvent> Events,
    IReadOnlyList<DisorderState> Disorders,
    bool MindShattered,
    FractureStage Stage);

public sealed record FearResult(
    int FearRating, string RatingLabel, int RatingModifier, int TalentBonus, int Modifier,
    int Target, int Roll, bool Success, int DegreesOfFailure,
    int? ShockRoll, int? ShockTotal, string? ShockId, string? ShockName,
    int ShockFracturePoints, int FractureAwarded, int JadedReduction,
    FractureResult? FractureResult, DisorderChange? ShockDisorder);
```

Live disorders on the snapshot stay `List<Dictionary<string, object?>>` with keys `id` and `severity`. `DisorderState` is the result projection.

### 2.5 Powers

```csharp
public sealed record LearnPowerCheck(
    bool Ok, string Reason, string? PowerId = null, int? Cost = null,
    IReadOnlyList<string>? KnownPowers = null, int? XpSpent = null, int? XpAvailable = null);

public sealed record TableRoll(
    int Roll, int Bonus, int Total, string Id, string Name,
    bool EscalateToPerils, IReadOnlyDictionary<string, object?> Effects, string Description);

public sealed record FocusTestSnapshot(
    int Roll, int Target, bool Success, int DegreesOfSuccess, int DegreesOfFailure,
    bool CriticalSuccess, bool CriticalFailure, bool DramaticSuccess, bool DramaticFailure);

public sealed record OpposedSnapshot(string Characteristic, FocusTestSnapshot Test, bool Resisted);

public sealed record BacklashOutcome(
    int Damage, int WoundsLost, int CriticalGained, int StunRounds, int Fatigue,
    int CorruptionGained, int FractureGained,
    CorruptionResult? CorruptionResult, FractureResult? FractureResult, FearResult? FearResult);

public sealed record FocusPowerResult(
    bool Ok, string Reason, string PowerId, string Mode, int OverdriveBonus, int EffectiveRating,
    FocusTestSnapshot? Test, bool Success, int DegreesOfSuccess, int Damage, int Healing,
    OpposedSnapshot? Opposed, bool Doubles, TableRoll? Ripple, TableRoll? Peril,
    bool RippleTriggered, bool PerilTriggered,
    int CorruptionGained, int FractureGained, int FatigueGained, int StunRounds,
    BacklashOutcome? Backlash, bool Sustained, int FocusTarget);
```

Casting modes: `restrained`, `unrestrained`, `overdriven`. `FocusPower` default mode is `"unrestrained"`.

`FocusPower` computes `Damage` and returns it. It does **not** apply weapon soak or `ApplyWounds` to the target. Healing **is** applied to `target ?? character`.

### 2.6 Lantern-Sparks

```csharp
public sealed record SparksSpendResult(
    bool Ok, string? Reason, string UseId, string? Effect,
    int SparksCurrent, int SparksMax, int Healed, int? HealRoll, int Wounds,
    int BonusDos, bool Reroll, bool AutoWinInitiative,
    IReadOnlyList<string> ClearedConditions, int Fatigue);

public sealed record SparksBurnResult(
    bool Ok, string? Reason, int SparksMax, int SparksCurrent,
    int Wounds, int CriticalDamage, IReadOnlyList<string> ClearedConditions,
    bool Survived, bool Dead);
```

### 2.7 Tactical resolution bags (Catalog contracts; Rules reads and writes)

`LoopCombatant` fields Rules uses: `Id`, `Faction`, `Melee`, `Marksmanship`, `Tgh`, `Agility`, `Wounds`, `WoundsMax`, `Armour`, `ArmourByLocation`, `WeaponDamageCount`, `WeaponDamageSides`, `WeaponBonus`, `WeaponPen`, `WeaponRange`, `WeaponRofSingle/Semi/Full`, `WeaponTraits`, `WeaponDamageType`, `WeaponClip`, `Ammo`, `WeaponSpent`, `Jammed`, `AimBonus`, `DefensiveStance`, `SustainedDefenceBonus`, `MovedThisRound`, `Talents`, `Conditions`, `ConditionRounds`, `Alive`, `Dead`, `CriticalDamage`, `MaxCriticalDamage`, `Fatigue`, `CriticalInjuries`, `DisabledLimbs`, `WarrantRefused`, `ReactionAvailable`, `ExtraDodgeUsed`.

`TacticalEncounterState` fields Rules uses: `Combatants`, `Board`, `Status`, `RngState`, `CombatLog`, `PendingReaction`, `InteractivePlayerReactions`, `InitiativeOrder`, `TurnIndex`.

Soak inputs: location AP from `ArmourByLocation` or fallback `Armour`; cover AP; weapon Pen; Toughness bonus; `MinimumDamage` from `TurnOrderCombatRules`.

Internal wound outcome (today `private sealed record DamageApplyOutcome`):

```csharp
internal sealed record DamageApplyOutcome(
    int Dealt, int WoundsLost, int CriticalGained, int CriticalDamage,
    bool Incapacitated, bool Dead);
```

After the port this type may be public on Rules so Combat can call `ApplyWounds`. Field meaning stays.

### 2.8 Catalog views Rules reads (immutable catalogs)

From `GameData` indexer keys: `skills`, `talents`, `gear`, `investigation`, `conditions`, `corruption`, `fracture`, `powers`, `perils`, `sparks`.

From `TurnOrderCatalog.Rules`: `Combat.MeleeRange`, `Combat.CoverAddsArmour`, `Combat.MinimumDamage`, `Action("standard_attack").ConsumesAim`, `Action("defensive_stance").IncomingModifier`, `TryCondition`, `IsPlayerFaction`.

From `TacticalCombatCatalog`: `HitLocations`, `FiringModes`, `WeaponQualities`, `BurstLocationProgression`, `WoundSeverityBands`, `LocationEffects`, `LocationDescriptions`, `DamageTypeRiders`, `Fatigue`, `MaxCriticalDamage`.

### 2.9 Mutability and ownership summary

| Object | Mutable | Owner of instance | Rules may mutate |
|---|---|---|---|
| `TestResult` and other result records | no | caller after return | n/a |
| `MemberSnapshot` | yes | Entities / Session | yes, rules fields listed in §5 |
| `LoopCombatant` | yes | Combat | yes, during resolution |
| `TacticalEncounterState` | yes | Combat | yes: wounds, conditions, log, `RngState` only inside `ApplyWounds` fork, `PendingReaction` only if ResolveAttack stays in the current body |
| `GameData` / catalogs | no | Catalog | no |
| `IRng` / `TurnOrderRng` | stream state | caller / Rng | advances by drawing |

---

## 3. State machines

Rules is mostly pure functions plus in-place mutation. The machines below are the control flows tests must lock.

### 3.1 d100 `ResolveTest`

```mermaid
stateDiagram-v2
    [*] --> Validate
    Validate --> Reject: roll not in 1..100
    Validate --> CritSuccess: roll == 1
    Validate --> CritFailure: roll == 100
    Validate --> Compare: otherwise
    Compare --> Success: roll <= target
    Compare --> Failure: roll > target
    CritSuccess --> Success
    CritFailure --> Failure
    Success --> DramaticSuccess: target - roll >= 10
    Success --> PlainSuccess: otherwise
    Failure --> DramaticFailure: roll - target >= 10
    Failure --> PlainFailure: otherwise
    Reject --> [*]
    DramaticSuccess --> [*]
    PlainSuccess --> [*]
    DramaticFailure --> [*]
    PlainFailure --> [*]
```

| State | Event | Guard | Next | Terminal |
|---|---|---|---|---|
| Validate | resolve | roll ∉ 1..100 | Reject | yes (throws) |
| Validate | resolve | roll == 1 | CritSuccess | no |
| Validate | resolve | roll == 100 | CritFailure | no |
| Validate | resolve | else | Compare | no |
| CritSuccess | — | always | Success | no |
| CritFailure | — | always | Failure | no |
| Compare | — | roll ≤ target | Success | no |
| Compare | — | roll > target | Failure | no |
| Success | — | target − roll ≥ 10 | DramaticSuccess | yes |
| Success | — | else | PlainSuccess | yes |
| Failure | — | roll − target ≥ 10 | DramaticFailure | yes |
| Failure | — | else | PlainFailure | yes |

01 succeeds even if target ≤ 0. 100 fails even if target ≥ 100.

### 3.2 Focus Power

```mermaid
stateDiagram-v2
    [*] --> Ensure
    Ensure --> Fail: not channeler / unknown / unknown mode / rating 0
    Ensure --> FocusRoll: rating > 0
    FocusRoll --> SuccessFx: test success
    FocusRoll --> DoublesCheck: test failure
    SuccessFx --> DoublesCheck
    DoublesCheck --> Ripples: mode always ripples OR (doubles AND mode triggers on doubles)
    DoublesCheck --> Done: no ripples
    Ripples --> Backlash: escalate_to_perils OR overdriven total >= overdriven_perils_at
    Ripples --> Done: no escalate
    Backlash --> Done
    Fail --> [*]
    Done --> [*]
```

| State | Event | Guard | Next |
|---|---|---|---|
| Ensure | focus | ChannelRating ≤ 0 | Fail `"not a channeler"` |
| Ensure | focus | unknown power id | Fail `"unknown power: {id}"` |
| Ensure | focus | power not in KnownPowers | Fail `"{id} is not known"` |
| Ensure | focus | mode not in the three modes | Fail `"unknown casting mode: {mode}"` |
| Ensure | focus | EffectiveChannelRating throws Argument* | Fail with exception message |
| Ensure | focus | rating ≤ 0 | Fail `"effective channel rating is 0"` |
| Ensure | focus | else | FocusRoll |
| FocusRoll | d100 + ResolveTest | success | SuccessFx then DoublesCheck |
| FocusRoll | d100 + ResolveTest | failure | DoublesCheck (damage/heal/opposed skipped) |
| SuccessFx | damage_expr present | — | roll expression; add rating if `damage_scales_with_pr` |
| SuccessFx | heal_expr or heal_flat | healing > 0 | ApplyHeal on target or self |
| SuccessFx | opposed_characteristic and target ≠ null | — | opposed d100 vs raw characteristic |
| SuccessFx | sustained and not already sustained | — | add to SustainedPowers |
| DoublesCheck | always_triggers_ripples | — | Ripples with bonus `ripple_bonus_per_overdrive * overdriveBonus` |
| DoublesCheck | triggers_ripples_on_doubles and doubles | — | Ripples with bonus 0 |
| DoublesCheck | else | — | Done |
| Ripples | escalate flag or overdriven threshold | — | Backlash |
| Ripples | else | — | Done |
| Backlash | peril effects | — | damage TakeDamage, stun, fatigue, Hollow-Taint, Fracture, Fear, in that order |
| Fail / Done | — | — | terminal |

Doubles are evaluated on the Focus roll even when the test failed. Ripples can fire on a failed Focus.

### 3.3 Tactical `ApplyWounds`

```mermaid
stateDiagram-v2
    [*] --> Clamp
    Clamp --> NoOp: Dead or amount <= 0
    Clamp --> Spill: else
    Spill --> LastWick: Wounds <= 0 AND survive_on_zero_wounds AND last_wick_spent absent
    Spill --> CritPool: otherwise
    LastWick --> CritPool
    CritPool --> Survive: CriticalDamage >= Max AND NOT WarrantRefused AND critical_survive
    CritPool --> Refresh: otherwise
    Survive --> Refresh
    Refresh --> [*]
    NoOp --> [*]
```

| State | Event | Guard | Next |
|---|---|---|---|
| Clamp | apply | Dead | NoOp: Dealt 0 |
| Clamp | apply | amount ≤ 0 | NoOp: Dealt = amount (already ≤ 0 path returns dealt 0 only when Dead; if not Dead and dealt ≤ 0, Dealt is the clamped amount) |
| Clamp | apply | else | Spill: subtract min(dealt, max(Wounds,0)); excess = dealt − woundsLost; Wounds = max(0, Wounds − woundsLost) |
| Spill | last wick | Wounds ≤ 0, talent `survive_on_zero_wounds`, `last_wick_spent` absent | add `last_wick_spent` and `last_wick_standing`; Wounds stay 0 |
| LastWick / Spill | crit pool | excess > 0 | CriticalDamage += min(excess, remaining pool) |
| CritPool | survive | CriticalDamage ≥ MaxCriticalDamage, `WarrantRefused` false, talent `critical_survive` | fork RNG (see §7); set WarrantRefused; on Tgh success set CriticalDamage = Max−1 |
| Survive / CritPool | refresh | always | RefreshLife then RefreshStatus |

Exact no-op return today (`TacticalLoopCombat.cs:205-206`):

```
if (combatant.Dead || dealt <= 0)
    return (Dead ? 0 : dealt, 0, 0, CriticalDamage, Wounds <= 0 || Dead, Dead);
```

### 3.4 Hollow-Taint gain

```mermaid
stateDiagram-v2
    [*] --> Ensure
    Ensure --> Reject: points < 0
    Ensure --> Add: points >= 0
    Add --> Thresholds: for each threshold with old < t <= new
    Thresholds --> WpTest: next crossed threshold
    WpTest --> Blight: test failed
    WpTest --> Thresholds: test succeeded
    Blight --> Thresholds
    Thresholds --> Lost: no more thresholds
    Lost --> Done: new >= lost_at → LostToHollow
    Reject --> [*]
    Done --> [*]
```

Threshold order is catalog array order. Each failed test draws blight d100s (up to `max_blight_rerolls`, default 12), then a linear scan for the first unowned blight.

### 3.5 Fracture gain cascade

```mermaid
stateDiagram-v2
    [*] --> Ensure
    Ensure --> Reject: points < 0
    Ensure --> Apply: clamp to max
    Apply --> Batch: safety 0..7
    Batch --> Trauma: each newly crossed threshold
    Trauma --> DisorderTest
    DisorderTest --> Assign: disorder test failed
    DisorderTest --> Batch: succeeded
    Assign --> Batch
    Batch --> Extra: trauma fracture_points sum > 0 AND value can still rise
    Extra --> Batch: add extra, process newly crossed
    Batch --> Shatter: extra == 0 OR capped OR safety exhausted
    Shatter --> Done: Fracture >= shattered_at → MindShattered
    Reject --> [*]
    Done --> [*]
```

Safety loop is hard-capped at 8 iterations (`Fracture.cs:239`). Extra trauma points can cross further thresholds.

### 3.6 Fear

Success: return with shock fields null, FractureAwarded 0.

Failure: shock d100 + `10 * DegreesOfFailure`; lookup shock band (totals may exceed 100; `LookupBand` returns the last row if no band matches). Award `max(0, shockPoints − shock_fracture_reduction)`. If awarded > 0, call `GainFracture` with `testModifier: modifier`. If shock effects `gain_disorder` and mind is not shattered, roll a disorder at severity `"severe"` with `escalateExisting: false`.

### 3.7 Sheet condition tick

Iterate `character.Conditions.Keys.ToList()` (snapshot of keys). Unknown ids are skipped and produce **no** event. Known ids always append one `ConditionTickEvent`.

| Tick | Action |
|---|---|
| `damage` | `damage = IntOr(spec, "damage", 0)`; if ≠ 0, `TakeDamage(damage)`; add to total even when 0 |
| `damage_die` | parse expression (default `"1d10"`); roll; `TakeDamage`; record `DamageRoll` |
| `decrement` | rounds − 1; if remaining ≤ 0, remove and mark expired |
| other / `none` | event with damage 0 |

### 3.8 Weapon hit pipeline (Rules math)

After Combat (or the current `ResolveAttack` body) has a hit that was not evaded:

1. Roll separate d10 location.
2. If aim was used, shift one step toward `aimedLocation` if it is a known hit location, else `"head"`.
3. Compute hit count (Volley/Sweep) from **raw margin** `max(0, target − roll)`, not DoS.
4. For each hit: roll damage dice → soak → clamp to `MinimumDamage` → `ApplyWounds` → Wound Severity if `CriticalGained > 0`.
5. Lantern's Wrath does not explode dice.

---

## 4. Invariants

Each id is stable for tests.

**Rules-INV-01.** `ResolveTest` throws `ArgumentOutOfRangeException` unless `roll` is in 1..100. Target is unclamped.

**Rules-INV-02.** Roll 1 always succeeds and sets `CriticalSuccess`. Roll 100 always fails and sets `CriticalFailure`. These override the numeric comparison.

**Rules-INV-03.** `Success == true` iff `CriticalSuccess` or (`!CriticalFailure` and `roll <= target`).

**Rules-INV-04.** `DegreesOfSuccess` is 0 on failure. `DegreesOfFailure` is 0 on success. Both are whole tens of the margin, floored, never negative.

**Rules-INV-05.** `DramaticSuccess` iff success and `target - roll >= 10`. `DramaticFailure` iff failure and `roll - target >= 10`. A critical success with margin 0 is not dramatic.

**Rules-INV-06.** `Dice.RollD100` draws `RandInt(0, 9)` then `RandInt(1, 10)` and returns `tens * 10 + units`, range 1..100. Units 10 with tens 0 yields 10; tens 9 with units 10 yields 100.

**Rules-INV-07.** `Dice.RollDie` throws if `sides < 2`. Otherwise one inclusive `RandInt(1, sides)`.

**Rules-INV-08.** `Dice.CharacteristicBonus(value)` throws if `value < 1`. Otherwise `(value - 1) / 10` integer division.

**Rules-INV-09.** `Dice.RollDamage` trims the expression, matches `^(\d+)d(\d+)([+-]\d+)?$`, rolls `count` dice, adds the signed modifier. Failure throws `FormatException` with message `bad damage expression: '{expression}'` (expression as passed, including surrounding space if trim is only inside the regex — current code trims before match and interpolates the original `expression` argument). Preserve the current message text exactly: `$"bad damage expression: '{expression}'"`.

**Rules-INV-10.** `Conditions.RollDamageExpression` uses the same pattern without trimming and throws `FormatException` `$"bad damage expression '{expression}'"` (no colon). `Powers.RollExpression` trims and throws `ArgumentException` `$"bad dice expression: '{expression}'"`. These three parsers stay distinct (B39).

**Rules-INV-11.** `SkillTests.Target` equals characteristic + skill contribution + gear bonus + talent skill bonus + Presence bonus + preparedBonus + Heat modifier + modifier + `Conditions.GetConditionTestModifier`. Missing characteristic contributes 0 (`GetValueOrDefault`).

**Rules-INV-12.** A skill is trained iff `SkillTiers[skillId] >= 1` or `Skills` contains the key. Blank skill id contributes 0 (no untrained penalty).

**Rules-INV-13.** Trained skill contribution is `Skills[skillId]` when that stored value ≠ 0; otherwise `trained_bonus` (default 10). Untrained contribution is `untrained_penalty` (default −20).

**Rules-INV-14.** Gear skill bonuses walk `EquippedGear`, then `Gear`, then `Inventory`, skip blanks, count each item id once, ignore unknown ids, and add `skill_bonuses[skillId]` when present.

**Rules-INV-15.** `TalentSkillBonus` skips a talent whose `TalentCounts[id] > 0`. Name-owned talents without a count still add `effects.skill_bonus[skillId]`.

**Rules-INV-16.** `TalentRules.Norm` trims, lowercases, and maps space and hyphen to `_`. `Corruption.Norm` lowercases and keeps only letters and digits. The two normalizers stay distinct.

**Rules-INV-17.** `TalentRules.OwnedCount` returns `TalentCounts[id]` when that count > 0; else 1 if the talents list matches id or name via `TalentRules.Norm`; else 0. `EffectInt` multiplies the effect by that count. `CombatEffectInt` / `CombatEffectFlag` / `InitiativeBonus` do **not** multiply by count and match names with `TalentRules.Norm`.

**Rules-INV-18.** `PresenceBonus` is 0 unless characteristic equals `"prs"` ordinal. Then it is `EffectInt(..., "presence_bonus")`.

**Rules-INV-19.** `HeatModifier` returns 0 if `investigation.heat_bands` is missing or not an array. Otherwise the first band whose inclusive `[min, max]` contains `heat` yields `covert_modifier` or `test_modifier`. Defaults: min 0, max 20, modifiers 0.

**Rules-INV-20.** `GetConditionTestModifier` sums catalog `test_modifier` for each owned condition id present in the catalog, then adds fatigue `test_modifier` (default −10) when `Fatigue > 0`. Unknown condition ids add 0.

**Rules-INV-21.** Fatigue threshold is `max(threshold_minimum default 1, Bonus("tgh"))` on the sheet path. Unconscious applies when `Fatigue > threshold` (strict). Fatigue 0 removes `fatigued`. Fatigue ≤ threshold removes `unconscious`.

**Rules-INV-22.** `AddFatigue` / rest with negative amount throws `ArgumentOutOfRangeException`. Rest with null amount sets Fatigue to 0. Rest never drives Fatigue below 0.

**Rules-INV-23.** Sheet condition damage uses `MemberSnapshot.TakeDamage` with no armour, no Last Wick, no injury table.

**Rules-INV-24.** `TickConditions` skips ids missing from the catalog and emits no event for them. Decrement expiry uses `remaining <= 0`.

**Rules-INV-25.** Hollow-Taint and Fracture on ensure are clamped to 0..100. `LostToHollow` becomes true if already true or Corruption ≥ 100. `MindShattered` becomes true if already true or Fracture ≥ 100. Empty disorder severity becomes `"minor"`.

**Rules-INV-26.** `GetCorruptionStage` / `GetFractureStage` throw `ArgumentOutOfRangeException` outside 0..100 and `InvalidOperationException` if no stage band matches.

**Rules-INV-27.** `GainCorruption` throws if `points < 0`. New value is `min(max default 100, old + points)`. A threshold `t` is crossed iff `old < t && t <= new`. Failed WP test uses `Characteristics["wp"] + testModifier + corruption_resist_bonus` (talent sum, not multiplied by count).

**Rules-INV-28.** Blight rolls use `Dice.RollD100` and `Corruption.LookupBand`. After `max_blight_rerolls` (default 12) failures to find an unowned blight, the first unowned blight in catalog order is granted and `DuplicateResolved` is true. If every blight is owned, the last rolled entry is returned, `DuplicateResolved` is true, and the blight is not added again.

**Rules-INV-29.** `ReduceCorruption` refuses when `LostToHollow`, reason `"lost to the Hollow"`. Otherwise Corruption floors at 0. Blights stay.

**Rules-INV-30.** Purification method `lanternate_rite` always rolls WP. Success subtracts `corruption_removed_on_success`; failure subtracts `corruption_removed_on_failure`. Method `penance_xp` spends XP and does not roll. Unknown method throws `ArgumentException`. Lost souls refuse when `cannot_restore_lost` is true (default true).

**Rules-INV-31.** `CleanseBlight` spends XP even if the WP test fails. The blight is removed only on success. Missing blight returns `ok: false` without spending XP.

**Rules-INV-32.** `GainFracture` throws if `points < 0`. `Gained` in the result is `character.Fracture - old` after the cascade, which can exceed `Requested`. Disorders persist on reduce. Shattered minds refuse reduce with reason `"mind shattered"`.

**Rules-INV-33.** Trauma WP tests use raw `Characteristics["wp"] + testModifier` and do **not** add `corruption_resist_bonus`. Fracture disorder tests use the same raw WP target.

**Rules-INV-34.** Disorder assign: if the rolled id is already owned, escalate that entry. Else if `escalateExisting` and any disorder exists, escalate `Disorders[0]`. Else append `{ id, severity }`. Escalation walks `severity_order` and stops at the last entry. Unknown severity ranks as 0.

**Rules-INV-35.** Fear rating must match a catalog `fear_ratings[].rating`. Otherwise `ArgumentOutOfRangeException` with message containing `fear rating must be 1-4`. Target = `wp + rating.modifier + modifier + fear_test_bonus + corruption_resist_bonus`.

**Rules-INV-36.** `AvailableChannelRating` is `max(0, ChannelRating − sustained_penalty_per_power * SustainedPowers.Count)` with default penalty 1.

**Rules-INV-37.** Effective rating: ChannelRating ≤ 0 → 0. Restrained: if available ≤ 0 return `min_effective_rating` (default 1); else `max(min, ceil(available / 2.0))`. Unrestrained: available. Overdriven: available + bonus; bonus outside `[overdrive_bonus_min, overdrive_bonus_max]` (defaults 1..3) throws.

**Rules-INV-38.** Focus target = `wp + focus_bonus_per_rating * rating + power.focus_modifier + modifier` (default bonus per rating 5). Condition modifiers are not added.

**Rules-INV-39.** Doubles are the integers listed in `perils.doubles`. `IsDoubles` is independent of success.

**Rules-INV-40.** Hollow Ripples lookup clamps total `< 1` to 1, then first matching `[min, max]`, else last row. `Corruption.LookupBand` does **not** clamp. `EscalateToPerils` is true only when the table was rolled with `escalate: true` and the row has `escalate_to_perils`.

**Rules-INV-41.** Backlash damage calls `MemberSnapshot.TakeDamage` with the raw expression total. Armour is not subtracted. `ignore_armour` is unread (B07).

**Rules-INV-42.** Backlash effect order is fixed: damage, stun (`ApplyCondition` `"stunned"`), fatigue (`AddFatigue`), Hollow-Taint (`GainCorruption`), Fracture (`GainFracture`), Fear (`ResolveFearTest`). Fear’s `FractureAwarded` is added to `fractureGained`.

**Rules-INV-43.** `LearnPower` spends XP only when `CanLearnPower` is ok. Reasons, in check order: unknown power, not a channeler, already known, channel rating too low, insufficient XP.

**Rules-INV-44.** `SpendSparks` throws `ArgumentException` `"burn_spark is not a spend use; call BurnSparksToSurvive"` when `useId` equals `sparks.burn.id`. Unknown effect throws `unknown sparks effect`. Insufficient current Sparks returns `Ok false`, reason `"no_sparks"`, and does not spend.

**Rules-INV-45.** Heal spend rolls `heal_die_sides` (default 5), sets `Wounds = min(MaxWounds, Wounds + rolled)`, and reports `healed = Wounds - max(before, 0)`.

**Rules-INV-46.** Shrug clears listed conditions, and if `clears_fatigue`, sets Fatigue 0 and removes `unconscious` and `fatigued`.

**Rules-INV-47.** `BurnSparksToSurvive` fails with `"no_sparks_max"` when `SparksMax <= 0`. It does **not** require `SparksCurrent > 0`. On success: `SparksMax -= 1`; current is clamped to the new max; Wounds become `wounds_remaining` (default 1); if fatal critical and `clears_fatal_critical` (default true), CriticalDamage becomes `MaxCriticalDamage - 1`; clears listed conditions, defaulting to `bleeding` and `stunned` when data is absent or the list is empty.

**Rules-INV-48.** `RefreshSparks` sets current = max after ensure. Ensure: if `SparksMax < 0`, reset max to starting max (default 2); then max ≥ 0; current clamped to `[0, max]`.

**Rules-INV-49.** `ReadSparks` prefers `sparks_max` / `sparks_current`, then `fate_max` / `fate_current`, then pool keys `fate_points`, `sparks_points`, `fate`. Returned values are `max(0, ·)`.

**Rules-INV-50.** `ApplyStartingTalentEffects` adds `max_wounds` to both `MaxWounds` and `Wounds` for owned talents whose `TalentCounts[id]` is not > 0. Skill bonuses are not written onto the sheet here.

**Rules-INV-51.** Hit location chart order is `head, right_arm, left_arm, body, right_leg, left_leg`. Fallback bands: 1 head, 2 right_arm, 3 left_arm, 4–6 body, 7–8 right_leg, 9–10 left_leg. Roll outside 1..10 throws `TacticalLoopException` code `invalid_roll`. Catalog miss or `IOException` uses the fallback. Empty location string becomes `"body"`. Final miss returns `"body"`.

**Rules-INV-52.** `ShiftHitLocation` moves toward the chosen index by at most `steps`, never overshoots. Unknown location or `steps <= 0` returns the rolled location unchanged.

**Rules-INV-53.** Burst progression tokens `arm` / `leg` keep the starting side when the start is already that side; otherwise they become `right_arm` / `right_leg`. `hitCount <= 0` returns `[]`. Extra hits past the list repeat the last resolved location.

**Rules-INV-54.** Jam threshold starts at the firing-mode threshold (fallback single 96, semi 94, full 94). Trait `reliable` sets 100 when catalog quality is missing. Trait `unreliable` adds −5 when catalog quality is missing. Catalog `JamThreshold` replaces; `JamThresholdModifier` adds. Traits compare case-insensitively. Reliable is applied before unreliable.

**Rules-INV-55.** Volley (`semi`) and Sweep (`full`) extra hits: `per = MarginPerExtraHit`; if `per <= 0` hits = 1; else `hits = min(rof, min(ammoSpent, 1 + margin / per))` with integer division. Margin is `max(0, target - roll)`. DoS is recorded separately and is not the extra-hit input.

**Rules-INV-56.** Jam is checked on the **natural** d100 **before** hit confirmation for ranged attacks: if `roll >= JamThresholdFor`, set `Jammed`, force miss, skip extra hits. Melee does not jam.

**Rules-INV-57.** Weapon soak order is: start with `WeaponBonus`; add `ranged_damage_bonus` only on the primary target when aim was used; add `max(1, WeaponDamageCount)` damage dice of `WeaponDamageSides`; soak = `CharacteristicBonus(Tgh) + max(0, locationAp + coverAp − WeaponPen)`; dealt = `max(MinimumDamage, roll − soak)`; then `ApplyWounds`. Cover AP is included only when `CoverAddsArmour` is true.

**Rules-INV-58.** `TacticalLoop.CharacteristicBonus` throws `TacticalLoopException` code `invalid_characteristic` when value < 1. `Dice.CharacteristicBonus` throws `ArgumentOutOfRangeException`. Same arithmetic (B38). Tactical fatigue threshold uses bonus 0 when `Tgh < 1`.

**Rules-INV-59.** Location AP is `ArmourByLocation[location]` if present, else `Armour`.

**Rules-INV-60.** `ApplyWounds` Last Wick sets Wounds 0 and adds both last-wick conditions. `RefreshLife` sets `Alive = !Dead && (Wounds > 0 || last_wick_standing)`. `Dead` becomes true when `CriticalDamage >= MaxCriticalDamage` and stays true. Wounds ≤ 0 adds sorted `downed`; Wounds > 0 removes `downed`.

**Rules-INV-61.** `critical_survive` runs at most once (`WarrantRefused`). It constructs a **new** `TurnOrderRng(state.RngState, catalog)`, draws one d100, writes `state.RngState`, then tests vs `Tgh` with `Dice.ResolveTest` success. On success CriticalDamage becomes `max(0, MaxCriticalDamage − 1)`.

**Rules-INV-62.** Wound Severity: normalize damage type (unknown → `impact`); blank location → `body`; clamp severity to `1..MaxCriticalDamage` (max fallback 10 on `IOException`). Band is first `WoundSeverityBands` row with `severity >= Min` and (`Max` is null or `severity <= Max`). Effects come from location then band. Rider is at most one condition from damage type. `InstantDeath` and `Fatal` both equal `band.InstantDeath`. Catalog `IOException` returns null.

**Rules-INV-63.** Critical injury application: stun rounds drop by 1 when `stun_resist_bonus >= 10`, floor 0; bleeding / prone / limb / rider as flagged; disabled limbs stay sorted; a disabled leg also adds `prone`; instant death or fatal sets Wounds 0 and CriticalDamage to max.

**Rules-INV-64.** Sweep extra-hit candidates: living hostiles with the same faction as the primary, Chebyshev distance exactly 1, ordered by unit id ordinal, then the primary if still alive and not dead. Empty candidates stop further Sweep hits. Secondary Sweep targets roll their own d10 and do not receive the aim damage bonus (`isPrimary: false`). Volley and melee extra hits stay on the primary; melee repeats the same location; ranged Volley uses burst progression. Primary hits stop when `defender.Wounds <= 0 || defender.Dead`.

**Rules-INV-65.** `ResolveAttack` does not write `state.RngState` (B10). `ApplyWounds` may write it during the survive fork (B09).

**Rules-INV-66.** Lantern's Wrath stays unimplemented. Damage dice do not explode (B01). `combat.tactical_actions` stays unread (B02).

**Rules-INV-67.** Three (four) damage pipelines stay distinct: weapon soak + `ApplyWounds`; backlash `TakeDamage`; battle Focus Power wound subtract (Combat); tactical `use_power` unsunk `ApplyWounds` (Combat). Rules implements the first two. It does not merge them.

**Rules-INV-68.** `ApplyStartingTalentEffects` and skill-test talent bonuses never double-apply purchased (`TalentCounts > 0`) max-wounds / skill_bonus rows.

**Rules-INV-69.** `FocusPower` does not apply `Damage` to the target. Callers apply damage on their own path.

**Rules-INV-70.** `Powers.RollHollowBacklash` never sets `EscalateToPerils` (`escalate: false`). Ripples pass `escalate: true`.

**Rules-INV-71.** `EnsureConditionState` sets `Fatigue = max(0, Fatigue)` and replaces a null Conditions map with `[]`.

**Rules-INV-72.** (amended) Combat implements `Living` and `RefreshStatus`. `Living` (encounter) counts a combatant if `Alive` and (`Wounds > 0` or `last_wick_standing`) and faction-player match. `RefreshStatus` leaves `"retreated"` unchanged; else victory if no living enemies and some living players; defeat if no living players; else active. The `TacticalLoop` facade keeps the current signatures.

**Rules-INV-73.** (amended) Combat implements `CanAct` and `CanMove`. `CanAct` is false when dead, or when Wounds ≤ 0 without `last_wick_standing`, or when any catalog condition has `SkipTurn` or `!CanAct`. `CanMove` additionally requires every catalog condition to allow move. The `TacticalLoop` facade keeps the current signatures.

**Rules-INV-74.** (amended) Combat implements `HalfMovePoints`. The value is `max(Movement.MinimumPoints, CharacteristicBonus(Agility))`. The `TacticalLoop` facade keeps the current signature.

**Rules-INV-75.** `WeaponRof`: `semi` → `WeaponRofSemi`, `full` → `WeaponRofFull`, else `WeaponRofSingle`.

**Rules-INV-76.** Firing-mode config: blank mode becomes `single`; unknown mode uses the single fallback numbers when catalog lookup misses. `IOException` uses fallbacks (B40).

**Rules-INV-77.** `LookupBand` walks rows in order and returns the first inclusive match; if none match, returns the last row. Empty arrays return default `JsonElement`.

**Rules-INV-78.** `GainCorruption` / `GainFracture` / `ResolveFearTest` / `FocusPower` call `EnsureAfflictionState` (Focus Power and backlash also ensure powers / affliction as today).

**Rules-INV-79.** Core Rules code has no Godot reference and no screen enum.

**Rules-INV-80.** `ReadEffects` on table rows maps JSON numbers to int if possible, else long, else double; strings stay strings; bools stay bools; other kinds become raw JSON text.

---

## 5. Public API header

Facades in `VesperInquest.Core` keep these signatures. Implementation may live in `VesperInquest.Core.Rules`. Preconditions that fail throw unless the method is documented to return a failed result.

`IRng` is the Rng interface: `int RandInt(int minInclusive, int maxInclusive)`.

### 5.1 `Dice` and `TestResult`

```csharp
public static int RollDie(IRng rng, int sides);
```
- Pre: `rng` non-null; `sides >= 2`.
- Post: one draw; result in 1..sides.
- Errors: `ArgumentOutOfRangeException` (`sides`).

```csharp
public static int RollD100(IRng rng);
```
- Pre: `rng` non-null.
- Post: two draws in the order of Rules-INV-06; result in 1..100.
- Errors: none from Dice itself.

```csharp
public static int CharacteristicBonus(int value);
```
- Pre: `value >= 1`.
- Post: `(value - 1) / 10`.
- Errors: `ArgumentOutOfRangeException`.

```csharp
public static TestResult ResolveTest(int roll, int target);
```
- Pre: `roll` in 1..100.
- Post: Rules-INV-02..05.
- Errors: `ArgumentOutOfRangeException` (`roll`).

```csharp
public static TestResult RollTest(IRng rng, int target);
```
- Post: `ResolveTest(RollD100(rng), target)` — two draws.
- Errors: same as `ResolveTest` (roll is always 1..100).

```csharp
public static int RollDamage(IRng rng, string expression);
```
- Pre: expression matches the damage regex after trim.
- Post: sum of `count` `RollDie` draws plus modifier. Dice do not explode.
- Errors: `FormatException`; `ArgumentOutOfRangeException` if sides < 2.

### 5.2 `SkillTests`

```csharp
public static bool IsTrained(MemberSnapshot character, string skillId);
public static int UntrainedPenalty(GameData data);
public static int TrainedBonus(GameData data);
public static int SkillContribution(MemberSnapshot character, string skillId, GameData data);
public static int GearSkillBonus(MemberSnapshot character, string skillId, GameData data);
public static int TalentSkillBonus(MemberSnapshot character, string skillId, GameData data);
public static int HeatModifier(int heat, GameData data, bool covert);
public static int Target(MemberSnapshot character, string characteristic, string skillId,
    GameData data, int modifier = 0, int heat = 0, bool covert = false, int preparedBonus = 0);
```
- Pre: `character` and `data` non-null; catalogs contain `skills`, `talents`, `gear`, `investigation`, `conditions`.
- Post: Rules-INV-11..20. No RNG. Snapshot is mutated only by `EnsureConditionState` inside the condition modifier (Fatigue floor, Conditions null → empty).
- Errors: catalog key misses throw; `Bonus("tgh")` is not called here. Missing `characteristics` keys yield 0.

### 5.3 `TalentRules`

```csharp
public static string Norm(string value);
public static bool Owns(MemberSnapshot character, JsonElement talent);
public static bool Owns(MemberSnapshot character, GameData data, string talentId);
public static int OwnedCount(MemberSnapshot character, JsonElement talent);
public static int EffectInt(MemberSnapshot character, GameData data, string effectKey);
public static bool EffectFlag(MemberSnapshot character, GameData data, string effectKey);
public static int PresenceBonus(MemberSnapshot character, GameData data, string characteristic);
public static readonly string[] HookedEffectKeys; // current 19 keys, same order
public static int InitiativeBonus(IEnumerable<string> talents, GameData data);
public static int CombatEffectInt(IEnumerable<string> talents, string effectKey);
public static bool CombatEffectFlag(IEnumerable<string> talents, string effectKey);
public static void ApplyStartingTalentEffects(MemberSnapshot character, GameData data);
```
- Pre: catalogs loaded for data overloads. Combat overloads locate `data/` from `AppContext.BaseDirectory` parents or current directory.
- Post: Rules-INV-16..18, 50, 68.
- Errors: missing `talents.json` surfaces as IO / catalog load failure. `Owns(..., talentId)` returns true if the talents list matches even when the catalog has no row.

### 5.4 `Conditions`

```csharp
public static MemberSnapshot EnsureConditionState(MemberSnapshot character);
public static int FatigueThreshold(MemberSnapshot character, GameData data);
public static Dictionary<string, object> ApplyCondition(MemberSnapshot character, string conditionId, GameData data, int? rounds = null);
public static Dictionary<string, object> RemoveCondition(MemberSnapshot character, string conditionId);
public static FatigueResult AddFatigue(MemberSnapshot character, int amount, GameData data);
public static FatigueResult RestFatigue(MemberSnapshot character, GameData data, int? amount = null);
public static int GetConditionTestModifier(MemberSnapshot character, GameData data);
public static ConditionTickResult TickConditions(IRng rng, MemberSnapshot character, GameData data);
```
- Pre: `conditions` catalog present. `ApplyCondition` requires a known id.
- Post: mutations on the snapshot; result maps are copies. Tick draws dice only for `damage_die` ticks, in key-snapshot order.
- Errors: `KeyNotFoundException` unknown condition (`GameData.ById`); `ArgumentOutOfRangeException` negative fatigue; `FormatException` bad damage die; `ArgumentOutOfRangeException` if `Bonus("tgh")` sees characteristic < 1; missing `tgh` throws from the dictionary indexer.

### 5.5 `Corruption`

```csharp
public static string Norm(string value);
public static void EnsureAfflictionState(MemberSnapshot character);
public static JsonElement LookupBand(JsonElement entries, int roll);
public static bool OwnedTalent(MemberSnapshot character, string talentId, string talentName);
public static int TalentEffectBonus(MemberSnapshot character, GameData data, string effectKey);
public static CorruptionStage GetCorruptionStage(int corruption, GameData data);
public static CorruptionResult GainCorruption(IRng rng, MemberSnapshot character, int points, GameData data, int testModifier = 0);
public static Dictionary<string, object?> ReduceCorruption(MemberSnapshot character, int points);
public static Dictionary<string, object?> PurifyCorruption(IRng rng, MemberSnapshot character, GameData data,
    string method = "lanternate_rite", int points = 1, int testModifier = 0);
public static Dictionary<string, object?> CleanseBlight(IRng rng, MemberSnapshot character, string blightId, GameData data, int testModifier = 0);
```
- Pre: `corruption` and `talents` catalogs for methods that read them. `points >= 0` on gain/reduce.
- Post: Rules-INV-25..31. `GainCorruption` result `Blights` is `character.Blights.ToList()`.
- Errors: `ArgumentOutOfRangeException` on points or stage; `ArgumentException` unknown purify method; `InvalidOperationException` missing stage; catalog misses.

`ReduceCorruption` keys: `ok`, `reason`, `old`, `new`, `removed`, `blights`, `lost_to_hollow`.

`PurifyCorruption` keys: `ok`, `reason`, `method`, `old`, `new`, `removed`, `blights`; success also `test`, `xp_spent`. Insufficient XP: `ok false`, `xp_spent 0`.

`CleanseBlight` keys: `ok`, `reason`, `blights`; after a roll also `roll`, `target`, `success`, `xp_spent`, `blight_id`.

### 5.6 `Fracture`

```csharp
public static FractureStage GetFractureStage(int fracture, GameData data);
public static FractureResult GainFracture(IRng rng, MemberSnapshot character, int points, GameData data, int testModifier = 0);
public static Dictionary<string, object?> ReduceFracture(MemberSnapshot character, int points);
public static FearResult ResolveFearTest(IRng rng, MemberSnapshot character, int fearRating, GameData data, int modifier = 0);
```
- Pre: `fracture` catalog; `points >= 0`; fear rating present.
- Post: Rules-INV-32..35.
- Errors: `ArgumentOutOfRangeException`; `InvalidOperationException` missing stage.

`ReduceFracture` keys: `ok`, `reason`, `old`, `new`, `removed`, `disorders` (deep-copied dictionaries), `mind_shattered`.

### 5.7 `Powers`

```csharp
public static void EnsurePowersState(MemberSnapshot character);
public static int AvailableChannelRating(MemberSnapshot character, GameData data);
public static int EffectiveChannelRating(MemberSnapshot character, string mode, GameData data, int overdriveBonus = 0);
public static LearnPowerCheck CanLearnPower(MemberSnapshot character, string powerId, GameData data);
public static LearnPowerCheck LearnPower(MemberSnapshot character, string powerId, GameData data);
public static int RollExpression(IRng rng, string expression);
public static TableRoll RollHollowRipples(IRng rng, GameData data, int bonus = 0);
public static TableRoll RollHollowBacklash(IRng rng, GameData data, int bonus = 0);
public static FocusPowerResult FocusPower(IRng rng, MemberSnapshot character, string powerId, GameData data,
    string mode = "unrestrained", int overdriveBonus = 0, int modifier = 0, MemberSnapshot? target = null);
```
- Pre: `powers` and `perils` catalogs. Focus failures return `Ok false` rather than throw, including unknown mode and bad overdrive (caught).
- Post: Rules-INV-36..43, 69, 70. `EffectiveChannelRating` **does** throw on unknown mode or bad overdrive.
- Errors: `ArgumentException` / `ArgumentOutOfRangeException` from `EffectiveChannelRating` and `RollExpression`; catalog misses.

`FocusPower` fail results: `Test` null, numeric fields 0, flags false, reason as in §3.2.

### 5.8 `Sparks`

```csharp
public static (int SparksMax, int SparksCurrent) ReadSparks(IDictionary<string, object?> payload, int defaultMax = 2);
public static MemberSnapshot EnsureSparksState(MemberSnapshot character, GameData? data = null);
public static SparksSpendResult SpendSparks(IRng rng, MemberSnapshot character, string useId, GameData data);
public static SparksBurnResult BurnSparksToSurvive(MemberSnapshot character, GameData? data = null);
public static (int SparksMax, int SparksCurrent) RefreshSparks(MemberSnapshot character, GameData? data = null);
```
- Pre: spend requires `sparks` catalog and a known use id.
- Post: Rules-INV-44..49. Burn draws no RNG.
- Errors: `ArgumentException` burn-as-spend or unknown effect; `KeyNotFoundException` unknown use; integer parse errors from the save-int conversion (same as current `SaveLoad.Int`).

### 5.9 `CombatResolution` (Rules) and `TacticalLoop` facades

Current public tactical methods that Rules owns or must keep forwarding:

```csharp
public static int ArmourFor(LoopCombatant defender, string location);
public static string HitLocation(int roll);
public static string ShiftHitLocation(string rolledLocation, string chosenLocation, int steps = 1);
public static Dictionary<string, int> UniformLocationArmour(int rating);
public static FiringModeRules FiringModeConfig(string mode);
public static List<string> BurstHitLocations(string startingLocation, int hitCount);
public static int JamThresholdFor(LoopCombatant combatant, string mode);
public static int WeaponRof(LoopCombatant combatant, string mode);
public static LoopCombatant? CurrentCombatant(TacticalEncounterState state);
public static string RefreshStatus(TacticalEncounterState state, TurnOrderCatalog? catalog = null);
public static bool CanMove(LoopCombatant combatant, TurnOrderCatalog catalog);
public static AttackResult ResolveAttack(
    TacticalEncounterState state, string attackerId, string defenderId, TurnOrderRng rng,
    TurnOrderCatalog catalog, JsonElement grid, bool? melee = null, int meleeBonus = 0,
    string? reaction = null, bool opportunity = false, string fireMode = "single", string? aimedLocation = null);
```

`ResolveAttack` preconditions (throw `TacticalLoopException`):
- attacker alive and defender not dead → else `unit_dead`
- different factions → else `friendly_fire`
- fire mode `single` / `semi` / `full` → else `invalid_fire_mode`
- ranged: weapon not jammed (`weapon_jammed`), not spent (`weapon_spent`), burst only beyond melee range (`burst_requires_ranged`), rof > 0 (`fire_mode_unavailable`), clip weapons need ammo (`weapon_spent`)
- melee: engagement `Ok` else context reason or `not_adjacent`
- ranged: distance ≤ `WeaponRange` (`out_of_range`); shot context `Ok` else reason or `no_los`

Post: Rules-INV-51..67. Does not write `state.RngState`.

Internal methods that Combat must still be able to invoke after the port (Rules-OBQ-07), with current behaviour:
- `ApplyWounds(state, combatant, amount, catalog)`
- `RefreshLife(state, combatant)`
- `DropLastWick(state, combatant)`
- `ApplyCriticalInjury` / `ResolveCriticalHit`
- `LookupCriticalInjury(damageType, location, severity)`
- `AddCondition` / `SyncFatigue` / tactical `FatigueThreshold`
- `AttackModifierFromConditions` (today on Turns; attack targeting uses it)

`HitLocation` errors: `TacticalLoopException` `invalid_roll`.

`LookupCriticalInjury` returns null on catalog IO failure or unmatched band.

### 5.10 Catalog / Rng members Rules may call

Catalog: `GameData` indexer, `GameData.ById`, `GameData.LoadFromDirectory`, `JsonHelpers.IntOr/BoolOr/StringList`, `TurnOrderCatalog`, `TurnOrderRules.Action/TryCondition/IsPlayerFaction`, `TacticalCombatCatalog` fields, contract types in §2.7.

Rng: `IRng.RandInt`, `TurnOrderRng` (`State`, `RandInt`, `D100`, `D10`, `Die`), `Lcg` only if a facade still needs it. Rules dice helpers call `IRng`, not `Lcg` directly. Tactical attack draws through `TurnOrderRng.D100/D10/Die`.

---

## 6. File plan

Hard ceiling: 400 physical lines (`wc -l`). Estimates are targets. Implementation must split further rather than exceed 400.

Facades at old paths stay until a later cleanup; each facade is a thin forwarder and counts toward the ceiling.

### 6.1 New and moved implementation files

| File | Responsibility | Est. lines | Mapped from |
|---|---|---:|---|
| `src/VesperInquest.Core/Rules/TestResult.cs` | `TestResult` record | 40 | `Dice.cs` |
| `src/VesperInquest.Core/Rules/Dice.cs` | d100, dice, bonus, damage roll, `ResolveTest` | 80 | `Dice.cs` methods |
| `src/VesperInquest.Core/Rules/SkillTests.cs` | skill-test target assembly | 130 | `SkillTests.cs` |
| `src/VesperInquest.Core/Rules/TalentRules.cs` | talent ownership and effect lookup | 160 | `TalentRules.cs` |
| `src/VesperInquest.Core/Rules/ConditionTypes.cs` | condition tick / fatigue records | 40 | `Conditions.cs` |
| `src/VesperInquest.Core/Rules/Conditions.cs` | sheet conditions and Fatigue | 180 | `Conditions.cs` |
| `src/VesperInquest.Core/Rules/CorruptionTypes.cs` | Hollow-Taint records | 50 | `Corruption.cs` |
| `src/VesperInquest.Core/Rules/Corruption.cs` | Hollow-Taint gain, blight, purify | 280 | `Corruption.cs` |
| `src/VesperInquest.Core/Rules/FractureTypes.cs` | Fracture / Fear records | 90 | `Fracture.cs` |
| `src/VesperInquest.Core/Rules/Fracture.cs` | Fracture gain, trauma, disorders | 250 | `Fracture.cs` |
| `src/VesperInquest.Core/Rules/FractureFear.cs` | Fear and Shock | 100 | `Fracture.cs` |
| `src/VesperInquest.Core/Rules/SparksTypes.cs` | spend / burn records | 40 | `Sparks.cs` |
| `src/VesperInquest.Core/Rules/Sparks.cs` | spend, burn, refresh, read | 170 | `Sparks.cs` |
| `src/VesperInquest.Core/Rules/PowersTypes.cs` | Focus / table / backlash records | 90 | `Powers.cs` |
| `src/VesperInquest.Core/Rules/PowersLearn.cs` | channel rating, learn | 120 | `Powers.cs` |
| `src/VesperInquest.Core/Rules/PowersFocus.cs` | `FocusPower` | 200 | `Powers.cs` |
| `src/VesperInquest.Core/Rules/PowersTables.cs` | doubles, table lookup, `ReadEffects` | 90 | `Powers.cs` |
| `src/VesperInquest.Core/Rules/PowersRipples.cs` | Hollow Ripples / Backlash rolls | 50 | `Powers.cs` |
| `src/VesperInquest.Core/Rules/PowersBacklash.cs` | apply peril effects | 90 | `Powers.cs` |
| `src/VesperInquest.Core/Rules/HitLocations.cs` | d10 chart, shift, burst, fallbacks | 140 | `TacticalLoopCombat.cs` + B40 tables currently on `TacticalLoop.cs` |
| `src/VesperInquest.Core/Rules/FiringModes.cs` | mode config, RoF, jam threshold | 90 | `TacticalLoopCombat.cs` |
| `src/VesperInquest.Core/Rules/Soak.cs` | location AP, soak formula, minimum damage | 50 | `TacticalLoopAttack.cs` |
| `src/VesperInquest.Core/Rules/Wounds.cs` | `ApplyWounds`, Last Wick, `critical_survive` fork, `RefreshLife` | 160 | `TacticalLoopCombat.cs` |
| `src/VesperInquest.Core/Rules/WoundSeverity.cs` | `LookupCriticalInjury`, clamp, riders | 80 | `TacticalLoop.cs` lookup (moved per §2.3 / §11.4) |
| `src/VesperInquest.Core/Rules/CriticalInjuryApply.cs` | apply injury effects to `LoopCombatant` | 80 | `TacticalLoopCombat.cs` |
| `src/VesperInquest.Core/Rules/VolleySweep.cs` | extra-hit count, burst locations, Sweep candidates | 90 | `TacticalLoopAttack.cs` |
| `src/VesperInquest.Core/Rules/TacticalFatigue.cs` | LoopCombatant fatigue sync and condition add | 80 | `TacticalLoopCombat.cs` |
| ~~`src/VesperInquest.Core/Rules/EncounterLife.cs`~~ | Withdrawn in Stage 3R: Combat owns `RefreshStatus`, `Living`, `CanAct`, `CanMove`, `CurrentCombatant`, `HalfMovePoints` | — | `TacticalLoopCombat.cs` (Rules-OBQ-03 amended) |
| `src/VesperInquest.Core/Rules/CombatResolution.cs` | public Rules entry points Combat calls | 80 | blueprint §2.3 / §11.4 |
| `src/VesperInquest.Core/Rules/AttackTargeting.cs` | target-number assembly once Grid/Combat supply context | 120 | `TacticalLoopAttack.cs` math |
| `src/VesperInquest.Core/Rules/AttackFinish.cs` | hit loop, soak, wounds, result fill | 200 | `TacticalLoopAttack.cs` `FinishAttack` math |

### 6.2 Facades (port only)

| File | Responsibility | Est. lines |
|---|---|---:|
| `src/VesperInquest.Core/Dice.cs` | Keep `IRng`/`RandomRng` with Rng **or** forward dice methods; Rng owns the stream types (Rules-OBQ-01) | ≤ 40 after split with Rng |
| `src/VesperInquest.Core/Conditions.cs` | forward to Rules | ≤ 40 |
| `src/VesperInquest.Core/Corruption.cs` | forward | ≤ 40 |
| `src/VesperInquest.Core/Fracture.cs` | forward | ≤ 40 |
| `src/VesperInquest.Core/Powers.cs` | forward | ≤ 50 |
| `src/VesperInquest.Core/SkillTests.cs` | forward | ≤ 30 |
| `src/VesperInquest.Core/Sparks.cs` | forward | ≤ 30 |
| `src/VesperInquest.Core/TalentRules.cs` | forward | ≤ 40 |
| `src/VesperInquest.Core/TacticalLoopAttack.cs` | `TacticalLoop` partial forwarding `ResolveAttack` | ≤ 40 after Combat owns orchestration |
| `src/VesperInquest.Core/TacticalLoopCombat.cs` | `TacticalLoop` partial forwarding combat resolution | ≤ 40 |

Until Combat step 6, `TacticalLoopAttack.cs` may remain the current 391-line body so golden stays identical. It is already ≤ 400. `Powers.cs` at 457 **must** be split in Rules step 3.

**Largest planned implementation file:** `Rules/Corruption.cs` at ~280 lines, or `Rules/Fracture.cs` at ~250. If the current `TacticalLoopAttack.cs` body is left in place during step 3, that 391-line file is the largest Rules-owned file until Combat rewires it.

**File count after rewrite:** 31 implementation files + 10 facades = 41. Implementation files alone: 31. All ≤ 400.

Blueprint §11.4 names (`Dice`, `CombatResolution`, `HitLocations`, `Soak`, `Wounds`, `WoundSeverity`, `VolleySweep`, `PowersFocus`, `PowersRipples`, `PowersBacklash`, `PowersTables`) are all present. Extra splits exist only to hold the ceiling and single responsibility.

---

## 7. Determinism

Rules does not own a stream. It draws from the `IRng` or `TurnOrderRng` the caller passes. It must not merge streams, must not switch battle Focus Power onto Encounter (that call is Combat/Session), and must not change draw counts.

### 7.1 Streams Rules touches

| Stream | When Rules draws | Notes |
|---|---|---|
| Caller `IRng` (`InjectedRandom`, Shell adapter, downtime, chargen, tests) | `Dice.RollD100/RollDie/RollDamage/RollTest`; Powers; Sparks heal; Conditions `damage_die`; Corruption; Fracture; Fear | Rules does not construct the stream |
| `Encounter` (`TurnOrderRng`) | `ResolveAttack` / `FinishAttack`; `ApplyWounds` survive fork | Attack uses the rng argument; survive fork ignores that argument and reads `state.RngState` |
| Shell one-draw d100 | never | Session owns `Next(1, 101)` (B08) |
| `InitiativeSide` | never | Combat |
| Chargen / Downtime / BestiaryBudget | never unless a caller injects that stream as `IRng` | |

### 7.2 Exact draw order

**Dice d100:** `RandInt(0,9)` then `RandInt(1,10)`.

**Dice damage / Powers expression / Conditions damage_die:** for `i in 0..count-1`, one `RollDie`. No explode.

**FocusPower:**
1. `RollTest` WP (2 draws)
2. On success: damage dice if `damage_expr`; then heal dice if `heal_expr` (flat heal draws nothing)
3. On success: opposed `RollTest` if opposed characteristic and target present (2 draws)
4. Doubles check (0 draws)
5. If ripples: `RollD100` (2 draws)
6. If escalate: backlash `RollD100` (2 draws)
7. Backlash damage dice if `damage_expr`
8. If corruption > 0: `GainCorruption` draws
9. If fracture > 0: `GainFracture` draws
10. If fear > 0: `ResolveFearTest` draws

Failed Focus skips steps 2–3. Ripples can still run.

**GainCorruption:** for each crossed threshold in catalog order: `RollTest` (2); on failure, up to 12 blight `RollD100`s, stopping at the first unowned.

**GainFracture:** for each crossed threshold: trauma `RollD100` (2); optional trauma WP `RollTest` (2); disorder `RollTest` (2); on fail disorder `RollD100` (2). Cascade repeats for extra points, max 8 batches.

**Fear:** WP `RollTest` (2). On failure: shock `RollD100` (2). If awarded Fracture > 0: `GainFracture`. If shock grants a disorder and mind intact: disorder `RollD100` (2).

**Sparks heal:** one `RollDie(sides)`. Other spend effects draw nothing. Burn draws nothing.

**Conditions tick:** one damage expression per `damage_die` condition, in key-snapshot order.

**ResolveAttack (Encounter):**
1. Targeting and ammo: 0 draws
2. Attack `rng.D100()` (2 `RandInt`s) — jam uses this natural roll
3. If hit: reaction draws happen in Combat `MaybeReact` on the **same** rng (1 d100, optional second d100 for extra dodge) **before** location
4. If still hit: `rng.D10()` location
5. Per hit: `WeaponDamageCount` (at least 1) times `rng.Die(WeaponDamageSides)`
6. Sweep secondary: own `D10` then damage dice
7. `ApplyWounds` survive: **not** the action rng. New `TurnOrderRng(state.RngState)`, one `D100`, write `state.RngState`

**Purify lanternate_rite / CleanseBlight:** one WP `RollTest` (2 draws). Penance draws nothing.

Preserve B09: survive roll uses pre-action `state.RngState`; `ExecuteAction` later overwrites with the action rng (Combat). Rules must not “fix” the fork.

Preserve B10: `ResolveAttack` does not write `state.RngState`.

---

## 8. Behaviour preservation

The port is a move. Public names, return values, exception types and messages, dictionary keys, log dictionary keys, and RNG draws stay the same.

### 8.1 Known bugs in this subsystem (blueprint §12) — do not fix

| Id | Behaviour to keep | Evidence in Rules-owned or Rules-moved code |
|---|---|---|
| B01 | Lantern's Wrath enabled in data, absent from code; damage dice do not explode | `data/combat.json:59-62`; `TacticalLoopAttack.cs:239-240` |
| B04 | `Powers.FocusPower` remains a distinct path from battle `UsePower` and tactical `use_power` | `Powers.cs:184` |
| B07 | Hollow Backlash uses `TakeDamage` with no armour; `ignore_armour` unread | `Powers.cs:399-404`; `data/perils.json` |
| B08 | Dice / Powers / Fracture / Corruption d100 is two draws | `Dice.cs:49` (moves to Rules) |
| B09 | `ApplyWounds` `critical_survive` reads stale `state.RngState`, writes the fork state, then Combat write-back discards the survive advance | `TacticalLoopCombat.cs:225-227` |
| B10 | `ResolveAttack` does not write `state.RngState` | `TacticalLoopAttack.cs` (no write); blueprint §6.4 item 4 |
| B11 | Last Wick sets `last_wick_standing` and `RefreshLife` honours it; later Combat `SyncPositions` undoes Alive; turn advance still requires `Wounds > 0` | `TacticalLoopCombat.cs:193` |
| B24 | Sheet conditions (`conditions.json`) stay separate from tactical `turn_order.json` conditions | `Conditions.cs` vs tactical `AddCondition` |
| B38 | Duplicate characteristic-bonus implementations and **different exception types** | `Dice.cs:52-56`; `TacticalLoop.cs:107-110` |
| B39 | Four damage-expression parsers stay distinct (Dice, Conditions, Powers, plus Combat’s unused `DamageRe`) | `Dice.cs:77-87`; `Conditions.cs:188-197`; `Powers.cs:163-175` |
| B40 | Hardcoded hit-location / firing-mode / burst fallbacks on `IOException` | `TacticalLoopCombat.cs:13-27` (and tables at `TacticalLoop.cs:23-42`) |

Bugs whose primary evidence sits in other subsystems (B02, B05, B06, B12, B25–B28, B33 catalog caches on Combat/Session, B46 test-only) stay preserved by those owners. Rules must not implement Lantern's Wrath, must not unify d100 mappings, and must not make `ApplyWounds` use the action RNG.

### 8.2 Other current behaviours that must stay byte-identical

- 01 always succeeds, 100 always fails (`Dice.cs:59-72`).
- Volley/Sweep extra hits use raw margin, not DoS (`TacticalLoopAttack.cs:95-98`).
- Weapon soak order: roll damage → soak → clamp to minimum → apply wounds (`TacticalLoopAttack.cs:236-243`).
- Aimed location default `"head"`; called-shot talent bonus applies when `AimBonus > 0` even without an explicit aim action (`TacticalLoopAttack.cs:63-64`, `:221-230`).
- `standard_attack.ConsumesAim` clears `AimBonus` after the roll (`TacticalLoopAttack.cs:101-102`).
- Jam forces a miss and still consumes the attack roll (`TacticalLoopAttack.cs:87-92`).
- Pending player reaction returns early with `PendingReaction true`, `Jammed false`, damage 0, and does **not** roll location (`TacticalLoopAttack.cs:103-165`).
- Attack log keys and insertion order in `FinishAttack` (`TacticalLoopAttack.cs:353-387`).
- Sweep candidate order and primary-append (`TacticalLoopAttack.cs:172-188`).
- Volley/melee stop hitting the primary when wounds ≤ 0 or dead (`TacticalLoopAttack.cs:304`).
- `RefreshStatus` after Sweep (`TacticalLoopAttack.cs:296`).
- `critical_survive` tests Toughness with the same 01/100 rule (`TacticalLoopCombat.cs:229`).
- `WarrantRefused` is set even when the survive test fails (`TacticalLoopCombat.cs:228`).
- Injury stun resist threshold `>= 10` (`TacticalLoopCombat.cs:288`).
- Fatal injury sets wounds 0 and critical to max (`TacticalLoopCombat.cs:313-318`).
- `FocusPower` default mode `"unrestrained"` (`Powers.cs:185`).
- Healing uses `target ?? character` (`Powers.cs:233`).
- Opposed test uses the raw characteristic, no skill (`Powers.cs:252`).
- Ripple bonus only when `always_triggers_ripples` (`Powers.cs:264-270`).
- Overdriven backlash also if ripple total ≥ `overdriven_perils_at` (`Powers.cs:283-285`).
- `LearnPower` / purify / cleanse call progression ensure (side effects on TalentCounts / XP books).
- `TalentSkillBonus` ignores purchased counts (`SkillTests.cs:63-64`).
- `Corruption.TalentEffectBonus` sums once per owned catalog talent, no count multiply (`Corruption.cs:86-95`).
- Fear adds both `fear_test_bonus` and `corruption_resist_bonus` (`Fracture.cs:301-302`).
- Shock total can exceed 100; lookup falls through to the last band (`Fracture.cs:314-315`).
- Shock disorder skipped when `MindShattered` (`Fracture.cs:327`).
- Fracture reduce copies disorder dictionaries (`Fracture.cs:273`).
- `ReadSparks` legacy keys (`Sparks.cs:38-66`).
- Burn does not require current Sparks (`Sparks.cs:155-160`).
- `SpendSparks` heal formula with `max(before, 0)` (`Sparks.cs:107`).
- Condition tick unknown ids skipped (`Conditions.cs:123`).
- Fatigue unconscious is strict greater-than (`Conditions.cs:178`).
- `ApplyCondition` overwrites rounds; it does not add (`Conditions.cs:54`).
- Dictionary returns for apply/remove/reduce/purify stay untyped bags (current public API). New public API must not introduce new untyped bags; existing ones stay.
- `TacticalLoop.UniformLocationArmour` fills all six locations (`TacticalLoopCombat.cs:44-45`).
- Process-wide combat catalog cache behaviour stays (B33), via Catalog/Combat bind.
- Golden transcript and parity fixtures stay byte-identical. Do not run `--write-golden`.

### 8.3 Forbidden during the Rules port

- Implementing Lantern's Wrath or `combat.tactical_actions`
- Unifying d100 mappings or the three power paths
- Making backlash or sheet ticks apply soak
- Making `FocusPower` apply its `Damage` field
- Making `ApplyWounds` use the action RNG
- Making `ResolveAttack` write `state.RngState`
- Honouring Last Wick inside Rules in a way that changes `RefreshLife`
- Merging condition catalogs
- Changing parser exception types or messages
- Refreshing the golden transcript

---

## 9. Test hooks

Headless. No Godot. Inject catalogs and RNG.

### 9.1 Seams

| Seam | How |
|---|---|
| `IRng` stub | Queue of inclusive results; assert draw count and ranges |
| `TurnOrderRng` with known state | Assert `D100`/`D10`/`Die` order and final `State` |
| `GameData.LoadFromDirectory` | Real catalogs or a Catalog fixture; Rules does not parse files except `CombatEffectInt` walk |
| Mutable `MemberSnapshot` | Build by hand; assert field mutations |
| Mutable `LoopCombatant` + `TacticalEncounterState` | Build by hand; Combat tests may still call `TacticalLoop` facades |
| Pure functions | `ResolveTest`, `HitLocation`, `ShiftHitLocation`, `BurstHitLocations`, `JamThresholdFor`, soak formula, `SkillTests.Target`, `HeatModifier` |
| `ApplyWounds` | Call with a state whose `RngState` is known; assert fork vs action rng |
| No disk for most tests | Pass `GameData` / `TurnOrderCatalog` / `TacticalCombatCatalog` in |

`TalentRules.CombatEffectInt` still hits disk today. Tests may keep using the real `data/` directory. A later Catalog instance API is optional and must not change results.

### 9.2 Key behaviours QA should lock

1. `ResolveTest` table: rolls 1, 2, target, target+1, 100; targets −10, 0, 50, 100, 120. Cite Rules-INV-01..05.
2. `RollD100` two-draw mapping vs a stub that returns tens then units. Cite Rules-INV-06. Do not compare to shell one-draw.
3. Characteristic bonus 1 → 0, 10 → 0, 11 → 1, 0 throws. Dice vs `TacticalLoop.CharacteristicBonus` exception types. Cite Rules-INV-08, 58.
4. Three damage parsers: same good expression, same bad expression, distinct exception types/messages. Cite Rules-INV-09, 10.
5. Skill target: untrained, trained stored 0, trained stored N, gear duplicate ids, purchased talent skill_bonus skipped, Presence only on `prs`, Heat covert vs open, fatigue −10. Cite Rules-INV-11..20.
6. Condition tick order and `damage_die` draws; unknown id skipped; fatigue threshold and unconscious. Cite Rules-INV-21..24.
7. Corruption threshold cross, blight reroll cap, duplicate fallback, lost refuse reduce, purify success/fail amounts, cleanse spends XP on failure. Cite Rules-INV-27..31.
8. Fracture cascade extra points, safety 8, disorder escalate `Disorders[0]`, fear shock `d100 + 10*DoF`, jaded reduction. Cite Rules-INV-32..35.
9. Focus Power fail reasons; restrained ceil; overdrive range; doubles on a failed test; ripple escalate; backlash `TakeDamage` ignores armour; damage field not applied. Cite Rules-INV-36..42, 69.
10. Sparks spend each effect; burn with current 0 and max 1; legacy `ReadSparks` keys. Cite Rules-INV-44..49.
11. Hit location fallbacks when catalog IO fails; shift never overshoots; burst `arm`/`leg` tokens. Cite Rules-INV-51..53.
12. Jam on natural 96/94; reliable 100; extra hits from margin 20/15; jam cancels hits. Cite Rules-INV-54..56.
13. Soak formula with pen, cover flag, minimum damage; Last Wick; `critical_survive` fork uses `state.RngState` and writes it. Cite Rules-INV-57, 60, 61, 65.
14. Wound Severity clamp, open max band, rider, fatal. Cite Rules-INV-62, 63.
15. Sweep candidate order; secondary d10; primary stop at 0 wounds. Cite Rules-INV-64.
16. Existing parity fixtures: `tests/parity_fixtures.json`, `powers_parity_fixtures.json`, `corruption_fracture_parity_fixtures.json`, `sparks_gear_parity_fixtures.json`, `tactical_loop_parity_fixtures.json`. Golden `--check-golden` stays byte-identical.

### 9.3 Suggested headless test names (Harness owns test files)

Harness writes tests. Names below are the lock list, not new Harness files in this PR:

- `Rules_ResolveTest_NaturalOneAndOneHundred`
- `Rules_RollD100_TwoDraws`
- `Rules_SkillTarget_UntrainedAndHeat`
- `Rules_FocusPower_BacklashIgnoresArmour`
- `Rules_ApplyWounds_CriticalSurviveFork`
- `Rules_Volley_UsesRawMargin`
- `Rules_Jam_NaturalRollBeforeHit`
- `Rules_LanternsWrath_DiceDoNotExplode`

---

## 10. Stage 3 close

This document is the Rules contract. Implementation is a later step. Do not merge as part of Stage 3. Touch only this file in the Rules Stage 3 PR.
