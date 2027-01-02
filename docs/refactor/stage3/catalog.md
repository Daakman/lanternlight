# Vesper Inquest — Stage 3 Catalog subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Catalog port. Zero behaviour change. Bugs, dual loaders, unread keys, and static caches stay exactly as they are.

This spec is the implementation contract for Catalog. A later agent implements from this file plus the current Catalog-owned sources. A third agent writes tests from the numbered invariants, the public API header, and the behaviour-preservation list.

**Base:** `docs/refactor/stage2-blueprint.md` on `cursor/refactor-stage2-blueprint-cee8` (PR #27). Citations are `path:line` against the game tree on that branch.

Game terms: Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern's Wrath, Wound Severity, Volley, Sweep.

---

## 1. Responsibility and boundary

### 1.1 Responsibility

Catalog loads, clones, and validates every `data/*.json` catalog and hands typed or `JsonElement` views to other subsystems. Catalog performs no rules math and draws no RNG.

Catalog is the only owner of:

- Every file under `data/`.
- Loaders and validators currently in `GameData`, `ContentValidator`, `ShellContent`, and `TurnOrderRules` (including `TacticalCombatCatalog`).
- The load/validate halves currently inside `CharGen`, `Downtime`, `Bestiary`, `Campaign`, `TacticalLoop`, `TacticalGrid`, and `IsoRoomCatalog`.
- Instance-scoped catalog objects assembled by `CatalogSet`.
- Process-wide static caches `TacticalLoop._cached` and `TacticalGrid._cached`, wrapped and not deleted. Bind/load behaviour at `GameShell.cs:112`, `TacticalLoop.cs:44-47`, and `TacticalGrid.cs:230` stays the same.

### 1.2 Boundary (as the blueprint draws it)

| Item | Catalog rule |
|---|---|
| May depend on | Nothing in the subsystem graph. |
| Rank | Lowest. Every other runtime subsystem may depend on Catalog. |
| Target folder | `src/VesperInquest.Core/Catalog/` |
| Target namespace | `VesperInquest.Core.Catalog` for new files. Existing public types keep `namespace VesperInquest.Core` during the port. |
| Contracts folder | `src/VesperInquest.Core/Catalog/Contracts/`, namespace `VesperInquest.Core` (keep current type names). |
| Godot | Forbidden. Core stays BCL-only. |
| Rules math | Forbidden. Catalog may check JSON shape, unique ids, and cross-references. It does not resolve tests, soak, or spend Lantern-Sparks. |
| RNG | Forbidden. Catalog may *read and validate* LCG constant blocks. It never advances a stream. |

`GameData.LoadFromDirectory` still loads the 20 keys listed at `GameData.cs:30`. `combat.starting_wounds` is still validated (`GameData.cs:119-121`) and still unused to build characters. `combat.tactical_actions` and `lanterns_wrath` stay unread. LCG blocks in catalogs still validate against `Lcg` constants (`TacticalLoop.cs:239-244`) and execution still uses `Lcg.*`.

Existing public loaders remain as thin facades: `GameData.LoadFromDirectory`, `CharGen.LoadChargenData`, `TacticalLoop.LoadTurnOrder`, `TacticalGrid.LoadTacticalMaps`, `IsoRoomCatalog.Load`, `Bestiary.LoadBestiary`, `Downtime.LoadDowntime`, `Campaign.LoadCampaign`, `ContentValidator.ValidateDataDirectory`.

### 1.3 What Catalog does not own

- Dice, LCG stepping, named streams (Rng).
- Skill tests, powers, soak, conditions application (Rules).
- Grid occupancy, LoS, cover, iso projection, room *view* build and pick (Grid). `IsoRoomCatalog.Load` / `Validate` move to Catalog; `IsoRoomCatalog.Resolve` / `PickExplore` stay Grid.
- Character mutation, chargen wizard, bestiary encounter build (Entities).
- Encounter loop, `TacticalLoop.BindDataDirectory` *call site* in `GameShell` (Session calls it; Combat currently holds the statics).
- Case graph execution (Campaign). Case *files* are Catalog data; `CaseEngine.ValidateCase` is Campaign behaviour that Catalog's `ContentValidator` currently calls.
- Save envelopes (Persistence).
- Screen flow (Session).

### 1.4 Open boundary questions

The blueprint is internally inconsistent for Catalog. Each item below records the conflict and the least invasive assumption used in this spec. The boundary is not silently changed.

**Q1. Mixed-file load halves.** §2.1 says Catalog owns the load/validate halves inside `CharGen.cs`, `Downtime.cs`, `Bestiary.cs`, `Campaign.cs`, `TacticalLoop.cs`, `TacticalGrid.cs`, and `IsoRoomLayout.cs`. §10 assigns those files to Entities, Campaign, Combat, or Grid. §9 mixed-file rule: until a file is split, only the current owner may edit it. Catalog step 1 therefore cannot cut those halves out of files it does not own.

*Assumption:* Catalog step 1 creates the new `Catalog/*Load.cs` files as the canonical load/validate implementations (copied, not rewritten). Existing public methods stay as facades. The current file owner, in that owner's later step, replaces the in-file body with a one-line forwarder to Catalog. Until that later step, both copies must stay byte-equivalent in observable results. Catalog step 1 does not edit the other owner's file.

**Q2. Catalog “depends on nothing” vs current calls.** `ContentValidator` calls `Bestiary.LoadBestiary`, `CaseEngine.ValidateCase`, and `CaseEngine.ValidateCaseAgainstBestiary` (`ContentValidator.cs:11-23`). `GameData.ValidateIsoRoomsData` calls `IsoRoomCatalog.Validate` (`GameData.cs:351`). `TurnOrderRules.Parse` calls `TacticalLoop.Require` and throws `TacticalLoopException` (`TurnOrderRules.cs:78`). `ShellContent.MapForEncounter` takes `CaseEncounter` (`ShellContent.cs:31`). The target graph forbids Catalog → anything else.

*Assumption:* During the port, those calls stay, with the same exception types and messages. After every subsystem is extracted, the load/validate implementations live in Catalog, and Campaign/Grid/Combat/Entities call Catalog. `CaseEngine.ValidateCase` remains Campaign; `ContentValidator` keeps calling it so case-file lint stays identical. Architecture tests that key off folders treat these as temporary facade edges until the last extraction step. Catalog does not reimplement `ValidateCase`.

**Q3. Contract types live in other-owned files today.** §3 and §11.2 assign `MemberSnapshot`, `RetinueParty`, `LoopCombatant`, shell view DTOs, and `GameData` to Catalog contracts. Those types currently live in `Party.cs` (Entities), `TacticalLoopTypes.cs` (Combat), and `GameShellViews.cs` (Session). `MemberSnapshot.Bonus` calls `Dice.CharacteristicBonus` (`Party.cs:71`). `MemberSnapshot.TakeDamage` mutates wounds (`Party.cs:75-85`). `LoopCombatant.FromJson` calls `TacticalLoop.Require` and `SaveLoad.FromJsonElement`.

*Ruling (Stage 3R C03, EX-CONTRACT):* Catalog owns field-bag declarations (properties and defaults) in `Catalog/Contracts/`. Behaviour methods stay with the behaviour owner as `partial` members: Entities for `MemberSnapshot` / `RetinueParty`, Combat for `LoopCombatant` serialize, Grid for `GridUnit` / `TacticalBoard` methods, Session for view construction. Catalog step 1 may convert those source types to `partial` and move the field bags. `TakeDamage` stays the current post-armour spill. `Bonus` stays a call to the current characteristic-bonus helper. Attack/encounter result DTOs also live in Catalog contracts so Rules can construct them.

**Q4. `CatalogSet` omits catalogs the shell actually loads.** Blueprint `CatalogSet` lists `GameData`, `CharGen`, `Downtime`, `Bestiary`, `Campaign`, `TurnOrder`, `TacticalMaps`, `ShellContent`, `IsoRooms`. `GameShell` also binds the data directory (`GameShell.cs:112`) and later uses `TacticalCombatCatalog` via `TacticalLoop.CombatCatalog`. `GameData.LoadFromDirectory` does not call `ContentValidator.ValidateDataDirectory`.

*Assumption:* `CatalogSet` keeps every blueprint property. It also exposes `DataDir`, `TacticalCombat` (`TacticalCombatCatalog`), and `Cases` only as read-throughs of already-loaded objects (`Campaign.Cases` and `GameData["iso_rooms"]`). `CatalogLoader.LoadFromDirectory` loads the same catalogs `GameShell` loads, in the same order, and calls the same bind. It does not start calling `ContentValidator` unless a current caller already does.

**Q5. Duplicate `DefaultDataDir` walkers.** `CaseEngine`, `CharGen`, `Bestiary`, `Downtime`, `TacticalLoop`, and `TacticalGrid` each walk parents looking for a different marker file. Catalog owns data, but those methods live in other-owned files.

*Assumption:* Catalog adds `CatalogPaths.DefaultDataDir()` that walks for `data/cases/ash_ledger.json`, matching `CaseEngine.DefaultDataDir` (`CaseEngine.cs:122-133`), because `GameShell` uses that walker (`GameShell.cs:111`). Existing walkers stay until their owners forward to Catalog. A missing marker still throws `FileNotFoundException` with the current message for that walker.

**Q6. `TurnOrderCatalog` vs `TurnOrderRules`.** Blueprint `CatalogSet.TurnOrder` is typed `TurnOrderCatalog`. The live type is `TurnOrderCatalog` holding `Root` + `TurnOrderRules` (`TacticalLoopTypes.cs:12-21`). `TurnOrderRules` is Catalog-owned; `TurnOrderCatalog` currently lives in Combat's `TacticalLoopTypes.cs`.

*Assumption:* `CatalogSet.TurnOrder` is `TurnOrderCatalog`. Catalog owns parse (`TurnOrderRules.Parse`) and validation (`TacticalLoop.ValidateTurnOrder` body, moved under Q1). The `TurnOrderCatalog` type definition moves to Catalog contracts when Combat extracts `TacticalLoopTypes.cs`. Until then Catalog constructs the existing type.

**Q7. Iso-room fallback uses FNV.** `IsoRoomCatalog.GenerateFallback` hashes with FNV (`IsoRoomLayout.cs:87-91`). That is Grid view-build, not Catalog load.

*Assumption:* Catalog loads and validates `iso_rooms.json` only. Fallback generation stays Grid. Catalog does not take that FNV.

---

## 2. Data structures

All catalog objects below are immutable after construction unless a field is documented as a live dictionary the current type already exposes. `JsonElement` values are clones (`RootElement.Clone()`), so they outlive the `JsonDocument`.

Nullable reference types are enabled. No `dynamic`. No untyped bags on the new Catalog public API except where a current public signature already returns `JsonElement` or `Dictionary<string, object?>`.

### 2.1 Load result

```csharp
namespace VesperInquest.Core.Catalog;

public sealed class CatalogSet
{
    public string DataDir { get; }
    public GameData GameData { get; }
    public CharGenCatalog CharGen { get; }
    public DowntimeCatalog Downtime { get; }
    public BestiaryCatalog Bestiary { get; }
    public CampaignCatalog Campaign { get; }
    public TurnOrderCatalog TurnOrder { get; }
    public JsonElement TacticalMaps { get; }
    public ShellContent ShellContent { get; }
    public JsonElement IsoRooms { get; }
    public TacticalCombatCatalog TacticalCombat { get; }
}
```

Ownership: `CatalogLoader` constructs one `CatalogSet` per successful `LoadFromDirectory`. Session / `GameShell` may keep that instance. Catalog does not keep a process-wide `CatalogSet`. The existing Combat/Grid static caches remain separate (see §2.10).

`TacticalMaps` is the validated element returned by current `TacticalGrid.LoadTacticalMaps` (maps rewritten with `_tiles`). `IsoRooms` is `GameData["iso_rooms"]` after `IsoRoomCatalog.Validate`.

### 2.2 GameData

```csharp
namespace VesperInquest.Core; // facade namespace during the port

public sealed class GameData
{
    // private readonly Dictionary<string, JsonElement> _files;
    // constructed only by LoadFromDirectory
    public JsonElement this[string key] { get; }
    public static GameData LoadFromDirectory(string dataDir);
    public void ValidateCatalogData();
    public void ValidateProgressionData();
    public void ValidateAfflictionData();
    public void ValidatePowersData();
    public void ValidateSparksGearData();
    public void ValidateInvestigationData();
    public void ValidateShellContentData(string dataDir);
    public void ValidateIsoRoomsData(string dataDir);
    public static JsonElement ById(JsonElement collection, string entryId, string kind = "entry");
    public int DifficultyPenalty(string difficulty);
}
```

- `_files` uses `StringComparer.OrdinalIgnoreCase` (`GameData.cs:29`).
- Indexer throws `KeyNotFoundException` for an unknown key (dictionary indexer).
- Each stored element is a clone. Callers cannot mutate the catalog through `JsonElement`.
- `GameData` itself is immutable after `LoadFromDirectory` returns. The validate methods re-read `_files` and throw; they do not replace entries.

Keys loaded, in this exact order (`GameData.cs:30`):

`characteristics`, `skills`, `homeworlds`, `careers`, `weapons`, `combat`, `talents`, `progression`, `corruption`, `fracture`, `powers`, `perils`, `sparks`, `conditions`, `armour`, `gear`, `investigation`, `criticals`, `shell_content`, `iso_rooms`.

Not loaded by `GameData`: `chargen.json`, `bestiary.json`, `downtime.json`, `turn_order.json`, `tactical_maps.json`, `cases/*.json`, `campaigns/emberreach_arc.json`.

Validate order after load (`GameData.cs:36-43`):

1. `ValidateCatalogData`
2. `ValidateProgressionData`
3. `ValidateAfflictionData`
4. `ValidatePowersData`
5. `ValidateSparksGearData`
6. `ValidateInvestigationData`
7. `ValidateShellContentData(dataDir)`
8. `ValidateIsoRoomsData(dataDir)`

### 2.3 JsonHelpers

```csharp
public static class JsonHelpers
{
    public static Dictionary<string, int> IntMap(JsonElement entry, string property);
    public static List<string> StringList(JsonElement entry, string property);
    public static int IntOr(JsonElement entry, string property, int fallback);
    public static string StringOr(JsonElement entry, string property, string fallback);
    public static bool BoolOr(JsonElement entry, string property, bool fallback);
}
```

Current behaviour (`GameData.cs:1031-1060`):

- `IntMap` / `StringList` return empty collections when the property is missing or the wrong kind.
- `IntMap` calls `GetInt32()` on each property with no extra kind check.
- `StringList` calls `GetString()!` on each array item.
- `IntOr` requires `JsonValueKind.Number`.
- `StringOr` requires `JsonValueKind.String`; a JSON null string becomes `fallback` via `??`.
- `BoolOr` calls `GetBoolean()` whenever the property exists, including non-bool kinds (throws).

### 2.4 ShellContent

```csharp
public sealed class ShellContent
{
    public JsonElement Root { get; }
    public static ShellContent FromGameData(GameData data);
    public string DefaultLeadName { get; }
    public string AssignedCompanionId { get; }
    public string MapForCase(string? caseId);
    public string MapForEncounter(string? caseId, CaseEncounter encounter);
    public string DialogueGreeting(string npc);
    public JsonElement Skirmish(string id);
    public string SkirmishMapId(string id);
    public string[] SkirmishEnemyIds(string id);
    public string SkirmishBriefing(string id);
    public string SkirmishStartMessage(string id);
    public IReadOnlyList<(string Name, int SeedOffset)> SkirmishRecruits(string id);
    public JsonElement CompanionById(string id);
    public string CompanionName(string id);
    public int CompanionSeedOffset(string id);
}
```

- Constructed only by `FromGameData`, which stores `data["shell_content"]` (already a clone).
- Immutable. `Root` is a cloned element.
- `CaseEncounter` stays the current Campaign type (`CaseEngine.cs:11-18`): `EncounterId`, `AdversaryIds`, `Difficulty`, `ConflictId`, `MapId`.

### 2.5 Turn-order typed catalog

`TurnOrderRules` is immutable after `Parse`. Nested records are immutable.

```csharp
public sealed class TurnOrderRules
{
    public int SchemaVersion { get; }
    public TurnOrderLcgRules Lcg { get; }
    public IReadOnlyList<string> PlayerFactions { get; }
    public IReadOnlyList<string> Statuses { get; }
    public TurnOrderInitiativeRules Initiative { get; }
    public TurnOrderActionEconomyRules ActionEconomy { get; }
    public TurnOrderMovementRules Movement { get; }
    public IReadOnlyDictionary<string, TurnOrderActionRules> Actions { get; }
    public IReadOnlyDictionary<string, TurnOrderReactionRules> Reactions { get; }
    public TurnOrderCombatRules Combat { get; }
    public IReadOnlyDictionary<string, TurnOrderConditionRules> Conditions { get; }
    public TurnOrderHazardRules Hazards { get; }
    public TurnOrderAiRules Ai { get; }

    public TurnOrderActionRules Action(string actionId);
    public bool TryAction(string actionId, out TurnOrderActionRules action);
    public TurnOrderReactionRules Reaction(string reactionId);
    public bool TryReaction(string reactionId, out TurnOrderReactionRules reaction);
    public bool TryCondition(string conditionId, out TurnOrderConditionRules rules);
    public bool IsPlayerFaction(string faction);
    public static TurnOrderRules Parse(JsonElement payload);
}

public sealed record TurnOrderLcgRules(int Multiplier, int Increment, long ModulusMask, long FnvOffset, int FnvPrime);
public sealed record TurnOrderInitiativeRules(int DieSides, bool UseAgilityBonus, int SurpriseModifier, IReadOnlyDictionary<string, int> TalentModifiers, IReadOnlyList<string> TieBreak);
public sealed record TurnOrderActionEconomyRules(int HalfActionsPerTurn, int FullActionHalfCost, int ReactionsPerRound);
public sealed record TurnOrderMovementRules(int MinimumPoints, bool HalfMoveUsesAgilityBonus, int FullMoveMultiplier, int ChargeMultiplier, bool DisengageUsesHalfMove);
public sealed record TurnOrderActionRules(string Id, string Cost, int HalfActions, bool RequiresDestination, bool RequiresTarget, bool TriggersOpportunity, bool AvoidsOpportunity, bool ConsumesAim, int? AimBonus, string? FireMode, int? MeleeBonus, int? IncomingModifier, string? Characteristic, int? DamageSides, int? DamageBonus);
public sealed record TurnOrderReactionRules(string Id, string Characteristic, int Modifier, string Vs);
public sealed record TurnOrderCombatRules(int MeleeRange, bool CoverAddsArmour, int MinimumDamage, bool AiAutoReact);
public sealed record TurnOrderConditionRules(string Id, string Tick, bool Persistent, bool CanAct, bool CanMove, bool SkipTurn, int? Damage, int? DamageSides, int? DamageBonus, int? DefaultRounds, int? AttackModifier);
public sealed record TurnOrderHazardRules(bool ApplyOnTurnStart, bool ApplyCondition, bool SoakWithToughness);
public sealed record TurnOrderDistanceBand(int Min, int Max);
public sealed record TurnOrderAiRules(IReadOnlyList<string> Roles, IReadOnlyDictionary<string, string> BestiaryRoleMap, IReadOnlyDictionary<string, TurnOrderDistanceBand> DistanceBands, IReadOnlyList<string> PreferCoverTerrain, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Intents, string FallbackIntent, int LowHealthPercent);

public sealed class TurnOrderCatalog
{
    public JsonElement Root { get; }
    public TurnOrderRules Rules { get; }
    public TurnOrderCatalog(JsonElement root, TurnOrderRules rules);
}
```

Dictionaries inside `TurnOrderRules` use `StringComparer.Ordinal`. `SchemaVersion` is `0` when `schema_version` is missing or not an int32 (`TurnOrderRules.cs:196`). `ValidateTurnOrder` still requires `schema_version == 1` before parse.

### 2.6 TacticalCombatCatalog

```csharp
public sealed class TacticalCombatCatalog
{
    public int MaxCriticalDamage { get; }
    public IReadOnlyList<HitLocationBand> HitLocations { get; }
    public IReadOnlyDictionary<string, FiringModeRules> FiringModes { get; }
    public IReadOnlyDictionary<string, WeaponQualityRules> WeaponQualities { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>> BurstLocationProgression { get; }
    public IReadOnlyList<WoundSeverityBand> WoundSeverityBands { get; }
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, object?>>> LocationEffects { get; }
    public IReadOnlyDictionary<string, string> LocationDescriptions { get; }
    public IReadOnlyDictionary<string, string?> DamageTypeRiders { get; }
    public FatigueRules Fatigue { get; }

    public TacticalCombatCatalog(/* current ctor args, TurnOrderRules.cs:377-399 */);
    public static TacticalCombatCatalog Load(string dataDir);
    public static TacticalCombatCatalog Parse(JsonElement combat, JsonElement criticals, JsonElement conditions);
}

public sealed record HitLocationBand(int Min, int Max, string Location);
public sealed record FiringModeRules(int Modifier, int MarginPerExtraHit, int JamThreshold);
public sealed record WeaponQualityRules(int? JamThreshold, int? JamThresholdModifier);
public sealed record WoundSeverityBand(string Id, string Label, int Min, int? Max, string Description, bool InstantDeath);
public sealed record FatigueRules(int TestModifier, int ThresholdMinimum, string FatiguedCondition, string UnconsciousCondition)
{
    public static FatigueRules Default { get; } // (-10, 1, "fatigued", "unconscious")
}
```

`LocationEffects` values are `bool`, `int`, or `string` as parsed today (`TurnOrderRules.cs:478-486`). This is the current public shape; the port does not replace `object?` here because that would change the type tests already use.

Parse defaults when a file is missing or `TryLoad` returns false (`TurnOrderRules.cs:401-410`, `:414-418`, `:548`):

- `MaxCriticalDamage` defaults to `10`. A present `critical_damage.max` is used only when it is an int `>= 1`.
- Missing hit-location / firing / quality / burst / severity / effects / riders sections yield empty collections.
- Missing fatigue yields `FatigueRules.Default`.

`TryLoad` returns false when the file is absent or `File.ReadAllText` / parse path throws `IOException` (`TurnOrderRules.cs:552-566`). Other exceptions propagate.

### 2.7 Other catalog wrappers (current public shapes)

```csharp
public sealed class CharGenCatalog
{
    public JsonElement Root { get; }
    public CharGenCatalog(JsonElement root);
}

public sealed class DowntimeCatalog
{
    public JsonElement Root { get; }
    public DowntimeCatalog(JsonElement root);
}

public sealed class BestiaryCatalog
{
    public JsonElement Root { get; }
    public IReadOnlyList<AdversaryTemplate> Adversaries { get; }
    public IReadOnlyList<string> FactionIds { get; }
    public IReadOnlyList<string> ThreatTiers { get; }
    public IReadOnlyList<string> AiRoles { get; }
    public IReadOnlyList<string> CharacteristicIds { get; }
    public IReadOnlyList<string> ArmourLocations { get; }
    public IReadOnlyList<string> DamageTypes { get; }
    public IReadOnlyList<string> RangeBands { get; }
    public IReadOnlyList<string> DistanceBands { get; }
    public BestiaryCatalog(JsonElement root, IReadOnlyList<AdversaryTemplate> adversaries);
}

public sealed class CampaignCatalog
{
    public JsonElement Root { get; }
    public Dictionary<string, JsonElement> Cases { get; } // mutable dictionary, current type
    public string DataDir { get; }
    public CampaignCatalog(JsonElement root, Dictionary<string, JsonElement> cases, string? dataDir = null);
}
```

`CampaignCatalog` constructor sets `DataDir` to `Campaign.DefaultDataDir()` when `dataDir` is null or whitespace (`Campaign.cs:16-21`). `Cases` stays a mutable `Dictionary<string, JsonElement>` because that is the current public field.

`AdversaryTemplate` stays the current Entities type. Catalog load fills `BestiaryCatalog`; it does not change template fields.

### 2.8 ContentValidator inputs

`ContentValidator` holds no instance state. `ValidateDataDirectory` loads `skills.json` ids, `Bestiary.LoadBestiary`, every `data/cases/*.json` in ordinal path order, and campaign bonus clues.

### 2.9 Contract field bags (Catalog contracts)

These types keep current names, namespaces, mutability, and defaults. Catalog does not freeze them into records: current code mutates them in place.

**`MemberSnapshot`** (`Party.cs:19-70` fields and computed flags):

| Field | Default |
|---|---|
| `Name`, `HomeworldId`, `CareerId`, `CareerRankTitle`, `EquippedWeapon` | `""` |
| `Characteristics`, `Skills`, `ArmourByLocation`, `Conditions`, `ConsumableUses`, `CharacteristicAdvances`, `SkillAdvances`, `SkillTiers`, `TalentCounts` | empty dictionaries |
| `Talents`, `Traits`, `Gear`, `Blights`, `KnownPowers`, `SustainedPowers`, `Inventory`, `EquippedArmour`, `EquippedGear` | empty lists |
| `Disorders` | empty `List<Dictionary<string, object?>>` |
| `MaxWounds`, `Wounds` | `1` |
| `CriticalDamage`, `Corruption`, `Fracture`, `Xp`, `ArmourRating`, `XpTotal`, `XpSpent`, `ChannelRating`, `Fatigue`, `Crowns` | `0` |
| `MaxCriticalDamage` | `10` |
| `CareerRank` | `1` |
| `SparksMax`, `SparksCurrent` | `2` |
| `Sway` | `25` |
| `Psychic`, `LostToHollow`, `MindShattered` | `false` |

Computed: `XpAvailable => Math.Max(0, XpTotal - XpSpent)`; `Dead => CriticalDamage >= MaxCriticalDamage`; `Incapacitated => Wounds <= 0 \|\| Dead`; `LightlyWounded => !Incapacitated && Wounds < MaxWounds && CriticalDamage < 5`.

Existing methods that stay on the type: `Bonus`, `TakeDamage`, `ToDict`, `FromDict`. Catalog does not change their bodies.

**`DamageOutcome`**: `(WoundsLost, CriticalGained, CriticalDamage, Incapacitated, Dead)`.

**`PartyMember`**: `Id`, `Name`, `Role` default `"acolyte"`, `FormationSlot` default `"mid"`, `Active` default `true`, `Snapshot`.

**`RetinueParty`**: `MaxSize` default `Party.DefaultPartySize`, `Members`, `LeaderId`, `Seals`, `SharedStash`, `Notes`, `Flags`. Methods `ToDict`, `FromDict`, `MemberById`, `IndexOf` stay.

**`LoopCombatant`**: current public fields at `TacticalLoopTypes.cs:52-109`, including `WeaponDamageType` default `TacticalLoop.DefaultDamageType` (`"impact"`), `ReloadActions` default `2`, `Wp` default `30`, `MaxCriticalDamage` default `10`, `Facing` default `"n"`, `Alive` default `true`. `ToDictionary` / `FromJson` stay.

**Shell views** (`GameShellViews.cs`): `ShellScreen` enum (`Title`, `CharGen`, `Hub`, `Case`, `Battle`, `Epilogue`, `Load`, `Save`, `Loadout`, `SpendXp`, `Requisition`) and the current view classes `ShellOption`, `ShellPartyRow`, `ShellFactionRow`, `ShellCaseChoice`, `ShellTile`, `ShellInitiativeRow`, `ShellRosterRow`, `TitleView`, `CharGenView`, `HubView`, `CaseView`, `BattleView`, `ShellBattleAction`, `SpendXpView`, `LoadoutView`, `EpilogueView`. All remain mutable classes with the current defaults (`TitleView.Title = "Vesper Inquest"`, `TitleView.Subtitle = "The Emberreach Arc"`, and the other defaults in that file).

**`GameData`** is listed as a contract in §11.2. The type stays the loader object in §2.2. `Contracts/GameData.cs` holds the `GameData` type and indexer after the split; validate methods live in the validate files.

### 2.10 Process-wide caches (wrapped, not deleted)

Combat currently holds (`TacticalLoop.cs:44-47`):

- `TurnOrderCatalog? _cached`
- `TacticalCombatCatalog? _combatCatalog`
- `string? _combatCatalogDir`
- `string? _boundDataDir`

Grid currently holds (`TacticalGrid.cs:230`):

- `JsonElement? _cached`

Catalog wraps these in `CatalogStaticCache` with the same fields and the same write rules:

- `LoadTurnOrder(path: null)` stores `_cached`. `LoadTurnOrder(explicitPath)` does not (`TacticalLoop.cs:131-132`).
- `TacticalLoop.Catalog(catalog)` returns `catalog ?? _cached ?? LoadTurnOrder()` (`TacticalLoop.cs:135`).
- `BindDataDirectory` sets `_boundDataDir` (null when blank) and clears `_combatCatalog` and `_combatCatalogDir` (`TacticalLoop.cs:137-142`). It does not clear `_cached`.
- `CombatCatalog` caches by full path of the resolved directory (`TacticalLoop.cs:155-163`).
- `LoadTacticalMaps(path: null)` stores Grid `_cached`. Explicit path does not (`TacticalGrid.cs:261-262`).
- `TacticalGrid.Catalog(catalog)` returns `catalog ?? _cached ?? LoadTacticalMaps()` (`TacticalGrid.cs:266`).

`GameShell` ctor still calls `TacticalLoop.BindDataDirectory(_dataDir)` before loading catalogs (`GameShell.cs:111-112`).

### 2.11 Data files Catalog owns (content frozen)

Catalog owns these paths. The port does not edit them.

| Path | Top-level keys |
|---|---|
| `data/characteristics.json` | `$comment`, `base_value`, `allocation_points`, `allocation_step`, `max_allocation_per_characteristic`, `characteristics`, `difficulty` |
| `data/skills.json` | `$comment`, `untrained_penalty`, `trained_bonus`, `skills` |
| `data/homeworlds.json` | `$comment`, `homeworlds` |
| `data/careers.json` | `$comment`, `starting_xp`, `starting_sparks`, `advance_thresholds_xp`, `careers` |
| `data/weapons.json` | `$comment`, `armour_ratings`, `weapons` |
| `data/combat.json` | `$comment`, `starting_wounds`, `critical_damage`, `firing_modes`, `weapon_qualities`, `tactical_actions`, `lanterns_wrath`, `hit_locations`, `burst_location_progression` |
| `data/talents.json` | `$comment`, `talents` |
| `data/progression.json` | `$comment`, `career_ranks`, `characteristic_advance`, `skill_training`, `rank_titles`, `career_schemes` |
| `data/corruption.json` | `$comment`, `meter`, `min`, `max`, `thresholds`, `lost_at`, `stages`, `blights`, `duplicate_blight`, `max_blight_rerolls`, `purification` |
| `data/fracture.json` | `$comment`, `meter`, `min`, `max`, `thresholds`, `shattered_at`, `stages`, `severity_order`, `trauma`, `disorders`, `duplicate_disorder`, `fear_ratings`, `shock_roll`, `shock` |
| `data/powers.json` | `$comment`, `disciplines`, `powers` |
| `data/perils.json` | `$comment`, `sustained_penalty_per_power`, `focus_bonus_per_rating`, `doubles`, `casting_modes`, `hollow_ripples`, `hollow_backlash` |
| `data/sparks.json` | `$comment`, `starting_sparks_max`, `spend_cost`, `uses`, `burn` |
| `data/conditions.json` | `$comment`, `fatigue`, `conditions` |
| `data/armour.json` | `$comment`, `locations`, `armour` |
| `data/gear.json` | `$comment`, `encumbrance`, `gear` |
| `data/investigation.json` | `$comment`, `heat_bands`, `discretion`, `sway`, `availability_modifiers`, `item_availability`, `requisition`, `investigation`, `sample_case` |
| `data/criticals.json` | `$comment`, `damage_types`, `locations`, `wound_severity_bands`, `location_effects`, `damage_type_riders` |
| `data/shell_content.json` | `$comment`, `schema_version`, `default_lead_name`, `maps`, `dialogue`, `skirmishes`, `companions` |
| `data/iso_rooms.json` | `$comment`, `safehouse_id`, `rooms`, `bindings` |
| `data/chargen.json` | `$comment`, `characteristic_ids`, `skill_ids`, `talent_ids`, `gear_ids`, `field_issue`, `starting_loadouts`, `lcg`, `rules`, `homeworlds`, `backgrounds`, `careers`, `omens` |
| `data/bestiary.json` | `$comment`, `factions`, `threat_tiers`, `ai_roles`, `characteristic_ids`, `armour_locations`, `damage_types`, `range_bands`, `distance_bands`, `tactical_intents`, `encounter_budget`, `lcg`, `swarm`, `ai_intent`, `adversaries` |
| `data/downtime.json` | `$comment`, `cycle_days`, `lcg`, `hub_copy`, `hub_defaults`, `reputation`, `factions`, `safehouse_tiers`, `upgrades`, `actions`, `consumable_restock`, `rumors` |
| `data/turn_order.json` | `$comment`, `schema_version`, `lcg`, `player_factions`, `statuses`, `initiative`, `action_economy`, `movement`, `actions`, `reactions`, `combat`, `conditions`, `hazards`, `ai` |
| `data/tactical_maps.json` | `$comment`, `schema_version`, `coordinate_system`, `movement`, `facings`, `facing_vectors`, `terrain`, `range_bands`, `flanking`, `cover_rules`, `legend`, `maps` |
| `data/campaigns/emberreach_arc.json` | `$comment`, `id`, `title`, `briefing`, `chapters`, `ending_outcomes`, `epilogue_tiers` |
| `data/cases/ash_ledger.json` | `$comment`, `id`, `title`, `briefing`, `start_scene`, `clues`, `scenes` |
| `data/cases/cinder_choir.json` | same case keys |
| `data/cases/lantern_vault.json` | same case keys |

---

## 3. State machines

Catalog has no gameplay session. Two machines matter: directory load, and process-wide cache bind.

### 3.1 Directory load

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Binding: LoadFromDirectory(dataDir)
    Binding --> LoadingShellCatalogs: BindDataDirectory(dataDir)
    LoadingShellCatalogs --> LoadingGameData: chargen, downtime, bestiary, campaign, turn_order, tactical_maps loaded
    LoadingGameData --> ValidatingGameData: 20 GameData keys cloned
    ValidatingGameData --> Ready: all GameData validators succeed
    ValidatingGameData --> Failed: InvalidDataException / IO / JSON
    LoadingShellCatalogs --> Failed: loader exception
    Binding --> Failed: dataDir unusable
    Ready --> [*]
    Failed --> [*]
```

| State | Event | Guard | Next | Terminal |
|---|---|---|---|---|
| Idle | `LoadFromDirectory(dataDir)` | `dataDir` is the path the caller passed; Catalog does not substitute a default inside `GameData.LoadFromDirectory` | Binding | no |
| Binding | bind complete | same bind as `TacticalLoop.BindDataDirectory` | LoadingShellCatalogs | no |
| LoadingShellCatalogs | each facade load | files exist and validators pass | next load, then LoadingGameData | no |
| LoadingShellCatalogs | missing file / bad JSON / validator fail | — | Failed | yes (Failed) |
| LoadingGameData | 20 files read and cloned | each `{key}.json` exists | ValidatingGameData | no |
| LoadingGameData | missing file | — | Failed (`FileNotFoundException` or IO) | yes |
| ValidatingGameData | validator throws | — | Failed | yes |
| ValidatingGameData | all eight validators return | — | Ready | yes |
| Ready | — | `CatalogSet` fully populated | — | yes |
| Failed | — | no partial `CatalogSet` is returned | — | yes |

Standalone facade loads (`GameData.LoadFromDirectory` alone, `CharGen.LoadChargenData`, …) skip Binding unless the current method already binds. `GameData.LoadFromDirectory` does not bind and does not load chargen/bestiary/downtime/turn_order/maps.

`ContentValidator.ValidateDataDirectory` is a separate machine: Idle → LintingCases → Ready/Failed. It does not construct `CatalogSet`. Case files are visited in `StringComparer.Ordinal` path order (`ContentValidator.cs:15`).

### 3.2 Turn-order / maps / combat-catalog cache

```mermaid
stateDiagram-v2
    [*] --> Unbound
    Unbound --> Bound: BindDataDirectory(non-blank)
    Bound --> Bound: BindDataDirectory(other dir) / clears combat catalog cache
    Unbound --> TurnOrderCached: LoadTurnOrder(null)
    Bound --> TurnOrderCached: LoadTurnOrder(null)
    TurnOrderCached --> TurnOrderCached: LoadTurnOrder(null) reloads and replaces cache
    Unbound --> MapsCached: LoadTacticalMaps(null)
    Bound --> MapsCached: LoadTacticalMaps(null)
    Bound --> CombatCached: CombatCatalog()
    CombatCached --> Bound: BindDataDirectory (combat cache cleared)
    CombatCached --> CombatCached: CombatCatalog same full path
    CombatCached --> CombatCached: CombatCatalog different resolved dir reloads
```

| State | Event | Guard | Next |
|---|---|---|---|
| Unbound | `BindDataDirectory(dir)` | `dir` non-blank | Bound; combat cache cleared |
| Bound / Unbound | `BindDataDirectory(null or blank)` | — | Unbound; combat cache cleared |
| any | `LoadTurnOrder(null)` | default dir resolves | TurnOrderCached |
| any | `LoadTurnOrder(explicit)` | file loads | previous cache unchanged |
| any | `Catalog(null)` | `_cached` set | return cache, no IO |
| any | `Catalog(null)` | `_cached` null | `LoadTurnOrder()` |
| Bound | `CombatCatalog(null)` | bound dir contains `combat.json` | CombatCached for that full path |
| Unbound | `CombatCatalog(null)` | — | resolve `DefaultDataDir()`, then cache |
| CombatCached | `BindDataDirectory` | — | Bound or Unbound; `_combatCatalog` null |

There is no unload terminal other than process exit. Failed loads throw; they do not write a successful cache entry. Current `LoadTurnOrder` assigns `_cached` only after validate succeeds (`TacticalLoop.cs:129-132`).

---

## 4. Invariants

Each id is stable. Tests cite the id.

**Catalog-INV-01.** Catalog code never references Godot. `VesperInquest.Core` stays BCL-only.

**Catalog-INV-02.** Catalog never constructs or advances an RNG stream. Load and validate perform zero `RandInt` / `Next` / LCG steps.

**Catalog-INV-03.** `GameData.LoadFromDirectory` reads exactly these 20 files, in this order: characteristics, skills, homeworlds, careers, weapons, combat, talents, progression, corruption, fracture, powers, perils, sparks, conditions, armour, gear, investigation, criticals, shell_content, iso_rooms (`GameData.cs:30`).

**Catalog-INV-04.** Every `GameData` element is `RootElement.Clone()`. A loaded `GameData` remains usable after the parse document is disposed.

**Catalog-INV-05.** `GameData` key lookup is ordinal ignore-case (`GameData.cs:29`).

**Catalog-INV-06.** After a successful `LoadFromDirectory`, the eight validators have run in the order in §2.2. A failure in validator *n* means validators *n+1…* have not run.

**Catalog-INV-07.** `combat.starting_wounds` must be an object or load throws `InvalidDataException` with message `combat.json: needs 'starting_wounds' and 'critical_damage' objects` (`GameData.cs:119-121`). No Catalog API uses `starting_wounds` to build a character.

**Catalog-INV-08.** `GameData` load does not read `combat.tactical_actions` or `combat.lanterns_wrath`. Those keys may be present; their values are not copied into any typed Catalog field.

**Catalog-INV-09.** `combat.critical_damage.max` must be an int32 (`GameData.cs:122-123`). `combat.critical_damage.severe_threshold` is not required by `ValidateCatalogData`.

**Catalog-INV-10.** `hit_locations` is a non-empty list of bands covering 1..10 contiguously, each location one of the six ids, and the set of locations equals all six (`GameData.cs:127-152`).

**Catalog-INV-11.** Weapon `damage` matches `^(\d+)d(\d+)([+-]\d+)?$`. Weapon `type` is `melee` or `ranged`. Weapon `damage_type` is `impact`, `rending`, `energy`, or `explosive` (`GameData.cs:11-13`, `:98-112`).

**Catalog-INV-12.** Characteristic ids are unique; every characteristic has a non-empty `abbr`; `difficulty` is a non-empty object (`GameData.cs:50-61`).

**Catalog-INV-13.** Every skill `characteristic` is a known characteristic id (`GameData.cs:67-72`).

**Catalog-INV-14.** `GameData.ById` returns the first array element whose `id` string equals `entryId` (ordinal, case-sensitive). If none match, it throws `KeyNotFoundException` with message `unknown {kind}: '{entryId}'` (`GameData.cs:852-858`).

**Catalog-INV-15.** `DifficultyPenalty` lowercases the difficulty with `ToLowerInvariant` and reads `characteristics.difficulty.{name}.penalty`. Unknown names throw `ArgumentException` (`unknown difficulty: '{difficulty}'`) with param name `difficulty` (`GameData.cs:860-865`).

**Catalog-INV-16.** `ValidateShellContentData` re-reads `tactical_maps.json` and `bestiary.json` from `dataDir` for id checks (`GameData.cs:254-255`). Missing files throw `InvalidDataException` (`shell_content.json: missing {filename} for cross-reference checks`).

**Catalog-INV-17.** `dialogue.default_greeting` must contain `{npc}` (`GameData.cs:267-268`).

**Catalog-INV-18.** Skirmish object key equals skirmish `id`. Required skirmishes `title` and `hub` exist (`GameData.cs:277-288`, `:313-315`).

**Catalog-INV-19.** `companions.assigned_id` is on the roster; roster ids are unique; each companion has integer `seed_offset` (`GameData.cs:291-308`).

**Catalog-INV-20.** `ValidateIsoRoomsData` calls the current iso-room validator with `_files["iso_rooms"]` and `dataDir` (`GameData.cs:351`). Binding case/scene checks run because `dataDir` is non-null.

**Catalog-INV-21.** Investigation discretion bands cover `min..max` with no overlap; `default` sits inside that range; clue categories equal `{physical, testimony, ledger, hollow_trace}`; lead statuses equal `{uninvestigated, active, resolved, dead_end}` (`GameData.cs:417-510`).

**Catalog-INV-22.** Powers casting modes are exactly `{restrained, unrestrained, overdriven}`. Hollow Ripples and Hollow Backlash tables use `allowOver100: true` (`GameData.cs:632-657`). At least one ripple band has `escalate_to_perils` (`GameData.cs:658-659`).

**Catalog-INV-23.** `ValidatePowersData` does not require or read `ignore_armour` on Hollow Backlash rows.

**Catalog-INV-24.** Wound severity bands are contiguous from 1, at least two bands, unique ids, last band `instant_death: true`, earlier bands `instant_death: false`. `location_effects` covers all six hit locations. `damage_type_riders` names every damage type exactly once (`GameData.cs:154-221`).

**Catalog-INV-25.** Talent categories are `{Combat, Social, Lore, Stealth, Resilience}`. Talent tier is 1–3. Career ranks are numbered 1..n with contiguous xp; last rank `xp_max` is null (`GameData.cs:707-776`).

**Catalog-INV-26.** `progression.characteristic_advance.bonus_per_advance` is required to be an integer (`GameData.cs:783`). Catalog does not apply that bonus.

**Catalog-INV-27.** (amended) `TurnOrderRules.Parse` throws `TacticalLoopException` with the current codes and messages. Unknown action throws code `unknown_action`. Unknown reaction throws `unknown_reaction` (`TurnOrderRules.cs:53-64`). After EX-04 removal, Catalog `Require` throws the same type from Catalog contracts; the Combat facade may forward.

**Catalog-INV-28.** `TacticalLoop.ValidateTurnOrder` requires `schema_version == 1`; LCG `multiplier == 1664525`, `increment == 1013904223`, `modulus_mask == 4294967295`; statuses exactly `active, victory, defeat, retreated`; initiative `die_sides == 10`; tie-break exactly `initiative, agility, player_faction_first, unit_id` (`TacticalLoop.cs:235-258`). `fnv_offset` and `fnv_prime` must be numbers; this validator does not compare them to `Lcg.FnvOffset` / `Lcg.FnvPrime`.

**Catalog-INV-29.** `TurnOrderRules.Parse` does not itself enforce the LCG equality checks in INV-28. Those checks live in `ValidateTurnOrder`, which then constructs `TurnOrderCatalog(payload, TurnOrderRules.Parse(payload))` (`TacticalLoop.cs:331`).

**Catalog-INV-30.** `LoadTurnOrder(null)` writes `TacticalLoop._cached`. `LoadTurnOrder(non-null path)` does not (`TacticalLoop.cs:131-132`).

**Catalog-INV-31.** `LoadTacticalMaps(null)` writes `TacticalGrid._cached`. Explicit path does not (`TacticalGrid.cs:261-262`).

**Catalog-INV-32.** `ValidateTacticalMaps` returns a rewritten root whose maps include `_tiles` decoded from legend glyphs (`TacticalGrid.cs:408-410`). Callers of `LoadTacticalMaps` observe that rewritten element.

**Catalog-INV-33.** `BindDataDirectory` clears the combat-catalog cache and does not clear the turn-order cache (`TacticalLoop.cs:137-142`).

**Catalog-INV-34.** `TacticalCombatCatalog.Load` treats a missing file or `IOException` as a missing section and still returns a catalog (`TurnOrderRules.cs:401-410`, `:552-566`). `MaxCriticalDamage` falls back to 10.

**Catalog-INV-35.** `ContentValidator.ValidateDataDirectory` does not load `GameData`. It loads skill ids from `skills.json`, the bestiary, campaign clue ids, then each case file in ordinal path order (`ContentValidator.cs:8-16`).

**Catalog-INV-36.** Case choice clue / skill / adversary mismatches throw `InvalidOperationException` with the current message text (`ContentValidator.cs:42`, `:50`, `:61`, `:69`). Ending scenes without a debrief object throw (`ContentValidator.cs:73-76`).

**Catalog-INV-37.** `ShellContent.MapForCase` returns the case map when present and non-blank; otherwise `maps.default_case_map` (`ShellContent.cs:20-29`).

**Catalog-INV-38.** `ShellContent.MapForEncounter` returns `encounter.MapId` when non-empty; else conflict map; else `MapForCase` (`ShellContent.cs:31-41`).

**Catalog-INV-39.** `DialogueGreeting` returns the per-npc greeting when present and non-blank; otherwise `default_greeting` with `{npc}` replaced using ordinal comparison (`ShellContent.cs:43-52`).

**Catalog-INV-40.** `SkirmishStartMessage` returns `start_message` when present and non-blank; otherwise the briefing (`ShellContent.cs:70-78`).

**Catalog-INV-41.** `CharGen.LoadChargenData` clones the root, runs `ValidateChargenData`, and returns `CharGenCatalog`. `characteristic_ids` must equal `mel, mrk, str, tgh, agil, int, per, wp, prs` in that order (`CharGen.cs:107-114`). Chargen LCG keys must be numbers; they are not compared to `Lcg.*` constants (`CharGen.cs:133-135`).

**Catalog-INV-42.** `Downtime.LoadDowntime` validates then returns `DowntimeCatalog`. Reputation spans -100..100; tiers run `hunted` … `sworn_ally` (`Downtime.cs:340-363`). Downtime LCG keys include `cycle_mix` and must be numbers (`Downtime.cs:322-326`).

**Catalog-INV-43.** `Bestiary.LoadBestiary` validates then returns `BestiaryCatalog`. `characteristic_ids` match the nine chargen ids in order. `armour_locations` equal `head, body, left_arm, right_arm, left_leg, right_leg` in that order (`Bestiary.cs:166-170`).

**Catalog-INV-44.** `Campaign.LoadCampaign` loads `campaigns/emberreach_arc.json` by default, requires chapter types `case, downtime, case, downtime, case, epilogue`, loads each case through `CaseEngine.LoadCase`, and stores cloned case elements on `CampaignCatalog.Cases` (`Campaign.cs:179-221`, `:276-284`).

**Catalog-INV-45.** `IsoRoomCatalog.Load` clones, validates, and returns the root. It does not build `IsoRoomView` (`IsoRoomLayout.cs:17-24`).

**Catalog-INV-46.** `CatalogLoader.LoadFromDirectory` loads catalogs in `GameShell` ctor order: bind, chargen, downtime, bestiary, campaign (with that bestiary), turn order, tactical maps, `GameData`, `ShellContent.FromGameData` (`GameShell.cs:111-123`). It then loads `TacticalCombatCatalog` for the same directory. It does not call `ContentValidator`.

**Catalog-INV-47.** A failed load returns no `CatalogSet`. Exceptions keep current types: `InvalidDataException`, `TacticalLoopException`, `TacticalGridException`, `CharGenException`, `DowntimeException`, `BestiaryException`, `CampaignException`, `CaseEngineException`, `JsonException`, `IOException`, `FileNotFoundException`.

**Catalog-INV-48.** `GameData.LoadFromDirectory` does not call `ContentValidator.ValidateDataDirectory`.

**Catalog-INV-49.** JsonHelpers missing-property behaviour stays as §2.3. The port does not tighten `BoolOr` or `IntMap`.

**Catalog-INV-50.** Data files under `data/` are byte-identical to the current tree after the Catalog port. Catalog extraction does not rewrite catalogs.

**Catalog-INV-51.** (amended) `MemberSnapshot.LightlyWounded` still hardcodes `CriticalDamage < 5` (`Party.cs:69`). Entities implements that computed property on the Catalog contract type.

**Catalog-INV-52.** Contract types keep current default field values listed in §2.9.

**Catalog-INV-53.** Every Catalog `.cs` file is ≤ 400 physical lines after extraction.

**Catalog-INV-54.** Public facade type names and method signatures listed in §5 remain callable from existing tests without a flag day.

**Catalog-INV-55.** `perils.json` may contain `ignore_armour`; Catalog load succeeds with those keys present and does not surface them on a typed field.

---

## 5. Public API header

Namespaces: existing types stay in `VesperInquest.Core`. New types `CatalogSet`, `CatalogLoader`, `CatalogPaths`, `CatalogStaticCache` live in `VesperInquest.Core.Catalog`. Nullable enabled.

Error column lists exceptions the current implementation throws. Messages stay byte-identical.

### 5.1 CatalogLoader / CatalogSet / CatalogPaths

```csharp
namespace VesperInquest.Core.Catalog;

public static class CatalogLoader
{
    public static CatalogSet LoadFromDirectory(string dataDir);
}

public static class CatalogPaths
{
    public static string DefaultDataDir();
}

public static class CatalogStaticCache
{
    public static void BindDataDirectory(string? dataDir);
    public static TurnOrderCatalog Catalog(TurnOrderCatalog? catalog);
    public static JsonElement Maps(JsonElement? catalog);
    public static TacticalCombatCatalog CombatCatalog(string? dataDir = null);
}
```

**`CatalogLoader.LoadFromDirectory(string dataDir)`**

- Pre: `dataDir` is the directory that contains the catalog files. Null/empty is not given a default here.
- Post: returns a `CatalogSet` whose properties are the objects §2.1 names, loaded in INV-46 order. `DataDir` equals `dataDir`. `IsoRooms` equals `GameData["iso_rooms"]`. `TacticalCombat` equals `TacticalCombatCatalog.Load(dataDir)`.
- Errors: any error from the facade loads in that order. First failure wins. No `CatalogSet` is returned.

**`CatalogPaths.DefaultDataDir()`**

- Pre: none.
- Post: walks `AppContext.BaseDirectory` parents until `data/cases/ash_ledger.json` exists; returns that `data` directory.
- Errors: `FileNotFoundException` with message `could not locate data/cases/ash_ledger.json from ` + `AppContext.BaseDirectory` (`CaseEngine.cs:132`).

**`CatalogStaticCache.BindDataDirectory(string? dataDir)`**

- Pre: none.
- Post: same writes as `TacticalLoop.BindDataDirectory` (INV-33).
- Errors: none.

**`CatalogStaticCache.Catalog` / `Maps` / `CombatCatalog`**

- Pre: none.
- Post: same as current `TacticalLoop.Catalog`, `TacticalGrid.Catalog`, `TacticalLoop.CombatCatalog`.
- Errors: same as those methods (missing default dir, validate failures).

### 5.2 GameData

```csharp
public sealed class GameData
{
    public JsonElement this[string key] { get; }
    public static GameData LoadFromDirectory(string dataDir);
    public void ValidateCatalogData();
    public void ValidateProgressionData();
    public void ValidateAfflictionData();
    public void ValidatePowersData();
    public void ValidateSparksGearData();
    public void ValidateInvestigationData();
    public void ValidateShellContentData(string dataDir);
    public void ValidateIsoRoomsData(string dataDir);
    public static JsonElement ById(JsonElement collection, string entryId, string kind = "entry");
    public int DifficultyPenalty(string difficulty);
}
```

**`LoadFromDirectory(string dataDir)`**

- Pre: `dataDir` points at a directory. The method concatenates `key + ".json"`.
- Post: 20 clones stored; validators run; returns the instance.
- Errors: `FileNotFoundException` / IO if a file is missing; `JsonException` if JSON is invalid; `InvalidDataException` from validators; `KeyNotFoundException` if a validator indexes a missing key.

**Indexer `this[string key]`**

- Pre: instance is loaded.
- Post: cloned element for that key.
- Errors: `KeyNotFoundException` if the key was not loaded.

**Validate methods**

- Pre: instance constructed by the loader (or an equivalent `_files` fill). Public today, so tests may call them after load.
- Post: return void on success; `_files` unchanged.
- Errors: `InvalidDataException` with the current message strings in `GameData.cs`.

**`ById` / `DifficultyPenalty`**: INV-14, INV-15.

### 5.3 JsonHelpers

Signatures in §2.3. No throws beyond what `JsonElement` accessors throw. Missing properties do not throw.

### 5.4 ShellContent

Signatures in §2.4.

**`FromGameData(GameData data)`**

- Pre: `data["shell_content"]` exists (true after `LoadFromDirectory`).
- Post: `Root` is that element.
- Errors: indexer miss.

**`MapForCase` / `MapForEncounter` / `DialogueGreeting`**: INV-37–39. Missing required strings throw `InvalidDataException` (`missing '{key}'`).

**`Skirmish(string id)`**

- Errors: `InvalidDataException` `shell_content.json: missing skirmish '{id}'`.

**`CompanionById(string id)`**

- Errors: `InvalidDataException` `shell_content.json: unknown companion '{id}'`.

**`SkirmishRecruits`**: missing defaults/recruits returns empty list, not an error (`ShellContent.cs:80-85`).

### 5.5 TurnOrderRules and TacticalCombatCatalog

Signatures in §2.5 and §2.6.

**`TurnOrderRules.Parse`**

- Pre: payload is the turn_order root (clone).
- Post: immutable rules object. Does not write caches.
- Errors: `TacticalLoopException` with codes `invalid_payload`, `invalid_lcg`, `invalid_initiative`, `invalid_economy`, `invalid_movement`, `invalid_actions`, `invalid_reactions`, `invalid_combat`, `invalid_conditions`, `invalid_hazards`, `invalid_ai`.

**`Action` / `Reaction`**: INV-27.

**`TacticalCombatCatalog.Load(string dataDir)`**

- Pre: `dataDir` is a directory path.
- Post: parsed catalog; missing files become empty/default sections (INV-34).
- Errors: non-`IOException` failures from read/parse propagate.

**`Parse`**: never throws for missing sections; uses defaults.

### 5.6 ContentValidator

```csharp
public static class ContentValidator
{
    public static void ValidateDataDirectory(string dataDir);
    public static void ValidateCaseFile(string path, HashSet<string> skills, BestiaryCatalog bestiary, HashSet<string>? knownClues = null);
}
```

**`ValidateDataDirectory`**

- Pre: `dataDir` contains `skills.json`, `bestiary.json`, `cases/`, and optionally `campaigns/emberreach_arc.json`.
- Post: every case file passes `ValidateCaseFile`. Returns void.
- Errors: IO/JSON; bestiary load errors; `CaseEngine` validation errors; `InvalidOperationException` from clue/skill/adversary/debrief checks.

**`ValidateCaseFile`**

- Pre: `path` readable; `skills` and `bestiary` provided.
- Post: case validated. If `knownClues` is null, clue ids come from that case's `clues` object only (`ContentValidator.cs:25-27`).
- Errors: as above. `Directory.GetFiles` is not used here.

### 5.7 Facade loaders that remain on current types

These keep current signatures. After Q1, bodies forward to Catalog.

```csharp
public static class CharGen
{
    public static string DefaultDataDir();
    public static CharGenCatalog LoadChargenData(string? path = null);
    public static void ValidateChargenData(JsonElement payload);
}

public static class Downtime
{
    public static string DefaultDataDir();
    public static DowntimeCatalog LoadDowntime(string? path = null);
    public static DowntimeCatalog LoadDowntimeFromDirectory(string dataDir);
    public static DowntimeCatalog ValidateDowntime(JsonElement payload);
}

public static class Bestiary
{
    public static string DefaultDataDir();
    public static BestiaryCatalog LoadBestiary(string? path = null);
    public static BestiaryCatalog ValidateBestiary(JsonElement payload);
}

public static class Campaign
{
    public static CampaignCatalog LoadCampaign(string? path = null, string? dataDir = null, BestiaryCatalog? bestiary = null);
    public static CampaignCatalog ValidateCampaign(JsonElement payload, string? dataDir = null, BestiaryCatalog? bestiary = null);
}

public static partial class TacticalLoop
{
    public static string DefaultDataDir();
    public static TurnOrderCatalog LoadTurnOrder(string? path = null);
    public static TurnOrderCatalog Catalog(TurnOrderCatalog? catalog);
    public static void BindDataDirectory(string? dataDir);
    public static TacticalCombatCatalog CombatCatalog(string? dataDir = null);
    public static TurnOrderCatalog ValidateTurnOrder(JsonElement payload);
}

public static class TacticalGrid
{
    public static string DefaultDataDir();
    public static JsonElement LoadTacticalMaps(string? path = null);
    public static JsonElement Catalog(JsonElement? catalog);
    public static JsonElement ValidateTacticalMaps(JsonElement payload);
}

public static class IsoRoomCatalog
{
    public const string FileName = "iso_rooms.json";
    public const string SafehouseRoomId = "emberreach_safehouse";
    public static JsonElement Load(string dataDir);
    public static void Validate(JsonElement root, string? dataDir = null);
}
```

**Null path rule:** `path ?? Path.Combine(DefaultDataDir(), fileName)` using *that type's* current `DefaultDataDir` marker file.

**`IsoRoomCatalog.Load`**

- Pre: `dataDir` non-null (current signature has no default).
- Post: validated clone of `iso_rooms.json`.
- Errors: IO/JSON; `InvalidDataException` from `Validate`.

**`IsoRoomCatalog.Validate(root, dataDir: null)`** skips case/scene binding checks (`IsoRoomLayout.cs:48`). Non-null `dataDir` loads case scenes from `dataDir/cases`.

### 5.8 Contract types

Public members stay the current members of `MemberSnapshot`, `DamageOutcome`, `PartyMember`, `RetinueParty`, `LoopCombatant`, and the shell view types. Field bags live in Catalog contracts. Behaviour methods stay on `partial` types owned by Entities, Combat, or Grid. Preconditions stay those of the current methods (`TakeDamage` with `amount <= 0` returns a no-op outcome; `LoopCombatant.FromJson` requires id and faction). Catalog extraction does not change those contracts.

---

## 6. File plan

Hard ceiling: 400 physical lines per `.cs` file. JSON catalogs are exempt. Estimates are physical lines after the split.

Data files stay at current paths, Catalog-owned, unchanged (29 files, §2.11).

### 6.1 New and moved Catalog sources

| Path | Responsibility | Est. lines | Mapped from |
|---|---|---:|---|
| `src/VesperInquest.Core/Catalog/CatalogSet.cs` | Immutable loaded-catalog bundle | 40 | new (§11.2) |
| `src/VesperInquest.Core/Catalog/CatalogLoader.cs` | `LoadFromDirectory` orchestration in shell order | 80 | new; `GameShell.cs:111-123` |
| `src/VesperInquest.Core/Catalog/CatalogPaths.cs` | Shared default-dir walker for ash_ledger marker | 30 | new; mirrors `CaseEngine.DefaultDataDir` |
| `src/VesperInquest.Core/Catalog/CatalogStaticCache.cs` | Wrap turn-order, maps, combat-catalog statics | 90 | `TacticalLoop.cs:44-47,126-163`; `TacticalGrid.cs:230,257-266` |
| `src/VesperInquest.Core/Catalog/CatalogJson.cs` | Read file, parse, clone helpers | 40 | shared load pattern |
| `src/VesperInquest.Core/Catalog/GameDataLoad.cs` | 20-key load + validate call order | 50 | `GameData.cs:27-45` |
| `src/VesperInquest.Core/Catalog/Contracts/GameData.cs` | `GameData` type, indexer, `ById`, `DifficultyPenalty` | 50 | `GameData.cs:9-25,852-865` |
| `src/VesperInquest.Core/Catalog/JsonHelpers.cs` | `JsonHelpers` | 40 | `GameData.cs:1031-1060` |
| `src/VesperInquest.Core/Catalog/GameDataValidateHelpers.cs` | Require/UniqueIds/thresholds/stages/d100 helpers | 180 | `GameData.cs:867-1028` |
| `src/VesperInquest.Core/Catalog/GameDataValidateCatalog.cs` | characteristics through weapons + combat header | 140 | `GameData.cs:47-125` |
| `src/VesperInquest.Core/Catalog/GameDataValidateCriticals.cs` | hit locations + criticals tables | 140 | `GameData.cs:127-236` |
| `src/VesperInquest.Core/Catalog/GameDataValidateProgression.cs` | talents + progression | 160 | `GameData.cs:706-849` |
| `src/VesperInquest.Core/Catalog/GameDataValidateAffliction.cs` | corruption + fracture | 60 | `GameData.cs:662-704` |
| `src/VesperInquest.Core/Catalog/GameDataValidatePowers.cs` | powers + perils | 90 | `GameData.cs:583-660` |
| `src/VesperInquest.Core/Catalog/GameDataValidateSparksGear.cs` | sparks, conditions, armour, gear | 70 | `GameData.cs:524-581` |
| `src/VesperInquest.Core/Catalog/GameDataValidateInvestigation.cs` | investigation + availability | 120 | `GameData.cs:416-522` |
| `src/VesperInquest.Core/Catalog/GameDataValidateShell.cs` | shell_content cross-refs | 200 | `GameData.cs:238-414` |
| `src/VesperInquest.Core/Catalog/GameDataValidateIsoRooms.cs` | forward to iso-room validate | 20 | `GameData.cs:350-351` |
| `src/VesperInquest.Core/Catalog/TurnOrderRules.cs` | `TurnOrderRules` type, lookups, `Parse` entry | 90 | `TurnOrderRules.cs:6-75` |
| `src/VesperInquest.Core/Catalog/TurnOrderRulesParse.cs` | `Parse` body and JSON helpers | 240 | `TurnOrderRules.cs:76-296` |
| `src/VesperInquest.Core/Catalog/TurnOrderRulesTypes.cs` | turn-order records | 80 | `TurnOrderRules.cs:298-361` |
| `src/VesperInquest.Core/Catalog/TurnOrderRulesCombat.cs` | `TacticalCombatCatalog` + combat records | 250 | `TurnOrderRules.cs:363-588` |
| `src/VesperInquest.Core/Catalog/TurnOrderCatalogLoad.cs` | `ValidateTurnOrder` + `LoadTurnOrder` body | 140 | `TacticalLoop.cs:126-133,235-332` |
| `src/VesperInquest.Core/Catalog/TacticalMapsLoad.cs` | load + `ValidateTacticalMaps` | 180 | `TacticalGrid.cs:257-411` |
| `src/VesperInquest.Core/Catalog/IsoRoomsLoad.cs` | `IsoRoomCatalog.Load` + `Validate` + room checks | 160 | `IsoRoomLayout.cs:9-69,948-1032` |
| `src/VesperInquest.Core/Catalog/ChargenCatalogLoad.cs` | chargen load + `ValidateChargenData` | 200 | `CharGen.cs:98-273` |
| `src/VesperInquest.Core/Catalog/DowntimeCatalogLoad.cs` | downtime load + `ValidateDowntime` | 180 | `Downtime.cs:292-297,316-472` |
| `src/VesperInquest.Core/Catalog/BestiaryCatalogLoad.cs` | bestiary load + `ValidateBestiary` | 180 | `Bestiary.cs:141-297` |
| `src/VesperInquest.Core/Catalog/CampaignCatalogLoad.cs` | campaign load + `ValidateCampaign` | 140 | `Campaign.cs:179-285` |
| `src/VesperInquest.Core/Catalog/ContentValidator.cs` | case directory lint | 130 | `ContentValidator.cs` (125) |
| `src/VesperInquest.Core/Catalog/ShellContent.cs` | typed shell_content reader | 120 | `ShellContent.cs` (117) |
| `src/VesperInquest.Core/Catalog/Contracts/MemberSnapshot.cs` | `MemberSnapshot` + `DamageOutcome` field bags | 160 | `Party.cs:9-228` (Q3, Stage 3R) |
| `src/VesperInquest.Core/Catalog/Contracts/RetinueParty.cs` | `PartyMember` + `RetinueParty` field bags | 80 | `Party.cs:230-332` (Q3, Stage 3R) |
| `src/VesperInquest.Core/Catalog/Contracts/LoopCombatant.cs` | `LoopCombatant` field bag only | 120 | `TacticalLoopTypes.cs:52-110` (Q3, Stage 3R) |
| `src/VesperInquest.Core/Catalog/Contracts/ShellViews.cs` | `ShellScreen` + view DTOs | 320 | `GameShellViews.cs` (312) (Q3) |
| `src/VesperInquest.Core/Catalog/Contracts/TurnOrderCatalog.cs` | `TurnOrderCatalog` type | 20 | `TacticalLoopTypes.cs:12-21` (Q6) |
| `src/VesperInquest.Core/Catalog/Contracts/AttackResults.cs` | Attack / hit / reaction / crit DTOs | 360 | `TacticalLoopResults.cs` (Stage 3R C05) |
| `src/VesperInquest.Core/Catalog/Contracts/EncounterResults.cs` | Action / begin / AI / retreat DTOs | 280 | `TacticalLoopResults.cs` (Stage 3R C05) |
| `src/VesperInquest.Core/Catalog/Contracts/TacticalEncounterState.cs` | Encounter field bag | 50 | `TacticalLoopTypes.cs:295-332` |
| `src/VesperInquest.Core/Catalog/Contracts/GridBoard.cs` | `GridUnit` + `TacticalBoard` field bags | 80 | `TacticalGrid.cs:11-121` (Stage 3R C18) |
| `src/VesperInquest.Core/Catalog/Contracts/SharedExceptions.cs` | `TacticalLoopException`, `DowntimeException`, `SaveLoadException`, `TacticalGridException` | 60 | current exception types |
| `src/VesperInquest.Core/Catalog/Contracts/SaveCoerce.cs` | Pure `Str`/`Int`/`Bool`/rename helpers | 180 | `SaveLoad.cs` helpers (step 8b) |
| `src/VesperInquest.Core/Catalog/Contracts/CaseEncounter.cs` | `CaseEncounter` field bag | 20 | `CaseEngine.cs:11-18` |

Largest planned Catalog file: `Contracts/AttackResults.cs` at ~360 lines. If a contract file would exceed 400, split it without renaming types.

### 6.2 Facades at current paths (until owners delete them)

| Path | After Catalog step 1 | Owner of the path today |
|---|---|---|
| `src/VesperInquest.Core/GameData.cs` | Facade forwarding to Catalog `GameData` / validate partials. ≤ 40 lines. Then deleted when nothing needs the path. | Catalog |
| `src/VesperInquest.Core/TurnOrderRules.cs` | Facade / type forwarders. ≤ 40 lines. | Catalog |
| `src/VesperInquest.Core/ContentValidator.cs` | Facade to `Catalog/ContentValidator.cs`. ≤ 20 lines. | Catalog |
| `src/VesperInquest.Core/ShellContent.cs` | Facade to `Catalog/ShellContent.cs`. ≤ 20 lines. | Catalog |

Catalog step 1 may rewrite Catalog-owned current paths (`GameData.cs`, `TurnOrderRules.cs`, `ContentValidator.cs`, `ShellContent.cs`) plus new `Catalog/` files. Stage 3R EX-CONTRACT also allows Catalog step 1 to convert listed contract types in `Party.cs`, `TacticalLoopTypes.cs`, `GameShellViews.cs`, and `TacticalGrid.cs` to `partial` field bags. Other owners thin their load methods in their own steps (Q1).

### 6.3 File count after Catalog rewrite

- 29 data files (unchanged)
- 36 Catalog `.cs` files in §6.1
- 4 facade `.cs` files in §6.2 (temporary)

**Planned Catalog source files: 40** (36 + 4 facades). Largest: `Contracts/ShellViews.cs` (~320).

If Q3 is resolved by leaving contract types in their current files until those owners move them, Catalog step 1 omits the five contract files and the largest file becomes `TurnOrderRulesCombat.cs` (~250). The target tree after the full port still includes the contract files.

---

## 7. Determinism

Catalog touches **no RNG streams**. It performs no draws. Draw order of Shell, Encounter, InitiativeSide, Chargen, Downtime, BestiaryBudget, LegacyShellRandom, and InjectedRandom is unchanged because Catalog does not call them.

Catalog *reads* LCG constant blocks:

| Catalog | What is checked | Execution still uses |
|---|---|---|
| `turn_order.json` `lcg` | numbers present; multiplier / increment / modulus_mask equal shared constants (`TacticalLoop.cs:239-244`) | `Lcg.LcgNext` / `Lcg.Fnv1a32` |
| `chargen.json` `lcg` | five keys are numbers (`CharGen.cs:133-135`) | chargen LCG helpers |
| `downtime.json` `lcg` | six keys including `cycle_mix` are numbers (`Downtime.cs:322-326`) | downtime `LcgRng` |
| `bestiary.json` `lcg` | current `ValidateBestiary` rules | bestiary budget LCG |

`TurnOrderRules.Lcg` stores the JSON numbers. `TacticalLoop.LcgMask` reads `Rules.Lcg.ModulusMask` (`TacticalLoop.cs:217-218`). `LcgNext` ignores catalog numbers and calls `Lcg.LcgNext` after ensuring a catalog is loaded (`TacticalLoop.cs:220-223`). The port keeps that split.

Iso-room fallback FNV stays in Grid (Q7).

Golden transcript byte-identity does not depend on Catalog drawing dice. It depends on Catalog returning the same validated data and the same cache behaviour so later subsystems take the same branches.

---

## 8. Behaviour preservation

The Catalog port is a move. Public names, return values, exception types, exception messages, cache writes, and unread keys stay the same.

### 8.1 Load and validate behaviour that must stay identical

1. `GameData.LoadFromDirectory` 20-key order and eight-validator order (`GameData.cs:27-45`).
2. Clone-on-load (`GameData.cs:33`).
3. Ordinal ignore-case key dictionary (`GameData.cs:29`).
4. Every `InvalidDataException` message currently thrown by `GameData` validators.
5. `ValidateShellContentData` re-reads maps and bestiary from disk (`GameData.cs:254-255`).
6. `ValidateIsoRoomsData` passes `dataDir` through (`GameData.cs:351`).
7. `GameData.LoadFromDirectory` does not call `ContentValidator`.
8. `ContentValidator` case file order, clue union across all cases plus campaign `bonus_clues`, and `InvalidOperationException` messages (`ContentValidator.cs:8-98`).
9. `ShellContent` map / greeting / skirmish / companion lookup rules, including empty `MapId` fall-through (`ShellContent.cs:20-108`).
10. `TurnOrderRules.Parse` defaults (`IntOr`, `BoolOr`, missing `schema_version` → 0) (`TurnOrderRules.cs:196-239`).
11. `ValidateTurnOrder` locked constants and required action/reaction/condition/AI ids (`TacticalLoop.cs:10-19`, `:235-332`).
12. Cache write rules INV-30, INV-31, INV-33.
13. `ValidateTacticalMaps` rewrite that injects `_tiles` (`TacticalGrid.cs:408-410`).
14. `TacticalCombatCatalog` missing-file / `IOException` fallback (INV-34).
15. Chargen / downtime / bestiary / campaign / iso-room load+validate results and exception codes.
16. `Campaign.LoadCampaign` passes the already-loaded bestiary from `GameShell` (`GameShell.cs:118-119`) so campaign validation does not reload a different bestiary.
17. `GameShell` ctor companion checks after `ShellContent.FromGameData` (`GameShell.cs:124-127`) stay Session behaviour; Catalog still returns the same `ShellContent`.
18. JsonHelpers loose missing-property behaviour.
19. Data files unchanged (INV-50).
20. Contract field defaults and `LightlyWounded` `< 5`.

### 8.2 Known bugs preserved (blueprint §12) that fall in Catalog

Do not fix these.

| Id | Bug | Evidence in Catalog-owned or Catalog-loaded files |
|---|---|---|
| B01 | Lantern's Wrath enabled in data, unread by C# | `data/combat.json:59-62`. `GameData.ValidateCatalogData` never reads `lanterns_wrath`. |
| B02 | `combat.tactical_actions` unimplemented and unread | `data/combat.json:38-57`. No Catalog reader. |
| B03 | Aim bonuses live in `turn_order.json`; `combat.json` `tactical_actions.half_aim/full_aim` unread | `data/turn_order.json` actions `aim_half` / `aim_full`; `data/combat.json:39-44`. Catalog loads both files and does not reconcile them. |
| B07 | Hollow Backlash `ignore_armour: true` unread by C# | `data/perils.json:159`, `:207`, `:215`, `:231`, `:247`. `ValidatePowersData` does not read the key (`GameData.cs:583-660`). |
| B22 | `combat.severe_threshold` unread by combat; `LightlyWounded` hardcodes `< 5` | `data/combat.json:11`. `GameData.cs:120-123` requires `critical_damage` object and integer `max` only. Contract `LightlyWounded` stays `CriticalDamage < 5` (`Party.cs:69`). |
| B23 | `combat.starting_wounds` validated, unused to build characters | `GameData.cs:119-121`; `data/combat.json:3-8`. Chargen wounds still come from `chargen.json`. |
| B24 | Two condition catalogs (`conditions.json` vs `turn_order.json`) | `GameData` loads `conditions.json`; `TurnOrderRules` parses `turn_order.json` `conditions`. Catalog does not merge them. |
| B33 | Process-wide static catalogs | `TacticalLoop.cs:44-47`; `TacticalGrid.cs:230`; `GameShell.cs:112`. Wrapped, not deleted. |
| B40 | Hardcoded hit-location / firing-mode / burst fallbacks on `IOException` | Catalog-owned half: `TacticalCombatCatalog.TryLoad` swallows `IOException` (`TurnOrderRules.cs:552-566`) and `Parse` supplies empty charts / max 10 (`TurnOrderRules.cs:414-418`). Combat/Rules keep the hardcoded fallback tables (`TacticalLoop.cs:23-42`; `TacticalLoopCombat.cs:13-27`). |

Bugs that Catalog data participates in but whose runtime lives elsewhere (B04–B06, B08–B21, B25–B32, B34–B39, B41–B48) are not Catalog fixes. Catalog keeps loading the same bytes those systems already read.

### 8.3 Explicit non-goals

- Do not implement Lantern's Wrath or `tactical_actions`.
- Do not start using `starting_wounds` or `severe_threshold`.
- Do not read `ignore_armour`.
- Do not merge condition catalogs.
- Do not delete static caches.
- Do not make `TacticalCombatCatalog.Load` throw on missing `combat.json`.
- Do not make `LoadTurnOrder(explicit path)` update `_cached`.
- Do not call `ContentValidator` from `GameData.LoadFromDirectory`.
- Do not refresh the golden transcript.

---

## 9. Test hooks

Catalog is fully testable headless. No Godot. Tests use a temp directory of JSON files or the repo `data/` tree.

### 9.1 Seams

| Seam | How to use it |
|---|---|
| `CatalogLoader.LoadFromDirectory(tempDir)` | Happy-path bundle; copy repo `data/` into temp to mutate one file. |
| `GameData.LoadFromDirectory` | Isolate the 20-key loader from chargen/bestiary/maps. |
| Public `Validate*` methods on `GameData` | Call after load, or load then mutate is not possible (clones); instead write a temp catalog missing one key. |
| `TurnOrderRules.Parse` vs `TacticalLoop.ValidateTurnOrder` | Parse accepts a payload that validate rejects (INV-29). |
| `TacticalCombatCatalog.Parse(default, default, default)` | Pure function; no IO. Assert defaults. |
| `TacticalCombatCatalog.Load(emptyDir)` | Missing files → defaults, no throw. |
| `CharGen.ValidateChargenData` / `Downtime.ValidateDowntime` / `Bestiary.ValidateBestiary` / `Campaign.ValidateCampaign` / `TacticalGrid.ValidateTacticalMaps` / `IsoRoomCatalog.Validate` | Pure-enough: pass `JsonElement` clones. Campaign validate needs a data dir with case files. |
| `ContentValidator.ValidateCaseFile` | Pass explicit skill set, bestiary, clue set. No directory walk. |
| `CatalogStaticCache` / current `BindDataDirectory` | Bind dir A, load combat catalog, bind dir B, assert reload. `LoadTurnOrder(explicit)` must not change `Catalog(null)`. |
| Facade methods | Existing tests keep calling `GameData.LoadFromDirectory`, `ShellContent.FromGameData`, `ContentValidator.ValidateDataDirectory`. |
| `JsonHelpers` | Feed hand-built `JsonElement` values. |

Fakes: a temp data directory is the fake. No interface is required for IO during the port because current loaders already take paths. Do not introduce a virtual file system unless a test cannot otherwise inject a missing file.

### 9.2 Key behaviours a QA lead should lock down

1. Load the shipped `data/` directory through `CatalogLoader` and through the current `GameShell` ctor path; both succeed.
2. `GameData` contains exactly the 20 keys; `chargen` is not a `GameData` key.
3. Removing `combat.starting_wounds` fails load with the current message (B23 lock).
4. Removing or altering `lanterns_wrath` / `tactical_actions` does not fail `GameData` load (B01/B02 lock).
5. `turn_order.json` with a wrong LCG multiplier fails `ValidateTurnOrder` with `invalid_lcg`.
6. `LoadTurnOrder(null)` then `LoadTurnOrder(otherPath)` leaves `Catalog(null)` equal to the first default load.
7. `BindDataDirectory` forces the next `CombatCatalog()` to read the bound directory.
8. `LoadTacticalMaps` result maps contain `_tiles`.
9. `ShellContent` maps, greetings, skirmish recruits, and companion ids match `tests/VesperInquest.Tests/ShellContentTests.cs` current expects.
10. `ContentValidator.ValidateDataDirectory` on shipped data succeeds; a case choice with an unknown skill fails with the current `InvalidOperationException` text.
11. `IsoRoomCatalog.Validate(root, dataDir: null)` skips case binding checks; with `dataDir` it rejects unknown case/scene bindings.
12. `TacticalCombatCatalog.Load` on a directory with no `combat.json` returns `MaxCriticalDamage == 10`.
13. `DifficultyPenalty("ROUTINE")` equals `DifficultyPenalty("routine")`; unknown difficulty throws `ArgumentException`.
14. `ById` unknown id throws `KeyNotFoundException` with the kind string.
15. Chargen `characteristic_ids` out of order fails with `invalid_characteristics`.
16. Campaign chapter order other than case/downtime/case/downtime/case/epilogue fails.
17. Golden transcript `--check-golden` stays byte-identical after the Catalog port.
18. Content lint tests still pin shipped counts (talents 24, armour 12, gear 14, and the other windows in `ContentLintTests.cs`).
19. No Catalog test starts Godot.
20. Architecture: Catalog folder does not reference Godot; after the full port, Catalog does not reference other subsystem folders except the temporary facade edges in Q2.

### 9.3 What not to test as a Catalog change

Do not add tests that require Lantern's Wrath, `tactical_actions`, `starting_wounds` character build, or `ignore_armour` application. Those behaviours are absent on purpose.

---

## 10. Implementation notes for the Catalog extraction agent

1. Read this spec and the current Catalog-owned files. Do not edit another owner's files (Q1, Q3).
2. Split `GameData.cs` (1060 lines) and `TurnOrderRules.cs` (588 lines) until every Catalog `.cs` file is ≤ 400 lines.
3. Keep facades so existing tests compile.
4. Wrap static caches; do not delete them.
5. Do not change data files.
6. Do not refresh goldens.
7. After the step: C# suite, `--check-golden`, content lint, Playtester fuzz CI settings.

This Stage 3 document adds only `docs/refactor/stage3/catalog.md`. No game code, tests, or data change.
