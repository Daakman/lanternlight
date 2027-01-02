# Stage 3 — Grid subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Grid port. **Zero behaviour change.** This file is the implementer and tester contract for Grid. Citations `path:line` are against the Stage 2 game tree (`61f7c47` sources on `cursor/refactor-stage2-blueprint-cee8`).

Game terms: retinue, Acolyte, Magister, Marksmanship, Chebyshev, Bresenham.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.4, verbatim scope)

Grid owns:

- Tactical grid occupancy, Dijkstra pathing, Bresenham line of sight, cover, range bands, melee/gang geometry, opportunity geometry, blast/cone tiles.
- Isometric projection and inverse pick (`IsoMath`).
- Exploration walkability and path (`IsoExploreMove`).
- Exploration pick order: diamond interactable/actor, then upright silhouettes, then floor (`IsoRoomCatalog.PickExplore`).
- Exploration click decision (`ExplorePickDecider`).
- Room **view build** from an already-loaded catalog (`IsoRoomCatalog.Resolve`, `BuildSafehouseView`, `BuildCaseView`, fallback layout). Catalog JSON **load/validate** moves to Catalog; Grid keeps thin facades with the current public names.

Grid does not own: rules math, encounter turns, screen routing, HUD layout, Godot drawing, save/load, or JSON catalog files under `data/`.

### 1.2 Boundary as the blueprint draws it

| Item | Value |
|---|---|
| Rank | Grid (after Catalog, Rng, Rules; before Entities) |
| May depend on | **Catalog only** |
| Must not depend on | Rng, Rules, Entities, Combat, Campaign, Persistence, Session, Hud, Input, Renderer, Harness, Godot |
| Target folder | `src/VesperInquest.Core/Grid/` |
| Target namespace | `VesperInquest.Core.Grid` for new files; existing public type names stay in `VesperInquest.Core` via facades until facades retire |
| Owned current files | `ExplorePickDecider.cs` (110), `IsoExploreMove.cs` (138), `IsoMath.cs` (142), `IsoRoomLayout.cs` (1169), `TacticalGrid.cs` (811) |
| Catalog files Grid reads | `data/tactical_maps.json` (via Catalog / current `LoadTacticalMaps` facade), `data/iso_rooms.json` (via Catalog / current `IsoRoomCatalog.Load` facade). Grid does not own those JSON files. |
| Downstream callers (not redesigned here) | Combat, Session, Hud (projection), Input (tile pick), Renderer (draw/pick), Harness (tests) |

Forbidden (blueprint §3): Grid → Combat, Session, UI. Core Grid files must not reference Godot.

### 1.3 What stays callable during the port

Existing public type names remain as facades so tests compile: `TacticalGrid`, `TacticalBoard`, `GridUnit`, `IsoMath`, `IsoExploreMove`, `IsoRoomCatalog`, `IsoRoomView`, `ExplorePickDecider`, and the records/classes listed in §5.

`TacticalGrid.LoadTacticalMaps`, `TacticalGrid.ValidateTacticalMaps`, `IsoRoomCatalog.Load`, and `IsoRoomCatalog.Validate` remain as thin facades. After Catalog step 1 they forward to Catalog. Their return values, exception types, messages, and cache side effects stay byte-identical to today.

### 1.4 Open boundary questions

The blueprint is followed as written. Each item below is an ambiguity; the assumption is the least invasive reading.

**OBQ-01 — Catalog load/validate vs Grid facades.**  
Blueprint §2.1 assigns the load/validate halves of `TacticalGrid` and `IsoRoomCatalog` to Catalog, and §2.4 says catalog JSON load moves to Catalog while room view build stays in Grid. Catalog may depend on nothing, so Catalog cannot call Grid.  
**Assumption:** Catalog owns the moved load/validate implementations (`TacticalMapsLoad`, `IsoRoomsLoad`, `GameDataValidateIsoRooms`). Grid keeps public facades `LoadTacticalMaps`, `ValidateTacticalMaps`, `IsoRoomCatalog.Load`, `IsoRoomCatalog.Validate` that forward to Catalog and preserve `_cached` bind behaviour (B33). Grid view-build methods take an already-loaded `JsonElement`.

**OBQ-02 — `GameData` loads `iso_rooms` today.**  
`GameData.LoadFromDirectory` includes `"iso_rooms"` (`GameData.cs:30`) and `ValidateIsoRoomsData` calls `IsoRoomCatalog.Validate` (`GameData.cs:351`). `tactical_maps.json` is **not** in that 20-key list; `GameShell` loads it through `TacticalGrid.LoadTacticalMaps` (`GameShell.cs:121`).  
**Assumption:** Catalog continues to expose `GameData["iso_rooms"]` and `CatalogSet.IsoRooms` / `CatalogSet.TacticalMaps`. Grid never opens `data/*.json` except inside those facades when Catalog has not yet been injected.

**OBQ-03 — `JsonElement? catalog = null` fallback.**  
Almost every `TacticalGrid` query accepts a null catalog and resolves `catalog ?? _cached ?? LoadTacticalMaps()` (`TacticalGrid.cs:266`).  
**Assumption:** that three-step fallback stays. Passing an explicit catalog never writes `_cached`. `LoadTacticalMaps(path)` writes `_cached` only when `path is null` (`TacticalGrid.cs:262`).

**OBQ-04 — GridUnit / TacticalBoard / IsoRoom* types.**  
Blueprint Catalog contracts list `LoopCombatant` and view DTOs, not `GridUnit` or `IsoRoomView`. These types currently live in Grid-owned files.  
**Ruling (Stage 3R Grid OBQ-04):** path/cover/melee records and all `IsoRoom*` types stay Grid-owned. `GridUnit` and `TacticalBoard` field bags move to Catalog contracts so Rules can write `Alive` / `Fighting` without a Rules → Grid edge. Grid keeps occupancy, path, LoS, cover methods, `FromJson`, and `ToDictionary`.

**OBQ-05 — NPC colours and callsigns.**  
`NpcBodyColor`, `NpcTrimColor`, `ExplorationCallsign`, and `RetinueBodyColorHex` live in `IsoRoomLayout.cs:626-694`. Hud owns label layout; Renderer owns drawing.  
**Assumption:** they stay in Grid because the blueprint assigns the whole file to Grid. Hud/Renderer keep calling them.

**OBQ-06 — Input vs Grid picking.**  
Blueprint §8.1 gives Input `IsoPicker.TryPickCombatTile` / `PickExplore` after a viewport transform. Grid owns `IsoMath.TryScreenToTile` and `IsoRoomCatalog.PickExplore`.  
**Assumption:** Grid APIs stay in **world/screen-of-the-untransformed-board** coordinates as today. Input converts zoom/pan/stretch, then calls Grid. Grid does not take `ViewportTransform`.

**OBQ-07 — `IsoMath.ClampCamera` vs Input camera.**  
`ClampCamera` is in Grid-owned `IsoMath.cs:129-141`. Input owns `IsoCamera2D`.  
**Assumption:** `ClampCamera` stays Grid. Input calls it.

**OBQ-08 — FNV fallback hash vs Rng.**  
`IsoRoomCatalog.GenerateFallback` hashes with a local FNV-1a (`IsoRoomLayout.cs:857-866`) whose constants match `Lcg.Fnv1a32`. Grid may not depend on Rng.  
**Assumption:** Grid keeps a private FNV helper with the same offset `2166136261` and prime `16777619`. It must not start calling `Lcg` during the port.

**OBQ-09 — `IsoRoomCatalog.Validate(..., dataDir)` reads case files.**  
When `dataDir` is non-null, validation loads `data/cases/*.json` (`IsoRoomLayout.cs:1002-1018`). That is catalog validation, owned by Catalog after step 1.  
**Assumption:** Catalog’s iso-room validator keeps that disk read and the same `InvalidDataException` texts. Grid’s `Validate` facade forwards.

**OBQ-10 — Untyped `ToDictionary` bags.**  
`GridUnit.ToDictionary` and `TacticalBoard.ToDictionary` return `Dictionary<string, object?>` (`TacticalGrid.cs:24-34`, `:109-121`). Port language rules discourage untyped public bags, but the port is zero behaviour change.  
**Assumption:** keep those methods, keys, and value types exactly.

**OBQ-11 — `ExplorePickDecider` vs Renderer walk application.**  
Grid decides; Game2D applies walks (`Game2DExploration`). Walk speed `delta * 6f` is B43 and lives in Renderer.  
**Assumption:** Grid returns the same `ExplorePickDecision` values. It does not animate or time walks.

**OBQ-12 — Dual iso_rooms load.**  
`GameData` parses `iso_rooms.json` without `IsoRoomCatalog.Load`. `IsoRoomCatalog.Load` parses the same file again and validates.  
**Assumption:** both paths stay. Grid does not unify them.

---

## 2. Data structures

All types: nullable enabled, no `dynamic`. Mutability matches today so callers that mutate boards and views keep working.

### 2.1 Tactical types (Grid-owned)

**`TacticalGridException`** — `sealed`, extends `InvalidOperationException`.  
- `string Code { get; }` — set in ctor `(string code, string message)`.  
- Immutable after construction.

**`GridUnit`** — `sealed`, mutable, owned by the `TacticalBoard` that placed it (or by the caller until `PlaceUnit`).

| Field | Type | Default | Notes |
|---|---|---|---|
| `Id` | `string` | `""` | required, unique on a board |
| `Faction` | `string` | `""` | required |
| `X`, `Y` | `int` | `0` | tile |
| `MovementPoints` | `int` | `0` | remaining MP |
| `Facing` | `string` | `"n"` | one of `NeighborOrder` |
| `Alive` | `bool` | `true` | `UnitAt` ignores `Alive == false` |
| `Fighting` | `bool` | `true` | downed: `Alive` stays true, `Fighting` false |

**`TacticalBoard`** — `sealed`, mutable, owned by the encounter / caller.

| Field | Type | Default |
|---|---|---|
| `MapId` | `string` | `""` |
| `Width`, `Height` | `int` | `0` |
| `Tiles` | `List<List<string>>` | `[]` — `Tiles[y][x]` terrain id |
| `Units` | `Dictionary<string, GridUnit>` | ordinal comparer |
| `HazardProfile` | `Dictionary<string, string>` | ordinal comparer |

**Records** (immutable value types; lists inside are caller-owned snapshots):

```csharp
public sealed record PathResult(bool Ok, IReadOnlyList<(int X, int Y)> Path, int Cost, string? Reason);
public sealed record ReachableTile(int X, int Y, int Cost);
public sealed record HazardTick(int X, int Y, string? Tag, string? Damage, string? DamageType, string? Condition);
public sealed record MoveResult(bool Ok, IReadOnlyList<(int X, int Y)> Path, int Cost, int MovementPoints, string Facing, IReadOnlyList<HazardTick> Hazards);
public sealed record CoverResult(string? CoverTerrain, int CoverAp, int CoverMarksmanshipModifier, int CoverRank, int? CoverX, int? CoverY);
public sealed record RangedShotContext(
    bool Ok, string? Reason, string AttackerId, string DefenderId, bool HasLos, int Distance,
    string? RangeBand, int RangeMarksmanshipModifier, string? CoverTerrain, int CoverAp, int CoverMarksmanshipModifier, int TotalMarksmanshipModifier);
public sealed record MeleeEngagementContext(
    bool Ok, string? Reason, string AttackerId, string DefenderId, bool Adjacent, int Distance,
    IReadOnlyList<string> AlliesEngaging, int AllyCount, int GangBonus, bool AttackerEngaged, bool DefenderEngaged);
public sealed record OpportunityAttackContext(bool Triggers, string UnitId, int DestX, int DestY, IReadOnlyList<string> ThreateningEnemyIds);
public sealed record TileRef(int X, int Y);
```

**Catalog handle.** Grid does not own catalog objects. Queries take `JsonElement? catalog`. Resolved catalog is a cloned `JsonElement` whose `maps[]` entries include `_tiles` after validation (`TacticalGrid.cs:408-417`).

**Process cache.** `TacticalGrid` holds `private static JsonElement? _cached` (`TacticalGrid.cs:230`). Catalog wraps this; Grid facade still reads/writes it the same way (B33).

### 2.2 Isometric math

**`IsoMath.Point`** — `readonly record struct (float X, float Y)`. Immutable.

Constants: `DefaultTileWidth = 64f`, `DefaultTileHeight = 32f`.

### 2.3 Exploration room types (Grid-owned, all `sealed` mutable classes unless noted)

**`IsoRoomLayout`** — authored or fallback room before actors from the live retinue are placed.  
Fields: `Id`, `Name`, `Kind` default `"room"`, `Width`, `Height`, `Floor` default `"stone"`, `Authored`, `Tiles`, `Props`, `Npcs`, `Hotspots`, `RetinueSlots`.

**`IsoRoomView`** — runtime board Session/Renderer read.  
Fields: `RoomId`, `Name`, `Kind`, `Width`, `Height`, `Floor`, `Authored`, `Tiles`, `Props`, `Actors`, `Interactables`, `DrawOrder` as `List<(int X, int Y)>`.  
Methods: `TileAt`, `InteractableAt` (first match), `InteractablesAt` (all matches). Linear scan, first-or-default.

**`IsoRoomTile`**: `X`, `Y`, `Depth`, `Terrain` default `"open"`, `Impassable`, `HalfCover`, `FullCover`, `ActorId?`, `ActorLabel?`, `InteractableId?`, `InteractableLabel?`, `InteractableKind?`, `ChoiceId?`, `HoverText` default `""`.

**`IsoRoomProp`**: `Id`, `Kind` default `"crate"`, `X`, `Y`, `Label`.  
**`IsoRoomNpc`**: `Id`, `Name`, `X`, `Y`.  
**`IsoRoomHotspot`**: `Id`, `Kind` default `"hotspot"`, `X`, `Y`, `Label`, `ChoiceId`, `Destination`, `NpcName`, `Action`.  
**`IsoRoomSlot`**: `X`, `Y`.  
**`IsoRoomActor`**: `Id`, `Name`, `Role`, `Kind` default `"retinue"`, `Callsign`, `Label`, `X`, `Y`.  
**`IsoRoomInteractable`**: `Id`, `Kind` default `"hotspot"`, `ChoiceId`, `Action`, `Label`, `X`, `Y`.  
**`IsoRoomChoice`**: `Id`, `Label`, `Travels`, `Destination`, `IsReroll`. Input DTO; Campaign/Session fill it. Grid does not fetch choices.  
**`IsoRoomPick`**: `X`, `Y`, `ActorId?`, `InteractableId?`, `HoverLabel` default `""`, `HitUpright`.

**`IsoRoomCatalog` constants** (immutable):  
`FileName = "iso_rooms.json"`, `SafehouseRoomId = "emberreach_safehouse"`, hit-box floats in §5, `RetinueBodyColorHex = "3f6b45"`.

Allowed floor ids: `stone`, `timber`, `dock`, `ash`, `chapel`, `vault`, `earth`.  
Prop kinds: `lantern`, `crate`, `desk`, `cot`, `pew`, `pillar`, `barrel`, `altar`, `shelf`, `grate`, `door`.  
Hotspot kinds: `hotspot`, `exit`, `npc`, `service`.

### 2.4 Exploration move and pick decision

**`ExplorePickAction`** enum: `None`, `ShowNotice`, `OpenPopup`, `WalkToInteract`, `WalkTo`, `QueuePick`.

**`ExplorePickDecision`** — `sealed`, init-only properties: `Action`, `Message?`, `Destination?` as `(int X, int Y)?`. Treat as immutable after construction.

**`IsoExploreMove`** — static, no instance state. Neighbour order is fixed (§8).

### 2.5 Ownership summary

| Object | Owner | Lifetime |
|---|---|---|
| `TacticalBoard` + its `GridUnit`s | Combat encounter / test caller | until encounter replaced |
| Resolved tactical `JsonElement` | Catalog; Grid may cache one process-wide clone | process |
| `IsoRoomLayout` | caller of `Resolve` / `GenerateFallback` | until view built |
| `IsoRoomView` | Session/Renderer caller | until room rebuilt |
| `ExplorePickDecision` / `IsoRoomPick` | caller | ephemeral |
| `_cached` tactical maps | Grid facade / Catalog wrap | process (B33) |

Grid allocates no encounter RNG and stores no Session screen.

---

## 3. State machines

Grid queries are mostly pure. Three machines matter.

### 3.1 Tactical catalog cache (B33)

```mermaid
stateDiagram-v2
    [*] --> Unbound
    Unbound --> Bound: LoadTacticalMaps(path=null) success
    Unbound --> Unbound: LoadTacticalMaps(explicit path) success
    Bound --> Bound: LoadTacticalMaps(path=null) success
    Bound --> Bound: Catalog(null) uses _cached
    Unbound --> Unbound: Catalog(null) calls LoadTacticalMaps()
    Bound --> Bound: Catalog(explicit) ignores cache
    Unbound --> Failed: load/validate throws
    Bound --> Failed: later explicit load throws (cache unchanged)
```

| State | Event | Guard | Next | Side effect |
|---|---|---|---|---|
| Unbound | `LoadTacticalMaps(null)` | file found, validate ok | Bound | `_cached = validated` |
| Unbound | `LoadTacticalMaps(path)` | path non-null, validate ok | Unbound | return validated; cache untouched |
| Bound | `LoadTacticalMaps(null)` | validate ok | Bound | replace `_cached` |
| Unbound/Bound | `Catalog(c)` | `c` has value | same | use `c` |
| Bound | `Catalog(null)` | — | Bound | return `_cached` |
| Unbound | `Catalog(null)` | — | Bound or Failed | `LoadTacticalMaps()` |
| any | validate/IO fail | — | Failed (throw) | cache unchanged on throw |

Terminal: none. Process lifetime.

### 3.2 Tactical occupancy / move

```mermaid
stateDiagram-v2
    [*] --> EmptyBoard: FromMap(placeSpawns=false) or empty FromJson
    EmptyBoard --> Occupied: PlaceUnit / FromMap(placeSpawns=true)
    Occupied --> Occupied: PlaceUnit
    Occupied --> Occupied: MoveUnit success
    Occupied --> Occupied: MoveUnit throws (board unchanged)
    Occupied --> Occupied: unit Alive=false (tile free for UnitAt)
```

| State | Event | Guard | Next | Mutation |
|---|---|---|---|---|
| any | `PlaceUnit` | unique id, in bounds, terrain `passable`, `UnitAt` null, facing in `NeighborOrder` | Occupied | insert unit |
| Occupied | `MoveUnit` | alive, path ok, `Cost <= MovementPoints` | Occupied | `X,Y,Facing,MovementPoints`; hazards listed, not applied |
| Occupied | `FindPath` dest = current | alive, dest in bounds | Occupied | none; path length 1, cost 0 |
| Occupied | query LoS/cover/melee | see §5 | same | none |

`MoveUnit` does **not** apply hazard damage. Combat consumes `MoveResult.Hazards`.

Dead units (`Alive == false`) remain in `Units` but `UnitAt` skips them, so their tile is free.

Downed units (`Alive && !Fighting`) still occupy (`UnitAt` returns them) and still block movement.

### 3.3 Exploration click decision

Inputs: `view`, `pick`, `walker?`, `hasActions`, `isWalking`. Output is one `ExplorePickAction`. No stored Grid state.

```mermaid
stateDiagram-v2
    [*] --> Decide
    Decide --> QueuePick: isWalking
    Decide --> None: walker is null
    Decide --> ShowNotice: retinue companion, no actions, no interactable
    Decide --> None: retinue self, no actions, no interactable
    Decide --> OpenPopup: wantsInteract and CanInteract
    Decide --> OpenPopup: wantsInteract and approach path Count < 2
    Decide --> WalkToInteract: wantsInteract and approach path Count >= 2
    Decide --> ShowNotice: wantsInteract and NearestApproach null
    Decide --> None: pick is walker tile
    Decide --> WalkTo: walkable dest and path Count >= 2
    Decide --> ShowNotice: otherwise Can't reach that.
```

| Priority | Guard | Action | Message / Destination |
|---|---|---|---|
| 1 | `isWalking` | `QueuePick` | — |
| 2 | `walker is null` | `None` | — |
| 3 | clicked actor `Kind=="retinue"`, `!hasActions`, no interactable, actor ≠ walker | `ShowNotice` | `"{Name} is with the retinue."` |
| 4 | same but actor is walker | `None` | — |
| 5 | wants interact (`hasActions` or npc or prop on tile or interactable) and `CanInteract` | `OpenPopup` | — |
| 6 | wants interact, approach null | `ShowNotice` | `"Can't reach that."` |
| 7 | wants interact, `FindPath(...approach).Count < 2` | `OpenPopup` | — |
| 8 | wants interact, approach path longer | `WalkToInteract` | approach tile |
| 9 | pick tile == walker tile | `None` | — |
| 10 | dest walkable, path `Count < 2` | `ShowNotice` | `"Can't reach that."` |
| 11 | dest walkable, path `Count >= 2` | `WalkTo` | `(pick.X, pick.Y)` |
| 12 | else | `ShowNotice` | `"Can't reach that."` |

Clicked actor lookup: first `Actors` with `Id == pick.ActorId`, else first actor on `(pick.X, pick.Y)` (`ExplorePickDecider.cs:66-67`).

`wantsInteract` (`:80-83`): `hasActions` OR clicked actor `Kind=="npc"` OR any prop on pick tile OR `InteractableAt(pick)`.

Terminal: the returned action. Walking itself is Renderer/Session.

---

## 4. Invariants

Tests may cite these ids.

**Grid-INV-01.** Core Grid files never reference Godot.

**Grid-INV-02.** Grid implementation depends only on Catalog (plus BCL). No Rng/Rules/Entities/Combat/Session/UI usings.

**Grid-INV-03.** Default projection: `TileToScreen(x,y)` = `((x-y)*halfW, (x+y)*halfH)` with `halfW=32`, `halfH=16` at 64×32 (`IsoMath.cs:14-18`).

**Grid-INV-04.** `TryScreenToTile` returns false when `width<=0` or `height<=0`. Otherwise it searches the 3×3 neighbourhood of `Round(fractional tile)`, keeps in-bounds diamonds with `ContainsDiamond`, and picks the smallest squared distance to tile centre (`IsoMath.cs:55-84`).

**Grid-INV-05.** `ContainsDiamond` is false if `halfW<=0` or `halfH<=0`; otherwise `|dx|/halfW + |dy|/halfH <= 1.0001` (`IsoMath.cs:35-43`).

**Grid-INV-06.** `Depth(x,y) = x+y`. `CompareDepth` orders by depth, then `x`, then `y`. `DrawOrder` is that sort of every in-bounds tile (`IsoMath.cs:88-105`).

**Grid-INV-07.** `ClampCamera` treats zoom `< 0.01` as `0.01`. If the padded board is smaller than the view, camera snaps to board centre (`IsoMath.cs:129-141`). Default padding `48`.

**Grid-INV-08.** Tactical distance is Chebyshev. Movement adjacency is 8. Catalog validation requires `adjacency==8` and `distance_metric=="chebyshev"` (`TacticalGrid.cs:273-274`).

**Grid-INV-09.** `NeighborOrder` is exactly `n, ne, e, se, s, sw, w, nw` (`TacticalGrid.cs:226`). Facings and `facing_vectors` must match (`:277-289`).

**Grid-INV-10.** At most one **alive** unit occupies a tile. `PlaceUnit` throws `occupied` if `UnitAt` is non-null (`TacticalGrid.cs:103`).

**Grid-INV-11.** `UnitAt` returns the first alive unit on that tile in dictionary-value enumeration order; dead units are invisible to occupancy (`TacticalGrid.cs:82-88`).

**Grid-INV-12.** A unit may path through / stand on its own tile. Other alive occupants block (`PassableStep`, `TacticalGrid.cs:517-524`).

**Grid-INV-13.** Tactical `FindPath` is Dijkstra with step cost = destination terrain `move_cost`. Priority queue key is `(Cost, Y, X)`. Stale heap entries with mismatched recorded cost are skipped (`TacticalGrid.cs:536-561`). **No diagonal corner blocking** on the tactical grid.

**Grid-INV-14.** Tactical `FindPath` throws `unit_dead` if `!Alive`, `out_of_bounds` if dest off map, `blocked` if dest fails `PassableStep`. Same-tile dest returns ok path of one tile, cost 0. Unreachable dest returns `Ok=false`, empty path, cost 0, `Reason="no_path"` without throwing (`TacticalGrid.cs:526-574`).

**Grid-INV-15.** `ReachableTiles` excludes the start tile, includes only tiles with path cost `<= budget` (`movementPoints ?? unit.MovementPoints`), and sorts by `Y` then `X` (`TacticalGrid.cs:606-608`).

**Grid-INV-16.** `MoveUnit` throws `no_path` if `FindPath` is not ok, `insufficient_mp` if cost exceeds current MP. On success: hazards for every path tile after the start whose terrain `hazard` is true; facing becomes `FacingToward(path[^2], dest)` when path length `>= 2`; position = dest; MP decreases by cost (`TacticalGrid.cs:611-641`).

**Grid-INV-17.** Hazard ticks copy `HazardProfile` keys `tag`, `damage`, `damage_type`, `condition` via `GetValueOrDefault` (missing → null) (`TacticalGrid.cs:624-628`).

**Grid-INV-18.** Bresenham includes both endpoints. Supercover is **not** used. Diagonal steps occur when both error tests fire (`TacticalGrid.cs:450-469`).

**Grid-INV-19.** LoS requires both endpoints in bounds (else `out_of_bounds`). Intermediate tiles only; endpoints never block. Units never block LoS. A terrain with `blocks_los` on an intermediate tile returns false (`TacticalGrid.cs:643-654`).

**Grid-INV-20.** Cover candidates: defender tile, then the three facings `{incoming-1, incoming, incoming+1}` where `incoming = FacingToward(defender, attacker)`. Out-of-bounds candidates skipped. Terrain must `provides_cover`. Occupying the defender tile counts only if `cover_rules.occupy_low_cover_counts` is true. Winner: higher `cover_rank`, then **lower** `mrk_modifier`, then ordinal terrain id. No candidate → `(null,0,0,0,null,null)` (`TacticalGrid.cs:666-698`).

**Grid-INV-21.** `EvaluateRangedShot`: dead attacker or defender → `Ok=false`, `Reason="unit_dead"`. Distance 0 → `same_tile`. No LoS → `no_los` with distance filled, `HasLos=false`. No range band → `out_of_range` with `HasLos=true`. Success: `TotalMarksmanshipModifier = range mrk_modifier + cover mrk_modifier` (`TacticalGrid.cs:701-723`).

**Grid-INV-22.** Range bands cover every integer distance from 1 through extreme max with no overlap (validated). `RangeBandForDistance` returns null outside that span (`TacticalGrid.cs:657-663`).

**Grid-INV-23.** `CanFight` iff `Alive && Fighting` (`TacticalGrid.cs:502`). Downed units do not engage or gang.

**Grid-INV-24.** `IsEngaged`: false if the unit cannot fight; else true iff some other fighting unit of a different faction is at Chebyshev distance **equal to** `flanking.engaged_distance` (catalog value 1) (`TacticalGrid.cs:504-514`).

**Grid-INV-25.** Melee allies: if attacker can fight and defender is alive, every fighting unit of the attacker’s faction (including the attacker) within Chebyshev `<= engaged_distance` of the **defender**. Sorted ordinal by id. Gang: `>=3` → `bonus_3v1_plus` (20), `==2` → `bonus_2v1` (10), else 0. `Ok`/`Adjacent` require attacker can fight, defender alive, different factions, distance `== engaged_distance`. `GangBonus` is 0 when not adjacent. Failure reason: `unit_dead` if attacker cannot fight or defender not alive, else `not_adjacent` (`TacticalGrid.cs:725-751`).

**Grid-INV-26.** Opportunity: dest must be in bounds. If mover can fight, each fighting enemy currently within reach of the mover and **not** within reach of dest is a threat. Threat ids sorted ordinal. `Triggers` iff any threat (`TacticalGrid.cs:753-773`).

**Grid-INV-27.** `BlastTiles`: `radius >= 0` else `invalid_radius`; centre in bounds else `out_of_bounds`. Includes every in-bounds tile with Chebyshev `<= radius`, iteration `y` then `x`, including impassable tiles (`TacticalGrid.cs:775-785`).

**Grid-INV-28.** `ConeTiles`: `length >= 1` else `invalid_length`; origin in bounds; origin tile excluded (`dist < 1`). Diagonal facing: both components strictly forward. Orthogonal: forward component and `abs(perp) <= abs(forward)`. Result sorted `Y` then `X` (`TacticalGrid.cs:787-810`).

**Grid-INV-29.** `FacingToward` throws `invalid_facing` on a zero vector. Else sign of `(dx,dy)` maps to the eight facings (`TacticalGrid.cs:471-488`).

**Grid-INV-30.** `FromJson` fighting defaults to the parsed `alive` value when `fighting` is omitted (`TacticalGrid.cs:51-56`).

**Grid-INV-31.** `ToDictionary` unit order is ordinal id sort (`TacticalGrid.cs:111`).

**Grid-INV-32.** Required maps after validate: `pier_nine_warehouse`, `st_vael_cloister`, `sealed_lantern_vault` (`TacticalGrid.cs:228`, `:405-406`).

**Grid-INV-33.** Exploration walkable: in bounds, tile exists, not `Impassable`/`FullCover`/`HalfCover`, and occupant is null or the walker (`IsoExploreMove.cs:51-59`). Half and full cover **block exploration walking**.

**Grid-INV-34.** Exploration `IsOpenCorner`: in bounds, tile exists, not impassable/full/half cover. Occupants do **not** close a corner (`IsoExploreMove.cs:44-49`).

**Grid-INV-35.** Exploration diagonal step requires both orthogonal corners open (`IsoExploreMove.cs:83-86`). Tactical pathing does not use this rule (Grid-INV-13).

**Grid-INV-36.** Exploration `FindPath` uses uniform step cost 1, same `(Cost,Y,X)` heap, returns `[]` if dest unwalkable or unreachable, returns `[(start)]` if start==dest even if that tile is unwalkable (`IsoExploreMove.cs:61-66`).

**Grid-INV-37.** `CanInteract`: Chebyshev `<= 1`. Orthogonal always true when adjacent. Diagonal: both corners open, **or** exactly one corner open and a non-walker actor stands on the closed-side orthogonal tile (`IsoExploreMove.cs:20-39`). Movement never uses the step-aside exception.

**Grid-INV-38.** `NearestApproach` neighbour probe order is the eight `IsoExploreMove` neighbours **then** `(0,0)`. First strictly shorter path wins; equal length keeps the earlier candidate (`IsoExploreMove.cs:122-134`).

**Grid-INV-39.** Exploration pick order (`IsoRoomCatalog.PickExplore`, `IsoRoomLayout.cs:211-338`):  
1. If the click is inside a picked tile diamond that has an interactable or actor: a front-of-tile upper-body hit steals to that actor; otherwise the diamond actor/interactable wins (`HitUpright=false`).  
2. Else upright actors front-to-back (`Depth` desc, then `X` desc, then `Y` desc), with the “click inside another diamond belongs to that floor unless upper body” rule.  
3. Else interactable silhouettes, same sort, same floor-diamond rule unless a front upper body.  
4. Else props with a label or actor or interactable; unlabeled empty props skipped.  
5. Else floor `TryPick`; null if no tile.

**Grid-INV-40.** `OnUpperBody`: `|screenX-centre.X| <= 12`, `screenY > centre.Y-32`, `screenY < centre.Y-16`. The top edge of the tile diamond is **not** upper body (`IsoRoomLayout.cs:175-182`).

**Grid-INV-41.** `HoverLabelFor` priority: named npc actor, then interactable label, then any actor name, then prop label, then tile `HoverText`, else `""` (`IsoRoomLayout.cs:341-361`).

**Grid-INV-42.** `BaseView` marks `impassable` / `low_cover` / `high_cover` from terrain ids. A prop on `open` becomes `high_cover` if kind is `pillar` or `altar`, else `low_cover` (`IsoRoomLayout.cs:389-398`).

**Grid-INV-43.** Exit hotspots on `impassable` tiles are opened to `open` at layout read/fallback (`OpenExitTiles`). The door prop may then turn that tile into cover in `BaseView`, so exits are approached by adjacency (`IsoRoomLayout.cs:131-148`).

**Grid-INV-44.** Case view places NPCs before retinue. `VisibleRetinue` never hides index 0; later members whose **name** matches an NPC name (ordinal ignore case) are omitted (`IsoRoomLayout.cs:533-546`).

**Grid-INV-45.** Non-empty `dialogueNpc` stamps interactables and returns before hotspot/choice binding (`IsoRoomLayout.cs:462-466`).

**Grid-INV-46.** Bren anchors: choice id `take_bren_along` or `leave_bren_at_safehouse` or `dialogue:open:Acolyte Bren`, or label containing `Acolyte Bren` (ignore case), snap to the actor whose name contains `Acolyte Bren` (`IsoRoomLayout.cs:551-555`).

**Grid-INV-47.** Fallback room seed is FNV-1a of `caseId/sceneId/sceneTitle`. Width `10+(seed%3)`, height `8+((seed>>3)%3)`, prop count `2+((seed>>6)%3)`. Same inputs → same layout (`IsoRoomLayout.cs:87-129`).

**Grid-INV-48.** `NpcBodyColor` curated keys are `id:name`. Unknown keys hash FNV-1a of that string into the 16-colour fallback palette, never retinue green (`IsoRoomLayout.cs:633-673`).

**Grid-INV-49.** `ExplorationCallsign`: index 0 → `"YOU"`; blank name → `"Ally"`; else last whitespace-separated token (`IsoRoomLayout.cs:688-694`).

**Grid-INV-50.** Explore pick decision strings: `"Can't reach that."` and `name + " is with the retinue."` (`ExplorePickDecider.cs:49-51`).

**Grid-INV-51.** `LoadTacticalMaps(null)` is the only call that writes `_cached` (B33). Explicit path does not.

**Grid-INV-52.** Grid draws **no** `IRng` values. Fallback and NPC palette use FNV only.

**Grid-INV-53.** After Grid extraction every Grid-owned `.cs` file is ≤ 400 physical lines.

**Grid-INV-54.** Public exception codes and messages listed in §5 stay identical for the same inputs.

**Grid-INV-55.** `InteractableAt` returns the **first** interactable on that tile; later duplicates remain in `Interactables` (`IsoRoomLayout.cs:1068-1069`).

---

## 5. Public API header

Facades keep namespace `VesperInquest.Core`. New files may live in `VesperInquest.Core.Grid` and be forwarded.

Errors: `TacticalGridException` unless noted. `Require` throws when the condition is false.

### 5.1 `TacticalGridException`

```csharp
public sealed class TacticalGridException : InvalidOperationException
{
    public string Code { get; }
    public TacticalGridException(string code, string message);
}
```

Post: `Code` equals `code`; `Message` equals `message`.

### 5.2 `GridUnit`

```csharp
public sealed class GridUnit
{
    public string Id { get; set; }
    public string Faction { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int MovementPoints { get; set; }
    public string Facing { get; set; }
    public bool Alive { get; set; }
    public bool Fighting { get; set; }
    public Dictionary<string, object?> ToDictionary();
    public static GridUnit FromJson(JsonElement payload);
}
```

`ToDictionary` keys: `id`, `faction`, `x`, `y`, `movement_points`, `facing`, `alive`, `fighting`.

`FromJson` pre: object payload. Errors: `invalid_unit` (not object, missing id/faction, non-int x/y/mp, alive/fighting not bool); `invalid_facing`. Post: omitted facing `"n"`; omitted alive `true`; omitted fighting equals alive.

### 5.3 `TacticalBoard`

```csharp
public sealed class TacticalBoard
{
    public string MapId { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public List<List<string>> Tiles { get; set; }
    public Dictionary<string, GridUnit> Units { get; set; }
    public Dictionary<string, string> HazardProfile { get; set; }
    public bool InBounds(int x, int y);
    public GridUnit? UnitAt(int x, int y);
    public GridUnit GetUnit(string unitId);
    public GridUnit PlaceUnit(GridUnit unit, JsonElement? catalog = null);
    public Dictionary<string, object?> ToDictionary();
    public static TacticalBoard FromJson(JsonElement payload, JsonElement? catalog = null);
    public static TacticalBoard FromMap(string mapId, JsonElement? catalog = null, bool placeSpawns = false);
}
```

| Member | Pre | Post | Errors |
|---|---|---|---|
| `InBounds` | — | true iff `0<=x<Width && 0<=y<Height` | none |
| `UnitAt` | — | first alive unit on tile or null | none |
| `GetUnit` | id present | that unit | `unknown_unit` |
| `PlaceUnit` | catalog resolvable | unit stored; returns same instance | `duplicate_id`, `out_of_bounds`, `impassable`, `occupied`, `invalid_facing` |
| `ToDictionary` | — | keys `map_id,width,height,tiles,hazard_profile,units`; units ordinal | none |
| `FromJson` | object; tiles height×width; known terrain | board with placed units | `invalid_board` |
| `FromMap` | known map id | tiles decoded; hazard copied; spawns placed only if `placeSpawns` | `unknown_map`; spawn `PlaceUnit` errors |

`FromMap` spawn MP: spawn `movement_points` or catalog `movement.default_movement_points`. Spawn facing default `"n"`.

### 5.4 `TacticalGrid` catalog and helpers

```csharp
public static class TacticalGrid
{
    public static readonly string[] NeighborOrder;
    public static void Require(bool condition, string code, string message);
    public static int AsInt(JsonElement obj, string name, string code, string message);
    public static string DefaultDataDir();
    public static JsonElement LoadTacticalMaps(string? path = null);
    public static JsonElement Catalog(JsonElement? catalog);
    public static JsonElement ValidateTacticalMaps(JsonElement payload);
    public static List<List<string>> DecodeMapTiles(JsonElement battleMap, JsonElement catalog);
    public static JsonElement GetMap(string mapId, JsonElement? catalog = null);
    public static JsonElement TerrainDef(JsonElement catalog, string terrainId);
    public static int ChebyshevDistance(int x0, int y0, int x1, int y1);
    public static List<(int X, int Y)> BresenhamLine(int x0, int y0, int x1, int y1);
    public static string FacingToward(int x0, int y0, int x1, int y1);
    public static bool CanFight(GridUnit unit);
    public static bool IsEngaged(TacticalBoard board, string unitId, JsonElement? catalog = null);
    public static PathResult FindPath(TacticalBoard board, string unitId, int destX, int destY, JsonElement? catalog = null);
    public static List<ReachableTile> ReachableTiles(TacticalBoard board, string unitId, JsonElement? catalog = null, int? movementPoints = null);
    public static MoveResult MoveUnit(TacticalBoard board, string unitId, int destX, int destY, JsonElement? catalog = null);
    public static bool HasLineOfSight(TacticalBoard board, int x0, int y0, int x1, int y1, JsonElement? catalog = null);
    public static JsonElement? RangeBandForDistance(int distance, JsonElement? catalog = null);
    public static CoverResult EvaluateCover(TacticalBoard board, GridUnit attacker, GridUnit defender, JsonElement? catalog = null);
    public static RangedShotContext EvaluateRangedShot(TacticalBoard board, string attackerId, string defenderId, JsonElement? catalog = null);
    public static MeleeEngagementContext EvaluateMeleeEngagement(TacticalBoard board, string attackerId, string defenderId, JsonElement? catalog = null);
    public static OpportunityAttackContext DisengageTriggersOpportunityAttack(TacticalBoard board, string unitId, int destX, int destY, JsonElement? catalog = null);
    public static List<TileRef> BlastTiles(TacticalBoard board, int cx, int cy, int radius);
    public static List<TileRef> ConeTiles(TacticalBoard board, int ox, int oy, string facing, int length, JsonElement? catalog = null);
}
```

| Member | Pre | Post | Errors |
|---|---|---|---|
| `Require` | — | no-op if true | throws `TacticalGridException(code,message)` if false |
| `AsInt` | property is JSON integer | that int | caller `code`/`message` |
| `DefaultDataDir` | `data/tactical_maps.json` exists on a parent of `AppContext.BaseDirectory` | that `data` directory | `FileNotFoundException` with current message prefix |
| `LoadTacticalMaps` | readable JSON | validated clone; cache if path null | IO / parse / validate codes |
| `Catalog` | — | arg, else cache, else load | load errors |
| `ValidateTacticalMaps` | schema 1 object | clone with rebuilt maps + `_tiles` | `invalid_payload`, `invalid_schema`, `invalid_movement`, `invalid_facings`, `invalid_terrain`, `invalid_range_bands`, `invalid_flanking`, `invalid_cover_rules`, `invalid_legend`, `invalid_maps`, `missing_id`, `duplicate_id`, `invalid_map`, `invalid_spawn`, `missing_map` |
| `DecodeMapTiles` | rows + legend | `tiles[y][x]` ids | missing keys (runtime) |
| `GetMap` | — | map element | `unknown_map` |
| `TerrainDef` | id exists | terrain object | missing key |
| `IsEngaged` | unit exists | Grid-INV-24 | `unknown_unit` |
| `FindPath` / `ReachableTiles` | unit exists | Grid-INV-13..15 | `unknown_unit`, `unit_dead`, `out_of_bounds`, `blocked` |
| `MoveUnit` | unit exists | Grid-INV-16 | those plus `no_path`, `insufficient_mp` |
| `HasLineOfSight` | endpoints in bounds | Grid-INV-19 | `out_of_bounds` |
| `EvaluateCover` | units provided by caller | Grid-INV-20 | catalog facing errors |
| `EvaluateRangedShot` | ids on board | Grid-INV-21 | `unknown_unit`; LoS bounds |
| `EvaluateMeleeEngagement` | ids on board | Grid-INV-25 | `unknown_unit` |
| `DisengageTriggersOpportunityAttack` | unit exists; dest in bounds | Grid-INV-26 | `unknown_unit`, `out_of_bounds` |
| `BlastTiles` / `ConeTiles` | see INV-27/28 | tile lists | `invalid_radius`, `invalid_length`, `out_of_bounds`, `invalid_facing` |

`EvaluateCover` does **not** look up units by id; caller passes `GridUnit` instances. It uses their `X,Y` only.

Validate messages stay exactly as in `TacticalGrid.cs:268-406`.

### 5.5 `IsoMath`

```csharp
public static class IsoMath
{
    public const float DefaultTileWidth = 64f;
    public const float DefaultTileHeight = 32f;
    public readonly record struct Point(float X, float Y);
    public static Point TileToScreen(int tileX, int tileY, float tileWidth = 64f, float tileHeight = 32f);
    public static Point[] DiamondCorners(int tileX, int tileY, float tileWidth = 64f, float tileHeight = 32f);
    public static bool ContainsDiamond(float screenX, float screenY, int tileX, int tileY, float tileWidth = 64f, float tileHeight = 32f);
    public static (float TileX, float TileY) ScreenToFractionalTile(float screenX, float screenY, float tileWidth = 64f, float tileHeight = 32f);
    public static bool TryScreenToTile(float screenX, float screenY, int width, int height, out int tileX, out int tileY, float tileWidth = 64f, float tileHeight = 32f);
    public static int Depth(int tileX, int tileY);
    public static int CompareDepth(int ax, int ay, int bx, int by);
    public static IEnumerable<(int X, int Y)> DrawOrder(int width, int height);
    public static (float MinX, float MinY, float MaxX, float MaxY) BoardBounds(int width, int height, float tileWidth = 64f, float tileHeight = 32f);
    public static Point ClampCamera(Point camera, float zoom, float viewWidth, float viewHeight, int boardWidth, int boardHeight, float tileWidth = 64f, float tileHeight = 32f, float padding = 48f);
}
```

`DiamondCorners` order: top, right, bottom, left of the diamond (`IsoMath.cs:27-32`).  
`TryScreenToTile` sets outs to `(0,0)` before search; on failure they stay `(0,0)`.  
`BoardBounds` of non-positive size returns all zeros.  
No exceptions.

Inverse fractional: `a=screenX/halfW`, `b=screenY/halfH`, tile `((a+b)/2, (b-a)/2)` (`IsoMath.cs:46-52`).

### 5.6 `IsoExploreMove`

```csharp
public static class IsoExploreMove
{
    public static int Chebyshev(int x0, int y0, int x1, int y1);
    public static bool IsAdjacent(int x0, int y0, int x1, int y1);
    public static bool CanInteract(IsoRoomView view, int playerX, int playerY, int targetX, int targetY, string? walkerId = null);
    public static bool IsOpenCorner(IsoRoomView view, int x, int y);
    public static bool IsWalkable(IsoRoomView view, int x, int y, string? walkerId = null);
    public static List<(int X, int Y)> FindPath(IsoRoomView view, int startX, int startY, int destX, int destY, string? walkerId = null);
    public static (int X, int Y)? NearestApproach(IsoRoomView view, int playerX, int playerY, int targetX, int targetY, string? walkerId = null);
}
```

No throws. Failed path → empty list. Failed approach → null.  
`IsAdjacent` iff Chebyshev `<= 1` (same tile counts as adjacent).  
`NearestApproach` returns current tile when already able to interact (including standing on the target if that tile is walkable) (`IsoExploreMove.cs:112-118`).

Neighbour iteration order: `(1,0), (-1,0), (0,1), (0,-1), (1,1), (1,-1), (-1,1), (-1,-1)`.

### 5.7 `IsoRoomCatalog` (view, pick, facades)

```csharp
public static class IsoRoomCatalog
{
    public const string FileName = "iso_rooms.json";
    public const string SafehouseRoomId = "emberreach_safehouse";
    public static JsonElement Load(string dataDir);          // facade → Catalog
    public static void Validate(JsonElement root, string? dataDir = null); // facade → Catalog
    public static IsoRoomLayout Resolve(JsonElement catalog, string? caseId, string? sceneId, string sceneTitle, bool safehouse);
    public static IsoRoomLayout GenerateFallback(string caseId, string sceneId, string sceneTitle);
    public static IsoMath.Point Project(int tileX, int tileY);
    public const float ActorHitHalfWidth = 38f;
    public const float ActorHitTop = 32f;
    public const float ActorHitBottom = 30f;
    public const float PropHitHalfWidth = 28f;
    public const float PropHitTop = 26f;
    public const float InteractableLabelHalfWidth = 42f;
    public const float UpperBodyHalfWidth = 12f;
    public const float UpperBodyTop = 32f;
    public static bool TryPick(float screenX, float screenY, IsoRoomView view, out int tileX, out int tileY);
    public static bool ContainsActorHit(float screenX, float screenY, int tileX, int tileY);
    public static bool OnUpperBody(float screenX, float screenY, int tileX, int tileY);
    public static bool ContainsPropHit(float screenX, float screenY, int tileX, int tileY);
    public static bool ContainsInteractableHit(float screenX, float screenY, int tileX, int tileY);
    public static IsoRoomPick? PickExplore(float screenX, float screenY, IsoRoomView view);
    public static string HoverLabelFor(IsoRoomView view, int x, int y, IsoRoomActor? actor = null, IsoRoomInteractable? item = null, string? propLabel = null);
    public static IsoRoomView BuildSafehouseView(IsoRoomLayout room, IReadOnlyList<(string Id, string Name, string Role)> retinue, IReadOnlyList<IsoRoomSlot>? slots = null);
    public static IsoRoomView BuildCaseView(IsoRoomLayout room, IReadOnlyList<(string Id, string Name, string Role)> retinue, IReadOnlyList<IsoRoomChoice> choices, string? dialogueNpc, IReadOnlyList<IsoRoomSlot>? slots = null);
    public const string RetinueBodyColorHex = "3f6b45";
    public static string NpcBodyColor(string npcId, string npcName);
    public static string NpcTrimColor(string bodyHex);
    public static string ExplorationCallsign(int index, string name);
}
```

| Member | Pre | Post | Errors |
|---|---|---|---|
| `Load` | `dataDir/iso_rooms.json` readable | cloned validated root | `InvalidDataException` / IO |
| `Validate` | — | returns if valid | `InvalidDataException` texts in `IsoRoomLayout.cs:26-68` and `:948-1000` |
| `Resolve` | catalog has rooms | safehouse room, bound room, or fallback | `InvalidDataException` unknown room |
| `GenerateFallback` | — | `Authored=false`, id `fallback:case:scene`, empty title → name `"Emberreach chamber"` | none |
| `PickExplore` | — | pick or null if no floor tile / empty view | none |
| `BuildSafehouseView` | layout tiles filled | retinue placed; hotspots → interactables; anchored; stamped | none |
| `BuildCaseView` | — | NPCs, visible retinue, choices bound unless dialogue | none |
| `NpcTrimColor` | 6 hex chars | each channel `Round(c+(255-c)*0.45)` as `x2` | parse throw if malformed |
| `ContainsActorHit` | — | axis-aligned box half-width 38, top 32, bottom 30 | none |
| `ContainsPropHit` | — | diamond or box half-width 28, top 26, bottom +8 | none |
| `ContainsInteractableHit` | — | diamond or label box half-width 42, y in `[centre-10, centre+30]` | none |

`Resolve` safehouse uses `catalog.safehouse_id` or `emberreach_safehouse`. Binding match is exact `case_id` + `scene_id`. Else fallback.

Travel interactable label: keep choice label if it already contains `"[Travel"`; else `$"[Travel → {dest}]"` with destination or label (`IsoRoomLayout.cs:801-806`). The arrow is U+2192.

`Validate` room size: width and height in `6..24`.

### 5.8 Room POCOs

Public mutable classes listed in §2.3, including `TileAt` / `InteractableAt` / `InteractablesAt`. No extra validation.

### 5.9 `ExplorePickDecider`

```csharp
public enum ExplorePickAction { None, ShowNotice, OpenPopup, WalkToInteract, WalkTo, QueuePick }

public sealed class ExplorePickDecision
{
    public ExplorePickAction Action { get; init; }
    public string? Message { get; init; }
    public (int X, int Y)? Destination { get; init; }
}

public static class ExplorePickDecider
{
    public const string UnreachableMessage = "Can't reach that.";
    public static string RetinueNote(string actorName);
    public static ExplorePickDecision Decide(IsoRoomView view, IsoRoomPick pick, IsoRoomActor? walker, bool hasActions, bool isWalking);
}
```

`RetinueNote` post: `actorName + " is with the retinue."`  
`Decide` pre: `view` and `pick` non-null. Post: §3.3. No throws from Grid (path helpers do not throw).

### 5.10 Catalog surface Grid consumes (not redesigned)

From blueprint §2.1, after Catalog extraction:

```csharp
public sealed class CatalogSet
{
    public GameData GameData { get; }
    public JsonElement TacticalMaps { get; }
    public JsonElement IsoRooms { get; }
}
public static class CatalogLoader
{
    public static CatalogSet LoadFromDirectory(string dataDir);
}
```

Current Catalog public surface Grid already relies on: `GameData.LoadFromDirectory`, `GameData["iso_rooms"]`, `GameData.ValidateIsoRoomsData`. Grid facades keep working if those remain.

---

## 6. File plan

Hard ceiling 400 physical lines. Estimates are post-port `wc -l` targets. Facades at old paths stay until a later retirement; they count as Grid-owned while they exist.

### 6.1 Facades (old paths, namespace `VesperInquest.Core`)

| File | Responsibility | Est. lines | Maps from |
|---|---|---:|---|
| `src/VesperInquest.Core/TacticalGrid.cs` | Forward every current public `TacticalGrid` / board / unit / record name | 120 | `TacticalGrid.cs` |
| `src/VesperInquest.Core/IsoMath.cs` | Forward `IsoMath` | 40 | `IsoMath.cs` |
| `src/VesperInquest.Core/IsoExploreMove.cs` | Forward `IsoExploreMove` | 30 | `IsoExploreMove.cs` |
| `src/VesperInquest.Core/IsoRoomLayout.cs` | Forward `IsoRoomCatalog` and `IsoRoom*` types | 80 | `IsoRoomLayout.cs` |
| `src/VesperInquest.Core/ExplorePickDecider.cs` | Forward pick-decision types | 25 | `ExplorePickDecider.cs` |

If the extractor keeps original types in `VesperInquest.Core` and only moves files into `Grid/`, facades may be omitted **provided** every current public name still compiles for tests. Architecture tests key off folder.

### 6.2 Implementation files (`src/VesperInquest.Core/Grid/`)

| File | Single responsibility | Est. lines | Maps from |
|---|---|---:|---|
| `TacticalGridTypes.cs` | Grid query records; `TacticalGridException` facade to Catalog contracts | 120 | `TacticalGrid.cs:5-69`, `:208-220` |
| `TacticalGridBoard.cs` | `TacticalBoard` occupancy methods, `FromJson`, `FromMap`, serialize | 200 | `TacticalGrid.cs:71-206` |
| `TacticalGridCatalogFacade.cs` | `Require`, `AsInt`, data-dir, load/validate facades, `_cached`, `GetMap`, `TerrainDef`, `DecodeMapTiles` | 160 | `TacticalGrid.cs:224-445` (validate body lives in Catalog; this file forwards) |
| `TacticalGridPath.cs` | Dijkstra path, reachable, `MoveUnit`, passable, facing, Chebyshev | 200 | `TacticalGrid.cs:447-641` |
| `TacticalGridLos.cs` | Bresenham, LoS, range band | 70 | `TacticalGrid.cs:450-469`, `:643-663` |
| `TacticalGridCover.cs` | Cover + ranged shot context | 110 | `TacticalGrid.cs:490-500`, `:666-723` |
| `TacticalGridMelee.cs` | Engage, gang, opportunity, blast, cone | 150 | `TacticalGrid.cs:502-515`, `:725-810` |
| `IsoMath.cs` | Projection, pick, depth, camera clamp | 150 | `IsoMath.cs` |
| `IsoExploreMove.cs` | Exploration walk, path, interact, approach | 145 | `IsoExploreMove.cs` |
| `ExplorePickDecider.cs` | Click → action decision | 115 | `ExplorePickDecider.cs` |
| `IsoRoomTypes.cs` | All `IsoRoom*` POCOs | 150 | `IsoRoomLayout.cs:1035-1169` |
| `IsoRoomView.cs` | `BaseView`, stamp, safehouse/case view entry, prop cover rewrite | 180 | `IsoRoomLayout.cs:363-411`, `:770-783` |
| `IsoRoomPick.cs` | Hit tests, `PickExplore`, hover labels | 230 | `IsoRoomLayout.cs:150-361` |
| `IsoRoomFallback.cs` | Fallback layout, FNV, floor names, walls, default slots, open exits | 180 | `IsoRoomLayout.cs:87-148`, `:815-866` |
| `IsoRoomBindings.cs` | `Resolve`, `ReadRoom`, case-choice binding | 220 | `IsoRoomLayout.cs:71-85`, `:414-531`, `:876-946` |
| `IsoRoomAnchors.cs` | Bren/NPC/prop anchors, interactable snap, tokenize | 160 | `IsoRoomLayout.cs:549-624`, `:801-812` |
| `IsoRoomPlacement.cs` | Retinue slots, visible retinue, nearest free spawn | 150 | `IsoRoomLayout.cs:533-547`, `:696-768` |
| `IsoRoomPalette.cs` | NPC colours, trim, callsigns | 90 | `IsoRoomLayout.cs:626-694` |
| `IsoRoomCatalogFacade.cs` | `Load`/`Validate` facades to Catalog | 40 | `IsoRoomLayout.cs:9-69` |

Largest planned implementation file: **`IsoRoomPick.cs` ~230**. Largest including facades: **`TacticalGridBoard.cs` ~200** / facade `TacticalGrid.cs` ~120. All under 400.

Catalog-owned (not Grid, listed so the split is unambiguous): `Catalog/TacticalMapsLoad.cs`, `Catalog/IsoRoomsLoad.cs`, `Catalog/GameDataValidateIsoRooms.cs`. Grid extraction must not edit those except through already-landed Catalog APIs.

Current oversized files `TacticalGrid.cs` (811) and `IsoRoomLayout.cs` (1169) leave the exemption list when this step merges.

---

## 7. Determinism

**Grid touches no RNG stream.** It never constructs `IRng`, `TurnOrderRng`, `ShellLcg`, or `System.Random`. It never reads `state.RngState`.

Deterministic hashes Grid does use (not streams, no draw order):

1. Fallback rooms: FNV-1a 32-bit of `caseId + "/" + sceneId + "/" + sceneTitle` (`IsoRoomLayout.cs:89`, `:857-866`). Bit extracts: `seed % 3`, `(seed >> 3) % 3`, `(seed >> 6) % 3`, `(seed >> (8+i*3))`, `(seed >> (10+i*3))`.
2. Unknown NPC colour: FNV-1a of `npcId + ":" + npcName`, then `hash % 16` (`IsoRoomLayout.cs:666-672`).

Tie-breaks that tests must keep (not RNG):

- Tactical / explore heaps: lower cost, then lower `Y`, then lower `X`.
- `ReachableTiles`, `ConeTiles`: `Y` then `X`.
- `BlastTiles`: nested `y` then `x`.
- Ally / threat ids: `StringComparer.Ordinal`.
- Cover ties: rank desc, marksmanship modifier asc, terrain id ordinal.
- `NearestApproach`: first strictly shorter path in neighbour order.
- `NearestFreeSpawn`: ring, then smallest squared distance; equal distance keeps the first row-major hit (`IsoRoomLayout.cs:751-764`).
- Pick upright sort: depth desc, `X` desc, `Y` desc.
- `Units` serialize: ordinal id.
- `DrawOrder`: depth, then `x`, then `y`.

Encounter initiative, attacks, and hazards that **consume** Grid outputs draw RNG in Combat/Rules. Grid must not add or remove those draws.

---

## 8. Behaviour preservation

Port, do not fix. Golden transcript stays byte-identical.

### 8.1 Known bugs from blueprint §12 that fall in Grid

| Id | What must stay | Evidence |
|---|---|---|
| **B33** | Process-wide static tactical catalog cache. `Catalog(null)` uses `_cached` after a successful `LoadTacticalMaps(null)`. Explicit path does not bind the cache. | `TacticalGrid.cs:230`, `:257-266` |

No other §12 row cites a Grid-owned file. B43 (walk speed) is Renderer. B31 (Game2D vs Shell tile clicks) is Renderer/Session. Grid still returns the same path/LoS/pick results those callers use.

### 8.2 Current Grid behaviours that must stay byte-identical

**Projection / pick**

- Centre formula and 64×32 defaults (`IsoMath.cs:9-18`).
- Diamond corners, 1.0001 containment, 3×3 inverse pick (`IsoMath.cs:21-84`).
- `TryScreenToTile` failure leaves outs at 0.
- Camera clamp and bounds (`IsoMath.cs:108-141`).
- Explore pick order and hit boxes (`IsoRoomLayout.cs:152-338`).
- Upper-body strict inequalities (`IsoRoomLayout.cs:175-182`).

**Tactical grid**

- Validate/rebuild maps with `_tiles` (`TacticalGrid.cs:268-417`).
- `FromMap` / `FromJson` / `PlaceUnit` guards and messages (`TacticalGrid.cs:96-205`).
- Dijkstra costs, heap order, no corner cut rule (`TacticalGrid.cs:526-574`).
- Reachable sort and start exclusion (`TacticalGrid.cs:576-608`).
- Move facing, MP, hazard list without applying damage (`TacticalGrid.cs:611-641`).
- LoS ignores endpoints and units (`TacticalGrid.cs:643-654`).
- Cover front arc and tie-break (`TacticalGrid.cs:666-698`).
- Ranged failure reasons and modifier sum (`TacticalGrid.cs:701-723`).
- Melee gang includes the attacker in `AlliesEngaging` (`TacticalGrid.cs:733-738`).
- Opportunity geometry (`TacticalGrid.cs:753-773`).
- Blast includes blocked tiles; cone excludes origin (`TacticalGrid.cs:775-810`).
- `Fighting` default (`TacticalGrid.cs:51-56`).
- Downed units occupy; dead units do not (`TacticalGrid.cs:82-88`, `:20-22`).

**Exploration movement**

- Cover tiles unwalkable (`IsoExploreMove.cs:51-56`).
- Diagonal corners; interact step-aside (`IsoExploreMove.cs:20-39`, `:83-86`).
- Path empty vs single-tile start (`IsoExploreMove.cs:61-66`).
- Approach search order (`IsoExploreMove.cs:110-136`).

**Rooms**

- Load/validate messages and 6–24 size (`IsoRoomLayout.cs:17-68`, `:948-1000`).
- Fallback dimensions, props, exit (`IsoRoomLayout.cs:87-129`).
- Exit tiles opened (`IsoRoomLayout.cs:137-148`).
- Prop cover rewrite (`IsoRoomLayout.cs:393-397`).
- NPC-before-retinue; hide duplicate NPC names except lead (`IsoRoomLayout.cs:422-443`, `:533-546`).
- Dialogue short-circuit (`IsoRoomLayout.cs:462-466`).
- Hotspot match: choice id, then travel destination, then npc name substring (`IsoRoomLayout.cs:468-478`).
- Reroll choices excluded from unused set (`IsoRoomLayout.cs:459-461`).
- Bren anchors (`IsoRoomLayout.cs:551-555`).
- `BestPropForChoice` token score; score 0 falls back to first prop (`IsoRoomLayout.cs:579-598`).
- Travel label arrow (`IsoRoomLayout.cs:801-806`).
- Spawn search (`IsoRoomLayout.cs:734-768`).
- Callsigns and colours (`IsoRoomLayout.cs:626-694`).
- `GameData` still validates iso rooms through `IsoRoomCatalog.Validate` (`GameData.cs:351`).

**Pick decision**

- Full table in §3.3, including queue-while-walking first (`ExplorePickDecider.cs:61-62`).
- Path `Count < 2` means “already there / no route” (`ExplorePickDecider.cs:93-94`, `:104-105`).

**IO / cache**

- `DefaultDataDir` walk (`TacticalGrid.cs:244-255`).
- `LoadTacticalMaps` cache rule (`TacticalGrid.cs:257-263`).
- `IsoRoomCatalog.Load` does not keep a static cache.

Do not “fix” tactical diagonal corner cutting, explore cover blocking, `BestPropForChoice` first-prop fallback, dialogue skipping choice bind, or B33.

---

## 9. Test hooks

Headless: Core only, no Godot.

### 9.1 Seams

| Seam | How to test |
|---|---|
| Catalog injection | Pass `JsonElement` from `ValidateTacticalMaps` / loaded `iso_rooms`. Never require Godot. |
| Cache | Call `LoadTacticalMaps()` then `Catalog(null)`; call with explicit path and assert cache unchanged. |
| Pure math | `IsoMath.*` with raw floats. |
| Boards | Build `TacticalBoard.FromMap` or hand-made `Tiles` + `PlaceUnit`. |
| Rooms | `Resolve` / `GenerateFallback` / `BuildCaseView` with in-memory choices. |
| Pick | `PickExplore` with constructed `IsoRoomView`. |
| Decision | `ExplorePickDecider.Decide` with flags; no walker node. |
| Fakes | Hand-built catalogs: 3×3 boards, one blocker, two factions. No disk if catalog injected. |
| Disk facade | Optional: `DefaultDataDir` + real `data/` for parity with current tests. |

No RNG fake is required for Grid. Do not inject `IRng`.

### 9.2 Key behaviours QA should lock

1. Projection of `(0,0)`, `(1,0)`, `(0,1)` and inverse round-trip on diamond centres and edges (Grid-INV-03..05).
2. 3×3 pick chooses nearest centre when diamonds overlap at a vertex.
3. LoS blocked by `high_cover`/`impassable` mid-line; endpoints on those tiles still allowed if in bounds; units on the line do not block (Grid-INV-19).
4. Cover: occupy low cover; front-arc neighbour; rank/mod/id ties (Grid-INV-20).
5. Ranged reasons: `unit_dead`, `same_tile`, `no_los`, `out_of_range` (Grid-INV-21).
6. Path cost on `difficult`/`low_cover`/`hazard` = 2; open = 1; blocked dest throws `blocked`.
7. Diagonal tactical step through a blocked corner **succeeds** if the dest tile is free (Grid-INV-13).
8. Explore diagonal through a blocked corner **fails** (Grid-INV-35).
9. Explore cannot walk onto half/full cover (Grid-INV-33).
10. Interact diagonal step-aside when a companion occupies the closed corner (Grid-INV-37).
11. `MoveUnit` MP, facing, hazard list, `insufficient_mp` (Grid-INV-16).
12. Reachable sort `Y,X`; start excluded (Grid-INV-15).
13. Melee gang 1/2/3 allies → 0/10/20; downed units excluded (Grid-INV-23..25).
14. Opportunity when leaving reach (Grid-INV-26).
15. Blast radius 0 is the centre only; cone length 1 orthogonal vs diagonal shapes (Grid-INV-27..28).
16. `PickExplore` diamond hotspot wins over neighbour silhouette; upper body steals; floor last (Grid-INV-39..40).
17. `Decide` queue / retinue note / unreachable / walk vs popup (Grid-INV-50, §3.3).
18. Fallback room stable for a fixed `(caseId, sceneId, title)` (Grid-INV-47).
19. Bren choice anchors to Acolyte Bren (Grid-INV-46).
20. Dialogue case view skips choice bind (Grid-INV-45).
21. B33 cache bind vs explicit path (Grid-INV-51).
22. Existing Harness files `TacticalGridTests`, `tactical_grid_parity_fixtures.json`, `IsoMathTests`, `IsoRoomLayoutTests`, `ExplorePickDecisionTests`, `NpcTokenColorTests` stay green without golden refresh.
23. `ValidateTacticalMaps` rejects missing required maps and bad facings.
24. `FromJson` omitted `fighting` follows `alive`.
25. Dead unit tile is placeable; downed unit tile is not.

Parity fixtures and the golden transcript are the byte-identity gate. Do not rewrite expected values during the port.

---

## 10. Implementation notes (non-normative except where they restate §§1–9)

- Migration step 4 (blueprint §9). Catalog (step 1) has already moved loaders.
- Keep `TreatWarningsAsErrors`. Nullable enabled. No warning suppressions.
- Partial `TacticalGrid` across Grid files is allowed if the public static surface is unchanged.
- Do not refresh `tests/golden/emberreach_seed42_cases3.txt`.
- Do not edit Harness, Catalog, Combat, or Renderer files in the Grid extraction PR.

Stage 3 Grid spec close: design only. No game code, tests, or data change in this PR.
