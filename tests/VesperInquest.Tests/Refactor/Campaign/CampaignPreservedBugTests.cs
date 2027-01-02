using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignPreservedBugTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("preserved bug B15 pending encounter clears case choices, fix later", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "tally_to_warehouse");
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Count > 0);
            CaseEngine.ApplyChoice(caseDef, state, "force_warehouse");
            CampaignRefactorSupport.CEq(0, CaseEngine.GetAvailableChoices(caseDef, state).Count);
            CaseEngine.ResolvePendingEncounter(state, "defeat");
            CampaignRefactorSupport.CEq(0, CaseEngine.GetAvailableChoices(caseDef, state).Count);
            CaseEngine.ResolvePendingEncounter(state, "victory");
            CampaignRefactorSupport.CTrue(CaseEngine.GetAvailableChoices(caseDef, state).Count > 0);
        });

        Test("preserved bug B08 campaign keeps two-draw downtime and investigation d100, fix later", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess"));
            var rng = new LcgRng((int)CycleSeed(hub), catalog);
            CampaignRefactorSupport.CEq(27, TwoDraw(rng));
            Downtime.AssignDowntimeAction(hub, "vess", "recuperate", data: catalog);
            var cycle = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            var test = (Dictionary<string, object?>)((Dictionary<string, object?>)((List<object?>)cycle["members"]!)[0]!)["test"]!;
            CampaignRefactorSupport.CEq(27, Convert.ToInt32(test["roll"]));

            var script = new CampaignScriptRng(2, 3);
            var req = Investigation.RequisitionItem(script, Snapshot(Member("vess", "Vess")), "field_dressing", Rules);
            CampaignRefactorSupport.CEq(2, script.Calls);
            CampaignRefactorSupport.CEq(23, req.Roll);
            var invScript = new CampaignScriptRng(1, 2);
            var lead = Investigation.InvestigateLead(invScript, Snapshot(Member("vess", "Vess")), Investigation.NewInvestigationState(Rules),
                "trace_the_silence", "awareness", "normal", Rules);
            CampaignRefactorSupport.CEq(2, invScript.Calls);
            CampaignRefactorSupport.CEq(12, lead.Roll);
        });

        Test("preserved bug B21 case assist cap two plus ten max twenty, fix later", () =>
        {
            CampaignRefactorSupport.CEq(0, CaseEngine.AssistBonus(0));
            CampaignRefactorSupport.CEq(10, CaseEngine.AssistBonus(1));
            CampaignRefactorSupport.CEq(20, CaseEngine.AssistBonus(2));
            CampaignRefactorSupport.CEq(20, CaseEngine.AssistBonus(3));
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            var assisted = CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 48, 40, qualifiedAssistants: 3);
            CampaignRefactorSupport.CEq(20, assisted.Test!.AssistBonus);
            CampaignRefactorSupport.CEq(2, assisted.Test.AssistantsCounted);
            CampaignRefactorSupport.CEq(60, assisted.Test.Target);
        });

        Test("preserved bug B48 apply copies hub heat decline and reroll do not, fix later", () =>
        {
            var campaign = Emberreach;
            var hub = Hub(Member("vess", "Vess"));
            hub.Heat = 5;
            var state = Campaign.StartCampaign(campaign, hub, discretion: 50, seals: 2, seed: 42, sway: 40);
            CampaignRefactorSupport.CEq(5, state.CaseState!.Heat);
            state.CaseState.Heat = 1;
            Campaign.ApplyCampaignChoice(campaign, state, "depart_for_pier_nine", settleOnComplete: false);
            CampaignRefactorSupport.CEq(5, state.CaseState.Heat);
            CampaignRefactorSupport.CEq(5, state.Hub.Heat);

            Campaign.ApplyCampaignChoice(campaign, state, "take_quiet_brief", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "search_pilings", 20, 50, settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "follow_ash_stain", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "decode_ash_ledger", 90, 40, lanternSparks: 1, settleOnComplete: false);
            state.CaseState!.Heat = 14;
            state.Hub.Heat = 5;
            Campaign.DeclineCampaignReroll(campaign, state, settleOnComplete: false);
            CampaignRefactorSupport.CEq(14, state.CaseState.Heat);
            CampaignRefactorSupport.CEq(5, state.Hub.Heat);
        });

        Test("Campaign preserved quirks clue import skip and completed boolean", () =>
        {
            var imported = CaseEngine.ImportCaseProgress(Parse(
                """
                {
                  "case_id": "ash_ledger",
                  "current_scene_id": "pier_nine",
                  "clues_found": ["ask_if_cell_burns"],
                  "resolved_choices": { "pier_nine": "bad" }
                }
                """));
            CampaignRefactorSupport.CSeq(["ask_if_cell_burns"], imported.CluesFound);
            CampaignRefactorSupport.CEq(0, imported.ResolvedChoices.Count);
            try
            {
                CaseEngine.ImportCaseProgress(Parse(
                    """
                    { "case_id": "ash_ledger", "current_scene_id": "pier_nine", "flags": [1] }
                    """));
                throw new InvalidOperationException("expected non-string flag to throw");
            }
            catch (InvalidOperationException ex) when (ex.Message != "expected non-string flag to throw") { }

            var campaign = Campaign.ImportCampaignProgress(Parse(
                """
                { "campaign_id": "emberreach_arc", "phase": "case", "chapter_index": 0, "completed": 1 }
                """), DataDir);
            CampaignRefactorSupport.CEq(false, campaign.Completed);
        });

        return tests;
    }
}
