# Vesper Inquest — Stage 3R boundary reconciliation

Doc-only reconciliation of the 13 Stage 3 subsystem specs. **Zero behaviour change.** Every known bug in blueprint §12 stays preserved. No game code, tests, or data change.

**Base.** Blueprint `docs/refactor/stage2-blueprint.md` on `cursor/refactor-stage2-blueprint-cee8`. Game facts checked against `main` at `61f7c47`. The 13 specs were copied unchanged onto this branch, then amended in place so QA leads can write tests without contradicting each other.

**Authority.** Where a spec assumption conflicts with this document, this document wins. Where this document is silent, the amended spec wins. Where both are silent, the blueprint wins. Citations are `path:line` against `61f7c47`.

Game terms: Hollow Backlash, Hollow Ripples, Lantern-Sparks, Fracture, Hollow-Taint, Melee / Marksmanship / Presence, retinue, Acolyte, Magister, Lantern's Wrath, Wound Severity, Volley, Sweep.

---

## 0. Why file ownership was not enough

The blueprint assigned every tracked file to one subsystem. Several god files mix responsibilities:

| Mixed file | Mix |
|---|---|
| `Dice.cs` | Rng (`IRng`, `RandomRng`) and Rules (`TestResult`, `Dice` methods) |
| `TacticalLoop*.cs` partials | Combat turn loop, Rules attack/wound math, Catalog load/validate, Rng `TurnOrderRng` |
| `TacticalLoopResults.cs` | Combat encounter DTOs and Rules-constructed attack DTOs |
| `GameShellViews.cs` | Session-built view DTOs that Hud/Input/Persistence must read without calling Session |
| `Downtime.cs` | Campaign hub logic, Catalog load/validate, Rng `LcgRng` |
| `Game2DWidgets.cs` | Hud-owned helpers living as a `Game2D` partial |
| `Party.cs` | Catalog snapshot field bags and Entities behaviour |
| `GameShell.cs` | Session facade and nested Rng stream types |
| `CharGen.cs` / `Bestiary.cs` / `Campaign.cs` / `TacticalGrid.cs` / `IsoRoomLayout.cs` | Catalog load halves inside other owners' files |
| `BattleController.cs` / nested controllers | Combat/Entities/Persistence bodies nested in Session `GameShell` |

Several live calls also cross forbidden edges (Catalog → Campaign/Entities/Grid/Combat; Campaign → Persistence; Rules → Grid/Combat/Entities/Persistence; Session and Campaign both copy Heat). Those calls stay during the port as tracked exceptions (§3).

**Port rule replacing blueprint §9 mixed-file lock.** Until a mixed file is split, the **current file owner** in blueprint §10 may edit the file. The type/member owner in §1 of this document is the only agent who may move that member. The current file owner leaves a same-signature facade for every member it does not own. No second owner edits the mixed file.

---

## 1. Type and member ownership for mixed files

Each type and each significant method has exactly one owner. Target paths are the post-port homes. Public names stay in `namespace VesperInquest.Core` during the port.

### 1.1 `src/VesperInquest.Core/Dice.cs` (89 lines) — current file owner Rng

| Member | Owner | Target path |
|---|---|---|
| `IRng` | Rng | `Rng/IRng.cs` |
| `RandomRng` (`RandInt`, ctors) | Rng | `Rng/RandomRng.cs` |
| `TestResult` (incl. `Margin`, `DegreesOfSuccess`, `DegreesOfFailure`) | Rules | `Rules/TestResult.cs` |
| `Dice.RollDie` | Rules | `Rules/Dice.cs` |
| `Dice.RollD100` | Rules | `Rules/Dice.cs` |
| `Dice.CharacteristicBonus` | Rules | `Rules/Dice.cs` |
| `Dice.ResolveTest` | Rules | `Rules/Dice.cs` |
| `Dice.RollTest` | Rules | `Rules/Dice.cs` |
| `Dice.RollDamage` | Rules | `Rules/Dice.cs` |

Rng step 2 moves only `IRng` and `RandomRng`. Rules step 3 moves `TestResult` and the six `Dice` methods. A Core-namespace `Dice` facade remains.

### 1.2 `src/VesperInquest.Core/TacticalLoopTypes.cs` (389) — current file owner Combat

| Member | Owner | Target path |
|---|---|---|
| `TacticalLoopException` | Catalog contracts | `Catalog/Contracts/SharedExceptions.cs` |
| `TurnOrderCatalog` | Catalog | `Catalog/Contracts/TurnOrderCatalog.cs` |
| `TurnOrderRng` (`RandInt`, `D100`, `Die`) | Rng | `Rng/TurnOrderRng.cs` |
| `LoopCombatant` field bag | Catalog contracts | `Catalog/Contracts/LoopCombatant.cs` |
| `LoopCombatant.ToDictionary` / `FromJson` | Combat | `Combat/LoopCombatantSerialize.cs` |
| `TacticalEncounterState` field bag | Catalog contracts | `Catalog/Contracts/TacticalEncounterState.cs` |
| `TacticalEncounterState.ToDictionary` / `FromJson` | Combat | `Combat/TacticalLoopSerialize.cs` |

### 1.3 `src/VesperInquest.Core/TacticalLoop.cs` (517) — current file owner Combat

| Member | Owner | Target path |
|---|---|---|
| `RequiredActions`, `RequiredReactions`, `RequiredAiRoles`, `Statuses`, `RequiredConditions` | Catalog | `Catalog/TurnOrderCatalogLoad.cs` (constants stay readable on the Combat facade) |
| `HitLocations`, `DamageTypes`, `DefaultDamageType` | Rules | `Rules/HitLocations.cs` |
| `DefaultHitLocations`, `DefaultFiringModes`, `DefaultBurstProgression` (B40) | Rules | `Rules/HitLocations.cs`, `Rules/FiringModes.cs` |
| `DamageRe` | Combat | `Combat/TacticalLoopParse.cs` |
| `_cached`, `_combatCatalog`, `_combatCatalogDir`, `_boundDataDir` | Catalog | `Catalog/CatalogStaticCache.cs` |
| `Require`, `AsInt`, `AsIntOr`, `AsIntLegacy`, `AsBoolOr` | Catalog | `Catalog/TurnOrderCatalogLoad.cs` |
| `ValidateInt32Tree` | Combat | `Combat/TacticalLoopSerialize.cs` |
| `CharacteristicBonus` | Rules | `Rules/Dice.cs` (Combat facade keeps `TacticalLoopException` `invalid_characteristic`) |
| `DefaultDataDir`, `LoadTurnOrder`, `Catalog`, `BindDataDirectory`, `BoundMaps`, `CombatCatalog` | Catalog bodies; Combat facades | Catalog load files; `TacticalLoop.cs` facade |
| `NormalizeDamageType`, `MaxCriticalDamage`, `ClampCriticalSeverity`, `LookupCriticalInjury` | Rules | `Rules/WoundSeverity.cs` |
| `LcgMask`, `LcgNext`, `Fnv1a32` | Rng pure helpers; Combat facades keep catalog-null load | `Rng/Lcg.cs`; Combat facade |
| `ValidateTurnOrder` | Catalog | `Catalog/TurnOrderCatalogLoad.cs` |
| `IsPlayerFaction` | Combat | `Combat/TacticalLoopStart.cs` |
| `MixSeed` | Rng pure mix; Combat call site | `Rng/EncounterSeed.cs` |
| `ParseDamage`, `RollExpression` | Combat | `Combat/TacticalLoopParse.cs` |
| `Log`, `SyncPositions`, `InitiativeScore`, `SortInitiative` | Combat | `Combat/TacticalLoopStart.cs` |
| `StartTacticalEncounter` (both overloads) | Combat | `Combat/TacticalLoopStart.cs` |
| `SerializeEncounter`, `DeserializeEncounter` | Combat | `Combat/TacticalLoopSerialize.cs` |
| `RetreatEncounter` | Combat | `Combat/TacticalLoopStart.cs` |

### 1.4 `TacticalLoopCombat.cs` (331) — current file owner Rules

| Member | Owner | Target path |
|---|---|---|
| `HitLocation`, `ShiftHitLocation`, `BurstHitLocations` | Rules | `Rules/HitLocations.cs` |
| `UniformLocationArmour` | Rules | `Rules/Soak.cs` |
| `FiringModeConfig`, `JamThresholdFor`, `WeaponRof` | Rules | `Rules/FiringModes.cs` |
| `CurrentCombatant`, `Living`, `RefreshStatus`, `HalfMovePoints`, `CanAct`, `CanMove` | Combat | `Combat/TacticalLoopTurns.cs` |
| `RefreshLife`, `DropLastWick` | Rules | `Rules/Wounds.cs` |
| `DamageApplyOutcome`, `ApplyWounds` | Rules | `Rules/Wounds.cs` |
| `AddCondition`, `FatigueThreshold`, `SyncFatigue` | Rules | `Rules/TacticalFatigue.cs` |
| `ApplyCriticalInjury`, `ResolveCriticalHit` | Rules | `Rules/CriticalInjuryApply.cs` |

`ApplyWounds` stays callable from Combat. The `critical_survive` fork (`new TurnOrderRng(state.RngState)` then write `state.RngState`) stays inside that function (B09).

### 1.5 `TacticalLoopAttack.cs` (391) — current file owner Rules

| Member | Owner | Target path |
|---|---|---|
| `ArmourFor` | Rules | `Rules/Soak.cs` |
| Target-number, jam, Volley/Sweep hit-count, soak, wound math inside `ResolveAttack` / `FinishAttack` | Rules | `Rules/AttackTargeting.cs`, `Rules/AttackFinish.cs`, `Rules/VolleySweep.cs` |
| `TacticalLoop.ResolveAttack` / `FinishAttack` orchestration (Grid queries, `ReadyWeapon`, `SpendAmmo`, reaction pause, `Log`) | Combat | `Combat/TacticalLoopAttack.cs` after step 6 |

Until Combat step 6 the current `TacticalLoopAttack.cs` body stays byte-identical behind the `TacticalLoop` facade.

### 1.6 Remaining `TacticalLoop` partials — Combat, with listed exceptions

| File | Owner of the file body | Members that leave the file |
|---|---|---|
| `TacticalLoopTurns.cs` | Combat: `TickHazards`, `TickConditions`, `BeginTurn`, `ReloadCost`, `SpendActions`, `AttackModifierFromConditions`, `ResolveTest` wrapper, `AdvanceIfCurrentDown`, `NextLivingIndex`, `AdvanceTurn` | `ReadyWeapon`, `SpendAmmo` stay Combat (`TacticalLoopTurns.cs:140`, `:166`) |
| `TacticalLoopActions.cs` | Combat: `ShotBlocked`, `PrepareAiShot`, `WrapGrid`, `RequireReachableMove`, `DoMove`, `ExecuteAction` | `use_power` still calls Rules `ApplyWounds` |
| `TacticalLoopReactions.cs` | Combat: `MaybeReact`, `ResolvePendingReaction`, `ResolveOpportunityAttacks` | reaction d100 stays on the Encounter RNG passed in |
| `TacticalLoopAi.cs` | Combat: all AI helpers and `RunAiTurn` | AI may call Grid and Bestiary catalog types |
| `TacticalLoopResults.cs` | see §1.7 | |

### 1.7 `TacticalLoopResults.cs` (675) — current file owner Combat

Rules constructs attack DTOs, so those types cannot live in Combat without a Rules → Combat edge. They become Catalog contracts. Combat keeps serialize helpers.

| Type | Owner | Target path |
|---|---|---|
| `PathPoint` | Catalog contracts | `Catalog/Contracts/EncounterResults.cs` |
| `CriticalInjuryEffects`, `CriticalInjuryResult` | Catalog contracts | `Catalog/Contracts/AttackResults.cs` |
| `ReactionResult`, `HitDetail`, `PendingReactionState`, `AttackResult` | Catalog contracts | `Catalog/Contracts/AttackResults.cs` |
| `MoveActionResult`, `BeginTurnResult`, `BeginTurnOutcome`, `AdvanceTurnResult`, `ActionResult` | Catalog contracts | `Catalog/Contracts/EncounterResults.cs` |
| `AiActionRecord`, `AiTurnResult`, `RetreatResult` | Catalog contracts | `Catalog/Contracts/EncounterResults.cs` |
| `LoopResultConvert` (`String`, `StringOrNull`, `Int`, `IntLegacy`, `Bool`) | Combat | `Combat/ActionResults.cs` |

`ToDictionary` key order on every result type stays identical.

### 1.8 `Downtime.cs` (1296) — current file owner Campaign

| Member | Owner | Target path |
|---|---|---|
| `DowntimeException` | Catalog contracts | `Catalog/Contracts/SharedExceptions.cs` |
| `DowntimeCatalog` | Catalog | `Catalog/DowntimeCatalogLoad.cs` |
| `LcgRng` | Rng | `Rng/DowntimeLcgRng.cs` (public type name stays `LcgRng`) |
| `CampaignHubState` (fields, `AttachParty`, `ListMembers`, `MemberById`, `WriteMembers`, `ToDict`, `FromDict`) | Campaign | `Campaign/DowntimeHub.cs` |
| `Downtime.DefaultDataDir`, `LoadDowntime`, `LoadDowntimeFromDirectory`, `ResolveCatalog`, `ValidateDowntime` | Catalog bodies; Campaign facades | `Catalog/DowntimeCatalogLoad.cs` |
| `Downtime.Fnv1a32`, `LcgNext` | Rng pure helpers; Campaign facades keep catalog-null load | `Rng/DowntimeLcgRng.cs` |
| Remaining `Downtime` runtime (`TierById`, `CreateHub`, `HubFromSave`, cycle, XP spend, …) | Campaign | `Campaign/Downtime*.cs` |

`HubFromSave` still accepts `object save` and still produces the same hub dictionary. Persistence may pass an already-parsed dictionary after both extractions; the public signature stays.

### 1.9 `GameShellViews.cs` (312) — current file owner Session

Every type in this file is a Catalog contract. Session still **builds** the views.

| Type | Owner | Target path |
|---|---|---|
| `ShellScreen` | Catalog contracts | `Catalog/Contracts/ShellViews.cs` |
| `ShellOption`, `ShellPartyRow`, `ShellFactionRow`, `ShellCaseChoice`, `ShellTile`, `ShellInitiativeRow`, `ShellRosterRow` | Catalog contracts | `Catalog/Contracts/ShellViews.cs` |
| `TitleView`, `CharGenView`, `HubView`, `CaseView`, `BattleView`, `ShellBattleAction`, `SpendXpView`, `LoadoutView`, `EpilogueView` | Catalog contracts | `Catalog/Contracts/ShellViews.cs` |

`ShellViews.cs` is 312 lines today; the contract file stays ≤ 400. Session file plan row `Session/GameShellViews.cs` is withdrawn; Session keeps `GameShellViewsBuild.cs`.

### 1.10 `Party.cs` (570) — current file owner Entities

| Member | Owner | Target path |
|---|---|---|
| `PartyException` | Entities | `Entities/PartyRoster.cs` |
| `DamageOutcome` | Catalog contracts | `Catalog/Contracts/MemberSnapshot.cs` |
| `MemberSnapshot` field bag | Catalog contracts | `Catalog/Contracts/MemberSnapshot.cs` |
| `MemberSnapshot.Bonus`, `TakeDamage`, `Dead`, `Incapacitated`, `LightlyWounded`, `XpAvailable` | Entities | `Entities/MemberSnapshotCore.cs` |
| `MemberSnapshot.ToDict` / `FromDict` | Entities | `Entities/MemberSnapshotSerialize.cs` |
| `PartyMember` field bag | Catalog contracts | `Catalog/Contracts/RetinueParty.cs` |
| `PartyMember.FromDict` | Entities | `Entities/PartyRoster.cs` |
| `RetinueParty` field bag | Catalog contracts | `Catalog/Contracts/RetinueParty.cs` |
| `RetinueParty.FromDict`, `IndexOf` | Entities | `Entities/PartyRoster.cs` |
| `AssistTestResult`, `GroupMemberOutcome`, `GroupTestResult`, `Party` | Entities | `Entities/PartyAssist.cs`, `Entities/PartyRoster.cs` |

Types stay `partial` in `namespace VesperInquest.Core`. Catalog contract files hold fields and defaults only.

### 1.11 Catalog-load halves inside other owners' files

| Current file | Load / validate members | Runtime members stay with |
|---|---|---|
| `CharGen.cs` | `CharGenCatalog`, `DefaultDataDir`, `LoadChargenData`, `ValidateChargenData` → Catalog | Entities (`CharGen` wizard, `CharGenResult`, `CharGenException`) |
| `Bestiary.cs` | `BestiaryCatalog`, `DefaultDataDir`, `LoadBestiary`, `ValidateBestiary` → Catalog | Entities (templates, budget, swarm) |
| `Campaign.cs` | `CampaignCatalog`, `ValidateCampaign`, `LoadCampaign` → Catalog | Campaign (`CampaignRunState`, runner, `MeterLcg`) |
| `CaseEngine.cs` | `DefaultDataDir`, `ValidateCase`, `LoadCase`, `ValidateCaseAgainstBestiary` stay **Campaign** (behaviour lint). Catalog `ContentValidator` keeps calling them (EX-02). | Campaign |
| `TacticalGrid.cs` | `DefaultDataDir`, `LoadTacticalMaps`, `ValidateTacticalMaps`, `_cached` wrap → Catalog | Grid (board, path, LoS, cover) |
| `IsoRoomLayout.cs` | `IsoRoomCatalog.Load`, `Validate` → Catalog | Grid (`Resolve`, `PickExplore`, view build, `IsoRoom*` types) |
| `TurnOrderRules.cs` | whole file Catalog | — |
| `GameData.cs` | whole file Catalog | — |

`CharGen.Fnv1a32` / `LcgNext` and `Bestiary.Fnv1a32` / `LcgNext` stay as facades on Entities; Rng owns the pure helpers.

### 1.12 `GameShell.cs` nested RNG types — current file owner Session

| Member | Owner | Target path |
|---|---|---|
| `IShellRandom`, `ShellLcg`, `CountingRandom`, `ShellRng` | Rng | `Rng/IShellRandom.cs`, `Rng/ShellLcg.cs`, `Rng/CountingRandom.cs`, `Rng/ShellRngAdapter.cs` |
| `GameShell.RollD100`, `MakeShellRng`, `ForcedRoll` / `ForcedTarget` | Session | `Session/GameShellRng.cs` |
| All other `GameShell` members | Session | `Session/GameShell*.cs` |

### 1.13 Nested controllers — current nest is Session; bodies belong to the named owner

| Nested type | Body owner | Session keeps |
|---|---|---|
| `BattleController` | Combat (`BattleSession` + splits) | public `GameShell` battle forwards |
| `CharGenController`, `CharGenDraft` | Entities | public chargen forwards |
| `LoadoutController` | Entities | public loadout forwards |
| `ProgressionController` | Entities | public spend-XP forwards |
| `SaveLoadController` | Persistence (`SaveLoadSession`) | public save/load forwards |

Until Session step 9 the nested types remain thin adapters that still hold `GameShell`. Standalone session objects never take `GameShell`.

### 1.14 `Game2DWidgets.cs` (111) — Hud, even though it is `partial class Game2D`

| Method | Owner | Target path |
|---|---|---|
| `ChoiceButtonLabel`, `CharLabel` | Hud | `Hud/ShellWidgetText.cs` (Godot partial still exposes the same names) |
| `RenderInto`, `ClearBox`, `AddOptions`, `MakeLabel`, `MakeWrap`, `MakeButton`, `StyleField` | Hud | `godot/Scripts/Hud/Game2DWidgets.cs` |
| `FindDataDir` | Hud | same partial; same candidate order; same exception text |

Renderer `Game2D` partials keep calling these methods. Hud extraction does not change helper behaviour. `FindDataDir` stays Hud; it is not moved to Catalog.

### 1.15 Other mixed Godot / Core files

| File | Split |
|---|---|
| `Game2D.cs` | Renderer owns lifecycle, `_Process` AI, overlay. `MapClickBlocked` / `FirstBlockingFullRect` / `PointerWorld` stay Renderer facades that call Input after step 11. |
| `Game2DCombat.cs` | Renderer owns tile-click interpretation and `UnitStatus` labels (B44). `BattleTargetClick` stays Combat. |
| `CombatHud2D.cs` | Hud. Private `HotbarActions` extracts to Core `CombatHotbar.Actions` with byte-identical results. |
| `SaveLoad.cs` | Persistence owns envelope, checksum, migration, slots. Pure coerce/rename helpers stay on the `SaveLoad` facade (EX-11…EX-14). Final home of the **pure** helpers is Catalog contracts `Catalog/Contracts/SaveCoerce.cs`; Persistence keeps the facade names. |
| `TacticalGrid.cs` types | `GridUnit` / `TacticalBoard` field bags → Catalog contracts so Rules can write `Alive` / `Fighting` without a Rules → Grid edge. Grid owns occupancy, path, LoS, cover methods and `ToDictionary` / `FromJson`. `IsoRoom*` types stay Grid. |
| `Campaign.MeterLcg` | Campaign-private `IRng`. Not folded into Rng `LcgRng`. Seed stays unmasked. |

### 1.16 Unmixed current files (one owner, listed so coverage is complete)

Catalog: `ContentValidator.cs`, `ShellContent.cs`, `TurnOrderRules.cs`, `GameData.cs`, all `data/*`.
Rng: `Lcg.cs`.
Rules: `Conditions.cs`, `Corruption.cs`, `Fracture.cs`, `Powers.cs`, `SkillTests.cs`, `Sparks.cs`, `TalentRules.cs`.
Grid: `ExplorePickDecider.cs`, `IsoExploreMove.cs`, `IsoMath.cs`.
Entities: `Equipment.cs`, `Progression.cs`.
Combat: `BattleTargetClick.cs`.
Campaign: `Investigation.cs`.
Persistence: `LegacySaveDirectoryMigration.cs`.
Session: `GameShellSystems.cs`, `ShellRuleException.cs`, `ShellTransitions.cs`, `VesperInquest.Core.csproj`.
Hud: `ButtonStyles.cs`, `CombatHud2D.cs`, `ExplorationHud2D.cs`, `AmmoDisplayLayout.cs`, `IsoBoardView.cs`, `IsoLabelLayout.cs`.
Input: `IsoCamera2D.cs`.
Renderer: remaining `Game2D*` boards/tokens/props, `Shell.cs`, scenes, `project.godot`, Godot csproj, `nuget.config`.
Harness: `tests/`, Playtester, Godot suites and harnesses, playtest scripts.
Repo: design docs, README, solution, launch scripts, `docs/refactor/stage1-audit.md`, this reconciliation after merge. `ci.yml` and `Run All Checks.bat` become Harness-owned at step 0.

`IsoScreenRect` stays Hud. `IsoMath.Point` stays Grid. `AmmoPip` / `AmmoDisplay` stay Hud. `ShellTransitionContext` stays Session.

---

## 2. Rulings on every open boundary question

Count: **142** questions (Catalog 7, Rng 12, Rules 11, Grid 12, Entities 12, Combat 13, Campaign 10, Persistence 12, Session 8, Hud 14, Input 9, Renderer 12, Harness 10).

Each ruling names the decision, the reason, and the specs that must follow it.

### 2.1 Catalog

**Catalog Q1.** Decision: Catalog step 1 copies load/validate bodies into `Catalog/*Load.cs`. Existing public methods stay facades. The current file owner, in that owner's later step, replaces the in-file body with a one-line forwarder. Catalog step 1 does not edit another owner's file. Follow: Catalog, Entities, Campaign, Combat, Grid.

**Catalog Q2.** Decision: the live Catalog → Bestiary / CaseEngine / IsoRoomCatalog / TacticalLoop calls stay as tracked exceptions EX-01…EX-05. `CaseEngine.ValidateCase` stays Campaign. Catalog does not reimplement it. Removal is listed in §3. Follow: Catalog, Campaign, Grid, Combat, Entities, Harness.

**Catalog Q3.** Decision: Catalog owns field-bag declarations. Behaviour methods stay with the behaviour owner as `partial` members. Catalog step 1 may add contract files and convert the three source types to partials (tracked split EX-CONTRACT). `TakeDamage` stays the current post-armour spill. `Bonus` stays a call to the current characteristic-bonus helper. Follow: Catalog, Entities, Combat, Session, Rules, Hud, Input, Persistence.

**Catalog Q4.** Decision: `CatalogSet` keeps every blueprint property and also exposes `DataDir` and `TacticalCombat`. `CatalogLoader.LoadFromDirectory` loads the same catalogs `GameShell` loads, in the same order, and calls the same bind. It does not start calling `ContentValidator`. Follow: Catalog, Session.

**Catalog Q5.** Decision: Catalog adds `CatalogPaths.DefaultDataDir()` walking for `data/cases/ash_ledger.json`. Existing walkers stay until their owners forward. A missing marker still throws `FileNotFoundException` with **that walker's current message**. Follow: Catalog, Campaign, Entities, Combat, Grid.

**Catalog Q6.** Decision: `CatalogSet.TurnOrder` is `TurnOrderCatalog`. Catalog owns parse and `ValidateTurnOrder`. The type moves to Catalog contracts. Follow: Catalog, Combat.

**Catalog Q7.** Decision: Catalog loads and validates `iso_rooms.json` only. Fallback FNV stays Grid. Follow: Catalog, Grid.

### 2.2 Rng

**Rng Q1.** Decision: Rng step 2 adds `Rng/` files and moves `Lcg.cs` plus `IRng` / `RandomRng`. Host files keep current type bodies until the host step replaces them with facades. Overlap copies must match. Follow: Rng, Combat, Session, Campaign, Entities.

**Rng Q2.** Decision: step 2 moves only `IRng` and `RandomRng`. `Dice.cs` keeps Rules methods until step 3. Follow: Rng, Rules.

**Rng Q3.** Decision: `IRng`, `RandomRng`, `Lcg`, `TurnOrderRng`, and `LcgRng` remain in `namespace VesperInquest.Core`. New types use `VesperInquest.Core.Rng`. Architecture tests key off folder. Follow: Rng, Rules, Harness.

**Rng Q4.** Decision: keep current exception types and messages. `TacticalLoopException` and `DowntimeException` move to Catalog contracts so Rng does not depend on Combat or Campaign. Until that move, EX-19 and EX-20 apply. Follow: Rng, Combat, Campaign, Catalog.

**Rng Q5.** Decision: after the port `TurnOrderRng` implements `INamedRng`. `RandInt` keeps the current guard and exception. Call sites keep using `D100` / `Die` / `RandInt`. Follow: Rng, Combat.

**Rng Q6.** Decision: add observational `Calls` counters that increment on successful draws. Do not persist them. Do not let them affect `State` or returned values. Follow: Rng, Persistence, Harness.

**Rng Q7.** Decision: `TacticalLoop.LcgNext`, `CharGen.LcgNext`, `Bestiary.LcgNext`, and `Downtime.LcgNext` stay on Combat / Entities / Campaign and keep the catalog-null load. Rng helpers are pure. Follow: Rng, Combat, Entities, Campaign.

**Rng Q8.** Decision: Rng owns the pure mix functions. Combat / Campaign / Entities keep call sites and the strings they pass in. Follow: Rng, Combat, Campaign, Entities.

**Rng Q9.** Decision: file name `DowntimeLcgRng.cs`. Public type name `LcgRng`. Follow: Rng, Campaign.

**Rng Q10.** Decision: Rng owns in-memory stream fields and restore constructors. Persistence and Combat keep serialize / deserialize of `shell.rng_state`, `rng_calls`, and encounter `rng_state`. Follow: Rng, Persistence, Combat, Session.

**Rng Q11.** Decision: public Rng types are added. `GameShell` keeps private nested facades with the same names until Session step 9. Follow: Rng, Session.

**Rng Q12.** Decision: during the port Rng may read `modulus_mask`, `cycle_mix`, and `budget_mix` from the catalog `Root` / `Rules.Lcg` surface those constructors already use. Rng does not load files. Follow: Rng, Catalog.

### 2.3 Rules

**Rules-OBQ-01.** Decision: Rng keeps `IRng` / `RandomRng`. Rules owns `TestResult` and the six `Dice` methods. Core-namespace `Dice` facade remains. Follow: Rules, Rng.

**Rules-OBQ-02.** Decision: Rules owns resolution math. Combat keeps `TacticalLoop.ResolveAttack` / `FinishAttack` as orchestrator. Until Combat step 6 the current attack body stays byte-identical. Draw order and log strings stay. Follow: Rules, Combat.

**Rules-OBQ-03.** Decision: **amended from the Rules assumption.** Combat owns `CurrentCombatant`, `Living`, `RefreshStatus`, `HalfMovePoints`, `CanAct`, `CanMove`. Rules owns `RefreshLife`, `DropLastWick`, `ApplyWounds`. Helpers stay callable on `TacticalLoop` with current signatures. Last Wick vs `Wounds > 0` stays B11. Follow: Rules, Combat.

**Rules-OBQ-04.** Decision: Rules owns hit-location tables, firing-mode fallbacks, burst fallbacks, jam thresholds, and Wound Severity lookup. `TacticalLoop.HitLocation` / `LookupCriticalInjury` remain facades. Catalog still loads `TacticalCombatCatalog`. `_combatCatalog` bind stays B33. Follow: Rules, Combat, Catalog.

**Rules-OBQ-05.** Decision: attack and encounter result DTOs become Catalog contracts (same names, fields, `ToDictionary` keys and order). Rules may construct them. Combat serializes encounters. Combat file-plan rows `AttackResults.cs` / `EncounterResults.cs` type declarations move to Catalog contracts; Combat keeps `LoopResultConvert`. Follow: Rules, Combat, Catalog.

**Rules-OBQ-06.** Decision: observable snapshot mutations and integer parsing stay identical. After the Rules folder exists, Rules inlines the same field updates / integer conversions and does not call `Progression` or `SaveLoad`. Until then EX-09 and EX-10 apply. Callers that already ensured progression keep doing so. Follow: Rules, Entities, Persistence.

**Rules-OBQ-07.** Decision: Rules exposes `CombatResolution.ApplyWounds` (or equivalent). The `TacticalLoop` private method becomes a forwarder. The survive fork stays inside that function. Follow: Rules, Combat.

**Rules-OBQ-08.** Decision: preserve the parent walk, the `GameData.LoadFromDirectory` load, and the no-multiply-by-count sum. Rules does not add a new cache. Follow: Rules, Catalog.

**Rules-OBQ-09.** Decision: keep both condition catalogs (B24). Do not merge. Follow: Rules, Combat.

**Rules-OBQ-10.** Decision: Rules calls `MemberSnapshot.TakeDamage` on the Catalog contract type. Entities implements the body. Rules does not reimplement roster logic. Follow: Rules, Entities, Catalog.

**Rules-OBQ-11.** Decision: `ApplyWounds` / `RefreshLife` still write `Board.Units[id].Alive` and `Fighting`. `GridUnit` / `TacticalBoard` field bags live in Catalog contracts. Rules does not call pathing, LoS, or cover. Follow: Rules, Grid, Catalog, Combat.

### 2.4 Grid

**Grid OBQ-01.** Decision: Catalog owns moved load/validate implementations. Grid keeps public facades that forward and preserve `_cached` bind (B33). Follow: Grid, Catalog.

**Grid OBQ-02.** Decision: Catalog continues to expose `GameData["iso_rooms"]`, `CatalogSet.IsoRooms`, and `CatalogSet.TacticalMaps`. Follow: Grid, Catalog, Session.

**Grid OBQ-03.** Decision: the three-step `catalog ?? _cached ?? LoadTacticalMaps()` fallback stays. Explicit catalog never writes `_cached`. `LoadTacticalMaps(path)` writes `_cached` only when `path is null`. Follow: Grid, Catalog.

**Grid OBQ-04.** Decision: **amended.** `IsoRoom*` types and Grid query records stay Grid-owned. `GridUnit` and `TacticalBoard` **field bags** move to Catalog contracts; Grid keeps methods, `FromJson`, and `ToDictionary`. Follow: Grid, Catalog, Rules, Combat, Hud.

**Grid OBQ-05.** Decision: NPC colours and callsigns stay Grid. Hud/Renderer keep calling them. Follow: Grid, Hud, Renderer.

**Grid OBQ-06.** Decision: Grid APIs stay in untransformed board coordinates. Input converts zoom/pan/stretch, then calls Grid. Follow: Grid, Input.

**Grid OBQ-07.** Decision: `ClampCamera` stays Grid. Input calls it. Follow: Grid, Input.

**Grid OBQ-08.** Decision: Grid keeps a private FNV helper with offset `2166136261` and prime `16777619`. It must not start calling `Lcg`. Follow: Grid, Rng.

**Grid OBQ-09.** Decision: Catalog’s iso-room validator keeps the case-file disk read and the same `InvalidDataException` texts. Grid’s `Validate` facade forwards. Follow: Grid, Catalog.

**Grid OBQ-10.** Decision: keep `ToDictionary` methods, keys, and value types exactly. Follow: Grid.

**Grid OBQ-11.** Decision: Grid returns the same `ExplorePickDecision` values. Renderer applies walks. Walk speed `delta * 6f` stays Renderer (B43). Follow: Grid, Renderer.

**Grid OBQ-12.** Decision: both iso_rooms load paths stay. Do not unify. Follow: Grid, Catalog.

### 2.5 Entities

**Entities OBQ-01.** Decision: Catalog owns field bags. Entities owns `TakeDamage`, `Bonus`, computed flags, serialize, roster mutations. Types stay `partial` in `VesperInquest.Core`. Follow: Entities, Catalog, Rules.

**Entities OBQ-02.** Decision: `PartyMember` is part of the `RetinueParty` contract. Entities mutates it. Follow: Entities, Catalog.

**Entities OBQ-03.** Decision: Catalog owns load and validate and the catalog type declarations. Entities keeps loader facades. Follow: Entities, Catalog.

**Entities OBQ-04.** Decision: hydrate/serialize stays byte-identical, including `SaveLoadException` codes. During the port `MemberSnapshotSerialize` may call `SaveLoad` helpers (EX-11). Final removal: call Catalog `SaveCoerce` with the same rules. Follow: Entities, Persistence, Catalog.

**Entities OBQ-05.** Decision: homeworld map stays `feral_world` → `bracken_world`, `voidborn` → `shipborn`. Same helper rule as OBQ-04. Follow: Entities, Persistence, Catalog.

**Entities OBQ-06.** Decision: Entities step 5 creates standalone session types. Nested controller files stay Entities-owned adapters that still hold `GameShell` until Session step 9 (EX-16). Follow: Entities, Session, Combat, Campaign.

**Entities OBQ-07.** Decision: `CharGenSession.RollOmenPackage` takes the current exclusive `Next` callback. Adapter passes `_host._rng.Next`. Draw count stays. Follow: Entities, Session, Rng.

**Entities OBQ-08.** Decision: keep `ResolveAssistedTest(..., object? qualifiedAssistants = null, ...)`. Follow: Entities.

**Entities OBQ-09.** Decision: view builders keep writing Catalog contract DTOs. Entities does not redefine them. Follow: Entities, Catalog, Session.

**Entities OBQ-10.** Decision: unused `IRng` parameter stays; still zero draws. Follow: Entities.

**Entities OBQ-11.** Decision: adapters keep calling `GameShell.CharacteristicDisplayName`. Mapping stays locked. Follow: Entities, Session.

**Entities OBQ-12.** Decision: facades still resolve a missing path with the current `DefaultDataDir` walk. Follow: Entities, Catalog.

### 2.6 Combat

**Combat Q1.** Decision: Rules owns attack/wound math. Combat owns turn helpers listed in Rules-OBQ-03. Combat does not copy the math. Follow: Combat, Rules.

**Combat Q2.** Decision: after Catalog step 1, Combat facades call Catalog. `LoadTurnOrder`, `ValidateTurnOrder`, `Catalog`, `BindDataDirectory` keep signatures and cache behaviour (B33). Follow: Combat, Catalog.

**Combat Q3.** Decision: `LoopCombatant` field bag is a Catalog contract. Combat owns `ToDictionary` / `FromJson` (keys, legacy `ws`/`bs`, injury migration). Follow: Combat, Catalog.

**Combat Q4.** Decision: `BattleSession` takes `BattleSessionPorts`. Session fills the bag. Combat never takes `GameShell`. Screen changes, `ResolvePendingEncounter`, `RecoverWipedRetinue`, and `OfferSparksSurvival` stay Session. `LeaveBattle` combat half writes wounds, records wipe flags, clears the encounter. Follow: Combat, Session.

**Combat Q5.** Decision: `BattleSession` methods that return `bool` keep returning `bool` and set `LastError` / `LastMessage`. They do not throw `ShellRuleException`. Follow: Combat, Session.

**Combat Q6.** Decision: Session facade keeps the `Screen != Battle` gate. Follow: Combat, Session.

**Combat Q7.** Decision: Session resolves map id, adversary ids, return screen, and intro, then calls `BattleSession.StartBattle`. Follow: Combat, Session, Campaign.

**Combat Q8.** Decision: Combat uses a local converter that produces the same tree `SaveLoad.FromJsonElement` produces (EX-14 until Catalog `SaveCoerce` lands). Follow: Combat, Persistence, Catalog.

**Combat Q9.** Decision: Session/Entities pass the armour map and characteristic id list into `PlayerCombatant`. Follow: Combat, Session, Entities.

**Combat Q10.** Decision: Session injects `Func<IRng>` returning the same shell RNG `MakeShellRng()` returns. Combat must not construct Encounter RNG for Focus Power. Follow: Combat, Session, Rng.

**Combat Q11.** Decision: Combat log `Pretty` copies `GameShell.Pretty` exactly. Follow: Combat, Session.

**Combat Q12.** Decision: Combat sets `PendingWipeRecovery` and `WipeFighterIds`. Session recovers only when the return screen is Hub (B14). Follow: Combat, Session.

**Combat Q13.** Decision: Combat may call Rules `Conditions.EnsureConditionState`. Behaviour stays. Combat → Rules is an allowed edge. Follow: Combat, Rules.

### 2.7 Campaign

**Campaign Q1.** Decision: public signatures stay. Helper behaviour stays. During the port Campaign may call the `SaveLoad` facade (EX-13). After Persistence extraction, Persistence may pass parsed dictionaries into Campaign import; pure helpers move to Catalog `SaveCoerce`. Campaign does not add a folder edge to Persistence. Follow: Campaign, Persistence, Catalog, Session.

**Campaign Q2.** Decision: keep `LoadCase` / `LoadCampaign` / `LoadDowntime` as facades. Catalog owns the bodies after step 1, except `CaseEngine.ValidateCase` which stays Campaign. Follow: Campaign, Catalog.

**Campaign Q3.** Decision: Rng owns `LcgRng` after step 2. Campaign constructs it. Follow: Campaign, Rng.

**Campaign Q4.** Decision: keep `MeterLcg` as a Campaign-private `IRng`. Do not fold it into `LcgRng`. Do not mask its seed. Follow: Campaign, Rng.

**Campaign Q5.** Decision: add `Campaign/DowntimeCatalog.cs` for hub-side catalog helpers that are not load/validate. Catalog still owns `Catalog/DowntimeCatalogLoad.cs`. Every Campaign `.cs` stays ≤ 400. Follow: Campaign, Catalog.

**Campaign Q6.** Decision: keep both investigation models. Do not merge. Follow: Campaign, Session.

**Campaign Q7.** Decision: keep current `object` signatures. Follow: Campaign.

**Campaign Q8.** Decision: keep both Heat copies (Session `Case()` and Campaign `ApplyCampaignChoice`, B48). Follow: Campaign, Session.

**Campaign Q9.** Decision: hub XP entry stays Campaign; math stays Entities, including the +5 play path (B13). Follow: Campaign, Entities.

**Campaign Q10.** Decision: Campaign extraction does not edit `data/*.json`. Follow: Campaign, Catalog.

### 2.8 Persistence

**Persistence Q1.** Decision: Persistence returns `ShellRngState` / `ShellRngCalls` / `Seed`. Session constructs the stream. Persistence does not depend on Rng. Follow: Persistence, Session, Rng.

**Persistence Q2.** Decision: Persistence computes `RestoredScreen` with the current heuristics (B37). Session writes `GameShell.Screen`. `RestoreScreen` on rollback still bypasses checks. Follow: Persistence, Session.

**Persistence Q3.** Decision: Session snapshots and rolls back. Persistence `LoadGame` does not touch Session. Follow: Persistence, Session.

**Persistence Q4.** Decision: Session still calls `WriteBattleWounds` and `SyncPartySeals`, then passes party + blob into Persistence. Follow: Persistence, Session, Combat.

**Persistence Q5.** Decision: Persistence may call Entities field-issue. Combat remap/clip/sync/refresh and Session arrival/sparks/requisition stay Session apply steps, in current order. Both encounter deserializes stay (B36). Follow: Persistence, Session, Combat, Entities.

**Persistence Q6.** Decision: production stamp remains `DateTime.UtcNow` with the current format (B35). Persistence may accept an injected stamp for tests. Session does not change the production format. Follow: Persistence, Session.

**Persistence Q7.** Decision: the `VesperInquest.Core.SaveLoad` facade keeps helper members. Follow: Persistence, and every caller.

**Persistence Q8.** Decision: keep `SaveSlot(..., object envelope)`. Follow: Persistence.

**Persistence Q9.** Decision: `ShellScreen` lives in Catalog contracts. Persistence remap returns that enum. Follow: Persistence, Catalog, Session.

**Persistence Q10.** Decision: Session supplies hub-name inputs. Persistence does not call `GameShell.Hub`. Follow: Persistence, Session.

**Persistence Q11.** Decision: persistence spec §2.3 is the full current key set. No key added or removed. Follow: Persistence, Session.

**Persistence Q12.** Decision: Persistence step 8 introduces `SaveLoadSession` and a thin nested facade. Session step 9 deletes the nest (EX-17). Follow: Persistence, Session.

### 2.9 Session

**Session Q1.** Decision: **overridden.** View DTOs and `ShellScreen` move to Catalog contracts in Catalog step 1 (EX-CONTRACT). Session still constructs views. Hud and Input read the same type names. Follow: Session, Catalog, Hud, Input, Persistence.

**Session Q2.** Decision: Session owns `VesperInquest.Core.csproj` and leaves current settings unchanged. Follow: Session.

**Session Q3.** Decision: after Rng step 2, stream types live in Rng. Session `GameShellRng.cs` wraps draws, `MakeShellRng()`, forced-roll consumption, and restore. Follow: Session, Rng.

**Session Q4.** Decision: `GameShellSystems.cs`, `ShellTransitions.cs`, and `ShellRuleException.cs` move under `Session/`. `GameShellViews.cs` types move to Catalog contracts, not `Session/GameShellViews.cs`. Follow: Session, Catalog.

**Session Q5.** Decision: Session keeps current `internal` restore / attach methods. Controllers do not call `GameShell` after step 9. Follow: Session, Persistence, Harness.

**Session Q6.** Decision: Session runs `RecoverWipedRetinue` only when leave-battle lands on Hub. `OpenHub` still always recovers then offers Sparks. Combat sets the flags. Follow: Session, Combat.

**Session Q7.** Decision: Session forwards battle Focus Power. Session exposes `MakeShellRng()`. Session does not reimplement Focus Power. Follow: Session, Combat.

**Session Q8.** Decision: public `GameShell` methods stay with the same signatures and become forwards. Follow: Session.

### 2.10 Hud

**Hud-BQ-01.** Decision: keep type name `IsoBoardView`. Follow: Hud.

**Hud-BQ-02.** Decision: keep the current five-parameter `FromBattle` signature. Follow: Hud.

**Hud-BQ-03.** Decision: Catalog owns contract files. Hud reads type names in `VesperInquest.Core`. Hud never calls `GameShell`. Follow: Hud, Catalog, Session.

**Hud-BQ-04.** Decision: `IsoRoomActor` stays Grid. Hud takes it as a Grid view DTO. Hud → Grid is allowed. Follow: Hud, Grid.

**Hud-BQ-05.** Decision: Hud keeps a `partial class Game2D` with the current helper signatures. Follow: Hud, Renderer.

**Hud-BQ-06.** Decision: current Hud files move under Hud folders. Extra Hud files required for the ceiling are Hud-owned. Follow: Hud.

**Hud-BQ-07.** Decision: extract `CombatHotbar.Actions` with byte-identical results. Godot `CombatHud2D` calls it. Follow: Hud, Harness.

**Hud-BQ-08.** Decision: add optional `bool wrap = true` as the last `TextFit.Measure` parameter. Follow: Hud, Harness.

**Hud-BQ-09.** Decision: keep unused public `BindExploration`. Follow: Hud.

**Hud-BQ-10.** Decision: Hud exposes visibility / `MouseFilter` / rects. Input reads them. Hud does not reference Input. Follow: Hud, Input.

**Hud-BQ-11.** Decision: layout math stays Hud. Drawing stays Renderer. Follow: Hud, Renderer.

**Hud-BQ-12.** Decision: combat HUD leaves `Layer` unset (Godot default **1**). Exploration HUD sets 11. Do not “correct” combat HUD to 0. Follow: Hud, Input.

**Hud-BQ-13.** Decision: `IsoBoardView.FromBattle` keeps calling Grid `IsoMath.DrawOrder` / `Depth`. Follow: Hud, Grid.

**Hud-BQ-14.** Decision: keep `FindDataDir` on the Hud `Game2D` partial with the same candidate order and exception text. Follow: Hud, Renderer.

### 2.11 Input

**Input Q1.** Decision: Input adds Core APIs and moves the camera. Until Renderer step 12, live Game2D keeps current call sites. Input does not edit Renderer or Hud files. Follow: Input, Renderer, Hud.

**Input Q2.** Decision: preserve live combat HUD layer **1**. Follow: Input, Hud.

**Input Q3.** Decision: Input compiles against current type names. After Catalog contracts land, the same names remain. Input never calls `GameShell`. Follow: Input, Catalog, Grid.

**Input Q4.** Decision: tooltip capture is implemented; live Game2D supplies no tooltip rects unless an adapter does. Follow: Input.

**Input Q5.** Decision: live picking may keep canvas inverse **or** fill `ViewportTransform`, provided the world point is identical. Headless tests use `ViewportTransform`. Follow: Input, Renderer.

**Input Q6.** Decision: `BattleTargetClick` stays Combat. Follow: Input, Combat.

**Input Q7.** Decision: add Input-owned `IsoCameraModel.cs`. `IsoCamera2D` wraps it. Public names and constants stay. Follow: Input.

**Input Q8.** Decision: Core implements the same `MapClickBlocked` predicate. Renderer may keep Game2D facades. Follow: Input, Renderer.

**Input Q9.** Decision: `FocusRouter` sets `MapClickAllowed = false` when `ReactionModalVisible` is true. Renderer’s own guard stays. Follow: Input, Renderer.

### 2.12 Renderer

**Renderer Q1.** Decision: Renderer may call the public iso-room load facade and read Catalog contracts. It does not parse JSON. Renderer → Catalog is allowed (blueprint §3). Follow: Renderer, Catalog.

**Renderer Q2.** Decision: keep current public Core calls (`LoopCombatant` fields, `BattleTargetClick.ShouldAttack`, `PartyMember` / `MemberSnapshot`, `LegacySaveDirectoryMigration.Migrate`). Those types are Catalog contracts or public facades. Do not move `BattleTargetClick`. EX-22 covers the migration call until Session exposes a facade. Follow: Renderer, Session, Combat, Entities, Persistence, Catalog.

**Renderer Q3.** Decision: Hud keeps `Game2DWidgets.cs`. Renderer does not edit it. Follow: Renderer, Hud.

**Renderer Q4.** Decision: after Input step 11, Renderer adapters call `IsoPicker` / `FocusRouter` with identical pick results. If Input is not extracted, keep AffineInverse. Follow: Renderer, Input.

**Renderer Q5.** Decision: keep Game2D `FirstBlockingFullRect` until Input reproduces it; then Game2D may delegate and still expose the same public methods. Follow: Renderer, Input.

**Renderer Q6.** Decision: camera `Enabled` and `MakeCurrent` stay Input public members. Follow: Renderer, Input.

**Renderer Q7.** Decision: extra Renderer files in the Renderer spec §6 are allowed splits. Follow: Renderer.

**Renderer Q8.** Decision: Godot-free helpers stay BCL-only under `godot/Scripts/Renderer/`. They are not moved into Core. Follow: Renderer, Harness.

**Renderer Q9.** Decision: Renderer keeps caching the `JsonElement` returned by the public load API. Follow: Renderer, Catalog, Grid.

**Renderer Q10.** Decision: keep `IsoRoomView` actor mutation in `SyncExploreActors`. Follow: Renderer, Grid.

**Renderer Q11.** Decision: keep unused Shell `_loadSlot`. Follow: Renderer.

**Renderer Q12.** Decision: Renderer extraction starts only when Hud/Input public surfaces exist at the paths those steps publish. Follow: Renderer, Hud, Input.

### 2.13 Harness

**Harness Q1.** Decision: `tools/` is Harness-owned from creation. Follow: Harness, Repo.

**Harness Q2.** Decision: `FuzzSupport.cs` stays the linked root. Splitting it requires a `Compile Include` edit on Renderer-owned `godot/VesperInquest.csproj`. That one-file edit is EX-23: Harness may land the include in the same step as the split, or Renderer lands it in that step. Until the include exists, do not split `FuzzSupport.cs`. Follow: Harness, Renderer.

**Harness Q3.** Decision: keep current Godot harness paths. `godot/Scripts/Harness/` stays unused. Follow: Harness, Renderer.

**Harness Q4.** Decision: Session keeps `_rng`, `_openDialogueNpc`, `_dialogueSceneId`, and `_rng.Calls` / `State` until a public snapshot API exists. Follow: Harness, Session.

**Harness Q5.** Decision: `Shell` keeps `_shell`, `_status`, and `_error`. Follow: Harness, Renderer.

**Harness Q6.** Decision: Harness step 0 may edit `ci.yml` and `Run All Checks.bat` only to add ceiling and architecture commands. Those two files then stay Harness-owned. Follow: Harness, Repo.

**Harness Q7.** Decision: Harness adds Rng / Hud / Input tests only after the depended step lands. Follow: Harness.

**Harness Q8.** Decision: tests may keep calling current public Core APIs. Architecture tests do not forbid Harness → Rules / Combat / Grid / Entities / Campaign / Persistence / Rng. Follow: Harness.

**Harness Q9.** Decision: `Program.Part2.cs` or `Program.AutoTranscript.cs` is acceptable if CLI behaviour stays identical. Prefer one entry point. Follow: Harness.

**Harness Q10.** Decision: step 0 exemption list includes every current `.cs` over 400. Owners remove their paths when they split. Follow: Harness.

---

## 2.14 Cross-spec conflicts resolved

**48** conflicts. Each row is a place two specs (or a spec and the blueprint) claimed different owners, signatures, namespaces, or order.

| Id | Conflict | Resolution | Specs |
|---|---|---|---|
| C01 | Blueprint §10 gives `Dice.cs` to Rng; §2.3 gives dice methods to Rules | Split by member (§1.1) | Rng, Rules |
| C02 | Session Q1 keeps view DTOs in Session; Catalog Q3 / Hud-BQ-03 / Input Q3 / Persistence Q9 / blueprint §3 put them in Catalog | Catalog contracts; Session builds views | Session, Catalog, Hud, Input, Persistence |
| C03 | Catalog Q3 copies full `MemberSnapshot` into contracts; Entities OBQ-01 wants field bags only | Field bags Catalog; methods Entities partials | Catalog, Entities |
| C04 | Catalog contract plan includes `LoopCombatant` serialize; Combat Q3 keeps serialize in Combat | Fields Catalog; serialize Combat | Catalog, Combat |
| C05 | Rules-OBQ-05 puts attack DTOs in Catalog; Combat file plan keeps `AttackResults.cs` in Combat | Catalog contracts so Rules can construct them | Rules, Combat, Catalog |
| C06 | Rules-OBQ-03 / Rules `EncounterLife.cs` claim turn helpers; Combat Q1 claims them | Combat owns turn helpers | Rules, Combat |
| C07 | Rules-OBQ-04 moves wound tables out of Combat `TacticalLoop.cs`; Combat facade still exposes lookup | Rules owns tables; Combat facades remain | Rules, Combat |
| C08 | Rng Q1 vs mixed-file lock vs blueprint step 2 moving host stream types | Rng adds types; hosts facade later | Rng, Combat, Session, Campaign |
| C09 | `LcgRng` lives in Campaign `Downtime.cs`; Rng owns the type | Rng type; Campaign constructs | Rng, Campaign |
| C10 | `TurnOrderRng` lives in Combat types file; Rng owns it | Rng type; Combat constructs | Rng, Combat |
| C11 | `ShellLcg` nested in Session; Rng owns it | Rng type; Session wraps | Rng, Session |
| C12 | Catalog Q1 cannot edit other owners' files; blueprint §2.1 assigns load halves to Catalog | Copy then forward | Catalog, Entities, Campaign, Combat, Grid |
| C13 | Catalog depends on nothing vs live calls to Campaign/Entities/Grid/Combat | Tracked exceptions EX-01…EX-05 | Catalog, Campaign, Entities, Grid, Combat |
| C14 | Campaign Q1 / Entities OBQ-04 / Combat Q8 / Rules-OBQ-06 call Persistence helpers; DAG forbids those edges | Facade during port; Catalog `SaveCoerce` at removal | Campaign, Entities, Combat, Rules, Persistence, Catalog |
| C15 | Session `Case()` and Campaign `ApplyCampaignChoice` both copy Heat | Keep both (B48) | Session, Campaign |
| C16 | Hud owns `Game2DWidgets.cs`; Renderer owns `Game2D` | Hud partial; Renderer calls helpers | Hud, Renderer |
| C17 | Blueprint §8.2 says combat HUD layer 0; Input Q2 / Hud-BQ-12 say live default 1 | Preserve layer 1 | Input, Hud |
| C18 | Grid OBQ-04 keeps `GridUnit` in Grid; Rules-OBQ-11 writes board fields | Field bags Catalog contracts; Grid methods stay Grid | Grid, Rules, Catalog |
| C19 | Hud-BQ-04 needs `IsoRoomActor`; Grid owns `IsoRoomLayout.cs` | Types stay Grid; Hud → Grid allowed | Hud, Grid |
| C20 | Catalog owns static caches; Combat file plan has `TacticalLoopCatalogCache.cs` | Catalog wraps caches; Combat/Grid keep public facades | Catalog, Combat, Grid |
| C21 | Rng `TurnOrderRng` throws `TacticalLoopException` owned by Combat | Exception moves to Catalog contracts | Rng, Combat, Catalog |
| C22 | Entities controllers nested in Session; Entities may not depend on Session | Standalone sessions + adapters until step 9 | Entities, Session |
| C23 | Combat `BattleController` nested in Session | `BattleSession` + ports; nest until step 9 | Combat, Session |
| C24 | Persistence `SaveLoadController` nested in Session | `SaveLoadSession` + nest until step 9 | Persistence, Session |
| C25 | Hud-BQ-14 keeps `FindDataDir` in Hud; Catalog owns data paths | Hud keeps the Game2D walker | Hud, Catalog |
| C26 | Harness Q2 split needs Renderer csproj edit | EX-23 one-file include | Harness, Renderer |
| C27 | Harness Q1 `tools/` missing from blueprint §10 | Harness owns `tools/` | Harness, Repo |
| C28 | Session Q2 Core csproj vs every Core subsystem | Session owns the file; settings unchanged | Session |
| C29 | Campaign Q4 `MeterLcg` vs Rng named streams | Campaign-private; not merged | Campaign, Rng |
| C30 | B38 duplicate `CharacteristicBonus` on Dice and TacticalLoop | Both stay; different exception types | Rules, Combat |
| C31 | Combat public surface lists `ResolveAttack`; Rules owns attack file | Combat orchestrates; Rules math | Combat, Rules |
| C32 | `ApplyWounds` private vs Rules public surface | Rules exposes; Combat forwarder | Rules, Combat |
| C33 | Catalog Q4 extra `CatalogSet` fields vs blueprint sketch | Extra read-through fields allowed | Catalog, Session |
| C34 | Renderer §2.12 may-depend list omits Catalog; §3 includes it | Renderer → Catalog allowed | Renderer, Catalog |
| C35 | Renderer Q2 reads Combat/Entities/Persistence types; Renderer may-depend list is Session/Input/Hud/Grid | Read Catalog contracts and public facades; EX-22 for directory migration | Renderer, Catalog, Session |
| C36 | Input picker vs Grid pick | Input transforms; Grid picks in board space | Input, Grid |
| C37 | `ClampCamera` in Grid vs Input camera | Grid math; Input calls | Grid, Input |
| C38 | Blueprint step order vs mixed-file copy/forward | §4 consolidated order | all |
| C39 | Blueprint §2.2 `IRng` in `VesperInquest.Core.Rng` vs “stays in a Core namespace tests import” | Existing types stay `VesperInquest.Core` | Rng, Rules, Harness |
| C40 | Combat `TacticalLoopValidate.cs` vs Catalog `ValidateTurnOrder` | Catalog owns body; Combat facade | Combat, Catalog |
| C41 | Campaign extra `DowntimeCatalog.cs` vs Catalog `DowntimeCatalogLoad.cs` | Both files; different responsibilities | Campaign, Catalog |
| C42 | Session Q4 missing §11.10 destinations | Systems/transitions/exception under Session; views to Catalog | Session, Catalog |
| C43 | Hud-BQ-06 extra files vs blueprint §11.11 short list | Extra Hud files allowed | Hud |
| C44 | Input Q7 extra `IsoCameraModel.cs` | Allowed | Input |
| C45 | Renderer Q7 extra files | Allowed | Renderer |
| C46 | Persistence Q8 `SaveSlot` `object` vs blueprint `Dictionary` | Keep `object` | Persistence |
| C47 | Persistence Q6 stamp vs Session | Production `DateTime.UtcNow` stays on the save path | Persistence, Session |
| C48 | Wipe recovery in Combat `LeaveBattle` vs Session ownership | Combat flags; Session Hub gate | Combat, Session |

---

## 3. Forbidden-edge exceptions

Rule: a forbidden call that exists today **must keep working** during the port. Each such call is a tracked exception with a removal step. After the last removal, the graph in §3.2 is the blueprint DAG and is acyclic.

Temporary mechanisms:

- **Facade.** Public type stays at the current name; body forwards to the new owner.
- **Adapter.** Nested controller still holds `GameShell` and forwards.
- **Inverted interface.** Catalog declares an interface; Campaign/Grid/Combat implement it; Session or Harness wires it. Used only if a facade cannot preserve exception types.
- **Contract move.** Shared types live in Catalog contracts so the caller depends downward.

### 3.1 Tracked exceptions

| Id | Current call | Mechanism during port | Removal step |
|---|---|---|---|
| EX-01 | `ContentValidator` → `Bestiary.LoadBestiary` (`ContentValidator.cs:11`) | Catalog calls the public bestiary load facade | After Entities step 5, Catalog calls `CatalogLoader` / `BestiaryCatalogLoad` directly. Facade may remain for tests. |
| EX-02 | `ContentValidator` → `CaseEngine.ValidateCase` / `ValidateCaseAgainstBestiary` (`ContentValidator.cs:22-23`) | Keep the Campaign calls so lint text stays identical | Invert: Catalog declares `ICaseFileLint`; Campaign implements it; Harness/Session pass the implementation into `ValidateDataDirectory`. Public `ValidateDataDirectory(string)` keeps a default that uses the Campaign implementation so current tests compile. |
| EX-03 | `GameData.ValidateIsoRoomsData` → `IsoRoomCatalog.Validate` (`GameData.cs:351`) | Catalog calls the Grid facade until Catalog owns the body | Catalog step 1 moves the validate body; Grid facade forwards. Exception ends at step 1 for new Catalog files; Grid facade remains. |
| EX-04 | `TurnOrderRules.Parse` → `TacticalLoop.Require` / `TacticalLoopException` (`TurnOrderRules.cs:78`) | Keep throw type and messages | Move `TacticalLoopException` to Catalog contracts in step 1. Catalog `Require` throws that type. Combat facade `TacticalLoop.Require` forwards. |
| EX-05 | `ShellContent.MapForEncounter` takes `CaseEncounter` (`ShellContent.cs:31`) | `CaseEncounter` becomes a Catalog contract field bag | Catalog step 1 contract move. Campaign keeps behaviour. |
| EX-06 | `ResolveAttack` → `TacticalGrid.ChebyshevDistance` / `EvaluateMeleeEngagement` / `EvaluateRangedShot` | Until Combat step 6 the current attack body stays; Rules step 3 does not rewire Grid calls | Combat orchestrator gathers Grid results, then calls Rules math. Rules folder never references Grid. |
| EX-07 | `ResolveAttack` → Combat `ReadyWeapon` / `SpendAmmo` / `MaybeReact` / `Log` | Same as EX-06 | Combat orchestrator keeps those calls. Rules math does not. |
| EX-08 | `ApplyWounds` / `RefreshLife` write `Board.Units` | Field bags on Catalog contracts | Catalog step 1 contract move of `GridUnit` / `TacticalBoard` fields. |
| EX-09 | Rules → `Progression.EnsureProgressionState` | Keep the call until Rules folder exists | Rules inlines the same ensure writes on the contract snapshot. Callers that already ensure keep doing so. |
| EX-10 | `Sparks.ReadSparks` → `SaveLoad.Int` | Keep the call until Rules folder exists | Rules inlines the same integer conversion. |
| EX-11 | `MemberSnapshot.FromDict` → `SaveLoad` helpers | Call the public `SaveLoad` facade | Move pure helpers to Catalog `SaveCoerce`; Entities serialize calls Catalog. `SaveLoadException` lives in Catalog contracts. |
| EX-12 | `CharGen.NormalizeHomeworldId` → `SaveLoad.NormalizeHomeworldId` | Same as EX-11 | Same as EX-11. Mapping unchanged. |
| EX-13 | Campaign / CaseEngine / Downtime → `SaveLoad` helpers and `DeserializeSave` | Call the public `SaveLoad` facade | Persistence passes parsed dictionaries into Campaign import. Pure helpers on Catalog `SaveCoerce`. `HubFromSave(object)` still accepts a string or dictionary and produces the same hub. |
| EX-14 | `LoopCombatant.FromJson` / encounter parse → `SaveLoad.FromJsonElement` | Combat local converter with the same tree, or the public facade | Combat converter stays; it must match Catalog `SaveCoerce` / Persistence `FromJsonElement` byte-for-byte on encounter JSON. |
| EX-15 | `BattleController` → `GameShell` / `ShellRuleException` | Nested adapter until Session step 9 | Session step 9 deletes the nest. `BattleSession` returns `bool` + `LastError`. |
| EX-16 | Chargen/Loadout/Progression controllers → `GameShell` / Combat / Campaign | Nested adapters until Session step 9 | Session step 9 deletes adapters. Session performs Campaign/Combat glue. |
| EX-17 | `SaveLoadController` mutates `GameShell` | Nested facade until Session step 9 | Session applies `LoadResult`. Persistence does not touch Session. |
| EX-18 | Load path calls Combat remap/clip/sync/refresh | Session apply steps in current order | Already the target: Persistence returns blobs; Session calls Combat. Exception ends at Persistence step 8 + Session step 9. |
| EX-19 | `TurnOrderRng` throws `TacticalLoopException` | Keep type and messages | Exception type on Catalog contracts (with EX-04). |
| EX-20 | `LcgRng` throws `DowntimeException` | Keep type and messages | `DowntimeException` on Catalog contracts in Catalog step 1. |
| EX-21 | `TalentRules.CombatEffectInt` loads `GameData` from disk | Allowed Rules → Catalog. Listed because the walk is easy to “clean up”. | Keep the walk. Not removed. |
| EX-22 | Renderer → `LegacySaveDirectoryMigration.Migrate` | Keep the public Persistence facade call | Session exposes the same migrate entry; Renderer may keep calling the Persistence facade because Renderer may reference Core. Prefer Session facade at step 12 if architecture tests key off Persistence folder from Godot. Either call is behaviour-identical. |
| EX-23 | Harness split of `FuzzSupport.cs` needs Godot `Compile Include` | One-file csproj edit | Lands with the split. No further exception. |
| EX-CONTRACT | Catalog step 1 edits `Party.cs`, `TacticalLoopTypes.cs`, `GameShellViews.cs`, `TacticalGrid.cs` only to make listed types `partial` and move field bags | One-time contract split | Ends when those types compile from `Catalog/Contracts/`. Behaviour partials stay with behaviour owners. |

**Count: 24 tracked exceptions** (EX-01…EX-23 plus EX-CONTRACT). EX-21 is retained permanently as an allowed Catalog load, recorded so nobody “fixes” the walk.

### 3.2 Final dependency graph (acyclic)

Edges point from depender to dependency. Rank is unchanged from the blueprint. Catalog contracts are part of Catalog.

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

Harness tests may also call other Core public APIs (Harness Q8). Those test-only edges do not enter Core.

No remaining edge points upward. **The final graph is acyclic.**

During the port, architecture tests allow the §3.1 exceptions and fail any new forbidden edge.

---

## 4. Consolidated migration order

Each step is one PR. `main` stays green. Gates after every step: C# suite, `--check-golden` (golden byte-identical), Playtester fuzz 8×200 strict, Godot playthroughs, real-input. Do not `--write-golden`. Do not refresh fixtures.

| Step | Owner | Work | Gate |
|---|---|---|---|
| 0 | Harness | Line-ceiling script, exemption list of current oversized `.cs` files, architecture test (Core ↛ Godot, then folder DAG with §3.1 exceptions allowed), CI wiring. `tools/` created. | Existing suites + new gates. |
| 1 | Catalog | Move Catalog-owned loaders. Copy load halves into `Catalog/`. EX-CONTRACT field-bag move. Shared exceptions onto contracts. Facades remain. Split `GameData.cs` and `TurnOrderRules.cs`. | C# suite, golden, content lint. |
| 2 | Rng | Move `Lcg`, `IRng`, `RandomRng`. Add stream types. Do not edit host files. Do not change draw order. | Dice/parity tests, golden. |
| 3 | Rules | Move dice resolution, soak, locations, powers, sparks, afflictions, wound math. Leave `ResolveAttack` orchestration for Combat. Split `Powers.cs`. Inline EX-09/EX-10. | Parity fixtures, golden. |
| 4 | Grid | Move grid/iso/explore pick. Facades for load. Split `TacticalGrid.cs` and `IsoRoomLayout.cs`. Field bags already contracts. | Grid parity, IsoMath tests, golden. |
| 5 | Entities | Move party behaviour, equipment, chargen, progression, bestiary. Standalone sessions + nested adapters. Split oversized files. Keep +5/+10. | Chargen/party/progression fixtures, golden. |
| 6 | Combat | Move `TacticalLoop` remainder, orchestrate `ResolveAttack`, un-nest battle into `BattleSession` + adapter. Split `BattleController.cs`. Preserve RNG fork and Last Wick sync. | Tactical loop parity, wipe tests, golden. |
| 7 | Campaign | Move case/campaign/downtime/investigation. Forward loaders to Catalog. Split the four files. Keep pending-encounter empty choices. Keep both Heat copies. | Case/campaign/downtime fixtures, golden. |
| 8 | Persistence | Move save/load. `SaveLoadSession` + nested facade. Split `SaveLoad.cs`. Keep double deserialize and screen remap. Pure helpers still on `SaveLoad` facade. | Save tests, golden. |
| 8b | Catalog + callers | Move pure `SaveCoerce` helpers to Catalog contracts. Callers switch from Persistence helpers to Catalog. Remove EX-11…EX-14. | Save tests, party fixtures, golden. |
| 9 | Session | Break remaining host cycles. Delete nested adapters. `GameShell` facade. Split `GameShell.cs`. Keep Hub wipe gate, shell d100, Bren duty, sparks UX. Remove EX-15…EX-18. | GameShell tests, Emberreach playthrough, golden, fuzz. |
| 10 | Hud | Move layout math and HUD nodes. Split HUD files. Godot-free text-fit. Keep `Game2DWidgets` partial. | Ammo/label tests, Game2D suite. |
| 11 | Input | Core picker, viewport transform, focus router, camera model. | New Input tests, real-input suite. |
| 12 | Renderer | Move Game2D/Shell into `Renderer/`. Call Input. Keep Game2D vs Shell differences. | Godot playthroughs, real-input. |
| 13 | Harness | Split remaining test/playtester/suite files over 400. Empty exemption list. Invert EX-02 if not already done. | Full CI. Ceiling check with no exemptions. Architecture DAG with **no** remaining port exceptions except EX-21. |

After step 9, Hud / Input / Renderer may proceed in parallel if they do not touch Session. Harness splits may proceed in parallel with UI work after step 9.

Step 8b is required so Campaign/Entities/Combat/Rules do not keep a final Persistence edge.

---

## 5. Amendments

Applied directly to the 13 spec files on this branch. Invariant ids stay stable. Changed invariant text is marked `(amended)`. Withdrawn invariants are marked `(withdrawn)` and are not renumbered.

| Spec | Section | Old | New |
|---|---|---|---|
| catalog | §1.4 Q3 | Catalog may copy full contract types including methods | Field bags only; behaviour stays partial on the behaviour owner |
| catalog | §5.8 / §6.1 | Contract files include `TakeDamage` / `FromJson` bodies | Contract files hold fields and defaults; serialize bodies stay with Entities/Combat/Grid |
| catalog | §6.1 | `Contracts/LoopCombatant.cs` includes serialize | Field bag only; add `AttackResults.cs`, `EncounterResults.cs`, `TacticalEncounterState.cs`, `GridBoard.cs`, `SharedExceptions.cs`, `SaveCoerce.cs`, `CaseEncounter.cs` |
| catalog | Catalog-INV-27 | Parse throws via `TacticalLoop.Require` | (amended) same codes/messages; `Require` may live on Catalog after EX-04 removal |
| catalog | Catalog-INV-51 | `MemberSnapshot.LightlyWounded` on the type | (amended) Entities implements the computed property; threshold stays `< 5` |
| rng | §10 Q4 | Exception types treated as shared without a home | Catalog contracts |
| rules | Rules-OBQ-03 | Rules implements `RefreshStatus` / `Living` / … | Combat owns those turn helpers |
| rules | Rules-OBQ-05 | Result DTOs become Catalog contracts | Confirmed; Combat does not own the type declarations |
| rules | §6.1 `EncounterLife.cs` | Rules file for turn helpers | Withdrawn from Rules; Combat `TacticalLoopTurns.cs` owns those methods |
| rules | Rules-INV-72, 73, 74 | Rules pins Living / CanAct / HalfMovePoints | (amended) Combat implements; facade signatures and behaviour stay |
| grid | OBQ-04 | `GridUnit` / `TacticalBoard` stay Grid-owned | Field bags Catalog contracts; methods Grid |
| grid | §6.2 `TacticalGridTypes.cs` | Grid owns `GridUnit` type | Grid owns methods; field bag is Catalog |
| entities | OBQ-01 | Catalog field bags | Confirmed |
| combat | Q1 | Rules may export turn helpers | Combat owns turn helpers |
| combat | §6 `AttackResults.cs` etc. | Combat owns DTO files | Type declarations move to Catalog contracts; Combat keeps convert/serialize |
| combat | §6 `TacticalLoopCatalogCache.cs` | Combat owns cache wrap | Catalog owns cache wrap; Combat facade remains |
| campaign | Q1 | Flagged for senior architect | Ruled: facade then Catalog `SaveCoerce` |
| campaign | Q5 | Extra file optional | `Campaign/DowntimeCatalog.cs` required if needed for the ceiling |
| persistence | Q9 | `ShellScreen` from Catalog or current enum | Catalog contracts |
| session | Q1 | Session keeps `GameShellViews.cs` | Overridden: Catalog contracts |
| session | §2.1 | Owner: Session | Owner: Catalog contracts; Session builds views |
| session | §6 `Session/GameShellViews.cs` | Session file | Withdrawn; types live in `Catalog/Contracts/ShellViews.cs` |
| hud | Hud-BQ-03 | Types remain in Session until contracts land | Catalog step 1 moves them |
| hud | Hud-BQ-12 | Preserve unset combat layer | Confirmed; live default is 1 |
| input | Q2 | Preserve layer 1 | Confirmed |
| renderer | Q2 | Renderer may reference Core public contracts | Confirmed; snapshot types are Catalog contracts |
| harness | Harness-INV-24 | Graph matches blueprint §3 | (amended) final graph is reconciliation §3.2; port allows §3.1 exceptions |
| harness | Q2 | Senior architect grants csproj exception | EX-23 |

No invariant is withdrawn. **Amended invariant count: 6** (`Catalog-INV-27`, `Catalog-INV-51`, `Rules-INV-72`, `Rules-INV-73`, `Rules-INV-74`, `Harness-INV-24`). **Withdrawn invariant count: 0.**

---

## 6. Verification

### 6.1 No file or type has two owners

- Current mixed files have one **file** owner (blueprint §10) and one owner per **member** (§1).
- `Game2D` is a partial class with two file owners (Renderer lifecycle files, Hud widgets file). Each method has one owner (§1.14, §1.15).
- `TacticalLoop` is a partial class. Each method has one owner (§1.3–§1.6).
- `MemberSnapshot`, `LoopCombatant`, `GridUnit`, `TacticalBoard`, view DTOs: Catalog owns the field-bag declaration; one behaviour owner owns methods.
- `CatalogSet` extra fields are Catalog-owned.
- `MeterLcg` is Campaign-only.
- `FindDataDir` is Hud-only.

### 6.2 Every existing source file is covered

Game tree `61f7c47` Core `.cs` files (57), Godot `.cs` files excluding `local-feed`, Playtester, tests, `data/`, design, CI, and launch scripts are listed in blueprint §10 and restated in §1.16. `.uid` / `.import` / nupkgs / `icon.svg` follow the sibling source. Stage 3 specs and this reconciliation are Repo until merge; after merge they stay Repo.

Every type named in the Core and Godot inventories (including nested `MeterLcg`, `DamageApplyOutcome`, `LoopResultConvert`, `IShellRandom`, `ShellLcg`, `CountingRandom`, `ShellRng`, `CharGenDraft`, `BattleController`, `SaveLoadController`, `IsoScreenRect`, `IsoMath.Point`, `AmmoPip`, `AmmoDisplay`, `ShellTransitionContext`) appears in §1.

### 6.3 Public signatures other specs call are identical on both sides

Locked pairs (caller spec ↔ owner spec), signatures unchanged:

| Signature | Owner | Callers |
|---|---|---|
| `IRng.RandInt(int, int)` | Rng | Rules, Entities, Campaign, Combat |
| `Dice.RollD100` / `ResolveTest` / `RollDamage` / `CharacteristicBonus` / `RollDie` / `RollTest` | Rules | Combat, Campaign, Session, tests |
| `GameData.LoadFromDirectory` / `ById` | Catalog | everyone |
| `TacticalLoop.LoadTurnOrder` / `BindDataDirectory` / `StartTacticalEncounter` / `ExecuteAction` / `ResolveAttack` / `SerializeEncounter` / `DeserializeEncounter` | Combat facades | Session, Persistence, tests |
| `TacticalGrid.LoadTacticalMaps` / `HasLineOfSight` / `EvaluateCover` / `EvaluateRangedShot` / `EvaluateMeleeEngagement` / `FindPath` | Grid | Combat, Session |
| `IsoMath.TryScreenToTile` / `TileToScreen` / `ClampCamera` | Grid | Input, Hud, Renderer |
| `IsoRoomCatalog.Load` / `PickExplore` | Catalog facade / Grid | Renderer, Input, Session |
| `MemberSnapshot.TakeDamage` / `FromDict` / `ToDict` | Entities on Catalog type | Rules, Persistence, Session |
| `SaveLoad.Str` / `Int` / `Bool` / `SerializeSave` / `DeserializeSave` / `SaveSlot` | Persistence facade | Campaign, Entities, Session, Combat |
| `CaseEngine.StartCase` / `GetAvailableChoices` / `ValidateCase` | Campaign | Session, Catalog lint |
| `Campaign.StartCampaign` / `ApplyCampaignChoice` | Campaign | Session |
| `Downtime.CreateHub` / `LoadDowntime` | Campaign / Catalog facade | Session |
| `GameShell` public methods in blueprint §2.9 | Session | Renderer, Playtester, tests |
| `IsoBoardView.FromBattle` (five parameters) | Hud | Renderer |
| `AmmoDisplayLayout.Layout` | Hud | Renderer |
| `BattleTargetClick.ShouldAttack` | Combat | Renderer |
| `Conditions.EnsureConditionState` | Rules | Combat, Session, Entities |

No spec on this branch changes a public parameter list, default, or return type of a signature another spec calls. Hud `TextFit.Measure` adds an optional last parameter with a default; that type is new.

### 6.4 Every planned file is at or under 400 lines

Checked against each amended spec file plan. Largest planned estimates:

| Spec | Largest planned `.cs` | Est. lines |
|---|---|---:|
| Catalog | `Contracts/ShellViews.cs` | 320 |
| Catalog | `Contracts/AttackResults.cs` (added) | 360 |
| Rng | `DowntimeLcgRng.cs` | 80 |
| Rules | `Corruption.cs` | 280 |
| Grid | `IsoRoomPick.cs` | 230 |
| Entities | `CharGenSession.cs` | 340 |
| Combat | `TacticalLoopAi.cs` | 390 |
| Campaign | `CaseEngineChoices.cs` / `DowntimeHub.cs` | 390 |
| Persistence | `SaveLoadSession.cs` | 280 |
| Session | `GameShellViewsBuild.cs` | 390 |
| Hud | `CombatHud2D.cs` | 280 |
| Input | `FocusRouter.cs` | 260 |
| Renderer | `Game2DScreens.cs` | 340 |
| Harness | splits keep each part ≤ 400; `TacticalLoopTests` continues as PartN | ≤ 400 |

`TacticalLoopAttack.cs` may remain 391 lines until Combat step 6; 391 ≤ 400. After step 13 every `.cs` / `.sh` / `.ps1` / `.bat` is ≤ 400 with an empty exemption list.

Catalog `Contracts/AttackResults.cs` at ~360 is under 400. If a contract file would exceed 400, Catalog splits it (`AttackResults.Part2.cs`) without renaming types.

### 6.5 What this stage does not decide

Nothing in the 142 questions is left open. Ricardo does not need to pick an owner for a mixed file, a Heat-copy site, a HUD layer, or a save-helper home: those are ruled above.

The only follow-up that is **implementation**, not a remaining spec conflict: EX-02’s inverted `ICaseFileLint` must keep `ValidateDataDirectory(string)` compiling for current tests. That is a wiring detail for the Catalog/Campaign extract agents, not an unresolved boundary.

---

## 7. Stage 3R close

This document plus the amended specs are the Stage 3R deliverable. No game code, tests, or data change. Do not merge as part of Stage 3R. QA leads write tests from the amended specs and this reconciliation.
