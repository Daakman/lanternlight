using Godot;
using VesperInquest.Core;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Live Game2D coverage for outcome, continue, Bren popup, and pick grouping.</summary>
static class RendererCaseInvariantTests
{
    public static async Task OutcomeAndDrawer(RendererHarness h)
    {
        RendererHarness.FinishWizard(h.Shell);
        h.Ui.Refresh();
        await h.Frames(2);
        await DismissArrival(h);

        RendererAssert.True(h.Shell.ChooseCase("dialogue:open:Magister Ivelle"), h.Shell.LastError);
        RendererAssert.True(h.Shell.ChooseCase("ask_why_pier_nine"), h.Shell.LastError);
        h.Ui.Refresh();
        await h.Frames(2);
        var during = h.Shell.Case();
        RendererAssert.True(during.InDialogue, "dialogue open");
        RendererAssert.True(!h.Ui.OutcomeDrawerVisible, "Renderer-INV-34 drawer hidden during dialogue");
        RendererAssert.Eq(
            "Ivelle taps the warrant. The ledger left Pier Nine with the ash, and the next barge will carry both if the retinue waits. The harbour is the wick, not a rumour.",
            during.OutcomeNarrative,
            "Ivelle outcome");

        RendererAssert.True(h.Shell.ChooseCase("dialogue:close"), h.Shell.LastError);
        h.Ui.Refresh();
        await h.Frames(2);
        RendererAssert.True(!h.Shell.Case().InDialogue, "dialogue closed");
        RendererAssert.True(h.Ui.OutcomeDrawerVisible, "Renderer-INV-33 drawer shown for new outcome key");
        var closed = h.Shell.Case();
        var key1 = OutcomeKey(closed);
        RendererAssert.Eq(closed.SceneId + "|" + closed.OutcomeNarrative + "|" + closed.PendingReroll, key1, "Renderer-INV-33 key");
        RendererAssert.Eq("magister_briefing", closed.SceneId, "outcome scene");
        RendererAssert.True(!closed.PendingReroll, "outcome has no reroll");
        RendererAssert.True(closed.OutcomeNarrative.Length > 0, "outcome text after step back");

        await h.Press("Close");
        RendererAssert.True(!h.Ui.OutcomeDrawerVisible, "drawer dismissed");
        h.Ui.Refresh();
        await h.Frames(2);
        RendererAssert.True(!h.Ui.OutcomeDrawerVisible, "Renderer-INV-33 same key keeps dismissal");

        RendererAssert.True(h.Shell.ChooseCase("depart_for_pier_nine"), h.Shell.LastError);
        h.Ui.Refresh();
        await h.Frames(2);
        var pier = h.Shell.Case();
        RendererAssert.Eq("pier_nine", pier.SceneId, "travelled");
        RendererAssert.True(OutcomeKey(pier) != key1, "Renderer-INV-33 key changed");
        RendererAssert.True(h.Ui.OutcomeDrawerVisible, "Renderer-INV-33 key change clears dismissal");
    }

    public static async Task RerollAndEncounter(RendererHarness h)
    {
        RendererHarness.FinishWizard(h.Shell);
        h.Ui.Refresh();
        await h.Frames(2);
        await DismissArrival(h);
        RendererAssert.True(h.Shell.ChooseCase("depart_for_pier_nine"), h.Shell.LastError);
        h.Shell.ForcedRoll = 1;
        RendererAssert.True(h.Shell.ChooseCase("take_quiet_brief"), h.Shell.LastError);
        h.Ui.Refresh();
        await h.Frames(1);
        if (h.Ui.OutcomeDrawerVisible)
            await h.Press("Close");

        h.Shell.ForcedRoll = 100;
        RendererAssert.True(h.Shell.ChooseCase("search_pilings"), h.Shell.LastError);
        h.Ui.Refresh();
        await h.Frames(2);
        var failed = h.Shell.Case();
        RendererAssert.True(failed.PendingReroll, "failed search offers reroll");
        RendererAssert.True(h.Ui.OutcomeDrawerVisible, "failed search opens drawer");
        RendererAssert.True(!h.Ui.RerollRecoverVisible, "Renderer-INV-34 recover hidden while drawer open");
        await h.Press("Close");
        RendererAssert.True(!h.Ui.OutcomeDrawerVisible, "drawer closed");
        RendererAssert.True(h.Ui.RerollRecoverVisible, "Renderer-INV-34 recover chip after dismiss");
        RendererAssert.True(failed.Choices.Any(choice => choice.IsReroll), "reroll choice exists");

        h.Shell.ForcedRoll = 1;
        var reroll = h.Shell.Case().Choices.First(choice => choice.Id.StartsWith("reroll:", StringComparison.Ordinal));
        RendererAssert.True(h.Shell.ChooseCase(reroll.Id), h.Shell.LastError);
        RendererAssert.True(h.Shell.ChooseCase("go_warehouse_from_search"), h.Shell.LastError);
        RendererAssert.True(h.Shell.ChooseCase("force_warehouse"), h.Shell.LastError);
        h.Ui.Refresh();
        await h.Frames(2);
        var armed = h.Shell.Case();
        RendererAssert.True(armed.PendingEncounter, "pending encounter");
        RendererAssert.Eq(0, armed.Choices.Count, "pending encounter clears choices");
        RendererAssert.True(!h.Ui.OutcomeDrawerVisible, "Renderer-INV-34 drawer hidden during pending encounter");
        RendererAssert.True(h.Ui.BattleIntroVisible, "confrontation modal");
        RendererAssert.True(!h.Ui.Explore.View.Interactables.Any(item => item.ChoiceId == "continue_from_case"),
            "Renderer-INV-35 continue is not injected while a pending encounter is armed");
    }

    public static async Task ContinueInjection(RendererHarness h)
    {
        RendererHarness.FinishWizard(h.Shell);
        h.Ui.Refresh();
        await h.Frames(2);
        h.Shell.CampaignState!.CaseState!.CurrentSceneId = "clean_purge";
        h.Shell.CampaignState.CaseState.Completed = false;
        h.Ui.Refresh();
        await h.Frames(2);
        var view = h.Shell.Case();
        RendererAssert.Eq("clean_purge", view.SceneId, "ending scene");
        RendererAssert.Eq(0, view.Choices.Count, "ending scene has zero choices while incomplete");
        RendererAssert.True(!view.PendingEncounter, "no pending encounter");
        var injected = h.Ui.Explore.View.Interactables.Where(item => item.ChoiceId == "continue_from_case").ToList();
        RendererAssert.Eq(1, injected.Count, "Renderer-INV-35 injects continue_from_case");
        RendererAssert.Eq("Continue", injected[0].Label, "Renderer-INV-35 Continue label");
        RendererAssert.Eq(6, injected[0].X, "Continue tile X");
        RendererAssert.Eq(2, injected[0].Y, "Continue tile Y");
        RendererAssert.True(h.FindButton("Continue") is not null, "Continue button painted");

        var screenBefore = h.Shell.Screen;
        await h.Press("Continue");
        RendererAssert.True(h.Shell.Screen != screenBefore || h.Shell.Case().SceneId == "clean_purge",
            "Renderer-INV-35 Continue calls ContinueFromCase");
        RendererAssert.True(h.Shell.LastError.Length == 0, "ContinueFromCase LastError " + h.Shell.LastError);
    }

    public static async Task BrenPopupAndGrouping(RendererHarness h)
    {
        RendererHarness.FinishWizardWithoutBrenDuty(h.Shell);
        h.Ui.Refresh();
        await h.Frames(2);
        await DismissArrival(h);
        var ids = h.Shell.Case().Choices.Select(choice => choice.Id).ToList();
        RendererAssert.True(ids.Contains("take_bren_along"), "take_bren_along present");
        RendererAssert.True(ids.Contains("leave_bren_at_safehouse"), "leave_bren_at_safehouse present");
        RendererAssert.True(ids.Contains("dialogue:open:Acolyte Bren"), "dialogue:open:Acolyte Bren present");

        var bren = h.Ui.Explore.View.Actors.First(actor => actor.Name.Contains("Acolyte Bren"));
        RendererAssert.Eq(9, bren.X);
        RendererAssert.Eq(7, bren.Y);
        h.Ui.ClickExploreTile(bren.X, bren.Y);
        await h.Frames(1);
        var guard = 0;
        while (h.Ui.ExploreWalking && guard++ < 80)
            h.Ui._Process(1.0 / 6.0);
        await h.Frames(2);
        RendererAssert.True(h.Ui.ActionPopupVisible, "Bren popup opened");
        var labels = PopupButtons(h);
        RendererAssert.True(labels.Contains("Speak with Acolyte Bren"), "Renderer-INV-60 speak");
        RendererAssert.True(labels.Contains("Tell Acolyte Bren to come with you"), "Renderer-INV-60 come");
        RendererAssert.True(labels.Contains("Tell Acolyte Bren to stay behind"), "Renderer-INV-60 stay");
        RendererAssert.Eq(labels.Count, labels.Distinct(StringComparer.Ordinal).Count(),
            "Renderer-INV-59 popup labels unique after ordinal grouping");
        RendererAssert.Eq(1, labels.Count(label => label == "Tell Acolyte Bren to come with you"),
            "Renderer-INV-59 keeps the first come-with-you label");
        RendererAssert.Eq(1, labels.Count(label => label == "Speak with Acolyte Bren"),
            "Renderer-INV-59 keeps the first speak label");
    }

    static async Task DismissArrival(RendererHarness h)
    {
        if (h.FindButton("Dismiss") is { } dismiss)
        {
            dismiss.EmitSignal(Button.SignalName.Pressed);
            await h.Frames(2);
        }
    }

    static string OutcomeKey(CaseView view)
    {
        var outcome = string.IsNullOrEmpty(view.OutcomeNarrative) ? view.LastResult : view.OutcomeNarrative;
        return view.SceneId + "|" + outcome + "|" + view.PendingReroll;
    }

    static System.Collections.Generic.List<string> PopupButtons(RendererHarness h) =>
        h.Ui.ExploreHud.FindChildren("*", "Button", true, false).OfType<Button>()
            .Where(button => button.IsVisibleInTree())
            .Select(button => button.Text)
            .Where(text => text.Length > 0)
            .ToList();
}
