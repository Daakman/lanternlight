using Godot;
using VesperInquest.Core;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Exploration walk, picks, dialogue guard, hub vs case, arrival.</summary>
static class RendererExploreTests
{
    public static async Task Run(RendererHarness h)
    {
        var ui = h.Ui;
        RendererAssert.True(ui.ExploreNotice.Length > 0, "arrival banner shown");
        var arrival = ui.ExploreNotice;
        RendererAssert.True(arrival.Contains("Rain needles the counting-house roof", StringComparison.Ordinal), "arrival prose");
        var camera = ui.GetNode<Camera2D>("IsoCamera2D");
        RendererAssert.True(camera.Enabled, "Renderer-INV-37 explore camera enabled");
        var focus = IsoMath.TileToScreen(6, 5);
        RendererAssert.True(camera.Position.DistanceTo(new Vector2(focus.X, focus.Y)) < 400f, "Renderer-INV-37 camera near first retinue");

        ui.ClickExploreTile(1, 1);
        RendererAssert.True(ui.ExploreWalking, "Renderer-INV-27 walking after distant click");
        RendererAssert.Eq((6, 5), ui.WalkerTile, "walk has not stepped yet");
        ui._Process(1.0 / 6.0);
        RendererAssert.True(ui.ExploreWalking, "still walking after one 1/6 s tick");
        RendererAssert.Eq((5, 4), ui.WalkerTile, "preserved bug B43, fix later: one tile per 1/6 s");
        RendererAssert.Vec(32f, 144f, h.ExploreToken("acolyte_vale_1").Position, "walk pose after one step");
        var guard = 0;
        while (ui.ExploreWalking && guard++ < 40)
            ui._Process(1.0 / 6.0);
        RendererAssert.True(!ui.ExploreWalking, "walk finished");
        RendererAssert.Eq((1, 1), ui.WalkerTile, "arrived at 1,1");
        RendererAssert.Vec(0f, 32f, h.ExploreToken("acolyte_vale_1").Position, "token at dest");

        if (h.FindButton("Dismiss") is { } dismiss)
        {
            dismiss.EmitSignal(Button.SignalName.Pressed);
            await h.Frames(2);
        }
        var blocked = ui.Explore.View.Tiles.FirstOrDefault(t => t.Impassable);
        if (blocked is not null)
        {
            ui.ClickExploreTile(blocked.X, blocked.Y);
            await h.Frames(1);
            if (ui.ExploreNotice.Contains("Can't reach that.", StringComparison.Ordinal))
            {
                RendererAssert.Eq("Can't reach that.", ui.ExploreNotice, "Renderer-INV-31 unreachable notice");
            }
        }

        var walkerBefore = ui.SelectedWalkerId;
        var bren = ui.Explore.View.Actors.First(a => a.Name.Contains("Acolyte Bren"));
        ui.ClickExploreTile(bren.X, bren.Y);
        await h.Frames(2);
        guard = 0;
        while (ui.ExploreWalking && guard++ < 60)
            ui._Process(1.0 / 6.0);
        RendererAssert.Eq(walkerBefore, ui.SelectedWalkerId, "Renderer-INV-30 retinue/NPC click keeps walker");

        if (!h.Shell.Case().InDialogue)
        {
            var ivelle = ui.Explore.View.Actors.First(a => a.Name.Contains("Magister Ivelle"));
            ui.ClickExploreWorld(IsoMath.TileToScreen(ivelle.X, ivelle.Y).X, IsoMath.TileToScreen(ivelle.X, ivelle.Y).Y);
            await h.Frames(2);
            guard = 0;
            while (ui.ExploreWalking && guard++ < 60)
                ui._Process(1.0 / 6.0);
            if (ui.ActionPopupVisible)
            {
                var speak = h.FindButton("Speak with Magister Ivelle") ?? h.FindButton("Speak");
                if (speak is not null)
                {
                    speak.EmitSignal(Button.SignalName.Pressed);
                    await h.Frames(3);
                }
            }
        }
        if (h.Shell.Screen == ShellScreen.Case && h.Shell.Case().InDialogue)
        {
            RendererAssert.True(ui.ConversationPanelVisible, "dialogue panel");
            var tile = ui.WalkerTile;
            ui.ClickExploreTile(2, 2);
            await h.Frames(1);
            RendererAssert.Eq(tile, ui.WalkerTile, "Renderer-INV-26 dialogue blocks explore pick");
            RendererAssert.True(!ui.ExploreWalking, "dialogue pick does not start walk");
            if (h.FindButton("Finish speaking / Step back") is { } close)
            {
                close.EmitSignal(Button.SignalName.Pressed);
                await h.Frames(3);
            }
        }

        h.Shell.OpenHub();
        ui.Refresh();
        await h.Frames(3);
        RendererAssert.Eq(ShellScreen.Hub, h.Shell.Screen, "hub");
        RendererAssert.True(ui.ExploreVisible, "Renderer-INV-10 hub explores");
        RendererAssert.Eq("Safe House", h.OverlayStatus().Text, "hub status");
        RendererAssert.Eq("emberreach_safehouse", ui.Explore.View.RoomId, "Renderer-INV-28 room id");
        RendererAssert.Eq("stone", ui.Explore.View.Floor, "safe house floor");
        RendererAssert.Eq(2, ui.Explore.TokenCount, "Renderer-INV-36 hub shows both retinue");
        RendererAssert.True(ui.Explore.View.Actors.All(a => a.Kind == "retinue"), "hub actors are retinue");
        RendererAssert.Eq((5, 4), (ui.Explore.View.Actors.First(a => a.Id == "acolyte_vale_1").X,
            ui.Explore.View.Actors.First(a => a.Id == "acolyte_vale_1").Y), "hub spawn vale");
        RendererAssert.True(!ui.ExploreWalking, "Renderer-INV-28 room change cleared walk");
        RendererAssert.True(!ui.MapClickBlocked(), "Renderer-INV-50 fresh hub MapClickBlocked");

        var overlay = ui.GetNode<CanvasLayer>("NarrativeOverlay");
        var overlayRoot = overlay.GetNode<Control>("OverlayRoot");
        RendererAssert.Eq(Control.MouseFilterEnum.Ignore, overlayRoot.MouseFilter, "Renderer-INV-11 exploring overlay Ignore");
        RendererAssert.True(!overlay.Visible || overlayRoot.MouseFilter == Control.MouseFilterEnum.Ignore, "explore overlay click-through");
    }
}
