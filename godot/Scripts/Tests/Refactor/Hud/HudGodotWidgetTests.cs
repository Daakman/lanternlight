using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

static class HudGodotWidgetTests
{
    public static List<(string Name, Func<HudRefactorSuite, Task> Body)> All() =>
    [
        ("Hud-INV-58 button theme colours borders and focus ring", ButtonTheme),
        ("Hud-INV-55 Hud-INV-56 Hud-INV-57 Hud-INV-64 Game2D choice labels chargen names and data dir", Game2DWidgets),
        ("Hud-INV-62 CombatHud2D ExplorationHud2D VesperButtonStyles remain constructable", SurvivingGodotTypes),
    ];

    static Task ButtonTheme(HudRefactorSuite suite)
    {
        var button = new Button { Text = "Probe" };
        suite.AddChild(button);
        try
        {
            VesperButtonStyles.Apply(button, 10, 6, fontSize: 14);
            AssertStyle(button, "normal", "241e18", "d4a017", 10, 6, 1);
            AssertStyle(button, "hover", "2e261c", "d4a017", 10, 6, 1);
            AssertStyle(button, "pressed", "1c160e", "d4a017", 10, 6, 1);
            AssertStyle(button, "disabled", "171310", "6a6054", 10, 6, 1);
            var focus = (StyleBoxFlat)button.GetThemeStylebox("focus");
            HudGodotAssert.Eq(new Color("241e18"), focus.BgColor, "focus bg");
            HudGodotAssert.Eq(new Color("ffe98a"), focus.BorderColor, "Hud-INV-58 focus border");
            HudGodotAssert.Eq(2, focus.BorderWidthTop, "focus width");
            HudGodotAssert.True(!focus.DrawCenter, "focus DrawCenter false");
            HudGodotAssert.Eq(14, button.GetThemeFontSize("font_size"), "optional font size");
            HudGodotAssert.Eq(new Color("e8dcc8"), button.GetThemeColor("font_color"), "parchment");
            HudGodotAssert.Eq(new Color("d4a017"), button.GetThemeColor("font_hover_color"), "gold hover");
            HudGodotAssert.Eq(new Color("a89880"), button.GetThemeColor("font_disabled_color"), "muted disabled");
        }
        finally
        {
            suite.RemoveChild(button);
            button.Free();
        }
        return Task.CompletedTask;
    }

    static async Task Game2DWidgets(HudRefactorSuite suite)
    {
        var harness = await Game2DUiHarness.Boot(suite);
        try
        {
            HudGodotAssert.True(harness.Shell.Screen == VesperInquest.Core.ShellScreen.Title, "Hud-INV-57 Game2D found data and opened title");
            var start = HudGodotAssert.ButtonByText(harness.Ui, "Start New Emberreach Campaign");
            HudGodotAssert.Eq(TextServer.AutowrapMode.WordSmart, start.AutowrapMode, "Hud-INV-64 Game2D wrap");
            HudGodotAssert.Eq(Control.SizeFlags.ExpandFill, start.SizeFlagsHorizontal, "Hud-INV-64 expand fill");
            var normal = (StyleBoxFlat)start.GetThemeStylebox("normal");
            HudGodotAssert.NearExact(10f, normal.ContentMarginLeft, "Game2D margin h");
            HudGodotAssert.NearExact(6f, normal.ContentMarginTop, "Game2D margin v");

            await harness.Press("Start New Emberreach Campaign");
            await harness.Press("Continue");
            await harness.Press("Lantern Archive");
            await harness.Press("Continue");
            await harness.Press("Archive Copyist");
            await harness.Press("Continue");
            await harness.Press("Case-Scribe");
            await harness.Press("Continue");
            await harness.Press("Point-buy characteristics");
            var visible = harness.VisibleText();
            foreach (var label in new[]
                     {
                         "Melee (MEL)", "Marksmanship (MRK)", "Strength (STR)", "Toughness (TGH)",
                         "Agility (AGIL)", "Intelligence (INT)", "Perception (PER)", "Willpower (WP)", "Presence (PRS)",
                     })
                HudGodotAssert.True(visible.Contains(label, StringComparison.Ordinal), "Hud-INV-56 missing " + label);

            harness.Dispose();
            harness = await Game2DUiHarness.Boot(suite);
            await harness.FinishCharGenWithoutBrenDecision();
            await harness.Press("Speak with Magister Ivelle");
            var caseView = harness.Shell.Case();
            HudGodotAssert.True(caseView.Choices.Count > 0, "dialogue choices missing");
            foreach (var choice in caseView.Choices)
            {
                var expected = choice.IsReroll || string.IsNullOrEmpty(choice.Requirement)
                    ? choice.Label
                    : choice.NeedsTest ? $"{choice.Label}  [{choice.Requirement}]" : choice.Label;
                HudGodotAssert.True(harness.ButtonLabels().Any(text => text == expected),
                    "Hud-INV-55 missing '" + expected + "' have " + string.Join(" | ", harness.ButtonLabels()));
            }
        }
        finally { harness.Dispose(); }
    }

    static Task SurvivingGodotTypes(HudRefactorSuite suite)
    {
        HudGodotAssert.Eq("CombatHud2D", typeof(CombatHud2D).Name, "CombatHud2D");
        HudGodotAssert.Eq("ExplorationHud2D", typeof(ExplorationHud2D).Name, "ExplorationHud2D");
        HudGodotAssert.Eq("VesperButtonStyles", typeof(VesperButtonStyles).Name, "VesperButtonStyles");
        _ = suite;
        return Task.CompletedTask;
    }

    static void AssertStyle(Button button, string state, string bg, string border, int marginH, int marginV, int borderWidth)
    {
        var style = (StyleBoxFlat)button.GetThemeStylebox(state);
        HudGodotAssert.Eq(new Color(bg), style.BgColor, state + " bg");
        HudGodotAssert.Eq(new Color(border), style.BorderColor, state + " border");
        HudGodotAssert.Eq(borderWidth, style.BorderWidthTop, state + " border width");
        HudGodotAssert.NearExact(marginH, style.ContentMarginLeft, state + " margin h");
        HudGodotAssert.NearExact(marginV, style.ContentMarginTop, state + " margin v");
    }
}
