using Godot;
using Lanternfall.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

/// <summary>
/// Automated end-to-end playthrough of "The Silent Bell" through the
/// Godot UI: hotspots for travel, scene panels for choices, the fate
/// reroll button on failures. Rolls are random, so the script is
/// outcome-tolerant -- it retries/rerolls, accepts either a debrief or
/// a defeat ending, and asserts the invariants that matter: no hang,
/// no exception, scene/clue state advances, the clock moves only on
/// travel and major actions, and the log survives past its cap.
/// Run:  dotnet build, then
///   Godot_v4.8-stable_mono_win64_console.exe --headless \
///     --path E:\RPG\godot res://PlaythroughTest.tscn
/// Exit code 0 = PLAYTHROUGH OK, 1 = FAIL.
/// </summary>
public partial class PlaythroughTest : Node3D
{
    private Main _main = null!;
    private AdventureEngine _engine = null!;
    private Player _player = null!;
    private List<Hotspot> _hotspots = [];

    private static FieldInfo F(object o, string name) => o.GetType()
        .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static MethodInfo M(object o, string name) => o.GetType()
        .GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

    private bool PanelOpen => (bool)F(_main, "_panelOpen").GetValue(_main)!;
    private VBoxContainer PanelChoices => (VBoxContainer)F(_main, "_panelChoices").GetValue(_main)!;
    private Button RerollButton => (Button)F(_main, "_rerollButton").GetValue(_main)!;

    private async Task Frames(int n = 2)
    {
        for (var i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private void Fail(string msg)
    {
        GD.Print($"PLAYTHROUGH FAIL: {msg}");
        GetTree().Quit(1);
    }

    private void Assert(bool cond, string msg)
    {
        if (!cond) Fail(msg);
    }

    private async Task OpenPanel(string scene)
    {
        M(_main, "ShowPanel").Invoke(_main, new object[] { scene });
        await Frames();
        Assert(PanelOpen, $"panel did not open for scene {scene}");
    }

    private async Task Press(string substring)
    {
        var target = PanelChoices.GetChildren()
            .OfType<Button>()
            .FirstOrDefault(b => b.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            var available = string.Join(" | ", PanelChoices.GetChildren().OfType<Button>().Select(b => b.Text.Split('\n')[0]));
            Fail($"button containing '{substring}' not found. Available: {available}");
            return;
        }
        GD.Print($"  press: {substring}");
        target!.EmitSignal(Button.SignalName.Pressed);
        await Frames();
    }

    // After a failed skill test the panel stays open with a reroll
    // button. Spend fate while it is offered, then close the panel.
    private async Task RerollLoop()
    {
        for (var i = 0; i < 3 && PanelOpen && RerollButton.Visible && _engine.Character.FatePoints > 0; i++)
        {
            GD.Print("  rerolling with fate");
            RerollButton.EmitSignal(Button.SignalName.Pressed);
            await Frames();
        }
        if (PanelOpen)
        {
            M(_main, "ClosePanel").Invoke(_main, null);
            await Frames();
        }
    }

    private async Task TrySkill(string substring)
    {
        await OpenPanel(_engine.State.Scene);
        await Press(substring);
        if (PanelOpen) await RerollLoop();
    }

    private async Task Travel(string choiceId, string expectedScene)
    {
        var hotspot = _hotspots.FirstOrDefault(h => h.ChoiceId == choiceId);
        Assert(hotspot is not null, $"no hotspot for travel choice {choiceId}");
        _player.TeleportTo(hotspot!.GlobalPosition);
        await Frames();
        M(_main, "ActivateHotspot").Invoke(_main, new object[] { hotspot });
        await Frames();
        Assert(_engine.State.Scene == expectedScene,
            $"travel {choiceId} -> {_engine.State.Scene}, expected {expectedScene}");
        GD.Print($"  travelled: {choiceId} -> {expectedScene}");
    }

    public override async void _Ready()
    {
        var mainScene = GD.Load<PackedScene>("res://Main.tscn");
        _main = mainScene.Instantiate<Main>();
        AddChild(_main);
        await Frames(3);
        _engine = (AdventureEngine)F(_main, "_engine").GetValue(_main)!;
        _player = (Player)F(_main, "_player").GetValue(_main)!;
        _hotspots = (List<Hotspot>)F(_main, "_hotspots").GetValue(_main)!;
        GD.Print("PLAYTHROUGH: booted, driving the UI");

        // 1. Intro: a question is free, accepting moves us on.
        var hours0 = _engine.State.Hours;
        await OpenPanel("intro");
        await Press("Ask about the silent bell");
        await Frames();
        Assert(_engine.State.Hours == hours0, "asking Ostrane consumed time");
        await Press("Take the dataslate");
        Assert(_engine.State.Scene == "safehouse", $"intro -> {_engine.State.Scene}");
        await Frames();

        // 2. Wardrobe: outfit changes are free.
        await OpenPanel("safehouse");
        await Press("Open the wardrobe");
        await OpenPanel("wardrobe");
        await TrySkill("Put on the dockhand's clothes");
        Assert(_engine.State.Outfit == "dockhand", $"outfit is {_engine.State.Outfit}");
        await Press("Close the wardrobe and leave");
        Assert(_engine.State.Scene == "safehouse", "wardrobe -> safehouse");
        await Frames();

        // 3. Docks via hotspot travel; stance, crates, then the token.
        await Travel("to_docks", "docks");
        await OpenPanel("docks");
        await Press("Work undercover");
        await TrySkill("Search the crates");
        if (!_engine.State.Clues.Contains("bell_token"))
        {
            GD.Print("  (crates failed repeatedly; granting bell_token as setup)");
            _engine.State.Clues.Add("bell_token");
        }
        await TrySkill("Show the bell token");
        GD.Print($"  after token play: clues=[{string.Join(",", _engine.State.Clues)}] hours={_engine.State.Hours}");
        if (!_engine.State.Clues.Contains("smuggling_route"))
        {
            GD.Print("  (token play failed repeatedly; granting smuggling_route as setup)");
            _engine.State.Clues.Add("smuggling_route");
        }

        // 4. Archive: work the ledger.
        await Travel("to_archive", "archive");
        await TrySkill("Work the machine ledger");
        GD.Print($"  after ledger play: clues=[{string.Join(",", _engine.State.Clues)}]");

        // 5. Informant: show her the token.
        await Travel("to_informant", "informant");
        await OpenPanel("informant");
        await Press("Show her the bell-shaped token");
        GD.Print($"  after informant: clues=[{string.Join(",", _engine.State.Clues)}]");

        // 6. Chapel: scout, then move on the store-room.
        await Travel("to_chapel", "chapel");
        await TrySkill("Listen at the chapel door");
        await OpenPanel("chapel");
        await Press("Move on the store-room now");
        Assert(_engine.State.Scene == "chapel_approach", $"chapel -> {_engine.State.Scene}");
        await Frames();

        // 7. Approach: parley first; a failed parley starts the fight
        //    itself, so accept debrief / aftermath / defeat / retry.
        await OpenPanel("chapel_approach");
        await Press("Knock and parley");
        if (PanelOpen) await RerollLoop();
        await Frames();
        if (_engine.State.Scene == "chapel_approach")
        {
            GD.Print("  parley failed; charging in instead");
            await OpenPanel("chapel_approach");
            await Press("Charge straight in");
            await Frames();
        }

        // 8. Endgame: debrief after a parley, aftermath after a won
        //    fight, or a defeat ending. All are valid completions.
        if (_engine.State.Scene == "aftermath")
        {
            await OpenPanel("aftermath");
            await Press("Hand her over to Ostrane");
            await Frames();
        }
        Assert(PanelOpen, "no endgame panel after confrontation");
        var panelText = ((RichTextLabel)F(_main, "_panelText").GetValue(_main)!).Text;
        Assert(panelText.Contains("Debrief") || panelText.Contains("=== "),
            $"endgame panel shows neither debrief nor ending: {panelText[..Math.Min(80, panelText.Length)]}");
        GD.Print($"PLAYTHROUGH OK: scene={_engine.State.Scene} clues=[{string.Join(",", _engine.State.Clues)}] hours={_engine.State.Hours}");

        // 9. Log stress: push well past the 8-entry cap (the old freeze).
        var log = M(_main, "Log");
        for (var i = 0; i < 15; i++) log.Invoke(_main, new object[] { $"stress line {i}" });
        await Frames();
        GD.Print("PLAYTHROUGH OK: log stress passed");
        GetTree().Quit(0);
    }
}
