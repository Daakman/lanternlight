using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

/// <summary>
/// Drives one running Shell.tscn through the real Godot UI: buttons,
/// labels, and the underlying GameShell. Used by EmberreachPlaythroughSuite.
/// </summary>
public sealed class ShellUiHarness : IDisposable
{
    readonly Shell _shellUi;
    readonly SceneTree _tree;
    readonly GameShell _shell;
    bool _disposed;

    static FieldInfo Field(object o, string name) =>
        o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;

    public GameShell Shell => _shell;
    public ShellScreen Screen => _shell.Screen;
    public string StatusText => ((Label)Field(_shellUi, "_status").GetValue(_shellUi)!).Text;
    public string ErrorText => ((Label)Field(_shellUi, "_error").GetValue(_shellUi)!).Text;

    public static async Task<ShellUiHarness> Boot(Node parent)
    {
        var ui = GD.Load<PackedScene>("res://Shell.tscn").Instantiate<Shell>();
        parent.AddChild(ui);
        var harness = new ShellUiHarness(parent, ui);
        await harness.Frames(4);
        return harness;
    }

    ShellUiHarness(Node parent, Shell ui)
    {
        _tree = parent.GetTree();
        _shellUi = ui;
        _shell = (GameShell)Field(ui, "_shell").GetValue(ui)!;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (GodotObject.IsInstanceValid(_shellUi))
        {
            _shellUi.GetParent()?.RemoveChild(_shellUi);
            _shellUi.QueueFree();
        }
    }

    public async Task Frames(int n = 2)
    {
        for (var i = 0; i < n; i++)
            await new SignalAwaiter(_tree, SceneTree.SignalName.ProcessFrame, _shellUi);
    }

    public void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException("EMBERREACH SUITE FAIL: " + msg);
    }

    public string VisibleText()
    {
        var bits = new List<string> { StatusText, ErrorText };
        CollectText(_shellUi, bits);
        return string.Join("\n", bits.Where(line => !string.IsNullOrWhiteSpace(line)));
    }

    public List<string> ButtonLabels() =>
        FindButtons(_shellUi).Select(button => button.Text).Where(text => !string.IsNullOrWhiteSpace(text)).ToList();

    public async Task Press(string substring, bool required = true)
    {
        var buttons = FindButtons(_shellUi).Where(button => !button.Disabled).ToList();
        var target = buttons.FirstOrDefault(button =>
                         button.Text.Equals(substring, StringComparison.OrdinalIgnoreCase))
                     ?? buttons.FirstOrDefault(button =>
                         button.Text.StartsWith(substring, StringComparison.OrdinalIgnoreCase))
                     ?? buttons.FirstOrDefault(button =>
                         button.Text.Contains(substring, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            if (!required) return;
            var available = string.Join(" | ", buttons.Select(button => button.Text.Split('\n')[0]));
            throw new InvalidOperationException($"EMBERREACH SUITE FAIL: button '{substring}' not found. Available: {available}");
        }
        GD.Print($"  press: {target.Text.Split('\n')[0]}");
        target.EmitSignal(Button.SignalName.Pressed);
        await Frames(3);
    }

    public async Task FinishCharGen(string kitLabel = "Enforcer kit")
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
        _shell.ChooseCase("take_bren_along");
    }

    public void ForceRoll(int roll) => _shell.ForcedRoll = roll;

    public async Task Choose(string substring)
    {
        ForceRoll(1);
        await Press(substring);
        if (Screen == ShellScreen.Battle)
            await FightToEnd();
    }

    public async Task FightToEnd()
    {
        var guard = 0;
        while (Screen == ShellScreen.Battle && _shell.Encounter is { Status: "active" } && guard++ < 160)
        {
            if (_shell.Battle().PendingReaction)
            {
                await Press(_shell.Battle().CanParry ? "Parry" : "Dodge");
                continue;
            }
            if (_shell.Battle().PlayerTurn)
            {
                var battle = _shell.Battle();
                var actor = _shell.Encounter is null ? null : TacticalLoop.CurrentCombatant(_shell.Encounter);
                var jammed = actor is { Jammed: true, WeaponRange: > 1 };
                var empty = actor is { WeaponSpent: true, WeaponRange: > 1 } || (actor is { WeaponRange: > 1 } && actor.Ammo <= 0);
                if (jammed && battle.Actions.Any(action => action.Id == "clear_jam" && action.Enabled))
                {
                    await Press("Clear Jam");
                    continue;
                }
                if (empty && battle.Actions.Any(action => action.Id == "reload" && action.Enabled))
                {
                    await Press("Reload");
                    continue;
                }
                var attackable = _shell.AttackableEnemyIds();
                var attack = FindButtons(_shellUi).FirstOrDefault(button =>
                    !button.Disabled && button.Text.StartsWith("Attack", StringComparison.OrdinalIgnoreCase));
                if (attackable.Count > 0 && attack is not null)
                {
                    attack.EmitSignal(Button.SignalName.Pressed);
                    await Frames(2);
                    continue;
                }
                await Press("End Turn");
                continue;
            }
            await Frames(2);
        }
        Assert(Screen == ShellScreen.Battle, "fight left the grid before a banner");
        var text = VisibleText();
        Assert(text.Contains("VICTORY") || text.Contains("DEFEAT"), "missing victory/defeat banner: " + text);
        await Press("Return");
        Assert(Screen is ShellScreen.Case or ShellScreen.Hub or ShellScreen.Epilogue, "fight did not return cleanly");
    }

    static void CollectText(Node node, List<string> bits)
    {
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
        if (node is Button button) found.Add(button);
        foreach (var child in node.GetChildren())
            CollectButtons(child, found);
    }
}
