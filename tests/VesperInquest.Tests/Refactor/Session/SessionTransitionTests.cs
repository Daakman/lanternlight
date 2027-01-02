using VesperInquest.Core;
using static SessionHarness;

/// <summary>Screen gate, Fail strings, and campaign-phase transitions.</summary>
static class SessionTransitionTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        ShellTransitionContext TitleCtx() => new(false, null, false, false, false, false, false);
        ShellTransitionContext CaseCtx() => new(true, "case", true, false, true, false, false);
        ShellTransitionContext DowntimeCtx() => new(true, "downtime", false, false, true, false, false);
        ShellTransitionContext BattleCtx() => new(true, "case", true, false, true, true, true);
        ShellTransitionContext DefeatCtx() => new(true, "case", true, false, true, false, true);
        ShellTransitionContext EpilogueCtx() => new(true, "complete", false, true, true, false, false);
        ShellTransitionContext NoCaseCtx() => new(true, "case", false, false, true, false, false);

        Test("Session-INV-01 ShellTransitions table allows and rejects exact screens", () =>
        {
            Hold(ShellTransitions.CanEnter(ShellScreen.Title, TitleCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Load, TitleCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.CharGen, TitleCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Case, CaseCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Hub, CaseCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Hub, DowntimeCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Battle, BattleCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Epilogue, EpilogueCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Save, CaseCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Loadout, CaseCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.SpendXp, DowntimeCtx()));
            Hold(ShellTransitions.CanEnter(ShellScreen.Requisition, CaseCtx()));
            Pin("character creation requires no active campaign", ShellTransitions.RejectReason(ShellScreen.CharGen, CaseCtx()));
            Pin("no campaign", ShellTransitions.RejectReason(ShellScreen.Hub, TitleCtx()));
            Pin("no campaign", ShellTransitions.RejectReason(ShellScreen.Case, TitleCtx()));
            Pin("no active case", ShellTransitions.RejectReason(ShellScreen.Case, DowntimeCtx()));
            Pin("no active case", ShellTransitions.RejectReason(ShellScreen.Case, NoCaseCtx()));
            Pin("no encounter", ShellTransitions.RejectReason(ShellScreen.Battle, CaseCtx()));
            Pin("campaign is not complete", ShellTransitions.RejectReason(ShellScreen.Epilogue, CaseCtx()));
            Pin("no campaign", ShellTransitions.RejectReason(ShellScreen.Epilogue, TitleCtx()));
            Pin("nothing to save", ShellTransitions.RejectReason(ShellScreen.Save, TitleCtx()));
            Pin("no retinue", ShellTransitions.RejectReason(ShellScreen.Loadout, TitleCtx()));
            Pin("no campaign", ShellTransitions.RejectReason(ShellScreen.SpendXp, TitleCtx()));
            Pin("no retinue", ShellTransitions.RejectReason(ShellScreen.Requisition, TitleCtx()));
            Pin("unknown screen", ShellTransitions.RejectReason((ShellScreen)99, TitleCtx()));
            Hold(ShellTransitions.CanResolveDowntime("downtime"));
            Hold(!ShellTransitions.CanResolveDowntime("case"));
            Hold(!ShellTransitions.CanResolveDowntime(null));
            Hold(ShellTransitions.CanRetryAfterDefeat(DefeatCtx()));
            Hold(!ShellTransitions.CanRetryAfterDefeat(CaseCtx()));
            Hold(!ShellTransitions.CanRetryAfterDefeat(BattleCtx()));
            Pin(ShellScreen.Title, ShellTransitions.ScreenForCampaign(TitleCtx()));
            Pin(ShellScreen.Case, ShellTransitions.ScreenForCampaign(CaseCtx()));
            Pin(ShellScreen.Hub, ShellTransitions.ScreenForCampaign(DowntimeCtx()));
            Pin(ShellScreen.Battle, ShellTransitions.ScreenForCampaign(BattleCtx()));
            Pin(ShellScreen.Epilogue, ShellTransitions.ScreenForCampaign(EpilogueCtx()));
            Pin(ShellScreen.Case, ShellTransitions.ScreenForCampaign(DefeatCtx()));
            Pin(ShellScreen.Hub, ShellTransitions.ScreenForCampaign(NoCaseCtx()));
            Boom<ShellRuleException>(() => ShellTransitions.Require(ShellScreen.Battle, CaseCtx()));
            try { ShellTransitions.Require(ShellScreen.Case, TitleCtx()); }
            catch (ShellRuleException ex)
            {
                Pin("invalid_transition", ex.Code);
                Pin("no campaign", ex.Message);
            }
        });

        Test("Session-INV-01 INV-02 INV-03 INV-04 INV-05 INV-06 rejected facade writes leave Screen unchanged", () =>
        {
            var shell = Fresh();
            Pin(ShellScreen.Title, shell.Screen);
            shell.OpenHub();
            Pin(ShellScreen.Title, shell.Screen);
            Pin("no campaign", shell.LastError);
            shell.OpenSave();
            Pin(ShellScreen.Title, shell.Screen);
            Pin("nothing to save", shell.LastError);
            shell.OpenLoadout();
            Pin(ShellScreen.Title, shell.Screen);
            Pin("no retinue", shell.LastError);
            shell.OpenRequisition();
            Pin(ShellScreen.Title, shell.Screen);
            Pin("no retinue", shell.LastError);
            shell.OpenSpendXp();
            Pin(ShellScreen.Title, shell.Screen);
            Pin("no campaign", shell.LastError);
            shell.OpenLoad();
            Pin(ShellScreen.Load, shell.Screen);
            Boom<ShellRuleException>(() => shell.CloseSave(), "no campaign");
            Pin(ShellScreen.Load, shell.Screen);

            ReadyCase(shell);
            Pin(ShellScreen.Case, shell.Screen);
            var ctx = shell.TransitionContext();
            Hold(ctx.HasCampaign);
            Pin("case", ctx.Phase);
            Hold(ctx.HasActiveCase);
            Hold(ctx.HasParty);
            Hold(!ctx.HasEncounter);
            Hold(!ctx.PendingEncounter);
            Hold(!ctx.CampaignCompleted);
            shell.OpenLoad();
            Pin(ShellScreen.Load, shell.Screen);
            shell.CloseSave();
            Pin(ShellScreen.Hub, shell.Screen);
        });

        Test("Session-INV-02 INV-03 INV-04 INV-05 Case Hub CharGen Battle SpendXp reachability", () =>
        {
            var shell = Fresh();
            Boom<ShellRuleException>(() => shell.Hub(), "no campaign is active");
            Boom<ShellRuleException>(() => shell.Case(), "no campaign is active");
            shell.StartNewCampaign();
            Pin(ShellScreen.CharGen, shell.Screen);
            Boom<ShellRuleException>(() => shell.Case(), "no campaign is active");
            ReadyCase(shell);
            Pin(ShellScreen.Case, shell.Screen);
            Pin("magister_briefing", shell.Case().SceneId);
            shell.OpenHub();
            Pin(ShellScreen.Hub, shell.Screen);
            shell.OpenSpendXp();
            Pin(ShellScreen.SpendXp, shell.Screen);
            shell.CloseSpendXp();
            Pin(ShellScreen.Hub, shell.Screen);
            Hold(!shell.ChooseCase("depart_for_pier_nine"));
            Pin("case choices are only available on the case screen", shell.LastError);
            Pin(ShellScreen.Hub, shell.Screen);
        });

        Test("Session-INV-06 Save Loadout Requisition require a retinue", () =>
        {
            var shell = Fresh();
            shell.StartNewCampaign();
            Pin(ShellScreen.CharGen, shell.Screen);
            shell.OpenSave();
            Pin("nothing to save", shell.LastError);
            Pin(ShellScreen.CharGen, shell.Screen);
            shell.OpenLoadout();
            Pin("no retinue", shell.LastError);
            Pin(ShellScreen.CharGen, shell.Screen);
            shell.OpenRequisition();
            Pin("no retinue", shell.LastError);
            Pin(ShellScreen.CharGen, shell.Screen);
            ReadyCase(shell);
            shell.OpenSave();
            Pin(ShellScreen.Save, shell.Screen);
            shell.CloseSave();
            Pin(ShellScreen.Case, shell.Screen);
            shell.OpenLoadout();
            Pin(ShellScreen.Loadout, shell.Screen);
            shell.CloseLoadout();
            Pin(ShellScreen.Case, shell.Screen);
            shell.OpenRequisition();
            Pin(ShellScreen.Requisition, shell.Screen);
            shell.CloseRequisition();
            Pin(ShellScreen.Case, shell.Screen);
        });

        Test("Session-INV-07 Fail writes LastError and LastMessage together", () =>
        {
            var shell = Fresh();
            shell.OpenHub();
            Pin("no campaign", shell.LastError);
            Pin("no campaign", shell.LastMessage);
            ReadyCase(shell);
            Hold(!shell.ChooseCase(""));
            Pin("choice is not available", shell.LastError);
            Pin("choice is not available", shell.LastMessage);
            Hold(!shell.ChooseCase("no_such_choice"));
            Pin("choice is not available", shell.LastError);
            Pin("choice is not available", shell.LastMessage);
            Hold(!shell.ResolveSparksChoice(true));
            Pin("no Lantern-Spark choice is waiting", shell.LastError);
            Pin("no Lantern-Spark choice is waiting", shell.LastMessage);
        });

        Test("Session-INV-08 successful actions clear LastError; GoTitle leaves LastMessage", () =>
        {
            var shell = Fresh();
            shell.OpenHub();
            Pin("no campaign", shell.LastError);
            Pin("no campaign", shell.LastMessage);
            shell.GoTitle();
            Pin(ShellScreen.Title, shell.Screen);
            Pin("", shell.LastError);
            Pin("no campaign", shell.LastMessage);
            shell.StartNewCampaign();
            Pin("", shell.LastError);
            Pin("Magister Ivelle waits on a name.", shell.LastMessage);
            ReadyCase(shell);
            Hold(!shell.ChooseCase("no_such_choice"));
            Pin("choice is not available", shell.LastError);
            Hold(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            Pin("", shell.LastError);
            Pin("", shell.LastMessage);
        });

        Test("Session-INV-40 failed load restores the previous screen without a successful Case write", () =>
        {
            WithSaveDir(dir =>
            {
                var shell = Fresh(dir);
                ReadyCase(shell);
                Pin(ShellScreen.Case, shell.Screen);
                Hold(shell.SaveGame("ok"), shell.LastError);
                File.WriteAllText(Path.Combine(dir, "bad.json"), "{not a save}");
                Hold(!shell.LoadGame("bad"));
                Pin(ShellScreen.Case, shell.Screen);
                Pin("save text is not valid JSON: 'n' is an invalid start of a property name. Expected a '\"'. LineNumber: 0 | BytePositionInLine: 1.", shell.LastError);
                Pin(shell.LastError, shell.LastMessage);
                Hold(shell.LoadGame("ok"), shell.LastError);
                Pin(ShellScreen.Case, shell.Screen);
            });
        });

        Test("Session-INV-01 overlay close returns to the opening screen", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            shell.OpenHub();
            shell.OpenLoadout();
            Pin(ShellScreen.Loadout, shell.Screen);
            shell.CloseLoadout();
            Pin(ShellScreen.Hub, shell.Screen);
            shell.OpenSpendXp();
            shell.CloseSpendXp();
            Pin(ShellScreen.Hub, shell.Screen);
            shell.OpenSave();
            shell.CloseSave();
            Pin(ShellScreen.Hub, shell.Screen);
            shell.OpenRequisition();
            shell.CloseRequisition();
            Pin(ShellScreen.Hub, shell.Screen);
            shell.LeaveSafehouse();
            Pin(ShellScreen.Case, shell.Screen);
            shell.OpenLoadout();
            shell.CloseLoadout();
            Pin(ShellScreen.Case, shell.Screen);
        });

        return tests;
    }
}
