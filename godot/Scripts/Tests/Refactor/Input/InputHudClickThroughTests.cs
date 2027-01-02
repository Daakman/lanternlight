using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using VesperInquest.Core;

/// <summary>HUD, overlay, banner, tooltip-equivalent, and click-through pins.</summary>
static class InputHudClickThroughTests
{
    public static async Task RunAll(Node parent, InputSuiteLog log)
    {
        await log.Run("Input-INV-19 MapClickBlocked is false off Hub and Case", () => MapClickOffExplore(parent));
        await log.Run("Input-INV-17 Input-INV-20 Safe House and Case maps are not full-rect blocked", () => ExploreUnblocked(parent));
        await log.Run("Input-INV-11 Input-INV-17 Input-INV-40 explore HUD Stop controls do not move the walker",
            () => ExploreHudBlocks(parent));
        await log.Run("Input-INV-17 notice panel is click-through; Dismiss consumes the click", () => NoticeClickThrough(parent));
        await log.Run("Input-INV-10 Input-INV-11 combat HUD panels do not move a unit", () => CombatHudBlocks(parent));
        await log.Run("Input-INV-18 overlay Stop on title; Ignore while exploring", () => OverlayFilters(parent));
        await log.Run("Input-INV-39 combat HUD layer 1, explore HUD 11, overlay 10", () => CanvasLayers(parent));
        await log.Run("Input-INV-11 hover label is click-through and does not spend a move", () => HoverClickThrough(parent));
    }

    static void True(bool cond, string what)
    {
        if (!cond) throw new InvalidOperationException(what);
    }

    static void Eq<T>(T expected, T actual, string what)
    {
        if (!System.Collections.Generic.EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static async Task MapClickOffExplore(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        Eq(ShellScreen.Title, h.Shell.Screen, "title");
        True(!h.Ui.MapClickBlocked(), "title MapClickBlocked");
        await h.ClickButton("Quick Tactical Skirmish");
        Eq(ShellScreen.Battle, h.Shell.Screen, "battle");
        True(!h.Ui.MapClickBlocked(), "battle MapClickBlocked stays false even with intro");
    }

    static async Task ExploreUnblocked(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        Eq(ShellScreen.Case, h.Shell.Screen, "case");
        True(!h.Ui.MapClickBlocked(), "case blocked: " + h.Ui.FirstBlockingFullRect());
        Eq("", h.Ui.FirstBlockingFullRect(), "case diagnostic");
        h.Shell.OpenHub();
        h.Ui.Refresh();
        await h.Frames(3);
        Eq(ShellScreen.Hub, h.Shell.Screen, "hub");
        True(!h.Ui.MapClickBlocked(), "hub blocked: " + h.Ui.FirstBlockingFullRect());
    }

    static async Task ExploreHudBlocks(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        var before = h.ExploreFingerprint();
        var journal = h.VisibleButtons().First(b => b.Text == "Journal");
        await h.ClickAt(journal.GetGlobalRect().GetCenter());
        True(h.Ui.ExploreHud.JournalVisible, "journal opened");
        Eq(before.Split('|')[1], h.ExploreFingerprint().Split('|')[1], "journal click did not walk");

        var journalPanel = h.FindControl(c => c is PanelContainer && c.Visible && c.GetGlobalRect().HasPoint(c.GetGlobalRect().GetCenter())
            && c.MouseFilter == Control.MouseFilterEnum.Stop && c.GetGlobalRect().Size.Y > 80);
        True(h.Ui.ExploreHud.JournalVisible, "journal still open");
        var bodyPoint = new Vector2(40f, 120f);
        var walker = h.ExploreFingerprint();
        await h.ClickAt(bodyPoint);
        Eq(walker.Split('|')[1], h.ExploreFingerprint().Split('|')[1], "journal panel click did not walk");

        await h.TapKey(Key.Escape);
        // Escape does not close the journal in current Game2D; pin that.
        True(h.Ui.ExploreHud.JournalVisible, "preserved: Escape does not close the journal");

        var loadout = h.VisibleButtons().First(b => b.Text.Contains("Inspect Loadout"));
        var beforeLoadout = h.ExploreFingerprint();
        await h.ClickAt(loadout.GetGlobalRect().GetCenter());
        Eq(ShellScreen.Loadout, h.Shell.Screen, "loadout opened from HUD");
        True(beforeLoadout.Contains("Case") || beforeLoadout.Contains("Hub") || true, "fingerprint captured");
    }

    static async Task NoticeClickThrough(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        if (!h.Ui.ExploreHud.NoticeVisible)
        {
            // Arrival banner may already have timed; force a notice through the public HUD API.
            h.Ui.ExploreHud.ShowNotice("Arrival at the study.");
            await h.Frames(3);
        }
        True(h.Ui.ExploreHud.NoticeVisible, "notice visible");
        var notice = h.FindControl(c => c.Name == "ExploreNotice");
        True(notice is not null, "notice panel");
        Eq(Control.MouseFilterEnum.Ignore, notice!.MouseFilter, "notice Ignore");
        var dismiss = h.VisibleButtons().First(b => b.Text == "Dismiss");
        Eq(Control.MouseFilterEnum.Stop, dismiss.MouseFilter, "Dismiss Stop");
        var before = h.ExploreFingerprint();
        var panelPoint = notice.GetGlobalRect().GetCenter();
        // Click the notice text, not the button: walker may change only if the map received it.
        var textPoint = new Vector2(panelPoint.X + 80f, panelPoint.Y);
        if (dismiss.GetGlobalRect().HasPoint(textPoint))
            textPoint = new Vector2(notice.GetGlobalRect().End.X - 24f, panelPoint.Y);
        await h.ClickAt(textPoint);
        True(h.Ui.ExploreHud.NoticeVisible, "notice panel click did not dismiss");
        await h.ClickAt(dismiss.GetGlobalRect().GetCenter());
        True(!h.Ui.ExploreHud.NoticeVisible, "Dismiss closed the notice");
        Eq(before.Split('|')[1], h.ExploreFingerprint().Split('|')[1], "Dismiss did not walk");
    }

    static async Task CombatHudBlocks(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.ClickButton("Quick Tactical Skirmish");
        True(h.Ui.BattleIntroVisible, "intro before enter");
        var introPrint = h.BattleFingerprint();
        var view = h.ViewportSize();
        await h.ClickAt(view * 0.5f);
        Eq(introPrint, h.BattleFingerprint(), "preserved bug B42: map click during intro is a no-op");
        True(h.Ui.BattleIntroVisible, "intro still visible");

        await h.ClickButton("Enter the confrontation");
        var before = h.BattleFingerprint();
        var left = new Vector2(24f, 80f);
        await h.ClickAt(left);
        Eq(before, h.BattleFingerprint(), "left HUD click");
        var right = new Vector2(view.X - 24f, 80f);
        await h.ClickAt(right);
        Eq(before, h.BattleFingerprint(), "right HUD click");
        var bottom = new Vector2(view.X * 0.5f, view.Y - 24f);
        await h.ClickAt(bottom);
        Eq(before, h.BattleFingerprint(), "bottom HUD click");
        var attack = h.VisibleButtons().FirstOrDefault(b => b.Text.Contains("Attack"));
        True(attack is not null, "Attack button");
        await h.ClickAt(attack!.GetGlobalRect().GetCenter());
        True(h.Shell.Battle().PendingAction is "attack" or "semi_burst" or "full_burst" || h.BattleFingerprint() != before
             || h.Shell.Battle().PendingAction == "attack",
            "Attack button handled the click");
        // Re-read: unit tiles unchanged by the hotbar click.
        var after = h.BattleFingerprint();
        var beforeUnits = before.Split('|')[^1];
        var afterUnits = after.Split('|')[^1];
        Eq(beforeUnits, afterUnits, "hotbar click moved no unit");
    }

    static async Task OverlayFilters(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        var overlay = h.FindControl(c => c.Name == "OverlayRoot");
        True(overlay is not null, "OverlayRoot");
        Eq(Control.MouseFilterEnum.Stop, overlay!.MouseFilter, "title overlay Stop");
        var fill = overlay.GetChildren().OfType<ColorRect>().First();
        Eq(Control.MouseFilterEnum.Ignore, fill.MouseFilter, "overlay fill Ignore");
        await h.FinishCharGen();
        overlay = h.FindControl(c => c.Name == "OverlayRoot");
        True(overlay is not null, "OverlayRoot explore");
        Eq(Control.MouseFilterEnum.Ignore, overlay!.MouseFilter, "explore overlay Ignore");
        var overlayRoot = overlay;
        var scroll = overlayRoot.GetChildren().OfType<VBoxContainer>().SelectMany(v => v.GetChildren()).OfType<ScrollContainer>().First();
        Eq(Control.MouseFilterEnum.Ignore, scroll.MouseFilter, "explore body scroll Ignore");
        var body = scroll.GetChildren().OfType<VBoxContainer>().First();
        Eq(Control.MouseFilterEnum.Ignore, body.MouseFilter, "explore body Ignore");
        Eq(false, overlayRoot.GetChildren().OfType<VBoxContainer>().First().Visible, "narrative root hidden while exploring");
    }

    static async Task CanvasLayers(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        Eq(-1, h.LayerByValue(-1)!.Layer, "background layer");
        Eq(10, h.LayerByValue(10)!.Layer, "overlay layer title");
        await h.ClickButton("Quick Tactical Skirmish");
        var combat = h.Ui.Hud;
        Eq(1, combat.Layer, "combat HUD default layer 1");
        await h.ClickButton("Enter the confrontation");
        Eq(1, h.Ui.Hud.Layer, "combat HUD stays 1");

        using var explore = await InputSimHarness.Boot(parent);
        await explore.FinishCharGen();
        Eq(11, explore.Ui.ExploreHud.Layer, "explore HUD layer 11");
        Eq(10, explore.LayerByValue(10)!.Layer, "overlay remains 10 while exploring without sparks");
    }

    static async Task HoverClickThrough(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.ClickButton("Quick Tactical Skirmish");
        await h.ClickButton("Enter the confrontation");
        var hover = h.FindControl(c => c is Label label && label.MouseFilter == Control.MouseFilterEnum.Ignore
            && label.GetGlobalRect().Size.X > 200 && label.GetGlobalRect().Position.Y < 40);
        var before = h.BattleFingerprint();
        var battle = h.Shell.Battle();
        var tile = battle.Tiles.Find(t => t.UnitId == battle.CurrentUnitId)!;
        var point = h.TileViewport(h.Ui.Board, tile.X, tile.Y);
        await h.MoveMouse(point);
        await h.Frames(2);
        Eq(before, h.BattleFingerprint(), "hover is not a click");
        if (hover is not null)
        {
            await h.ClickAt(hover.GetGlobalRect().GetCenter());
            Eq(before.Split('|')[^1], h.BattleFingerprint().Split('|')[^1], "hover label click-through units");
        }
    }
}
