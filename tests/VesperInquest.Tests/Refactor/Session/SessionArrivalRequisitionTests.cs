using VesperInquest.Core;
using static SessionHarness;

/// <summary>Arrival banner revision, requisition scope, and FollowLead draws.</summary>
static class SessionArrivalRequisitionTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Session-INV-34 SetArrivalState bumps revision only when scene or dismissed changes", () =>
        {
            var shell = Fresh();
            Pin("", shell.ArrivalSceneId);
            Hold(!shell.ArrivalDismissed);
            Pin(0, shell.ArrivalRevision);
            shell.SetArrivalState("magister_briefing", false);
            Pin("magister_briefing", shell.ArrivalSceneId);
            Hold(!shell.ArrivalDismissed);
            Pin(1, shell.ArrivalRevision);
            shell.SetArrivalState("magister_briefing", false);
            Pin(1, shell.ArrivalRevision);
            shell.SetArrivalState("magister_briefing", true);
            Hold(shell.ArrivalDismissed);
            Pin(2, shell.ArrivalRevision);
            shell.SetArrivalState(null!, true);
            Pin("", shell.ArrivalSceneId);
            Hold(shell.ArrivalDismissed);
            Pin(3, shell.ArrivalRevision);
        });

        Test("Session-INV-34 StartNewCampaign resets arrival and bumps revision; load restore does not resurrect a dismissed banner", () =>
        {
            WithSaveDir(dir =>
            {
                var shell = Fresh(dir);
                ReadyCase(shell);
                Pin(1, shell.ArrivalRevision);
                shell.SetArrivalState("magister_briefing", true);
                Pin(2, shell.ArrivalRevision);
                Hold(shell.SaveGame("arrival"), shell.LastError);
                var loaded = Fresh(dir);
                Hold(loaded.LoadGame("arrival"), loaded.LastError);
                Pin("magister_briefing", loaded.ArrivalSceneId);
                Hold(loaded.ArrivalDismissed);
                Hold(loaded.ArrivalRevision >= 1);

                shell.StartNewCampaign();
                Pin("", shell.ArrivalSceneId);
                Hold(!shell.ArrivalDismissed);
                Pin(3, shell.ArrivalRevision);
            });
        });

        Test("Session-INV-34 failed load rolls arrival state back", () =>
        {
            WithSaveDir(dir =>
            {
                var shell = Fresh(dir);
                ReadyCase(shell);
                shell.SetArrivalState("magister_briefing", true);
                Hold(shell.SaveGame("arrival"), shell.LastError);
                var target = Fresh(dir);
                ReadyCase(target);
                target.SetArrivalState("pier_nine", false);
                var revision = target.ArrivalRevision;
                File.WriteAllText(Path.Combine(dir, "arrival.json"), "{not a save}");
                Hold(!target.LoadGame("arrival"));
                Pin("pier_nine", target.ArrivalSceneId);
                Hold(!target.ArrivalDismissed);
                Pin(revision, target.ArrivalRevision);
                Pin(ShellScreen.Case, target.Screen);
            });
        });

        Test("Session-INV-06 requisition requires the Requisition screen and one attempt per item per case", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            Hold(!shell.RequisitionItem("hooded_lantern"));
            Pin("open the requisition list first", shell.LastError);
            shell.OpenHub();
            shell.OpenRequisition();
            Pin(ShellScreen.Requisition, shell.Screen);
            var first = shell.RequisitionChoices()[0];
            Pin("hooded_lantern", first.Id);
            Hold(first.Enabled);
            Hold(!shell.RequisitionItem("hooded_lantern"));
            Pin("Acolyte Vale is refused Hooded Lantern.", shell.LastMessage);
            Pin("", shell.LastError);
            Hold(!shell.RequisitionChoices().First(o => o.Id == "hooded_lantern").Enabled);
            Hold(!shell.RequisitionItem("hooded_lantern"));
            Pin("that store has already been asked for this case", shell.LastError);
            shell.CloseRequisition();
            shell.LeaveSafehouse();
            shell.OpenHub();
            shell.OpenRequisition();
            Hold(!shell.RequisitionItem("hooded_lantern"));
            Pin("that store has already been asked for this case", shell.LastError);
        });

        Test("Session-INV-06 requisition success writes inventory and gear; default member is Members[0]", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Sway = 90;
            lead.Snapshot.Inventory.Remove("far_glass");
            lead.Snapshot.Gear.Remove("far_glass");
            shell.OpenHub();
            shell.OpenRequisition();
            shell.ForcedRoll = 1;
            var ok = shell.RequisitionItem("far_glass");
            Hold(ok, shell.LastError + " " + shell.LastMessage);
            Pin("Acolyte Vale requisitions Far-Glass.", shell.LastMessage);
            Hold(lead.Snapshot.Inventory.Contains("far_glass"));
            Hold(lead.Snapshot.Gear.Contains("far_glass"));
            Hold(shell.RequisitionChoices().All(o => o.Id != "far_glass"));
        });

        Test("Session-INV-10 FollowLead ignores ForcedTarget, clears only ForcedRoll, and removes the lead on failure", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            var lead = shell.Party!.Members[0];
            Pin(53, shell.SkillTarget(lead.Snapshot, "per", "wits"));
            shell.CampaignState!.Hub.Leads.Add(new Dictionary<string, object?>
            {
                ["id"] = "rumor_ft",
                ["title"] = "A quiet berth",
                ["member_id"] = lead.Id,
                ["discretion_risk"] = 3,
            });
            var discretion = shell.CampaignState.Hub.Discretion;
            shell.ForcedTarget = 1;
            shell.ForcedRoll = 100;
            Hold(shell.FollowLead("rumor_ft"), shell.LastError);
            Pin("Acolyte Vale follows A quiet berth and comes back with nothing the case can use.", shell.LastMessage);
            Pin<int?>(null, shell.ForcedRoll);
            Pin(1, shell.ForcedTarget);
            Pin(0, shell.CampaignState.Hub.Leads.Count);
            Pin(Math.Clamp(discretion - 3, 0, 100), shell.CampaignState.Hub.Discretion);
            Hold(!shell.FollowLead("rumor_ft"));
            Pin("that lead is not on the board", shell.LastError);
        });

        Test("Session-INV-09 FollowLead success uses one Shell draw and writes the lead flag", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            var lead = shell.Party!.Members[0];
            shell.CampaignState!.Hub.Leads.Add(new Dictionary<string, object?>
            {
                ["id"] = "rumor_ok",
                ["title"] = "A quiet berth",
                ["member_id"] = lead.Id,
                ["discretion_risk"] = 3,
            });
            shell.ForcedRoll = 1;
            Hold(shell.FollowLead("rumor_ok"), shell.LastError);
            Pin("Acolyte Vale follows A quiet berth and brings back something the case can use.", shell.LastMessage);
            Pin(0, shell.CampaignState.Hub.Leads.Count);
            Hold(shell.CampaignState.CaseState!.Flags.Contains("lead_rumor_ok"));
            Hold(shell.CampaignState.CaseState.CluesFound.Contains("lead_rumor_ok"));
        });

        Test("Session-INV-09 unforced FollowLead after omen uses shell draw 23 against wits 53", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            var lead = shell.Party!.Members[0];
            shell.CampaignState!.Hub.Leads.Add(new Dictionary<string, object?>
            {
                ["id"] = "rumor_seed",
                ["title"] = "A quiet berth",
                ["member_id"] = lead.Id,
                ["discretion_risk"] = 0,
            });
            Pin(23, AfterOmen(42).D100());
            Hold(shell.FollowLead("rumor_seed"), shell.LastError);
            Pin("Acolyte Vale follows A quiet berth and brings back something the case can use.", shell.LastMessage);
        });

        Test("Session-INV-32 SkillTarget consumes a matching prepared bonus once and drops an expired bonus", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            var lead = shell.Party!.Members[0];
            Pin(33, shell.SkillTarget(lead.Snapshot, "per", "awareness"));
            shell.CampaignState!.Hub.PreparedBonuses[lead.Id] = new Dictionary<string, object?>
            {
                ["skill_id"] = "awareness",
                ["bonus"] = 10,
                ["expires_cycle"] = shell.CampaignState.Hub.Cycle + 1,
            };
            Pin(43, shell.SkillTarget(lead.Snapshot, "per", "awareness"));
            Pin(33, shell.SkillTarget(lead.Snapshot, "per", "awareness"));
            Hold(!shell.CampaignState.Hub.PreparedBonuses.ContainsKey(lead.Id));
            shell.CampaignState.Hub.PreparedBonuses[lead.Id] = new Dictionary<string, object?>
            {
                ["skill_id"] = "awareness",
                ["bonus"] = 10,
                ["expires_cycle"] = shell.CampaignState.Hub.Cycle - 1,
            };
            Pin(0, shell.CampaignState.Hub.Cycle);
            Pin(33, shell.SkillTarget(lead.Snapshot, "per", "awareness"));
            Hold(!shell.CampaignState.Hub.PreparedBonuses.ContainsKey(lead.Id));
        });

        return tests;
    }
}
