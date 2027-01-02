using VesperInquest.Core;
using static SessionHarness;

/// <summary>Campaign start, Bren duty, dialogue, pause/restore, and skirmish routing.</summary>
static class SessionCampaignFlowTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Session-INV-04 INV-21 FinishCharGen offers Bren and leaves duty undecided", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Pin(ShellScreen.Case, shell.Screen);
            Pin("The Emberreach Arc opens in the Magister's Study.", shell.LastMessage);
            Pin(2, shell.Party!.Members.Count);
            Pin("acolyte_vale_1", shell.Party.Members[0].Id);
            Pin(GameShell.CompanionBrenId, shell.Party.Members[1].Id);
            Pin("Acolyte Bren", shell.Party.Members[1].Name);
            Hold(shell.Party.Members[1].Active);
            Hold(!shell.BrenDutyDecided);
            var view = shell.Case();
            Pin("dialogue:open:Acolyte Bren", view.Choices[0].Id);
            Pin("Speak with Acolyte Bren", view.Choices[0].Label);
            Pin("take_bren_along", view.Choices[1].Id);
            Pin("leave_bren_at_safehouse", view.Choices[2].Id);
            Pin("dialogue:open:Magister Ivelle", view.Choices[3].Id);
            Pin("[Travel → Pier Nine] Depart for Pier Nine", view.Choices[4].Label);
            Hold(view.Choices[4].Travels);
        });

        Test("Session-INV-21 preserved bug B19, fix later: travel and LeaveSafehouse fail until Bren duty is decided", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Hold(!shell.ChooseCase("depart_for_pier_nine"));
            Pin("Decide with Acolyte Bren first: tell him to come with you or stay behind.", shell.LastError);
            Pin(shell.LastError, shell.LastMessage);
            Pin(ShellScreen.Case, shell.Screen);
            Pin("magister_briefing", shell.Case().SceneId);
            shell.OpenHub();
            Hold(shell.Hub().CanLeave);
            shell.LeaveSafehouse();
            Pin(ShellScreen.Hub, shell.Screen);
            Pin("Decide with Acolyte Bren first: tell him to come with you or stay behind.", shell.LastError);
            Hold(shell.ChooseCase("dialogue:open:Acolyte Bren"), shell.LastError);
            Pin(ShellScreen.Case, shell.Screen);
            Hold(shell.Case().InDialogue);
            Pin("Acolyte Bren", shell.Case().DialogueNpc);
            Pin("take_bren_along,leave_bren_at_safehouse,dialogue:close", string.Join(",", shell.Case().Choices.Select(c => c.Id)));
            Hold(shell.ChooseCase("take_bren_along"), shell.LastError);
            Pin("Acolyte Bren checks his field kit and falls in with the retinue.", shell.LastMessage);
            Hold(shell.BrenDutyDecided);
            Hold(shell.Party!.MemberById(GameShell.CompanionBrenId)!.Active);
            Hold(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            Pin("pier_nine", shell.Case().SceneId);
        });

        Test("Session-INV-21 Bren stay and toggle messages", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Hold(shell.ChooseCase("leave_bren_at_safehouse"), shell.LastError);
            Pin("Acolyte Bren stays at the Safe House to keep the grate and the lamp.", shell.LastMessage);
            Hold(shell.BrenDutyDecided);
            Hold(!shell.Party!.MemberById(GameShell.CompanionBrenId)!.Active);
            Hold(shell.ToggleBrenAccompanying(), shell.LastError);
            Pin("Acolyte Bren checks his field kit and falls in with the retinue.", shell.LastMessage);
            Hold(shell.Party.MemberById(GameShell.CompanionBrenId)!.Active);
            var bare = Fresh();
            Hold(!bare.ToggleBrenAccompanying());
            Pin("Acolyte Bren is not assigned to this retinue", bare.LastError);
        });

        Test("Session-INV-22 INV-23 dialogue open close and Hub Bren exception", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            Hold(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            var open = shell.Case();
            Hold(open.InDialogue);
            Pin("Magister Ivelle", open.DialogueNpc);
            Pin("Ivelle does not rise. The warrant stays under her hand. \"Ask what you need. The harbour will not wait on courtesy.\"", open.DialoguePrompt);
            Pin("ask_why_pier_nine,ask_seal_authority,ask_if_retinue_burns,ask_about_acolyte_bren,dialogue:close",
                string.Join(",", open.Choices.Select(c => c.Id)));
            Hold(open.Choices.All(c => c.Id != "depart_for_pier_nine"));
            Hold(shell.ChooseCase("dialogue:close"), shell.LastError);
            Pin("You finish speaking with Magister Ivelle and step back.", shell.LastMessage);
            Hold(!shell.Case().InDialogue);
            Hold(!shell.ChooseCase("dialogue:open:Nobody"));
            Pin("that person is not here to speak with", shell.LastError);
            Hold(shell.ChooseCase("dialogue:close"), shell.LastError);
            Pin("You step back from the conversation.", shell.LastMessage);
            shell.OpenHub();
            Hold(!shell.ChooseCase("dialogue:open:Magister Ivelle"));
            Pin("case choices are only available on the case screen", shell.LastError);
            Pin(ShellScreen.Hub, shell.Screen);
        });

        Test("Session-INV-23 dialogue hides other scene actions and keeps Bren duty rows", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Hold(shell.ChooseCase("dialogue:open:Acolyte Bren"), shell.LastError);
            var view = shell.Case();
            Hold(view.InDialogue);
            Hold(view.Choices.All(c => c.Id is "take_bren_along" or "leave_bren_at_safehouse" or "dialogue:close"));
            Hold(shell.ChooseCase("take_bren_along"), shell.LastError);
            Hold(shell.Case().InDialogue);
            Pin("leave_bren_at_safehouse,dialogue:close", string.Join(",", shell.Case().Choices.Select(c => c.Id)));
        });

        Test("Session-INV-16 OpenHub pauses the scene and LeaveSafehouse restores it", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            Hold(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            Pin("pier_nine", shell.Case().SceneId);
            shell.OpenHub();
            Pin(ShellScreen.Hub, shell.Screen);
            Pin("", shell.LastError);
            shell.LeaveSafehouse();
            Pin(ShellScreen.Case, shell.Screen);
            Pin("pier_nine", shell.Case().SceneId);
        });

        Test("Session-INV-03 QuickSkirmish enters Battle and LeaveBattle returns Title with no campaign", () =>
        {
            var shell = Fresh();
            shell.QuickSkirmish();
            Pin(ShellScreen.Battle, shell.Screen);
            Hold(shell.CampaignState is null);
            Pin(2, shell.Party!.Members.Count);
            Pin(0, shell.Party.Seals);
            Pin("Quick tactical skirmish on Pier Nine.", shell.LastMessage);
            Hold(shell.AutoFight(), shell.LastError);
            Hold(shell.Encounter!.Status is "victory" or "defeat" or "retreated");
            shell.LeaveBattle();
            Pin(ShellScreen.Title, shell.Screen);
            Hold(shell.CampaignState is null);
            Hold(shell.Encounter is null);
        });

        Test("Session-INV-24 pending encounter leaves Case choices empty", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            WalkWarehouseLoud(shell);
            DefeatActiveEncounter(shell);
            Pin(ShellScreen.Case, shell.Screen);
            Hold(shell.CampaignState!.CaseState!.PendingEncounter is not null);
            var view = shell.Case();
            Hold(view.PendingEncounter);
            Pin(0, view.Choices.Count);
            Hold(shell.CampaignState.CaseState.PendingEncounter is not null);
        });

        Test("Session-INV-03 EnterPendingEncounter retries the warehouse fight", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            WalkWarehouseLoud(shell);
            DefeatActiveEncounter(shell);
            shell.OpenHub();
            Hold(shell.EnterPendingEncounter(), shell.LastError);
            Pin(ShellScreen.Battle, shell.Screen);
            Hold(shell.Encounter is not null);
        });

        Test("Session-INV-25 completed case shows only continue_from_ending", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            void Choose(string id)
            {
                if (shell.Screen == ShellScreen.Battle)
                    WinActiveEncounter(shell);
                if (shell.Screen == ShellScreen.Hub && shell.CampaignState?.Phase == "case")
                    shell.LeaveSafehouse();
                shell.ForcedRoll = 1;
                Hold(shell.ChooseCase(id), $"{id}: {shell.LastError}");
            }
            Choose("depart_for_pier_nine");
            Choose("take_quiet_brief");
            Choose("search_pilings");
            Choose("follow_ash_stain");
            Choose("decode_ash_ledger");
            Choose("tally_to_warehouse");
            Choose("infiltrate_stacks");
            Choose("warehouse_to_shrine");
            Choose("read_rite");
            Choose("shrine_to_confrontation");
            Choose("quiet_purge");
            if (shell.Screen == ShellScreen.Battle)
                WinActiveEncounter(shell);
            Hold(shell.CampaignState!.CaseState!.Completed);
            Pin(ShellScreen.Case, shell.Screen);
            var view = shell.Case();
            Hold(view.Completed);
            Pin(1, view.Choices.Count);
            Pin("continue_from_ending", view.Choices[0].Id);
            Pin("Continue to the Safe House", view.Choices[0].Label);
            Hold(shell.ChooseCase("continue_from_ending"), shell.LastError);
            Pin(ShellScreen.Hub, shell.Screen);
            Pin("downtime", shell.CampaignState.Phase);
            var hub = shell.Hub();
            Hold(hub.CanLaunchCase);
            Pin("Resolve Cycle and Launch Next Case", hub.LaunchLabel);
        });

        Test("Session-INV-08 ResolveDowntime mid-case fails with the exact string", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            Hold(!shell.ResolveDowntime());
            Pin("the retinue is not in downtime", shell.LastError);
            Pin(shell.LastError, shell.LastMessage);
        });

        return tests;
    }
}
