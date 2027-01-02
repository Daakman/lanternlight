using VesperInquest.Core;
using static SessionHarness;

/// <summary>View defaults, Heat/seal copies, introduced members, Hub flags.</summary>
static class SessionViewSyncTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Session-INV-14 Case copies Hub Heat onto CaseState before the view", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            shell.CampaignState!.Hub.Heat = 17;
            shell.CampaignState.CaseState!.Heat = 3;
            var view = shell.Case();
            Pin(17, shell.CampaignState.CaseState.Heat);
            Pin(17, shell.CampaignState.Hub.Heat);
            Pin("magister_briefing", view.SceneId);
            Pin("ash_ledger", view.CaseId);
        });

        Test("Session-INV-15 preserved bug B48, fix later: SyncPartySeals copies campaign seals; title skirmish leaves party seals", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            Pin(1, shell.Party!.Seals);
            Pin(1, shell.CampaignState!.Seals);
            Hold(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            Hold(shell.ChooseCase("flash_authority"), shell.LastError);
            Pin(0, shell.CampaignState.Seals);
            Pin(0, shell.CampaignState.CaseState!.Seals);
            Pin(0, shell.Party.Seals);
            Pin("Lanternate Seal: badge of office. Formal invocations are spent; the badge still marks the warrant, but doors that demand a sealed flash stay shut.", shell.Case().SealLabel);
            var flash = shell.Case().Choices.First(c => c.Id == "flash_authority");
            Hold(!flash.Enabled);
            Pin(shell.Case().SealLabel, flash.Description);
            Hold(!shell.ChooseCase("flash_authority"));
            Pin(shell.Case().SealLabel, shell.LastError);

            var skirmish = Fresh();
            skirmish.QuickSkirmish();
            Pin(0, skirmish.Party!.Seals);
            Hold(skirmish.CampaignState is null);
        });

        Test("Session-INV-33 empty introduced set shows every hub member; a non-empty set still shows the leader", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            shell.OpenHub();
            Pin("acolyte_vale_1,companion_bren", string.Join(",", shell.Hub().Party.Select(r => r.Id)));
            Party.AddMember(shell.Party!, new PartyMember
            {
                Id = "hidden_helper",
                Name = "Hidden Helper",
                Role = "case_scribe",
                Active = true,
                Snapshot = new MemberSnapshot { Name = "Hidden Helper", MaxWounds = 8, Wounds = 8 },
            });
            Pin("acolyte_vale_1,companion_bren", string.Join(",", shell.Hub().Party.Select(r => r.Id)));
            Hold(shell.Hub().Party.All(r => r.Name != "Hidden Helper"));
            Hold(shell.Hub().Party.Any(r => r.Id == "acolyte_vale_1"));
        });

        Test("Session-INV-39 HubView.CanLeave is always true while Bren duty is undecided", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Hold(!shell.BrenDutyDecided);
            shell.OpenHub();
            var hub = shell.Hub();
            Hold(hub.CanLeave);
            Hold(hub.CanLaunchCase);
            Pin("Launch Next Case", hub.LaunchLabel);
            Pin("Leave the Safe House and return to the case", hub.LeaveLabel);
            Pin("Vesper Inquest", shell.Title().Title);
            Pin("The Emberreach Arc", shell.Title().Subtitle);
            Hold(!shell.Title().CanLoad);
        });

        Test("Session-INV-22 ChooseCase Bren open from Hub is legal", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            Hold(shell.ChooseCase("dialogue:open:Acolyte Bren"), shell.LastError);
            Pin(ShellScreen.Case, shell.Screen);
            Hold(shell.Case().InDialogue);
            Pin("Acolyte Bren", shell.Case().DialogueNpc);
        });

        Test("Session-INV-37 view default labels stay exact", () =>
        {
            Pin("Vesper Inquest", new TitleView().Title);
            Pin("The Emberreach Arc", new TitleView().Subtitle);
            Pin("Launch Next Case", new HubView().LaunchLabel);
            Pin("Leave the Safe House and return to the case", new HubView().LeaveLabel);
            Pin("Return to Case", new BattleView().LeaveLabel);
            Pin("Return to the Safe House", new SpendXpView().ReturnLabel);
            Pin("Back", new LoadoutView().ReturnLabel);
            var shell = Fresh();
            ReadyCase(shell);
            shell.OpenHub();
            shell.OpenSpendXp();
            var spend = shell.SpendXp();
            Pin("Return to the Safe House", spend.ReturnLabel);
            Pin("Intelligence (INT),Willpower (WP),Perception (PER),Presence (PRS)",
                string.Join(",", spend.Characteristics.Select(o => o.Label)));
            shell.CloseSpendXp();
            shell.OpenLoadout();
            Pin("Return to the Safe House", shell.Loadout().ReturnLabel);
            Pin("Acolyte Bren is the field acolyte Magister Ivelle assigned to this retinue. Specialty: Ash-Warden. Currently accompanying the retinue.",
                shell.Hub().CompanionNote);
        });

        Test("Session-INV-08 LaunchNextCase with no campaign fails; with a case returns to Case", () =>
        {
            var shell = Fresh();
            shell.LaunchNextCase();
            Pin("no campaign", shell.LastError);
            Pin(ShellScreen.Title, shell.Screen);
            ReadyCase(shell);
            shell.OpenHub();
            shell.LaunchNextCase();
            Pin(ShellScreen.Case, shell.Screen);
        });

        Test("Session-INV-14 Case repairs a missing scene id to the case start scene", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            shell.CampaignState!.CaseState!.CurrentSceneId = "no_such_scene";
            var view = shell.Case();
            Pin("magister_briefing", view.SceneId);
            Pin("magister_briefing", shell.CampaignState.CaseState.CurrentSceneId);
        });

        return tests;
    }
}
