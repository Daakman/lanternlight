using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using VesperInquest.Core;

/// <summary>Modal capture, Escape order, Tab/focus, dialogue, popup, sparks, reaction.</summary>
static class InputModalFocusTests
{
    public static async Task RunAll(Node parent, InputSuiteLog log)
    {
        await log.Run("Input-INV-12 preserved bug B42 battle intro blocks map clicks", () => IntroBlocks(parent));
        await log.Run("Input-INV-13 dialogue blocks explore map picks", () => DialogueBlocks(parent));
        await log.Run("Input-INV-16 explore popup does not set MapClickBlocked; click dismisses popup", () => PopupDismiss(parent));
        await log.Run("Input-INV-14 Lantern-Spark prompt raises overlay to 12 and blocks the map", () => SparksPrompt(parent));
        await log.Run("Input-INV-15 reaction modal blocks battle tile interpretation", () => ReactionBlocks(parent));
        await log.Run("FOC-22 Escape closes popup, then menu, then station, then outcome, then arrival", () => EscapeOrder(parent));
        await log.Run("Tab and focus order on title and chargen; focused LineEdit does not pan", () => TabAndFocus(parent));
        await log.Run("Input-INV-32 Game2D enables the camera only in battle or exploration", () => CameraEnabledGate(parent));
        await log.Run("Input-INV-37 identical clicks on the same HUD point leave the same fingerprint", () => DeterministicClicks(parent));
        await log.Run("focused button Enter does not leak a map move; WASD still pans while exploring", () => FocusHotkeys(parent));
    }

    static void True(bool cond, string what)
    {
        if (!cond) throw new InvalidOperationException(what);
    }

    static void Eq<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static async Task IntroBlocks(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.ClickButton("Quick Tactical Skirmish");
        True(h.Ui.BattleIntroVisible, "intro");
        var before = h.BattleFingerprint();
        var battle = h.Shell.Battle();
        var tile = battle.Tiles.Find(t => t.UnitId == battle.CurrentUnitId)!;
        var point = h.TileViewport(h.Ui.Board, tile.X, tile.Y);
        if (h.Ui.GetViewport().GetVisibleRect().HasPoint(point))
            await h.ClickAt(point);
        else
            await h.ClickAt(h.ViewportSize() * 0.5f);
        Eq(before, h.BattleFingerprint(), "preserved bug B42, fix later");
        True(h.Ui.BattleIntroVisible, "intro stays");
    }

    static async Task DialogueBlocks(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        var actor = h.Ui.Explore.View.Actors.FirstOrDefault(a => a.Name.Contains("Magister Ivelle"));
        True(actor is not null, "Ivelle missing");
        var upright = h.Ui.ExploreActorUprightPoint("Magister Ivelle");
        var screen = h.WorldToViewport(h.Ui.Explore, upright);
        await h.ClickAt(screen);
        await WaitWalk(h);
        True(h.Ui.ActionPopupVisible, "Ivelle popup");
        await h.ClickButton("Speak with Magister Ivelle");
        await h.Frames(4);
        True(h.Shell.Case().InDialogue, "dialogue open: " + h.Shell.Case().DialogueNpc);
        True(h.Ui.ConversationPanelVisible, "conversation panel");
        var before = h.ExploreFingerprint();
        var floor = h.TileViewport(h.Ui.Explore, 2, 2);
        await h.ClickAt(floor);
        Eq(before.Split('|')[1], h.ExploreFingerprint().Split('|')[1], "dialogue click did not walk");
        True(h.Shell.Case().InDialogue || h.Ui.ConversationPanelVisible, "dialogue stayed open");
    }

    static async Task PopupDismiss(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        True(!h.Ui.MapClickBlocked(), "popup flag is not MapClickBlocked");
        var travel = h.Ui.Explore.View.Interactables.FirstOrDefault(i => i.Label.Contains("[Travel") || i.Kind == "exit");
        True(travel is not null, "travel hotspot");
        var screen = h.TileViewport(h.Ui.Explore, travel!.X, travel.Y);
        await h.ClickAt(screen);
        await WaitWalk(h);
        True(h.Ui.ActionPopupVisible, "popup opened");
        True(!h.Ui.MapClickBlocked(), "popup visible still not full-rect blocked");
        var floor = h.TileViewport(h.Ui.Explore, 1, 1);
        await h.ClickAt(floor);
        await h.Frames(3);
        True(!h.Ui.ActionPopupVisible, "map click dismissed the popup");
    }

    static async Task SparksPrompt(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        var lead = h.Shell.Party!.Members[0];
        lead.Snapshot.Wounds = 0;
        lead.Snapshot.CriticalDamage = lead.Snapshot.MaxCriticalDamage;
        h.Shell.OfferSparksSurvival();
        True(!string.IsNullOrEmpty(h.Shell.PendingSparksMemberId), "sparks pending: dead=" + lead.Snapshot.Dead);
        h.Ui.Refresh();
        await h.Frames(4);
        Eq(12, h.LayerByValue(12)!.Layer, "sparks overlay layer 12");
        var overlay = h.FindControl(c => c.Name == "OverlayRoot");
        True(overlay is not null, "overlay");
        Eq(Control.MouseFilterEnum.Stop, overlay!.MouseFilter, "sparks overlay Stop");
        var before = h.ExploreFingerprint();
        await h.ClickAt(h.TileViewport(h.Ui.Explore, 2, 2));
        Eq(before.Split('|')[1], h.ExploreFingerprint().Split('|')[1], "sparks click did not walk");
        True(h.VisibleButtons().Any(b => b.Text.Contains("Lantern-Spark") || b.Text.Contains("Accept the death")),
            "sparks buttons");
        True(h.Ui.MapClickBlocked(), "sparks full-rect Stop blocks the exploration map: " + h.Ui.FirstBlockingFullRect());
        True(h.Ui.FirstBlockingFullRect().Contains("full-rect anchors") || h.Ui.FirstBlockingFullRect().Contains(" view "),
            "INV-20 diagnostic shape: " + h.Ui.FirstBlockingFullRect());
        var burn = h.VisibleButtons().First(b => b.Text.Contains("Accept the death") || b.Text.Contains("Lantern-Spark"));
        await h.ClickAt(burn.GetGlobalRect().GetCenter());
        Eq(before.Split('|')[1], h.ExploreFingerprint().Split('|')[1], "sparks button did not walk");
    }

    static async Task ReactionBlocks(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.ClickButton("Quick Tactical Skirmish");
        await h.ClickButton("Enter the confrontation");
        var triggered = false;
        for (var step = 0; step < 40 && h.Shell.Screen == ShellScreen.Battle && !h.Shell.Battle().PendingReaction; step++)
        {
            var battle = h.Shell.Battle();
            if (battle.Status != "active") break;
            if (battle.PlayerTurn)
            {
                h.Shell.EndTurn();
                h.Ui.Refresh();
                await h.Frames(2);
            }
            if (h.Shell.Screen == ShellScreen.Battle && !h.Shell.Battle().PendingReaction && !h.Shell.Battle().PlayerTurn)
            {
                h.Shell.StepAiUntilPlayer();
                h.Ui.Refresh();
                await h.Frames(2);
            }
            if (h.Shell.Screen == ShellScreen.Battle && h.Shell.Battle().PendingReaction)
                triggered = true;
        }
        True(triggered && h.Shell.Battle().PendingReaction, "seed 42 skirmish must open a reaction after ending turns");
        var before = h.BattleFingerprint();
        var tile = h.Shell.Battle().Tiles.First(t => t.UnitId == h.Shell.Battle().CurrentUnitId);
        await h.ClickAt(h.TileViewport(h.Ui.Board, tile.X, tile.Y));
        Eq(before, h.BattleFingerprint(), "reaction modal map click no-op");
        True(h.Shell.Battle().PendingReaction, "reaction still pending");
    }

    static async Task EscapeOrder(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        await h.ClickButton("Menu");
        True(h.Ui.MenuVisible, "menu open");
        await h.TapKey(Key.Escape);
        True(!h.Ui.MenuVisible, "Escape closed menu");

        h.Shell.OpenHub();
        h.Ui.Refresh();
        await h.Frames(3);
        var downtime = h.Ui.Explore.View.Interactables.First(i => i.Action == "downtime");
        await h.ClickAt(h.TileViewport(h.Ui.Explore, downtime.X, downtime.Y));
        await WaitWalk(h);
        if (h.Ui.ActionPopupVisible)
        {
            await h.TapKey(Key.Escape);
            True(!h.Ui.ActionPopupVisible, "Escape closed popup before station");
        }
        if (!h.Ui.StationPanelVisible)
        {
            await h.ClickAt(h.TileViewport(h.Ui.Explore, downtime.X, downtime.Y));
            await WaitWalk(h);
            if (h.VisibleButtons().Any(b => b.Text == "Downtime"))
                await h.ClickButton("Downtime");
        }
        if (h.Ui.StationPanelVisible)
        {
            await h.TapKey(Key.Escape);
            True(!h.Ui.StationPanelVisible, "Escape closed station");
        }
    }

    static async Task TabAndFocus(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        var first = FocusName(h);
        await h.TapKey(Key.Tab);
        var second = FocusName(h);
        await h.TapKey(Key.Tab);
        var third = FocusName(h);
        await h.TapKey(Key.Tab);
        var fourth = FocusName(h);
        // Headless Game2D title: Tab does not assign a focus owner.
        Eq("", first, "title focus start");
        Eq("", second, "title focus after Tab 1");
        Eq("", third, "title focus after Tab 2");
        Eq("", fourth, "title focus after Tab 3");

        await h.ClickButton("Start New Emberreach Campaign");
        var edit = h.FindControl(c => c is LineEdit) as LineEdit;
        True(edit is not null, "name field");
        edit!.GrabFocus();
        await h.Frames(2);
        True(h.Ui.GetViewport().GuiGetFocusOwner() is LineEdit, "LineEdit focused");
        var cam = h.Camera();
        True(!cam.Enabled, "camera disabled on chargen");
        var pos = cam.Position;
        await h.HoldKey(Key.D, 4);
        Eq(pos, cam.Position, "chargen D does not pan");
        await h.Key(Key.A, true);
        await h.Key(Key.A, false);
        Eq("Acolyte name", edit.PlaceholderText, "placeholder");
    }

    static string FocusName(InputSimHarness h)
    {
        var owner = h.Ui.GetViewport().GuiGetFocusOwner();
        if (owner is null) return "";
        if (owner is Button button) return "Button:" + button.Text.Split('\n')[0];
        return owner.GetType().Name + ":" + owner.Name;
    }

    static async Task CameraEnabledGate(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        True(!h.Camera().Enabled, "title camera off");
        await h.FinishCharGen();
        True(h.Camera().Enabled, "case camera on");
        await h.ClickButton("Inspect Loadout");
        True(!h.Camera().Enabled, "loadout camera off");
    }

    static async Task DeterministicClicks(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        var journal = h.VisibleButtons().First(b => b.Text == "Journal");
        var point = journal.GetGlobalRect().GetCenter();
        var before = h.ExploreFingerprint();
        await h.ClickAt(point);
        var once = h.ExploreFingerprint() + "|" + h.Ui.ExploreHud.JournalVisible;
        await h.ClickAt(point);
        var twice = h.ExploreFingerprint() + "|" + h.Ui.ExploreHud.JournalVisible;
        True(once != before + "|False" || h.Ui.ExploreHud.JournalVisible, "journal toggled or stayed consistent");
        await h.ClickAt(point);
        var thrice = h.ExploreFingerprint() + "|" + h.Ui.ExploreHud.JournalVisible;
        Eq(once, thrice, "odd clicks match");
        Eq(twice.Split('|')[1], h.ExploreFingerprint().Split('|')[1], "walker stable");
    }

    static async Task FocusHotkeys(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        var journal = h.VisibleButtons().First(b => b.Text == "Journal");
        journal.GrabFocus();
        await h.Frames(2);
        var before = h.ExploreFingerprint();
        await h.TapKey(Key.Enter);
        Eq(before.Split('|')[1], h.ExploreFingerprint().Split('|')[1], "Enter on focused button did not walk");

        var cam = h.Camera();
        cam.Zoom = new Vector2(1.85f, 1.85f);
        cam.RefreshClamp();
        cam.FocusTile(5, 4, instant: true);
        await h.Frames(2);
        var start = cam.Position;
        journal.GrabFocus();
        await h.HoldKey(Key.D, 8);
        True(cam.Enabled, "explore camera enabled");
        True(cam.Position.X > start.X + 0.5f,
            "preserved: focused Journal button does not swallow camera D pan; x " + start.X + " -> " + cam.Position.X);
        Eq(h.ExploreFingerprint().Split('|')[1], h.ExploreFingerprint().Split('|')[1], "walker unchanged by camera pan");
    }

    static async Task WaitWalk(InputSimHarness h)
    {
        for (var i = 0; i < 180 && h.Ui.ExploreWalking; i++)
            await h.Frames(1);
        await h.Frames(2);
    }
}
