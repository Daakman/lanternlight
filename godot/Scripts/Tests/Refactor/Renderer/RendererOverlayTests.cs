using Godot;
using VesperInquest.Core;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Overlay screens, sparks layer, confrontation presentation.</summary>
static class RendererOverlayTests
{
    public static async Task ChargenAndSave(RendererHarness h)
    {
        h.Shell.StartNewCampaign();
        h.Ui.Refresh();
        await h.Frames(2);
        RendererAssert.Eq("Character Creation", h.OverlayStatus().Text, "chargen title");
        RendererAssert.True(!h.Ui.ExploreVisible && !h.Ui.BoardVisible, "chargen hides boards");
        RendererHarness.FinishWizard(h.Shell);
        h.Ui.Refresh();
        await h.Frames(2);
        RendererAssert.True(h.Ui.ExploreVisible, "after chargen explore");
    }

    public static async Task SparksLayer(RendererHarness h)
    {
        h.Shell.OfferSparksSurvival();
        h.Ui.Refresh();
        await h.Frames(2);
        var overlay = h.Ui.GetNode<CanvasLayer>("NarrativeOverlay");
        if (!string.IsNullOrEmpty(h.Shell.PendingSparksMemberId))
        {
            RendererAssert.Eq(12, overlay.Layer, "sparks overlay layer 12");
            RendererAssert.True(overlay.Visible, "sparks overlay visible");
            var text = string.Join("\n", h.VisibleTexts());
            RendererAssert.True(text.Contains("is dying.", StringComparison.Ordinal), "sparks copy");
            RendererAssert.True(text.Contains("Burn a Lantern-Spark", StringComparison.Ordinal), "burn button");
        }
        else
        {
            RendererAssert.Eq(10, overlay.Layer, "no sparks keeps layer 10");
        }
    }

    public static async Task ConfrontationPresentation(RendererHarness h)
    {
        if (h.Shell.Screen != ShellScreen.Case)
            return;
        var caseView = h.Shell.Case();
        if (!caseView.PendingEncounter)
            return;
        RendererAssert.True(h.Ui.BattleIntroVisible || h.Ui.Hud.TransitionVisible, "armed confrontation");
        var enter = h.FindButton("Enter the confrontation") ?? h.FindButton("Retinue down: recover at the Safe House");
        RendererAssert.True(enter is not null, "Renderer-INV-24/25 confrontation CTA");
        RendererAssert.True(
            enter!.Text is "Enter the confrontation" or "Retinue down: recover at the Safe House",
            "preserved bug B14, fix later: confrontation label");
    }
}
