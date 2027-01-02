# Persistence subsystem spec (Stage 3)

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Persistence port. Zero behaviour change. A different agent implements from this file plus the current Persistence sources. A third agent writes tests from this file. Do not fix listed bugs.

Base: `docs/refactor/stage2-blueprint.md` on `cursor/refactor-stage2-blueprint-cee8`. Citations `path:line` are the current tree on that branch.

Game terms: Lantern-Sparks, Fracture, retinue, Acolyte, Magister.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.8)

Persistence owns:

- v2 envelope assemble, canonical JSON, SHA-256 payload checksum
- v0/v1 → v2 migration, including pre-rename key and id maps
- slot IO (`SaveSlot` / `LoadSlot` / `ListSlots` / `DeleteSlot`)
- one-time save-directory copy (`LegacySaveDirectoryMigration`)
- payload assemble and restore, including load-time catalog checks, field-issue fill, RNG field parse, clip-ammo parse, arrival-field parse, and screen-remap **computation**

Persistence does not decide screens except by returning saved fields and a computed `ShellScreen` for Session to apply. Session passes a `SessionSaveBlob` in and applies the restored blob. Persistence must not depend on Session.

### 1.2 Owned current files (blueprint §10)

| Path | Lines |
|---|---:|
| `src/VesperInquest.Core/LegacySaveDirectoryMigration.cs` | 88 |
| `src/VesperInquest.Core/SaveLoad.cs` | 986 |
| `src/VesperInquest.Core/Shell/SaveLoadController.cs` | 529 |

Harness owns tests and `tests/prior_v1_gameshell_save.json`. Catalog owns `data/`. Session owns `GameShell`. Combat owns `TacticalLoop` serialize. Campaign owns export/import. Entities owns party/equipment/loadout. Rng owns stream types.

### 1.3 May depend on (blueprint §2.8 and §3)

Catalog, Entities, Combat (encounter serialize/deserialize), Campaign (export/import). Must not depend on Session, Rng, Rules, Grid, Hud, Input, Renderer, Harness, or Godot.

### 1.4 Callers that stay outside this subsystem

- Session: `GameShell.OpenLoad`, `OpenSave`, `CloseSave`, `SaveGame`, `LoadGame`, `ListSaveSlots` keep their current public signatures and forward to `SaveLoadSession`.
- Session and Entities: `SaveLoad.Str` / `Bool` / `Int` / `IntMap` / `StrList` / `FromJsonElement` / `CanonicalJson` / `ParseObject` / `RenameLegacyKeys` / `NormalizeLegacyId` / `NormalizeLegacyIds` / `NormalizeHomeworldId` stay callable on the `VesperInquest.Core.SaveLoad` facade.
- Renderer: both Godot front ends call `LegacySaveDirectoryMigration.Migrate(userDataDir)` before constructing `GameShell` (`godot/Scripts/Game2D/Game2D.cs:110`, `godot/Scripts/Shell.cs:44`). Persistence does not call Godot.

### 1.5 What Persistence must not do

- Write `GameShell.Screen`, `LastError`, `LastMessage`, `Party`, `CampaignState`, or battle fields.
- Construct `ShellLcg` or `CountingRandom`.
- Draw RNG.
- Refresh `tests/golden/emberreach_seed42_cases3.txt`.
- Change envelope keys, checksum, migration, slot names, or player-facing save/load strings.

Open boundary items are in §10. Assumptions there are the least invasive reading of the blueprint.

---

## 2. Data structures

Envelope dictionaries stay `Dictionary<string, object?>` because that is the current save format and the blueprint public surface. New typed DTOs wrap the session blob. No `dynamic`. Nullable enabled.

### 2.1 `SaveLoadException`

```csharp
public sealed class SaveLoadException : InvalidOperationException
{
    public string Code { get; }
    public string? Field { get; }
    public SaveLoadException(string code, string message, string? field = null);
    public Dictionary<string, object?> ToDict();
}
```

- Immutable after construction. `ToDict` returns `{ ok: false, code, error }` and includes `field` only when `Field` is non-empty (`SaveLoad.cs:18-23`).
- Owned by Persistence. Facade type remains `VesperInquest.Core.SaveLoadException`.

### 2.2 Envelope (on disk and in memory)

Required envelope fields (`SaveLoad.cs:33-34`): `schema_version`, `campaign_id`, `slot_name`, `saved_at_utc`, `checksum`, `payload`.

Required payload fields (`SaveLoad.cs:35-36`): `party`, `investigation_state`, `world_flags`, `encounter_log`, `campaign`, `shell`.

Constants:

| Name | Value |
|---|---|
| `CurrentSchemaVersion` | `2` |
| `MaxRngCalls` | `250_000` |
| `MaxRngState` | `uint.MaxValue` |
| Slot regex | `^[a-zA-Z0-9_-]{1,48}\z` (`CultureInvariant`, compiled) |

`DefaultInvestigationState` keys and defaults (`SaveLoad.cs:321-333`): `discretion=50`, `sway={}`, `clues=[]`, `leads=[]`, `heat_events=[]`, `heat=0`, `clock=0`, `case_id=""`, `conclusion_lead_id=""`, `required_lead_ids=[]`.

`DefaultCampaignSection` and `DefaultShellSection` return empty dictionaries.

Ownership: Persistence creates and consumes envelopes. Callers may hold copies. Dictionaries are mutable; Persistence must not mutate a caller-owned dictionary except where current code already copies (`new Dictionary<string, object?>(...)`).

### 2.3 `SessionSaveBlob`

Typed replacement for the shell dictionary Session currently builds in `SaveLoadController.SaveGame` (`SaveLoadController.cs:61-87`). Mutable fields with `init` so Session can fill a snapshot. Persistence reads it on save and fills a new instance on load.

```csharp
namespace VesperInquest.Core.Persistence;

public sealed class SessionSaveBlob
{
    public string ShellScreen { get; init; } = "";
    public int Seed { get; init; }
    public uint? ShellRngState { get; init; }
    public int? ShellRngCalls { get; init; }
    public string BattleReturn { get; init; } = "case";
    public bool SkirmishOnly { get; init; }
    public string? EncounterJson { get; init; }
    public string PausedSceneId { get; init; } = "";
    public string PausedCaseId { get; init; } = "";
    public IReadOnlyList<string> IntroducedMembers { get; init; } = [];
    public IReadOnlyDictionary<string, string> BattleMemberIds { get; init; }
        = new Dictionary<string, string>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, int> ClipAmmo { get; init; }
        = new Dictionary<string, int>(StringComparer.Ordinal);
    public int BattleSerial { get; init; }
    public IReadOnlyList<string> WipeFighterIds { get; init; } = [];
    public bool PendingWipeRecovery { get; init; }
    public bool BrenDutyDecided { get; init; } = true;
    public bool HasArrivalField { get; init; }
    public bool ArrivalDismissed { get; init; }
    public string ArrivalSceneId { get; init; } = "";
    public IReadOnlyList<string> SparksDeclined { get; init; } = [];
    public string? PendingSparksMember { get; init; }
    public IReadOnlyList<string> RequisitionTried { get; init; } = [];
    public string? RequisitionCaseId { get; init; }
}
```

JSON keys written today (must stay identical):

`shell_screen`, `seed`, `battle_return`, `skirmish_only`, `encounter_json`, `paused_scene_id`, `paused_case_id`, `introduced_members`, `battle_member_ids`, `clip_ammo`, `battle_serial`, `wipe_fighter_ids`, `pending_wipe_recovery`, `bren_duty_decided`, `arrival_dismissed`, `arrival_scene_id`, `sparks_declined`, `pending_sparks_member`, `requisition_tried`, `requisition_case_id`, and exactly one of `rng_state` or `rng_calls`.

`encounter_json` is JSON `null` when there is no encounter (`SaveLoadController.cs:67`). `paused_*` may be null on old saves; load uses `SaveLoad.Str(..., "")`.

`HasArrivalField` is true only when the loaded shell dictionary contains `arrival_dismissed` (`SaveLoadController.cs:172`). Old saves omit both arrival keys.

When `ShellRngState` has a value, save writes `rng_state` as `long`. Otherwise save writes `rng_calls` (`SaveLoadController.cs:84-87`).

Ownership: Session builds the save blob. Persistence owns conversion to/from the shell dictionary. Session applies the restored blob.

### 2.4 `SaveLoadCatalogs`

```csharp
public sealed class SaveLoadCatalogs
{
    public required GameData GameData { get; init; }
    public required CharGenCatalog CharGen { get; init; }
    public required CampaignCatalog Campaign { get; init; }
    public required TurnOrderCatalog TurnOrder { get; init; }
    public required JsonElement TacticalMaps { get; init; }
    public required string DataDir { get; init; }
}
```

Immutable after construction. Persistence reads catalogs; it does not load JSON files. Session (composition root) supplies this object.

### 2.5 `SaveRequest` / `SaveResult` / `LoadResult`

```csharp
public sealed class SaveRequest
{
    public required string SlotName { get; init; }
    public bool Overwrite { get; init; } = true;
    public required RetinueParty Party { get; init; }
    public CampaignRunState? CampaignState { get; init; }
    public required SessionSaveBlob Shell { get; init; }
    public required string SavedAtUtc { get; init; }
}

public sealed class SaveResult
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }
    public bool NeedsOverwriteConfirm { get; init; }
    public string PendingOverwriteSlot { get; init; } = "";
    public ShellScreen? ReturnScreen { get; init; }
}

public sealed class LoadResult
{
    public bool Ok { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }
    public RetinueParty? Party { get; init; }
    public CampaignRunState? Campaign { get; init; }
    public SessionSaveBlob? Shell { get; init; }
    public TacticalEncounterState? EncounterFirst { get; init; }
    public TacticalEncounterState? EncounterSecond { get; init; }
    public ShellScreen RestoredScreen { get; init; }
    public IReadOnlyList<string> Notices { get; init; } = [];
    public int Seed { get; init; }
    public uint? ShellRngState { get; init; }
    public int? ShellRngCalls { get; init; }
    public int BattleSerial { get; init; }
    public bool ApplyArrival { get; init; }
    public string ArrivalSceneId { get; init; } = "";
    public bool ArrivalDismissed { get; init; }
    public bool ClearPausedIfCaseChanged { get; init; }
}
```

`EncounterFirst` is the deserialize at `SaveLoadController.cs:175-178`. `EncounterSecond` is the deserialize at `:440-447`. Both must run when `encounter_json` is non-empty (B36).

`SavedAtUtc` is supplied by Session using the current stamp format so Persistence itself does not need a clock, while the written value stays `DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")` (B35). See §10.

### 2.6 Menu state owned by `SaveLoadSession`

| Field | Type | Initial | Mutability |
|---|---|---|---|
| `_saveReturn` | `ShellScreen` | `Hub` | mutable |
| `_pendingOverwriteSlot` | `string` | `""` | mutable |
| `_loadNotices` | `List<string>` | empty | mutable, cleared at each `LoadGame` |

These replace the nested controller fields (`SaveLoadController.cs:12-15`). Session does not own them.

### 2.7 Slot IO result dictionaries

Current public methods return `Dictionary<string, object?>`. Keep that shape on the facade.

| Method | Success keys | Failure |
|---|---|---|
| `SaveSlot` | `ok=true`, `slot_name`, `path`, `checksum` | `SaveLoadException.ToDict()` or `{ok:false, code:"io_error", error}` |
| `LoadSlot` | deserialize keys plus `ok=true`, `path` | `missing_slot` or `Fail` |
| `ListSlots` | `ok=true`, `slots` (ordinal-sorted names) | `Fail` |
| `DeleteSlot` | `ok=true`, `slot_name` | `missing_slot` or `Fail` |

Missing directory on `ListSlots` returns `ok=true` and an empty list (`SaveLoad.cs:890-891`).

### 2.8 Legacy directory constants

```csharp
public const string LegacyProjectDirectoryName = "Lanternfall";
public const string SavesDirectoryName = "saves";
public const string MigrationMarkerFileName = ".legacy-save-migration-v1";
```

Marker body: `legacy save migration complete\n`, UTF-8 without BOM (`LegacySaveDirectoryMigration.cs:79`).

### 2.9 Types Persistence reads, does not own

From Catalog contracts / Entities / Campaign / Combat public surfaces:

- `RetinueParty`, `PartyMember`, `MemberSnapshot` (`ToDict` / `FromDict`)
- `Party.MinPartySize` (`1`), `Party.MaxPartySize` (`6`), `Party.DefaultPartySize` (`4`)
- `CampaignRunState` (`CampaignId`, `CampaignFlags`, `Hub`, `CurrentCaseId`, `CaseState`, `Phase`, `Completed`)
- `CaseRunState` (`CurrentSceneId`, `CluesFound`, `PendingEncounter`)
- `Campaign.ExportCampaignProgressJson`, `Campaign.ImportCampaignProgressJson`
- `Downtime.InvestigationPatch` → `{ discretion, heat }` from the hub
- `TacticalLoop.SerializeEncounter`, `TacticalLoop.DeserializeEncounter`
- `Equipment.UnequipArmour`, `Equipment.SyncCharacterArmour`
- Entities loadout field-issue fill (today `LoadoutController.EnsureFieldIssue`)
- `GameData` indexer, `CharGenCatalog.Root`, `CampaignCatalog.Cases` and `Root`
- `ShellScreen` enum (`Title`, `CharGen`, `Hub`, `Case`, `Battle`, `Epilogue`, `Load`, `Save`, `Loadout`, `SpendXp`, `Requisition`)

---

## 3. State machines

### 3.1 Save-menu machine (`SaveLoadSession`)

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> SaveOpen: OpenSave [Party present]
    Idle --> Idle: OpenSave [Party null] / Fail nothing to save
    Idle --> LoadOpen: OpenLoad
    SaveOpen --> Idle: CloseSave
    LoadOpen --> Idle: CloseSave
    SaveOpen --> SaveOpen: SaveGame overwrite=false and slot exists / pending confirm
    SaveOpen --> Idle: SaveGame success and screen was Save / return to saveReturn
    SaveOpen --> SaveOpen: SaveGame failure
    LoadOpen --> LoadOpen: LoadGame failure
    LoadOpen --> Restored: LoadGame success / Session applies blob
    Restored --> Idle: Session finished apply
```

| State | Event | Guard | Next | Effect |
|---|---|---|---|---|
| Idle | `OpenSave` | party is null | Idle | error `nothing to save` |
| Idle | `OpenSave` | party present | SaveOpen | if current screen is not Save or Load, `_saveReturn = current`; clear pending slot; clear last error |
| Idle | `OpenLoad` | always | LoadOpen | clear last error |
| SaveOpen / LoadOpen | `CloseSave` | `_saveReturn` is Save or Load | Idle | Session shows Hub |
| SaveOpen / LoadOpen | `CloseSave` | otherwise | Idle | Session shows `_saveReturn` |
| SaveOpen | `SaveGame` | `overwrite=false` and slot listed | SaveOpen | `_pendingOverwriteSlot = slot`; error `Slot {slot} already holds a save. Confirm overwrite to replace it.` |
| SaveOpen | `SaveGame` | party null | SaveOpen | `nothing to save` |
| SaveOpen | `SaveGame` | write ok | Idle if screen was Save, else SaveOpen | message `Saved slot {slot}.`; clear pending |
| LoadOpen | `LoadGame` | slot fail or restore throw | LoadOpen | Session rolls back; Fail with exception message |
| LoadOpen | `LoadGame` | restore ok | Restored | Session applies blob in §8.4 order |

Terminal states for a single call: success Idle/Restored, or failure with unchanged live session (after Session rollback).

### 3.2 Schema migration machine

```mermaid
stateDiagram-v2
    [*] --> Parsed
    Parsed --> RejectNewer: schema_version > 2
    Parsed --> V2Ready: schema_version == 2
    Parsed --> V0toV1: schema_version missing or <= 0
    Parsed --> V1toV2: schema_version == 1
    V0toV1 --> V1toV2: in-memory hop, skip checksum
    V1toV2 --> V2Ready: checksum verified unless v0 hop
    V2Ready --> Loaded: envelope+payload fields, checksum, rename, party validate
    RejectNewer --> [*]
    Loaded --> [*]
```

| State | Event | Guard | Next |
|---|---|---|---|
| Parsed | version `> 2` | | RejectNewer `unsupported_schema` |
| Parsed | version `== 2` | | V2Ready (shallow copy of dict) |
| Parsed | version `<= 0` | | V0toV1 then V1toV2; `wasMigratedFromV0=true` |
| Parsed | version `== 1` | stored checksum present and matches | V1toV2 |
| Parsed | version `== 1` | missing/empty checksum | fail `missing_field` checksum |
| V2Ready | required fields + checksum | | Loaded |
| any other version after hops | | | `unsupported_schema` `no migration path from schema version {n}` |

A stored `migrated_from` on disk cannot skip v1 checksum (`SaveLoad.cs:620-623`).

### 3.3 Load restore machine

```mermaid
stateDiagram-v2
    [*] --> SnapshotTaken: Session snapshots live state
    SnapshotTaken --> SlotRead: LoadSlot
    SlotRead --> Failed: ok != true
    SlotRead --> FieldIssue: party hydrated
    FieldIssue --> MineLegacy: empty inventory and gear filled
    MineLegacy --> ImportCampaign: campaign/shell from payload or encounter_log
    ImportCampaign --> CatalogCheck
    CatalogCheck --> ParseShell: refs valid, optional unequip notices
    ParseShell --> FirstDeserialize: rng, clip ints, bren, arrival parsed
    FirstDeserialize --> Apply: Session applies party, campaign, rng, first encounter
    Apply --> Remap: RestoreLoadedScreen
    Remap --> SecondDeserialize: encounter_json non-empty
    SecondDeserialize --> Done: Battle screen
    Remap --> Done: no encounter json
    Failed --> Rollback
    FieldIssue --> Rollback: throw
    ImportCampaign --> Rollback: throw
    CatalogCheck --> Rollback: throw
    ParseShell --> Rollback: throw
    FirstDeserialize --> Rollback: throw
    Apply --> Rollback: throw
    SecondDeserialize --> Rollback: throw
    Rollback --> [*]
    Done --> [*]
```

Parse of RNG, clip ammo, Bren duty, and arrival happens **before** live mutation (`SaveLoadController.cs:162-178`). First encounter deserialize also happens before mutation. Second deserialize happens inside screen restore after mutation.

### 3.4 Legacy directory copy machine

```mermaid
stateDiagram-v2
    [*] --> CheckMarker
    CheckMarker --> Done: marker exists
    CheckMarker --> NoOp: blank dir, no parent, legacy==current, or legacy saves missing
    CheckMarker --> Copy: legacy saves exist
    Copy --> WriteMarker: every copy succeeded or dest already present
    Copy --> RetryLater: any exception, no marker
    WriteMarker --> Done
    NoOp --> Done
    RetryLater --> [*]
    Done --> [*]
```

`Migrate` never throws. Failures leave no marker.

---

## 4. Invariants

Tests cite these ids.

**Persistence-INV-01.** Core Persistence files never reference Godot.

**Persistence-INV-02.** Persistence never holds or writes `GameShell`. Session applies screens and rollback.

**Persistence-INV-03.** `CurrentSchemaVersion` is 2. Saves written by `SerializeSave` / `SaveSlot` have `schema_version` 2.

**Persistence-INV-04.** Payload checksum is lowercase hex SHA-256 of UTF-8 canonical JSON of the payload (`SaveLoad.cs:300-305`).

**Persistence-INV-05.** Canonical JSON sorts object keys with `StringComparer.Ordinal`, emits no extra whitespace, writes integers in decimal, and rejects floats (`SaveLoad.cs:207-274`).

**Persistence-INV-06.** Canonical strings escape `"`, `\`, `\b`, `\f`, `\n`, `\r`, `\t`, and chars `< 0x20` as `\u` plus four lowercase hex digits. Other chars are written raw (`SaveLoad.cs:277-298`).

**Persistence-INV-07.** JSON parse accepts only integer numbers. `TryGetInt32` then `TryGetInt64`; otherwise `invalid_payload` `canonical payload numbers must be integers` (`SaveLoad.cs:184-188`).

**Persistence-INV-08.** Slot names match `^[a-zA-Z0-9_-]{1,48}\z`. The resolved path parent must equal the save-directory root or `invalid_slot` `slot path escaped the save directory`.

**Persistence-INV-09.** `SaveSlot` writes UTF-8 without BOM to `.{slot}.{guid:N}.tmp`, `Flush(true)`, then `File.Move(..., overwrite: true)`. On failure the temp file is deleted if it exists (`SaveLoad.cs:850-864`).

**Persistence-INV-10.** `SaveSlot` re-deserializes the envelope, recomputes checksum from the hydrated payload, and writes `slot_name` from the argument, not from the envelope (`SaveLoad.cs:838-848`).

**Persistence-INV-11.** `ListSlots` returns only `*.json` names that match the slot regex, ordinal-sorted. The migration marker is not a `.json` file and is not listed.

**Persistence-INV-12.** v0 → v1 skips checksum. Stored v1 requires a non-empty checksum that matches the stored payload **before** rename (`SaveLoad.cs:588-600`, `:620-623`).

**Persistence-INV-13.** v2 deserialize verifies checksum against the stored payload, then `RenameLegacyKeys` (`SaveLoad.cs:769-775`).

**Persistence-INV-14.** When both a legacy key and its current key exist, the current key wins and the legacy key is dropped (`SaveLoad.cs:446-454`).

**Persistence-INV-15.** Legacy id rename is exact-string only. Prose is never rewritten (`SaveLoad.cs:401-408`).

**Persistence-INV-16.** Homeworld ids `feral_world` → `bracken_world` and `voidborn` → `shipborn` only when the key is `homeworld_id` or `homeworld` (`SaveLoad.cs:430-437`, `:465`).

**Persistence-INV-17.** v1 stash lift: first `encounter_log` dict with `campaign_id` and without `shell_screen` becomes campaign; first dict with `shell_screen` becomes shell; other entries stay in `encounter_log` (`SaveLoad.cs:629-651`). Payload `campaign` / `shell` dicts win over lifted ones (`:660-663`).

**Persistence-INV-18.** After v2 migrate, missing `campaign_id` becomes payload `campaign_id` or `"legacy"`; missing `slot_name` becomes `"legacy"`; missing `saved_at_utc` becomes `"1970-01-01T00:00:00Z"` (`SaveLoad.cs:680-684`). Same defaults on v0 (`:564-568`).

**Persistence-INV-19.** `DeserializeSave` rebuilds party via `RetinueParty.FromDict` then `ValidatePartyRanges`. Returned `checksum` is the recomputed expected value (`SaveLoad.cs:776-802`).

**Persistence-INV-20.** Party ranges: `max_size` in `1..6`; member count `1..6`; `seals >= 0`; per member `crowns >= 0`; `max_wounds` in `1..100`; `wounds` in `0..max_wounds`; `sway` in `0..100`; each characteristic in `1..100`; `corruption` and `fracture` in `0..100`; `sparks_max` in `0..20` and `sparks_current` in `0..sparks_max`; xp fields `>= 0`; `career_rank` in `1..20`; member id non-blank; leader id names a member when non-empty; member ids unique (`SaveLoad.cs:916-957`).

**Persistence-INV-21.** `encounter_log` dicts that contain `rng_calls` must have calls in `0..250000`. Shell `rng_calls` same range. Shell `rng_state` must be in `0..uint.MaxValue` (`SaveLoad.cs:960-985`).

**Persistence-INV-22.** Save writes `campaign_id` = `CampaignState?.CampaignId ?? "skirmish"`, `encounter_log` = `[]`, investigation = hub patch or default investigation, world flags = campaign flags or empty (`SaveLoadController.cs:54-97`).

**Persistence-INV-23.** Persist screen is `_saveReturn` when current screen is Save or Load; otherwise the current screen (`SaveLoadController.cs:60`).

**Persistence-INV-24.** Successful save message is exactly `Saved slot {slotName}.` Successful load with no notices is `Loaded slot {slotName}.` With notices: that sentence, a space, then notices joined by a single space (`SaveLoadController.cs:101`, `:205-207`).

**Persistence-INV-25.** Load field-issue: if a member has empty `Inventory` **and** empty `Gear`, Entities field-issue fill runs (`SaveLoadController.cs:137-141`).

**Persistence-INV-26.** Campaign progress without `campaign_id` is treated as missing. Empty shell dict is treated as missing. Then `encounter_log` is mined: first dict with `campaign_id`, first dict with `shell_screen` (`SaveLoadController.cs:144-154`).

**Persistence-INV-27.** Catalog check throws `unknown_inventory`, `unknown_weapon`, `unknown_case`, `unknown_scene`, or `unknown_clue` for unknown ids. Equipped weapon or armour not in inventory∪gear is unequipped and a notice is appended; load still succeeds (`SaveLoadController.cs:291-334`).

**Persistence-INV-28.** Weapon unequip notice: `{Name} had equipped weapon '{id}' that is not in inventory or gear, so it was unequipped.` Armour notice uses `equipped armour`.

**Persistence-INV-29.** Missing `bren_duty_decided` loads as `true` (`SaveLoadController.cs:167`).

**Persistence-INV-30.** If `rng_state` is present, restore uses that LCG state. Else restore uses `CountingRandom(seed)` skipped `rng_calls` times (default 0) (`SaveLoadController.cs:489-501`). Persistence returns the values; Session constructs the stream (§10).

**Persistence-INV-31.** Clip-ammo values are validated with `ToInt32` during parse; apply happens later via Combat `RestoreClipAmmo` (B47).

**Persistence-INV-32.** Non-empty `encounter_json` is deserialized twice with the same catalog, maps, and data dir (B36). After the second deserialize, screen is `Battle`.

**Persistence-INV-33.** If there is no encounter JSON and `CaseState.PendingEncounter` is non-null, screen is `Case` (`SaveLoadController.cs:450-454`).

**Persistence-INV-34.** Screen remap heuristics at `SaveLoadController.cs:455-481` stay exactly as written (B37), including Save/Battle/Case fallbacks and the final phase fallback.

**Persistence-INV-35.** Failed load restores the Session snapshot listed in §8.5, including arrival revision. Notices from the failed attempt are discarded with the next load's clear, and live state matches the snapshot.

**Persistence-INV-36.** `LegacySaveDirectoryMigration.Migrate` never overwrites an existing dest file, never deletes or edits sources, copies `*.json` top-directory only, ordinal filename order, writes the marker only after all copies succeed (`LegacySaveDirectoryMigration.cs:48-80`).

**Persistence-INV-37.** `Migrate` swallows every exception and writes no marker on failure.

**Persistence-INV-38.** `tests/prior_v1_gameshell_save.json` still loads: schema 1, campaign and shell stashed in `encounter_log`, legacy keys (`fate_*`, `insanity`, `influence`, `subtlety`, `ws`/`bs`/`fel`).

**Persistence-INV-39.** Persistence performs zero RNG draws.

**Persistence-INV-40.** Every Persistence `.cs` file is ≤ 400 physical lines after the port.

**Persistence-INV-41.** `IntMap` returns an empty map when the value is missing, null, or not `Dictionary<string, object?>`. `StrList` returns empty unless the value is `List<object?>` or `List<string>`. Null list items in `List<object?>` are skipped; other items use `Convert.ToString` (`SaveLoad.cs:137-157`).

**Persistence-INV-42.** `Bool` accepts only `bool` or JSON true/false. Other types throw `invalid_save` `{key} must be a boolean`.

**Persistence-INV-43.** `ToInt32` accepts `int`, in-range `long`/`uint`/`ulong`, `short`, `byte`, and JSON int32. Strings and floats throw `invalid_save`.

**Persistence-INV-44.** Known item ids are the union of `weapons`/`gear`/`armour` catalog ids and chargen `starting_gear`/`gear`/`weapons`/`armour` strings on `homeworlds`, `backgrounds`, `careers`, `starting_loadouts` (`SaveLoadController.cs:382-408`).

**Persistence-INV-45.** Known clue ids are case `clues` keys, `add_clues` strings under choice `effects` / `on_success` / `on_failure`, and every `bonus_clues` string in the campaign root (`SaveLoadController.cs:337-380`).

**Persistence-INV-46.** `BuildPayload` accepts `RetinueParty` or a party dictionary; any other type throws `invalid_payload` `party must be a RetinueParty or dict`. Missing payload and party throws `payload or party is required`.

**Persistence-INV-47.** `NormalizePayload` replaces a missing or non-dict `campaign` / `shell` with empty dicts (`SaveLoad.cs:311-318`).

**Persistence-INV-48.** `GameShell` named slots remain `slot_1`, `slot_2`, `slot_3`. Default save/load slot name remains `emberreach`. Default `overwrite` remains `true`.

---

## 5. Public API header

Facades keep current names in `namespace VesperInquest.Core`. New types live in `VesperInquest.Core.Persistence`. During the port, facades forward.

### 5.1 `SaveLoadException`

| Member | Pre | Post | Errors |
|---|---|---|---|
| ctor `(code, message, field=null)` | none | `Code`/`Field` set | none |
| `ToDict()` | none | dict as §2.1 | none |

### 5.2 Coercion and JSON (`SaveLoad` facade)

All of these keep current signatures.

```csharp
public static string Str(IDictionary<string, object?> payload, string key, string fallback = "");
public static int Int(IDictionary<string, object?> payload, string key, int fallback = 0);
public static int ToInt32(object? value, string key = "value");
public static long Long(IDictionary<string, object?> payload, string key, long fallback = 0);
public static uint UInt(IDictionary<string, object?> payload, string key, uint fallback = 0);
public static bool Bool(IDictionary<string, object?> payload, string key, bool fallback = false);
public static Dictionary<string, int> IntMap(IDictionary<string, object?> payload, string key);
public static List<string> StrList(IDictionary<string, object?> payload, string key);
public static List<Dictionary<string, object?>> DisorderList(IDictionary<string, object?> payload, string key);
public static object? FromJsonElement(JsonElement element);
public static Dictionary<string, object?> ParseObject(string text);
public static string CanonicalJson(object? value);
public static string PayloadChecksum(object payload);
```

Preconditions: `payload` non-null. Missing/null key returns fallback for `Str`/`Int`/`Long`/`UInt`/`Bool`.

Postconditions: see INV-04 through INV-07, INV-41 through INV-43. `UInt` uses `Long` then rejects `< 0` or `> MaxRngState`. `ParseObject` requires a JSON object root.

Errors: `malformed_json`, `invalid_save`, `invalid_payload`.

`DisorderList`: missing or non-`List<object?>` → empty. Dict items are copied. Non-null non-dict items become `{ id: Convert.ToString(item) }` (`SaveLoad.cs:160-169`).

### 5.3 Defaults, migrate, serialize

```csharp
public static Dictionary<string, object?> DefaultCampaignSection();
public static Dictionary<string, object?> DefaultShellSection();
public static Dictionary<string, object?> DefaultInvestigationState();
public static Dictionary<string, object?> MigrateSaveData(object? data);
public static Dictionary<string, object?> BuildPayload(
    object party,
    IDictionary<string, object?>? investigationState = null,
    IEnumerable<string>? worldFlags = null,
    IEnumerable<object?>? encounterLog = null,
    IDictionary<string, object?>? campaign = null,
    IDictionary<string, object?>? shell = null);
public static Dictionary<string, object?> SerializeSave(
    string campaignId, string slotName, string savedAtUtc,
    Dictionary<string, object?>? payload = null, object? party = null,
    IDictionary<string, object?>? investigationState = null,
    IEnumerable<string>? worldFlags = null,
    IEnumerable<object?>? encounterLog = null,
    IDictionary<string, object?>? campaign = null,
    IDictionary<string, object?>? shell = null);
public static string SerializeSaveText(/* same args as SerializeSave */);
public static Dictionary<string, object?> DeserializeSave(object data);
```

`MigrateSaveData`: string → parse; must be dict. Version rules in §3.2. v2 returns a shallow copy.

`SerializeSave`: if payload is null, `party` is required. Normalize, require payload fields, checksum the pre-canonical payload via `PayloadChecksum` (which canonicalizes internally), store canonical payload.

`DeserializeSave`: string or dict; else `malformed_json`. Migrate, require envelope and payload fields, checksum, rename, hydrate party, validate party/log/shell rng. Investigation falls back to default if not a dict. `world_flags` / `encounter_log` fall back to empty lists.

Internal helpers that must remain on the facade with `internal` visibility:

```csharp
internal static string NormalizeLegacyId(string id);
internal static List<string> NormalizeLegacyIds(IEnumerable<string> ids);
internal static string NormalizeHomeworldId(string homeworldId);
internal static Dictionary<string, object?> RenameLegacyKeys(Dictionary<string, object?> node);
```

Campaign, CaseEngine, Party, and CharGen already call these.

### 5.4 Slot IO

```csharp
public static string ValidateSlotName(string slotName);
public static Dictionary<string, object?> SaveSlot(string directory, string slotName, object envelope);
public static Dictionary<string, object?> LoadSlot(string directory, string slotName);
public static Dictionary<string, object?> ListSlots(string directory);
public static Dictionary<string, object?> DeleteSlot(string directory, string slotName);
```

`ValidateSlotName`: null treated as `""`; mismatch throws `invalid_slot`.

`SaveSlot` / `LoadSlot` / `DeleteSlot`: never throw; catch and return `Fail`. `LoadSlot` missing file: `missing_slot` `slot {slotName} does not exist`. `SaveSlot` creates the directory.

`ListSlots`: missing directory → empty success.

### 5.5 `LegacySaveDirectoryMigration`

```csharp
public static string GetLegacySavesDirectory(string currentUserDataDir);
public static string GetMarkerPath(string currentUserDataDir);
public static void Migrate(string currentUserDataDir, string savesDirectoryName = SavesDirectoryName);
```

`GetLegacySavesDirectory`: blank → `""`; no parent → `""`; else `{parent}/{LegacyProjectDirectoryName}/saves`.

`GetMarkerPath`: `{currentUserDataDir}/{MigrationMarkerFileName}` (no full-path normalize).

`Migrate`: §3.4 and INV-36/37. Blank current dir or blank saves name returns immediately.

### 5.6 `SaveLoadSession`

```csharp
public sealed class SaveLoadSession
{
    public SaveLoadSession(string saveDirectory, SaveLoadCatalogs catalogs);
    public ShellScreen SaveReturn { get; }
    public string PendingOverwriteSlot { get; }
    public SaveMenuResult OpenLoad(ShellScreen currentScreen);
    public SaveMenuResult OpenSave(ShellScreen currentScreen, bool hasParty);
    public SaveMenuResult CloseSave();
    public SaveResult SaveGame(SaveRequest request, ShellScreen currentScreen, IReadOnlyList<string> existingSlots);
    public LoadResult LoadGame(string slotName, int currentSeed, int currentBattleSerial);
    public List<string> ListSaveSlots();
}

public sealed class SaveMenuResult
{
    public ShellScreen Screen { get; init; }
    public string LastError { get; init; } = "";
    public bool Failed { get; init; }
}
```

`SaveGame` preconditions: Session has already called Combat `WriteBattleWounds` and Session `SyncPartySeals` (today `SaveLoadController.cs:52-53`). `SavedAtUtc` is the B35 stamp. `existingSlots` is `ListSaveSlots()`.

`SaveGame` postconditions: on success the slot file exists and `SaveResult.Message` is INV-24. If `currentScreen` was Save, `ReturnScreen` is `_saveReturn`. On overwrite refusal, `NeedsOverwriteConfirm` is true and no file is written.

`LoadGame` preconditions: `slotName` is the requested slot. `currentSeed` / `currentBattleSerial` are used when the shell blob omits those keys (`ParseRng` starts from host values, `SaveLoadController.cs:162-165`).

`LoadGame` postconditions: on success, `Party` is hydrated and catalog-checked; `EncounterFirst` / `EncounterSecond` follow B36; `RestoredScreen` follows INV-32–34; Session still must apply battle remap, clip ammo, sparks, requisition, introduced members, arrival, and `ClearPausedSceneIfCaseChanged` in the current order (§8.4). On failure, `Ok=false`, `Error` is the exception message, and Persistence has not required Session to keep partial state.

Caught load exceptions, in current order (`SaveLoadController.cs:211-225`): `SaveLoadException`, `CampaignException`, `CaseEngineException`, `DowntimeException`, `PartyException`, `TacticalLoopException`, `TacticalGridException`, `JsonException`, `FormatException`, `InvalidCastException`, `OverflowException`, `InvalidOperationException`, `KeyNotFoundException`, `ArgumentException`, `IOException`. Each becomes `FailLoad` with `ex.Message`.

`ListSaveSlots`: `ListSlots` names; missing/failed list → empty list (`SaveLoadController.cs:283-288`).

### 5.7 Screen remap (pure)

```csharp
public static class SaveLoadScreenRemap
{
    public static ShellScreen Remap(
        SessionSaveBlob? shell,
        CampaignRunState? campaign,
        bool encounterJsonPresent,
        bool pendingEncounter);
}
```

Implements `RestoreLoadedScreen` decisions only. Does not write Session state. Exact branches: §8.3.

### 5.8 Session apply contract (not Persistence API)

Session keeps:

```csharp
public void OpenLoad();
public void OpenSave();
public void CloseSave();
public bool SaveGame(string slotName = "emberreach", bool overwrite = true);
public bool LoadGame(string slotName = "emberreach");
public List<string> ListSaveSlots();
```

Session maps `SaveResult`/`LoadResult` onto `LastError`/`LastMessage` with the same strings as today. Failed operations call `Fail`, which sets both `LastError` and `LastMessage` to the message (`GameShell.cs:1205-1208`).

---

## 6. File plan

Hard ceiling 400 physical lines. Estimates are post-split targets.

### 6.1 Facades at current paths (until Session step 9 / facade retirement)

| File | Responsibility | Est. lines | Maps from |
|---|---|---:|---|
| `src/VesperInquest.Core/SaveLoad.cs` | Public facade forwarding to Persistence types | 180 | `SaveLoad.cs` |
| `src/VesperInquest.Core/LegacySaveDirectoryMigration.cs` | Public facade | 40 | same file |
| `src/VesperInquest.Core/Shell/SaveLoadController.cs` | Nested facade until Session removes the nest; forwards to `SaveLoadSession` | 80 | `SaveLoadController.cs` |

### 6.2 New Persistence files (blueprint §11.9 plus splits required by the ceiling)

| File | Responsibility | Est. lines | Maps from |
|---|---|---:|---|
| `Persistence/SaveLoadException.cs` | Exception + `ToDict` | 30 | `SaveLoad.cs:8-24` |
| `Persistence/SaveCoerce.cs` | `Str`/`Int`/`ToInt32`/`Long`/`UInt`/`Bool`/`IntMap`/`StrList`/`DisorderList` | 180 | `SaveLoad.cs:38-170` |
| `Persistence/SaveChecksum.cs` | JSON parse, canonicalize, canonical write, SHA-256 | 200 | `SaveLoad.cs:172-305` |
| `Persistence/SaveEnvelope.cs` | Defaults, `BuildPayload`, `SerializeSave`, `SerializeSaveText`, `DeserializeSave` | 220 | `SaveLoad.cs:307-333`, `:691-804` |
| `Persistence/SaveValidate.cs` | Party ranges, encounter-log rng, shell rng | 90 | `SaveLoad.cs:916-985` |
| `Persistence/SaveLegacyRename.cs` | Key/id/homeworld maps and recursive rename | 200 | `SaveLoad.cs:335-472` |
| `Persistence/SaveMigrateV0.cs` | v0 member slug, party lift, v0→v1 | 160 | `SaveLoad.cs:474-586` |
| `Persistence/SaveMigrateV1.cs` | v1 checksum, stash lift, v1→v2, `MigrateSaveData` | 160 | `SaveLoad.cs:588-689` |
| `Persistence/SaveSlots.cs` | Slot name, path jail, save/load/list/delete | 160 | `SaveLoad.cs:806-914` |
| `Persistence/SessionSaveBlob.cs` | Blob type and shell-dict conversion | 180 | `SaveLoadController.cs:61-87` and load reads |
| `Persistence/SaveLoadCatalogs.cs` | Catalog handle bag | 30 | host catalog fields used by restore |
| `Persistence/SaveLoadSession.cs` | Menu state, save assemble, load orchestration, list slots | 280 | `SaveLoadController.cs:10-250`, `:283-288` |
| `Persistence/SaveLoadRestore.cs` | Field-issue, legacy mine, campaign import, rng/clip/arrival parse, double deserialize | 220 | `SaveLoadController.cs:137-204`, `:253-281`, `:484-527` |
| `Persistence/SaveLoadCatalogCheck.cs` | Known items/clues, unequip notices | 180 | `SaveLoadController.cs:291-408` |
| `Persistence/SaveLoadScreenRemap.cs` | Screen heuristics | 90 | `SaveLoadController.cs:411-482` |
| `Persistence/LegacySaveDirectoryMigration.cs` | One-time directory copy | 90 | current file |
| `Persistence/SaveLoadResults.cs` | `SaveRequest`, `SaveResult`, `LoadResult`, `SaveMenuResult` | 80 | new DTOs |

Largest planned file: `SaveLoadSession.cs` at ~280 lines.

`SaveLoad.cs` (986) and `SaveLoadController.cs` (529) must be split in Persistence step 8. `LegacySaveDirectoryMigration.cs` (88) may move as a whole.

---

## 7. Determinism

Persistence touches **no RNG streams** and performs **zero draws**.

It persists stream **state**:

- Shell: `rng_state` when the live shell stream exposes a `uint` state; otherwise `rng_calls` (`SaveLoadController.cs:84-87`).
- Encounter: inside `encounter_json` produced by Combat `SerializeEncounter` (Combat owns `rng_state` inside that blob).
- Seed and `battle_serial` are stored as integers, not drawn.

Load restores those values. Session reconstructs `ShellLcg(rng_state)` or `CountingRandom(seed)` + `Skip(rng_calls)`. Persistence must not skip, reseed, or merge streams.

`SaveSlot` temp names use `Guid.NewGuid()`. That Guid is not game RNG and must not be written into the save file.

`saved_at_utc` uses UTC wall clock (B35). It is not an RNG input.

Canonical key order is ordinal, so checksum is deterministic for a given payload.

---

## 8. Behaviour preservation

Port with zero behaviour change. Every item below stays byte-identical or call-identical.

### 8.1 Envelope, checksum, slots (`SaveLoad.cs`)

- Schema 2 envelope field set and payload field set.
- Canonical JSON and checksum as INV-04–07.
- `SerializeSave` checksums via `PayloadChecksum(payload)` while storing the canonical payload (`:744-745`).
- `SaveSlot` rewrite path INV-10.
- Atomic temp write INV-09.
- Slot jail INV-08.
- `ListSlots` / `DeleteSlot` / missing-slot messages.
- Coercion quirks INV-41–43. `Str` uses `value as string ?? Convert.ToString(value) ?? fallback`.
- `FromJsonElement` object → `Dictionary<string, object?>`, array → `List<object?>`.
- Unsupported JSON token: `malformed_json` `unsupported JSON token`.
- Non-object root: `save data must be a JSON object`.
- Invalid JSON: `save text is not valid JSON: {ex.Message}`.
- Unsupported canonical type: `unsupported canonical value type {TypeName}`.
- Float/decimal canonical: `canonical payload numbers must be integers`.
- `ulong` above `long.MaxValue` same error.
- v0 characters search order: top-level `characters` then `party`, then payload `characters` then `party` (`:518-522`).
- v0 party dict with `members` uses `RetinueParty.FromDict`; else list required or `missing_field` `legacy save needs a characters or party list`.
- v0 seals: `currency` else `seals` else payload `seals` else 0.
- v0 `max_size`: data `max_size` else `Max(4, members.Count == 0 ? 4 : members.Count)`; if still `< Members.Count`, `Min(6, Max(Members.Count, 1))` (`:539`, `:550-551`).
- v0 investigation overlays default investigation; world flags from data, payload, data `flags`, or `[]`; encounter log from data, payload, or `[]`.
- Legacy member without id: slug of name (`letter/digit` lowercased, else `_`, trim `_`); empty slug → `member_{index+1}` (`:474-478`). Default role `acolyte`, slot `mid`, active true.
- If entry has `id` and `snapshot`, round-trip `PartyMember.FromDict(dict).ToDict()` (`:483-484`).
- `NormalizePayload` INV-47.
- Investigation defaults INV / §2.2. `BuildPayload` overlays caller investigation keys onto defaults.
- Party `FromDict` already clamps seals to `>= 0` and repairs leader; range check still runs after that.

Legacy key map (`SaveLoad.cs:338-400`) and id map (`:409-418`) stay complete and unchanged, including characteristic ids `ws`/`bs`/`fel` → `mel`/`mrk`/`prs`.

### 8.2 Save assemble (`SaveLoadController.SaveGame`)

Order:

1. No party → `nothing to save`.
2. `overwrite=false` and slot exists → pending confirm message.
3. Clear pending slot.
4. Session/Combat `WriteBattleWounds`, Session `SyncPartySeals`.
5. Investigation patch or default investigation.
6. Campaign export JSON parsed with `ParseObject`, or default campaign section.
7. Persist screen INV-23.
8. Shell blob keys §2.3, including B47 `clip_ammo` separate from encounter combatant ammo (`:72`).
9. `rng_state` or `rng_calls`.
10. `SerializeSave(..., DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"), encounterLog: [])`.
11. `SaveSlot`. Failure → Fail with saved error or `save failed`.
12. Success message; if screen is Save, return to `_saveReturn`.
13. `SaveLoadException` → Fail with `ex.Message`.

### 8.3 Screen remap (`SaveLoadController.cs:411-482`) — B37

Always, before screen choice:

- `SkirmishOnly` = blob bool default false
- `BattleReturn` = blob string default `"case"` (null blob → `"case"`)
- clear wipe ids; `PendingWipeRecovery` = blob bool default false
- append non-empty wipe fighter ids
- paused scene/case from blob or `""`
- restore introduced members; if key absent and introduced set empty, add every party member id (`:513-526`)
- sparks declined from `sparks_declined` else legacy `fate_declined`
- pending sparks from `pending_sparks_member` else `pending_fate_member`; empty → null
- requisition tried / case id; empty case → null

Then:

1. Non-empty `encounter_json` → second deserialize, Combat remap/sync/refresh, screen `Battle`, return.
2. Else pending encounter → screen `Case`, return.
3. Else parse `shell_screen` as `ShellScreen`. `Load` is rejected (`screen is not ShellScreen.Load`).
4. `Save` becomes Case if campaign has case state and current case id; else Title if no campaign; else Hub.
5. `Battle` becomes Case if pending encounter; else Hub if phase `downtime`; else Title if no campaign; else Case.
6. `Case` without case state or current case id becomes Title if no campaign; else Epilogue if completed or phase `epilogue`/`complete`; else Hub.
7. Assign screen; Session `ClearPausedSceneIfCaseChanged`.
8. If parse fails: no campaign → Title; else Epilogue if completed or phase epilogue/complete; else Hub if phase downtime; else Case.

After remap, if campaign is null and screen is Title or Load, Session sets Title if no encounter else Battle (`:200-203`).

These heuristics can diverge from `ShellTransitions.ScreenForCampaign`. Keep the divergence (B37).

### 8.4 Successful load apply order

Session snapshot first (`:112-129`), including arrival revision.

Then Persistence:

1. `LoadSlot`; fail → Fail with error or `load failed`.
2. Field-issue INV-25.
3. Campaign/shell mine INV-26.
4. If progress non-null: `ImportCampaignProgressJson(CanonicalJson(progress), dataDir)`.
5. Catalog check INV-27/28/44/45.
6. Parse seed, rng, battle serial, clip ints, Bren, arrival. First deserialize if encounter JSON present (B36).

Then Session applies, matching `:180-203`:

1. Assign party and campaign.
2. If campaign non-null, `Hub.AttachParty(party)`.
3. `ResetSessionState`, Combat `ResetForNewCampaign`.
4. Assign seed, rng, battle serial.
5. Restore Bren duty.
6. Arrival: if `HasArrivalField`, restore saved scene and dismissed flag; else restore `LoadedSceneId()` with dismissed = scene id non-empty (`:258-267`). `LoadedSceneId`: current case scene if non-empty; else `"hub:" + Hub().SafehouseName` if campaign present (`Hub` `InvalidOperationException` / `ArgumentException` → `""`); else `""` (`:269-281`).
7. Combat `RestoreClipAmmo`.
8. If first encounter non-null, assign it.
9. If campaign non-null: `SyncPartySeals`, then remap screen. Else remap, then Title/Load fallback §8.3.
10. LastMessage INV-24; LastError `""`.

`ResetForNewCampaign` zeros battle serial; load then writes the saved serial (`:185-188`). Keep that order.

### 8.5 Failed load rollback (`SaveLoadController.cs:227-249`)

Restore: party, campaign, encounter, screen (`RestoreScreen`, bypassing transition checks), seed, rng, battle serial, clip ammo map, battle member ids, introduced members, paused scene/case, skirmish flag, battle return, Bren duty, arrival scene/dismissed/**revision**. Then `Fail(ex.Message)`.

`_loadNotices` is cleared at the start of load (`:130`) and is not part of the snapshot.

### 8.6 Arrival old-save rule

Old saves without `arrival_dismissed` suppress arrival for the loaded scene only, so a different scene still shows its banner (`:253-266`).

### 8.7 Legacy directory copy

Exact algorithm in `LegacySaveDirectoryMigration.cs:35-87`, including ordinal ignore-case equality checks, materialize file list before creating dest, `File.Copy(..., overwrite: false)`, marker text, swallowed exceptions.

### 8.8 Known bugs preserved (blueprint §12, this subsystem)

| Id | Bug | Evidence | Keep |
|---|---|---|---|
| B35 | Save envelope stamps `DateTime.UtcNow` | `SaveLoadController.cs:91` | Same format string and UTC clock. Not used for rules. |
| B36 | Encounter deserialized twice on load | `SaveLoadController.cs:175-178`, `:440-447` | Both calls, same arguments. |
| B37 | Screen remap heuristics can diverge from `ShellTransitions.ScreenForCampaign` | `SaveLoadController.cs:455-481` | Exact branches in §8.3. |
| B47 | Clip ammo persisted separately from encounter combatant | `SaveLoadController.cs:72` | Keep `clip_ammo` on the shell blob; restore via Combat `RestoreClipAmmo`. |

No other §12 row is owned by Persistence files.

### 8.9 Other preserved quirks in these files

- `SaveSlot` accepts `object` envelope (string or dict) even though the blueprint sketch shows a dictionary. Keep `object` on the facade.
- `DeserializeSave` after migrate requires payload campaign/shell to be dicts; missing keys fail `missing_field`.
- v2 `MigrateSaveData` does not itself verify checksum; `DeserializeSave` does.
- `Int` fallback is unused when the key is present and invalid; invalid throws.
- `ListSaveSlots` ignores `ListSlots` failure and returns `[]`.
- OpenSave while already on Save or Load keeps the previous `_saveReturn` (`:34`).
- CloseSave from Save/Load return goes to Hub if `_saveReturn` is Save or Load (`:27`).
- `ParseRng` re-checks `rng_calls` even though `ValidateShellRng` already did (`:496-498`).
- Load catch list does not include every exception type; unlisted exceptions propagate. Keep the list.

### 8.10 Player-facing strings (exact)

- `nothing to save`
- `Slot {slotName} already holds a save. Confirm overwrite to replace it.`
- `Saved slot {slotName}.`
- `Loaded slot {slotName}.`
- `Loaded slot {slotName}. {notice1} {notice2}...`
- `save failed` / `load failed` only when the slot dict has no error string
- Slot IO: `slot name must match ^[a-zA-Z0-9_-]{1,48}$`
- `slot path escaped the save directory`
- `slot {slotName} does not exist`
- `save checksum does not match payload`
- `schema version {n} is newer than 2`

---

## 9. Test hooks

Headless. No Godot.

### 9.1 Seams

| Seam | Purpose |
|---|---|
| Temp directory as `saveDirectory` | Slot IO without user-data paths |
| Injected `SavedAtUtc` | Freeze B35 in unit tests; production Session still stamps UtcNow |
| `SaveLoadCatalogs` constructed from `CatalogLoader` or existing loaders | Catalog checks without `GameShell` |
| Pure `CanonicalJson` / `PayloadChecksum` / `MigrateSaveData` / `DeserializeSave` | Envelope tests with in-memory dicts |
| Pure `SaveLoadScreenRemap.Remap` | B37 table tests with fake campaign/case snapshots |
| `LegacySaveDirectoryMigration.Migrate` on two temp sibling directories | Marker, no-overwrite, retry |
| Facade `SaveLoad.*` | Existing Harness tests keep compiling |
| `LoadResult` | Assert double deserialize, notices, restored blob without applying Session |

Do not inject a fake RNG. Persistence draws none.

### 9.2 QA lock-down list

1. Round-trip Emberreach save at seed 42: party, campaign, shell keys, checksum, slot file canonical JSON.
2. Load `tests/prior_v1_gameshell_save.json` (INV-38).
3. v0 characters list, v1 checksum required, v2 checksum mismatch, schema 3 rejected.
4. Stored `migrated_from` on a v1 file does not skip checksum.
5. Legacy key and id maps, including both-keys-present (current wins).
6. Slot regex, path escape, list order, delete missing, save overwrite false.
7. Atomic save leaves no temp file on success.
8. Party range failures (INV-20) and rng bounds (INV-21).
9. Unknown item/weapon/case/scene/clue throw; unequip notices succeed.
10. Field-issue when inventory and gear are both empty.
11. `encounter_log` mining when campaign/shell missing.
12. Double deserialize (B36): instrument Combat deserialize or compare `EncounterFirst`/`EncounterSecond`.
13. Screen remap table (B37) for Save, Battle, Case, Load, missing screen, pending encounter, downtime, epilogue, skirmish with no campaign.
14. Failed load rollback including arrival revision (INV-35).
15. Arrival present vs absent (INV / §8.6).
16. `bren_duty_decided` default true.
17. `rng_state` vs legacy `rng_calls` restore values (no draw-order change).
18. Clip ammo round-trip (B47).
19. Wipe flags and pending wipe recovery survive save/load.
20. Legacy directory copy: copy, skip existing, marker blocks resurrection, failure writes no marker.
21. Canonical checksum stability: key order independent of insertion order.
22. Golden transcript unchanged (`--check-golden`). Save files are not in the golden transcript; gameplay must stay identical.
23. Existing Harness files that already pin this surface: `PartySaveTests`, `LegacySaveMigrationTests`, `LegacySaveDirectoryMigrationTests`, `ArrivalPersistenceTests`, `GameShellTests` save/load cases.

---

## 10. Open boundary questions

The blueprint is followed. These points are ambiguous. Each assumption is the least invasive reading.

**Q1. Persistence must not depend on Rng, but load currently constructs `ShellLcg` and `CountingRandom` (`SaveLoadController.cs:491-500`).**  
Assumption: Persistence returns `ShellRngState` / `ShellRngCalls` / `Seed`. Session constructs the stream. Draw order unchanged.

**Q2. Blueprint says Persistence does not decide screens, yet §11.9 assigns `SaveLoadScreenRemap.cs` here and B37 cites remap in `SaveLoadController`.**  
Assumption: Persistence computes `RestoredScreen` with the current heuristics. Session writes `GameShell.Screen` through `ShellTransitions` as it does today (`RestoreScreen` on rollback still bypasses checks).

**Q3. Failed-load rollback currently mutates `GameShell`.**  
Assumption: Session snapshots and rolls back. Persistence `LoadGame` does not touch Session. Observable rollback set stays §8.5.

**Q4. Save currently calls Combat `WriteBattleWounds` and Session `SyncPartySeals` before assemble.**  
Assumption: Session still performs those two calls, then passes party + blob into Persistence. Save bytes stay the same.

**Q5. Load currently calls Entities field-issue, Combat clip/remap/sync/refresh, and Session arrival/sparks/requisition helpers.**  
Assumption: Persistence may call Entities field-issue and catalog/equipment APIs because Persistence may depend on Entities. Combat remap/clip/sync/refresh and Session arrival/sparks/requisition stay Session apply steps, in the current order. Persistence still runs both encounter deserializes.

**Q6. `DateTime.UtcNow` lives in `SaveLoadController`.**  
Assumption: Session passes `SavedAtUtc` produced with the same format. Production stamp remains UtcNow (B35). Tests may inject a fixed stamp; production path must not.

**Q7. `SaveLoad.Str` / rename helpers are used by Session, Campaign, CaseEngine, Party, CharGen, Combat types.**  
Assumption: the `VesperInquest.Core.SaveLoad` facade keeps those members. Moving helpers into Persistence does not change visibility.

**Q8. Blueprint `SaveSlot` sketch takes `Dictionary<string, object?>`; current API takes `object`.**  
Assumption: keep `object` on the facade so string envelopes still work.

**Q9. `ShellScreen` currently lives in Session views (`GameShellViews.cs`). Blueprint cycle-break puts shared view types in Catalog contracts.**  
Ruling (Stage 3R Persistence Q9): Persistence remap returns `ShellScreen` from Catalog contracts. Persistence still does not reference Session.

**Q10. Arrival fallback calls `GameShell.Hub().SafehouseName`.**  
Assumption: Session supplies `LoadedSceneId` inputs (campaign snapshot + hub name) to restore, matching current try/catch. Persistence does not call `GameShell.Hub`.

**Q11. Blueprint `SessionSaveBlob` lists a subset of shell keys and says remaining keys stay unchanged.**  
Assumption: §2.3 is the full current key set. No key added or removed.

**Q12. Nested `SaveLoadController` is a `GameShell` partial today; blueprint says standalone, no `_host`.**  
Assumption: Persistence step 8 introduces `SaveLoadSession` and a thin nested facade. Session step 9 deletes the nest. Public `GameShell` methods stay.

No boundary was silently changed.
