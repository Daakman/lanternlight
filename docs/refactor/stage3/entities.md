# Vesper Inquest — Stage 3 Entities subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Entities slice of the clean-room port. **Zero behaviour change.** This file is the implementation and test contract for Entities. A later agent implements from this spec plus the current Entities-owned sources. A third agent writes tests from this spec without seeing the design notes.

Source of the boundary: `docs/refactor/stage2-blueprint.md` on `cursor/refactor-stage2-blueprint-cee8`. Citations `path:line` are the current tree on that branch (game code identical to `61f7c47`).

Game terms: Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Wound Severity, Volley, Sweep.

Language: strict C#, nullable enabled, 0 warnings, no `dynamic`. Core never references Godot. Say **retinue**, never the other collective noun.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.5)

Entities owns:

- Character sheet mutations that are not a tactical encounter.
- Retinue roster, formation, seals, shared stash, rest.
- Inventory, per-location armour, encumbrance, consumable gear.
- Chargen wizard math and the chargen session draft.
- Progression: XP books, career rank, dual advance APIs, talents, bare Lantern-Spark decrement, Hollow-Taint / Fracture meter raises.
- Bestiary templates as combatant sources: lookup, filter, threat budget, roster build, spawn, swarm damage, tactical intent.

Entities does **not** own: catalog JSON files, catalog load/validate once Catalog has extracted them, RNG type implementations, d100 / soak / powers / sparks spend math, tactical encounter loop, case / campaign / Safe House downtime, save envelope, `GameShell` public facade, HUD, input, rendering, tests.

### 1.2 Allowed dependencies (blueprint §2.5 and §3)

Entities may call only **Catalog**, **Rng**, and **Rules**.

Forbidden: Combat, Campaign, Session, Persistence, Grid, Hud, Input, Renderer, Harness, Godot.

Rank: Catalog → Rng → Rules → Grid → **Entities** → Combat → Campaign → Persistence → Session.

### 1.3 Files currently assigned here (blueprint §10)

| Path | Lines |
|---|---:|
| `src/VesperInquest.Core/Bestiary.cs` | 557 |
| `src/VesperInquest.Core/CharGen.cs` | 720 |
| `src/VesperInquest.Core/Equipment.cs` | 257 |
| `src/VesperInquest.Core/Party.cs` | 570 |
| `src/VesperInquest.Core/Progression.cs` | 478 |
| `src/VesperInquest.Core/Shell/CharGenController.cs` | 499 |
| `src/VesperInquest.Core/Shell/LoadoutController.cs` | 287 |
| `src/VesperInquest.Core/Shell/ProgressionController.cs` | 181 |

Blueprint §11.6 new paths are listed in §6 of this spec. After the rewrite every `.cs` file Entities owns is ≤ 400 physical lines.

### 1.4 What callers keep seeing during the port

Existing public type names stay in `namespace VesperInquest.Core` via facades so tests, Playtester, and Godot keep compiling (blueprint §2, §4). New files use `namespace VesperInquest.Core.Entities`. Architecture tests key off **folder**.

`GameShell` public methods stay on Session. Nested controller types remain constructible from `GameShell` until Session step 9 removes the nest (blueprint §9 mixed-file rule).

### 1.5 Open boundary questions

The blueprint is followed as written. Where it is ambiguous, the least invasive assumption is recorded here. The boundary is not silently changed.

**OBQ-01. Snapshot type ownership vs Catalog contracts.**  
§2.5 says Entities owns `Party` / `MemberSnapshot` / `RetinueParty`. §3 cycle-break says those snapshot types live in `src/VesperInquest.Core/Catalog/Contracts/` so Rules can read them without calling Entities. §11.2 lists Catalog files `Contracts/MemberSnapshot.cs` and `Contracts/RetinueParty.cs`. §11.6 lists Entities files `MemberSnapshotCore.cs` and `MemberSnapshotSerialize.cs`.  
**Ruling (Stage 3R Entities OBQ-01):** Catalog owns the field-bag type declarations (properties and default values) in `Catalog/Contracts/`. Entities owns behaviour: `TakeDamage`, `Bonus`, computed `Dead` / `Incapacitated` / `LightlyWounded` / `XpAvailable`, `ToDict` / `FromDict`, roster mutations. Types stay `partial` in `namespace VesperInquest.Core`. Catalog contract files contain no Entities method bodies. Catalog step 1 creates the contract files (EX-CONTRACT).

**OBQ-02. `PartyMember` is not named in the Catalog contract list.**  
`RetinueParty` holds `List<PartyMember>`.  
**Assumption:** `PartyMember` is part of the `RetinueParty` contract (Catalog field bag). Entities `PartyRoster` mutates it.

**OBQ-03. `CharGenCatalog` and `BestiaryCatalog` type homes.**  
Both types are declared today in Entities-owned files (`CharGen.cs:11-15`, `Bestiary.cs:93-122`). Catalog §2.1 public interface exposes `CharGenCatalog` and `BestiaryCatalog`. Catalog §11.2 creates `ChargenCatalogLoad.cs` and `BestiaryCatalogLoad.cs`.  
**Assumption:** Catalog owns load and validate. Entities keeps `CharGen.LoadChargenData` / `ValidateChargenData` and `Bestiary.LoadBestiary` / `ValidateBestiary` as thin facades that forward to Catalog, matching blueprint §2.1 “Existing public loaders remain as thin facades.” Type declarations may sit with Catalog loaders; Entities code continues to take those types as parameters. Entities does not re-validate catalogs.

**OBQ-04. `MemberSnapshot.FromDict` currently calls Persistence helpers.**  
`FromDict` uses `SaveLoad.Str` / `Int` / `IntMap` / `StrList` / `Bool` / `DisorderList` / `NormalizeHomeworldId` (`Party.cs:146-227`). Entities may not depend on Persistence.  
**Assumption:** hydrate/serialize stays byte-identical, including `SaveLoadException` codes and messages. During the port, `MemberSnapshotSerialize` may call the existing `SaveLoad` helper methods by their current names (same assembly). If the architecture test forbids an Entities folder `using` of Persistence, the serialize file inlines helpers with the same coercion rules listed in §8, and still throws `SaveLoadException` with the same `Code` / `Field` / `Message`. It does not invent a new exception type.

**OBQ-05. `CharGen.NormalizeHomeworldId` delegates to `SaveLoad`.**  
`CharGen.cs:384` is `internal static` and forwards to `SaveLoad.NormalizeHomeworldId` (`SaveLoad.cs:433-438`).  
**Assumption:** the mapping stays `feral_world` → `bracken_world`, `voidborn` → `shipborn`, otherwise unchanged. Same Persistence-helper rule as OBQ-04.

**OBQ-06. Controllers currently hold `GameShell` and call Combat / Campaign.**  
`CharGenController`, `LoadoutController`, and `ProgressionController` are nested in `GameShell`. They set `Screen`, `LastError`, `LastMessage`; chargen finish calls `Downtime.CreateHub` and `Campaign.StartCampaign`; loadout calls `_battle.SyncMemberWoundsFromBattle` and `_battle.ApplyConsumableWounds`; spend-XP calls `Downtime.ListMemberAdvances` and `Downtime.SpendMemberXp`. Entities may not depend on Session, Combat, or Campaign. Blueprint: “Controllers become standalone types that receive snapshots and catalogs; they do not hold `GameShell`.” Session step 9 “only removes the nest after Entities has extracted the controller body.”  
**Assumption (least invasive):** Entities step 5 creates standalone `CharGenSession`, `LoadoutSession`, `ProgressionSession` that hold only Entities state and receive snapshots, catalogs, seed, and RNG callbacks. The three current nested controller files stay Entities-owned thin adapters that still hold `GameShell` and forward, so `GameShell.cs` (Session-owned) is not edited in step 5. Adapter methods keep every current side effect, message string, and exception swallow. Session step 9 deletes the nest and the adapters. Standalone session types never reference `GameShell`, `BattleController`, `Downtime`, or `Campaign`. Glue that needs those systems stays in the adapters until step 9, then in Session.

**OBQ-07. Chargen omen package draws the Shell stream.**  
`CharGenController.RollOmenPackage` calls `_host._rng.Next(1, 6)`, `Next(1, 11)`, `Next(1, 101)` (`CharGenController.cs:165-168`). That stream is Rng `Shell`, owned at runtime by Session.  
**Assumption:** `CharGenSession.RollOmenPackage` takes a callback `Func<int, int, int> nextExclusive` (or the current `IShellRandom`-shaped `Next(minInclusive, maxExclusive)`), and the adapter passes `_host._rng.Next`. Draw count and exclusive maxima stay identical. Entities does not construct a Shell stream.

**OBQ-08. `ResolveAssistedTest` takes `object? qualifiedAssistants`.**  
Blueprint §0.4 forbids untyped bags as public API for new code. The current public signature is `Party.ResolveAssistedTest(int leadTarget, int roll, object? qualifiedAssistants = null, int modifier = 0)` (`Party.cs:486`).  
**Assumption:** the existing signature stays, including the `object?` parameter and the current counting rules in §8. No new public overload is required for the port.

**OBQ-09. View DTOs `CharGenView`, `LoadoutView`, `SpendXpView`, `ShellOption`, `ShellPartyRow`.**  
Blueprint cycle-break puts view DTOs in Catalog contracts. Controllers currently fill those types.  
**Assumption:** session/adapter view builders keep writing the same DTO types and field values. Entities does not redefine the DTOs.

**OBQ-10. `Equipment.UseConsumableGear` takes `IRng rng` and ignores it.**  
`Equipment.cs:154-156` discards the argument. Loadout still constructs `new ShellRng(_host._rng)` and passes it (`LoadoutController.cs:139`).  
**Assumption:** the parameter stays, still unused, still zero draws.

**OBQ-11. `ProgressionController` display helpers live on `GameShell`.**  
`CharacteristicDisplayName` is `GameShell` internal (`GameShell.cs:1229-1241`). Spend-XP labels use it.  
**Assumption:** adapters keep calling `GameShell.CharacteristicDisplayName`. Standalone `ProgressionSession` returns ids; the adapter applies the same display strings. The mapping in §8 is locked.

**OBQ-12. Catalog `GameData` keys chargen does not load.**  
`CharGen` loads `chargen.json` on its own today (`CharGen.cs:23-24`). `Bestiary` loads `bestiary.json` on its own (`Bestiary.cs:91-92`).  
**Assumption:** after Catalog extraction, facades still resolve a missing path the same way (`DefaultDataDir` walk). Behaviour of a successful load stays identical.

---

## 2. Data structures

All types below keep current public names. Mutability is current mutability: snapshots and roster objects are mutable POCOs; result records are immutable.

### 2.1 Exceptions

```csharp
public sealed class PartyException : InvalidOperationException
{
    public string Code { get; }
    public PartyException(string code, string message);
}

public sealed class CharGenException : InvalidOperationException
{
    public string Code { get; }
    public CharGenException(string code, string message);
}

public sealed class BestiaryException : InvalidOperationException
{
    public string Code { get; }
    public BestiaryException(string code, string message);
}
```

`SaveLoadException` remains the hydrate failure type (OBQ-04). `ShellRuleException` remains the chargen-incomplete / unknown-member type used by controllers (`ShellRuleException.cs`). `KeyNotFoundException` remains the unknown-item / unknown-catalog-id type from `GameData.ById` and `Equipment.AddToInventory`.

### 2.2 `DamageOutcome` (immutable record)

| Field | Type | Meaning |
|---|---|---|
| `WoundsLost` | `int` | Wounds removed this hit |
| `CriticalGained` | `int` | Critical-pool points added this hit |
| `CriticalDamage` | `int` | Pool value after the hit |
| `Incapacitated` | `bool` | Post-hit `Incapacitated` |
| `Dead` | `bool` | Post-hit `Dead` |

### 2.3 `MemberSnapshot` (mutable class; Catalog field bag + Entities behaviour)

Ownership: one snapshot is owned by the `PartyMember` that holds it, or by a chargen result, or by a caller. Collections are live mutable references. Callers that need isolation copy.

Default field values (must stay):

| Field | Type | Default |
|---|---|---|
| `Name` | `string` | `""` |
| `HomeworldId` | `string` | `""` |
| `CareerId` | `string` | `""` |
| `Characteristics` | `Dictionary<string, int>` | empty |
| `Skills` | `Dictionary<string, int>` | empty |
| `Talents` | `List<string>` | empty |
| `Traits` | `List<string>` | empty |
| `Gear` | `List<string>` | empty |
| `MaxWounds` | `int` | `1` |
| `Wounds` | `int` | `1` |
| `CriticalDamage` | `int` | `0` |
| `MaxCriticalDamage` | `int` | `10` |
| `Corruption` | `int` | `0` |
| `Fracture` | `int` | `0` |
| `Xp` | `int` | `0` |
| `ArmourRating` | `int` | `0` |
| `ArmourByLocation` | `Dictionary<string, int>` | empty |
| `Psychic` | `bool` | `false` |
| `XpTotal` | `int` | `0` |
| `XpSpent` | `int` | `0` |
| `CareerRank` | `int` | `1` |
| `CareerRankTitle` | `string` | `""` |
| `Blights` | `List<string>` | empty |
| `Disorders` | `List<Dictionary<string, object?>>` | empty |
| `LostToHollow` | `bool` | `false` |
| `MindShattered` | `bool` | `false` |
| `ChannelRating` | `int` | `0` |
| `KnownPowers` | `List<string>` | empty |
| `SustainedPowers` | `List<string>` | empty |
| `SparksMax` | `int` | `2` |
| `SparksCurrent` | `int` | `2` |
| `Fatigue` | `int` | `0` |
| `Conditions` | `Dictionary<string, int>` | empty |
| `Inventory` | `List<string>` | empty |
| `EquippedArmour` | `List<string>` | empty |
| `EquippedGear` | `List<string>` | empty |
| `EquippedWeapon` | `string` | `""` |
| `ConsumableUses` | `Dictionary<string, int>` | empty |
| `Crowns` | `int` | `0` |
| `Sway` | `int` | `25` |
| `CharacteristicAdvances` | `Dictionary<string, int>` | empty |
| `SkillAdvances` | `Dictionary<string, int>` | empty |
| `SkillTiers` | `Dictionary<string, int>` | empty |
| `TalentCounts` | `Dictionary<string, int>` | empty |

Computed (get-only):

- `XpAvailable => Math.Max(0, XpTotal - XpSpent)`
- `Dead => CriticalDamage >= MaxCriticalDamage`
- `Incapacitated => Wounds <= 0 || Dead`
- `LightlyWounded => !Incapacitated && Wounds < MaxWounds && CriticalDamage < 5`

`Bonus(string characteristicId)` returns `Dice.CharacteristicBonus(Characteristics[characteristicId])`. Missing key throws `KeyNotFoundException`. Characteristic `< 1` throws `ArgumentOutOfRangeException` from Rules.

`TakeDamage(int amount)` mutates `Wounds` and `CriticalDamage` only. It does not apply talents, Last Wick, armour, or injury tables.

### 2.4 `PartyMember` (mutable)

| Field | Type | Default |
|---|---|---|
| `Id` | `string` | `""` |
| `Name` | `string` | `""` |
| `Role` | `string` | `"acolyte"` |
| `FormationSlot` | `string` | `"mid"` |
| `Active` | `bool` | `true` |
| `Snapshot` | `MemberSnapshot` | `new()` |

### 2.5 `RetinueParty` (mutable)

| Field | Type | Default |
|---|---|---|
| `MaxSize` | `int` | `Party.DefaultPartySize` (`4`) |
| `Members` | `List<PartyMember>` | empty |
| `LeaderId` | `string?` | `null` |
| `Seals` | `int` | `0` |
| `SharedStash` | `List<string>` | empty |
| `Notes` | `string` | `""` |
| `Flags` | `List<string>` | empty |

`MemberById` returns the first member whose `Id` equals the argument, else `null`. `IndexOf` returns `-1` when missing.

### 2.6 Assist / group results (immutable records)

`AssistTestResult`: `Roll`, `Target`, `Success`, `CriticalSuccess`, `CriticalFailure`, `DegreesOfSuccess`, `DegreesOfFailure`, `LeadTarget`, `Modifier`, `AssistBonus`, `AssistantsCounted`.

`GroupMemberOutcome`: `Index`, `Roll`, `Target`, `Success`, `CriticalSuccess`, `CriticalFailure`, `DegreesOfSuccess`, `DegreesOfFailure`.

`GroupTestResult`: `Success`, `PassCount`, `RequiredCount`, `MemberCount`, `NetDegrees`, `Modifier`, `Members` (`IReadOnlyList<GroupMemberOutcome>`).

### 2.7 Equipment results (immutable records)

`ArmourEquipResult`: `Ok`, `Reason` (`string?`), `ArmourId`, `Location` (`string?`), `BlockingId` (`string?`), `EquippedArmour`, `LocationArmour`.

`EncumbranceResult`: `TotalWeightKg` (`double`), `CarryLimitKg` (`double`), `Overencumbered`, `AgilityPenalty`, `MovementPenalty`, `Items`.

`ConsumableUseResult`: `Ok`, `Reason` (`string?`), `GearId`, `Uses`, `Healed`, `Wounds`, `ClearedConditions`, `Fatigue`, `Conditions`.

### 2.8 Progression results (immutable records)

`AdvanceCheck`: `Ok`, `Reason`, optional `Cost`, `Aptitude`, `Tier`, `Bonus`, `NextTier`, `TierName`, `Talent`, `Repeatable`.

`CareerRankInfo`: `Rank`, `Title`, `XpMin`, `XpMax` (`int?`), `XpTotal`.

### 2.9 Chargen types

`CharGenCatalog`: immutable wrapper; `Root` is a cloned `JsonElement`.

`CharGenResult`: mutable; `Member` (`MemberSnapshot`), `Summary` (`Dictionary<string, object?>`).

Chargen draft (session-private, currently nested `CharGenDraft`):

| Field | Type | Default |
|---|---|---|
| `Step` | `int` | `0` |
| `Name` | `string` | `""` (reset uses Catalog `ShellContent.DefaultLeadName`) |
| `HomeworldId` | `string?` | `null` |
| `BackgroundId` | `string?` | `null` |
| `CareerId` | `string?` | `null` |
| `StatMode` | `string` | `"rolled"` |
| `SkillChoice` | `string?` | `null` |
| `TalentChoice` | `string?` | `null` |
| `Characteristics` | `Dictionary<string, int>` | empty |
| `PointBuy` | `Dictionary<string, int>` | empty |
| `WoundsRoll` | `int?` | `null` |
| `SparksRoll` | `int?` | `null` |
| `OmenRoll` | `int?` | `null` |
| `OmenPackageRolled` | `bool` | `false` |
| `LoadoutId` | `string?` | `null` |
| `RollSeed` | `int?` | `null` |

Recruit list: `List<CharGenResult>`, owned by the chargen session.

### 2.10 Bestiary types

`AdversaryWeapon` (mutable): `Name`, `Damage`, `Penetration`, `DamageType`, `RangeBand`, `Traits`.

`AdversaryTemplate` (mutable): `Id`, `Name`, `Faction`, `ThreatTier`, `ThreatRating`, `Characteristics`, `Wounds`, `ArmourByLocation`, `Weapons`, `FearRating`, `SwarmMagnitude` (`int?`), `Traits`, `AiRole`, `LootTags`, `Description`.

`AdversaryInstance` (mutable): `InstanceId`, `TemplateId`, `Name`, `Faction`, `ThreatTier`, `ThreatRating`, `Characteristics`, `MaxWounds`, `CurrentWounds`, `ArmourByLocation`, `Weapons`, `FearRating`, `StartingMagnitude` (`int?`), `CurrentMagnitude` (`int?`), `Fatigue` default `0`, `Broken` default `false`, `AiRole`, `Traits`, `LootTags`.

`BestiaryCatalog`: `Root`, `Adversaries`, and the string lists copied from JSON at construct: `FactionIds`, `ThreatTiers`, `AiRoles`, `CharacteristicIds`, `ArmourLocations`, `DamageTypes`, `RangeBands`, `DistanceBands`.

`EncounterEvaluation`: `TotalThreat`, `BudgetRatio` (`double`), `BudgetRatioMilli`, `DifficultyBand`, `MaxFearRating`, `RoleCounts`, `HasSwarm`, `StandardBudget`.

`BuiltEncounter`: `Faction`, `Budget`, `Seed`, `AdversaryIds`, `TotalThreat`, `RemainingBudget`.

`SwarmDamageResult`: `Magnitude`, `MagnitudeLost`, `SizeTier`, `BonusDamage`, `HealthPercent`, `Broken`, `Dispersed`.

### 2.11 Session state (standalone after extraction)

`CharGenSession` owns: draft, recruit list. Does not own party, campaign, or screen.

`LoadoutSession` owns: selected member id (default `""`), return-screen token stored as the current `ShellScreen` value the adapter supplies. Does not own party.

`ProgressionSession` owns: selected member id (default `""`), return-screen token.

Return-screen tokens are opaque to Entities except that closing Loadout / SpendXp while the stored return equals the current overlay screen falls back to Hub, matching current controller code.

### 2.12 Dictionary payloads

Several current APIs return `Dictionary<string, object?>` or `Dictionary<string, object>`. Those shapes are part of the public contract. Key names, value types, and insertion of optional keys stay as in §8. No `dynamic`.

---

## 3. State machines

### 3.1 Member vitality

Derived from wounds and critical pool. Not stored as an enum.

```mermaid
stateDiagram-v2
    [*] --> Fit: Wounds == MaxWounds and CriticalDamage == 0 and not Dead
    Fit --> LightlyWounded: 0 < Wounds < MaxWounds and CriticalDamage < 5
    Fit --> Incapacitated: Wounds <= 0 and CriticalDamage < MaxCriticalDamage
    LightlyWounded --> Fit: heal to MaxWounds while CriticalDamage < 5
    LightlyWounded --> Incapacitated: Wounds <= 0 and not Dead
    LightlyWounded --> Dead: CriticalDamage >= MaxCriticalDamage
    Incapacitated --> Dead: CriticalDamage >= MaxCriticalDamage
    Incapacitated --> LightlyWounded: Wounds > 0 and Wounds < MaxWounds and CriticalDamage < 5 and not Dead
    Dead --> [*]
```

| State | Guard | Terminal |
|---|---|---|
| Fit | `!Incapacitated && Wounds == MaxWounds` (CriticalDamage may be `>= 5`; then `LightlyWounded` is false) | no |
| LightlyWounded | `!Incapacitated && Wounds < MaxWounds && CriticalDamage < 5` | no |
| Wounded-not-light | `!Incapacitated && Wounds < MaxWounds && CriticalDamage >= 5` | no |
| Incapacitated | `Wounds <= 0 \|\| Dead` | no |
| Dead | `CriticalDamage >= MaxCriticalDamage` | yes for heal-consumable (`cannot heal the dead`); Session wipe recovery also keeps Dead (B18, Session-owned) |

Events: `TakeDamage`, rest heal, consumable heal, external wound writes from Combat/Session. `TakeDamage` with `amount <= 0` is a no-op.

`LightlyWounded` uses hardcoded `CriticalDamage < 5` (`Party.cs:69`). `combat.severe_threshold` is unread (B22).

### 3.2 Chargen wizard

Nine named steps. Step index `0..8`.

```mermaid
stateDiagram-v2
    [*] --> Name
    Name --> Homeworld: Advance and name non-blank
    Homeworld --> Background: Advance and HomeworldId set
    Background --> Career: Advance and BackgroundId set
    Career --> Characteristics: Advance and CareerId set
    Characteristics --> SkillTalent: Advance and (rolled or point-buy remaining 0)
    SkillTalent --> Omen: Advance and skill and talent chosen
    Omen --> Equipment: Advance (omen package may auto-roll)
    Equipment --> Retinue: Advance and LoadoutId set; CommitRecruit
    Retinue --> Equipment: Back and recruits.Count > 0
    Equipment --> Omen: Back
    Name --> Retinue: Back at step 0 and recruits.Count > 0
    Retinue --> [*]: FinishCharGen success
```

| Step | Name | Advance guard | Auto action on Advance |
|---|---|---|---|
| 0 | Name | `Name` non-whitespace | none |
| 1 | Homeworld | `HomeworldId` set | none |
| 2 | Background | `BackgroundId` set | none |
| 3 | Career | `CareerId` set | none |
| 4 | Characteristics | `StatMode == "rolled"` **or** point-buy remaining `== 0` | if rolled and `Characteristics` empty, `RollCharacteristics` |
| 5 | Skill and Talent | both choices set | none |
| 6 | Omen | always true | if `OmenRoll` is null, `RollOmenPackage` |
| 7 | Starting Equipment | `LoadoutId` non-whitespace | `CommitRecruit`, then step becomes 8 |
| 8 | Retinue | `recruits.Count > 0` | `FinishCharGen` is a separate command |

| Event | Guard | Effect |
|---|---|---|
| `SetCharGenName` | none | trim; null becomes `""`; clear `LastError` |
| `SelectHomeworld` / `SelectCareer` / `SelectSkill` / `SelectTalent` / `SelectLoadout` | none | store id; clear `LastError` |
| `SelectBackground` | none | store id; clear skill and talent choices; clear `LastError` |
| `SetStatMode` | none | `"point_buy"` or else `"rolled"`; if point-buy and map empty, `ResetPointBuy` |
| `RollCharacteristics` | `HomeworldId` set; else fail `"choose a homeworld first"` | `RollSeed = Seed + recruits.Count + Step`; roll; force `StatMode = "rolled"`; message `"Characteristics rolled."` |
| `SetPointBuy` | id in the nine characteristic ids; else fail `"unknown characteristic"` | clamp points to `0..15`; set point-buy mode; if homeworld set and remaining 0, allocate |
| `RollOmenPackage` | `OmenPackageRolled == false`; else fail `"Wounds, Lantern-Sparks, and omen can each be rolled only once."` | three Shell draws; set flag |
| `AdvanceCharGen` | `CanAdvance`; else fail `"complete this step first"` | see table |
| `BackCharGen` | see diagram | no `LastError` clear |
| `AddCompanion` | always fails | messages in §8 |
| `FinishCharGen` | campaign is null and screen is CharGen; else fail `"character creation is already finished"` | commit if needed; build party; field issue; campaign start (adapter/Session) |

Terminal success: `FinishCharGen` returns true, screen Case, message `"The Emberreach Arc opens in the Magister's Study."`  
Terminal fail: returns false; `LastError` set; draft/recruits unchanged except rolls that already happened.

`CanFinish` on the view is `recruits.Count > 0`. Finish may still commit a step-7 draft.

### 3.3 Loadout overlay

```mermaid
stateDiagram-v2
    [*] --> Closed
    Closed --> Open: OpenLoadout and Party != null
    Closed --> Closed: OpenLoadout and Party == null; Fail "no retinue"
    Open --> Open: select member / equip / use
    Open --> Closed: CloseLoadout
```

| Event | Guard | Fail string / reason |
|---|---|---|
| Open | `Party != null` | `"no retinue"` |
| Build view | `Party != null` | `ShellRuleException("no_retinue", "no retinue")` |
| Equip weapon | member exists; weapon in Inventory or Gear; catalog hit; `Encounter == null` | `"that weapon is not in inventory"` / `"unknown weapon"` / `"cannot change weapons or armour during a battle"` |
| Equip armour | catalog hit; owned; `Encounter == null`; `Equipment.EquipArmour` Ok | `"unknown armour"` / `"that armour is not in inventory"` / battle string / `result.Reason` |
| Use consumable | catalog hit; `UseConsumableGear` Ok | `"unknown gear"` / `result.Reason` |
| Close | none | restore return screen; if return was Loadout, Hub |

Encounter check uses Session/Combat `Encounter`; the adapter performs that guard (OBQ-06).

### 3.4 Spend Experience overlay

```mermaid
stateDiagram-v2
    [*] --> Closed
    Closed --> Open: OpenSpendXp and CampaignState != null
    Closed --> Closed: CampaignState == null; Fail "no campaign"
    Open --> Open: BuyAdvance
    Open --> Closed: CloseSpendXp
```

| Event | Guard | Fail |
|---|---|---|
| Open | campaign present | `"no campaign"` |
| Build view | introduced members non-empty | `ShellRuleException("no_retinue", "no retinue")` |
| Buy | `Downtime.SpendMemberXp` succeeds | `DowntimeException` / `ShellRuleException` message copied to `LastError` |
| Close | none | if return was SpendXp, Hub |

Member list is introduced members only (`IsIntroducedMember`). If selected id is missing, pick the first introduced member.

### 3.5 Swarm instance

```mermaid
stateDiagram-v2
    [*] --> Active: SpawnAdversary copies SwarmMagnitude
    Active --> Broken: CurrentMagnitude <= starting * broken_percent / 100
    Active --> Dispersed: CurrentMagnitude <= 0
    Broken --> Dispersed: CurrentMagnitude <= 0
    Dispersed --> [*]
```

| Event | Guard | Effect |
|---|---|---|
| `ApplySwarmDamage` | instance is swarm; `rawDamage >= 0` | subtract loss; maybe blast extra; set Broken; if dispersed set Broken and `CurrentWounds = 0` |
| `ChooseTacticalIntent` | valid distance band; `alliesAlive >= 0` | fallback intent if wounds `<= 0`, swarm magnitude `<= 0`, Broken, or health percent `<= low_health_percent` |

Non-swarm `ApplySwarmDamage` throws `BestiaryException("not_swarm", ...)`.

### 3.6 Consumable uses

```mermaid
stateDiagram-v2
    [*] --> Unused: AddToInventory or chargen seeds uses
    Unused --> Remaining: UseConsumableGear success and uses > 0
    Remaining --> Remaining: further success and uses > 0
    Remaining --> Removed: uses reach 0; item stripped from Inventory, Gear, EquippedGear, ConsumableUses
    Unused --> Removed: first use consumes last charge
```

Failed use does not decrement. Loadout adapter snapshots state before use and restores on failure (`LoadoutController.cs:136-144`, `:251-263`).

---

## 4. Invariants

Tests cite these ids.

**Entities-INV-01.** `MemberSnapshot.Dead` is true iff `CriticalDamage >= MaxCriticalDamage`.  
**Entities-INV-02.** `MemberSnapshot.Incapacitated` is true iff `Wounds <= 0 || Dead`.  
**Entities-INV-03.** `LightlyWounded` is true iff `!Incapacitated && Wounds < MaxWounds && CriticalDamage < 5`. The threshold `5` is hardcoded.  
**Entities-INV-04.** `XpAvailable == Math.Max(0, XpTotal - XpSpent)`.  
**Entities-INV-05.** `TakeDamage(amount)` with `amount <= 0` returns zeros for lost/gained, leaves `Wounds` and `CriticalDamage` unchanged, and reports current `Incapacitated` / `Dead`.  
**Entities-INV-06.** `TakeDamage(amount)` with `amount > 0` sets `WoundsLost = Min(amount, Max(Wounds, 0))`, `Wounds = Max(0, Wounds - WoundsLost)`, `CriticalGained = Min(amount - WoundsLost, Max(MaxCriticalDamage - CriticalDamage, 0))`, then adds `CriticalGained` to `CriticalDamage`. Overflow past the cap is discarded.  
**Entities-INV-07.** `TakeDamage` never writes talents, Last Wick, armour, or injury tables.  
**Entities-INV-08.** After `FromDict`, `CriticalDamage` is clamped to `[0, Max(MaxCriticalDamage, 0)]`.  
**Entities-INV-09.** After `FromDict`, `Fatigue` is `>= 0`.  
**Entities-INV-10.** Characteristic hydrate maps legacy `ws`/`bs`/`fel` to `mel`/`mrk`/`prs`; if both legacy and current keys exist, the current key wins.  
**Entities-INV-11.** Homeworld hydrate and chargen lookup map `feral_world` → `bracken_world` and `voidborn` → `shipborn`.  
**Entities-INV-12.** `ToDict` omits `characteristic_advances`, `skill_advances`, `skill_tiers`, `talent_counts`, `armour_by_location`, `consumable_uses` when the corresponding collection is empty, and omits `equipped_weapon` when null or empty.  
**Entities-INV-13.** `ToDict` always writes the keys listed in `Party.cs:89-128`, including empty collections.  
**Entities-INV-14.** `Party.NewParty` accepts `maxSize` in `1..6` and `seals >= 0`; otherwise `PartyException` with `invalid_max_size` or `invalid_seals`.  
**Entities-INV-15.** Roster member ids are unique and non-empty. `AddMember` throws `invalid_member`, `duplicate_member`, or `party_full` as today.  
**Entities-INV-16.** Formation slots are exactly `front`, `mid`, `rear`.  
**Entities-INV-17.** First added member becomes leader when `LeaderId` is null or empty. Removing the leader assigns `Members[0].Id` or `null`.  
**Entities-INV-18.** `FromDict` on a party with a missing leader id, or a null leader and a non-empty roster, sets leader to `Members[0].Id`. Seals hydrate as `Max(0, seals)`.  
**Entities-INV-19.** Assist counted assistants = `Min(2, count)`; bonus = `Min(20, counted * 10)`.  
**Entities-INV-20.** Group test `RequiredCount == Ceiling(memberCount / 2.0)`; `Success` iff `PassCount >= RequiredCount`.  
**Entities-INV-21.** Rest skips `Active == false` members. Short rest: `Fatigue = Max(0, Fatigue - 1)`. Long rest: `Fatigue = 0`, refill `SparksCurrent = SparksMax`, and heal lightly wounded members by 1, or by 2 when tending.  
**Entities-INV-22.** Tending is true when the argument is true **or** party `Flags` contains `"tending_success"`.  
**Entities-INV-23.** Long rest does not heal a member who is not `LightlyWounded`, including `CriticalDamage >= 5`.  
**Entities-INV-24.** `Equipment.HitLocations` is `head, right_arm, left_arm, body, right_leg, left_leg`.  
**Entities-INV-25.** `SyncCharacterArmour` writes every computed location into `ArmourByLocation` and sets `ArmourRating` to body AP (`0` if missing).  
**Entities-INV-26.** Armour equip fails with `not_owned`, `already_equipped`, or `location_overlap` without mutating equipped lists, except overlap returns current lists. Success appends the id and adds it to Inventory if missing.  
**Entities-INV-27.** Two pieces may share a location only when both are `stackable`.  
**Entities-INV-28.** Encumbrance weight is the distinct union of Inventory, EquippedArmour, and EquippedGear, rounded to 3 decimals. Overencumbered iff total `>` carry limit.  
**Entities-INV-29.** Carry limit uses `Bonus("str") + Bonus("tgh")` against `gear.encumbrance.carry_kg_by_bonus_sum`, clamping to the lowest or highest key when out of range.  
**Entities-INV-30.** `AddToInventory` throws `KeyNotFoundException` with message `unknown item: '{id}'` when the id is in neither armour nor gear catalogs. Duplicate inventory ids are not added twice.  
**Entities-INV-31.** Consumable use ignores `IRng` and draws nothing.  
**Entities-INV-32.** Healing consumable fails with `"cannot heal the dead"` when `Dead`, and `"already at full wounds"` when `Wounds >= MaxWounds` and the item does not clear a condition the member actually has.  
**Entities-INV-33.** Chargen characteristic ids are exactly `mel, mrk, str, tgh, agil, int, per, wp, prs`.  
**Entities-INV-34.** Rolled characteristics need `rolled_dice_count * 9` d10 faces. Each face is `1..10`.  
**Entities-INV-35.** Point-buy spends exactly `point_buy_free_points`; each allocation is `0..point_buy_max_per_stat`.  
**Entities-INV-36.** Chargen wounds = `Max(wounds_min, wounds_base + woundsRoll + omen wounds_delta)`. Chargen does not read `combat.starting_wounds` (B23).  
**Entities-INV-37.** Chargen sparks = `Max(0, sparks_base + (sparksRoll >= sparks_threshold ? 1 : 0) + omen sparks_delta)`.  
**Entities-INV-38.** `GenerateRandomAcolyte` seed mix is `((uint)seed & mask) XOR Fnv1a32(name)`. `RollCharacteristics` seed mix is `(uint)seed & mask` with **no** FNV.  
**Entities-INV-39.** Omen package may be rolled once per draft. A second call fails and does not draw.  
**Entities-INV-40.** Characteristic buy play path adds `progression.characteristic_advance.bonus_per_advance` (currently 5). Legacy `AdvanceCharacteristic` adds 10 (B13).  
**Entities-INV-41.** Legacy skill advance adds 10 to the skill bonus. Play-path skill buy sets tier 1 with bonus 0 if missing, else adds 10.  
**Entities-INV-42.** `Progression.SpendSparks` decrements `SparksCurrent` by 1 when `> 0`, else returns false. It does not call Rules `Sparks.SpendSparks` (B27).  
**Entities-INV-43.** `GainCorruption` / `GainFracture` reject negative amounts, cap at 100, and return thresholds in `{10,20,30,40,50,60,70,80,90,100}` that the old value was below and the new value reached.  
**Entities-INV-44.** `GetCareerRank` rejects `xpTotal < 0`. Without data, bands are 1:0-499, 2:500-999, 3:1000-1999, 4:2000-2999, 5:3000-5999, 6:6000-7999, 7:8000-9999, 8:10000+. Title fallback is `$"Rank {rank}"`.  
**Entities-INV-45.** Bestiary catalog has 20 adversaries, 5 per faction. Armour locations in bestiary JSON order are `head, body, left_arm, right_arm, left_leg, right_leg`.  
**Entities-INV-46.** `BuildEncounter` sorts the faction pool by id ordinal, seeds with the budget mix in §7, and picks with replacement from eligible templates (`ThreatRating <= remaining`) until budget, pool, or 64 iterations stop it.  
**Entities-INV-47.** `SpawnAdversary` copies template values; `CurrentWounds = MaxWounds = template.Wounds`; swarm current = starting = template magnitude; `Fatigue = 0`; `Broken = false`.  
**Entities-INV-48.** Swarm blast/flame loss is `raw + raw/2`, and if `raw > 0` and integer half is 0, loss becomes `raw + 1`.  
**Entities-INV-49.** Dispersed swarm sets `Broken = true` and `CurrentWounds = 0`.  
**Entities-INV-50.** Controller / adapter player-facing strings listed in §8 stay exact.  
**Entities-INV-51.** Chargen finish seals = `Max(1, sum of recruit starting_seals)`.  
**Entities-INV-52.** Recruit member id is `{slug}_{index+1}` where slug is lowercase name with non-alphanumerics replaced by `_`, trimmed of `_`, or `"acolyte"` if empty.  
**Entities-INV-53.** Field issue runs only when the snapshot has no resolvable weapon **or** `EquippedArmour` is empty. It then ensures `enforcer_rifle`, `combat_stick`, `padded_hab_vest`, `field_apothecary_kit` on Inventory and Gear; sets weapon to `enforcer_rifle` if empty; adds vest if no armour; sets `ArmourRating = 2` if `<= 0`; sets body AP 2 if missing; sets kit uses 3 if missing.  
**Entities-INV-54.** Loadout cannot change weapon or armour while an encounter is non-null. Consumable use is allowed and syncs battle wounds before and after.  
**Entities-INV-55.** Entities Core files do not reference Godot.  
**Entities-INV-56.** After rewrite, every Entities-owned `.cs` file is ≤ 400 physical lines.  
**Entities-INV-57.** `Party.AssistBonusPer == 10`, `AssistCap == 2`, `AssistBonusMax == 20`.  
**Entities-INV-58.** `EnsureProgressionState` infers skill tier 3 if bonus `>= 20`, 2 if `>= 10`, 1 if present or bonus `> 0`, else 0.  
**Entities-INV-59.** `BuyTalent` applies `max_wounds` effects to both `MaxWounds` and `Wounds`, and applies `skill_bonus` then re-infers tiers. Starting-talent application is Rules `TalentRules.ApplyStartingTalentEffects` and skips a talent whose `TalentCounts` already has the id.  
**Entities-INV-60.** `TransferStashItem` removes the first matching id from the source list only. Null/empty/`"stash"` source or destination holder means shared stash, except destination `null` throws `invalid_holder`.

---

## 5. Public API header

Namespaces: current public types remain in `VesperInquest.Core`. New session types may live in `VesperInquest.Core.Entities` with facades as needed.

Preconditions that fail throw unless a method is documented to return a failure record or `false`.

### 5.1 `MemberSnapshot`

```csharp
public int Bonus(string characteristicId);
```
- Pre: `characteristicId` present in `Characteristics`.  
- Post: returns Rules characteristic bonus.  
- Errors: `KeyNotFoundException`; `ArgumentOutOfRangeException` if value `< 1`.

```csharp
public DamageOutcome TakeDamage(int amount);
```
- Pre: none.  
- Post: INV-05 / INV-06 / INV-07.  
- Errors: none.

```csharp
public Dictionary<string, object?> ToDict();
public static MemberSnapshot FromDict(IDictionary<string, object?>? payload);
```
- Pre: none. Null payload hydrates as empty.  
- Post: §8 serialize rules.  
- Errors: `SaveLoadException` `invalid_save` on bad ints/bools.

### 5.2 `PartyMember` / `RetinueParty`

```csharp
public Dictionary<string, object?> ToDict();
public static PartyMember FromDict(IDictionary<string, object?> payload);
public static RetinueParty FromDict(IDictionary<string, object?>? payload);
public PartyMember? MemberById(string memberId);
public int IndexOf(string memberId);
```
- `PartyMember.FromDict` snapshot source order: `snapshot` dict, else `character` dict, else the payload itself if it contains `homeworld_id`, else empty. Empty name copies snapshot name and vice versa. Missing/empty role → `"acolyte"`. Missing/empty slot → `"mid"`. `Active` is true unless the key is present and false.

### 5.3 `Party`

```csharp
public static readonly string[] FormationSlots; // front, mid, rear
public const int MinPartySize = 1;
public const int MaxPartySize = 6;
public const int DefaultPartySize = 4;
public const int AssistBonusPer = 10;
public const int AssistCap = 2;
public const int AssistBonusMax = 20;

public static RetinueParty NewParty(int maxSize = DefaultPartySize, int seals = 0, string notes = "");
public static Dictionary<string, object?> AddMember(RetinueParty party, PartyMember member, string? formationSlot = null);
public static Dictionary<string, object?> RemoveMember(RetinueParty party, string memberId);
public static Dictionary<string, object?> SetLeader(RetinueParty party, string memberId);
public static Dictionary<string, object?> SetFormation(RetinueParty party, string memberId, string formationSlot);
public static Dictionary<string, object?> SwapOrder(RetinueParty party, int indexA, int indexB);
public static Dictionary<string, object?> AddSeals(RetinueParty party, int amount);
public static Dictionary<string, object?> SpendSeals(RetinueParty party, int amount);
public static Dictionary<string, object?> TransferStashItem(RetinueParty party, string itemId, string? fromHolder = "stash", string? toHolder = null);
public static AssistTestResult ResolveAssistedTest(int leadTarget, int roll, object? qualifiedAssistants = null, int modifier = 0);
public static GroupTestResult ResolveGroupTest(IReadOnlyList<int> memberTargets, IReadOnlyList<int> rolls, int modifier = 0);
public static Dictionary<string, object?> ApplyRest(RetinueParty party, string kind, bool tendingSuccess = false);
```

Errors (`PartyException.Code`):

| Method | Code | Message |
|---|---|---|
| `NewParty` | `invalid_max_size` | `max_size must be 1..6` |
| `NewParty` | `invalid_seals` | `seals must be >= 0` |
| slot | `invalid_formation` | `formation_slot must be one of front/mid/rear` |
| member lookup | `unknown_member` | `no party member {id}` |
| `AddMember` | `invalid_member` | `member id is required` |
| `AddMember` | `duplicate_member` | `member {id} is already on the roster` |
| `AddMember` | `party_full` | `party is full ({MaxSize})` |
| `SwapOrder` | `invalid_index` | `swap indices must be on the roster` |
| `AddSeals` | `invalid_seals` | `cannot add a negative seal amount` |
| `SpendSeals` | `invalid_seals` | `cannot spend a negative seal amount` |
| `SpendSeals` | `insufficient_seals` | `not enough seals` |
| `TransferStashItem` | `invalid_item` | `item id is required` |
| `TransferStashItem` | `invalid_holder` | `destination holder is required` |
| `TransferStashItem` | `missing_item` | `{itemId} is not held by {fromHolder ?? "stash"}` |
| `ResolveGroupTest` | `mismatched_rolls` | `each member needs a target and a roll` |
| `ResolveGroupTest` | `empty_group` | `group test needs at least one member` |
| `ApplyRest` | `invalid_rest` | `rest kind must be short or long` |

`ResolveAssistedTest` errors: Rules `ResolveTest` / `ArgumentOutOfRangeException` if roll not in `1..100`.

`AddMember` mutates the passed `member` (slot and names). Success dict keys: `ok`, `member_id`, `leader_id`, `size`.  
`RemoveMember` keys: `ok`, `removed_id`, `leader_id`, `leader_reassigned`, `size`.  
`notes ?? ""` on `NewParty`.

Assistant count rules: `null` → 0; `int n` → `Max(0, n)`; `IEnumerable<string>` → count; else `IEnumerable<object?>` → count; else 0. A bare `string` counts as 0.

### 5.4 `Equipment`

```csharp
public static readonly string[] HitLocations;
public static MemberSnapshot EnsureEquipmentState(MemberSnapshot character);
public static Dictionary<string, int> ComputeLocationArmour(MemberSnapshot character, GameData data);
public static ArmourEquipResult EquipArmour(MemberSnapshot character, string armourId, GameData data);
public static ArmourEquipResult UnequipArmour(MemberSnapshot character, string armourId, GameData data);
public static Dictionary<string, int> SyncCharacterArmour(MemberSnapshot character, GameData data);
public static EncumbranceResult ComputeEncumbrance(MemberSnapshot character, GameData data);
public static List<string> AddToInventory(MemberSnapshot character, string itemId, GameData data);
public static ConsumableUseResult UseConsumableGear(IRng rng, MemberSnapshot character, string gearId, GameData data);
```

- Unknown armour/gear id: `KeyNotFoundException` from `GameData.ById` (`unknown {kind}: '{id}'`).  
- Equip/unequip/use failures return `Ok = false` with `Reason` `not_owned` / `already_equipped` / `location_overlap` / `not_equipped` / `not_consumable` / `not_carried` / `no_uses` / `cannot heal the dead` / `already at full wounds`.  
- `EnsureEquipmentState` replaces null collections with empty and clamps `Crowns` to `>= 0`.  
- Locations come from `armour.locations` when that array exists, else `HitLocations`.  
- Unknown item weight is `0`.  
- Overencumbered penalties default `-10` agility and `1` movement when JSON keys are absent.  
- Consumable default uses: catalog `uses` if numeric, else `1` on add, else `0` on use lookup.  
- On success, uses decrement before effects. Heal: `Wounds = Min(MaxWounds, Max(Wounds, 0) + heal)`. Uses `<= 0` after the spend remove the item from Inventory, Gear, EquippedGear, and ConsumableUses.  
- `clears_fatigue` calls Rules `Conditions.RestFatigue(character, data)` with default amount (clears all fatigue).

### 5.5 `Progression`

```csharp
public static IReadOnlyList<int> CorruptionThresholds { get; }
public static IReadOnlyList<int> FractureThresholds { get; }
public static void EnsureProgressionState(MemberSnapshot character, GameData? data = null);
public static CareerRankInfo GetCareerRank(int xpTotal, string? careerId = null, GameData? data = null);
public static bool AdvanceCharacteristic(GameData data, MemberSnapshot character, string characteristicId);
public static bool AdvanceSkill(GameData data, MemberSnapshot character, string skillId);
public static void AwardXp(MemberSnapshot character, int amount, GameData? data = null);
public static AdvanceCheck CanBuyCharacteristicAdvance(MemberSnapshot character, string charId, GameData data);
public static bool BuyCharacteristicAdvance(MemberSnapshot character, string charId, GameData data);
public static AdvanceCheck CanBuySkillAdvance(MemberSnapshot character, string skillId, GameData data, int? tier = null);
public static bool BuySkillAdvance(MemberSnapshot character, string skillId, GameData data, int? tier = null);
public static AdvanceCheck CanBuyTalent(MemberSnapshot character, string talentId, GameData data);
public static bool BuyTalent(MemberSnapshot character, string talentId, GameData data);
public static Dictionary<string, object> ListAvailableAdvances(MemberSnapshot character, GameData data);
public static bool SpendSparks(MemberSnapshot character);
public static List<int> GainCorruption(MemberSnapshot character, int amount);
public static List<int> GainFracture(MemberSnapshot character, int amount);
```

- Legacy advances return `false` when no threshold remains or XP is insufficient; they do not throw. Unknown skill on `AdvanceSkill` throws `KeyNotFoundException`. Missing characteristic key on `AdvanceCharacteristic` throws `KeyNotFoundException` from the dictionary.  
- Buy APIs return `false` when `CanBuy*` is not Ok.  
- `AwardXp` throws `ArgumentOutOfRangeException` if `amount < 0`.  
- `GetCareerRank` throws `ArgumentOutOfRangeException` if `xpTotal < 0`.  
- Meter gain throws `ArgumentOutOfRangeException` if `amount < 0`.  
- `CanBuySkillAdvance` unknown skill returns `Ok = false` with reason `unknown skill: {id}` (does not throw).  
- Skill tiers must be bought in order when `tier` is supplied.  
- Talent lookup normalizes by lowercasing and stripping non-alphanumerics; id and name both match.  
- `Scheme(data, character.CareerId)` throws if the career scheme is missing (`KeyNotFoundException` / JSON).  
- `ListAvailableAdvances` values: career fields, xp fields, and three lists of row dicts with the keys in `Progression.cs:397-437`. Return type is `Dictionary<string, object>` (non-nullable values).

XP book sync (`SyncXpBooks`): if `XpTotal < Xp + XpSpent`, raise total; available = `Max(0, total - spent)`; if `Xp > available`, set `total = Xp + spent` and available = `Xp`; then write `XpTotal`, keep `XpSpent`, set `Xp = available`.

### 5.6 `CharGen`

```csharp
public static string DefaultDataDir();
public static CharGenCatalog LoadChargenData(string? path = null);
public static void ValidateChargenData(JsonElement payload);
public static uint Fnv1a32(string text, CharGenCatalog? data = null);
public static uint LcgNext(uint state, CharGenCatalog? data = null);
public static JsonElement LookupOmen(int omenRoll, CharGenCatalog? data = null);
internal static string NormalizeHomeworldId(string homeworldId);
public static Dictionary<string, object?> RollCharacteristics(
    CharGenCatalog data, string homeworldId, int? seed = null, IReadOnlyList<int>? dice = null,
    bool rerollLowest = false, IReadOnlyList<int>? rerollDice = null);
public static Dictionary<string, object?> AllocatePointBuy(
    CharGenCatalog data, IReadOnlyDictionary<string, int> allocations, string? homeworldId = null);
public static CharGenResult BuildCharacter(
    CharGenCatalog data, string name, string homeworldId, string backgroundId, string careerId, string statMode,
    IReadOnlyDictionary<string, int>? allocations = null, IReadOnlyList<int>? dice = null, int? seed = null,
    bool rerollLowest = false, IReadOnlyList<int>? rerollDice = null, string? talentChoice = null,
    string? skillChoice = null, int? woundsRoll = null, int? sparksRoll = null, int? omenRoll = null,
    string? loadoutId = null);
public static CharGenResult GenerateRandomAcolyte(CharGenCatalog data, string name, int seed);
```

`Fnv1a32` / `LcgNext` load the catalog if needed, then call Rng `Lcg` constants. They do not use JSON multipliers at runtime.

`CharGenException` codes include: `invalid_payload`, `invalid_characteristics`, `invalid_skills`, `invalid_talents`, `invalid_gear`, `duplicate_id`, `invalid_lcg`, `invalid_rules`, `invalid_starting_value`, `invalid_homeworlds`, `missing_id`, `missing_name`, `missing_description`, `invalid_skill`, `invalid_talent`, `invalid_traits`, `invalid_backgrounds`, `invalid_careers`, `invalid_omens`, `invalid_omen_ranges`, `unknown_homeworld`, `unknown_background`, `unknown_career`, `invalid_roll`, `invalid_dice`, `invalid_seed`, `invalid_allocation`, `invalid_points`, `invalid_characteristic`, `invalid_name`, `invalid_stat_mode`, `invalid_talent_choice`, `invalid_skill_choice`, `invalid_loadout`. Messages stay as in `CharGen.cs`.

`DefaultDataDir` throws `FileNotFoundException` with message `could not locate data/chargen.json from ` + base directory.

`BuildCharacter` requires explicit wounds/sparks/omen rolls. It does not draw RNG itself when those are supplied. Gear uniqueness preserves first-seen order. Field issue / starting loadout appends missing weapons, armour, gear. `field_apothecary_kit` seeds 3 uses; `field_dressing` seeds 1. `EquippedGear` starts as a copy of gear. `Sway` = `starting_sway`. `CareerRank` = `starting_rank`. `CareerRankTitle` = career `rank_1_title`. Background id is **not** stored on the snapshot; background name is appended as a trait.

Reroll lowest: lowest total; ties take the first characteristic id in catalog order. Replacement always uses the new total, even if higher.

Point-buy `homeworld_id` in the result is the raw argument (not normalized) (`CharGen.cs:509`). Characteristics still apply normalized homeworld mods when `homeworldId` is non-null.

### 5.7 `Bestiary`

```csharp
public static string DefaultDataDir();
public static BestiaryCatalog LoadBestiary(string? path = null);
public static BestiaryCatalog ValidateBestiary(JsonElement payload);
public static AdversaryTemplate GetAdversary(string adversaryId, BestiaryCatalog? bestiary = null);
public static List<AdversaryTemplate> FilterAdversaries(
    BestiaryCatalog? bestiary = null, string? faction = null, string? tier = null, string? aiRole = null, int? maxThreat = null);
public static int CalculateEncounterBudget(int partySize, int averageRank, string difficulty, BestiaryCatalog? bestiary = null);
public static EncounterEvaluation EvaluateEncounter(BestiaryCatalog bestiary, IReadOnlyList<string> adversaryIds, int partySize, int averageRank);
public static uint Fnv1a32(string text, BestiaryCatalog? bestiary = null);
public static uint LcgNext(uint state, BestiaryCatalog? bestiary = null);
public static BuiltEncounter BuildEncounter(BestiaryCatalog bestiary, string faction, int budget, int seed);
public static AdversaryInstance SpawnAdversary(AdversaryTemplate template, string instanceId);
public static SwarmDamageResult ApplySwarmDamage(AdversaryInstance instance, int rawDamage, bool isBlastOrFlame = false, BestiaryCatalog? bestiary = null);
public static string ChooseTacticalIntent(AdversaryInstance instance, string distanceBand, int alliesAlive, BestiaryCatalog? bestiary = null);
```

Null catalog arguments load from disk. `EvaluateEncounter` / `BuildEncounter` accept a non-null catalog parameter that is still replaced by `LoadBestiary()` when null (`bestiary ?? LoadBestiary()`).

Budget: `partySize * (base_per_member + rank_step * averageRank) * multiplier_hundredths / 100` (integer).  
Evaluation ratio milli: `standard <= 0 ? 0 : (total * ratio_scale) / standard`. `BudgetRatio = ratioMilli / (double)scale`. Difficulty band is the first band whose `max_ratio_milli >= ratioMilli`, else the last band.

`BestiaryException` codes include the validate codes in `Bestiary.cs` plus `unknown_adversary`, `invalid_party_size`, `invalid_rank`, `invalid_difficulty`, `invalid_faction`, `invalid_budget`, `invalid_template`, `invalid_instance`, `not_swarm`, `invalid_damage`, `invalid_distance`, `invalid_allies`, `invalid_role`.

Intent: controller with `alliesAlive <= 0` returns `controller_no_allies`. Dead / dispersed / broken / low health returns `fallback_intent`.

### 5.8 Standalone sessions (new; adapters keep current controller signatures)

```csharp
namespace VesperInquest.Core.Entities;

public sealed class CharGenSession
{
    public CharGenSession(CharGenCatalog chargen, GameData gameData, ShellContent shellContent);
    public void ResetForNewCampaign();
    public void PrepareQuickSkirmish(int seed);
    public CharGenView BuildView(Func<string, string, string> careerDisplayName, Func<string, string, string> skillLabel);
    public void SetCharGenName(string name);
    public void SelectHomeworld(string id);
    public void SelectBackground(string id);
    public void SelectCareer(string id);
    public void SetStatMode(string mode);
    public void SelectSkill(string id);
    public void SelectTalent(string id);
    public void SelectLoadout(string id);
    public bool RollCharacteristics(int seed, out string? error, out string? message);
    public void SetPointBuy(string characteristic, int points, out string? error);
    public bool RollOmenPackage(Func<int, int, int> nextExclusive, out string? error, out string? message);
    public bool Advance(int seed, Func<int, int, int> nextExclusive, out string? error, out string? message);
    public void Back();
    public bool TryCommitRecruit(int seed, Func<int, int, int> nextExclusive, out string? error, out string? message);
    public RetinueParty BuildParty();
    public IReadOnlyList<CharGenResult> Recruits { get; }
    public int StartingSeals { get; } // Max(1, sum starting_seals)
}

public sealed class LoadoutSession
{
    public string MemberId { get; }
    public void SelectMember(RetinueParty party, string? memberId);
    public LoadoutView BuildView(RetinueParty party, GameData data, ShellScreen returnScreen);
    public bool EquipWeapon(MemberSnapshot snap, string weaponId, GameData data, bool encounterActive, out string? error, out string? message);
    public bool EquipArmourPiece(MemberSnapshot snap, string armourId, GameData data, bool encounterActive, out string? error, out string? message);
    public ConsumableUseResult UseConsumable(MemberSnapshot snap, string gearId, GameData data, IRng rng);
    public string LoadoutSummary(MemberSnapshot snap, GameData data);
    public string LeadLoadoutSummary(RetinueParty? party, GameData data);
    public void EnsureFieldIssue(MemberSnapshot snap, GameData data);
}

public sealed class ProgressionSession
{
    public string MemberId { get; }
    public SpendXpView BuildView(/* hub member dicts, GameData, introduced filter already applied */);
    public static string CharacteristicDisplayName(string id); // same map as GameShell today, used if adapter stops forwarding
}
```

Session methods that today call Campaign/Combat stay on the adapters until Session step 9 (OBQ-06). Adapter public behaviour (nested methods invoked by `GameShell`) stays identical: same names, same `LastError` / `LastMessage`, same return bools.

`PrepareQuickSkirmish` generates one `GenerateRandomAcolyte` per `ShellContent.SkirmishRecruits("title")` with seed `campaignSeed + SeedOffset`.

---

## 6. File plan

Hard ceiling 400 physical lines. Estimates are post-split targets.

### 6.1 New Entities files (blueprint §11.6 plus ceiling splits)

| Path | Responsibility | Est. lines | Mapped from |
|---|---|---:|---|
| `src/VesperInquest.Core/Entities/MemberSnapshotCore.cs` | `TakeDamage`, `Bonus`, computed flags | 80 | `Party.cs` |
| `src/VesperInquest.Core/Entities/MemberSnapshotSerialize.cs` | `ToDict` / `FromDict` / characteristic id normalize | 180 | `Party.cs` |
| `src/VesperInquest.Core/Entities/PartyRoster.cs` | `PartyMember`, roster mutate, seals, stash, rest | 280 | `Party.cs` |
| `src/VesperInquest.Core/Entities/PartyAssist.cs` | Assist and group tests, result records | 90 | `Party.cs` |
| `src/VesperInquest.Core/Entities/Equipment.cs` | Armour, encumbrance, consumables | 260 | `Equipment.cs` |
| `src/VesperInquest.Core/Entities/CharGenValidateFacade.cs` | `LoadChargenData` / `ValidateChargenData` / `DefaultDataDir` facades | 80 | `CharGen.cs` |
| `src/VesperInquest.Core/Entities/CharGenRoll.cs` | LCG helpers, `RollCharacteristics`, `GenerateRandomAcolyte` | 220 | `CharGen.cs` |
| `src/VesperInquest.Core/Entities/CharGenWizard.cs` | `AllocatePointBuy`, `LookupOmen`, `BuildCharacter` core | 280 | `CharGen.cs` |
| `src/VesperInquest.Core/Entities/CharGenLoadouts.cs` | Starting gear / loadout / issue merge used by build | 120 | `CharGen.cs` |
| `src/VesperInquest.Core/Entities/ProgressionLegacy.cs` | XP sync, rank, +10 advances, `AwardXp`, meters, `SpendSparks` | 220 | `Progression.cs` |
| `src/VesperInquest.Core/Entities/ProgressionBuy.cs` | CanBuy / Buy characteristic, skill, talent; `ListAvailableAdvances` | 280 | `Progression.cs` |
| `src/VesperInquest.Core/Entities/BestiaryValidateFacade.cs` | Load/validate/DefaultDataDir facades | 60 | `Bestiary.cs` |
| `src/VesperInquest.Core/Entities/BestiaryTemplates.cs` | Types, get, filter, spawn | 200 | `Bestiary.cs` |
| `src/VesperInquest.Core/Entities/BestiaryBudget.cs` | Budget, evaluate, `BuildEncounter`, LCG facades | 180 | `Bestiary.cs` |
| `src/VesperInquest.Core/Entities/BestiarySwarmIntent.cs` | Swarm damage, tactical intent | 140 | `Bestiary.cs` |
| `src/VesperInquest.Core/Entities/CharGenSession.cs` | Draft, steps, rolls, commit, party build | 340 | `CharGenController.cs` |
| `src/VesperInquest.Core/Entities/CharGenSessionView.cs` | `CharGenView` construction and omen/summary text | 200 | `CharGenController.cs` |
| `src/VesperInquest.Core/Entities/LoadoutSession.cs` | Loadout view, equip, consumable, field issue, summaries | 300 | `LoadoutController.cs` |
| `src/VesperInquest.Core/Entities/ProgressionSession.cs` | Spend-XP view rows and buy forwarding results | 200 | `ProgressionController.cs` |

`CharGenValidateFacade` stays a facade: Catalog owns the real validate after step 1. If Catalog has not moved validate yet, the facade file may contain the current validate body only while that body is ≤ 400; current validate is ~170 lines plus helpers, so a temporary `CharGenValidate.cs` of ~250 lines is allowed until Catalog takes it. Same for bestiary validate (~150 lines of checks plus helpers): temporary `BestiaryValidate.cs` ≤ 400 until Catalog owns it.

### 6.2 Facades at current paths (until deleted)

| Path | Responsibility | Est. lines |
|---|---|---:|
| `src/VesperInquest.Core/Party.cs` | Forward public `Party` / snapshot serialize names | ≤ 80 |
| `src/VesperInquest.Core/Equipment.cs` | Forward `Equipment` | ≤ 40 |
| `src/VesperInquest.Core/CharGen.cs` | Forward `CharGen` | ≤ 60 |
| `src/VesperInquest.Core/Progression.cs` | Forward `Progression` | ≤ 50 |
| `src/VesperInquest.Core/Bestiary.cs` | Forward `Bestiary` | ≤ 50 |
| `src/VesperInquest.Core/Shell/CharGenController.cs` | Nested `GameShell` adapter until Session step 9 | ≤ 200 |
| `src/VesperInquest.Core/Shell/LoadoutController.cs` | Nested adapter until step 9 | ≤ 160 |
| `src/VesperInquest.Core/Shell/ProgressionController.cs` | Nested adapter until step 9 | ≤ 120 |

Largest planned Entities file: `CharGenSession.cs` at about **340** lines.

If a split would exceed 400, split again; do not raise the ceiling.

Catalog contract files `Catalog/Contracts/MemberSnapshot.cs` and `RetinueParty.cs` are Catalog-owned (OBQ-01), not listed as Entities files.

---

## 7. Determinism

Entities touches three RNG sources. It must not merge them.

### 7.1 Chargen LCG (stream id `Chargen`)

Uses Rng `Lcg.LcgNext`, `Lcg.Fnv1a32`, `Lcg.RangeInclusive`. Runtime ignores JSON multiplier/increment; seed mask comes from `chargen.json` `lcg.modulus_mask`.

Advance-then-map: `state = LcgNext(state)` then `RangeInclusive(state, min, max)`.

**`RollCharacteristics` with seed, no dice list**

1. `state = (uint)seed & mask` (no FNV).  
2. For `i` in `0 .. needed-1`: D10 = advance, map `1 .. rolled_die_sides`.  
3. Faces fill characteristics in `characteristic_ids` order, `rolled_dice_count` faces each.  
4. If `rerollLowest` and no `rerollDice`: **re-seed** `state = (uint)seed & mask`, skip `needed` D10s, then draw `rolled_dice_count` D10s.

**`GenerateRandomAcolyte`**

1. `state = ((uint)seed & mask) XOR Fnv1a32(name)`.  
2. Advance; pick homeworld index `0 .. Count-1` from homeworlds sorted by id ordinal.  
3. Advance; pick background the same way.  
4. Advance; pick career the same way.  
5. `needed` D10s for characteristics.  
6. Advance; talent option index `0 .. Count-1` (catalog option order, not sorted).  
7. Advance; skill option index the same way.  
8. Die wounds (`wounds_die_sides`), sparks (`sparks_die_sides`), omen (`omen_die_sides`). Each die is advance-then-map `1 .. sides`.

**Wizard `RollCharacteristics` (controller)**  
No Shell draw. Seed = `GameShell.Seed + recruits.Count + draft.Step`.

**Wizard `RollOmenPackage` (Shell stream, exclusive max)**  
Draw order, exactly three:

1. `Next(1, 6)` → wounds `1..5`  
2. `Next(1, 11)` → sparks `1..10`  
3. `Next(1, 101)` → omen `1..100`  

Shell `Next` advances LCG then maps inclusive `min .. maxExclusive-1` (`GameShell.cs:1656-1661`).

**Quick skirmish**  
For each title recruit: `GenerateRandomAcolyte(catalog, name, Seed + SeedOffset)`.

`BuildCharacter` with explicit dice/rolls draws nothing.

### 7.2 Bestiary budget LCG (stream id `BestiaryBudget`)

Local to `BuildEncounter`. Not persisted.

```
mixed = ((uint)seed & mask) XOR Fnv1a32(faction)
mixed ^= (((uint)budget & mask) * budget_mix) & mask
state = mixed & mask
```

Loop: while pool non-empty, remaining `> 0`, guard `< 64`:

1. eligible = pool entries with `ThreatRating <= remaining` (pool already id-sorted; eligible keeps that order).  
2. If eligible empty, break.  
3. `state = LcgNext(state)`.  
4. `pick = eligible[RangeInclusive(state, 0, eligible.Count - 1)]`.  
5. Append id; subtract threat; guard++.

Same template may be picked more than once.

`Fnv1a32` / `LcgNext` public helpers load the catalog if needed, then call Rng `Lcg`.

### 7.3 Unused `IRng` on consumables

`UseConsumableGear` draws **zero**. Callers may still pass Shell-adapted `IRng`. Do not start drawing.

### 7.4 No other draws

Party, Equipment armour/encumbrance, Progression, `TakeDamage`, rest, swarm, intent: no RNG.

Entities must not call Dice two-draw d100 or Shell one-draw d100 except through the omen-package callback above.

---

## 8. Behaviour preservation

Port only. Every item below stays byte-identical in outputs, exceptions, and player-facing strings.

### 8.1 Known bugs in this subsystem (blueprint §12) — do not fix

| Id | Bug | Evidence |
|---|---|---|
| B13 | Play-path characteristic buy uses `bonus_per_advance` 5; legacy `AdvanceCharacteristic` adds 10; tests pin +10 | `Progression.cs:260-261`; `data/progression.json:47`; `Progression.cs:197`; `tests/VesperInquest.Tests/Program.cs:149-155` |
| B21 | Assist cap 2, +10 each, max +20 | `Party.cs:354-356` |
| B22 | `LightlyWounded` hardcodes critical `< 5`; `combat.severe_threshold` unread by this check | `Party.cs:69` |
| B23 | Chargen wounds come from `chargen.json`, not `combat.starting_wounds` | chargen build `CharGen.cs:607-609`; Catalog still validates `combat.starting_wounds` |
| B27 | `Progression.SpendSparks` is a bare decrement | `Progression.cs:453-458` |

Bestiary budget LCG stays its own stream (blueprint §2.5 must-preserve). Dual advance APIs stay.

### 8.2 Snapshot and roster

- `TakeDamage` spill rules (`Party.cs:75-85`).  
- `ToDict` key set and optional-key omission (`Party.cs:87-144`).  
- `FromDict` legacy keys: `insanity` → Fracture; `influence` → Sway default 25; missing `wounds` uses `max_wounds` default 1; present `wounds` uses default 0 (`Party.cs:165`).  
- Sparks hydrate via Rules `Sparks.ReadSparks` (`Party.cs:186-187`).  
- Disorders copy dicts; non-dict non-null entries become `{ id: string }` (`SaveLoad.cs:160-169`).  
- `IntMap` ignores non-dictionary values and returns empty (`SaveLoad.cs:137-146`).  
- `StrList` accepts `List<object?>` or `List<string>`; null items skipped in the object list (`SaveLoad.cs:148-158`).  
- `Bool` accepts only `bool` or JSON true/false.  
- `Int` accepts int/long/uint/ulong/short/byte/JSON number; other types throw `invalid_save`.  
- Characteristic normalize (`Party.cs:213-227`).  
- Party member snapshot fallback (`Party.cs:249-273`).  
- Leader repair on party hydrate (`Party.cs:317-320`).  
- `AddMember` name fill both ways (`Party.cs:386-387`).  
- `SwapOrder` swaps even when indices are equal.  
- Rest result dict keys (`Party.cs:549-568`).  
- `ResolveAssistedTest` adds modifier and assist bonus to the lead target, then Rules `ResolveTest`.  
- Group net degrees = sum of DoS − DoF.

### 8.3 Equipment

- Ownership test: Inventory **or** Gear (`Equipment.cs:68`).  
- Successful armour equip also adds to Inventory if missing (`Equipment.cs:87-88`). Loadout adapter adds again if missing (`LoadoutController.cs:122`).  
- `UnequipArmour` does not remove the piece from Inventory.  
- `ComputeLocationArmour` ignores locations not in the totals map.  
- Encumbrance `seen` de-dupes across the three lists (`Equipment.cs:117-123`).  
- Consumable carried test: Inventory or EquippedGear, **not** Gear alone (`Equipment.cs:163`).  
- Fail-use `no_uses` returns uses `0` even if the stored value was negative (`Equipment.cs:167-169`).  
- Heal of 0 skips dead/full-wound guards.  
- Condition clear only if the member has that condition.  
- `rng` discarded.

### 8.4 Chargen math

- Validate rules listed in `CharGen.cs:107-273` stay on the facade or Catalog with the same codes.  
- Homeworld mods exactly one `+5` and one `-5`.  
- Clamp each characteristic to `characteristic_min..max` after base, after homeworld, after omen.  
- Skill merge sums homeworld + background + career + choice bonus.  
- Talents: career starting talents then talent choice, unique, first-seen order.  
- Traits: homeworld traits, then background **name**, then omen traits.  
- `MaxCriticalDamage` stays default 10; chargen does not set it.  
- Summary keys (`CharGen.cs:648-671`).  
- `GenerateRandomAcolyte` writes `seed` and `dice` onto Summary.  
- Point-buy result `homeworld_id` is the raw argument.  
- `LookupOmen` requires `1..100`.

### 8.5 Chargen session / adapter strings and flow

Exact strings:

- `"choose a homeworld first"`
- `"Characteristics rolled."`
- `"unknown characteristic"`
- `"Wounds, Lantern-Sparks, and omen can each be rolled only once."`
- `$"Wounds {wounds}, Lantern-Sparks {sparks}, omen {omen}."`
- `"complete this step first"`
- `"create the lead acolyte first"`
- `"the retinue is full"`
- `"companions join after they are introduced in the case, starting with Acolyte Bren at the Magister's briefing"`
- `"character creation is already finished"`
- `$"{name} is sworn in."`
- `"The Emberreach Arc opens in the Magister's Study."`
- `"The Magister may assign other acolytes to your retinue as deemed necessary."`
- Baseline gear notes (`CharGenController.cs:369-371`)
- Retinue note on the view
- Step names array (`CharGenController.cs:13-17`)
- `CommitRecruit` incomplete codes `chargen_incomplete` with messages `name is required` / `homeworld, background, and career are required` / `skill and talent choices are required` / `starting equipment is required`
- Point-buy clamp `0..15` (`CharGenController.cs:145`)
- `ResetPointBuy` fills 8s then leftover on `mel` (`CharGenController.cs:308-318`)
- Preview max wounds uses `Math.Max(1, wounds)` (`CharGenController.cs:353`), while build uses catalog `wounds_min`
- `FinishCharGen` calls Rules `TalentRules.ApplyStartingTalentEffects` after build (`CharGenController.cs:277`)
- Recruit replace: if recruits exist and step `>= 7`, replace last; else add (`CharGenController.cs:278-281`)
- Party notes `"Emberreach retinue"`; size `Max(4, recruits.Count)`; slots front / mid / rear by index (`CharGenController.cs:376-387`)
- Role stored as `CareerId`
- Back from step 8 goes to 7 when recruits exist; back at 0 with recruits goes to 8 (`CharGenController.cs:197-210`)
- `AddCompanion` never adds
- Characteristic display names (`GameShell.cs:1229-1241`)
- Omen mechanic labels (`CharGenController.cs:415-452`): Hollow-Taint, Mental Fracture, Lantern-Sparks
- Skill labels on the view use host `SkillLabel(id, "")`

Campaign start, `OfferBren`, `SyncPartySeals`, introduced-member adds, and screen Case remain in the adapter until Session step 9, with the same call order as `CharGenController.cs:230-247`.

### 8.6 Loadout strings and flow

- `"no retinue"`
- `"unknown member"` / code `unknown_member`
- `"that weapon is not in inventory"`
- `"unknown weapon"`
- `"cannot change weapons or armour during a battle"`
- `$"Readied {name}."`
- `"unknown armour"`
- `"that armour is not in inventory"`
- `$"Equipped {name}."` (name falls back to id)
- `"unknown gear"`
- `$"{member.Name} uses {gearName} and recovers {healed} wound(s)."`
- Return labels: `"Return to the grid"` / `"Return to the case"` / `"Return to the Safe House"`
- Unarmed summary `"Unarmed · 1d5 · melee"`
- Kit text `Field Apothecary Kit ({n} uses)` or `"no med-pack"`; missing recorded uses default to 3 if kit owned (`LoadoutController.cs:168-171`)
- Baseline suffix `"  ·  Baseline Lanternate issue: "` plus Case Ledger / Far-Glass
- Gear list skips consumables with uses `<= 0`
- Consumable option label `$"Use {name}"`, detail `$"{uses} use(s) ready"`
- `ConsumableUsable` mirrors heal guards (`LoadoutController.cs:208-217`)
- Failed use restores wounds, critical, fatigue, conditions, uses, inventory, equipped gear — **not** Gear list (`LoadoutController.cs:255-263`)
- Weapon find order: EquippedWeapon, EquippedGear, Gear, Inventory (`LoadoutController.cs:240-241`)
- Open loadout default member: argument, else first party member id, else `""`
- Missing selected member falls back to `Members[0]`
- Battle wound sync before view and before consumable; apply wounds after success

### 8.7 Progression session / adapter

- `"no campaign"`
- `ShellRuleException("no_retinue", "no retinue")`
- Summary `$"{name} has {xp} XP to spend. Lifetime XP {total}. Rank {rank}: {title}."`
- Return label `"Return to the Safe House"`
- Party row `Role` is `CareerRankTitle`
- Characteristic labels use `CharacteristicDisplayName`
- Skill labels use `Pretty` (underscore words capitalized)
- Advance detail strings (`ProgressionController.cs:156-168`): `"Costs {cost} XP."`, `"Next step: {tier}."`, `"Next training: {name}."`, reason, or `"Unavailable."`
- Success message `$"{displayName} purchased for {cost} XP. {remain} XP remains."`
- Buy path is `Downtime.SpendMemberXp`, not a direct `Progression.Buy*` call (`ProgressionController.cs:112`)
- Listing path is `Downtime.ListMemberAdvances` (`ProgressionController.cs:66`)
- OpenSpendXp default member is first introduced id
- If current screen is already SpendXp, keep previous return screen

### 8.8 Progression math quirks

- `AdvanceCharacteristic` does not check that the characteristic exists in the catalog; missing key throws.  
- `BuyCharacteristicAdvance` does not call `SyncXpBooks` after spend beyond `Xp = XpTotal - XpSpent`.  
- Legacy advances subtract `Xp` and add `XpSpent` without rewriting from totals.  
- Skill buy tier 1 `TryAdd` bonus 0; later tiers add 10 to current bonus, not a set-to-tier-bonus.  
- `InferSkillTier` on ensure does not overwrite existing `SkillTiers`.  
- Talent buy appends talent **id** if neither id nor name is already in `Talents`.  
- Repeatable talents honour `max_ranks` when present.  
- `CanBuyTalent` insufficient XP still returns `Cost`. Missing prereq returns `Cost`.  
- Corruption/Fracture thresholds property returns the static 10-step array, not JSON.

### 8.9 Bestiary quirks

- Filter preserves catalog adversary order.  
- `GetAdversary` unknown throws `unknown_adversary`.  
- Damage regex `^(\d+)d(\d+)([+-]\d+)?$`.  
- Fear `0..4`. Swarm magnitude positive or null.  
- `EvaluateEncounter` role counts start at 0 for every catalog AI role.  
- Swarm health percent integer division. Size tier last-band fallback.  
- `HealthPercent` for non-swarm uses `Max(0, CurrentWounds) * 100 / MaxWounds`, or 0 if `MaxWounds <= 0`.  
- Intent does not draw RNG. Combat AI may call this; Entities only returns the string.  
- `SpawnAdversary` clones characteristic, armour, weapon, trait, and loot collections.

### 8.10 Hydrate helper coercion (must match)

If serialize inlines helpers (OBQ-04):

- `Str`: missing/null → fallback; else `as string` or `Convert.ToString` or fallback.  
- `Int`: missing/null → fallback; else `ToInt32`.  
- `ToInt32` / range failures: `SaveLoadException("invalid_save", "{key} must be an integer"|"{key} is out of range", key)`.  
- `NormalizeHomeworldId` map in §1.5 OBQ-05.

### 8.11 Golden transcript

Do not refresh `tests/golden/emberreach_seed42_cases3.txt`. Chargen, loadout, and spend-XP strings that appear in the golden walk stay exact.

---

## 9. Test hooks

Headless. No Godot. Harness owns test files; this section tells the QA lead what to lock.

### 9.1 Seams

| Seam | How |
|---|---|
| Catalogs | Pass `CharGenCatalog`, `BestiaryCatalog`, `GameData` built from `data/`. No disk required if the test constructs catalogs. |
| Chargen dice | `RollCharacteristics(..., dice: faces)` and `rerollDice:` skip LCG. |
| Chargen seed | `GenerateRandomAcolyte(catalog, name, seed)` is pure given catalogs. |
| Omen package | Inject `nextExclusive` fake that records `(min, maxExclusive)` calls and returns scripted faces. |
| Consumable `IRng` | Pass a counting fake; assert call count stays 0. |
| `TakeDamage` | Pure mutation on a snapshot. |
| Roster | Construct `RetinueParty` in memory. |
| Assist count | Pass `null`, int, `string[]`, `object[]`, and a bare string. |
| Bestiary budget | `BuildEncounter(catalog, faction, budget, seed)` is pure; assert roster ids. |
| Swarm / intent | Mutate `AdversaryInstance` in memory. |
| Sessions | Construct `CharGenSession` / `LoadoutSession` / `ProgressionSession` with catalogs; no `GameShell`. |
| Adapters | Existing `GameShell` tests remain the integration lock until Session step 9. |
| Clock / IO | Entities rules math needs neither. Load facades may read `data/` the same way as today. |

Fakes: counting `IRng`; scripted `nextExclusive`; fixed catalogs. No Godot runtime.

### 9.2 Key behaviours to lock

1. `TakeDamage` spill, cap, non-positive no-op, Dead/Incapacitated flags (INV-01–07).  
2. `LightlyWounded` critical `< 5` (B22, INV-03).  
3. `FromDict` legacy keys, id normalize, critical clamp, sparks read (INV-08–11).  
4. `ToDict` optional key omission (INV-12–13).  
5. Party size, duplicate id, formation, leader reassignment, seals, stash transfer (INV-14–18, INV-60).  
6. Assist cap 2 / +20 and assistant counting including `object?` (B21, INV-19, INV-57).  
7. Group test majority `Ceiling(n/2)` (INV-20).  
8. Short/long rest, inactive skip, tending flag, no heal when critical `>= 5` (INV-21–23).  
9. Armour overlap, stackable exception, body AP sync (INV-24–27).  
10. Encumbrance distinct weight and carry table clamp (INV-28–29).  
11. Consumable dead / full wounds / condition clear / zero RNG / item removal at 0 uses (INV-31–32).  
12. Chargen rolled seed vs dice injection; reroll re-seed skip; homeworld clamp (INV-34, INV-38).  
13. `GenerateRandomAcolyte` draw order and FNV name mix (§7.1).  
14. Point-buy exact spend and homeworld optional (INV-35).  
15. Chargen wounds ignore `combat.starting_wounds` (B23, INV-36).  
16. Wizard omen package three Shell exclusive draws, once only (INV-39, §7.1).  
17. Dual characteristic +5 / +10 (B13, INV-40).  
18. Skill tier order and +10 legacy skill (INV-41).  
19. `Progression.SpendSparks` bare decrement (B27, INV-42).  
20. Meter cap 100 and threshold list (INV-43).  
21. Career rank fallback bands (INV-44).  
22. `BuildEncounter` seed mix, id sort, 64 guard, pick-with-replacement (INV-46, §7.2).  
23. Swarm blast extra half and dispersed wounds 0 (INV-48–49).  
24. Intent fallback and controller no-allies.  
25. Chargen finish seals `Max(1, sum)`, member ids, field issue, recruit replace (INV-51–53).  
26. Loadout battle lock on weapon/armour; consumable allowed in battle (INV-54).  
27. Exact player-facing strings in §8.5–8.7 (INV-50).  
28. Existing chargen / party / progression / bestiary / sparks-gear parity fixtures stay green.  
29. Golden transcript `--check-golden` stays byte-identical.  
30. Architecture: Entities folder ↛ Combat, Campaign, Session, Persistence, Godot, once folder gates exist; until then Core ↛ Godot.

### 9.3 Out of scope for Entities tests

Do not “fix” B13/B21/B22/B23/B27 in tests. Do not unify advance APIs. Do not make consumables draw RNG. Do not route omen package onto the Chargen LCG. Do not refresh golden.

---

## 10. Stage 3 close

This document is the Entities contract. Implementation is a later step. No game code, tests, or data change in this stage.
