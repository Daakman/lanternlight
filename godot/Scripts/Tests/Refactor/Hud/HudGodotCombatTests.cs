using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VesperInquest.Core;

static class HudGodotCombatTests
{
    public static List<(string Name, Func<HudRefactorSuite, Task> Body)> All() =>
    [
        ("Hud-INV-32 Hud-INV-33 Hud-INV-34 Hud-INV-35 B30 hotbar order hide and Overwatch", HotbarOrder),
        ("Hud-INV-36 first six hotbar actions sit on the first row", HotbarSplit),
        ("Hud-INV-37 combat log drops take-a-turn lines and caps at 12", CombatLog),
        ("Hud-INV-38 Hud-INV-39 roster allies then living foes with action pips", Roster),
        ("Hud-INV-40 Hud-INV-41 objective keep-together and budget line", ObjectiveAndBudget),
        ("Hud-INV-42 Hud-INV-43 ammo wrap two lines and hover wrap off", AmmoAndHoverWrap),
        ("Hud-INV-50 OverlayReserve clamp matches CombatHud2D", OverlayReserve),
        ("Hud-INV-52 leave visible after defeat and cleared by ClearBattleResult", LeaveButton),
        ("Hud-INV-53 reaction modal buttons and enable flags", ReactionModal),
        ("Hud-INV-54 ShowPowerPicker Cast labels and empty picker keeps hotbar", PowerPicker),
        ("Hud-INV-65 Hud-INV-66 Hud-INV-67 transition defaults legend and BindExploration", TransitionAndLegend),
        ("Hud-BQ-12 combat HUD leaves Layer at the engine default 1", CombatLayer),
    ];

    static async Task HotbarOrder(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            hud.Bind(HudGodotAssert.SampleBattle(), "hover");
            await suite.Frames(2);
            var labels = hud.HotbarLabels().ToArray();
            HudGodotAssert.Eq(
                "Attack | Aim | Reload | Overwatch [1] | Disengage | Focus Power | Drop Ward | End Turn",
                string.Join(" | ", labels),
                "preserved bug B30, fix later: hotbar labels");
            HudGodotAssert.True(!labels.Any(label => label.Contains("Volley") || label.Contains("Sweep") || label.Contains("Clear Jam")),
                "preserved bug B30, fix later: burst/jam stayed hidden");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task HotbarSplit(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            var battle = HudGodotAssert.SampleBattle();
            battle.Actions.RemoveAll(action => action.Id.StartsWith("use_power:", StringComparison.Ordinal)
                || action.Id.StartsWith("end_sustain:", StringComparison.Ordinal));
            battle.Actions.First(action => action.Id == "semi_burst").Reason = "";
            battle.Actions.First(action => action.Id == "semi_burst").Enabled = true;
            battle.Actions.First(action => action.Id == "full_burst").Reason = "";
            battle.Actions.First(action => action.Id == "full_burst").Enabled = true;
            battle.Actions.First(action => action.Id == "clear_jam").Reason = "";
            battle.Actions.First(action => action.Id == "clear_jam").Enabled = true;
            hud.Bind(battle, "");
            await suite.Frames(2);
            var rows = HudGodotAssert.Walk(hud).OfType<HBoxContainer>()
                .Select(row => row.GetChildren().OfType<Button>().Select(button => button.Text).ToArray())
                .Where(texts => texts.Length > 0)
                .ToList();
            HudGodotAssert.True(rows.Count >= 2, "expected two hotbar rows, got " + rows.Count);
            HudGodotAssert.Eq(6, rows[0].Length, "Hud-INV-36 first row count");
            HudGodotAssert.Eq("Attack", rows[0][0], "first hotbar button");
            HudGodotAssert.Eq("End Turn", rows[1][^1], "last hotbar button");
            HudGodotAssert.Eq(rows[0].Length + rows[1].Length, hud.HotbarLabels().Count, "HotbarLabels concatenates rows");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task CombatLog(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            hud.Bind(HudGodotAssert.SampleBattle(), "");
            await suite.Frames(2);
            var texts = HudGodotAssert.Labels(hud).Select(label => label.Text).ToList();
            HudGodotAssert.True(texts.Contains("Opening shots"), "combat log header missing");
            HudGodotAssert.True(!texts.Any(text => text.Contains(" takes a turn.", StringComparison.Ordinal)),
                "Hud-INV-37 take-a-turn line leaked");
            var logLines = texts.Where(text => text.StartsWith("Log line ", StringComparison.Ordinal)).ToList();
            HudGodotAssert.Eq(12, logLines.Count, "Hud-INV-37 cap");
            HudGodotAssert.Eq("Log line 1", logLines[0], "first kept log line");
            HudGodotAssert.Eq("Log line 12", logLines[^1], "twelfth kept log line");
            HudGodotAssert.True(!texts.Contains("Log line 13"), "thirteenth log line shown");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task Roster(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            hud.Bind(HudGodotAssert.SampleBattle(), "", new Dictionary<string, string> { ["ally"] = "Aimed" });
            await suite.Frames(2);
            var texts = HudGodotAssert.Labels(hud).Select(label => label.Text).ToList();
            HudGodotAssert.True(texts.Any(text => text == "Vale  Acolyte Vale\n8/10  8/8  ●●  Aimed"),
                "ally row: " + string.Join(" || ", texts.Where(text => text.Contains("Vale"))));
            HudGodotAssert.True(texts.Any(text => text == "Bren  Acolyte Bren\n0/9  ○○  DOWN"),
                "downed ally row");
            var foe = HudGodotAssert.ButtonByText(hud, "◎ Hauler  5/6");
            HudGodotAssert.True(!foe.Disabled, "living foe button");
            HudGodotAssert.True(!HudGodotAssert.Buttons(hud).Any(button => button.Text.Contains("Downed")),
                "dead foe omitted");
            var allyIndex = texts.FindIndex(text => text.StartsWith("Vale  ", StringComparison.Ordinal));
            var foeButtons = HudGodotAssert.Buttons(hud).Select(button => button.Text).ToList();
            HudGodotAssert.True(allyIndex >= 0 && foeButtons.Contains("◎ Hauler  5/6"), "roster order surfaces");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task ObjectiveAndBudget(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            var battle = HudGodotAssert.SampleBattle();
            battle.Objective = "Hold (north yard) then )spill";
            battle.HalfActionsLeft = 1;
            battle.ReactionAvailable = false;
            hud.Bind(battle, "tile");
            await suite.Frames(2);
            var objective = HudGodotAssert.LabelStarting(hud, "Objective: ");
            HudGodotAssert.Eq("Objective: Hold (north\u00A0yard) then )spill", objective.Text, "Hud-INV-40");
            var budget = HudGodotAssert.Labels(hud).Select(label => label.Text)
                .First(text => text.Contains("Half ready", StringComparison.Ordinal) || text.Contains("no Half", StringComparison.Ordinal));
            HudGodotAssert.Eq("2 Half  ·  Half ready / no Full / Reaction Spent", budget, "Hud-INV-41");
            battle.ActionBudget = "";
            hud.Bind(battle, "tile");
            await suite.Frames(2);
            HudGodotAssert.True(!HudGodotAssert.Labels(hud).Any(label => label.Text.Contains(" · ")),
                "empty budget still drew a budget line");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task AmmoAndHoverWrap(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            hud.Bind(HudGodotAssert.SampleBattle(), "Hover copy");
            await suite.Frames(2);
            var ammo = HudGodotAssert.LabelByText(hud, "Enforcer rifle 8/8");
            HudGodotAssert.Eq(TextServer.AutowrapMode.WordSmart, ammo.AutowrapMode, "Hud-INV-42 wrap");
            HudGodotAssert.Eq(2, ammo.MaxLinesVisible, "Hud-INV-42 max lines");
            var hover = HudGodotAssert.LabelByText(hud, "Hover copy");
            HudGodotAssert.Eq(TextServer.AutowrapMode.Off, hover.AutowrapMode, "Hud-INV-43");
        }
        finally { suite.Unmount(hud); }
    }

    static Task OverlayReserve(HudRefactorSuite suite)
    {
        HudGodotAssert.NearExact(460.8f, CombatHud2D.OverlayReserve(1280f), "1280 reserve");
        HudGodotAssert.NearExact(518.4f, CombatHud2D.OverlayReserve(1440f), "1440 reserve");
        HudGodotAssert.NearExact(520f, CombatHud2D.OverlayReserve(1920f), "1920 reserve");
        HudGodotAssert.NearExact(380f, CombatHud2D.OverlayReserve(390f), "390 reserve");
        HudGodotAssert.NearExact(380f, CombatHud2D.OverlayReserve(0f), "zero reserve floor");
        return Task.CompletedTask;
    }

    static async Task LeaveButton(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            var battle = HudGodotAssert.SampleBattle();
            hud.Bind(battle, "");
            await suite.Frames(2);
            HudGodotAssert.True(!hud.LeaveVisible, "active battle hid leave");
            HudGodotAssert.True(hud.LeaveIgnoresMouse, "hidden leave ignores mouse");
            battle.Status = "won";
            battle.LeaveLabel = "Leave the yard";
            battle.StatusBanner = "Yard held";
            hud.Bind(battle, "");
            await suite.Frames(2);
            HudGodotAssert.True(hud.LeaveVisible, "Hud-INV-52 leave visible");
            HudGodotAssert.True(!hud.LeaveIgnoresMouse, "visible leave stops mouse");
            HudGodotAssert.Eq("Leave the yard", HudGodotAssert.ButtonByText(hud, "Leave the yard").Text, "leave label");
            hud.ClearBattleResult();
            HudGodotAssert.True(!hud.LeaveVisible, "ClearBattleResult hid leave");
            HudGodotAssert.True(hud.LeaveIgnoresMouse, "ClearBattleResult ignore");
            HudGodotAssert.True(HudGodotAssert.Labels(hud).All(label => label.Text != "Yard held"), "banner text cleared");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task ReactionModal(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            var battle = HudGodotAssert.SampleBattle();
            battle.PendingReaction = true;
            hud.Bind(battle, "");
            await suite.Frames(2);
            HudGodotAssert.Eq("A shot comes in.", HudGodotAssert.LabelByText(hud, "A shot comes in.").Text, "reaction prompt");
            var dodge = HudGodotAssert.ButtonByText(hud, "Dodge [Reaction]");
            var parry = HudGodotAssert.ButtonByText(hud, "Parry [Reaction]");
            var take = HudGodotAssert.ButtonByText(hud, "Take the Hit");
            HudGodotAssert.True(!dodge.Disabled, "dodge enabled");
            HudGodotAssert.True(parry.Disabled, "parry disabled");
            HudGodotAssert.True(!take.Disabled, "take the hit enabled");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task PowerPicker(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            hud.Bind(HudGodotAssert.SampleBattle(), "");
            await suite.Frames(2);
            var before = hud.HotbarLabels().ToArray();
            hud.ShowPowerPicker([]);
            await suite.Frames(1);
            HudGodotAssert.Eq(string.Join("|", before), string.Join("|", hud.HotbarLabels()),
                "empty picker left hotbar");
            hud.ShowPowerPicker(
            [
                new ShellBattleAction { Id = "use_power:lantern", Label = "Focus Lantern's Wrath", Enabled = true },
            ]);
            await suite.Frames(1);
            var labels = hud.HotbarLabels();
            HudGodotAssert.True(labels.Contains("Cast Lantern's Wrath"), "Hud-INV-54 cast label: " + string.Join("|", labels));
            HudGodotAssert.True(labels.Contains("Cancel"), "cancel missing");
            HudGodotAssert.True(!labels.Contains("Focus Power") || labels.Contains("Attack"), "first row kept");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task TransitionAndLegend(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            var battle = HudGodotAssert.SampleBattle();
            battle.Legend.Clear();
            hud.Bind(battle, "");
            await suite.Frames(2);
            HudGodotAssert.Eq("Half cover · Full cover · Wall · Reachable · Attackable",
                HudGodotAssert.LabelByText(hud, "Half cover · Full cover · Wall · Reachable · Attackable").Text,
                "Hud-INV-67 fallback legend");
            hud.ShowTransition("Narrative", "Hold", "Vale", "Legend", "Roster");
            await suite.Frames(2);
            HudGodotAssert.True(hud.TransitionVisible, "transition visible");
            HudGodotAssert.Eq("Confrontation", HudGodotAssert.LabelByText(hud, "Confrontation").Text, "transition title");
            HudGodotAssert.Eq("Enter the confrontation", HudGodotAssert.ButtonByText(hud, "Enter the confrontation").Text,
                "Hud-INV-65 default enter");
            HudGodotAssert.True(!HudGodotAssert.ButtonByText(hud, "Enter the confrontation").Disabled, "enter enabled");
            var body = HudGodotAssert.LabelStarting(hud, "Narrative");
            HudGodotAssert.Eq("Narrative\n\nObjective: Hold\n\nCallsigns: Vale\n\nLegend\n\nRoster", body.Text, "Hud-INV-66");
            hud.ShowTransition("N", "O", "C", "L", "R", "Step in", false);
            await suite.Frames(1);
            HudGodotAssert.Eq("Step in", HudGodotAssert.ButtonByText(hud, "Step in").Text, "custom enter");
            HudGodotAssert.True(HudGodotAssert.ButtonByText(hud, "Step in").Disabled, "enter disabled");
            hud.BindExploration("Safe House", "");
            await suite.Frames(2);
            HudGodotAssert.True(!hud.TransitionVisible, "BindExploration hid transition");
            HudGodotAssert.Eq("Hotspot · NPC · [Travel → Destination] · Retinue",
                HudGodotAssert.LabelByText(hud, "Hotspot · NPC · [Travel → Destination] · Retinue").Text,
                "Hud-INV-67 exploration legend");
            HudGodotAssert.Eq("Explore the room. Click a hotspot, NPC, or exit.",
                HudGodotAssert.LabelByText(hud, "Explore the room. Click a hotspot, NPC, or exit.").Text,
                "BindExploration turn");
        }
        finally { suite.Unmount(hud); }
    }

    static async Task CombatLayer(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            HudGodotAssert.Eq(1, hud.Layer, "Hud-BQ-12 combat layer default");
            var root = hud.GetNode<Control>("HudRoot");
            HudGodotAssert.Eq(Control.MouseFilterEnum.Ignore, root.MouseFilter, "HudRoot ignore");
        }
        finally { suite.Unmount(hud); }
    }
}
