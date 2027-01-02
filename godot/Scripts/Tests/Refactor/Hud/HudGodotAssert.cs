using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using VesperInquest.Core;

static class HudGodotAssert
{
    public static void Eq<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void True(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    public static void Near(float expected, float actual, string what)
    {
        if (Math.Abs(expected - actual) > 0.51f)
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void NearExact(float expected, float actual, string what)
    {
        if (Math.Abs(expected - actual) > 0.001f)
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static IEnumerable<Node> Walk(Node root)
    {
        yield return root;
        foreach (var child in root.GetChildren())
        foreach (var nested in Walk(child))
            yield return nested;
    }

    public static List<Label> Labels(Node root) =>
        Walk(root).OfType<Label>().ToList();

    public static List<Button> Buttons(Node root) =>
        Walk(root).OfType<Button>().ToList();

    public static Label LabelByText(Node root, string text) =>
        Labels(root).FirstOrDefault(label => label.Text == text)
        ?? throw new InvalidOperationException("missing label '" + text + "'");

    public static Label LabelStarting(Node root, string prefix) =>
        Labels(root).FirstOrDefault(label => label.Text.StartsWith(prefix, StringComparison.Ordinal))
        ?? throw new InvalidOperationException("missing label starting '" + prefix + "'");

    public static Button ButtonByText(Node root, string text) =>
        Buttons(root).FirstOrDefault(button => button.Text == text)
        ?? throw new InvalidOperationException("missing button '" + text + "' available: "
            + string.Join(" | ", Buttons(root).Select(button => button.Text)));

    public static bool FitsNoWrap(string text, int fontSize, float maxWidth) =>
        IsoLabelLayout.EstimateTextWidth(text, fontSize) <= maxWidth;

    public static BattleView SampleBattle()
    {
        var battle = new BattleView
        {
            MapId = "probe_map",
            MapName = "Probe Map",
            Width = 4,
            Height = 3,
            Status = "active",
            CurrentUnitId = "ally",
            PlayerTurn = true,
            HalfActionsLeft = 2,
            Intro = "Ash hangs over the yard.",
            Objective = "Hold the gate (north yard)",
            StatusBanner = "",
            TurnOrderStrip = "Vale then Foe",
            TurnPrompt = "",
            LeaveLabel = "Return to Case",
            CombatLogHeader = "Opening shots",
            ActionBudget = "2 Half",
            ReactionAvailable = true,
            LoadoutSummary = "Enforcer rifle 8/8",
            PendingReaction = false,
            CanDodge = true,
            CanParry = false,
            ReactionPrompt = "A shot comes in.",
        };
        battle.Legend.AddRange(["Half cover", "Wall"]);
        battle.Roster.Add(new ShellRosterRow
        {
            UnitId = "ally", Callsign = "Vale", Name = "Acolyte Vale",
            Wounds = 8, MaxWounds = 10, Ammo = "8/8", Alive = true, Active = true,
        });
        battle.Roster.Add(new ShellRosterRow
        {
            UnitId = "ally2", Callsign = "Bren", Name = "Acolyte Bren",
            Wounds = 0, MaxWounds = 9, Ammo = "", Alive = false, Active = false,
        });
        battle.Roster.Add(new ShellRosterRow
        {
            UnitId = "foe", Callsign = "Hauler", Name = "Night hauler",
            Wounds = 5, MaxWounds = 6, Alive = true, IsFoe = true, IsTarget = true,
        });
        battle.Roster.Add(new ShellRosterRow
        {
            UnitId = "deadfoe", Callsign = "Downed", Name = "Downed foe",
            Wounds = 0, MaxWounds = 6, Alive = false, IsFoe = true,
        });
        battle.CombatLog.Add("Vale takes a turn.");
        battle.CombatLog.Add("Hauler takes a turn.");
        for (var i = 1; i <= 14; i++)
            battle.CombatLog.Add("Log line " + i);
        battle.Actions.AddRange(
        [
            new ShellBattleAction { Id = "end_turn", Label = "End Turn", Cost = "0" },
            new ShellBattleAction { Id = "attack", Label = "Attack", Cost = "1" },
            new ShellBattleAction { Id = "semi_burst", Label = "Volley", Cost = "1", Enabled = false, Reason = "weapon cannot use that firing mode" },
            new ShellBattleAction { Id = "full_burst", Label = "Sweep", Cost = "2", Enabled = false, Reason = "weapon cannot use that firing mode" },
            new ShellBattleAction { Id = "clear_jam", Label = "Clear Jam", Cost = "1", Enabled = false, Reason = "weapon is not jammed" },
            new ShellBattleAction { Id = "aim", Label = "Aim", Cost = "1" },
            new ShellBattleAction { Id = "reload", Label = "Reload", Cost = "1" },
            new ShellBattleAction { Id = "stance", Label = "Stance", Cost = "1" },
            new ShellBattleAction { Id = "disengage", Label = "Disengage", Cost = "1" },
            new ShellBattleAction { Id = "use_power:lantern", Label = "Focus Lantern's Wrath", Cost = "1", Enabled = true },
            new ShellBattleAction { Id = "end_sustain:ward", Label = "Drop Ward", Cost = "0" },
        ]);
        return battle;
    }
}
