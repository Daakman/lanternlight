using System.Text.Json;
using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignCaseEffectsExportTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-15 start case clamps discretion seals and floors heat", () =>
        {
            var caseDef = AshLedger;
            var low = CaseEngine.StartCase(caseDef, discretion: -3, seals: -2, heat: -4);
            CampaignRefactorSupport.CEq(0, low.Discretion);
            CampaignRefactorSupport.CEq(0, low.Seals);
            CampaignRefactorSupport.CEq(0, low.Heat);
            CampaignRefactorSupport.CEq("magister_briefing", low.CurrentSceneId);
            CampaignRefactorSupport.CSeq(["magister_briefing"], low.VisitedScenes);
            CampaignRefactorSupport.CEq(0, low.Flags.Count);
            var high = CaseEngine.StartCase(caseDef, discretion: 140, seals: 2, heat: 25);
            CampaignRefactorSupport.CEq(100, high.Discretion);
            CampaignRefactorSupport.CEq(2, high.Seals);
            CampaignRefactorSupport.CEq(25, high.Heat);
            var stay = AtPier(caseDef);
            stay = CaseEngine.StartCase(caseDef, discretion: 98, seals: 0);
            CaseEngine.ApplyChoice(caseDef, stay, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, stay, "take_quiet_brief");
            CampaignRefactorSupport.CEq(100, stay.Discretion);
            stay = CaseEngine.StartCase(caseDef, discretion: 4, seals: 1);
            CaseEngine.ApplyChoice(caseDef, stay, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, stay, "flash_authority");
            CampaignRefactorSupport.CEq(0, stay.Seals);
            CampaignRefactorSupport.CEq(0, stay.Discretion);
        });

        Test("Campaign-INV-16 case effects never write heat", () =>
        {
            var caseDef = CaseEngine.ValidateCase(GateCase());
            var state = CaseEngine.StartCase(caseDef, heat: 6);
            CaseEngine.ApplyChoice(caseDef, state, "mark_ready");
            CampaignRefactorSupport.CEq(6, state.Heat);
            CampaignRefactorSupport.CEq(70, state.Discretion);
            CampaignRefactorSupport.CTrue(state.Flags.Contains("ready"));
            CampaignRefactorSupport.CTrue(state.CluesFound.Contains("mark"));
            var ash = AshLedger;
            var pier = AtPier(ash);
            pier.Heat = 9;
            CaseEngine.ApplyChoice(ash, pier, "demand_escort");
            CampaignRefactorSupport.CEq(9, pier.Heat);
        });

        Test("Campaign-INV-17 pending encounter starts only when unresolved", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "tally_to_warehouse");
            CaseEngine.ApplyChoice(caseDef, state, "force_warehouse");
            CampaignRefactorSupport.CEq("warehouse_floor", state.PendingEncounter!.EncounterId);
            CaseEngine.ResolvePendingEncounter(state, "victory");
            CampaignRefactorSupport.CTrue(state.PendingEncounter is null);
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, state).Contains("force_warehouse"));
            CaseEngine.ApplyChoice(caseDef, state, "warehouse_to_tally");
            CaseEngine.ApplyChoice(caseDef, state, "tally_to_warehouse");
            CampaignRefactorSupport.CTrue(state.PendingEncounter is null);
        });

        Test("Campaign-INV-18 encounter outcomes and default victory", () =>
        {
            var caseDef = AshLedger;
            CaseRunState FreshFight()
            {
                var run = AtTally(caseDef);
                CaseEngine.ApplyChoice(caseDef, run, "tally_to_warehouse");
                CaseEngine.ApplyChoice(caseDef, run, "force_warehouse");
                return run;
            }

            var defeat = FreshFight();
            var defeatResult = CaseEngine.ResolvePendingEncounter(defeat, "defeat");
            CampaignRefactorSupport.CEq(true, defeatResult["ok"]);
            CampaignRefactorSupport.CEq("defeat", defeatResult["outcome"]);
            CampaignRefactorSupport.CEq("warehouse_floor", defeat.PendingEncounter!.EncounterId);
            CampaignRefactorSupport.CEq(0, defeat.ResolvedEncounters.Count);
            CampaignRefactorSupport.CEq(0, CaseEngine.GetAvailableChoices(caseDef, defeat).Count);

            var retreat = FreshFight();
            var retreatResult = CaseEngine.ResolvePendingEncounter(retreat, "retreated");
            CampaignRefactorSupport.CEq("retreated", retreatResult["outcome"]);
            CampaignRefactorSupport.CEq("warehouse_floor", retreat.PendingEncounter!.EncounterId);

            var victory = FreshFight();
            var victoryResult = CaseEngine.ResolvePendingEncounter(victory);
            CampaignRefactorSupport.CEq("victory", victoryResult["outcome"]);
            CampaignRefactorSupport.CTrue(victory.PendingEncounter is null);
            CampaignRefactorSupport.CSeq(["warehouse_floor"], victory.ResolvedEncounters);
            CampaignRefactorSupport.CSeq(["cinder_warehouse"], victory.ResolvedConflicts);
            CampaignRefactorSupport.CTrue(CaseEngine.GetAvailableChoices(caseDef, victory).Count > 0);

            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ResolvePendingEncounter(victory, "victory"), "no_pending_encounter");
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ResolvePendingEncounter(FreshFight(), "draw"), "invalid_outcome");
        });

        Test("Campaign-INV-19 ending sets completed ending and debrief", () =>
        {
            var caseDef = AshLedger;
            var state = CaseEngine.StartCase(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, state, "demand_escort");
            CaseEngine.ApplyChoice(caseDef, state, "abandon_case");
            CampaignRefactorSupport.CEq(true, state.Completed);
            CampaignRefactorSupport.CEq("retinue_exposed", state.EndingId);
            CampaignRefactorSupport.CEq(120, state.Debrief!.XpReward);
            CampaignRefactorSupport.CEq(0, state.Debrief.SwayReward);
            CampaignRefactorSupport.CEq("exposed", state.Debrief.EndingTier);
            CampaignRefactorSupport.CEq("Pier Nine kept its book, or destroyed it. The retinue is exposed, and the next investigation will start from a colder room.", state.Debrief.Summary);
            CampaignRefactorSupport.CEq(true, state.StepLog[^1].Completed);
            CampaignRefactorSupport.CEq("retinue_exposed", state.StepLog[^1].EndingId);
        });

        Test("Campaign-INV-21 scene text uses first matching variant", () =>
        {
            var caseDef = CaseEngine.ValidateCase(GateCase());
            var scene = caseDef.GetProperty("scenes").GetProperty("hub");
            var state = CaseEngine.StartCase(caseDef);
            CampaignRefactorSupport.CEq("A quiet room.", CaseEngine.SceneText(scene, state));
            state.CluesFound.Add("mark");
            CampaignRefactorSupport.CEq("Clue text.", CaseEngine.SceneText(scene, state));
            state.Flags.Add("ready");
            CampaignRefactorSupport.CEq("Flag text.", CaseEngine.SceneText(scene, state));
            state.Flags.Add("blocked");
            CampaignRefactorSupport.CEq("Flag text.", CaseEngine.SceneText(scene, state));
            state.Flags.Remove("ready");
            CampaignRefactorSupport.CEq("A quiet room.", CaseEngine.SceneText(scene, state));

            var warehouse = AshLedger.GetProperty("scenes").GetProperty("cinder_warehouse");
            var ash = AtTally(AshLedger);
            CaseEngine.ApplyChoice(AshLedger, ash, "tally_to_warehouse");
            var baseText = warehouse.GetProperty("text").GetString();
            CampaignRefactorSupport.CEq(baseText, CaseEngine.SceneText(warehouse, ash));
            ash.Flags.Add("warehouse_fight");
            CampaignRefactorSupport.CTrue(CaseEngine.SceneText(warehouse, ash) != baseText);
            CampaignRefactorSupport.CTrue(CaseEngine.SceneText(warehouse, ash).Contains("emptied of knives"));
        });

        Test("Campaign-INV-54 campaign stores pending encounter and starts no battle", () =>
        {
            var campaign = Emberreach;
            var hub = Hub(Member("vess", "Vess"));
            var state = Campaign.StartCampaign(campaign, hub, seed: 42, sway: 40);
            PlayAshClean(campaign, state, settleOnComplete: false);
            CampaignRefactorSupport.CEq(true, state.CaseState!.Completed);
            CampaignRefactorSupport.CTrue(state.CaseState.PendingEncounter is null);
            CampaignRefactorSupport.CEq("case", state.Phase);

            var fight = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess")), seed: 42, sway: 40);
            Campaign.ApplyCampaignChoice(campaign, fight, "depart_for_pier_nine", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, fight, "take_quiet_brief", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, fight, "search_pilings", 20, 50, settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, fight, "follow_ash_stain", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, fight, "decode_ash_ledger", 20, 50, settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, fight, "tally_to_warehouse", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, fight, "force_warehouse", settleOnComplete: false);
            CampaignRefactorSupport.CEq("warehouse_floor", fight.CaseState!.PendingEncounter!.EncounterId);
            CampaignRefactorSupport.CEq(0, CaseEngine.GetAvailableChoices(campaign.Cases["ash_ledger"], fight.CaseState).Count);
            CampaignRefactorSupport.CEq("case", fight.Phase);
            CampaignRefactorSupport.CEq(false, fight.Completed);
        });

        return tests;
    }
}
