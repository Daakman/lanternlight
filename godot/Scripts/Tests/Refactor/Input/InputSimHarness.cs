using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VesperInquest.Core;

/// <summary>Simulated keyboard, mouse, camera, and UI driver for Input tests.</summary>
sealed class InputSimHarness : IDisposable
{
    readonly Node _parent;
    readonly SceneTree _tree;
    Game2D? _ui;
    Vector2 _mouse;
    bool _disposed;

    public Game2D Ui => _ui ?? throw new InvalidOperationException("Game2D is not booted");
    public GameShell Shell => Ui.Shell;
    public Vector2 Mouse => _mouse;

    public InputSimHarness(Node parent)
    {
        _parent = parent;
        _tree = parent.GetTree();
    }

    public static async Task<InputSimHarness> Boot(Node parent, int seed = 42, int width = 1280, int height = 720)
    {
        var harness = new InputSimHarness(parent);
        await harness.Spawn(seed, width, height);
        return harness;
    }

    async Task Spawn(int seed, int width, int height)
    {
        var ui = GD.Load<PackedScene>("res://Game2D.tscn").Instantiate<Game2D>();
        ui.SeedOverride = seed;
        _parent.AddChild(ui);
        _ui = ui;
        await Resize(width, height);
        await Frames(4);
        _mouse = ui.GetViewport().GetVisibleRect().GetCenter();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ui is not null && GodotObject.IsInstanceValid(_ui))
        {
            _ui.GetParent()?.RemoveChild(_ui);
            _ui.Free();
        }
        _ui = null;
    }

    public async Task Frames(int n = 2)
    {
        for (var i = 0; i < n; i++)
            await _parent.ToSignal(_tree, SceneTree.SignalName.ProcessFrame);
    }

    public async Task Resize(int width, int height)
    {
        DisplayServer.WindowSetSize(new Vector2I(width, height));
        var window = Ui.GetWindow();
        if (window is not null) window.Size = new Vector2I(width, height);
        await Frames(4);
    }

    public Vector2 ViewportSize() => Ui.GetViewport().GetVisibleRect().Size;

    public IsoCamera2D Camera()
    {
        foreach (var child in Ui.GetChildren())
            if (child is IsoCamera2D camera) return camera;
        throw new InvalidOperationException("IsoCamera2D child missing");
    }

    public Vector2 WorldToViewport(Node2D space, Vector2 world) =>
        space.GetGlobalTransformWithCanvas() * world;

    public Vector2 TileViewport(Node2D space, int x, int y)
    {
        var centre = IsoMath.TileToScreen(x, y);
        return WorldToViewport(space, new Vector2(centre.X, centre.Y));
    }

    Vector2 ToWindow(Vector2 viewportPoint) => Ui.GetViewport().GetFinalTransform() * viewportPoint;

    public async Task MoveMouse(Vector2 viewportPoint)
    {
        var windowPoint = ToWindow(viewportPoint);
        var motion = new InputEventMouseMotion
        {
            Position = windowPoint,
            GlobalPosition = windowPoint,
            Relative = windowPoint - ToWindow(_mouse),
        };
        Ui.GetViewport().PushInput(motion);
        Ui.GetViewport().WarpMouse(viewportPoint);
        Input.WarpMouse(windowPoint);
        _mouse = viewportPoint;
        await Frames(2);
    }

    public async Task ClickAt(Vector2 viewportPoint, MouseButton button = MouseButton.Left)
    {
        await MoveMouse(viewportPoint);
        await MouseButtonEvent(button, true, viewportPoint);
        await Frames(1);
        await MouseButtonEvent(button, false, viewportPoint);
        await Frames(3);
    }

    public async Task MouseButtonEvent(MouseButton button, bool pressed, Vector2 viewportPoint)
    {
        var windowPoint = ToWindow(viewportPoint);
        var ev = new InputEventMouseButton
        {
            ButtonIndex = button,
            Pressed = pressed,
            Position = windowPoint,
            GlobalPosition = windowPoint,
            ButtonMask = pressed ? MaskFor(button) : 0,
        };
        Ui.GetViewport().PushInput(ev);
        await Frames(1);
    }

    public async Task Drag(MouseButton button, Vector2 from, Vector2 to, int steps = 4)
    {
        await MoveMouse(from);
        await MouseButtonEvent(button, true, from);
        for (var i = 1; i <= steps; i++)
        {
            var t = i / (float)steps;
            var point = from.Lerp(to, t);
            await MoveMouse(point);
        }
        await MouseButtonEvent(button, false, to);
        await Frames(2);
    }

    public async Task Wheel(bool up, Vector2 viewportPoint)
    {
        await MoveMouse(viewportPoint);
        await MouseButtonEvent(up ? MouseButton.WheelUp : MouseButton.WheelDown, true, viewportPoint);
        await MouseButtonEvent(up ? MouseButton.WheelUp : MouseButton.WheelDown, false, viewportPoint);
        await Frames(2);
    }

    public async Task Key(Key key, bool pressed)
    {
        var ev = new InputEventKey
        {
            Keycode = key,
            PhysicalKeycode = key,
            Pressed = pressed,
        };
        Ui.GetViewport().PushInput(ev);
        Input.ParseInputEvent(ev);
        await Frames(1);
    }

    public async Task TapKey(Key key)
    {
        await Key(key, true);
        await Key(key, false);
        await Frames(2);
    }

    public async Task HoldKey(Key key, int frames)
    {
        await Key(key, true);
        await Frames(frames);
        await Key(key, false);
        await Frames(1);
    }

    public async Task FinishCharGen()
    {
        var uiHarness = new Game2DUiHarnessBridge(Ui, _tree, _parent);
        await uiHarness.FinishCharGen();
    }

    public List<Button> VisibleButtons() => FindButtons(Ui)
        .Where(button => GodotObject.IsInstanceValid(button) && button.IsVisibleInTree() && !button.Disabled)
        .ToList();

    public async Task ClickButton(string substring)
    {
        var target = VisibleButtons().FirstOrDefault(button =>
                         button.Text.Equals(substring, StringComparison.OrdinalIgnoreCase))
                     ?? VisibleButtons().FirstOrDefault(button =>
                         button.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));
        if (target is null)
            throw new InvalidOperationException("button missing: " + substring + " have " +
                string.Join(" | ", VisibleButtons().Select(b => b.Text.Split('\n')[0])));
        var rect = target.GetGlobalRect();
        await ClickAt(rect.GetCenter());
    }

    public CanvasLayer? LayerByValue(int layer)
    {
        return FindLayer(Ui, layer);
    }

    static CanvasLayer? FindLayer(Node node, int layer)
    {
        if (node is CanvasLayer canvas && canvas.Layer == layer) return canvas;
        foreach (var child in node.GetChildren())
        {
            var hit = FindLayer(child, layer);
            if (hit is not null) return hit;
        }
        return null;
    }

    public Control? FindControl(Func<Control, bool> pred) => FindControl(Ui, pred);

    static Control? FindControl(Node node, Func<Control, bool> pred)
    {
        if (node is Control control && pred(control)) return control;
        foreach (var child in node.GetChildren())
        {
            var hit = FindControl(child, pred);
            if (hit is not null) return hit;
        }
        return null;
    }

    static List<Button> FindButtons(Node node)
    {
        var list = new List<Button>();
        CollectButtons(node, list);
        return list;
    }

    static void CollectButtons(Node node, List<Button> list)
    {
        if (node is Button button) list.Add(button);
        foreach (var child in node.GetChildren())
            CollectButtons(child, list);
    }

    static MouseButtonMask MaskFor(MouseButton button) => button switch
    {
        MouseButton.Left => MouseButtonMask.Left,
        MouseButton.Right => MouseButtonMask.Right,
        MouseButton.Middle => MouseButtonMask.Middle,
        _ => 0,
    };

    public string BattleFingerprint()
    {
        if (Shell.Screen != ShellScreen.Battle) return Shell.Screen.ToString();
        var battle = Shell.Battle();
        var units = string.Join(";", battle.Tiles.Where(t => !string.IsNullOrEmpty(t.UnitId))
            .Select(t => t.UnitId + "@" + t.X + "," + t.Y).OrderBy(s => s, StringComparer.Ordinal));
        return battle.CurrentUnitId + "|" + battle.ActionBudget + "|" + battle.HalfActionsLeft + "|" + units;
    }

    public string ExploreFingerprint()
    {
        var walker = Ui.WalkerTile is { } tile ? tile.X + "," + tile.Y : "none";
        return Shell.Screen + "|" + walker + "|" + Ui.ActionPopupVisible + "|" + Ui.ExploreWalking + "|" +
               (Shell.Screen == ShellScreen.Case ? Shell.Case().InDialogue.ToString() : "n/a");
    }

    /// <summary>Uses the existing UI harness chargen path so setup stays deterministic.</summary>
    sealed class Game2DUiHarnessBridge
    {
        readonly Game2D _ui;
        readonly SceneTree _tree;
        readonly Node _parent;

        public Game2DUiHarnessBridge(Game2D ui, SceneTree tree, Node parent)
        {
            _ui = ui;
            _tree = tree;
            _parent = parent;
        }

        public async Task FinishCharGen()
        {
            await Press("Start New Emberreach Campaign");
            await Press("Continue");
            await Press("Lantern Archive");
            await Press("Continue");
            await Press("Archive Copyist");
            await Press("Continue");
            await Press("Case-Scribe");
            await Press("Continue");
            await Press("Rolled characteristics");
            await Press("Continue");
            var skills = _ui.Shell.CharGenScreen().Skills;
            var talents = _ui.Shell.CharGenScreen().Talents;
            await Press(skills[0].Label);
            await Press(talents[0].Label);
            await Press("Continue");
            await Press("Roll wounds, Lantern-Sparks, and omen");
            await Press("Continue");
            await Press("Enforcer kit");
            await Press("Continue");
            await Press("Begin the Emberreach Arc");
            _ui.Shell.ChooseCase("take_bren_along");
            await Frames(3);
        }

        async Task Press(string substring)
        {
            var buttons = FindButtons(_ui).Where(b => !b.Disabled).ToList();
            var target = buttons.FirstOrDefault(b => b.Text.Equals(substring, StringComparison.OrdinalIgnoreCase))
                         ?? buttons.FirstOrDefault(b => b.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));
            if (target is null)
                throw new InvalidOperationException("chargen button missing: " + substring);
            target.EmitSignal(Button.SignalName.Pressed);
            await Frames(3);
        }

        async Task Frames(int n)
        {
            for (var i = 0; i < n; i++)
                await _parent.ToSignal(_tree, SceneTree.SignalName.ProcessFrame);
        }
    }

}
