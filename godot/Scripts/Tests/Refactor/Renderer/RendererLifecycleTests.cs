using Godot;
using VesperInquest.Core;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Game2D lifecycle, seed, visibility, titles, overlay.</summary>
static class RendererLifecycleTests
{
    public static async Task Run(RendererHarness h)
    {
        var ui = h.Ui;
        RendererAssert.Eq(42, h.Shell.Seed, "Renderer-INV-06 SeedOverride 42");
        RendererAssert.True(h.Shell is not null, "Renderer-INV-05 shell");
        RendererAssert.True(ui.Board is not null && ui.Explore is not null, "Renderer-INV-05 boards");
        RendererAssert.True(ui.Hud is not null && ui.ExploreHud is not null, "Renderer-INV-05 huds");
        RendererAssert.Eq("TacticalBoard2D", ui.Board!.Name.ToString(), "board name");
        RendererAssert.Eq("ExplorationBoard2D", ui.Explore!.Name.ToString(), "explore name");
        RendererAssert.Eq("IsoCamera2D", ui.GetNode("IsoCamera2D").Name.ToString(), "camera name");
        RendererAssert.Eq("CombatHud2D", ui.Hud!.Name.ToString(), "hud name");
        RendererAssert.Eq("ExplorationHud2D", ui.ExploreHud!.Name.ToString(), "explore hud name");
        var overlay = ui.GetNode<CanvasLayer>("NarrativeOverlay");
        RendererAssert.Eq(10, overlay.Layer, "Renderer-INV-05 overlay layer 10");
        RendererAssert.Eq("saves", System.IO.Path.GetFileName(h.Shell!.SaveDirectory), "Renderer-INV-08 saves dir");

        RendererAssert.Eq(ShellScreen.Title, h.Shell.Screen, "title screen");
        RendererAssert.Eq("Vesper Inquest  ·  The Emberreach Arc", h.OverlayStatus().Text, "Renderer-INV-12 title status");
        RendererAssert.True(!ui.BoardVisible && !ui.ExploreVisible, "Renderer-INV-10 title hides boards");
        RendererAssert.True(!ui.Hud.Visible && !ui.ExploreHud.Visible, "Renderer-INV-10 title hides huds");
        RendererAssert.True(overlay.Visible, "Renderer-INV-10 title overlay");
        RendererAssert.True(!ui.GetNode<Camera2D>("IsoCamera2D").Enabled, "title camera disabled after Render");
        RendererAssert.True(!ui.MapClickBlocked(), "Renderer-INV-50 title MapClickBlocked false");
        var buttons = h.OverlayButtons();
        RendererAssert.True(buttons.Contains("Quit"), "Renderer-INV-48 Game2D Quit");
        RendererAssert.True(buttons.Contains("Start New Emberreach Campaign"), "new campaign");
        RendererAssert.True(buttons.Contains("Quick Tactical Skirmish"), "skirmish");
        RendererAssert.Eq(Control.MouseFilterEnum.Ignore, h.OverlayStatus().MouseFilter, "Renderer-INV-46 Game2D label Ignore");
        RendererAssert.Eq("", ui.ErrorText, "Renderer-INV-55 ErrorText empty");
        RendererAssert.True(!ui.ExploreWalking, "Renderer-INV-27 idle walk");
        RendererAssert.True(!ui.PowerPickerOpen, "picker closed");
        RendererAssert.True(!ui.BattleIntroVisible, "intro hidden on title");

        ui.Shell.QuickSkirmish();
        ui.Refresh();
        await h.Frames(2);
        RendererAssert.Eq(ShellScreen.Battle, h.Shell.Screen, "skirmish battle");
        RendererAssert.Eq("Tactical Board", h.OverlayStatus().Text, "Renderer-INV-12 Game2D battle title");
        RendererAssert.True(ui.BoardVisible && ui.Hud.Visible, "Renderer-INV-10 battle shows board");
        RendererAssert.True(!ui.ExploreVisible && !ui.ExploreHud.Visible, "Renderer-INV-10 battle hides explore");
        RendererAssert.True(!overlay.Visible, "Renderer-INV-10 battle hides overlay");
        RendererAssert.True(ui.GetNode<Camera2D>("IsoCamera2D").Enabled, "Renderer-INV-10 battle camera");
        RendererAssert.True(ui.BattleIntroVisible, "battle intro shown");
        RendererAssert.Eq(18, ui.Board.View.Width, "warehouse width");
        RendererAssert.Eq(12, ui.Board.View.Height, "warehouse height");
        RendererAssert.Eq(4, ui.Board.TokenCount, "skirmish token count");
    }

    public static async Task SeedTables(Node parent)
    {
        var zero = GD.Load<PackedScene>("res://Game2D.tscn").Instantiate<Game2D>();
        zero.SeedOverride = 0;
        parent.AddChild(zero);
        await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);
        await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);
        RendererAssert.True(zero.Shell.Seed >= 1, "Renderer-INV-06 seed 0 clamps to at least 1");
        Shell.ForcedSeed = 99;
        var ignored = GD.Load<PackedScene>("res://Game2D.tscn").Instantiate<Game2D>();
        ignored.SeedOverride = 7;
        parent.AddChild(ignored);
        await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);
        RendererAssert.Eq(7, ignored.Shell.Seed, "Renderer-INV-07 Game2D ignores ForcedSeed");
        ignored.GetParent()?.RemoveChild(ignored);
        ignored.Free();
        zero.GetParent()?.RemoveChild(zero);
        zero.Free();
        Shell.ForcedSeed = null;
    }
}
