using System.Text.Json;
using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignCaseAvailabilityTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-01 completed case offers no choices", () =>
        {
            var caseDef = AshLedger;
            var state = CaseEngine.StartCase(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, state, "demand_escort");
            CaseEngine.ApplyChoice(caseDef, state, "abandon_case");
            CampaignRefactorSupport.CEq(true, state.Completed);
            CampaignRefactorSupport.CEq("retinue_exposed", state.EndingId);
            CampaignRefactorSupport.CEq(0, CaseEngine.GetAvailableChoices(caseDef, state).Count);
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ApplyChoice(caseDef, state, "quiet_purge"), "case_completed");
        });

        Test("Campaign-INV-02 pending encounter offers no choices", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "tally_to_warehouse");
            CaseEngine.ApplyChoice(caseDef, state, "force_warehouse");
            CampaignRefactorSupport.CEq("warehouse_floor", state.PendingEncounter!.EncounterId);
            CampaignRefactorSupport.CEq("cinder_warehouse", state.PendingEncounter.ConflictId);
            CampaignRefactorSupport.CEq("standard", state.PendingEncounter.Difficulty);
            CampaignRefactorSupport.CSeq(["gutter_knife_pack", "gutter_knife_pack"], state.PendingEncounter.AdversaryIds);
            CampaignRefactorSupport.CEq(0, CaseEngine.GetAvailableChoices(caseDef, state).Count);
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ApplyChoice(caseDef, state, "warehouse_to_tally"), "choice_unavailable");
        });

        Test("Campaign-INV-03 ending scene offers no choices", () =>
        {
            var caseDef = AshLedger;
            var ending = caseDef.GetProperty("scenes").GetProperty("clean_purge");
            var state = CaseEngine.StartCase(caseDef);
            state.CurrentSceneId = "clean_purge";
            CampaignRefactorSupport.CEq(0, CaseEngine.GetAvailableChoices(caseDef, state).Count);
            CampaignRefactorSupport.CEq(true, ending.GetProperty("ending").GetBoolean());
            CampaignRefactorSupport.CEq(0, ending.GetProperty("choices").GetArrayLength());
        });

        Test("Campaign-INV-04 flag clue discretion seals and heat gates", () =>
        {
            var caseDef = CaseEngine.ValidateCase(GateCase());
            var blocked = CaseEngine.StartCase(caseDef, discretion: 50, seals: 0, heat: 4);
            CampaignRefactorSupport.CSeq(["forbid_flag", "forbid_clue", "mark_ready", "probe_check", "open_fight", "skill_fight", "leave"],
                ChoiceIds(caseDef, blocked));

            blocked.Flags.Add("ready");
            blocked.Flags.Add("blocked");
            blocked.CluesFound.Add("mark");
            blocked.CluesFound.Add("spoiled");
            blocked.Discretion = 60;
            blocked.Seals = 1;
            blocked.Heat = 5;
            CampaignRefactorSupport.CSeq(["need_flag", "need_clue", "need_disc", "need_seals", "need_heat", "mark_ready", "probe_check", "open_fight", "skill_fight", "leave"],
                ChoiceIds(caseDef, blocked));

            blocked.Heat = 3;
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, blocked).Contains("cap_heat"));
            blocked.Heat = 4;
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, blocked).Contains("cap_heat"));
            blocked.Discretion = 59;
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, blocked).Contains("need_disc"));
            blocked.Seals = 0;
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, blocked).Contains("need_seals"));
        });

        Test("Campaign-INV-04 ash ledger seal and clue gates stay exact", () =>
        {
            var caseDef = AshLedger;
            var state = AtPier(caseDef);
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, state).Contains("flash_authority"));
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, state).Contains("follow_ash_stain"));
            state.Seals = 1;
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Contains("flash_authority"));
            CaseEngine.ApplyChoice(caseDef, state, "take_quiet_brief");
            CaseEngine.ApplyChoice(caseDef, state, "search_pilings", 1, 40);
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Contains("follow_ash_stain"));
            CampaignRefactorSupport.CEq(55, state.Discretion);
        });

        Test("Campaign-INV-05 pending reroll hides that choice id", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            var result = CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 90, 40, lanternSparks: 1);
            CampaignRefactorSupport.CEq(true, result.PendingReroll);
            CampaignRefactorSupport.CEq(false, result.Success);
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, state).Contains("decode_ash_ledger"));
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Contains("tally_to_pier"));
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 10, 40, lanternSparks: 1), "choice_unavailable");
            var clone = CaseEngine.GetPendingReroll(state)!;
            CampaignRefactorSupport.CEq("decode_ash_ledger", clone.ChoiceId);
            CampaignRefactorSupport.CEq(90, clone.Roll);
            clone.ChoiceId = "mutated";
            CampaignRefactorSupport.CEq("decode_ash_ledger", state.PendingReroll!.ChoiceId);
        });

        Test("Campaign-INV-06 resolved stay choice hides navigation stays", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 20, 50);
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, state).Contains("decode_ash_ledger"));
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Contains("tally_to_warehouse"));
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Contains("tally_to_pier"));
            CaseEngine.ApplyChoice(caseDef, state, "tally_to_pier");
            CampaignRefactorSupport.CEq("pier_nine", state.CurrentSceneId);
            CaseEngine.ApplyChoice(caseDef, state, "follow_ash_stain");
            CampaignRefactorSupport.CEq("tally_office", state.CurrentSceneId);
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, state).Contains("decode_ash_ledger"));
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Contains("tally_to_pier"));
        });

        Test("Campaign-INV-07 resolved encounter hides non-skill fight choices", () =>
        {
            var caseDef = CaseEngine.ValidateCase(GateCase());
            var state = CaseEngine.StartCase(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "open_fight");
            CampaignRefactorSupport.CEq("gate_knives", state.PendingEncounter!.EncounterId);
            CaseEngine.ResolvePendingEncounter(state, "victory");
            CampaignRefactorSupport.CSeq(["gate_knives"], state.ResolvedEncounters);
            CampaignRefactorSupport.CSeq(["gate_floor"], state.ResolvedConflicts);
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, state).Contains("open_fight"));
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Contains("skill_fight"));
            var skill = CaseEngine.ApplyChoice(caseDef, state, "skill_fight", 90, 40);
            CampaignRefactorSupport.CEq(false, skill.Success);
            CampaignRefactorSupport.CTrue(state.PendingEncounter is null);
        });

        Test("Campaign-INV-20 stay choice is marked resolved", () =>
        {
            var caseDef = AshLedger;
            var state = CaseEngine.StartCase(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "ask_why_pier_nine");
            CampaignRefactorSupport.CEq("magister_briefing", state.CurrentSceneId);
            CampaignRefactorSupport.CSeq(["ask_why_pier_nine"], state.ResolvedChoices["magister_briefing"]);
            CampaignRefactorSupport.CTrue(!ChoiceIds(caseDef, state).Contains("ask_why_pier_nine"));
            CampaignRefactorSupport.CTrue(ChoiceIds(caseDef, state).Contains("depart_for_pier_nine"));
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CampaignRefactorSupport.CTrue(!state.ResolvedChoices.GetValueOrDefault("magister_briefing", []).Contains("depart_for_pier_nine"));
        });

        return tests;
    }
}
