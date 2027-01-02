using System.Text.Json;
using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignExportImportTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-51 case export import round trip and legacy ids", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 20, 50);
            var exported = CaseEngine.ExportCaseProgress(state);
            CampaignRefactorSupport.CSeq(
            [
                "case_id", "current_scene_id", "visited_scenes", "flags", "clues_found", "discretion", "heat", "seals",
                "sway_delta", "corruption_delta", "fracture_delta", "pending_encounter", "completed", "ending_id", "debrief",
                "step_log", "resolved_choices", "pending_reroll", "rerolled_choices", "resolved_encounters", "resolved_conflicts",
            ], exported.Keys);
            var json = CaseEngine.ExportCaseProgressJson(state);
            var restored = CaseEngine.ImportCaseProgressJson(json);
            CampaignRefactorSupport.CEq(json, CaseEngine.ExportCaseProgressJson(restored));
            CampaignRefactorSupport.CEq(state.CurrentSceneId, restored.CurrentSceneId);
            CampaignRefactorSupport.CSeq(state.CluesFound, restored.CluesFound);
            CampaignRefactorSupport.CEq(state.StepLog.Count, restored.StepLog.Count);

            var legacy = Parse(
                """
                {
                  "case_id": "ash_ledger",
                  "current_scene_id": "cell_exposed",
                  "visited_scenes": ["magister_briefing", "cell_exposed"],
                  "flags": ["ask_if_cell_burns"],
                  "clues_found": ["cell_exposed"],
                  "resolved_choices": { "pier_nine": ["ask_if_cell_burns"], "skip": "nope" },
                  "heat": -4,
                  "completed": true,
                  "ending_id": "cell_exposed"
                }
                """);
            var imported = CaseEngine.ImportCaseProgress(legacy);
            CampaignRefactorSupport.CEq("retinue_exposed", imported.CurrentSceneId);
            CampaignRefactorSupport.CSeq(["magister_briefing", "retinue_exposed"], imported.VisitedScenes);
            CampaignRefactorSupport.CSeq(["ask_if_retinue_burns"], imported.Flags);
            CampaignRefactorSupport.CSeq(["cell_exposed"], imported.CluesFound);
            CampaignRefactorSupport.CSeq(["ask_if_retinue_burns"], imported.ResolvedChoices["pier_nine"]);
            CampaignRefactorSupport.CTrue(!imported.ResolvedChoices.ContainsKey("skip"));
            CampaignRefactorSupport.CEq(50, imported.Discretion);
            CampaignRefactorSupport.CEq(0, imported.Seals);
            CampaignRefactorSupport.CEq(0, imported.Heat);
            CampaignRefactorSupport.CEq(true, imported.Completed);
            CampaignRefactorSupport.CEq("retinue_exposed", imported.EndingId);
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ImportCaseProgress(Parse("[]")), "invalid_progress");
        });

        Test("Campaign-INV-51 campaign export import round trip", () =>
        {
            var campaign = Emberreach;
            var state = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess")), discretion: 50, seals: 2, seed: 42, sway: 40);
            Campaign.ApplyCampaignChoice(campaign, state, "depart_for_pier_nine", settleOnComplete: false);
            var exported = Campaign.ExportCampaignProgress(state);
            CampaignRefactorSupport.CSeq(
            [
                "campaign_id", "chapter_index", "phase", "current_case_id", "case_progress", "completed_endings",
                "campaign_flags", "faction_standing_deltas", "hub", "corruption_total", "fracture_total", "seals",
                "epilogue", "completed", "step_log",
            ], exported.Keys);
            var json = Campaign.ExportCampaignProgressJson(state);
            var restored = Campaign.ImportCampaignProgressJson(json, DataDir);
            CampaignRefactorSupport.CEq(json, Campaign.ExportCampaignProgressJson(restored));
            CampaignRefactorSupport.CEq("emberreach_arc", restored.CampaignId);
            CampaignRefactorSupport.CEq(0, restored.ChapterIndex);
            CampaignRefactorSupport.CEq("case", restored.Phase);
            CampaignRefactorSupport.CEq("ash_ledger", restored.CurrentCaseId);
            CampaignRefactorSupport.CEq("pier_nine", restored.CaseState!.CurrentSceneId);
            CampaignRefactorSupport.CEq(2, restored.Seals);

            var missing = Parse(
                """
                {
                  "campaign_id": "emberreach_arc",
                  "chapter_index": 1,
                  "phase": "downtime",
                  "campaign_flags": ["ask_if_cell_burns"],
                  "faction_standing_deltas": { "lanternate_curia": 3, "extra_banner": 9 },
                  "seals": -2,
                  "completed": "yes"
                }
                """);
            var filled = Campaign.ImportCampaignProgress(missing, DataDir);
            CampaignRefactorSupport.CEq(1, filled.ChapterIndex);
            CampaignRefactorSupport.CEq("downtime", filled.Phase);
            CampaignRefactorSupport.CSeq(["ask_if_retinue_burns"], filled.CampaignFlags);
            CampaignRefactorSupport.CEq(3, filled.FactionStandingDeltas["lanternate_curia"]);
            CampaignRefactorSupport.CEq(0, filled.FactionStandingDeltas["dock_guilds"]);
            CampaignRefactorSupport.CEq(9, filled.FactionStandingDeltas["extra_banner"]);
            CampaignRefactorSupport.CEq(0, filled.Seals);
            CampaignRefactorSupport.CEq(0, filled.CorruptionTotal);
            CampaignRefactorSupport.CEq(false, filled.Completed);
            CampaignRefactorSupport.CTrue(filled.CaseState is null);
            CampaignRefactorSupport.CThrowsCampaign(() => Campaign.ImportCampaignProgress(Parse("""{"campaign_id":"emberreach_arc","phase":"battle","chapter_index":0}"""), DataDir), "invalid_progress");
        });

        Test("Campaign-INV-52 case serializer and campaign canonical json differ", () =>
        {
            var caseDef = AshLedger;
            var caseState = CaseEngine.StartCase(caseDef);
            var caseJson = CaseEngine.ExportCaseProgressJson(caseState);
            CampaignRefactorSupport.CEq(JsonSerializer.Serialize(CaseEngine.ExportCaseProgress(caseState)), caseJson);

            var campaign = Emberreach;
            var run = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess")), seed: 42, sway: 40);
            var campaignJson = Campaign.ExportCampaignProgressJson(run);
            CampaignRefactorSupport.CEq(SaveLoad.CanonicalJson(Campaign.ExportCampaignProgress(run)), campaignJson);
            CampaignRefactorSupport.CTrue(caseJson != campaignJson);
            CampaignRefactorSupport.CTrue(campaignJson.Contains("\"campaign_id\""));
            CampaignRefactorSupport.CTrue(caseJson.Contains("\"case_id\""));
        });

        return tests;
    }
}
