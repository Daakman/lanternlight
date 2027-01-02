# Stage 3 — Hud subsystem spec

> **Stage 3R.** This spec is amended by `docs/refactor/stage3-reconciliation.md`. Where this file and that reconciliation disagree, the reconciliation wins. Invariant ids are unchanged. Amended invariants are marked `(amended)`.

Doc-only design for the Hud port. **Zero behaviour change.** This file is the implementation and test contract for Hud. A later agent implements from this spec; a third agent writes tests from this spec. Neither needs the author's reasoning.

**Inputs.** Stage 2 blueprint `docs/refactor/stage2-blueprint.md` on `cursor/refactor-stage2-blueprint-cee8` (PR #27). Hud-owned sources listed in blueprint §10. Catalog view DTOs and Grid projection/actor types that those sources already read.

**Citations.** `path:line` against the game tree on this branch (same code as `61f7c47`).

**Language.** Strict C#. Nullable enabled. 0 warnings. Core never references Godot. Game terms only: retinue, Lantern-Sparks, Overwatch, Focus Power, Volley, Sweep. No licensed tabletop product names.

---

## 1. Responsibility and boundary

### 1.1 Responsibility (blueprint §2.10)

Hud owns **HUD layout and text geometry**.

- Core: Godot-free measurement, placement, ammo-pip layout, combat-board view-model projection, hotbar filter/rename, and text-fit.
- Godot: chrome nodes that draw combat and exploration HUD, buttons, and labels.

Hud does **not** own rules, encounter state, screen transitions, tile picking, camera clamp, isometric board drawing, token drawing, or session orchestration.

### 1.2 Boundary as the blueprint draws it

**Owns (blueprint §10 Hud):**

| Current path | Lines |
|---|---:|
| `godot/Scripts/Game2D/ButtonStyles.cs` | 62 |
| `godot/Scripts/Game2D/CombatHud2D.cs` | 505 |
| `godot/Scripts/Game2D/ExplorationHud2D.cs` | 436 |
| `godot/Scripts/Game2D/Game2DWidgets.cs` | 111 |
| `src/VesperInquest.Core/AmmoDisplayLayout.cs` | 76 |
| `src/VesperInquest.Core/IsoBoardView.cs` | 137 |
| `src/VesperInquest.Core/IsoLabelLayout.cs` | 166 |

**May depend on.** Catalog (view DTOs and snapshot contracts). Grid (projection for label rects: `IsoMath.TileToScreen`, `IsoMath.BoardBounds`, `IsoMath.DrawOrder`, `IsoMath.Depth`). Godot Hud files may use Godot types. Core Hud files must not.

**Must not depend on.** Session, Input, Renderer, Combat behaviour, Campaign, Persistence, Harness, Godot (from Core).

**Must not be depended on by.** Session. Catalog. Grid. Combat.

**Consumers (they call Hud; Hud does not call them):** Renderer (`Game2D*`, `ExplorationBoard2D`, `UnitToken2D`, `TacticalBoard2D`, `Shell.cs`), Input (hit rects / text plates, after Input exists), Harness (tests and Godot suites).

**Cycle break (blueprint §3).** Hud reads `BattleView`, `ShellTile`, `ShellRosterRow`, `ShellBattleAction`, `ShellCaseChoice`, `ShellOption` from Catalog contracts. Session still **builds** those views. Hud never constructs `GameShell` and never calls Session methods.

**Godot namespace.** Godot node scripts stay in the **global** namespace (blueprint §4). Changing that would break `.tscn` bindings and is not required.

**Migration.** Blueprint step 10. After step 9, Hud files are disjoint from Session. Hud extraction must leave every owned `.cs` file at ≤ 400 physical lines.

### 1.3 What Hud reads from dependencies (public surface only)

Hud **reads** these Catalog contract fields. It does not mutate them except where noted under ownership.

`BattleView`: `MapId`, `MapName`, `Width`, `Height`, `Status`, `CurrentUnitId`, `PlayerTurn`, `PendingReaction`, `HalfActionsLeft`, `Intro`, `Objective`, `StatusBanner`, `TurnOrderStrip`, `TurnPrompt`, `LeaveLabel`, `Legend`, `Tiles`, `Roster`, `CombatLogHeader`, `CombatLog`, `ReactionAvailable`, `ActionBudget`, `ReactionPrompt`, `CanDodge`, `CanParry`, `LoadoutSummary`, `Actions`.

`ShellTile`: `X`, `Y`, `Terrain`, `UnitId`, `Callsign`, `UnitName`, `Wounds`, `MaxWounds`, `CoverKind`, `Reachable`, `Active`, `IsAlly`, `IsFoe`.

`ShellRosterRow`: `UnitId`, `Callsign`, `Name`, `Wounds`, `MaxWounds`, `Ammo`, `Alive`, `IsFoe`, `IsTarget`, `Active`.

`ShellBattleAction`: `Id`, `Label`, `Cost`, `Enabled`, `Reason`.

`ShellCaseChoice`: `Label`, `Requirement`, `NeedsTest`, `IsReroll`.

`ShellOption`: `Id`, `Label`, `Detail`.

Grid types Hud reads: `IsoRoomActor` (`X`, `Y`, `Name`, `Callsign`); `IsoMath.Point`; `IsoMath.TileToScreen`; `IsoMath.BoardBounds`; `IsoMath.DrawOrder`; `IsoMath.Depth`.

Hud does **not** call `TacticalGrid`, `IsoRoomCatalog.PickExplore`, `ExplorePickDecider`, or any Combat/Session method.

### 1.4 Open boundary questions

The blueprint is followed as written. Ambiguities and the least invasive assumption used in this spec:

| Id | Issue | Least invasive assumption |
|---|---|---|
| Hud-BQ-01 | Blueprint §2.10 names `IsoBoardViewModel`; current type is `IsoBoardView`. | Keep the type name `IsoBoardView`. `FromBattle` keeps its current signature. A later rename is out of scope for the port. |
| Hud-BQ-02 | Blueprint §2.10 `FromBattle(BattleView view, /* current args */)` omits the four optional arguments. | Keep the current five-parameter signature in §5. |
| Hud-BQ-03 | `BattleView` and sibling DTOs live today in `src/VesperInquest.Core/Shell/GameShellViews.cs` (Session). Blueprint §3 moves them to Catalog contracts. Hud must not depend on Session. | Stage 3R: Catalog step 1 moves the types to contracts. Hud keeps reading those type names in namespace `VesperInquest.Core`. Hud does not edit Session or Catalog files. Hud still must not call `GameShell`. |
| Hud-BQ-04 | `IsoRoomActor` lives today in Grid file `IsoRoomLayout.cs`. Blueprint §2.4 does not list it on the Grid public interface, but `IsoLabelLayout` takes it. | Hud continues to take `IsoRoomActor` as a Grid/Catalog view DTO. Hud does not move or redesign `IsoRoomActor`. |
| Hud-BQ-05 | `Game2DWidgets.cs` is `partial class Game2D`. Renderer owns `Game2D.cs`. Blueprint assigns the widgets file to Hud. | Hud keeps a `partial class Game2D` file that still declares the current helper methods with the same signatures, so Renderer call sites compile without Renderer edits. Hud does not edit `Game2D.cs`. |
| Hud-BQ-06 | Blueprint §11.11 lists eight new Hud paths and omits moved homes for `ButtonStyles`, `Game2DWidgets`, `AmmoDisplayLayout`, `IsoBoardView`, `IsoLabelLayout`, and Core extracts of hotbar/chrome math. | Those current files move or split under Hud folders in §6. §11.11 paths are created as listed. Extra Hud files required to meet the 400-line ceiling are Hud-owned. |
| Hud-BQ-07 | `CombatHud2D.HotbarActions` is `private`. Blueprint §8 requires Godot-free Hud tests. B30 lives in that private method. | Extract the filter/rename to Core `CombatHotbar.Actions` with byte-identical results. Godot `CombatHud2D` calls it. Existing Godot suites keep reading `HotbarLabels()`. |
| Hud-BQ-08 | Blueprint `TextFit.Measure` has no wrap flag. Explore top-bar uses `AutowrapMode.Off`; ammo uses wrap with `MaxLinesVisible = 2`. | Add optional `bool wrap = true` as the last parameter. Default keeps the blueprint signature usable. `wrap: false` models clip-without-wrap. |
| Hud-BQ-09 | `CombatHud2D.BindExploration` is public and uncalled by current Game2D (Game2D uses `ExplorationHud2D`). | Keep the method and its current body. Do not delete unused public API during the port. |
| Hud-BQ-10 | Input (step 11) will fill `FocusSnapshot` from live Hud controls. Hud must not depend on Input. | Hud exposes current visibility / `MouseFilter` / rect properties. Input reads them. Hud does not reference Input types. |
| Hud-BQ-11 | Renderer `UnitToken2D` draws ammo using `AmmoDisplayLayout` constants. Renderer `ExplorationBoard2D` places exit plates with `IsoLabelLayout`. | Layout math stays in Hud. Drawing stays in Renderer. Hud does not take over `_Draw`. |
| Hud-BQ-12 | Combat HUD `CanvasLayer` never sets `Layer` (engine default **1**). Exploration HUD sets `Layer = 11` (`ExplorationHud2D.cs:65`). Blueprint §8.2 says combat HUD layer 0. | Stage 3R: Preserve current assignment: combat HUD leaves `Layer` unset (live default 1); exploration HUD sets 11. Do not correct combat HUD to 0. Input's router, not Hud, owns any later layer-table interpretation. |
| Hud-BQ-13 | `IsoBoardView.FromBattle` calls Grid `IsoMath.DrawOrder` / `Depth`. That is an allowed Hud → Grid edge. | Keep those calls. Do not copy projection math into Hud. |
| Hud-BQ-14 | `Game2DWidgets.FindDataDir` walks the filesystem and throws. That is not layout math. Blueprint still assigns the whole file to Hud. | Keep `FindDataDir` in the Hud-owned `Game2D` partial with the same candidate order and the same exception text. Do not move it to Catalog or Session during Hud extraction. |

Never silently change the boundary. If a later owner disagrees, they must update the blueprint; Hud extraction follows the assumptions above.

---

## 2. Data structures

All Core Hud types: namespace `VesperInquest.Core` during the port (facade-compatible). New files may also declare `VesperInquest.Core.Hud` if a facade keeps the old name in `VesperInquest.Core`. Godot types: global namespace.

Mutability rule: layout **outputs** that tests compare are immutable after construction, except `IsoBoardView` / `IsoBoardTile`, which stay mutable classes because current tests and Renderer assign their properties.

### 2.1 `IsoScreenRect` (immutable value)

```csharp
public readonly record struct IsoScreenRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public bool Intersects(IsoScreenRect other);
}
```

- Ownership: Hud. Callers receive copies.
- `Intersects`: `X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y`. Shared edges do **not** intersect (`IsoLabelLayout.cs:9-10`).

### 2.2 `AmmoPip` (immutable value)

```csharp
public readonly record struct AmmoPip(float X, float Y, bool Filled);
```

- `X` left edge, `Y` top edge, token-local pixels (`AmmoDisplayLayout.cs:3-6`).
- Ownership: Hud. Stored inside `AmmoDisplay.Pips`.

### 2.3 `AmmoDisplay` (immutable after `Layout` returns)

```csharp
public sealed class AmmoDisplay
{
    public required bool UseBarAndCount { get; init; }
    public required IReadOnlyList<AmmoPip> Pips { get; init; }
    public required string CountText { get; init; }
    public required float BarFillRatio { get; init; }
}
```

- Ownership: Hud creates; Renderer reads. Callers must not mutate `Pips`.
- When `UseBarAndCount` is false: `CountText == ""`, `BarFillRatio == 0f`.
- When `UseBarAndCount` is true: `Pips` is empty.

### 2.4 `IsoBoardTile` (mutable class, Hud-owned instance)

Fields, all get/set, defaults as today (`IsoBoardView.cs:3-31`):

| Field | Type | Default |
|---|---|---|
| `X`, `Y`, `Depth` | `int` | 0 |
| `Terrain` | `string` | `"open"` |
| `Impassable`, `HalfCover`, `FullCover`, `Difficult`, `Hazard` | `bool` | false |
| `Reachable`, `Attackable`, `Hover` | `bool` | false |
| `CoverLabel` | `string` | `"Open"` |
| `UnitId`, `Callsign`, `UnitName` | `string?` | null |
| `IsAlly`, `IsFoe`, `Active`, `Downed`, `Melee` | `bool` | false |
| `Wounds`, `MaxWounds`, `Ammo`, `Clip` | `int` | 0 |
| `HoverText` | `string` | `""` |

Ownership: created by `IsoBoardView.FromBattle`. Renderer (`TacticalBoard2D`, `UnitToken2D`) reads. Hud Godot chrome does not own tiles.

### 2.5 `IsoBoardView` (mutable class, Hud-owned instance)

| Field | Type | Default |
|---|---|---|
| `MapId`, `MapName`, `CurrentUnitId` | `string` | `""` |
| `Width`, `Height` | `int` | 0 |
| `Status` | `string` | `"active"` |
| `PlayerTurn`, `PendingReaction` | `bool` | false |
| `Tiles` | `List<IsoBoardTile>` | empty |
| `DrawOrder` | `List<(int X, int Y)>` | empty |

`TileAt(int x, int y)` returns the first tile with matching coordinates, or null.

Ownership: `FromBattle` allocates a new view. It copies scalar fields from `BattleView` and does not retain the `BattleView` reference.

### 2.6 Text measurement

```csharp
public interface ITextMeasurer
{
    float MeasureWidth(string text, int fontSize);
    float LineHeight(int fontSize);
}

public sealed class EstimateTextMeasurer : ITextMeasurer
{
    public float MeasureWidth(string text, int fontSize);
    public float LineHeight(int fontSize);
}

public readonly record struct TextFitResult(bool Fits, int VisibleLines, float UsedWidth, float UsedHeight);
```

- `EstimateTextMeasurer` is stateless and immutable.
- `MeasureWidth` equals `IsoLabelLayout.EstimateTextWidth`.
- `LineHeight(fontSize)` returns `IsoLabelLayout.LabelLineHeight` (`14f`) for every `fontSize`. Plate layout already uses that constant (`IsoLabelLayout.cs:22`).
- Tests may supply a fake `ITextMeasurer`. Fakes are Harness-owned.

### 2.7 Chrome layout values (Core, immutable)

These records exist so chrome geometry is testable without Godot. Godot nodes apply the numbers; they do not invent a second formula.

```csharp
public readonly record struct CombatChromeLayout(
    float LeftWidth,
    float RightWidth,
    float BottomHeight,
    float OverlayReserve,
    float BoardWidth,
    float TransitionHalfWidth,
    float TransitionHalfHeight,
    float TransitionCentreX,
    float HoverWidth,
    bool ExplorationChrome);

public readonly record struct ExploreNoticeBand(
    bool Visible,
    float Top,
    float Height,
    float RightInset,
    float JournalTop);

public readonly record struct ExplorePopupPlacement(
    float X, float Y, float Width, float Height);

public readonly record struct ExploreChromeLayout(
    float SidePanelWidth,
    float JournalTop,
    float JournalRightInset,
    float OutcomeHalfWidth,
    float MenuHeight,
    float MenuRight,
    ExploreNoticeBand Notice);
```

Ownership: Core Hud computes; Godot Hud applies. No Godot types in these records.

### 2.8 Godot chrome state (Hud-owned nodes)

`CombatHud2D` owns labels, panels, hotbars, reaction modal, transition modal, leave button, and flags `_explorationChrome`. Events: `ActionPressed`, `ReactionPressed`, `LeavePressed`, `TargetPressed`, `EnterCombatPressed`.

`ExplorationHud2D` owns top bar, notice, journal, corners, popup, conversation, outcome, station, menu, reroll button. Public body containers are the live Godot nodes Renderer fills. Events listed in §5.

`VesperButtonStyles` is stateless.

`Game2D` partial helpers own no extra Hud state; they use Game2D fields `_body` and `_error` that Renderer owns. Assumption Hud-BQ-05.

### 2.9 Catalog DTOs Hud constructs

`CombatHotbar.Actions` may allocate new `ShellBattleAction` instances for the synthetic `focus_power` row, the Overwatch stance row, and copied `end_sustain:` rows. Those instances are Hud outputs. Input lists on `BattleView` are not mutated.

---

## 3. State machines

Hud Core layout functions are pure: no state machine.

### 3.1 Combat HUD (`CombatHud2D`)

```mermaid
stateDiagram-v2
    [*] --> Unready
    Unready --> CombatIdle: _Ready
    CombatIdle --> CombatBound: Bind
    CombatIdle --> ExploreChrome: BindExploration / SetExplorationChrome(true)
    CombatIdle --> Transition: ShowTransition
    CombatBound --> CombatBound: Bind
    CombatBound --> Transition: ShowTransition
    CombatBound --> Reaction: Bind with PendingReaction
    CombatBound --> PowerPicker: ShowPowerPicker(non-empty)
    CombatBound --> BattleResult: Bind with Status != active
    CombatBound --> ExploreChrome: BindExploration / SetExplorationChrome(true)
    Reaction --> CombatBound: Bind with PendingReaction false
    PowerPicker --> CombatBound: ShowPowerPicker(empty) after Bind
    Transition --> CombatBound: HideTransition then Bind
    Transition --> ExploreChrome: BindExploration
    BattleResult --> CombatIdle: ClearBattleResult
    ExploreChrome --> CombatBound: Bind
    ExploreChrome --> Transition: ShowTransition
    CombatIdle --> [*]: _ExitTree
    CombatBound --> [*]: _ExitTree
    Transition --> [*]: _ExitTree
```

| State | Entry | Visible chrome | Pointer | Exit events |
|---|---|---|---|---|
| Unready | constructed | nodes null until `_Ready` | n/a | `_Ready` |
| CombatIdle | `_Ready`, chrome laid out, combat panels shown | left/right/bottom Stop | HUD eats panel clicks | `Bind`, `ShowTransition`, `BindExploration` |
| CombatBound | `Bind` | objective, turn, log, hotbar, roster; transition hidden | panels Stop; hover/banner Ignore | `Bind`, `ShowTransition`, reaction, picker, result |
| Reaction | `Bind` and `battle.PendingReaction` | centre modal Stop | modal Stop | next `Bind` without pending reaction; `ShowTransition` hides it |
| PowerPicker | `ShowPowerPicker` with count > 0 | `_hotbarB` replaced by Cast rows + Cancel | buttons Stop | empty picker list; next `Bind` rebuilds hotbar first |
| Transition | `ShowTransition` | modal Stop; hover hidden; intro hidden; reaction hidden | modal Stop | `HideTransition`, `Bind`, `BindExploration` |
| BattleResult | `Bind` and `Status != "active"` | leave button visible, Stop | leave Stop | `ClearBattleResult`; `BindExploration` |
| ExploreChrome | `SetExplorationChrome(true)` or `BindExploration` | left/right/bottom hidden and Ignore | panels Ignore | `Bind` forces chrome false |

Guards:

- `Bind` always calls `SetExplorationChrome(false)` and hides the transition (`CombatHud2D.cs:249-252`).
- `ShowTransition` does not require a prior `Bind`.
- `ShowPowerPicker` with `powers.Count == 0` returns after clearing the unused `_powerPicker` and does **not** rebuild `_hotbarB` (`CombatHud2D.cs:401-405`).
- Tile clicks while `TransitionVisible` are a Renderer/Input concern (B42). Hud only exposes `TransitionVisible`.

Terminal: `_ExitTree` unhooks `SizeChanged`. No other terminal state.

### 3.2 Exploration HUD (`ExplorationHud2D`)

```mermaid
stateDiagram-v2
    [*] --> Unready
    Unready --> Idle: _Ready then HideAllTransient
    Idle --> Journal: SetJournalVisible(true)
    Idle --> Conversation: SetConversationVisible(true)
    Idle --> Outcome: SetOutcomeVisible(true)
    Idle --> Station: SetStationVisible(true)
    Idle --> Menu: SetMenuVisible(true)
    Idle --> Popup: ShowPopup
    Idle --> Notice: ShowNotice
    Idle --> Reroll: SetRerollRecoverVisible(true)
    Journal --> Idle: SetJournalVisible(false) / HideAllTransient
    Conversation --> Idle: SetConversationVisible(false) / HideAllTransient
    Outcome --> Idle: SetOutcomeVisible(false) / HideAllTransient
    Station --> Idle: SetStationVisible(false) / HideAllTransient
    Menu --> Idle: SetMenuVisible(false) / HideAllTransient
    Popup --> Idle: HidePopup / DismissPopup
    Notice --> Idle: HideNotice
    Reroll --> Idle: SetRerollRecoverVisible(false) / HideAllTransient
    Idle --> [*]: _ExitTree
```

Panels are independent flags, not a single exclusive state. The diagram shows each flag. Several flags may be true together (journal + conversation + notice is allowed). `HideAllTransient` clears popup, journal, conversation, outcome, station, menu, and reroll. It does **not** hide the notice (`ExplorationHud2D.cs:273-282`).

| Flag | Visible MouseFilter | Notes |
|---|---|---|
| Root | Ignore always | board clicks pass through empty chrome |
| Journal, conversation, station, menu, popup | Stop when visible, Ignore when hidden | `SetPanel` |
| Outcome | **Ignore even when visible** | click-through preserved; buttons still handle themselves |
| Notice panel | Ignore always | Dismiss button keeps its own Stop |
| Reroll | Stop when visible, Ignore when hidden | |
| Top bar | Stop (MakePanel default) | |

`DismissPopup`: if popup hidden, no-op; else `HidePopup` then raise `PopupDismissed`.

Terminal: `_ExitTree` unhooks `SizeChanged`.

### 3.3 Hotbar presentation (pure)

Not a UI state machine. Input: `BattleView.Actions`. Output: ordered `ShellBattleAction` sequence. See §5 `CombatHotbar.Actions` and §8 B30.

---

## 4. Invariants

Tests cite these ids.

**Hud-INV-01.** No Core Hud file references GodotSharp, Godot nodes, or `godot/` assemblies.

**Hud-INV-02.** Hud Core and Hud Godot files do not call `GameShell` methods and do not construct `GameShell`.

**Hud-INV-03.** Hud draws no RNG. No Hud method takes `IRng` or reads a seed.

**Hud-INV-04.** `IsoLabelLayout.EstimateTextWidth(text, size) == Math.Max(24f, text.Length * size * 0.62f + 4f)` (`IsoLabelLayout.cs:25-26`).

**Hud-INV-05.** `EstimateTextMeasurer.MeasureWidth(text, fontSize)` equals `IsoLabelLayout.EstimateTextWidth(text, fontSize)` for every string and size.

**Hud-INV-06.** Token tag width is `Math.Max(24f, textWidth)`. Tag height is `size + 4f`. Tag origin is `(centre.X - width/2, centre.Y + baseline - size)` (`IsoLabelLayout.cs:28-34`).

**Hud-INV-07.** `TokenLabelRects` returns exactly two rects: callsign-or-name at size 10 / baseline −34, then `actor.Name` at size 9 / baseline 22. Empty callsign uses `actor.Name` for the first tag (`IsoLabelLayout.cs:36-44`).

**Hud-INV-08.** `TokenBodyRect` is `(centre.X - 18, centre.Y - 28, 36, 38)` (`IsoLabelLayout.cs:47-52`).

**Hud-INV-09.** `TokenAvoidRects` is body rect followed by the two label rects, in that order.

**Hud-INV-10.** `IsoScreenRect.Intersects` is false when rectangles only share an edge.

**Hud-INV-11.** Every `PlaceExitPlate` result is clamped to board bounds inset by 2 px, using `IsoMath.BoardBounds` (`IsoLabelLayout.cs:152-165`).

**Hud-INV-12.** `PlaceExitPlate` tries candidates in order: above (`centre.Y - 58 - plateHeight`), below (`centre.Y + 18`), left, right. First non-intersecting candidate wins (`IsoLabelLayout.cs:63-73`).

**Hud-INV-13.** If those four fail, it tries, for each avoid rect with width > 0 and height > 0: lifted (`blocker.Y - plateHeight - 6`), left of blocker, right of blocker (`IsoLabelLayout.cs:75-86`).

**Hud-INV-14.** If still blocked, it sweeps rings 1..8 with `step = plateHeight + 8`, `dy` in `{-step*ring, +step*ring}`, `dx` in `{0, -plateWidth-8, plateWidth+8, -plateWidth/2, plateWidth/2}` (`IsoLabelLayout.cs:93-103`).

**Hud-INV-15.** If the sweep finds nothing, it returns the first candidate (the lifted plate), even if that plate still intersects (`IsoLabelLayout.cs:105`).

**Hud-INV-16.** Zero-size avoid rects are ignored in the per-blocker pass (`Width > 0 && Height > 0`) but still participate in the first four-candidate intersection tests.

**Hud-INV-17.** `WrapLabel` splits on spaces with empty entries removed. A word wider than `maxWidth` is hard-broken by character. Returned list is never empty: if wrap produces nothing, the result is `[text]` (`IsoLabelLayout.cs:110-149`).

**Hud-INV-18.** Ammo constants stay: `MaxPipsPerRow=8`, `MaxPipRows=2`, `PipWidth=3`, `PipPitch=4`, `PipHeight=3`, `TopY=22`, `RowPitch=5`, `BarHalfWidth=14`, `BarHeight=4`.

**Hud-INV-19.** `AmmoDisplayLayout.Layout` clamps `capacity = Max(0, clip)` and `loaded = Clamp(ammo, 0, capacity)`.

**Hud-INV-20.** If `capacity > 16`, result uses bar and count: `Pips` empty, `CountText == $"{loaded}/{capacity}"`, `BarFillRatio == (capacity == 0 ? 0 : loaded / (float)capacity)`.

**Hud-INV-21.** If `capacity <= 16`, result uses pips: one pip per capacity slot, filled for `index < loaded`, rows of at most 8, each row centred by `startX = -((inRow - 1) * 4 + 3) * 0.5`. An 8-pip row starts at x = −15.5. `CountText` is `""`. `UseBarAndCount` is false.

**Hud-INV-22.** `Layout(0, 0)` returns no pips, `UseBarAndCount == false`, empty count (`AmmoDisplayLayoutTests` empty magazine).

**Hud-INV-23.** `IsoBoardView.CoverLabel`: `low_cover` → `"Half cover"`; `high_cover` → `"Full cover"`; `impassable` → `"Wall"`; `difficult` → `"Difficult ground"`; `hazard` → `"Hazard"`; else whitespace `coverKind` → `"Open"`; else `coverKind` (`IsoBoardView.cs:118-126`). Terrain wins over `coverKind`.

**Hud-INV-24.** `FromBattle` marks `Downed` when `UnitId is not null && Wounds <= 0`.

**Hud-INV-25.** `FromBattle` ammo: if `tile.UnitId` is null, or `ammo` is null, or the id is missing, the tile gets `Ammo=0`, `Clip=0`, `Melee=true`.

**Hud-INV-26.** `FromBattle` reachable: null `reachable` copies `battle.Tiles` where `Reachable`; otherwise uses the provided set.

**Hud-INV-27.** `FromBattle` attackable: null `attackableIds` means **no** tile is attackable. It does not fall back to `BattleView` target flags (`IsoBoardView.cs:60-62`).

**Hud-INV-28.** `FromBattle` hover is true only when `hoverX == tile.X && hoverY == tile.Y`. A null hover coordinate marks no tile.

**Hud-INV-29.** `HoverText` is `(x, y)`, cover label, optional `Reachable`, optional `Attackable`, optional `"{Callsign} {Wounds}/{MaxWounds}"`, joined by `" · "` (space, U+00B7, space) (`IsoBoardView.cs:128-136`).

**Hud-INV-30.** `FromBattle.DrawOrder` equals `IsoMath.DrawOrder(battle.Width, battle.Height)` as a list. Tile `Depth` equals `IsoMath.Depth(x, y)`.

**Hud-INV-31.** Terrain flags: `Impassable` iff terrain `impassable`; `HalfCover` iff `low_cover`; `FullCover` iff `high_cover`; `Difficult` iff `difficult`; `Hazard` iff `hazard`.

**Hud-INV-32.** Combat hotbar id order is exactly `attack`, `semi_burst`, `full_burst`, `clear_jam`, `aim`, `reload`, `stance`, `disengage`, `focus_power`, `end_turn` (`CombatHud2D.cs:425`).

**Hud-INV-33.** Missing action ids are skipped. `semi_burst` / `full_burst` are skipped when `Reason == "weapon cannot use that firing mode"`. `clear_jam` is skipped when disabled with `Reason == "weapon is not jammed"` (B30).

**Hud-INV-34.** Stance is emitted as a new action with `Id == "stance"` and `Label == "Overwatch [" + action.Cost + "]"` (B30). Other fields copy `Cost`, `Enabled`, `Reason`.

**Hud-INV-35.** `focus_power` is omitted when no action id starts with `use_power:`. Otherwise one synthetic row: `Id == "focus_power"`, `Label == "Focus Power"`, `Enabled` iff any such power is enabled, `Reason` empty if any enabled else `powers[0].Reason`. Then every `end_sustain:` action is appended in `battle.Actions` order (`CombatHud2D.cs:428-441`).

**Hud-INV-36.** Godot hotbar places the first six `CombatHotbar.Actions` on `_hotbar` and the rest on `_hotbarB` (`CombatHud2D.cs:294-304`).

**Hud-INV-37.** Combat log shows `CombatLogHeader` when non-empty, then at most 12 lines from `CombatLog` that do not contain `" takes a turn."` (ordinal) (`CombatHud2D.cs:287-290`).

**Hud-INV-38.** Roster lists every non-foe row, then every living foe row. Dead foes are omitted. Living foes are buttons; allies are labels (`CombatHud2D.cs:269-284`).

**Hud-INV-39.** Ally action pips: active ally uses `battle.HalfActionsLeft`; inactive ally uses 0. `>=2` → `●●`; `1` → `●○`; else `○○` (`CombatHud2D.cs:271`, `:465-470`).

**Hud-INV-40.** `KeepTogether` replaces spaces inside parentheses with U+00A0. Unbalanced `)` does not go negative (`CombatHud2D.cs:385-397`).

**Hud-INV-41.** Budget line: empty `ActionBudget` → `""`. Else `"{ActionBudget}  ·  {Half ready|no Half} / {Full ready|no Full} / {Reaction Ready|Reaction Spent}"` with half ready iff `HalfActionsLeft >= 1`, full ready iff `>= 2` (`CombatHud2D.cs:455-463`).

**Hud-INV-42.** Ammo summary label: `AutowrapMode.WordSmart`, `MaxLinesVisible = 2` (`CombatHud2D.cs:100-101`).

**Hud-INV-43.** Combat hover label: `AutowrapMode.Off` (`CombatHud2D.cs:113`).

**Hud-INV-44.** Explore location and status labels: `AutowrapMode.Off` (`ExplorationHud2D.cs:83-86`) (B45).

**Hud-INV-45.** Outcome drawer `SetOutcomeVisible` sets `Visible` and always sets `MouseFilter.Ignore` (`ExplorationHud2D.cs:224-231`).

**Hud-INV-46.** Exploration HUD `Layer == 11`. Root name `ExploreHudRoot`, `MouseFilter.Ignore`.

**Hud-INV-47.** Notice panel stays `MouseFilter.Ignore` while visible. Dismiss is a separate Stop button on the left of the notice row.

**Hud-INV-48.** `HideAllTransient` does not hide the notice.

**Hud-INV-49.** `BindChrome` writes location only when the argument is non-empty; writes status whenever the argument is non-null (empty string clears status) (`ExplorationHud2D.cs:211-217`).

**Hud-INV-50.** Overlay reserve is `Clamp(viewportWidth * 0.36f, 380f, 520f)` (`CombatHud2D.cs:246-247`).

**Hud-INV-51.** Combat chrome widths: left `Clamp(view.X * 0.18f, 196f, 248f)`; right `Clamp(view.X * 0.24f, 268f, 340f)`; bottom height `118` if `view.Y < 760` else `128` (`CombatHud2D.cs:188-190`).

**Hud-INV-52.** Leave button is visible iff `battle.Status != "active"` after `Bind`. `LeaveIgnoresMouse` is true iff leave `MouseFilter` is Ignore. `ClearBattleResult` hides leave, sets Ignore, clears banner.

**Hud-INV-53.** Reaction modal buttons are exactly `Dodge [Reaction]` (`dodge`, enabled `CanDodge`), `Parry [Reaction]` (`parry`, enabled `CanParry`), `Take the Hit` (`take_hit`, always enabled).

**Hud-INV-54.** `ShowPowerPicker` labels are `"Cast " + power.Label.Replace("Focus ", "")` plus a final `Cancel` that raises `cancel_power_picker`.

**Hud-INV-55.** `ChoiceButtonLabel`: if `IsReroll` or empty `Requirement`, return `Label`; else if `NeedsTest`, return `Label + "  [" + Requirement + "]"`; else `Label` (`Game2DWidgets.cs:11-14`).

**Hud-INV-56.** `CharLabel` maps `mel/mrk/str/tgh/agil/int/per/wp/prs` to the current display strings; unknown ids return `id.ToUpperInvariant()` (`Game2DWidgets.cs:45-57`).

**Hud-INV-57.** `FindDataDir` searches `res://data`, `../data`, `data`, `res://../data`, exe-relative `data`, exe-relative `../data`, then walks parents of the current directory. Failure throws `InvalidOperationException` with message `could not locate data/chargen.json` (`Game2DWidgets.cs:59-76`).

**Hud-INV-58.** Button theme colours stay: panel `241e18`, hover `2e261c`, pressed `1c160e`, disabled `171310`, disabled border `6a6054`, gold `d4a017`, parchment `e8dcc8`, muted `a89880`. Focus box uses border `ffe98a`, width 2, `DrawCenter = false` (`ButtonStyles.cs:13-60`).

**Hud-INV-59.** Every Hud `.cs` file after extraction has ≤ 400 physical lines.

**Hud-INV-60.** `TextFit.Measure` with `EstimateTextMeasurer` and `wrap: false` sets `Fits == false` when `EstimateTextWidth(text, fontSize) > maxWidth`. That is the Core model of B45 clip.

**Hud-INV-61.** `TextFit.Measure` with wrap and `maxLines == 2` reports `VisibleLines == min(2, wrappedCount)` for the ammo-label case in blueprint §8.3.

**Hud-INV-62.** Public type names `AmmoDisplayLayout`, `AmmoDisplay`, `AmmoPip`, `IsoBoardView`, `IsoBoardTile`, `IsoLabelLayout`, `IsoScreenRect`, `CombatHud2D`, `ExplorationHud2D`, `VesperButtonStyles` remain available to current callers.

**Hud-INV-63.** `FromBattle` does not change `BattleView` or its lists.

**Hud-INV-64.** Combat HUD `MakeButton` uses wrap Off, font size 12, margins 6×3. Exploration HUD `MakeButton` uses margins 8×4 and default wrap. Game2D `MakeButton` uses WordSmart, expand-fill, margins 10×6, and routes exceptions to `_error.Text`.

**Hud-INV-65.** Default transition enter label is `"Enter the confrontation"`. Default `enterEnabled` is true.

**Hud-INV-66.** `ShowTransition` body joins non-whitespace blocks with `"\n\n"`: narrative, `"Objective: " + objective`, `"Callsigns: " + callsigns`, legend, roster (`CombatHud2D.cs:356-363`).

**Hud-INV-67.** Legend fallback when `battle.Legend` is empty: `"Half cover · Full cover · Wall · Reachable · Attackable"`. `BindExploration` legend is `"Hotspot · NPC · [Travel → Destination] · Retinue"`.

**Hud-INV-68.** Popup width is 260. Height is `Max(88, 36 + childCount * 34)`. X clamp `[8, max(8, viewW - width - 8)]` from `point.X + 12`. Min Y is `notice.OffsetBottom + 4` if notice visible else 56. Y clamp from `point.Y - height - 8` (`ExplorationHud2D.cs:284-298`).

**Hud-INV-69.** Notice band height is `Max(40, 12 + lines * 18)` with `charsPerLine = Max(10, (view.X - 32) / 7)` and `lines = Max(1, Ceiling(text.Length / charsPerLine))` (`ExplorationHud2D.cs:327-331`).

**Hud-INV-70.** Outcome drawer offsets: half-width `Min(420, view.X * 0.42)`, top −248, bottom −56 (`ExplorationHud2D.cs:358-363`).

---

## 5. Public API header

Preconditions that say “non-null” are required under nullable. Current code throws `NullReferenceException` on null reference arguments; the port keeps that. No new error codes.

Godot methods that touch nodes require `_Ready` to have run. Calling them earlier is undefined, same as today (`_leftPanel` null-forgiving).

### 5.1 Core — measurement and labels

```csharp
namespace VesperInquest.Core;

public readonly record struct IsoScreenRect(float X, float Y, float Width, float Height)
{
    public float Right { get; }
    public float Bottom { get; }
    public bool Intersects(IsoScreenRect other);
}
```

- `Intersects` — Pre: none. Post: Hud-INV-10. Errors: none.

```csharp
public interface ITextMeasurer
{
    float MeasureWidth(string text, int fontSize);
    float LineHeight(int fontSize);
}

public sealed class EstimateTextMeasurer : ITextMeasurer
{
    public float MeasureWidth(string text, int fontSize);
    public float LineHeight(int fontSize);
}
```

- `MeasureWidth` — Pre: `text` non-null. Post: Hud-INV-04 / 05. Errors: `NullReferenceException` if `text` is null.
- `LineHeight` — Pre: none. Post: returns `14f`. Errors: none.

```csharp
public static class IsoLabelLayout
{
    public const float CallsignBaseline = -34f;
    public const float NameBaseline = 22f;
    public const int CallsignSize = 10;
    public const int NameSize = 9;
    public const float ExitPlateLift = 58f;
    public const float LabelLineHeight = 14f;
    public const int ExitFontSize = 12;

    public static float EstimateTextWidth(string text, int size);
    public static IsoScreenRect TokenTagRect(IsoRoomActor actor, string text, int size, float baseline, float textWidth);
    public static IReadOnlyList<IsoScreenRect> TokenLabelRects(IsoRoomActor actor, Func<string, int, float>? measure = null);
    public static IsoScreenRect TokenBodyRect(IsoRoomActor actor);
    public static IReadOnlyList<IsoScreenRect> TokenAvoidRects(IsoRoomActor actor, Func<string, int, float>? measure = null);
    public static IsoScreenRect PlaceExitPlate(
        int tileX, int tileY, float plateWidth, float plateHeight,
        int boardWidth, int boardHeight, IReadOnlyList<IsoScreenRect> avoid);
    public static List<string> WrapLabel(string text, float maxWidth, Func<string, float> measure);
}
```

- `EstimateTextWidth` — Pre: `text` non-null. Post: Hud-INV-04. Errors: NRE if `text` is null.
- `TokenTagRect` — Pre: `actor` and `text` non-null. Post: Hud-INV-06. Uses `IsoMath.TileToScreen(actor.X, actor.Y)` with default tile size. Errors: NRE if `actor` is null.
- `TokenLabelRects` — Pre: `actor` non-null. `measure` null means `EstimateTextWidth`. Post: Hud-INV-07. Errors: NRE if `actor` is null.
- `TokenBodyRect` / `TokenAvoidRects` — Pre: `actor` non-null. Post: Hud-INV-08 / 09.
- `PlaceExitPlate` — Pre: `avoid` non-null. Post: Hud-INV-11 through 16. Does not require a clear plate to exist. Errors: NRE if `avoid` is null.
- `WrapLabel` — Pre: `text` and `measure` non-null. Post: Hud-INV-17. Errors: NRE if either is null.

```csharp
public static class TextFit
{
    public static TextFitResult Measure(
        string text, int fontSize, float maxWidth, int maxLines, ITextMeasurer measurer, bool wrap = true);
}
```

Algorithm (must be implemented exactly):

1. Pre: `text` and `measurer` non-null. `maxLines` is treated as at least 1 if wrap is false; if wrap is true and `maxLines < 1`, `VisibleLines = 0`, `Fits = text.Length == 0`, widths 0.
2. If `wrap == false`: `UsedWidth = measurer.MeasureWidth(text, fontSize)`; `UsedHeight = measurer.LineHeight(fontSize)`; `VisibleLines = text.Length == 0 ? 0 : 1`; `Fits = UsedWidth <= maxWidth`.
3. If `wrap == true`: `lines = IsoLabelLayout.WrapLabel(text, maxWidth, s => measurer.MeasureWidth(s, fontSize))`; `VisibleLines = Min(maxLines, lines.Count)`; `UsedWidth = max MeasureWidth of the visible lines` (0 if none); `UsedHeight = VisibleLines * measurer.LineHeight(fontSize)`; `Fits = lines.Count <= maxLines` and every line width `<= maxWidth`. A hard-broken line is always `<= maxWidth` only when the measurer is monotone in prefixes; EstimateTextWidth is monotone in length, so Fits reduces to `lines.Count <= maxLines` for the estimate measurer.

Errors: NRE if `text` or `measurer` is null.

### 5.2 Core — ammo

```csharp
public readonly record struct AmmoPip(float X, float Y, bool Filled);

public sealed class AmmoDisplay
{
    public required bool UseBarAndCount { get; init; }
    public required IReadOnlyList<AmmoPip> Pips { get; init; }
    public required string CountText { get; init; }
    public required float BarFillRatio { get; init; }
}

public static class AmmoDisplayLayout
{
    public const int MaxPipsPerRow = 8;
    public const int MaxPipRows = 2;
    public const int PipWidth = 3;
    public const int PipPitch = 4;
    public const int PipHeight = 3;
    public const float TopY = 22f;
    public const float RowPitch = 5f;
    public const float BarHalfWidth = 14f;
    public const float BarHeight = 4f;

    public static AmmoDisplay Layout(int ammo, int clip);
}
```

- `Layout` — Pre: none. Post: Hud-INV-18 through 22. Errors: none. Negative clip becomes capacity 0.

### 5.3 Core — combat board view-model

```csharp
public sealed class IsoBoardTile { /* fields in §2.4 */ }

public sealed class IsoBoardView
{
    /* fields in §2.5 */
    public IsoBoardTile? TileAt(int x, int y);
    public static IsoBoardView FromBattle(
        BattleView battle,
        IReadOnlyCollection<(int X, int Y)>? reachable = null,
        IReadOnlyCollection<string>? attackableIds = null,
        IReadOnlyDictionary<string, (int Ammo, int Clip, bool Melee)>? ammo = null,
        int? hoverX = null,
        int? hoverY = null);
    public static string CoverLabel(string terrain, string coverKind);
}
```

- `TileAt` — Pre: none. Post: first match or null. Errors: none.
- `CoverLabel` — Pre: `terrain` and `coverKind` non-null. Post: Hud-INV-23. Errors: NRE if either is null (`string.IsNullOrWhiteSpace` is safe; null still violates nullable).
- `FromBattle` — Pre: `battle` and `battle.Tiles` non-null. Post: Hud-INV-24 through 31 and 63. `Status`, `PlayerTurn`, `PendingReaction`, map size/name/id, `CurrentUnitId` copy from `battle`. Tile order equals `battle.Tiles` order. Errors: NRE if `battle` is null.

### 5.4 Core — hotbar and chrome math (new seams, same results)

```csharp
public static class CombatHotbar
{
    public static IReadOnlyList<ShellBattleAction> Actions(BattleView battle);
}

public static class CombatHudFormat
{
    public static string KeepTogether(string text);
    public static string FormatBudget(BattleView battle);
    public static string ActionPips(int halves);
    public static IReadOnlyList<string> VisibleLogLines(BattleView battle);
}

public static class CombatChrome
{
    public static float OverlayReserve(float viewportWidth);
    public static CombatChromeLayout Layout(float viewWidth, float viewHeight, bool explorationChrome);
}

public static class ExploreChrome
{
    public static ExploreNoticeBand NoticeBand(
        float viewWidth, float viewHeight, string noticeText, bool noticeVisible,
        bool rightPanelOpen, float sidePanelWidth);
    public static ExplorePopupPlacement PlacePopup(
        float pointX, float pointY, float viewWidth, float viewHeight,
        int popupChildCount, bool noticeVisible, float noticeOffsetBottom);
    public static ExploreChromeLayout Layout(
        float viewWidth, float viewHeight, bool noticeVisible, string noticeText,
        bool conversationVisible, bool stationVisible, int menuChildCount, float menuMinX, float menuMinY);
}

public static class ShellWidgetText
{
    public static string ChoiceButtonLabel(ShellCaseChoice choice);
    public static string CharLabel(string id);
}
```

- `CombatHotbar.Actions` — Pre: `battle` and `battle.Actions` non-null. Post: Hud-INV-32 through 35. Does not mutate `battle`. Errors: NRE if `battle` is null.
- `KeepTogether` — Pre: none for empty; null returns null as today (`string.IsNullOrEmpty`). Post: Hud-INV-40.
- `FormatBudget` / `ActionPips` / `VisibleLogLines` — Post: Hud-INV-41, 39, 37. `VisibleLogLines` does not include the header.
- `CombatChrome.OverlayReserve` — Post: Hud-INV-50. Godot `CombatHud2D.OverlayReserve` forwards here.
- `CombatChrome.Layout` — Post: Hud-INV-51 and the current offset formulas in `CombatHud2D.LayoutChrome` (`CombatHud2D.cs:184-244`), including exploration `boardWidth = Max(320, view.X - OverlayReserve)` and transition half sizes.
- `ExploreChrome.*` — Post: Hud-INV-68 through 70 and current `ExplorationHud2D.LayoutChrome` / `ShowPopup` numbers.
- `ChoiceButtonLabel` / `CharLabel` — Post: Hud-INV-55 / 56. Game2D partial methods forward here.

### 5.5 Godot — `VesperButtonStyles`

```csharp
public static class VesperButtonStyles
{
    public static StyleBoxFlat MakeStyle(Color background, Color border, int marginHorizontal, int marginVertical);
    public static void Apply(Button button, int marginHorizontal = 10, int marginVertical = 6, int? fontSize = null);
}
```

- `MakeStyle` — Post: 1 px borders, content margins as given. Errors: none.
- `Apply` — Pre: `button` non-null. Post: Hud-INV-58. Optional `fontSize` sets `font_size` only when non-null. Errors: NRE if `button` is null.

### 5.6 Godot — `CombatHud2D`

```csharp
public partial class CombatHud2D : CanvasLayer
{
    public event Action<string>? ActionPressed;
    public event Action<string>? ReactionPressed;
    public event Action? LeavePressed;
    public event Action<string>? TargetPressed;
    public event Action? EnterCombatPressed;

    public override void _Ready();
    public override void _ExitTree();

    public void SetExplorationChrome(bool exploring);
    public static float OverlayReserve(float viewportWidth);
    public void Bind(BattleView battle, string hoverText, IReadOnlyDictionary<string, string>? unitStatus = null);
    public void BindExploration(string roomName, string hoverText);
    public void ShowTransition(
        string narrative, string objective, string callsigns, string legend, string roster,
        string enterLabel = "Enter the confrontation", bool enterEnabled = true);
    public void HideTransition();
    public void ClearBattleResult();
    public bool LeaveVisible { get; }
    public bool LeaveIgnoresMouse { get; }
    public bool TransitionVisible { get; }
    public void ShowPowerPicker(IReadOnlyList<ShellBattleAction> powers);
    public IReadOnlyList<string> HotbarLabels();
}
```

- `_Ready` — builds the tree in current order; root `HudRoot` Ignore, FullRect; hooks `SizeChanged`. Errors: none beyond Godot.
- `SetExplorationChrome` — stores flag, relayouts. Post: left/right/bottom visible iff `!exploring`; those panels Stop iff `!exploring`.
- `Bind` — Pre: `_Ready` done; `battle` non-null. Post: exploration chrome off; transition hidden; labels filled per current `Bind` body (`CombatHud2D.cs:249-318`); hotbar from `CombatHotbar.Actions`; reaction modal matches `PendingReaction`. `unitStatus` optional extra suffix on ally rows. Errors: NRE if `battle` is null.
- `BindExploration` — Post: exploration chrome on; transition/reaction/leave hidden; banner empty; objective = `roomName`; turn = `"Explore the room. Click a hotspot, NPC, or exit."`; hover = `roomName` if `hoverText` empty else `hoverText`; legend Hud-INV-67; roster/log/hotbars/picker cleared.
- `ShowTransition` — Post: Hud-INV-65 / 66; hover hidden; intro hidden; reaction hidden; enter button text/disabled as given.
- `HideTransition` — hides modal, Ignore, shows hover and intro.
- `ClearBattleResult` — Hud-INV-52.
- `ShowPowerPicker` — Pre: `powers` non-null. Post: Hud-INV-54 when count > 0; count 0 leaves `_hotbarB` as `Bind` left it.
- `HotbarLabels` — button texts from `_hotbar` then `_hotbarB`, children order.
- Button `Pressed` handlers invoke the matching event with the captured id. Hud does not call Session.

### 5.7 Godot — `ExplorationHud2D`

```csharp
public partial class ExplorationHud2D : CanvasLayer
{
    public VBoxContainer JournalBody { get; }
    public VBoxContainer PopupBody { get; }
    public VBoxContainer ConversationBody { get; }
    public VBoxContainer OutcomeBody { get; }
    public VBoxContainer OutcomeActions { get; }
    public VBoxContainer StationBody { get; }
    public VBoxContainer MenuBody { get; }
    public bool JournalVisible { get; }
    public bool PopupVisible { get; }
    public bool ConversationVisible { get; }
    public bool OutcomeVisible { get; }
    public bool StationVisible { get; }
    public bool MenuVisible { get; }
    public bool RerollRecoverVisible { get; }
    public bool SidebarCollapsed { get; }
    public bool NoticeVisible { get; }
    public string NoticeText { get; }
    public Rect2 OutcomeRect { get; }

    public event Action? JournalToggled;
    public event Action? LoadoutPressed;
    public event Action? SavePressed;
    public event Action? MenuPressed;
    public event Action? PopupDismissed;
    public event Action? RerollRecoverPressed;
    public event Action? StationClosePressed;
    public event Action? NoticeDismissed;

    public override void _Ready();
    public override void _ExitTree();
    public void BindChrome(string location, string status);
    public void SetJournalVisible(bool visible);
    public void SetConversationVisible(bool visible);
    public void SetOutcomeVisible(bool visible);
    public void SetStationVisible(bool visible);
    public void SetMenuVisible(bool visible);
    public void SetRerollRecoverVisible(bool visible);
    public void ShowNotice(string text);
    public void HideNotice();
    public void HidePopup();
    public void HideAllTransient();
    public void ShowPopup(Vector2 viewportPoint, Vector2 viewportSize);
    public bool PopupContains(Vector2 viewportPoint);
    public void DismissPopup();
}
```

- `_Ready` — `Layer = 11`; builds current tree; `HideAllTransient`; layout; hook resize.
- `SidebarCollapsed` — true iff conversation hidden and station hidden.
- `NoticeText` — notice label text when visible, else `""`.
- `OutcomeRect` — global rect when visible, else empty `Rect2`.
- `SetOutcomeVisible` — Hud-INV-45.
- `ShowNotice` — sets text, visible, Ignore, relayout.
- `ShowPopup` — shows panel, places with Hud-INV-68. Does not clear `PopupBody` (caller fills first, as Game2D does today).
- `PopupContains` — false if hidden; else global rect contains point.
- `DismissPopup` — no-op if hidden; else hide and raise `PopupDismissed`.
- Corner buttons raise Loadout / Save / Menu. Journal raises `JournalToggled`. Station Close raises `StationClosePressed`. Reroll raises `RerollRecoverPressed`. Notice Dismiss raises `NoticeDismissed`. Labels: `"Inspect Loadout"`, `"Save Game"`, `"Menu"`, `"Journal"`, `"Lantern-Spark Reroll"`, `"Dismiss"`, `"Close"`, station title `"Safe House"`.

### 5.8 Godot — `Game2D` partial helpers (Hud-owned file)

Private members on `partial class Game2D`, same signatures as today:

```csharp
static string ChoiceButtonLabel(ShellCaseChoice choice);
void RenderInto(VBoxContainer target, Action render);
static void ClearBox(VBoxContainer box);
void AddOptions(List<ShellOption> options, Action<string> pick, string? selected);
static string CharLabel(string id);
string FindDataDir();
Label MakeLabel(string text, int size, Color color);
Label MakeWrap(string text);
Button MakeButton(string text, Action pressed, bool enabled = true);
void StyleField(LineEdit edit);
```

- `RenderInto` — swaps `_body`, runs `render`, restores `_body` even if `render` throws.
- `ClearBox` — removes children then `QueueFree`.
- `AddOptions` — selected row prefixed with `"▸ "`; non-empty `Detail` adds a wrap label.
- `MakeLabel` — WordSmart, Ignore mouse, colour and size overrides.
- `MakeWrap` — size 14, parchment.
- `MakeButton` — Hud-INV-64; catch sets `_error.Text` to `ex.Message`.
- `FindDataDir` — Hud-INV-57.

---

## 6. File plan

Hard ceiling: 400 physical lines. Estimates are targets, not maxima. Facades at old paths may remain until step 10 deletes them; after step 10 the old paths are gone except `.uid` siblings that follow the moved Godot scripts.

| After rewrite | Responsibility | Est. lines | Mapped from |
|---|---|---:|---|
| `src/VesperInquest.Core/Hud/IsoScreenRect.cs` | `IsoScreenRect` | 20 | `IsoLabelLayout.cs:3-11` |
| `src/VesperInquest.Core/Hud/ITextMeasurer.cs` | measurer interface | 15 | blueprint §11.11 |
| `src/VesperInquest.Core/Hud/EstimateTextMeasurer.cs` | estimate measurer | 25 | `IsoLabelLayout.EstimateTextWidth` + §2.10 |
| `src/VesperInquest.Core/Hud/TextFit.cs` | `TextFit.Measure` | 70 | blueprint §2.10 / §8.3 |
| `src/VesperInquest.Core/Hud/IsoLabelLayout.cs` | token rects, exit plates | 150 | `IsoLabelLayout.cs` minus wrap/estimate |
| `src/VesperInquest.Core/Hud/IsoLabelWrap.cs` | `WrapLabel` | 55 | `IsoLabelLayout.cs:108-149` |
| `src/VesperInquest.Core/Hud/AmmoDisplayLayout.cs` | ammo pips / bar | 80 | `AmmoDisplayLayout.cs` |
| `src/VesperInquest.Core/Hud/IsoBoardTile.cs` | tile DTO | 40 | `IsoBoardView.cs:3-31` |
| `src/VesperInquest.Core/Hud/IsoBoardView.cs` | view + `TileAt` | 30 | `IsoBoardView.cs:33-47` |
| `src/VesperInquest.Core/Hud/IsoBoardViewFromBattle.cs` | `FromBattle`, cover, hover text | 110 | `IsoBoardView.cs:49-136` |
| `src/VesperInquest.Core/Hud/CombatHotbar.cs` | hotbar filter/rename | 55 | `CombatHud2D.cs:423-452` |
| `src/VesperInquest.Core/Hud/CombatHudFormat.cs` | keep-together, budget, pips, log filter | 70 | `CombatHud2D.cs:287-290`, `:385-397`, `:455-470` |
| `src/VesperInquest.Core/Hud/CombatChromeLayout.cs` | combat chrome numbers | 90 | `CombatHud2D.LayoutChrome` |
| `src/VesperInquest.Core/Hud/ExploreChromeLayout.cs` | explore chrome, notice, popup | 120 | `ExplorationHud2D.LayoutChrome`, `ShowPopup` |
| `src/VesperInquest.Core/Hud/ShellWidgetText.cs` | choice label, char label | 35 | `Game2DWidgets.cs:11-14`, `:45-57` |
| `src/VesperInquest.Core/IsoLabelLayout.cs` | facade forwarding to `Hud/` | 40 | old path; keep until callers move |
| `src/VesperInquest.Core/AmmoDisplayLayout.cs` | facade forwarding to `Hud/` | 25 | old path; keep until callers move |
| `src/VesperInquest.Core/IsoBoardView.cs` | facade types / forwarding | 40 | old path; keep type names in `VesperInquest.Core` |
| `godot/Scripts/Hud/ButtonStyles.cs` | button theme | 62 | `ButtonStyles.cs` |
| `godot/Scripts/Hud/CombatHud2D.cs` | node lifecycle, Bind, public flags | 280 | `CombatHud2D.cs` remainder after splits |
| `godot/Scripts/Hud/CombatHudHotbar.cs` | build hotbar buttons from Core rows | 70 | `CombatHud2D.cs:291-304`, `:401-420` |
| `godot/Scripts/Hud/CombatHudModals.cs` | reaction, transition, leave | 120 | `CombatHud2D.cs:120-166`, `:307-316`, `:343-380` |
| `godot/Scripts/Hud/CombatHudChrome.cs` | `_Ready` tree + apply `CombatChromeLayout` | 180 | `CombatHud2D.cs:49-244` |
| `godot/Scripts/Hud/ExplorationHud2D.cs` | public flags, bind, visibility API | 220 | `ExplorationHud2D.cs` public surface |
| `godot/Scripts/Hud/ExplorationHudPanels.cs` | `_Ready` tree for panels | 220 | `ExplorationHud2D.cs:63-201` |
| `godot/Scripts/Hud/ExplorationHudLayout.cs` | apply `ExploreChromeLayout` | 90 | `ExplorationHud2D.cs:310-384` |
| `godot/Scripts/Hud/Game2DWidgets.cs` | `partial class Game2D` helpers | 111 | `Game2DWidgets.cs` |
| `godot/Scripts/Hud/HudWidgetFactory.cs` | shared MakePanel/MakeLabel/MakeButton/Clear | 80 | duplicated helpers in both HUD nodes |

After step 10 Hud owns **28** `.cs` files (15 Core implementation files, 3 Core facades, 10 Godot files). Largest planned file: `godot/Scripts/Hud/CombatHud2D.cs` at about 280 lines.

`CombatHud2D` and `ExplorationHud2D` become partial classes so chrome/modals/hotbar/panels can live in the split files. Class names stay.

Harness owns new tests (`tests/VesperInquest.Tests/Hud/TextFitTests.cs` and existing ammo/label tests). Hud extraction does not edit Harness files. Hud extraction may add Core seams those tests will call.

`.uid` files move with their `.cs` siblings.

---

## 7. Determinism

Hud touches **no RNG streams**. It performs no draws, reads no seeds, and writes no `rng_state`.

Draw order to preserve: none.

`IsoBoardView.FromBattle` is a pure projection of already-built `BattleView` plus caller-supplied reach/attack/ammo/hover. Same inputs yield the same tiles, labels, and draw order.

`EstimateTextWidth`, ammo layout, plate placement, hotbar filter, and chrome math are pure functions of their arguments.

Godot font measurement (`ThemeDB.FallbackFont.GetStringSize`) stays in Renderer (`ExplorationBoard2D`). Hud Core tests use `EstimateTextMeasurer` or a fake measurer, never a Godot font.

---

## 8. Behaviour preservation

The port is a move. Every current Hud result, label, colour, filter, and exception stays byte-identical where it is text, and numerically identical where it is layout.

### 8.1 Known bugs in this subsystem (blueprint §12) — do not fix

| Id | Bug | Evidence |
|---|---|---|
| B30 | Game2D hotbar hides unavailable burst/jam; stance labelled Overwatch only in Game2D | `CombatHud2D.cs:445-449` |
| B45 | Explore top-bar labels wrap off; long titles can clip | `ExplorationHud2D.cs:83-86` |

Related bugs Hud must **not** try to fix, because they live in other owners: B29 (Shell omits `use_power`; Game2D exposes Focus Power), B42 (tile clicks no-op while transition visible), B44 (`Game2DCombat.UnitStatus` hardcoded labels). Hud still displays whatever `unitStatus` Renderer passes into `Bind`.

### 8.2 Current behaviours that must stay identical

**Labels and plates**

- Estimate width formula, 24 px floor (`IsoLabelLayout.cs:25-26`).
- Callsign/name baselines, sizes, body box, avoid-rect order.
- Exit plate candidate order, 2 px clamp, blocker lifts, 8-ring sweep, last-resort first candidate.
- `WrapLabel` greedy wrap and hard-break; empty wrap returns `[text]`.
- `Intersects` open edges.

**Ammo**

- Pip vs bar threshold 16.
- Clamp loaded into `[0, capacity]`.
- Centred rows, 8-pip start x −15.5, second-row four-pip start x −7.5 (existing tests).
- Empty magazine draws nothing.
- Renderer still skips ammo when `Melee` or `Clip <= 0` (`UnitToken2D.cs:55`); Hud `FromBattle` default melee true is what makes missing ammo hide pips.

**Board view-model**

- Cover label table, including terrain overriding `coverKind` (`CoverLabel("low_cover", "Low Cover")` is `"Half cover"`).
- Downed from wounds ≤ 0.
- Null attackable set means none attackable.
- Hover text punctuation and optional bits.
- Draw order from `IsoMath`.

**Combat HUD strings and filters**

- Hotbar order, burst/jam hide, Overwatch rename, Focus Power synthetic row, `end_sustain:` passthrough.
- First six / remainder split.
- Log drops `" takes a turn."`, keeps 12.
- Ally rows include ammo suffix, pips, `  DOWN`, optional status.
- Foe buttons prefix `◎ ` when `IsTarget`.
- Objective prefix `"Objective: "` after `KeepTogether`.
- Turn text prefers `TurnPrompt` when non-empty, else `TurnOrderStrip`.
- Intro hidden while transition visible; `Bind` hides transition first, so intro shows `battle.Intro`.
- Budget punctuation uses two spaces around `·`.
- Leave label comes from `battle.LeaveLabel`. Leave visible when status is not `"active"`.
- Default legend and exploration legend strings.
- Reaction prompt and three buttons.
- Power picker `Cast ` prefix and `Focus ` strip.
- Transition title `"Confrontation"`.
- Combat buttons wrap Off, size 12.
- Ammo summary two visible lines.
- Hover wrap Off.
- Chrome clamp numbers and overlay reserve.
- `BindExploration` unused but unchanged.
- `ShowPowerPicker([])` does not clear a hotbar that `Bind` just filled.

**Exploration HUD**

- Layer 11, root Ignore.
- Top-bar wrap Off (B45).
- Notice band math, Dismiss on the left, panel Ignore.
- Outcome Ignore when shown or hidden.
- Outcome height 192 px of content (`−248` to `−56`).
- Journal drops below the notice; conversation/station stay at y=56.
- Notice right inset shrinks when a right panel is open and `view.X - panel - 24 >= 280`.
- Popup placement and notice min-Y.
- Menu sits above the corner bar; loadout corner hides while station is open.
- `HideAllTransient` leaves notice alone.
- `BindChrome` empty location does not clear the title; default title `"Vesper Inquest"`.
- Station header `"Safe House"`.

**Widgets and theme**

- Choice label, char labels, FindDataDir search and exception text.
- Game2D button exception routing to `_error`.
- Shared iron/gold button theme, including 2 px focus ring.
- Combat vs exploration vs Game2D button margins differ; keep each factory’s numbers.

**Golden transcript.** Hud is not on the Playtester path. `--check-golden` must still pass because Hud extraction changes no Session output.

### 8.3 Forbidden during the Hud port

- Unifying Game2D and Shell hotbars.
- Showing jammed/burst buttons the current filter hides.
- Renaming Overwatch back to the stance label.
- Turning on wrap for explore titles.
- Making the outcome drawer Stop mouse.
- Changing estimate width, pip geometry, or plate search order.
- Calling `RenderCase`.
- Editing Renderer, Input, Session, or Harness files.

---

## 9. Test hooks

### 9.1 Headless seams (no Godot)

| Seam | How to test |
|---|---|
| `IsoLabelLayout.*` | plain `IsoRoomActor`, optional measure func |
| `EstimateTextMeasurer` / `ITextMeasurer` | fake with fixed glyph width |
| `TextFit.Measure` | estimate measurer and fake measurer |
| `AmmoDisplayLayout.Layout` | integer ammo/clip |
| `IsoBoardView.FromBattle` | hand-built `BattleView` / `ShellTile`; no `GameShell` required |
| `CombatHotbar.Actions` | hand-built `BattleView.Actions` |
| `CombatHudFormat.*` | strings and a `BattleView` |
| `CombatChrome.Layout` / `ExploreChrome.*` | floats |
| `ShellWidgetText.*` | DTO instances |

Godot chrome is tested by existing Harness suites (`Game2DPlaythroughSuite`, `Game2DRealInputSuite`) through current public properties: `HotbarLabels`, `LeaveVisible`, `LeaveIgnoresMouse`, `TransitionVisible`, `NoticeVisible`, `OutcomeVisible`.

Fakes: `ITextMeasurer` with `MeasureWidth = text.Length * glyph` and `LineHeight = constant`. No Godot runtime in Core tests.

### 9.2 Key behaviours a QA lead should lock down

1. Estimate width table, including empty string → 24.
2. Ammo cases already in `AmmoDisplayLayoutTests` (8, 12, 16, 30, clamp, empty).
3. `CoverLabel` terrain overrides.
4. `FromBattle` null attackable ⇒ no attackable tiles; missing ammo ⇒ melee, clip 0.
5. Hover text exact string for a reachable attackable occupied tile.
6. Exit plate: Safe House leave plate misses token labels; blocked four candidates still finds a sweep slot; drawer rect lift (`FuzzGameBugTests`, `QaPlaytestFixTests`).
7. `WrapLabel("Pier ABCDEFGHIJKLMNOP", 8, length)` matches `IsoMathTests`.
8. Hotbar: rifle shows Volley (`semi_burst` label from view); melee hides burst with the cannot-use-mode reason; unjammed weapon hides Clear Jam; stance label starts with `Overwatch [`.
9. Focus Power appears only when a `use_power:` action exists; picker Cast labels strip `"Focus "`.
10. Log omits `" takes a turn."` and caps at 12.
11. B45: `TextFit` wrap false, long title, bar width ⇒ `Fits == false`.
12. Ammo label model: wrap true, `maxLines` 2.
13. Outcome `SetOutcomeVisible(true)` keeps Ignore (Godot suite or a later Input snapshot).
14. Leave button after defeat: visible; after `ClearBattleResult`: hidden and Ignore (`Game2DRealInputSuite`).
15. Notice visible after Begin (`Game2DPlaythroughSuite`).
16. `ChoiceButtonLabel` reroll vs test requirement.
17. Core assembly still has no Godot reference.
18. Every Hud `.cs` ≤ 400 lines after step 10.

Existing tests that already pin Hud math stay green without golden refresh: `AmmoDisplayLayoutTests`, `IsoMathTests` (board view + wrap), `QaPlaytestFixTests` (plates), `FuzzGameBugTests` (plates).

---

## 10. Implementation notes for the Hud extraction agent

1. Read this spec and the current Hud-owned files. Do not edit other owners' files.
2. Move and split; keep public names.
3. Put Godot-free extracts in `src/VesperInquest.Core/Hud/`.
4. Keep Godot scripts in the global namespace under `godot/Scripts/Hud/`.
5. Preserve B30 and B45.
6. Do not refresh the golden transcript.
7. After the step: C# suite, `--check-golden`, Playtester fuzz CI settings, Game2D playthrough, real-input suite.

This Stage 3 document changes no code, tests, or data.
