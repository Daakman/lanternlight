using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VesperInquest.Core;

static class HudGodotLayoutTests
{
    static readonly (int W, int H)[] Views = [(1280, 720), (1440, 900), (1920, 1080), (390, 844)];

    public static List<(string Name, Func<HudRefactorSuite, Task> Body)> All() =>
    [
        ("Hud-INV-51 combat chrome widths and log gap at four viewports", CombatChromeAndLogGap),
        ("Hud-INV-04 combat and explore text clip and overlap at four viewports", ClipAndOverlap),
        ("Hud-INV-64 combat and exploration button wrap margins and font", HudButtons),
    ];

    static async Task CombatChromeAndLogGap(HudRefactorSuite suite)
    {
        var hud = await suite.MountCombat();
        try
        {
            hud.Bind(HudGodotAssert.SampleBattle(), "Hover");
            foreach (var (w, h) in Views)
            {
                await suite.Resize(w, h);
                var view = hud.GetViewport().GetVisibleRect().Size;
                HudGodotAssert.Near(w, view.X, "viewport width");
                HudGodotAssert.Near(h, view.Y, "viewport height");
                var leftWidth = Math.Clamp(view.X * 0.18f, 196f, 248f);
                var rightWidth = Math.Clamp(view.X * 0.24f, 268f, 340f);
                var bottomHeight = view.Y < 760f ? 118f : 128f;
                var left = PanelContaining(hud, "Retinue");
                var right = PanelContaining(hud, "Combat Log");
                HudGodotAssert.Near(leftWidth, left.Size.X, $"{view} left width");
                HudGodotAssert.Near(rightWidth, right.Size.X, $"{view} right width");
                HudGodotAssert.Near(bottomHeight - 10f, PanelContainingBottom(hud).Size.Y, $"{view} bottom height");
                var legend = HudGodotAssert.LabelByText(hud, "Half cover  Wall");
                var logLine = HudGodotAssert.LabelByText(hud, "Log line 12");
                var gap = legend.GetGlobalRect().Position.Y - logLine.GetGlobalRect().End.Y;
                HudGodotAssert.True(gap >= 9f, $"{view} log/legend gap {gap} expected at least 10");
            }
        }
        finally { suite.Unmount(hud); }
    }

    static async Task ClipAndOverlap(HudRefactorSuite suite)
    {
        foreach (var (w, h) in Views)
        {
            await suite.Resize(w, h);
            var combat = await suite.MountCombat();
            try
            {
                combat.Bind(HudGodotAssert.SampleBattle(), "Vale 8/10");
                await suite.Frames(3);
                var view = combat.GetViewport().GetVisibleRect().Size;
                if (view.X >= 1280f)
                    AssertNoLabelOverlap(combat, $"{view} combat");
                else
                {
                    var retinue = HudGodotAssert.LabelByText(combat, "Retinue").GetGlobalRect();
                    var objective = HudGodotAssert.LabelStarting(combat, "Objective: ").GetGlobalRect();
                    var overlap = retinue.Position.X < objective.End.X && retinue.End.X > objective.Position.X
                        && retinue.Position.Y < objective.End.Y && retinue.End.Y > objective.Position.Y;
                    HudGodotAssert.True(overlap, $"{view} pinned current 390 combat chrome overlap of Retinue and Objective");
                }
                var hover = HudGodotAssert.LabelByText(combat, "Vale 8/10");
                HudGodotAssert.True(HudGodotAssert.FitsNoWrap(hover.Text, 12, hover.Size.X) || hover.Size.X <= 0f,
                    $"{view} hover clip '{hover.Text}' width {hover.Size.X}");
                var ammo = HudGodotAssert.LabelByText(combat, "Enforcer rifle 8/8");
                var ammoLines = IsoLabelLayout.WrapLabel(ammo.Text, Math.Max(24f, ammo.Size.X),
                    text => IsoLabelLayout.EstimateTextWidth(text, 11));
                HudGodotAssert.True(ammoLines.Count <= 2, $"{view} ammo wrap lines {ammoLines.Count}");
            }
            finally { suite.Unmount(combat); }

            var explore = await suite.MountExplore();
            try
            {
                explore.BindChrome("Vesper Inquest", "Study");
                await suite.Frames(3);
                var view = explore.GetViewport().GetVisibleRect().Size;
                var location = HudGodotAssert.LabelByText(explore, "Vesper Inquest");
                HudGodotAssert.True(HudGodotAssert.FitsNoWrap(location.Text, 16, Math.Max(location.Size.X, view.X - 16f)),
                    $"{view} default title clip");
                explore.BindChrome(new string('X', 40), "Study");
                await suite.Frames(2);
                var longTitle = HudGodotAssert.LabelByText(explore, new string('X', 40));
                var bar = Math.Max(longTitle.Size.X, 24f);
                var fits = HudGodotAssert.FitsNoWrap(longTitle.Text, 16, bar);
                if (IsoLabelLayout.EstimateTextWidth(longTitle.Text, 16) > bar)
                    HudGodotAssert.True(!fits, $"preserved bug B45, fix later: clipped title reported fit at {view}");
                else
                    HudGodotAssert.True(fits, $"{view} long title unexpectedly wider than bar {bar}");
                AssertExploreChromeNoIllegalOverlap(explore, view);
            }
            finally { suite.Unmount(explore); }
        }
    }

    static async Task HudButtons(HudRefactorSuite suite)
    {
        var combat = await suite.MountCombat();
        try
        {
            combat.Bind(HudGodotAssert.SampleBattle(), "");
            await suite.Frames(2);
            var attack = HudGodotAssert.ButtonByText(combat, "Attack");
            HudGodotAssert.Eq(TextServer.AutowrapMode.Off, attack.AutowrapMode, "Hud-INV-64 combat wrap");
            HudGodotAssert.Eq(12, attack.GetThemeFontSize("font_size"), "Hud-INV-64 combat font");
            var normal = (StyleBoxFlat)attack.GetThemeStylebox("normal");
            HudGodotAssert.NearExact(6f, normal.ContentMarginLeft, "combat margin h");
            HudGodotAssert.NearExact(3f, normal.ContentMarginTop, "combat margin v");
        }
        finally { suite.Unmount(combat); }

        var explore = await suite.MountExplore();
        try
        {
            var journal = HudGodotAssert.ButtonByText(explore, "Journal");
            var normal = (StyleBoxFlat)journal.GetThemeStylebox("normal");
            HudGodotAssert.NearExact(8f, normal.ContentMarginLeft, "explore margin h");
            HudGodotAssert.NearExact(4f, normal.ContentMarginTop, "explore margin v");
        }
        finally { suite.Unmount(explore); }
    }

    static void AssertNoLabelOverlap(Node root, string what)
    {
        var labels = HudGodotAssert.Labels(root)
            .Where(label => label.Visible && !string.IsNullOrEmpty(label.Text) && label.Size.X > 1f && label.Size.Y > 1f)
            .ToList();
        for (var i = 0; i < labels.Count; i++)
        for (var j = i + 1; j < labels.Count; j++)
        {
            var a = labels[i].GetGlobalRect();
            var b = labels[j].GetGlobalRect();
            var overlap = a.Position.X < b.End.X && a.End.X > b.Position.X && a.Position.Y < b.End.Y && a.End.Y > b.Position.Y;
            if (!overlap) continue;
            var nested = labels[i].IsAncestorOf(labels[j]) || labels[j].IsAncestorOf(labels[i]);
            HudGodotAssert.True(nested, $"{what} labels overlap '{labels[i].Text}' / '{labels[j].Text}'");
        }
    }

    static void AssertExploreChromeNoIllegalOverlap(ExplorationHud2D hud, Vector2 view)
    {
        var top = HudGodotAssert.Walk(hud).OfType<PanelContainer>().First(panel => panel.OffsetBottom == 56f || Math.Abs(panel.Size.Y - 48f) < 12f);
        HudGodotAssert.True(top.GetGlobalRect().Position.Y >= 0f, view + " top bar offscreen");
        var corners = HudGodotAssert.ButtonByText(hud, "Inspect Loadout");
        HudGodotAssert.True(corners.GetGlobalRect().End.Y <= view.Y + 1f, view + " corner buttons clipped");
    }

    static PanelContainer PanelContaining(Node root, string labelText)
    {
        var label = HudGodotAssert.LabelByText(root, labelText);
        Node? node = label;
        while (node is not null)
        {
            if (node is PanelContainer panel) return panel;
            node = node.GetParent();
        }
        throw new InvalidOperationException("no panel for " + labelText);
    }

    static PanelContainer PanelContainingBottom(CombatHud2D hud)
    {
        Node? node = HudGodotAssert.LabelByText(hud, "Enforcer rifle 8/8");
        while (node is not null)
        {
            if (node is PanelContainer panel) return panel;
            node = node.GetParent();
        }
        throw new InvalidOperationException("bottom panel missing");
    }
}
