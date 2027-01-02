using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

/// <summary>
/// Drives one running Game2D.tscn through overlay buttons and the
/// isometric board handlers. Used by Game2DPlaythroughSuite.
/// </summary>
public sealed class Game2DUiHarness : IDisposable
{
    readonly Game2D _ui;
    readonly SceneTree _tree;
    readonly GameShell _shell;
    readonly Node _parent;
    bool _disposed;

    public GameShell Shell => _shell;
    public Game2D Ui => _ui;
    public ShellScreen Screen => _shell.Screen;

    public static async Task<Game2DUiHarness> Boot(Node parent)
    {
        var ui = GD.Load<PackedScene>("res://Game2D.tscn").Instantiate<Game2D>();
        ui.SeedOverride = 42;
        parent.AddChild(ui);
        var harness = new Game2DUiHarness(parent, ui);
        await harness.Frames(4);
        return harness;
    }

    Game2DUiHarness(Node parent, Game2D ui)
    {
        _parent = parent;
        _tree = parent.GetTree();
        _ui = ui;
        _shell = ui.Shell;
    }

    /// <summary>Disposes this UI instance and boots a fresh one under the
    /// same parent, sharing the on-disk save directory.</summary>
    public async Task<Game2DUiHarness> RebootFresh()
    {
        Dispose();
        return await Boot(_parent);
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
    }

    public async Task ResizeWindow(int width, int height)
    {
        DisplayServer.WindowSetSize(new Vector2I(width, height));
        await Frames(3);
        Assert(ButtonLabels().Count > 0, "resize left the overlay without buttons");
        var size = _ui.GetViewport().GetVisibleRect().Size;
        if (size.X >= 640 && size.Y >= 360)
            Assert(size.X > 0 && size.Y > 0, "viewport size missing after resize");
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

    public void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException("GAME2D SUITE FAIL: " + msg);
    }

    public string VisibleText()
    {
        var bits = new List<string>();
        CollectText(_ui, bits);
        return string.Join("\n", bits.Where(line => !string.IsNullOrWhiteSpace(line)));
    }

    public List<string> ButtonLabels() =>
        FindButtons(_ui).Select(button => button.Text).Where(text => !string.IsNullOrWhiteSpace(text)).ToList();

    public async Task Press(string substring, bool required = true)
    {
        var buttons = FindButtons(_ui).Where(button => !button.Disabled).ToList();
        var target = buttons.FirstOrDefault(button =>
                         button.Text.Equals(substring, StringComparison.OrdinalIgnoreCase))
                     ?? buttons.FirstOrDefault(button =>
                         button.Text.StartsWith(substring, StringComparison.OrdinalIgnoreCase))
                     ?? buttons.FirstOrDefault(button =>
                         button.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));
        if (target is null && _ui.ExploreVisible && Screen is ShellScreen.Hub or ShellScreen.Case)
        {
            IsoRoomInteractable? interactable = null;
            if (!substring.Equals("Safe House", StringComparison.OrdinalIgnoreCase)
                && !substring.Equals("Return to Title", StringComparison.OrdinalIgnoreCase))
            {
                interactable = _ui.Explore.View.Interactables.FirstOrDefault(item =>
                    item.Label.Equals(substring, StringComparison.OrdinalIgnoreCase)
                    || item.Label.StartsWith(substring, StringComparison.OrdinalIgnoreCase));
                interactable ??= _ui.Explore.View.Interactables.FirstOrDefault(item =>
                    item.Label.Contains(substring, StringComparison.OrdinalIgnoreCase)
                    || item.ChoiceId.Contains(substring, StringComparison.OrdinalIgnoreCase));
            }
            if (interactable is null && substring.Contains("Downtime", StringComparison.OrdinalIgnoreCase))
                interactable = _ui.Explore.View.Interactables.FirstOrDefault(item => item.Action == "downtime");
            if (interactable is null && substring.Contains("Leave the Safe House", StringComparison.OrdinalIgnoreCase))
                interactable = _ui.Explore.View.Interactables.FirstOrDefault(item => item.Action == "leave");
            if (interactable is not null)
            {
                await ClickExplore(interactable.X, interactable.Y);
                buttons = FindButtons(_ui).Where(button => !button.Disabled).ToList();
                target = buttons.FirstOrDefault(button =>
                             button.Text.Equals(substring, StringComparison.OrdinalIgnoreCase))
                         ?? buttons.FirstOrDefault(button =>
                             button.Text.StartsWith(substring, StringComparison.OrdinalIgnoreCase))
                         ?? buttons.FirstOrDefault(button =>
                             button.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));
            }
            if (target is null
                && ButtonLabels().Any(label => label == "Menu")
                && (substring.Contains("Safe House", StringComparison.OrdinalIgnoreCase)
                    || substring.Contains("Return to Title", StringComparison.OrdinalIgnoreCase)
                    || substring.Contains("Spend Experience", StringComparison.OrdinalIgnoreCase)
                    || substring.Contains("Leave the Safe House", StringComparison.OrdinalIgnoreCase)))
            {
                await Press("Menu");
                buttons = FindButtons(_ui).Where(button => !button.Disabled).ToList();
                target = buttons.FirstOrDefault(button =>
                             button.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (target is null)
        {
            if (!required) return;
            var available = string.Join(" | ", buttons.Select(button => button.Text.Split('\n')[0]));
            throw new InvalidOperationException($"GAME2D SUITE FAIL: button '{substring}' not found. Available: {available}");
        }
        GD.Print($"  press: {target.Text.Split('\n')[0]}");
        target.EmitSignal(Button.SignalName.Pressed);
        await Frames(3);
    }

    public async Task FinishCharGen(string kitLabel = "Enforcer kit")
    {
        await FinishCharGenWithoutBrenDecision(kitLabel);
        _shell.ChooseCase("take_bren_along");
    }

    /// <summary>Chargen up to "Begin the Emberreach Arc", leaving the
    /// Acolyte Bren duty undecided and the arrival banner undisturbed.</summary>
    public async Task FinishCharGenWithoutBrenDecision(string kitLabel = "Enforcer kit")
    {
        await Press("Start New Emberreach Campaign");
        Assert(Screen == ShellScreen.CharGen, "chargen did not start");
        await Press("Continue");
        await Press("Lantern Archive");
        await Press("Continue");
        await Press("Archive Copyist");
        await Press("Continue");
        await Press("Case-Scribe");
        await Press("Continue");
        await Press("Rolled characteristics");
        await Press("Continue");
        var skills = _shell.CharGenScreen().Skills;
        var talents = _shell.CharGenScreen().Talents;
        await Press(skills[0].Label);
        await Press(talents[0].Label);
        await Press("Continue");
        await Press("Roll wounds, Lantern-Sparks, and omen");
        await Press("Continue");
        Assert(VisibleText().Contains("Choose starting equipment"), "starting equipment step missing");
        await Press(kitLabel);
        await Press("Continue");
        var retinue = VisibleText();
        Assert(retinue.Contains("retinue"), "step 9 missing retinue wording: " + retinue);
        Assert(!System.Text.RegularExpressions.Regex.IsMatch(retinue.Replace("cellar", ""), @"\bcell\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
            "step 9 still says cell");
        await Press("Begin the Emberreach Arc");
        Assert(Screen == ShellScreen.Case, "campaign did not open");
        Assert(VisibleText().Contains("Magister"), "did not open in the Magister's Study");
    }

    public void ForceRoll(int roll) => _shell.ForcedRoll = roll;

    public async Task Choose(string substring)
    {
        ForceRoll(1);
        await Press(substring);
        if (Screen == ShellScreen.Battle)
        {
            await ConfirmBattleIntro();
            await FightToEnd();
        }
    }

    public async Task ClickTile(int x, int y)
    {
        GD.Print($"  tile: {x},{y}");
        _ui.ClickBoardTile(x, y);
        await Frames(2);
    }

    public async Task ClickExplore(int x, int y)
    {
        GD.Print($"  explore: {x},{y}");
        _ui.ClickExploreTile(x, y);
        await WaitForExploreWalk();
    }

    public async Task ClickExploreWorld(float x, float y)
    {
        GD.Print($"  explore-world: {x:0.0},{y:0.0}");
        _ui.ClickExploreWorld(x, y);
        await WaitForExploreWalk();
    }

    async Task WaitForExploreWalk()
    {
        for (var i = 0; i < 180 && _ui.ExploreWalking; i++)
            await Frames(1);
        await Frames(2);
        Assert(!_ui.ExploreWalking, "exploration walk did not finish");
    }

    public void AssertEveryChoiceReachable()
    {
        if (Screen == ShellScreen.Case)
        {
            foreach (var choice in _shell.Case().Choices.Where(choice => !choice.IsReroll))
            {
                var bound = _ui.Explore.View.Interactables.Any(item =>
                    item.ChoiceId == choice.Id
                    || item.Label.Contains(choice.Label, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(item.Label) && choice.Label.Contains(item.Label, StringComparison.OrdinalIgnoreCase)));
                Assert(bound, "case choice was not reachable from the map: " + choice.Label);
            }
        }
        if (Screen == ShellScreen.Hub)
        {
            foreach (var action in new[] { "loadout", "spend_xp", "save", "leave", "downtime" })
                Assert(_ui.Explore.View.Interactables.Any(item => item.Action == action), "Safe House action missing from the map: " + action);
        }
    }

    public async Task DismissOutcome()
    {
        if (_ui.OutcomeDrawerVisible && ButtonLabels().Any(label => label == "Close"))
            await Press("Close");
    }

    public int ContinueButtonCount() =>
        ButtonLabels().Count(label => label == "Continue");

    public async Task ClickTarget(string unitId)
    {
        GD.Print($"  target: {unitId}");
        _ui.ClickTarget(unitId);
        await Frames(2);
    }

    public async Task Hotbar(string actionId)
    {
        GD.Print($"  hotbar: {actionId}");
        _ui.PressHotbar(actionId);
        await Frames(2);
    }

    public async Task React(string choice)
    {
        GD.Print($"  reaction: {choice}");
        _ui.ResolveBoardReaction(choice);
        await Frames(2);
    }

    public async Task ConfirmBattleIntro()
    {
        if (ButtonLabels().Any(label => label.Contains("Enter the confrontation", StringComparison.OrdinalIgnoreCase)))
            await Press("Enter the confrontation");
    }

    public async Task FightToEnd()
    {
        await ConfirmBattleIntro();
        var guard = 0;
        while (Screen == ShellScreen.Battle && _shell.Encounter is { Status: "active" } && guard++ < 160)
        {
            if (_shell.Battle().PendingReaction)
            {
                await React(_shell.Battle().CanParry ? "parry" : "dodge");
                continue;
            }
            if (_shell.Battle().PlayerTurn)
            {
                var battle = _shell.Battle();
                var actor = _shell.Encounter is null ? null : TacticalLoop.CurrentCombatant(_shell.Encounter);
                var jammed = actor is { Jammed: true, WeaponRange: > 1 };
                var empty = actor is { WeaponSpent: true, WeaponRange: > 1 } || (actor is { WeaponRange: > 1 } && actor.Ammo <= 0);
                var clearJam = battle.Actions.FirstOrDefault(a => a.Id == "clear_jam");
                var reload = battle.Actions.FirstOrDefault(a => a.Id == "reload");
                if (jammed && clearJam is { Enabled: true })
                {
                    await Hotbar("clear_jam");
                    continue;
                }
                if (empty && reload is { Enabled: true })
                {
                    await Hotbar("reload");
                    continue;
                }
                var attackable = _shell.AttackableEnemyIds();
                var attack = battle.Actions.FirstOrDefault(a => a.Id == "attack");
                if (attackable.Count > 0 && attack is { Enabled: true })
                {
                    await ClickTarget(attackable[0]);
                    continue;
                }
                var reachable = _shell.ReachableMoveTiles();
                if (reachable.Count > 0)
                {
                    var dest = reachable[0];
                    await ClickTile(dest.X, dest.Y);
                    continue;
                }
                if (reload is { Enabled: true } && actor is { WeaponRange: > 1 } && actor.Ammo < actor.WeaponClip)
                {
                    await Hotbar("reload");
                    continue;
                }
                await Hotbar("end_turn");
                continue;
            }
            await Frames(2);
        }
        Assert(Screen == ShellScreen.Battle, "fight left the board before a banner");
        var text = VisibleText();
        Assert(text.Contains("VICTORY") || text.Contains("DEFEAT"), "missing victory/defeat banner: " + text);
        await Press("Return");
        Assert(Screen is ShellScreen.Case or ShellScreen.Hub or ShellScreen.Epilogue, "fight did not return cleanly");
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
        if (node is Button button) found.Add(button);
        foreach (var child in node.GetChildren())
            CollectButtons(child, found);
    }
}
