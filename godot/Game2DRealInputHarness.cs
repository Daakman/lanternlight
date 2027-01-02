using Godot;
using VesperInquest.Core;
using VesperInquest.TestSupport;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

/// <summary>
/// Drives one running Game2D.tscn through real viewport mouse and keyboard
/// events. Used by Game2DRealInputSuite so MouseFilter blocking, hover
/// hitboxes, and occluding Controls are exercised the way a player would.
/// </summary>
public sealed class Game2DRealInputHarness : IDisposable
{
    readonly Game2D _ui;
    readonly SceneTree _tree;
    readonly GameShell _shell;
    readonly List<string> _errors = [];
    readonly List<(string Target, string Reason)> _skips = [];
    bool _disposed;
    Vector2 _mouse;

    public GameShell Shell => _shell;
    public Game2D Ui => _ui;
    public ShellScreen Screen => _shell.Screen;
    public IReadOnlyList<string> Errors => _errors;
    public Vector2 MousePosition => _mouse;

    /// <summary>Fuzz-only mode: invalid tester targets are skipped and logged.
    /// The deterministic walkthrough leaves this off and remains strict.</summary>
    public bool Tolerant { get; set; }
    public IReadOnlyList<(string Target, string Reason)> Skips => _skips;
    public List<string> InputLog { get; } = [];
    public void ClearSkips() => _skips.Clear();

    void RecordSkip(string target, string reason)
    {
        _skips.Add((target, reason));
        GD.Print($"  SKIP {target}: {reason} (screen {Screen})");
    }

    bool CheckFuzzTarget(string target, string? problem)
    {
        if (problem is null) return true;
        if (!Tolerant) Assert(false, $"{target}: {problem}");
        RecordSkip(target, problem);
        return false;
    }

    void SkipStale(string target, string reason)
    {
        RecordSkip(target, reason);
        throw new FuzzSkipSignal($"{target}: {reason}");
    }

    public ValidatedActions Validated => new(_shell, RecordSkip);

    public static async Task<Game2DRealInputHarness> Boot(Node parent, int seed, int width, int height)
    {
        var ui = GD.Load<PackedScene>("res://Game2D.tscn").Instantiate<Game2D>();
        ui.SeedOverride = seed;
        parent.AddChild(ui);
        var harness = new Game2DRealInputHarness(parent, ui);
        await harness.ResizeWindow(width, height);
        await harness.Frames(4);
        return harness;
    }

    Game2DRealInputHarness(Node parent, Game2D ui)
    {
        _tree = parent.GetTree();
        _ui = ui;
        _shell = ui.Shell;
        _mouse = ui.GetViewport().GetVisibleRect().GetCenter();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ui.GetParent()?.RemoveChild(_ui);
        _ui.Free();
    }

    public async Task Frames(int n = 2)
    {
        for (var i = 0; i < n; i++)
            await new SignalAwaiter(_tree, SceneTree.SignalName.ProcessFrame, _ui);
        CaptureUiError();
    }

    public async Task ResizeWindow(int width, int height)
    {
        DisplayServer.WindowSetSize(new Vector2I(width, height));
        var window = _ui.GetWindow();
        if (window is not null)
            window.Size = new Vector2I(width, height);
        await Frames(4);
        var size = ViewportSize();
        Assert(size.X >= 640 && size.Y >= 360, $"viewport too small after resize: {size}");
    }

    public Vector2 ViewportSize() => _ui.GetViewport().GetVisibleRect().Size;

    public bool Headless =>
        DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase)
        || OS.HasFeature("headless");

    public bool ScreenshotsAvailable
    {
        get
        {
            if (Headless) return false;
            try
            {
                var texture = _ui.GetViewport().GetTexture();
                var image = texture?.GetImage();
                return image is not null && !image.IsEmpty() && image.GetWidth() > 8 && image.GetHeight() > 8;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException("GAME2D REAL INPUT FAIL: " + msg);
    }

    public void ForceRoll(int roll) => _shell.ForcedRoll = roll;

    public string VisibleText()
    {
        var bits = new List<string>();
        CollectText(_ui, bits);
        return string.Join("\n", bits.Where(line => !string.IsNullOrWhiteSpace(line)));
    }

    public List<string> ButtonLabels() =>
        FindButtons(_ui)
            .Where(GodotObject.IsInstanceValid)
            .Select(button => button.Text)
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .ToList();

    public List<Button> VisibleButtons() =>
        FindButtons(_ui).Where(button => GodotObject.IsInstanceValid(button) && button.IsVisibleInTree()).ToList();

    /// <summary>Maps a point in viewport (canvas) coordinates to window pixels
    /// through the viewport's final transform, which includes content stretch.
    /// PushInput treats positions as embedder (window) coordinates unless told
    /// otherwise, and Input.WarpMouse uses window pixels. With stretch off the
    /// transform is the identity, so the point is unchanged.</summary>
    Vector2 ToWindowPoint(Vector2 viewportPoint) =>
        _ui.GetViewport().GetFinalTransform() * viewportPoint;

    public async Task MoveMouse(Vector2 viewportPoint)
    {
        var windowPoint = ToWindowPoint(viewportPoint);
        var motion = new InputEventMouseMotion
        {
            Position = windowPoint,
            GlobalPosition = windowPoint,
            Relative = windowPoint - ToWindowPoint(_mouse),
        };
        _ui.GetViewport().PushInput(motion);
        _ui.GetViewport().WarpMouse(viewportPoint);
        Input.WarpMouse(windowPoint);
        _mouse = viewportPoint;
        await Frames(2);
    }

    public async Task ClickAt(Vector2 viewportPoint)
    {
        await MoveMouse(viewportPoint);
        var windowPoint = ToWindowPoint(viewportPoint);
        var down = new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left,
            Pressed = true,
            Position = windowPoint,
            GlobalPosition = windowPoint,
            ButtonMask = MouseButtonMask.Left,
        };
        _ui.GetViewport().PushInput(down);
        await Frames(1);
        var up = new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left,
            Pressed = false,
            Position = windowPoint,
            GlobalPosition = windowPoint,
        };
        _ui.GetViewport().PushInput(up);
        await Frames(3);
    }

    public async Task PressKey(Key key)
    {
        var down = new InputEventKey
        {
            Keycode = key,
            PhysicalKeycode = key,
            Pressed = true,
        };
        _ui.GetViewport().PushInput(down);
        await Frames(1);
        var up = new InputEventKey
        {
            Keycode = key,
            PhysicalKeycode = key,
            Pressed = false,
        };
        _ui.GetViewport().PushInput(up);
        await Frames(2);
    }

    public async Task ClickButton(string substring, bool required = true)
    {
        var buttons = VisibleButtons().Where(button => !button.Disabled).ToList();
        var target = MatchButton(buttons, substring);
        if (target is null)
        {
            if (!required) return;
            var available = string.Join(" | ", buttons.Select(button => button.Text.Split('\n')[0]));
            throw new InvalidOperationException($"GAME2D REAL INPUT FAIL: button '{substring}' not found. Available: {available}");
        }
        await ClickControl(target, substring);
    }

    public async Task<bool> TryClickButton(string? substring)
    {
        if (string.IsNullOrWhiteSpace(substring))
            return CheckFuzzTarget("button", "button name is empty");
        var buttons = VisibleButtons().Where(button => !button.Disabled).ToList();
        var target = MatchButton(buttons, substring);
        if (target is null)
            return CheckFuzzTarget($"button '{substring}'", "not found or disabled");
        return await TryClickControl(target, substring);
    }

    public async Task<bool> TryClickControl(Control? control, string label)
    {
        var target = $"control '{label.Split('\n')[0]}'";
        if (control is null || !GodotObject.IsInstanceValid(control) || control.IsQueuedForDeletion() || !control.IsVisibleInTree())
            return CheckFuzzTarget(target, "stale: control was removed or hidden before the click");
        if (control is BaseButton { Disabled: true })
            return CheckFuzzTarget(target, "control is disabled");
        try
        {
            await ClickControl(control, label);
            return true;
        }
        catch (FuzzSkipSignal) { return false; }
    }

    string? ExploreProblem()
    {
        if (Screen is not (ShellScreen.Case or ShellScreen.Hub)) return $"wrong screen: {Screen}";
        if (!_ui.ExploreVisible) return "exploration board is not visible";
        if (_ui.ActionPopupVisible) return "blocked by an open action popup";
        if (_ui.ConversationPanelVisible) return "blocked by an open conversation";
        if (_ui.StationPanelVisible) return "blocked by an open station panel";
        if (_ui.MenuVisible) return "blocked by an open menu";
        return null;
    }

    public async Task<bool> TryClickExploreTile(int x, int y, string? expectedRoom = null)
    {
        var target = $"explore-tile {x},{y}";
        var problem = ExploreProblem();
        var view = _ui.Explore.View;
        if (problem is null && expectedRoom is not null && expectedRoom != view.RoomId)
            problem = $"stale: selected in room {expectedRoom}, now in {view.RoomId}";
        if (problem is null && (x < 0 || y < 0 || x >= view.Width || y >= view.Height))
            problem = $"off-grid for room {view.RoomId}";
        if (!CheckFuzzTarget(target, problem)) return false;
        return await TolerantWorldClick(() => ClickExploreTile(x, y));
    }

    public async Task<bool> TryClickExploreInteraction(string? interactionId, string? expectedRoom = null)
    {
        var target = $"interaction '{interactionId}'";
        var problem = ExploreProblem();
        var view = _ui.Explore.View;
        var item = view.Interactables.FirstOrDefault(row => row.Id == interactionId);
        if (problem is null && expectedRoom is not null && expectedRoom != view.RoomId)
            problem = $"stale: selected in room {expectedRoom}, now in {view.RoomId}";
        if (problem is null && item is null)
            problem = $"unknown interaction in room {view.RoomId}";
        if (!CheckFuzzTarget(target, problem)) return false;
        return await TryClickExploreTile(item!.X, item.Y, view.RoomId);
    }

    public async Task<bool> TryClickExploreActor(string? actorId)
    {
        var target = $"explore-actor '{actorId}'";
        var problem = ExploreProblem();
        var view = _ui.Explore.View;
        var actor = view.Actors.FirstOrDefault(row => row.Id == actorId);
        if (problem is null && actor is null)
            problem = $"actor is not present in room {view.RoomId}";
        if (!CheckFuzzTarget(target, problem)) return false;
        // The game locates actors by name. Confirm that its lookup resolves
        // to the same actor before sending the click.
        var byName = view.Actors.FirstOrDefault(row => row.Name.Contains(actor!.Name, StringComparison.OrdinalIgnoreCase));
        if (!CheckFuzzTarget(target, byName?.Id == actor!.Id ? null : "actor name is ambiguous")) return false;
        var point = _ui.ExploreActorUprightPoint(actor.Name);
        if (!CheckFuzzTarget(target, point == Vector2.Zero ? "actor has no clickable position" : null)) return false;
        return await TolerantWorldClick(() => ClickExploreActor(actor.Name));
    }

    public async Task<bool> TryClickBoardTile(int x, int y)
    {
        var target = $"board-tile {x},{y}";
        string? problem = null;
        if (Screen != ShellScreen.Battle) problem = $"wrong screen: {Screen}";
        else if (!_ui.BoardVisible) problem = "combat board is not visible";
        else if (_ui.BattleIntroVisible) problem = "blocked by the combat intro";
        else if (_ui.MenuVisible || _ui.ActionPopupVisible) problem = "blocked by an open menu or popup";
        else if (_shell.Encounter is not { Status: "active" }) problem = "battle is not active";
        else
        {
            var view = _ui.Board.View;
            if (x < 0 || y < 0 || x >= view.Width || y >= view.Height)
                problem = $"off-grid for board {view.Width}x{view.Height}";
        }
        if (!CheckFuzzTarget(target, problem)) return false;
        return await TolerantWorldClick(() => ClickBoardTile(x, y));
    }

    static async Task<bool> TolerantWorldClick(Func<Task> click)
    {
        try { await click(); return true; }
        catch (FuzzSkipSignal) { return false; }
    }

    public async Task ClickControl(Control control, string label)
    {
        var startScreen = Screen;
        var startScene = Tolerant ? StuckDetector.SceneKey(_shell) : "";
        var originalText = control is not null && GodotObject.IsInstanceValid(control) && control is Button original
            ? original.Text : null;
        void Recheck()
        {
            if (!Tolerant) return;
            var target = $"control '{label.Split('\n')[0]}'";
            if (Screen != startScreen || StuckDetector.SceneKey(_shell) != startScene)
                SkipStale(target, $"stale: screen changed from {startScreen} to {Screen} before the click");
            if (!GodotObject.IsInstanceValid(control) || control.IsQueuedForDeletion() || !control.IsVisibleInTree())
            {
                // Combat redraws its controls frequently. Reuse only an
                // identical button on the same screen and in the same scene.
                var replacements = originalText is null ? new List<Button>()
                    : VisibleButtons().Where(button => !button.Disabled && !button.IsQueuedForDeletion()
                        && button.Text == originalText).ToList();
                if (replacements.Count == 1)
                    control = replacements[0];
                else
                    SkipStale(target, "stale: control was removed or hidden before the click");
            }
            if (control is BaseButton { Disabled: true })
                SkipStale(target, "control became disabled before the click");
        }
        if (Tolerant && control is null)
            SkipStale($"control '{label}'", "control is missing");
        if (Tolerant) Recheck();
        Assert(GodotObject.IsInstanceValid(control) && control.IsVisibleInTree(), $"control '{label}' is not visible");
        await ScrollIntoView(control!);
        Recheck();
        if (!GodotObject.IsInstanceValid(control))
        {
            var rebuilt = MatchButton(VisibleButtons().Where(button => !button.Disabled).ToList(), label);
            Assert(rebuilt is not null, $"control '{label}' was rebuilt before it could be clicked");
            control = rebuilt!;
        }
        var point = ClickPoint(control);
        var view = _ui.GetViewport().GetVisibleRect();
        Assert(view.HasPoint(point), $"control '{label}' click point {point} is outside the viewport {view.Size}");
        await MoveMouse(point);
        var beforeRecheck = control;
        Recheck();
        if (Tolerant && !ReferenceEquals(beforeRecheck, control))
            point = ClickPoint(control);
        if (!GodotObject.IsInstanceValid(control))
        {
            var rebuilt = MatchButton(VisibleButtons().Where(button => !button.Disabled).ToList(), label);
            Assert(rebuilt is not null, $"control '{label}' was rebuilt before it could be clicked");
            control = rebuilt!;
            point = ClickPoint(control);
        }
        var hovered = PickControlAt(point) ?? _ui.GetViewport().GuiGetHoveredControl();
        if (Tolerant && control is Button hoveredButton && hovered is not null
            && !HitsControl(hovered, control) && CoveredByModal(hoveredButton, hovered, point))
            SkipStale($"control '{label.Split('\n')[0]}'", "blocked by an open modal panel");
        Assert(hovered is not null && HitsControl(hovered, control),
            $"real hover missed '{label}': hovered {(hovered is null || !GodotObject.IsInstanceValid(hovered) ? "nothing" : hovered.GetPath())}");
        if (Tolerant) InputLog.Add($"clicked '{label.Split('\n')[0]}'");
        GD.Print($"  click: {label.Split('\n')[0]} @ {point.X:0},{point.Y:0}");
        await ClickAt(point);
    }

    public async Task HoverWorld(Node2D space, Vector2 world)
    {
        var point = space.GetGlobalTransformWithCanvas() * world;
        await MoveMouse(point);
    }

    public async Task ClickWorld(Node2D space, Vector2 world)
    {
        var startScreen = Screen;
        var startScene = Tolerant ? StuckDetector.SceneKey(_shell) : "";
        var point = space.GetGlobalTransformWithCanvas() * world;
        var view = _ui.GetViewport().GetVisibleRect();
        if (!view.Grow(-8).HasPoint(point))
            await PanToward(() => space.GetGlobalTransformWithCanvas() * world);
        point = space.GetGlobalTransformWithCanvas() * world;
        if (Tolerant)
        {
            if (Screen != startScreen || StuckDetector.SceneKey(_shell) != startScene)
                SkipStale("world click", $"stale: screen changed from {startScreen} to {Screen} before the click");
            var problem = space == _ui.Explore ? ExploreProblem()
                : Screen != ShellScreen.Battle ? $"wrong screen: {Screen}" : null;
            if (problem is not null) SkipStale("world click", problem);
        }
        Assert(view.Grow(2).HasPoint(point), $"world point {world} mapped off-screen at {point}");
        await ClickAt(point);
    }

    public async Task ClickExploreTile(int x, int y)
    {
        var centre = IsoMath.TileToScreen(x, y);
        if (Tolerant) InputLog.Add($"exploration tile {x},{y}");
        GD.Print($"  explore-tile: {x},{y}");
        await ClickWorld(_ui.Explore, new Vector2(centre.X, centre.Y));
        await WaitForExploreWalk();
    }

    public async Task ClickExploreActor(string actorName)
    {
        var point = _ui.ExploreActorUprightPoint(actorName);
        Assert(point != Vector2.Zero, "actor upright point missing: " + actorName);
        if (Tolerant) InputLog.Add($"actor {actorName}");
        GD.Print($"  explore-actor: {actorName}");
        await ClickWorld(_ui.Explore, point);
        await WaitForExploreWalk();
    }

    async Task WaitForExploreWalk()
    {
        // Headless frames run faster than real time, and walking uses elapsed
        // time, so also give a long walk at least ten seconds to finish.
        var started = Time.GetTicksMsec();
        for (var i = 0; (i < 180 || Time.GetTicksMsec() - started < 10000) && _ui.ExploreWalking; i++)
            await Frames(1);
        await Frames(2);
        Assert(!_ui.ExploreWalking, "exploration walk did not finish");
    }

    public async Task HoverExploreActor(string actorName)
    {
        var point = _ui.ExploreActorUprightPoint(actorName);
        Assert(point != Vector2.Zero, "actor upright point missing: " + actorName);
        await HoverWorld(_ui.Explore, point);
    }

    public async Task ClickBoardTile(int x, int y)
    {
        var centre = IsoMath.TileToScreen(x, y);
        if (Tolerant) InputLog.Add($"battle tile {x},{y}");
        GD.Print($"  board-tile: {x},{y}");
        await ClickWorld(_ui.Board, new Vector2(centre.X, centre.Y));
    }

    public async Task FinishCharGen(string kitLabel = "Enforcer kit")
    {
        await ClickButton("Start New Emberreach Campaign");
        Assert(Screen == ShellScreen.CharGen, "chargen did not start");
        await ClickButton("Continue");
        await ClickButton("Lantern Archive");
        await ClickButton("Continue");
        await ClickButton("Archive Copyist");
        await ClickButton("Continue");
        await ClickButton("Case-Scribe");
        await ClickButton("Continue");
        await ClickButton("Rolled characteristics");
        await ClickButton("Continue");
        var skills = _shell.CharGenScreen().Skills;
        var talents = _shell.CharGenScreen().Talents;
        await ClickButton(skills[0].Label);
        await ClickButton(talents[0].Label);
        await ClickButton("Continue");
        await ClickButton("Roll wounds, Lantern-Sparks, and omen");
        await ClickButton("Continue");
        Assert(VisibleText().Contains("Choose starting equipment"), "starting equipment step missing");
        await ClickButton(kitLabel);
        await ClickButton("Continue");
        var retinue = VisibleText();
        Assert(retinue.Contains("retinue"), "step 9 missing retinue wording: " + retinue);
        Assert(!System.Text.RegularExpressions.Regex.IsMatch(retinue.Replace("cellar", ""), @"\bcell\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            "step 9 still says cell");
        await ClickButton("Begin the Emberreach Arc");
        Assert(Screen == ShellScreen.Case, "campaign did not open");
        Assert(VisibleText().Contains("Magister"), "did not open in the Magister's Study");
        _shell.ChooseCase("take_bren_along");
    }

    public async Task OpenMenuAction(string substring)
    {
        var open = !ButtonLabels().Any(label => label.Contains(substring, StringComparison.OrdinalIgnoreCase));
        if (!Tolerant)
        {
            if (open) await ClickButton("Menu");
            await ClickButton(substring);
            return;
        }
        if (open && !await TryClickButton("Menu")) return;
        await TryClickButton(substring);
    }

    public async Task DismissOutcome()
    {
        if (_ui.OutcomeDrawerVisible && ButtonLabels().Any(label => label == "Close"))
        {
            if (Tolerant) await TryClickButton("Close");
            else await ClickButton("Close");
        }
    }

    public async Task ConfirmBattleIntro(bool required = false)
    {
        var visible = _ui.BattleIntroVisible
            || ButtonLabels().Any(label => label.Contains("Enter the confrontation", StringComparison.OrdinalIgnoreCase));
        if (required)
            Assert(visible, "combat intro did not appear for this battle");
        if (visible)
        {
            if (Tolerant) await TryClickButton("Enter the confrontation");
            else await ClickButton("Enter the confrontation");
        }
    }

    public void AssertOutcomeActionsUnclipped()
    {
        Assert(_ui.OutcomeDrawerVisible, "outcome drawer missing while checking action buttons");
        foreach (var label in ButtonLabels().Where(text => text == "Close" || text.Contains("Lantern-Spark") || text == "Continue"))
        {
            var button = VisibleButtons().FirstOrDefault(row => row.Text == label);
            Assert(button is not null, "outcome action missing: " + label);
            Assert(!PartiallyClippedByScroll(button!), "outcome action is clipped by the drawer ScrollContainer: " + label);
            var view = _ui.GetViewport().GetVisibleRect();
            Assert(view.HasPoint(button!.GetGlobalRect().GetCenter()), "outcome action is outside the viewport: " + label);
        }
    }

    public async Task AssertMenuLayout(string milestone)
    {
        if (!_ui.MenuVisible)
            await ClickButton("Menu");
        Assert(_ui.MenuVisible, milestone + ": exploration Menu did not open");
        var view = _ui.GetViewport().GetVisibleRect();
        foreach (var label in new[] { "Close", "Return to Title" })
        {
            var button = VisibleButtons().FirstOrDefault(row => row.Text == label);
            Assert(button is not null, milestone + ": Menu is missing " + label);
            var rect = button!.GetGlobalRect();
            Assert(view.HasPoint(rect.GetCenter()) && view.Intersects(rect),
                milestone + $": Menu '{label}' is outside the viewport at {rect}");
            Assert(!ClippedByPanel(button), milestone + $": Menu '{label}' is clipped by a parent panel");
        }
        var layout = await CheckOcclusion(milestone);
        Assert(layout.Passed, milestone + " menu layout failed: " + string.Join(" | ", layout.Issues));
        var close = VisibleButtons()
            .Where(button => button.Text == "Close" && button.GetGlobalRect().GetCenter().X < 240)
            .OrderByDescending(button => button.GetGlobalRect().GetCenter().Y)
            .FirstOrDefault();
        Assert(close is not null, milestone + ": Menu Close button missing");
        await ClickControl(close!, "Close");
        Assert(!_ui.MenuVisible, milestone + ": Menu Close did not hide the menu");
    }

    public int ContinueButtonCount() =>
        ButtonLabels().Count(label => label == "Continue");

    public LayoutCheckResult CheckLayout(string milestone)
    {
        var result = new LayoutCheckResult { Milestone = milestone, Passed = true };
        var view = _ui.GetViewport().GetVisibleRect();
        foreach (var button in VisibleButtons())
        {
            if (!button.IsVisibleInTree()) continue;
            var rect = button.GetGlobalRect();
            if (rect.Size.X < 2 || rect.Size.Y < 2) continue;
            if (PartiallyClippedByScroll(button) || (IsRequiredAction(button) && ScrolledOutOfView(button)))
            {
                result.Passed = false;
                result.Issues.Add($"'{button.Text.Split('\n')[0]}' is clipped or scrolled out of its ScrollContainer at {rect}");
                continue;
            }
            if (ScrolledOutOfView(button)) continue;
            if (ClippedByPanel(button))
            {
                result.Passed = false;
                result.Issues.Add($"'{button.Text.Split('\n')[0]}' is clipped by a parent panel at {rect}");
                continue;
            }
            var intersects = view.Intersects(rect);
            var centre = rect.GetCenter();
            var centreInside = view.HasPoint(centre);
            if (!intersects || !centreInside)
            {
                result.Passed = false;
                result.Issues.Add($"'{button.Text.Split('\n')[0]}' is outside the viewport at {rect}");
                continue;
            }
            if (button.Disabled) continue;
            if (IntentionallyCovered(button)) continue;
            result.CheckedControls++;
        }
        return result;
    }

    public async Task<LayoutCheckResult> CheckOcclusion(string milestone)
    {
        var result = CheckLayout(milestone);
        var view = _ui.GetViewport().GetVisibleRect();
        var snapshots = VisibleButtons()
            .Where(button => GodotObject.IsInstanceValid(button) && !button.Disabled)
            .Select(button => (
                Label: button.Text,
                Rect: button.GetGlobalRect(),
                Covered: IntentionallyCovered(button) || ScrolledOutOfView(button),
                Clipped: ClippedByPanel(button) || PartiallyClippedByScroll(button) || (IsRequiredAction(button) && ScrolledOutOfView(button))))
            .ToList();
        foreach (var snapshot in snapshots)
        {
            if (snapshot.Clipped)
            {
                result.Passed = false;
                result.Issues.Add($"'{snapshot.Label.Split('\n')[0]}' is clipped by a parent panel or ScrollContainer at {snapshot.Rect}");
                continue;
            }
            if (snapshot.Covered) continue;
            var centre = snapshot.Rect.GetCenter();
            if (!view.HasPoint(centre)) continue;
            await MoveMouse(centre);
            var live = VisibleButtons()
                .Where(button => !button.Disabled && button.Text == snapshot.Label)
                .OrderBy(button => button.GetGlobalRect().GetCenter().DistanceTo(centre))
                .FirstOrDefault();
            var hovered = PickControlAt(centre) ?? _ui.GetViewport().GuiGetHoveredControl();
            if (live is not null && hovered is not null && CoveredByModal(live, hovered, centre))
                continue;
            if (live is null || hovered is null || !HitsControl(hovered, live))
            {
                result.Passed = false;
                result.Issues.Add(
                    $"'{snapshot.Label.Split('\n')[0]}' rect={snapshot.Rect} is occluded at {centre}: hovered {(hovered is null ? "nothing" : hovered.GetPath())}");
            }
        }
        return result;
    }

    public async Task<string?> CaptureScreenshot(string directory, string fileName)
    {
        if (string.IsNullOrWhiteSpace(directory)) return null;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        if (!ScreenshotsAvailable)
        {
            GD.Print($"  screenshot skipped (no viewport texture): {fileName}");
            return null;
        }
        await _tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = _ui.GetViewport().GetTexture()?.GetImage();
        if (image is null || image.IsEmpty())
        {
            GD.Print($"  screenshot skipped (empty image): {fileName}");
            return null;
        }
        var err = image.SavePng(path);
        Assert(err == Error.Ok, "failed to write screenshot " + path + ": " + err);
        GD.Print($"  screenshot: {path}");
        return path;
    }

    public string ReadSaveJson(string slot)
    {
        var path = Path.Combine(_shell.SaveDirectory, slot + ".json");
        Assert(File.Exists(path), "save file missing: " + path);
        return File.ReadAllText(path);
    }

    public void AssertSaveV2(string slot)
    {
        using var doc = JsonDocument.Parse(ReadSaveJson(slot));
        var root = doc.RootElement;
        Assert(root.TryGetProperty("schema_version", out var version) && version.GetInt32() == 2, "save is not schema v2");
        Assert(root.TryGetProperty("payload", out var payload), "save payload missing");
        Assert(payload.TryGetProperty("campaign", out _), "save campaign section missing");
        Assert(payload.TryGetProperty("shell", out _), "save shell section missing");
        Assert(payload.TryGetProperty("party", out _), "save party section missing");
    }

    public string ProgressKey()
    {
        var bits = new List<string> { Screen.ToString() };
        if (Screen == ShellScreen.Case)
        {
            var view = _shell.Case();
            bits.Add(view.SceneId);
            bits.Add(view.InDialogue ? "dialogue" : "explore");
            bits.Add(view.PendingReroll ? "reroll" : "noreroll");
            bits.Add(string.Join(",", view.Choices.Select(choice => choice.Id)));
        }
        else if (Screen == ShellScreen.Battle && _shell.Encounter is not null)
        {
            bits.Add(_shell.Encounter.Status);
            bits.Add(_shell.Battle().CurrentUnitId);
            bits.Add(_shell.Battle().Round.ToString());
            bits.Add(_shell.Battle().HalfActionsLeft.ToString());
            bits.Add(_shell.Battle().PendingReaction ? "react" : "noreact");
            var actor = TacticalLoop.CurrentCombatant(_shell.Encounter);
            if (actor is not null) bits.Add($"{actor.X},{actor.Y},{actor.Wounds},{actor.Ammo}");
        }
        else if (Screen == ShellScreen.Hub)
        {
            bits.Add(_ui.StationPanelVisible ? "station" : "map");
        }
        bits.Add(_ui.ActionPopupVisible ? "popup" : "nopopup");
        bits.Add(_ui.OutcomeDrawerVisible ? "drawer" : "nodrawer");
        bits.Add(string.Join("|", ButtonLabels()));
        return string.Join(";", bits);
    }

    async Task ScrollIntoView(Control control)
    {
        for (var node = control.GetParent(); node is not null; node = node.GetParent())
        {
            if (node is ScrollContainer scroll)
            {
                scroll.EnsureControlVisible(control);
                await Frames(2);
            }
        }
    }

    static bool ScrolledOutOfView(Control control)
    {
        var rect = control.GetGlobalRect();
        for (var node = control.GetParent(); node is not null; node = node.GetParent())
        {
            if (node is ScrollContainer scroll && !scroll.GetGlobalRect().Intersects(rect))
                return true;
        }
        return false;
    }

    static bool PartiallyClippedByScroll(Control control)
    {
        var rect = control.GetGlobalRect();
        for (var node = control.GetParent(); node is not null; node = node.GetParent())
        {
            if (node is not ScrollContainer scroll) continue;
            var clip = scroll.GetGlobalRect();
            if (!clip.Intersects(rect))
            {
                if (IsRequiredAction(control)) return true;
                continue;
            }
            if (rect.Position.X < clip.Position.X - 0.5f
                || rect.Position.Y < clip.Position.Y - 0.5f
                || rect.End.X > clip.End.X + 0.5f
                || rect.End.Y > clip.End.Y + 0.5f)
                return true;
        }
        return false;
    }

    static bool IsRequiredAction(Control control) =>
        control is Button button && (
            button.Text == "Close"
            || button.Text == "Continue"
            || button.Text.Contains("Lantern-Spark")
            || button.Text.Contains("Enter the confrontation"));

    static bool ClippedByPanel(Control control)
    {
        var centre = control.GetGlobalRect().GetCenter();
        var insideScroll = false;
        for (var node = control.GetParent(); node is not null; node = node.GetParent())
        {
            if (node is ScrollContainer)
            {
                insideScroll = true;
                continue;
            }
            if (node is Control parent && parent.ClipContents && parent.IsVisibleInTree() && !parent.GetGlobalRect().HasPoint(centre))
                return !insideScroll;
        }
        return false;
    }

    async Task PanToward(Func<Vector2> viewportPoint)
    {
        var view = _ui.GetViewport().GetVisibleRect();
        var centre = view.GetCenter();
        for (var i = 0; i < 12; i++)
        {
            var point = viewportPoint();
            if (view.Grow(-24).HasPoint(point)) return;
            if (point.X < centre.X - 40) await HoldKey(Key.A, 4);
            else if (point.X > centre.X + 40) await HoldKey(Key.D, 4);
            if (point.Y < centre.Y - 40) await HoldKey(Key.W, 4);
            else if (point.Y > centre.Y + 40) await HoldKey(Key.S, 4);
            await Frames(2);
            view = _ui.GetViewport().GetVisibleRect();
        }
    }

    async Task HoldKey(Key key, int frames)
    {
        var down = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true };
        _ui.GetViewport().PushInput(down);
        await Frames(frames);
        var up = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false };
        _ui.GetViewport().PushInput(up);
        await Frames(1);
    }

    bool IntentionallyCovered(Button button)
    {
        var centre = button.GetGlobalRect().GetCenter();
        var hovered = PickControlAt(centre);
        return hovered is not null && CoveredByModal(button, hovered, centre);
    }

    bool CoveredByModal(Button button, Control hovered, Vector2 centre)
    {
        if (HitsControl(hovered, button)) return false;
        // A pending Lantern-Spark choice is a full-screen modal overlay.
        if (!string.IsNullOrEmpty(_shell.PendingSparksMemberId))
        {
            var overlay = _ui.GetNodeOrNull<Control>("NarrativeOverlay/OverlayRoot");
            if (overlay is not null && overlay.IsVisibleInTree()
                && IsDescendant(overlay, hovered) && !IsDescendant(overlay, button))
                return true;
        }
        foreach (var panel in FindControls(_ui).OfType<PanelContainer>())
        {
            if (!panel.IsVisibleInTree()) continue;
            if (panel.MouseFilter != Control.MouseFilterEnum.Stop) continue;
            if (IsDescendant(panel, button)) continue;
            if (IsDescendant(panel, hovered) && (panel.GetGlobalRect().HasPoint(centre) || hovered.GetGlobalRect().HasPoint(centre)))
                return true;
        }
        return false;
    }

    static List<Control> FindControls(Node node)
    {
        var found = new List<Control>();
        CollectControls(node, found);
        return found;
    }

    static void CollectControls(Node node, List<Control> found)
    {
        if (!GodotObject.IsInstanceValid(node)) return;
        if (node is CanvasLayer layer && !layer.Visible) return;
        if (node is CanvasItem canvas && !canvas.Visible) return;
        if (node is Control control) found.Add(control);
        foreach (var child in node.GetChildren())
            CollectControls(child, found);
    }

    static bool IsDescendant(Node ancestor, Node node)
    {
        if (!GodotObject.IsInstanceValid(ancestor) || !GodotObject.IsInstanceValid(node))
            return false;
        for (var current = node; current is not null; current = current.GetParent())
        {
            if (!GodotObject.IsInstanceValid(current)) return false;
            if (current == ancestor) return true;
        }
        return false;
    }

    Control? PickControlAt(Vector2 point) => PickControlAt(_ui, point);

    static Control? PickControlAt(Node node, Vector2 point)
    {
        if (!GodotObject.IsInstanceValid(node)) return null;
        if (node is CanvasLayer layer && !layer.Visible) return null;
        if (node is CanvasItem canvas && !canvas.Visible) return null;
        var children = node.GetChildren();
        for (var i = children.Count - 1; i >= 0; i--)
        {
            var hit = PickControlAt(children[i], point);
            if (hit is not null) return hit;
        }
        if (node is Control control
            && control.MouseFilter != Control.MouseFilterEnum.Ignore
            && control.GetGlobalRect().HasPoint(point))
            return control;
        return null;
    }

    static bool HitsControl(Control? hovered, Control target)
    {
        if (hovered is null) return false;
        if (hovered == target) return true;
        return IsDescendant(target, hovered) || IsDescendant(hovered, target);
    }

    static Vector2 ClickPoint(Control control)
    {
        var rect = control.GetGlobalRect();
        return rect.GetCenter();
    }

    static Button? MatchButton(List<Button> buttons, string substring) =>
        buttons.FirstOrDefault(button => button.Text.Equals(substring, StringComparison.OrdinalIgnoreCase))
        ?? buttons.FirstOrDefault(button => button.Text.StartsWith(substring, StringComparison.OrdinalIgnoreCase))
        ?? buttons.FirstOrDefault(button => button.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));

    void CaptureUiError()
    {
        var text = _ui.ErrorText;
        if (!string.IsNullOrWhiteSpace(text) && !_errors.Contains(text))
            _errors.Add(text);
    }

    static void CollectText(Node node, List<string> bits)
    {
        if (node is CanvasLayer layer && !layer.Visible) return;
        if (node is CanvasItem canvas && !canvas.Visible) return;
        if (node is Label label && !string.IsNullOrWhiteSpace(label.Text))
            bits.Add(label.Text);
        if (node is Button button && !string.IsNullOrWhiteSpace(button.Text))
            bits.Add(button.Text);
        foreach (var child in node.GetChildren())
            CollectText(child, bits);
    }

    static List<Button> FindButtons(Node node)
    {
        var found = new List<Button>();
        CollectButtons(node, found);
        return found;
    }

    static void CollectButtons(Node node, List<Button> found)
    {
        if (node is CanvasLayer layer && !layer.Visible) return;
        if (node is CanvasItem canvas && !canvas.Visible) return;
        if (node is Button button && GodotObject.IsInstanceValid(button)) found.Add(button);
        foreach (var child in node.GetChildren())
            CollectButtons(child, found);
    }
}

public sealed class LayoutCheckResult
{
    public string Milestone { get; set; } = "";
    public bool Passed { get; set; }
    public int CheckedControls { get; set; }
    public List<string> Issues { get; set; } = [];
}
