# Stage 3 — Renderer subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the clean-room port of **Renderer**. Zero behaviour change. This document is the implementation contract: a later agent implements from it, and a third agent writes tests against it, without the Stage 1 audit or other subsystems' internals.

**Base.** Branch `cursor/refactor-stage2-blueprint-cee8`, blueprint `docs/refactor/stage2-blueprint.md`. Citations `path:line` are against the game tree on that branch (same game sources as `main` at the blueprint's parent). Placeholder geometric tiles and tokens stay intentional.

**Language.** Strict C#. Nullable enabled. No `dynamic`. 0 warnings. Core never references Godot. Game terms only: retinue, Acolyte, Magister, Lantern-Sparks, Hollow-Taint, Fracture. Say **retinue**, never the other collective noun.

**Port rule.** Every extraction is a move or a split. Public Godot node type names stay in the global namespace so `.tscn` bindings keep working. Player-facing strings, HUD labels, click interpretation, walk speed, AI stepping, and known bugs listed in §8 stay byte-identical.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.12, verbatim intent)

Placeholder isometric drawing, token/prop nodes, Game2D lifecycle, text-shell adapter. Translates Godot events into Input calls and paints Hud/Grid views. Does not own rules.

Renderer is the Godot front end. It:

- Constructs `GameShell` (Session facade) and drives it from UI events.
- Instantiates Hud chrome (`CombatHud2D`, `ExplorationHud2D`) and Input camera (`IsoCamera2D`) and binds them.
- Draws the tactical board, exploration room, unit tokens, exploration tokens, and cover/wall props.
- Interprets Game2D tile clicks (foe / reachable / disengage). The text-shell sends every tile to `GameShell.ClickTile`.
- Owns exploration walk interpolation, arrival-banner UI state, battle-intro confirmation, and the Focus Power picker toggle.
- Owns Godot project files: `project.godot`, `VesperInquest.csproj`, `nuget.config`, `Game2D.tscn`, `Shell.tscn`.

Renderer does **not** own: rules math, pathfinding, LoS, cover, room layout, label-plate placement math, HUD layout, camera clamp, save envelopes, or catalog JSON.

### 1.2 Allowed dependencies (blueprint §2.12 and §3)

May depend on: **Session**, **Input**, **Hud**, **Grid**. May reference Core. Must not be referenced by Core. Must not depend on Harness.

Blueprint §3 also draws `Renderer → Catalog`. Game2D currently calls `IsoRoomCatalog.Load` (`Game2D.cs:122`). Catalog owns JSON load; Grid owns room view/pick. Renderer may call the public load facade until Catalog extraction lands, then the same public `IsoRoomCatalog.Load` / `CatalogSet.IsoRooms`.

Godot types stay inside Renderer (and Hud Godot chrome, Input camera, Harness suites).

### 1.3 Current files owned (blueprint §10 Renderer)

| Path | Lines | Ceiling |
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

Sibling `.uid` files follow these sources. Renderer does not own `godot/Scripts/Game2D/Game2DWidgets.cs`, `ButtonStyles.cs`, `CombatHud2D.cs`, `ExplorationHud2D.cs` (Hud) or `IsoCamera2D.cs` (Input).

### 1.4 Target folder

`godot/Scripts/Renderer/`, global namespace (blueprint §4). Scenes stay at `godot/Game2D.tscn` and `godot/Shell.tscn`; Renderer updates script paths when files move (blueprint §11.13).

### 1.5 What Renderer reads from other subsystems (public surface only)

**Session (`GameShell`).** Constructor `(dataDir, seed, saveDirectory)`. Properties: `Screen`, `LastError`, `LastMessage`, `Party`, `CampaignState`, `Encounter`, `PendingSparksMemberId`, `SelectedTargetId`, `ArrivalSceneId`, `ArrivalDismissed`, `ArrivalRevision`, `NamedSaveSlots`, `CompanionBrenId`. Views: `Title`, `CharGenScreen`, `Hub`, `Case`, `Battle`, `Epilogue`, `Loadout`, `SpendXp`. Commands used by Game2D/Shell today (chargen, hub, case, battle, save/load, loadout, XP, requisition, sparks, Bren toggle, arrival). Renderer never mutates encounter RNG or rules state except by calling these methods.

**Grid.** `IsoMath.TileToScreen`, `TryScreenToTile`, `DiamondCorners`, `BoardBounds`. `IsoRoomCatalog.Load`, `Resolve`, `BuildSafehouseView`, `BuildCaseView`, `PickExplore`, `HoverLabelFor`, `NpcBodyColor`, `NpcTrimColor`, `RetinueBodyColorHex`. `IsoExploreMove.FindPath`. `ExplorePickDecider.Decide`. View types `IsoRoomView`, `IsoRoomPick`, `IsoRoomActor`, `IsoRoomChoice`.

**Hud (Core).** `IsoBoardView.FromBattle`, `IsoLabelLayout.TokenAvoidRects` / `PlaceExitPlate` / `WrapLabel`, `AmmoDisplayLayout.Layout` and pip/bar constants.

**Hud (Godot).** `CombatHud2D` events and `Bind` / `ShowTransition` / `HideTransition` / `ShowPowerPicker` / `SetExplorationChrome` / `ClearBattleResult` / `TransitionVisible`. `ExplorationHud2D` bodies, visibility flags, `BindChrome`, `ShowNotice` / `HideNotice` / `ShowPopup` / `HidePopup` / `HideAllTransient` / `SetDrawerAvoid` source `OutcomeRect`. `VesperButtonStyles.Apply`. `Game2D` widget helpers on the Hud-owned partial `Game2DWidgets.cs`.

**Input (Godot today).** `IsoCamera2D.SetBoard`, `FocusTile`, `RefreshClamp`, `MakeCurrent`, `Enabled`. After Input extraction, Renderer fills `ViewportTransform` / `FocusSnapshot` and calls `IsoPicker` / `FocusRouter` (blueprint §8). Until that lands, keep the current `GetGlobalTransformWithCanvas().AffineInverse()` pick path so results stay identical.

**Catalog contracts.** `ShellScreen`, `BattleView`, `CaseView`, `HubView`, `CharGenView`, `TitleView`, `IsoBoardView`, `IsoBoardTile`, `LoopCombatant` fields read by `UnitStatus`, `RetinueParty` / `PartyMember` / `MemberSnapshot`.

**Core types Renderer currently calls that the May-depend-on row does not name.** See §10. Least-invasive assumption: keep those calls.

---

## 2. Data structures

All Godot node types below are mutable scene objects owned by the Godot tree. Fields listed as `readonly` collections are mutated in place; the field reference itself does not change. No Renderer type is a rules snapshot. View DTOs (`BattleView`, `IsoBoardView`, `IsoRoomView`, …) are owned by Catalog contracts / Hud / Grid; Renderer holds references and must not write rules fields except the exploration overlay described in §2.4.

### 2.1 `Game2D` instance state (owned by the live `Game2D` node)

Palette (immutable after type init):

| Field | Type | Value |
|---|---|---|
| `Iron` | `Color` | `"1a1612"` |
| `Gold` | `Color` | `"d4a017"` |
| `Parchment` | `Color` | `"e8dcc8"` |
| `Muted` | `Color` | `"a89880"` |
| `Danger` | `Color` | `"8b3a2a"` |

Collaborators (set in `_Ready`, never replaced afterwards except `_shell` construction):

| Field | Type | Ownership |
|---|---|---|
| `_shell` | `GameShell` | Renderer constructs; Session owns rules |
| `_board` | `TacticalBoard2D` | child node |
| `_explore` | `ExplorationBoard2D` | child node |
| `_camera` | `IsoCamera2D` | child node; Input owns the type |
| `_hud` | `CombatHud2D` | child node; Hud owns the type |
| `_exploreHud` | `ExplorationHud2D` | child node; Hud owns the type |
| `_overlayLayer`, `_overlay`, `_overlayFill`, `_root`, `_bgLayer`, `_bgRoot` | Godot nodes | Renderer overlay chrome |
| `_status`, `_error` | `Label` | overlay |
| `_bodyScroll`, `_body`, `_footer` | containers | overlay |
| `_nameEdit` | `LineEdit?` | chargen step 0; cleared each `Render` |
| `_downtimeAnchor` | `Label?` | hub station body |

Presentation / selection:

| Field | Type | Initial | Notes |
|---|---|---|---|
| `_lastScreen` | `ShellScreen?` | `null` | scroll reset |
| `_lastCharGenStep` | `int` | `-1` | scroll reset |
| `_selectedMemberId` | `string` | `""` | hub downtime |
| `_selectedActionId` | `string` | `"recuperate"` | hub downtime |
| `_selectedFactionId` | `string` | `""` | cultivate_contacts |
| `_hoverX`, `_hoverY` | `int?` | `null` | battle and explore hover |
| `_lastBoardKey` | `string` | `""` | camera refocus key |
| `_dataDir` | `string` | `""` | resolved once |
| `_isoRooms` | `JsonElement` | default | `IsoRoomCatalog.Load` |
| `_combatArmed` | `bool` | `false` | confrontation modal |
| `_exploreSafehouse` | `bool` | `false` | Hub→true, Case→false |
| `_battleIntroKey` | `string` | `""` | `MapId + ":" + _battleSerial` |
| `_battleIntroConfirmed` | `bool` | `false` | |
| `_wasInBattle` | `bool` | `false` | serial bump on enter |
| `_battleSerial` | `int` | `0` | increments each battle entry |
| `_journalOpen`, `_stationOpen`, `_menuOpen` | `bool` | `false` | |
| `_outcomeDismissed` | `bool` | `false` | |
| `_outcomeKey` | `string` | `""` | `SceneId\|outcome\|PendingReroll` |
| `_popupPick` | `IsoRoomPick?` | `null` | |
| `_popupAnchor` | `Vector2` | default | viewport point |
| `_pointerViewport` | `Vector2` | default | last mouse |
| `_hasPointer` | `bool` | `false` | |
| `_powerPickerOpen` | `bool` | `false` | Game2DCombat partial |

Exploration walk (owned by Game2D, not by Grid):

| Field | Type | Initial |
|---|---|---|
| `_exploreRoomId` | `string` | `""` |
| `_walkerId` | `string` | `""` |
| `_explorePos` | `Dictionary<string, (int X, int Y)>` ordinal | empty |
| `_walkPath` | `List<(int X, int Y)>` | empty |
| `_walkStep` | `int` | `0` |
| `_walkT` | `float` | `0` |
| `_pendingInteract` | `IsoRoomPick?` | `null` |
| `_queuedPick` | `IsoRoomPick?` | `null` |

Arrival banner (UI; Session persists scene id + dismissed):

| Field | Type | Initial |
|---|---|---|
| `_noticeUntilMs` | `double` | `0` |
| `_arrivalKey` | `string` | `""` |
| `_arrivalSceneId` | `string` | `""` |
| `_arrivalBaselineMessage` | `string` | `""` |
| `_arrivalPending` | `bool` | `false` |
| `_arrivalShown` | `bool` | `false` |
| `_arrivalDismissed` | `bool` | `false` |
| `_arrivalRevision` | `int` | `-1` |

Public harness surface is listed in §5. `SeedOverride` is a public get/set `int`, default `0`, read once in `_Ready`.

### 2.2 `Shell` instance state

| Field | Type | Initial |
|---|---|---|
| `ForcedSeed` | `public static int?` | `null` |
| palette | `Color` Iron/Gold/Parchment/Muted/Danger plus Ally `"3d5a3a"`, Foe `"6a3030"`, Amber `"e0a020"`, TileOpen `"2a241c"` | type init |
| `_shell` | `GameShell` | constructed in `_Ready` |
| `_root`, `_status`, `_error`, `_bodyScroll`, `_body` | Godot | chrome |
| `_nameEdit` | `LineEdit?` | |
| `_lastScreen` | `ShellScreen?` | `null` |
| `_lastCharGenStep` | `int` | `-1` |
| `_selectedMemberId` | `string` | `""` |
| `_selectedActionId` | `string` | `"recuperate"` |
| `_selectedFactionId` | `string` | `""` |
| `_loadSlot` | `string` | `"emberreach"` (assigned, never read) |

### 2.3 Board / token / prop state

**`TacticalBoard2D`.** Owns `_tokens: Dictionary<string, UnitToken2D>` ordinal, `_sorted: Node2D` Y-sorted, `_view: IsoBoardView` (Hud DTO, replaced on `Bind`), `_hoverX/_hoverY`. Public: `View`, `HoverText`, `TokenCount`, `TileClicked`. Palette colours as in `TacticalBoard2D.cs:12-20`.

**`ExplorationBoard2D`.** Owns `_tokens: Dictionary<string, ExplorationToken2D>` ordinal, `_drawnExitLabels`, `_drawnLabelPlates`, `_sorted`, `_labels: ExplorationLabelLayer`, `_view: IsoRoomView` (Grid DTO), hover fields, `_drawerAvoid: IsoScreenRect?`, `_drawerViewport: Rect2?`. Public debug views listed in §5. `SelectedActorId` is a public get/set.

**`UnitToken2D`.** `_tile: IsoBoardTile`, `_attackable`. Public `UnitId`, `TileX`, `TileY`.

**`ExplorationToken2D`.** `_actor: IsoRoomActor`, `_hovered`, `_selected`. Public `ActorId`, `TileX`, `TileY`.

**`IsoProp2D`.** `_tile: IsoBoardTile`.

**`ExplorationLabelLayer`.** `_specs: IReadOnlyList<LabelPlateSpec>`.

**`DrawnExitLabel`.** readonly record struct: `Text`, `Lines`, `LineWidths`, `X`, `Y`, `WorldRect`, `ViewportRect`.

**`LabelPlateSpec`.** readonly record struct: `WorldRect`, `Lines`, `LineWidths`, `Color`.

### 2.4 Exploration position overlay (Renderer-owned, mutates Grid view in place)

`SyncExploreActors` writes `IsoRoomActor.X/Y` and `IsoRoomTile.ActorId/ActorLabel` on the view Grid just built (`Game2DExploration.cs:477-521`). That mutation is current behaviour and must stay: walk positions live in `_explorePos`, not in Session. Room-id change clears `_explorePos`, walk, pending, queue, and walker.

### 2.5 Godot-free decision types (new, BCL-only, no Godot usings)

These types are the headless test surface. Godot nodes call them; they do not call Godot. They live in the Godot assembly under `godot/Scripts/Renderer/` so Core stays Godot-free. Harness may compile-link them the way `FuzzSupport.cs` is linked.

```csharp
public enum Game2DBoardClickKind
{
    Ignore,
    RedirectExplore,
    Disengage,
    SelectFoe,
    IgnorePendingAttack,
    Move,
    FallbackClickTile,
}

public readonly record struct Game2DBoardClickDecision(
    Game2DBoardClickKind Kind,
    string? FoeId);

public enum Game2DSeedSource { OverrideOrArg, ForcedSeed, UnixTime, ClampOne }

public readonly record struct Game2DSeedChoice(int Seed, Game2DSeedSource Source);

public enum ArrivalBannerPhase { Idle, Pending, Shown, Dismissed }

public sealed class ArrivalBannerState
{
    public ArrivalBannerPhase Phase { get; set; }
    public string Key { get; set; } = "";
    public string SceneId { get; set; } = "";
    public string BaselineMessage { get; set; } = "";
    public int Revision { get; set; } = -1;
}

public readonly record struct ExploreWalkTickResult(
    bool Stepped,
    bool Finished,
    bool QueuedConsumed,
    (int X, int Y)? OccupiedTile,
    float RemainingT);

public readonly record struct ExploreWalkPose(
    float ScreenX,
    float ScreenY);
```

Immutability: records are immutable. `ArrivalBannerState` is a mutable bag owned by the Godot node (or by a headless test). Dictionaries use `StringComparer.Ordinal`.

### 2.6 Ownership summary

| State | Owner | Lifetime |
|---|---|---|
| `GameShell` instance | Session rules; Renderer holds the reference | process / scene |
| Overlay widgets | Renderer | scene |
| Hud chrome nodes | Hud types; Renderer holds references | scene |
| Camera | Input type; Renderer holds reference | scene |
| Board tokens/props | Renderer boards | rebuilt on Bind |
| `_explorePos` / walk | Renderer Game2D | until room id changes |
| Arrival UI flags | Renderer; Session stores scene+dismissed | until revision bump |
| Iso room JSON element | Catalog/Grid load; Renderer caches | scene |
| Label plate specs | Renderer ExplorationBoard2D | until next RefreshLabelLayer |

---

## 3. State machines

Renderer has no rules state machine. It has presentation machines that must keep current transitions.

### 3.1 Game2D screen presentation

```mermaid
stateDiagram-v2
    [*] --> Boot
    Boot --> Title: _Ready Render
    Title --> CharGen: StartNewCampaign
    Title --> Load: OpenLoad
    Title --> Battle: QuickSkirmish
    CharGen --> Hub: FinishCharGen
    Hub --> ExploreHub: RenderExploration
    Case --> ExploreCase: RenderExploration
    ExploreCase --> BattleIntroArmed: PendingEncounter
    BattleIntroArmed --> Battle: EnterPendingEncounter
    ExploreHub --> Overlay: Loadout/Save/SpendXp/Requisition
    ExploreCase --> Overlay: Loadout/Save
    Battle --> ExploreCase: LeaveBattle to Case
    Battle --> ExploreHub: LeaveBattle to Hub
    Overlay --> ExploreHub: close to Hub
    Overlay --> ExploreCase: close to Case
    Hub --> Epilogue: campaign end
    Case --> Epilogue: campaign end
    Epilogue --> Title: ReturnFromEpilogue
    Title --> [*]: Quit
```

| State | Guard to enter | Visible boards | Overlay |
|---|---|---|---|
| Title, CharGen, Load, Save, Loadout, SpendXp, Requisition, Epilogue | `_shell.Screen` equals that value | both hidden | overlay shown, fill visible |
| ExploreHub | `Screen == Hub` | explore shown | overlay Ignore, root hidden |
| ExploreCase | `Screen == Case` | explore shown | overlay Ignore, root hidden |
| Battle | `Screen == Battle` | tactical shown | overlay hidden |
| Sparks modal | `PendingSparksMemberId` resolves to a party member | unchanged | overlay forced visible, layer 12 |

Terminal for a scene: `Quit` calls `GetTree().Quit()`. There is no Renderer terminal for campaign rules.

`IsExplorationScreen` is exactly `Hub` or `Case` (`Game2D.cs:428-429`).

### 3.2 Battle intro / confrontation modal

```mermaid
stateDiagram-v2
    [*] --> Hidden
    Hidden --> ArmedConfrontation: Case PendingEncounter
    Hidden --> BattleIntro: enter Battle, intro key new or unconfirmed
    ArmedConfrontation --> Hidden: EnterPendingEncounter then battle intro
    BattleIntro --> Hidden: EnterCombatPressed while Screen==Battle
    BattleIntro --> BattleIntro: hover RenderBattle while unconfirmed
    Hidden --> Hidden: tile click allowed
    BattleIntro --> BattleIntro: tile click no-op
    ArmedConfrontation --> ArmedConfrontation: explore pick no-op
```

| State | Event | Guard | Next |
|---|---|---|---|
| Hidden | `Render` sees Case `PendingEncounter` | exploring | ArmedConfrontation (`ShowCombatTransition`) |
| Hidden | `RenderBattle` / hover | `!_battleIntroConfirmed` | BattleIntro (`MaybeShowBattleIntro`) |
| BattleIntro | intro key `MapId:serial` changes | | reset `_battleIntroConfirmed = false`, stay BattleIntro |
| BattleIntro | `EnterCombatPressed` | `Screen == Battle` | Hidden, `_battleIntroConfirmed = true` |
| ArmedConfrontation | `EnterCombatPressed` | `Screen != Battle` | `EnterPendingEncounter`, Hidden |
| BattleIntro or Armed | `OnBoardTile` / `OnExplorePick` | `_hud.TransitionVisible` | no-op (B42) |
| any battle | leave battle (`!inBattle`) | | Hidden, clear intro key and confirmed |

Intro key uses `_battleSerial`, which increments when `Render` first sees battle after `!_wasInBattle` (`Game2D.cs:371-378`). A second battle on the same map therefore shows the intro again.

### 3.3 Exploration walk

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Walking: BeginWalk path.Count > 1
    Idle --> Idle: BeginWalk path.Count <= 1 and pending interact opens popup
    Walking --> Walking: Tick delta*6, step when _walkT >= 1
    Walking --> Idle: last tile reached, Render, maybe OpenExplorePopup
    Walking --> Idle: queued pick consumed at step end, HandleExplorePick
    Idle --> Idle: QueuePick stores _queuedPick
```

| State | Event | Guard | Next |
|---|---|---|---|
| Idle | `ExplorePickAction.WalkTo` / `WalkToInteract` | walker not null, path length > 1 | Walking |
| Idle | same, path length ≤ 1 | pending interact set | Idle, open popup |
| Walking | `_Process` tick | `_explore.Visible` | Walking or Idle |
| Walking | pick | `ExploreWalking` | Idle decision `QueuePick`; store `_queuedPick` |
| Walking | step completes | `_queuedPick` not null | clear walk, `Render`, `HandleExplorePick(queued)` |
| Walking | `_walkStep >= path.Count - 1` | | Idle, write dest to `_explorePos`, Render, maybe popup |

Walk speed is `delta * 6f` (`Game2DExploration.cs:545`, B43). Interpolation is linear in screen space between `IsoMath.TileToScreen` of consecutive path tiles (`:583-592`).

### 3.4 Arrival banner

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Pending: new arrival key, not restored-dismissed
    Pending --> Shown: FillExplorationHud shows notice
    Shown --> Shown: same key, same baseline or save confirmation
    Shown --> Dismissed: Dismiss / Escape / newer LastMessage
    Shown --> Pending: dialogue or confrontation hid banner, no newer message
    Dismissed --> Idle: new arrival key
    Idle --> Dismissed: restored ArrivalDismissed for this scene
```

| State | Event | Guard | Next |
|---|---|---|---|
| any | `_arrivalRevision != _shell.ArrivalRevision` | | reset local arrival fields, re-evaluate |
| Idle | `ArrivalText` key differs | text non-empty | Pending or Dismissed from Session |
| Pending | not dialogue, not confrontation | | Shown, `ShowNotice`, `SyncArrivalState(false)` |
| Shown | `LastMessage` changed and not `Saved slot ` prefix | | Dismissed, `SyncArrivalState(true)` |
| Shown | dialogue or confrontation | no newer message | Pending (temporary hide) |
| Shown | Dismiss / Escape | `_arrivalShown` | Dismissed |
| any | `ShowExploreNotice` | `_arrivalShown \|\| _arrivalPending` | notice ignored |

Save confirmation is exactly `message.StartsWith("Saved slot ", Ordinal)` (`Game2DExploration.cs:258-259`).

### 3.5 Escape dismiss stack (Game2D `_UnhandledInput`)

Priority, first match wins (`Game2D.cs:470-505`):

1. `_powerPickerOpen` → close picker, `Render`
2. `_exploreHud.PopupVisible` → clear `_popupPick`, `HidePopup`, `Render`
3. `_menuOpen` → false, `Render`
4. `_stationOpen` → `CloseStationPanel`
5. `_exploreHud.OutcomeVisible` → `_outcomeDismissed = true`, `Render`
6. `_arrivalShown` → `DismissArrivalNotice`

Escape is `Key.Escape` or `PhysicalKeycode == Escape` or `ui_cancel`, pressed, not echo.

### 3.6 Focus Power picker

```mermaid
stateDiagram-v2
    [*] --> Closed
    Closed --> Open: PressHotbar focus_power
    Open --> Closed: PressHotbar focus_power
    Open --> Closed: cancel_power_picker
    Open --> Closed: use_power: prefix
    Open --> Closed: Escape
```

Opening the picker does not call Session. Choosing `use_power:{id}` calls `BeginPendingAction` and closes the picker (`Game2DCombat.cs:103-107`).

### 3.7 Text-shell presentation

Shell has no exploration machine. `Render` switches on `_shell.Screen` and always paints a text battle grid when `Screen == Battle`. Sparks prompt is appended after the switch except when `Screen == Hub`, because `RenderHub` already appends it (`Shell.cs:151-152`, `:324`).

---

## 4. Invariants

Each invariant is always true after `_Ready` returns, unless noted. Tests cite the id.

**Renderer-INV-01.** Core assemblies contain no `using Godot` and no reference to Renderer types.

**Renderer-INV-02.** Every Renderer `.cs` file is ≤ 400 physical lines (`wc -l`).

**Renderer-INV-03.** Godot node scripts `Game2D`, `Shell`, `TacticalBoard2D`, `ExplorationBoard2D`, `UnitToken2D`, `ExplorationToken2D`, `IsoProp2D`, `ExplorationLabelLayer` remain in the global namespace.

**Renderer-INV-04.** `project.godot` `run/main_scene` is `res://Game2D.tscn`. Viewport 1280×720, stretch `canvas_items` / `keep`. Renderer `gl_compatibility`. Assembly name `VesperInquest`.

**Renderer-INV-05.** After Game2D `_Ready`, `_shell` is non-null, both boards exist, camera is current, both HUDs exist, overlay layer is 10 unless the sparks prompt raises it to 12.

**Renderer-INV-06.** Game2D seed resolution: start from `SeedOverride`; `--seed=` user arg overwrites when parse succeeds; if still 0, use `(int)(Time.GetUnixTimeFromSystem() % int.MaxValue)`; if still 0, use 1 (`Game2D.cs:112-120`).

**Renderer-INV-07.** Shell seed resolution: `--seed=` first; else `ForcedSeed` if set; else unix-time modulo; else 1 (`Shell.cs:46-56`). Game2D does not read `Shell.ForcedSeed`.

**Renderer-INV-08.** Both front ends call `LegacySaveDirectoryMigration.Migrate(OS.GetUserDataDir())` before constructing `GameShell`, and pass `Path.Combine(userDataDir, "saves")` as `saveDirectory`.

**Renderer-INV-09.** `FindDataDir` searches the same candidate list on both front ends and throws `InvalidOperationException("could not locate data/chargen.json")` when none contain `chargen.json`.

**Renderer-INV-10.** Game2D `Render` sets `_board.Visible` and `_hud.Visible` iff `Screen == Battle`; `_explore.Visible` and `_exploreHud.Visible` iff exploration screen; overlay visible iff neither battle nor exploring; camera enabled iff battle or exploring.

**Renderer-INV-11.** While exploring, overlay `MouseFilter` is Ignore and the narrative root is hidden; otherwise overlay Stop and root visible (`Game2D.cs:444-450`). Sparks prompt overrides this and forces overlay visible.

**Renderer-INV-12.** Game2D battle status title is `"Tactical Board"`. Shell battle status title is `"Tactical Grid"`. Other screen titles match the switch tables in `Game2D.cs:342-356` and `Shell.cs:117-130`.

**Renderer-INV-13.** Dead `RenderCase` exists on Game2D and is never called from `Render` (B32). Case play uses `RenderExploration`.

**Renderer-INV-14.** Game2D `OnBoardTile` returns immediately when `_hud.TransitionVisible` (B42). Explore picks do the same.

**Renderer-INV-15.** Game2D battle tile click order is exactly: transition guard; non-battle redirects to `OnExploreTile`; pending reaction or non-active status returns; disengage pending moves only if reachable; foe tile calls `ClickTarget`; pending `attack`/`semi_burst`/`full_burst` returns; reachable calls `TryMoveTo`; else if pending is not `half_move`/`full_move`/`disengage`, calls `ClickTile` (B31, `Game2DCombat.cs:124-154`).

**Renderer-INV-16.** Shell battle tile buttons always call `_shell.ClickTile(x, y)` and catch `Exception` into `_error.Text` (`Shell.cs:515-523`, B31).

**Renderer-INV-17.** Shell `InvokeBattleAction` handles `attack`, `semi_burst`, `full_burst`, `aim`, `half_move`, `full_move`, `reload`, `clear_jam`, `stance`, `disengage`, `end_turn` and does not handle `use_power` (B29, `Shell.cs:720-735`).

**Renderer-INV-18.** Game2D `PressHotbar` handles `use_power`, `focus_power`, `cancel_power_picker`, `use_power:` prefix, `end_sustain:` prefix, and maps both `stance` and `overwatch` to `DefensiveStance` (`Game2DCombat.cs:58-115`).

**Renderer-INV-19.** Game2D `ClickTarget` always `SelectTarget`s; if `PendingAction` starts with `use_power:`, it calls `UsePower` with that id; else if `BattleTargetClick.ShouldAttack` is true, it calls `Attack(unitId)` (`Game2DCombat.cs:32-41`).

**Renderer-INV-20.** `UnitStatus` labels are exactly: `stunned`→`Stunned`; `Fatigue > 0` or `fatigued`→`Fatigue`; `bleeding`→`Blood Loss`; `prone`→`Prone`; `downed` or `Wounds <= 0`→`Downed`; `Jammed`→`Jammed`; joined with `", "` (B44).

**Renderer-INV-21.** Game2D `_Process` hover-picks, ticks explore walk/notice, then if `Screen == Battle` and the battle is AI-active (`!PlayerTurn && !PendingReaction && Status == "active"`) calls `StepAiUntilPlayer` once and `Render` (B41, `Game2D.cs:218-224`).

**Renderer-INV-22.** `RenderBattle` (Game2D) and Shell `RenderBattle` loop `StepAiUntilPlayer` while AI-active, with `guard++ < 32` (B41). After 32 steps they paint whatever view remains.

**Renderer-INV-23.** Explore walk advances `_walkT` by `delta * 6f` per `_Process` while `_explore.Visible` (B43).

**Renderer-INV-24.** `CanFieldAcolyte` is true iff some party member is `Active && Snapshot.Wounds > 0 && !Snapshot.Incapacitated`. `ConfrontationLabel` is `"Enter the confrontation"` or `"Retinue down: recover at the Safe House"` (B14 presentation).

**Renderer-INV-25.** Game2D confrontation enter button uses `ConfrontationLabel` and `CanFieldAcolyte`. Shell case pending-encounter button is always `"Enter the confrontation"` and always enabled (`Shell.cs:452-456`).

**Renderer-INV-26.** Dialogue open (`Case().InDialogue`) blocks `OnExplorePick` (`Game2DExploration.cs:396-397`).

**Renderer-INV-27.** `ExploreWalking` is `_walkPath.Count > 0`. Harness wait loops depend on this.

**Renderer-INV-28.** Room id change clears explore positions, walk, pending interact, queued pick, and walker id.

**Renderer-INV-29.** Walker defaults to the first actor with `Kind == "retinue"` when `_walkerId` is empty or missing from the view.

**Renderer-INV-30.** Clicking a retinue member never changes `_walkerId`. `ExplorePickDecider` owns that rule; Game2D must keep calling it with `ActionsForPick(pick).Count > 0` and `ExploreWalking`.

**Renderer-INV-31.** Transient explore notice duration is 1600 ms (`Time.GetTicksMsec() + 1600`). Arrival banners set `_noticeUntilMs = 0` (sticky).

**Renderer-INV-32.** `ShowExploreNotice` is a no-op while arrival is shown or pending.

**Renderer-INV-33.** Outcome key is `SceneId + "|" + outcome + "|" + PendingReroll`. Key change clears `_outcomeDismissed`.

**Renderer-INV-34.** Outcome drawer is hidden during dialogue or pending encounter. Reroll-recover chip shows only when outcome was dismissed, `PendingReroll`, and a reroll choice exists.

**Renderer-INV-35.** Case view with zero choices and no pending encounter injects `IsoRoomChoice { Id = "continue_from_case", Label = "Continue" }` (`Game2DExploration.cs:35-42`). Choosing that id calls `ContinueFromCase`.

**Renderer-INV-36.** Safe House exploration uses `BuildSafehouseView` and `SafehouseRetinueRows` (all members, active first). Case exploration uses active members only (`RetinueRows`).

**Renderer-INV-37.** Exploration camera `FocusTile(..., instant: true)` on the first retinue actor, else the first actor (`Game2DExploration.cs:56-61`). Battle camera refocuses when `CurrentUnitId:Round:Status` changes, preferring the current unit tile, else the first ally tile, `instant` default false.

**Renderer-INV-38.** Tactical pick is `IsoMath.TryScreenToTile` on board width/height. Explore pick is `IsoRoomCatalog.PickExplore` (diamond, then upright, then floor — Grid owns the order).

**Renderer-INV-39.** `TacticalBoard2D._UnhandledInput` and `ExplorationBoard2D._UnhandledInput` ignore events when not `Visible` or when view width ≤ 0. Left press picks and fires `TileClicked` / `Picked`.

**Renderer-INV-40.** Label plates are painted by `ExplorationLabelLayer`, the last child of the explore board, never by the board `_Draw` (`ExplorationBoard2D.cs:86-91`, `:204-208`).

**Renderer-INV-41.** Hovering an exit tile keeps the exit plate and suppresses the hover plate for that tile (`ExplorationBoard2D.cs:282-287`).

**Renderer-INV-42.** `Concise` strips a leading `[...]` travel tag and any remaining `[...]` segments, then collapses whitespace (`ExplorationBoard2D.cs:441-471`). Drawn exit `Text` is wrapped lines rejoined with a single space, never ellipsised.

**Renderer-INV-43.** Unit token ammo pips draw only when `!Melee && Clip > 0`, using `AmmoDisplayLayout.Layout`. Clip > 16 uses bar+count (`UseBarAndCount`).

**Renderer-INV-44.** Prop height is 22 if impassable, else 16 if full cover, else 9 (`IsoProp2D.cs:19`).

**Renderer-INV-45.** Game2D buttons catch `Exception` and write `ex.Message` to `_error`. Shell buttons do the same. Game2D hotbar/tile paths do not wrap Session calls in try/catch; they rely on `LastError` via the next `Render`.

**Renderer-INV-46.** Game2D `MakeLabel` sets `MouseFilter.Ignore`. Shell `MakeLabel` does not set mouse filter (Godot default).

**Renderer-INV-47.** Hub resource line on Game2D station panel replaces `"Lantern-Sparks"` with `"Lantern\u2011Sparks"` (`Game2DScreens.cs:160`). Shell hub does not.

**Renderer-INV-48.** Game2D title includes a Quit button. Shell title includes the muted line `"This is the secondary text-shell. The default game is res://Game2D.tscn."` and has no Quit button.

**Renderer-INV-49.** Named save slots painted are exactly `GameShell.NamedSaveSlots` (`slot_1`, `slot_2`, `slot_3`). Occupied slots use overwrite true; empty slots use overwrite false.

**Renderer-INV-50.** `MapClickBlocked` is false unless the current screen is exploration; then it is true iff `FirstBlockingFullRect` finds a Stop control that either fully anchors or, on a view ≥ 640×360, covers the view centre and is ≥ 80% of view size (`Game2D.cs:248-280`).

**Renderer-INV-51.** Renderer never draws RNG and never constructs `TurnOrderRng`, `ShellLcg`, or `Random`.

**Renderer-INV-52.** Renderer never writes `tests/golden/emberreach_seed42_cases3.txt` and never changes Session method results.

**Renderer-INV-53.** After the file move, `Game2D.tscn` script path is `res://Scripts/Renderer/Game2D.cs` and `Shell.tscn` script path is `res://Scripts/Renderer/Shell.cs`.

**Renderer-INV-54.** `VesperInquest.csproj` still references `..\src\VesperInquest.Core\VesperInquest.Core.csproj`, still removes `update_real_input_report.cs`, and still compile-links Playtester `FuzzSupport.cs`.

**Renderer-INV-55.** Public harness members listed in §5.1 keep the same names, types, and observed values for the same `GameShell` state.

**Renderer-INV-56.** `ClickExploreWorld` picks with `IsoRoomCatalog.PickExplore` against `_explore.View` and, if non-null, calls `OnExplorePick`. It does not convert through the camera; callers pass board-local screen coordinates as today.

**Renderer-INV-57.** `ExploreActorUprightPoint` returns `Vector2.Zero` when no actor name contains the argument (ordinal ignore case); otherwise tile centre Y minus 20.

**Renderer-INV-58.** Power picker contents are `view.Actions` whose id starts with `use_power:` when open, else an empty list (`Game2DCombat.cs:235`).

**Renderer-INV-59.** `ActionsForPick` groups by label with ordinal comparer and keeps the first of each group (`Game2DExploration.cs:656-659`).

**Renderer-INV-60.** Acolyte Bren NPC popup offers case choices whose ids are `take_bren_along`, `leave_bren_at_safehouse`, or `dialogue:open:Acolyte Bren` (`Game2DExploration.cs:635-642`).

---

## 5. Public API header

Godot overrides (`_Ready`, `_Process`, `_Draw`, `_Input`, `_UnhandledInput`, `_ExitTree`) keep their engine signatures. Preconditions assume the node is inside the tree unless noted. Errors: methods that call Session generally do not throw; Session writes `LastError`. `FindDataDir` throws as in INV-09. Button factories catch `Exception`.

### 5.1 `Game2D`

```csharp
public partial class Game2D : Node2D
{
    public string ExploreNotice { get; }           // _exploreHud.NoticeText; NullReference if HUD missing (pre-_Ready)
    public int SeedOverride { get; set; }          // read only in _Ready
    public GameShell Shell { get; }                // _shell
    public TacticalBoard2D Board { get; }
    public ExplorationBoard2D Explore { get; }
    public CombatHud2D Hud { get; }
    public ExplorationHud2D ExploreHud { get; }
    public bool BoardVisible { get; }              // _board.Visible
    public bool ExploreVisible { get; }
    public bool ExplorationSidebarCollapsed { get; }
    public bool ActionPopupVisible { get; }
    public bool ConversationPanelVisible { get; }
    public bool OutcomeDrawerVisible { get; }
    public Rect2 OutcomeDrawerRect { get; }        // empty rect when drawer hidden
    public bool StationPanelVisible { get; }
    public bool ExploreWalking { get; }
    public string SelectedWalkerId { get; }
    public (int X, int Y)? WalkerTile { get; }
    public bool RerollRecoverVisible { get; }
    public bool BattleIntroVisible { get; }        // _hud.TransitionVisible
    public bool MenuVisible { get; }
    public string ErrorText { get; }               // _error?.Text ?? ""
    public bool PowerPickerOpen { get; }

    public override void _Ready();
    public override void _ExitTree();
    public override void _Process(double delta);
    public override void _Input(InputEvent @event);
    public override void _UnhandledInput(InputEvent @event);

    public void ClickBoardTile(int x, int y);      // OnBoardTile
    public void ClickExploreTile(int x, int y);    // OnExploreTile
    public void ClickExploreWorld(float screenX, float screenY);
    public Vector2 ExploreActorUprightPoint(string actorName);
    public bool MapClickBlocked();
    public string FirstBlockingFullRect();         // "" if none
    public void Refresh();                         // Render
    public void ClickTarget(string unitId);
    public void PressHotbar(string actionId);
    public void ResolveBoardReaction(string choice);
}
```

**`_Ready`.** Pre: none. Post: INV-05–INV-09, first `Render`. Constructs shell with resolved seed.

**`ClickBoardTile`.** Pre: `_Ready` done. Post: same as a left click on that tile, including INV-14/15. Out-of-range tiles still flow through `OnBoardTile`; Session/board decide.

**`ClickExploreTile`.** Pre: `_Ready` done. If explore not visible, `OnExploreTile` returns. Else synthesizes `IsoRoomPick` from tile occupancy and `HoverLabelFor`, then `OnExplorePick`.

**`PressHotbar`.** Pre: `_Ready` done. Unknown ids fall through to prefix checks, then `Render`. Does not throw on unknown ids.

**`Refresh`.** Rebuilds overlay body from current `GameShell` screen.

### 5.2 `Shell`

```csharp
public partial class Shell : Control
{
    public static int? ForcedSeed;
    public override void _Ready();
}
```

All other members stay private. `_Ready` builds chrome and `Render`s. Title has no Quit. Battle is a text grid.

### 5.3 `TacticalBoard2D`

```csharp
public partial class TacticalBoard2D : Node2D
{
    public IsoBoardView View { get; }
    public string HoverText { get; }
    public int TokenCount { get; }
    public event Action<int, int>? TileClicked;

    public override void _Ready();                 // creates Y-sorted SortedProps
    public void Bind(IsoBoardView view);           // rebuild tokens/props, QueueRedraw
    public void SetHover(int? x, int? y);
    public bool TryPick(Vector2 world, out int x, out int y);
    public void ClickTile(int x, int y);           // raises TileClicked
    public override void _UnhandledInput(InputEvent @event);
    public override void _Draw();
}
```

`TryPick` uses current `_view.Width/Height`. If width ≤ 0, unhandled input returns without picking.

### 5.4 `ExplorationBoard2D`

```csharp
public partial class ExplorationBoard2D : Node2D
{
    public IsoRoomView View { get; }
    public IReadOnlyList<DrawnExitLabel> DrawnExitLabels { get; }
    public IReadOnlyList<LabelPlateSpec> DrawnLabelPlates { get; }
    public string HoverText { get; }
    public IsoRoomPick? HoverPick { get; }
    public int TokenCount { get; }
    public int InteractableCount { get; }
    public bool HoverHighlightsBackgroundTile { get; }
    public string? SelectedActorId { get; set; }
    public event Action<int, int>? TileClicked;
    public event Action<IsoRoomPick>? Picked;

    public override void _Ready();
    public void Bind(IsoRoomView view);
    public void SetDrawerAvoid(Rect2? viewportRect);
    public void SetHover(int? x, int? y);
    public void SetActorScreenPosition(string actorId, Vector2 screen);
    public void SetHoverPick(IsoRoomPick? pick);
    public bool TryPick(Vector2 world, out int x, out int y);
    public IsoRoomPick? Pick(Vector2 world);
    public void ClickTile(int x, int y);
    public IReadOnlyList<Rect2> TokenViewportRects();
    public override void _UnhandledInput(InputEvent @event);
    public override void _Draw();
}
```

`DrawnExitLabels` recomputes `ViewportRect` from the current canvas transform when read. `TryPick` returns false and `(0,0)` when `PickExplore` is null.

Internal constants used by the label layer: `LabelFontSize = 12`, `LabelLineHeight = 14f`. Keep `internal`.

### 5.5 Tokens, props, labels

```csharp
public partial class UnitToken2D : Node2D
{
    public string UnitId { get; }
    public int TileX { get; }
    public int TileY { get; }
    public void Bind(IsoBoardTile tile);
    public override void _Draw();
}

public partial class ExplorationToken2D : Node2D
{
    public string ActorId { get; }
    public int TileX { get; }
    public int TileY { get; }
    public void Bind(IsoRoomActor actor);
    public void SetScreenPosition(Vector2 screen);
    public void SetHovered(bool hovered);
    public void SetSelected(bool selected);
    public override void _Draw();
}

public partial class IsoProp2D : Node2D
{
    public void Bind(IsoBoardTile tile);
    public override void _Draw();
}

public readonly record struct DrawnExitLabel { /* §2.3 */ }
public readonly record struct LabelPlateSpec(Rect2 WorldRect, IReadOnlyList<string> Lines, float[] LineWidths, Color Color);

public partial class ExplorationLabelLayer : Node2D
{
    public void SetSpecs(IReadOnlyList<LabelPlateSpec> specs);
    public override void _Draw();
}
```

`SetHovered` / `SetSelected` no-op when the flag is unchanged.

### 5.6 Godot-free helpers (new public surface for headless tests)

```csharp
public static class Game2DBoardClick
{
    // Pure port of OnBoardTile after the Visible/transition guards.
    public static Game2DBoardClickDecision Decide(
        bool transitionVisible,
        ShellScreen screen,
        bool pendingReaction,
        string battleStatus,
        string pendingAction,
        bool tileIsFoe,
        string? tileUnitId,
        bool tileReachable);
}

public static class Game2DUnitStatus
{
    public static Dictionary<string, string> FromCombatants(
        IReadOnlyDictionary<string, LoopCombatant>? combatants);
}

public static class RendererSeed
{
    public static int ResolveGame2D(int seedOverride, string? seedArg, long unixSeconds);
    public static int ResolveShell(string? seedArg, int? forcedSeed, long unixSeconds);
}

public static class ExploreWalk
{
    public const float TilesPerSecond = 6f;
    public static ExploreWalkTickResult Tick(
        IReadOnlyList<(int X, int Y)> path,
        int walkStep,
        float walkT,
        float delta,
        bool hasQueuedPick);
    public static ExploreWalkPose Interpolate(
        (int X, int Y) from, (int X, int Y) to, float walkT);
}

public static class ArrivalBanner
{
    public static bool IsSaveConfirmation(string message);
    public static (string Key, string Text)? Text(HubView? hub, CaseView? caseView);
    public static string SceneId(HubView? hub, CaseView? caseView);
}

public static class ExploreLabelText
{
    public static string Concise(string label);
}

public static class Game2DConfrontation
{
    public static bool CanFieldAcolyte(RetinueParty? party);
    public static string Label(RetinueParty? party);
}
```

**Preconditions.** `Decide` treats `transitionVisible` true as `Ignore`. `FromCombatants(null)` returns empty. `Resolve*` applies INV-06/07. `Tick` requires `path.Count >= 2` when walking; otherwise returns Finished false and Stepped false. `Interpolate` clamps `walkT` to `[0,1]`. `Concise` never returns null.

**Postconditions.** Decisions match §8 tables. `FromCombatants` matches INV-20. `Interpolate` matches `ApplyWalkVisual`.

**Errors.** None of these helpers throw for ordinary game values. `Tick` may throw if `path` is null.

Godot nodes must call these helpers after the split so tests and the live front end share one implementation. Until a helper exists, the Godot method is the source of truth and the helper must be a byte-for-byte port of that method.

### 5.7 Calls Renderer makes (not Renderer API)

Renderer calls Session, Grid, Hud, Input as listed in §1.5. It must not add new Session methods. It must not call Combat/`TacticalLoop` except the current `BattleTargetClick.ShouldAttack` and `GameShell.Encounter` reads (§10).

---

## 6. File plan

Hard ceiling 400 physical lines. Estimates are post-split `wc -l` targets. Scenes and project files are exempt from the ceiling.

Blueprint §11.13 names are kept. Extra files are required because several current files remain over 400 after only the blueprint splits (`Game2D.cs` 523, `Game2DScreens.cs` 453, `ShellScreens` remainder, `ExplorationBoard2D` types). Extra files stay Renderer-owned.

### 6.1 Project and scenes (paths unchanged)

| After | Responsibility | Est. lines | From |
|---|---|---:|---|
| `godot/project.godot` | engine config, main scene Game2D | 28 | same |
| `godot/VesperInquest.csproj` | Godot SDK project, Core reference, FuzzSupport link | 23 | same |
| `godot/nuget.config` | local-feed then nuget.org | 22 | same |
| `godot/Game2D.tscn` | root Node2D + Game2D script | 6 | same; update script path |
| `godot/Shell.tscn` | root Control + Shell script | 12 | same; update script path |

### 6.2 Game2D lifecycle and overlay

| After | Responsibility | Est. lines | From |
|---|---|---:|---|
| `godot/Scripts/Renderer/Game2D.cs` | fields, public harness properties, `_Ready`/`_ExitTree`/`_Process`/`_Input`, seed, child construction, `Render` dispatch | 320 | `Game2D.cs` |
| `godot/Scripts/Renderer/Game2DOverlay.cs` | `BuildOverlay`, `LayoutOverlay`, `PinFooter`, `MapClickBlocked`, `FirstBlockingFullRect`, pointer world, Escape stack, arrival dismiss | 220 | `Game2D.cs` |
| `godot/Scripts/Renderer/Game2DCombat.cs` | hotbar, tile click, intro modal, `RenderBattle`, `UnitStatus` call | 250 | `Game2DCombat.cs` |
| `godot/Scripts/Renderer/Game2DExploration.cs` | `RenderExploration`, room resolve, HUD chrome bind, journal/conversation/menu | 280 | `Game2DExploration.cs` |
| `godot/Scripts/Renderer/Game2DExploreHud.cs` | `FillExplorationHud`, outcome drawer, arrival banner paint | 260 | `Game2DExploration.cs` |
| `godot/Scripts/Renderer/Game2DExploreWalk.cs` | `SyncExploreActors`, `BeginWalk`, `TickExploreWalk`, `ApplyWalkVisual`, notice tick | 200 | `Game2DExploration.cs` |
| `godot/Scripts/Renderer/Game2DExplorePick.cs` | pick guards, `HandleExplorePick`, `ActionsForPick`, popup, safehouse actions | 280 | `Game2DExploration.cs` |
| `godot/Scripts/Renderer/Game2DScreens.cs` | title, load, save, hub station body, loadout, XP, requisition, epilogue, sparks, dead `RenderCase` | 340 | `Game2DScreens.cs` |
| `godot/Scripts/Renderer/Game2DScreenChargen.cs` | `RenderCharGen` | 160 | `Game2DScreens.cs` |

`Game2DWidgets.cs` stays Hud-owned at its current path until Hud moves it; Game2D partial methods `FindDataDir`, `MakeLabel`, `MakeButton`, `ChoiceButtonLabel`, `ClearBox`, `RenderInto`, `AddOptions`, `CharLabel`, `StyleField` remain callable.

### 6.3 Boards, tokens, props

| After | Responsibility | Est. lines | From |
|---|---|---:|---|
| `godot/Scripts/Renderer/TacticalBoard2D.cs` | tactical floor, hover, pick, token/prop rebuild, lantern wash | 180 | same |
| `godot/Scripts/Renderer/ExplorationBoard2D.cs` | room bind, hover, pick, input, token/prop rebuild, floor draw | 280 | `ExplorationBoard2D.cs` |
| `godot/Scripts/Renderer/ExplorationBoardDraw.cs` | label-plate compute, drawer lift, `Concise` call, debug lists | 280 | `ExplorationBoard2D.cs` |
| `godot/Scripts/Renderer/ExplorationLabelLayer.cs` | `DrawnExitLabel`, `LabelPlateSpec`, `ExplorationLabelLayer` paint | 80 | `ExplorationBoard2D.cs` |
| `godot/Scripts/Renderer/UnitToken2D.cs` | combat token draw | 80 | same |
| `godot/Scripts/Renderer/ExplorationToken2D.cs` | explore token draw | 80 | same |
| `godot/Scripts/Renderer/IsoProp2D.cs` | wall/cover prism | 40 | same |

### 6.4 Text shell

| After | Responsibility | Est. lines | From |
|---|---|---:|---|
| `godot/Scripts/Renderer/Shell.cs` | `_Ready`, seed, `FindDataDir`, chrome, `Render` dispatch, widget factories | 280 | `Shell.cs` |
| `godot/Scripts/Renderer/ShellBattle.cs` | text grid, reactions, roster, log, `InvokeBattleAction` | 220 | `Shell.cs` |
| `godot/Scripts/Renderer/ShellScreens.cs` | title, load, save, case, loadout, XP, requisition, epilogue, sparks | 320 | `Shell.cs` |
| `godot/Scripts/Renderer/ShellScreenHub.cs` | `RenderHub` | 180 | `Shell.cs` |
| `godot/Scripts/Renderer/ShellScreenChargen.cs` | `RenderCharGen` | 160 | `Shell.cs` |

### 6.5 Godot-free helpers

| After | Responsibility | Est. lines | From |
|---|---|---:|---|
| `godot/Scripts/Renderer/Game2DBoardClick.cs` | pure battle tile decision | 70 | `Game2DCombat.OnBoardTile` |
| `godot/Scripts/Renderer/Game2DUnitStatus.cs` | condition label map | 40 | `Game2DCombat.UnitStatus` |
| `godot/Scripts/Renderer/RendererSeed.cs` | seed resolution | 40 | both `_Ready` methods |
| `godot/Scripts/Renderer/ExploreWalk.cs` | tick + interpolate | 70 | `Game2DExploration` walk |
| `godot/Scripts/Renderer/ArrivalBanner.cs` | save-confirm, arrival text/scene id | 50 | `Game2DExploration` |
| `godot/Scripts/Renderer/ExploreLabelText.cs` | `Concise` | 50 | `ExplorationBoard2D.Concise` |
| `godot/Scripts/Renderer/Game2DConfrontation.cs` | `CanFieldAcolyte` / label | 30 | `Game2DCombat` |

**Counts.** 5 project/scene files + 31 `.cs` files = **36** Renderer files after the rewrite. Largest planned `.cs` file: `Game2DScreens.cs` at **~340** lines. Largest current file: `Shell.cs` at 818.

Old paths under `godot/Scripts/Game2D/` that Renderer owned are deleted after the move, except Hud/Input files that never belonged to Renderer. Facades at old paths are not required: Godot binds by `.tscn` script path, which Renderer updates.

---

## 7. Determinism

Renderer touches **no** named RNG stream. It never calls `RandInt`, `RollD100`, `Next`, or LCG helpers.

Draw order to preserve: none inside Renderer.

Indirect effects that must stay identical so Session/Combat draw the same sequence:

1. Game2D and Shell pass the same resolved seed into `new GameShell(...)`.
2. Game2D `_Process` and both `RenderBattle` methods call `StepAiUntilPlayer` under the same guards and the same 32-step cap, so AI actions consume Encounter draws in the same order.
3. Game2D Focus Power / `UsePower` / attacks are invoked only through Session, which owns Shell vs Encounter streams.
4. Unseeded boot still uses `Time.GetUnixTimeFromSystem()` when seed resolves to 0. Tests that need determinism set `SeedOverride` or `--seed=` / `ForcedSeed`.

Walk interpolation uses frame `delta`, not RNG. Headless tests that assert walk completion wait on `ExploreWalking`, not on a fixed frame count alone (Harness already does this).

---

## 8. Behaviour preservation

The port is a move. The following current behaviours stay byte-identical, including bugs.

### 8.1 Known bugs in this subsystem (blueprint §12) — do not fix

| Id | Behaviour | Evidence |
|---|---|---|
| B14 | Wipe recovery is Hub-gated on leave-battle; Game2D confrontation label becomes `"Retinue down: recover at the Safe House"` when no fieldable acolyte remains | `BattleController.cs:1041-1042` (Combat); Game2D presentation `Game2DCombat.cs:55-56` |
| B29 | Shell battle actions omit `use_power`; Game2D exposes Focus Power | `Shell.cs:720-735`; `Game2DCombat.cs:93-107` |
| B31 | Game2D vs Shell tile clicks differ | `Game2DCombat.cs:124-154`; `Shell.cs:515-523` |
| B32 | Dead `RenderCase` never called | `Game2DScreens.cs:282`; `Game2D.cs:407-422` |
| B41 | Game2D `_Process` AI step plus RenderBattle guard of 32 | `Game2D.cs:218-224`; `Game2DCombat.cs:223-228` (Shell also guards 32 at `Shell.cs:477-483`) |
| B42 | Battle intro modal: tile clicks no-op while transition visible | `Game2DCombat.cs:126` |
| B43 | Explore walk speed `delta * 6f` lives in Game2D | `Game2DExploration.cs:545` |
| B44 | `Game2DCombat.UnitStatus` hardcodes condition labels | `Game2DCombat.cs:14-29` |

B30 (hotbar hide burst/jam, Overwatch rename) lives in Hud `CombatHud2D.cs:445-449`. Renderer must keep calling `PressHotbar` with the ids Hud emits (`stance`, and Game2D also accepts `overwatch`).

### 8.2 Game2D vs Shell differences that must stay

| Topic | Game2D | Shell |
|---|---|---|
| Default scene | main | secondary |
| Battle presentation | isometric `TacticalBoard2D` | 30×30 text buttons |
| Battle title | Tactical Board | Tactical Grid |
| Tile click | interpret foe/reach/disengage | always `ClickTile` |
| `use_power` | Focus Power picker | omitted |
| Pending encounter CTA | `ConfrontationLabel` + field check | always enabled `"Enter the confrontation"` |
| Case UI | exploration room | text `RenderCase` |
| Hub UI | exploration Safe House + station panel | text hub |
| Sparks prompt | overlay layer 12 | appended labels/buttons |
| Title extra | Quit | muted secondary-shell line |
| Seed | `SeedOverride` then args | args then `ForcedSeed` |
| AI during battle | `_Process` auto-step | auto-step in `RenderBattle`; also a manual enemy-turn button when still AI-active |
| Leave battle | HUD `LeavePressed` | button when `Status != "active"` |
| Attack hotbar target | selected if attackable, else first attackable, else `Attack()` | `LivingSelectedTarget()` or null |
| Burst target | `SelectedTargetId` | `LivingSelectedTarget()` |
| CharGen Back/Continue | pinned footer | in body |
| Save/Load Back | pinned footer | in body |
| Hub Lantern-Sparks spelling | non-breaking hyphen on station resource line | plain `ResourceLine` |

### 8.3 Game2D lifecycle and render (must keep)

- `_Ready` order: migrate saves, resolve seed, find data, `IsoRoomCatalog.Load`, construct shell, background layer −1, tactical board, explore board, camera, combat HUD, explore HUD, overlay, viewport resize hook, `Render` (`Game2D.cs:107-167`).
- Child names: `TacticalBoard2D`, `ExplorationBoard2D`, `IsoCamera2D`, `CombatHud2D`, `ExplorationHud2D`, `NarrativeOverlay`.
- Event wiring as `Game2D.cs:136-162`.
- `Render` clears footer and body, writes `LastError`, sets status title, toggles visibility, handles battle serial, then either `RenderBattle` or screen switch / exploration / sparks (`Game2D.cs:326-426`).
- Scroll resets when screen changes or chargen step changes.
- `_Process` battle hover uses `PointerWorld` + `TryPick`; explore hover uses `Pick` and `SetHoverPick` (`Game2D.cs:183-217`).
- `_Input` records mouse position for `PointerWorld`; fallback is viewport mouse (`Game2D.cs:456-468`).
- Overlay fill colour Iron; root margins 16/12/−16/−4; separation 8.

### 8.4 Combat presentation (must keep)

- `AttackTarget` / `CanFieldAcolyte` / `ConfrontationLabel` as written.
- `PressHotbar` switch including default prefix handling.
- `ShowCombatTransition` builds callsigns `YOU` / index, uses outcome narrative or prose, appends recover sentence when nobody can field, legend `"Half cover · Full cover · Wall · Open ground"`.
- `MaybeShowBattleIntro` default intro `"The retinue takes the grid."`; empty legend fallback `"Half cover · Full cover · Wall"`.
- `RenderBattle` builds `IsoBoardView.FromBattle` with reachable tiles, attackable ids, unit ammo, hover; binds board and HUD; sets camera board size.
- Battle hover change re-renders battle and maybe intro (`Game2D.cs:190-196`).

### 8.5 Exploration (must keep)

- Safe House vs case room resolve, including the fallback Safe House view when case state is missing (`Game2DExploration.cs:14-49`).
- Continue choice injection.
- HUD status strings: hub `ResourceLine` plus optional `LastError`; case `"Discretion {n}  ·  Lantern-Sparks {n}"`.
- Journal, conversation (including synthetic `"Finish speaking / Step back"` → `dialogue:close`), outcome drawer, menu contents (`FillMenu`).
- Outcome title `"Case ending"` vs `"What unfolded"`.
- Popup dismiss-on-second-click (`OnExplorePick` when popup visible).
- `ClickExploreTile` synthesizes a pick without upright hit flags.
- Walk queue, pending interact, unreachable notice `"Can't reach that."` via Grid decider.
- Safehouse actions `loadout`, `spend_xp`, `save`, `leave`, `downtime`.
- Bren name match `"Acolyte Bren"` ordinal ignore case.
- NPC speak match: choice label contains interactable/actor name, or `dialogue:open:` prefix / `dialogue:open:` + actor name.
- `ApplyWalkVisual` linear lerp.
- Arrival revision reset, sticky banner, save-confirmation exception, dialogue/confrontation temporary hide.

### 8.6 Overlay screens (must keep)

All player-facing strings in `Game2DScreens.cs` and `Shell.cs` stay exact, including:

- Title buttons and briefing bind.
- Chargen steps 0–8, characteristic ids `mel, mrk, str, tgh, agil, int, per, wp, prs`, point-buy clamps `spent > 0` and `spent < 15 && remaining > 0`, Continue enabled when `CanAdvance || Step == 6`.
- CharGen finish enabled when `CanFinish || Recruits.Count == 0`.
- Default retinue note `"The Magister may assign other acolytes to your retinue as deemed necessary."`
- Hub downtime default action `recuperate`; `cultivate_contacts` faction row; assign only when member selected and action is not contacts (contacts assign on faction click).
- Loadout / XP / requisition / epilogue button labels.
- Sparks copy: `"{Name} is dying."` / `"A Lantern-Spark can pull them back. Burning one spends it."` / `"Burn a Lantern-Spark"` / `"Accept the death"`.
- Dead Game2D `RenderCase` body stays in the binary even though uncalled.

### 8.7 Boards and tokens (must keep)

- Tactical floor colours, checker `(x+y)&1`, difficult/hazard/impassable fills, cover fill Ember, reach/attack/hover overlays, cover marks `▣` / `▢`.
- Lantern wash circle radius 220 at board centre, colour `"e0a02022"`.
- Y-sort on props+tokens; board itself not Y-sorted.
- Token palettes, downed recolour, active ring 18 / attackable ring 21, wound bar, callsign, `"DOWN"`.
- Explore floor palettes by `_view.Floor` (`dock`, `timber`, `chapel`, `vault`, `ash`, default stone).
- Hover highlights background tile only when the pick is not a person.
- NPC colours from `IsoRoomCatalog.NpcBodyColor` / `NpcTrimColor`; retinue body `RetinueBodyColorHex`.
- Label wrap max widths 200 (exit) and 240 (hover); plate padding +12 / +8; hover plate shifts; drawer avoid; border width at least one screen pixel.
- `Concise` travel-tag strip.

### 8.8 Text-shell battle (must keep)

- AI guard 32.
- Status banner colour Gold on victory else Danger.
- Grid columns `Max(1, Width)`.
- Tile glyph: unit label or terrain glyph `# , H c ! ·`.
- Ally/foe/cover/open fills; amber border when active or target; gold when reachable.
- Action rows split `Take(4)` / `Skip(4)`.
- Disabled action reasons listed.
- Reaction buttons Dodge / Parry / Take the Hit.
- Combat log first 10 lines.
- `LivingSelectedTarget` requires selected id, foe, alive.

### 8.9 Project files (must keep)

- Main scene Game2D; Shell secondary.
- Stretch and viewport as INV-04.
- nuget local-feed for `Godot*` packages.
- csproj Core reference and FuzzSupport link.

### 8.10 Forbidden “cleanups”

Do not call `RenderCase`. Do not add `use_power` to Shell. Do not unify tile clicks. Do not move walk speed into Grid. Do not drive `UnitStatus` from `conditions.json`. Do not remove the 32-step AI guard. Do not make `_Process` skip AI stepping. Do not refresh golden. Do not fix B14 presentation.

---

## 9. Test hooks

### 9.1 Seams

1. **Godot-free helpers in §5.6.** Headless tests compile-link those files (no Godot). They lock click decisions, unit status strings, seed resolution, walk tick/lerp, arrival text, `Concise`, confrontation label.
2. **`GameShell` injection.** Game2D already exposes `Shell`. Suites set `SeedOverride` before `_Ready`. Shell suites set `ForcedSeed`.
3. **Public harness properties** on Game2D (§5.1) and debug lists on `ExplorationBoard2D` (`DrawnExitLabels`, `DrawnLabelPlates`, `TokenViewportRects`, `HoverPick`).
4. **Synthetic clicks.** `ClickBoardTile`, `ClickExploreTile`, `ClickExploreWorld`, `PressHotbar`, `ClickTarget`, `ResolveBoardReaction`, `Refresh` drive the same paths as mouse/HUD without OS input.
5. **`MapClickBlocked` / `FirstBlockingFullRect`.** Full-rect Stop detection stays on Game2D until Input `FocusRouter` exists; after Input extraction, Game2D fills `FocusSnapshot` and the boolean result must match INV-50.
6. **Board pick.** `TacticalBoard2D.TryPick` / `ExplorationBoard2D.Pick` stay callable with a world `Vector2`. After Input extraction, the same world point through `IsoPicker` must match.
7. **Fakes.** A headless test can feed `Game2DBoardClick.Decide` without a board. A fake `IsoBoardView` / `IsoRoomView` can Bind once Godot is present; headless tests should not construct Godot nodes.
8. **Clock.** Walk tests inject `delta`. Notice timeout uses `Time.GetTicksMsec`; headless helper tests do not cover the 1600 ms Godot clock. Godot suites cover notice lifetime.

Core tests must not load the Godot assembly. Harness owns Godot suites and any new headless helper tests.

### 9.2 Key behaviours QA should lock

1. Seed resolution tables for Game2D and Shell, including 0 → 1.
2. Game2D vs Shell battle action lists (B29).
3. Game2D tile-click decision table vs Shell always-`ClickTile` (B31).
4. Transition-visible click no-op (B42), including second battle intro on the same map.
5. `_Process` AI step and 32-guard (B41).
6. Walk speed 6 tiles/s, queue-on-walk, pending interact popup (B43).
7. `UnitStatus` strings and join order (B44).
8. Dead `RenderCase` uncalled; Case screen shows exploration (B32).
9. Confrontation label when no fieldable acolyte (B14 presentation).
10. Dialogue blocks explore picks.
11. Arrival banner sticky rules, save confirmation, revision reset on load.
12. Continue injection when case choices are empty and no pending encounter.
13. Explore pick order still Grid’s; Game2D `ClickExploreWorld` uses `PickExplore`.
14. Label plates: exit hover suppresses duplicate hover plate; `Concise` travel tags; drawer avoid.
15. `MapClickBlocked` false on a fresh Case/Hub explore frame.
16. Sparks prompt raises overlay to layer 12 and blocks the map.
17. Public harness properties match HUD/board visibility after `Refresh`.
18. Token/prop counts after Bind equal units/actors and cover tiles.
19. Shell battle tile exception text lands on `_error`.
20. Golden transcript unchanged (Playtester does not use Renderer; this is a non-regression gate).
21. Godot Emberreach + Game2D playthroughs and real-input suite stay green.
22. No Renderer file over 400 lines; Core still has no Godot reference.

### 9.3 Suggested headless cases (for the test-writing agent)

- `Game2DBoardClick.Decide(transitionVisible: true, …)` → `Ignore`.
- Foe tile, active player turn, no pending → `SelectFoe`.
- Reachable empty tile, pending `disengage` → `Disengage`.
- Pending `attack`, non-foe tile → `IgnorePendingAttack`.
- Reachable tile, no pending → `Move`.
- Unreachable tile, pending `""` → `FallbackClickTile`.
- Unreachable tile, pending `half_move` → `Ignore`.
- `Game2DUnitStatus` for stunned+bleeding+jammed → `"Stunned, Blood Loss, Jammed"`.
- `Wounds <= 0` without `downed` still adds `Downed`.
- `RendererSeed.ResolveGame2D(0, "42", _)` → 42; `(0, null, 0)` → 1.
- `ExploreWalk.Tick` with `delta = 1/6` advances one tile at `TilesPerSecond = 6`.
- `ExploreLabelText.Concise("[Travel → Dock] Leave")` → `"Leave"`.
- `ArrivalBanner.IsSaveConfirmation("Saved slot slot_1")` true; `"Saved"` false.

Godot suites keep using the live nodes for camera, HUD click-through, and pixel checks.

---

## 10. Open boundary questions

The blueprint boundary is followed. These points are ambiguous or slightly wrong for Renderer. Each records the least-invasive assumption used in this spec. The boundary is not silently changed.

**Q1. `Renderer → Catalog` vs May-depend-on list.** §2.12 lists Session, Input, Hud, Grid. §3 also lists Catalog. Game2D loads iso rooms today. **Assumption:** Renderer may call the public iso-room load facade (`IsoRoomCatalog.Load` / later `CatalogSet.IsoRooms`) and may read Catalog contracts. It does not parse JSON itself.

**Q2. Calls into Combat / Persistence / Entities types.** Game2D reads `GameShell.Encounter.Combatants` and `LoopCombatant` fields (`Game2DCombat.cs:17-28`), calls `BattleTargetClick.ShouldAttack` (`:39`), reads `PartyMember` / `MemberSnapshot` (`:52-53`), and both front ends call `LegacySaveDirectoryMigration.Migrate`. Those types are Combat, Entities, and Persistence. **Ruling (Stage 3R Renderer Q2):** keep the current public Core calls. Snapshot and view types are Catalog contracts. `BattleTargetClick` stays Combat. `LegacySaveDirectoryMigration.Migrate` stays callable (EX-22). Do not add new Core calls. Do not move `BattleTargetClick` into Renderer.

**Q3. `Game2DWidgets.cs` is a `Game2D` partial but Hud-owned.** FindDataDir, button factories, and chargen helpers live there. **Assumption:** Hud keeps that file. Renderer Game2D partials keep calling those methods. Renderer extraction must not edit `Game2DWidgets.cs`. Hud extraction must not change helper behaviour.

**Q4. Input picker vs current AffineInverse.** Blueprint §8 says Renderer translates Godot events into Input calls. Today boards and `PointerWorld` invert the canvas transform themselves (`TacticalBoard2D.cs:57-61`, `Game2D.cs:464-468`). Input Core types do not exist yet. **Assumption:** after Input step 11, Renderer adapters call `IsoPicker` / `FocusRouter` but pick results stay identical to today’s `TryScreenToTile` / `PickExplore`. If Input is not extracted, keep the AffineInverse path. Do not change stretch, zoom clamps, or pick order.

**Q5. `FirstBlockingFullRect` lives in Game2D, while Input owns focus routing.** **Assumption:** keep the Game2D implementation and public harness methods until Input’s `FocusRouter` reproduces INV-50 exactly; then Game2D may delegate, still exposing the same public methods.

**Q6. Camera `Enabled` and `MakeCurrent`.** Input owns `IsoCamera2D`. Game2D sets `Enabled` and calls `MakeCurrent`. **Assumption:** those remain Input public members; Renderer keeps calling them.

**Q7. Extra files beyond §11.13.** The blueprint list cannot bring `Game2D.cs` (523), `Game2DScreens.cs` (453), remaining Shell screens, or explore HUD fill under 400. **Assumption:** add the extra Renderer files in §6. They are splits, not new behaviour.

**Q8. Godot-free helpers live in the Godot project.** Headless C# tests do not reference Godot. **Assumption:** helpers are BCL-only files under `godot/Scripts/Renderer/`; Harness may compile-link them. They are not moved into Core (Core must not depend on Renderer; Renderer folder is Godot-side).

**Q9. `IsoRoomCatalog.Load` ownership.** Grid owns view/pick; Catalog owns JSON load. Game2D caches the `JsonElement`. **Assumption:** Renderer keeps caching the element returned by the public load API.

**Q10. Exploration mutates `IsoRoomView` actor coordinates.** That writes Grid DTO fields. **Assumption:** keep the mutation in `SyncExploreActors`. Do not add a Session walk model during the port.

**Q11. Shell `_loadSlot` is unused.** **Assumption:** keep the field so the split does not “clean up” dead state.

**Q12. Migration order.** Blueprint step 12 is Renderer, after Hud and Input. **Assumption:** Renderer extraction starts only when Hud/Input public surfaces exist at the paths those steps publish. Until then, current type names (`CombatHud2D`, `IsoCamera2D`, …) remain the compile surface.

No other boundary change is assumed. Renderer still does not own rules, HUD chrome, camera math, or tests.

---

## 11. Implementation checklist (for the later extract agent)

1. Create `godot/Scripts/Renderer/` and move/split files per §6. Update `.tscn` script paths.
2. Leave every Renderer `.cs` ≤ 400 lines.
3. Keep global namespace and public member names in §5.
4. Introduce §5.6 helpers as ports of the current methods; Godot nodes call them.
5. Do not edit Hud, Input, Session, Harness, or Core files. If a Hud partial must move, stop: Hud owns it.
6. Run C# suite, `--check-golden`, Playtester fuzz CI settings, Godot playthroughs, real-input. Do not `--write-golden`.
7. Preserve every row in §8.

This Stage 3 document is the only file this architect adds.
