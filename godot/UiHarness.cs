using Godot;
using Lanternfall.Core;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

/// <summary>
/// Drives one running instance of Main through the real Godot UI:
/// panel buttons, the fate reroll button, and hotspots for travel.
/// Used by PlaythroughSuite to run many strategy playthroughs.
/// </summary>
public sealed class UiHarness : IDisposable
{
    private readonly Main _main;
    private readonly AdventureEngine _engine;
    private readonly Player _player;
    private readonly System.Collections.Generic.List<Hotspot> _hotspots;
    private readonly SceneTree _tree;
    private bool _disposed;

    private static FieldInfo F(object o, string name) => o.GetType()
        .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static MethodInfo M(object o, string name) => o.GetType()
        .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

    public bool PanelOpen => (bool)F(_main, "_panelOpen").GetValue(_main)!;
    private VBoxContainer PanelChoices => (VBoxContainer)F(_main, "_panelChoices").GetValue(_main)!;
    private Button RerollButton => (Button)F(_main, "_rerollButton").GetValue(_main)!;

    public string Scene => _engine.State.Scene;
    public double Hours => _engine.State.Hours;
    public string Outfit => _engine.State.Outfit ?? "";
    public int ActiveIndex => _engine.ActiveIndex;
    public bool HasClue(string id) => _engine.State.Clues.Contains(id);
    public bool HasFlag(string id) => _engine.State.Flags.Contains(id);
    public string PanelText() => ((RichTextLabel)F(_main, "_panelText").GetValue(_main)!).Text;
    public bool PauseMenuVisible => ((Control)F(_main, "_pauseMenu").GetValue(_main)!).Visible;
    public bool PlayerInputEnabled => _player.InputEnabled;
    public Vector2 PlayerPosition => _player.GlobalPosition;
    public void SetPauseMenu(bool open) => M(_main, "SetPauseMenu").Invoke(_main, new object[] { open });

    public static async Task<UiHarness> Boot(Node parent)
    {
        var main = GD.Load<PackedScene>("res://Main.tscn").Instantiate<Main>();
        parent.AddChild(main);
        var harness = new UiHarness(parent, main);
        await harness.Frames(3);
        return harness;
    }

    private UiHarness(Node parent, Main main)
    {
        _tree = parent.GetTree();
        _main = main;
        _engine = (AdventureEngine)F(_main, "_engine").GetValue(_main)!;
        _player = (Player)F(_main, "_player").GetValue(_main)!;
        _hotspots = (System.Collections.Generic.List<Hotspot>)F(_main, "_hotspots").GetValue(_main)!;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _main.GetParent()?.RemoveChild(_main);
        _main.Free();
    }

    public async Task Frames(int n = 2)
    {
        for (var i = 0; i < n; i++) await new SignalAwaiter(_tree, SceneTree.SignalName.ProcessFrame, _main);
    }

    public void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException("SUITE FAIL: " + msg);
    }

    public void SetSkill(string skillId, int value) => _engine.Character.Skills[skillId] = value;
    public void SetHours(double hours) => _engine.State.Hours = hours;
    public void GrantClue(string id)
    {
        if (!HasClue(id)) _engine.State.Clues.Add(id);
    }

    public async Task OpenPanel(string scene)
    {
        M(_main, "ShowPanel").Invoke(_main, new object[] { scene });
        await Frames();
        Assert(PanelOpen, $"panel did not open for scene {scene}");
    }

    /// <summary>Open the current scene's panel and press a button.</summary>
    public async Task ScenePress(string substring)
    {
        await OpenPanel(Scene);
        await Press(substring);
    }

    public async Task Press(string substring)
    {
        var target = PanelChoices.GetChildren()
            .OfType<Button>()
            .FirstOrDefault(b => b.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            var available = string.Join(" | ", PanelChoices.GetChildren().OfType<Button>().Select(b => b.Text.Split('\n')[0]));
            throw new InvalidOperationException($"SUITE FAIL: button '{substring}' not found. Available: {available}");
        }
        GD.Print($"  press: {substring}");
        target.EmitSignal(Button.SignalName.Pressed);
        await Frames();
    }

    /// <summary>Make a skill test fail with near certainty: target 1
    /// (skill 0, characteristic 1). Target 0 would lock the choice
    /// as "exhausted", so 1 is the lowest usable target.</summary>
    public void ForceNearFail(string skillId, string characteristicId)
    {
        _engine.Character.Skills[skillId] = 0;
        _engine.Character.Characteristics[characteristicId] = 1;
    }

    // After a failed skill test the panel stays open with a reroll
    // button. Spend fate while it is offered. A successful reroll
    // closes the panel or moves to another scene, which stops the
    // loop; LastFailedChoice is never cleared by the engine, so
    // button visibility alone cannot be trusted to mean "just failed".
    public async Task RerollLoop()
    {
        var entryScene = Scene;
        for (var i = 0; i < 3 && PanelOpen && RerollButton.Visible
            && Scene == entryScene && _engine.Character.FatePoints > 0; i++)
        {
            GD.Print("  rerolling with fate");
            RerollButton.EmitSignal(Button.SignalName.Pressed);
            await Frames();
        }
    }

    /// <summary>Open the current scene, press a skill-test button, and
    /// reroll failures with fate. Outcome-tolerant.</summary>
    public async Task TrySkill(string substring)
    {
        var entryScene = Scene;
        await OpenPanel(Scene);
        await Press(substring);
        // Only reroll if this press failed in place: a success closes
        // the panel or routes elsewhere, and a stale reroll button
        // from an earlier failure must not be pressed.
        if (PanelOpen && RerollButton.Visible && Scene == entryScene) await RerollLoop();
    }

    public async Task Travel(string choiceId, string expectedScene)
    {
        var hotspot = _hotspots.FirstOrDefault(h => h.ChoiceId == choiceId);
        Assert(hotspot is not null, $"no hotspot for travel choice {choiceId}");
        _player.TeleportTo(hotspot!.GlobalPosition);
        await Frames();
        M(_main, "ActivateHotspot").Invoke(_main, new object[] { hotspot });
        await Frames();
        Assert(Scene == expectedScene, $"travel {choiceId} -> {Scene}, expected {expectedScene}");
        GD.Print($"  travelled: {choiceId} -> {expectedScene}");
    }

    public async Task ClosePanel()
    {
        M(_main, "ClosePanel").Invoke(_main, null);
        await Frames();
    }

    /// <summary>Inject a physical key press/release through the input
    /// system, so Player._Process sees it exactly as a real key.</summary>
    private static void InjectKey(Key key, bool pressed)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed });
    }

    public async Task HoldKey(Key key, double seconds)
    {
        InjectKey(key, true);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
            await new SignalAwaiter(_tree, SceneTree.SignalName.ProcessFrame, _main);
        InjectKey(key, false);
        await Frames();
    }

    public async Task PressKey(Key key)
    {
        InjectKey(key, true);
        await Frames();
        InjectKey(key, false);
        await Frames(2);
    }

    public async Task LogStress()
    {
        var log = M(_main, "Log");
        for (var i = 0; i < 15; i++) log.Invoke(_main, new object[] { $"stress line {i}" });
        await Frames();
    }
}
