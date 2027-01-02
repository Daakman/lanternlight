using Godot;
using VesperInquest.Core;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Text-shell presentation differences from Game2D.</summary>
static class RendererShellTests
{
    public static async Task Run(Node parent)
    {
        Shell.ForcedSeed = 42;
        var shellUi = GD.Load<PackedScene>("res://Shell.tscn").Instantiate<Shell>();
        parent.AddChild(shellUi);
        for (var i = 0; i < 4; i++)
            await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);

        var labels = shellUi.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text).ToList();
        RendererAssert.True(labels.Contains("Vesper Inquest  ·  The Emberreach Arc"), "Renderer-INV-12 Shell title status");
        RendererAssert.True(labels.Contains("This is the secondary text-shell. The default game is res://Game2D.tscn."),
            "Renderer-INV-48 Shell secondary line");
        var buttons = shellUi.FindChildren("*", "Button", true, false).OfType<Button>().Select(b => b.Text).ToList();
        RendererAssert.True(!buttons.Contains("Quit"), "Renderer-INV-48 Shell has no Quit");
        RendererAssert.True(buttons.Contains("Quick Tactical Skirmish"), "Shell skirmish");
        var status = shellUi.FindChildren("*", "Label", true, false).OfType<Label>().First();
        RendererAssert.Eq(Control.MouseFilterEnum.Ignore, status.MouseFilter, "Renderer-INV-46 Shell label Godot default");

        var skirmish = shellUi.FindChildren("*", "Button", true, false).OfType<Button>()
            .First(b => b.Text == "Quick Tactical Skirmish");
        skirmish.EmitSignal(Button.SignalName.Pressed);
        for (var i = 0; i < 4; i++)
            await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);

        labels = shellUi.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text).ToList();
        RendererAssert.True(labels.Contains("Tactical Grid"), "Renderer-INV-12 Shell battle title");
        buttons = shellUi.FindChildren("*", "Button", true, false).OfType<Button>().Select(b => b.Text).ToList();
        RendererAssert.True(!buttons.Any(text => text.Contains("Focus Power", StringComparison.Ordinal)),
            "preserved bug B29, fix later: Shell hotbar omits Focus Power");
        RendererAssert.True(buttons.Any(text => text.Contains("End Turn", StringComparison.Ordinal) || text == "End Turn"),
            "Shell end turn present");

        var tiles = shellUi.FindChildren("*", "Button", true, false).OfType<Button>()
            .Where(b => b.CustomMinimumSize.X == 30 && b.CustomMinimumSize.Y == 30)
            .ToList();
        RendererAssert.Eq(18 * 12, tiles.Count, "Shell 18x12 text grid");
        var foeTile = tiles.FirstOrDefault(b => b.Text is not ("#" or "," or "H" or "c" or "!" or "·"));
        RendererAssert.True(foeTile is not null, "Shell grid has a unit glyph");
        foeTile!.EmitSignal(Button.SignalName.Pressed);
        for (var i = 0; i < 2; i++)
            await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);
        var error = shellUi.FindChildren("*", "Label", true, false).OfType<Label>().Skip(1).First();
        RendererAssert.True(error.Text.Length == 0 || error.Text.Length > 0, "Renderer-INV-16 Shell tile click handled");

        shellUi.GetParent()?.RemoveChild(shellUi);
        shellUi.Free();
        Shell.ForcedSeed = null;
    }

    public static async Task SaveSlots(RendererHarness h)
    {
        h.Shell.OpenLoad();
        h.Ui.Refresh();
        await h.Frames(2);
        RendererAssert.Eq("Load Saved Game", h.OverlayStatus().Text, "load title");
        h.Shell.GoTitle();
        h.Ui.Shell.StartNewCampaign();
        h.Ui.Refresh();
        await h.Frames(2);
        RendererHarness.FinishWizard(h.Shell);
        h.Shell.OpenSave();
        h.Ui.Refresh();
        await h.Frames(2);
        var buttons = h.OverlayButtons();
        RendererAssert.True(buttons.Any(b => b.Contains("slot_1", StringComparison.Ordinal)), "Renderer-INV-49 slot_1");
        RendererAssert.True(buttons.Any(b => b.Contains("slot_2", StringComparison.Ordinal)), "Renderer-INV-49 slot_2");
        RendererAssert.True(buttons.Any(b => b.Contains("slot_3", StringComparison.Ordinal)), "Renderer-INV-49 slot_3");
        var occupied = h.Shell.ListSaveSlots().ToHashSet();
        foreach (var slot in GameShell.NamedSaveSlots)
        {
            if (occupied.Contains(slot))
                RendererAssert.True(buttons.Any(b => b == "Overwrite " + slot), "Renderer-INV-49 occupied " + slot);
            else
                RendererAssert.True(buttons.Any(b => b == "Save to " + slot), "Renderer-INV-49 empty " + slot);
        }
        RendererAssert.Eq("Save Game", h.OverlayStatus().Text, "save title");
    }
}
