using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignCaseTestRerollTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-08 assist bonus table and preserved bug B21", () =>
        {
            CampaignRefactorSupport.CEq(10, CaseEngine.AssistBonusPer);
            CampaignRefactorSupport.CEq(2, CaseEngine.AssistCap);
            CampaignRefactorSupport.CEq(20, CaseEngine.AssistBonusMax);
            foreach (var (assistants, bonus) in new[] { (-3, 0), (0, 0), (1, 10), (2, 20), (3, 20), (4, 20) })
                CampaignRefactorSupport.CEq(bonus, CaseEngine.AssistBonus(assistants), $"assist {assistants}");
        });

        Test("Campaign-INV-09 case test crits degrees and invalid rolls", () =>
        {
            foreach (var (roll, target, success, cs, cf, dos, dof) in new (int, int, bool, bool, bool, int, int)[]
                     {
                         (1, 0, true, true, false, 0, 0),
                         (1, 1, true, true, false, 0, 0),
                         (1, 50, true, true, false, 4, 0),
                         (1, 100, true, true, false, 9, 0),
                         (2, 1, false, false, false, 0, 0),
                         (50, 50, true, false, false, 0, 0),
                         (51, 50, false, false, false, 0, 0),
                         (40, 50, true, false, false, 1, 0),
                         (60, 50, false, false, false, 0, 1),
                         (99, 50, false, false, false, 0, 4),
                         (100, 50, false, false, true, 0, 5),
                         (100, 100, false, false, true, 0, 0),
                         (100, 120, false, false, true, 0, 0),
                     })
            {
                var result = CaseEngine.ResolveCaseTest(roll, target);
                CampaignRefactorSupport.CEq(roll, result.Roll);
                CampaignRefactorSupport.CEq(target, result.Target);
                CampaignRefactorSupport.CEq(success, result.Success, $"roll {roll} vs {target}");
                CampaignRefactorSupport.CEq(cs, result.CriticalSuccess);
                CampaignRefactorSupport.CEq(cf, result.CriticalFailure);
                CampaignRefactorSupport.CEq(dos, result.DegreesOfSuccess);
                CampaignRefactorSupport.CEq(dof, result.DegreesOfFailure);
                CampaignRefactorSupport.CEq(0, result.LeadTarget);
                CampaignRefactorSupport.CEq(0, result.Modifier);
                CampaignRefactorSupport.CEq(0, result.AssistBonus);
            }
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ResolveCaseTest(0, 50), "invalid_roll");
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ResolveCaseTest(101, 50), "invalid_roll");
        });

        Test("Campaign-INV-10 final target adds modifier and assist", () =>
        {
            var caseDef = CaseEngine.ValidateCase(GateCase());
            var state = CaseEngine.StartCase(caseDef);
            var result = CaseEngine.ApplyChoice(caseDef, state, "probe_check", roll: 50, target: 40, qualifiedAssistants: 3);
            CampaignRefactorSupport.CEq(40, result.Test!.LeadTarget);
            CampaignRefactorSupport.CEq(5, result.Test.Modifier);
            CampaignRefactorSupport.CEq(20, result.Test.AssistBonus);
            CampaignRefactorSupport.CEq(2, result.Test.AssistantsCounted);
            CampaignRefactorSupport.CEq(65, result.Test.Target);
            CampaignRefactorSupport.CEq(true, result.Success);
            CampaignRefactorSupport.CEq("Probe held.", result.Narrative);

            state = CaseEngine.StartCase(caseDef);
            result = CaseEngine.ApplyChoice(caseDef, state, "probe_check", roll: 66, target: 40, qualifiedAssistants: 1);
            CampaignRefactorSupport.CEq(55, result.Test!.Target);
            CampaignRefactorSupport.CEq(10, result.Test.AssistBonus);
            CampaignRefactorSupport.CEq(false, result.Success);
        });

        Test("Campaign-INV-11 failed skill with sparks parks reroll", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            var beforeFlags = state.Flags.ToList();
            var result = CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 90, 40, qualifiedAssistants: 3, lanternSparks: 2);
            CampaignRefactorSupport.CEq(true, result.PendingReroll);
            CampaignRefactorSupport.CEq(false, result.Success);
            CampaignRefactorSupport.CEq("tally_office", result.NextScene);
            CampaignRefactorSupport.CEq("tally_office", state.CurrentSceneId);
            CampaignRefactorSupport.CEq(0, state.StepLog.Count(entry => entry.ChoiceId == "decode_ash_ledger"));
            CampaignRefactorSupport.CEq(0, state.FractureDelta);
            CampaignRefactorSupport.CSeq(beforeFlags, state.Flags);
            CampaignRefactorSupport.CEq(3, state.PendingReroll!.QualifiedAssistants);
            CampaignRefactorSupport.CEq(20, result.Test!.AssistBonus);
            CampaignRefactorSupport.CTrue(result.Narrative.Length > 0);
            CampaignRefactorSupport.CTrue(ReferenceEquals(state, result.State));
        });

        Test("Campaign-INV-12 reroll spends one spark and ignores sheet sparks", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 90, 40, lanternSparks: 2);
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.RerollChoice(caseDef, state, 10, 40, lanternSparks: 0), "no_lantern_sparks");
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.RerollChoice(caseDef, state, target: 40, lanternSparks: 1), "missing_roll");
            var rerolled = CaseEngine.RerollChoice(caseDef, state, roll: 10, lanternSparks: 1);
            CampaignRefactorSupport.CEq(1, rerolled.SparksSpent);
            CampaignRefactorSupport.CEq(true, rerolled.Success);
            CampaignRefactorSupport.CEq(40, rerolled.Test!.LeadTarget);
            CampaignRefactorSupport.CEq(40, rerolled.Test.Target);
            CampaignRefactorSupport.CTrue(state.CluesFound.Contains("ash_ledger_page"));
            CampaignRefactorSupport.CTrue(state.RerolledChoices.Contains("decode_ash_ledger"));
            CampaignRefactorSupport.CEq(true, state.StepLog[^1].Rerolled);
            CampaignRefactorSupport.CTrue(state.PendingReroll is null);
        });

        Test("Campaign-INV-13 decline commits stored failure", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 90, 40, lanternSparks: 1);
            var declined = CaseEngine.DeclineReroll(caseDef, state);
            CampaignRefactorSupport.CEq(false, declined.Success);
            CampaignRefactorSupport.CEq(90, declined.Test!.Roll);
            CampaignRefactorSupport.CEq(0, declined.SparksSpent);
            CampaignRefactorSupport.CEq(false, state.StepLog[^1].Rerolled);
            CampaignRefactorSupport.CEq(1, state.FractureDelta);
            CampaignRefactorSupport.CTrue(!state.CluesFound.Contains("ash_ledger_page"));
            CampaignRefactorSupport.CTrue(state.PendingReroll is null);
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.DeclineReroll(caseDef, state), "no_pending_reroll");
        });

        Test("Campaign-INV-14 other choice auto-declines then applies", () =>
        {
            var caseDef = AshLedger;
            var state = AtTally(caseDef);
            CaseEngine.ApplyChoice(caseDef, state, "decode_ash_ledger", 90, 40, lanternSparks: 1);
            var moved = CaseEngine.ApplyChoice(caseDef, state, "tally_to_pier");
            CampaignRefactorSupport.CEq("pier_nine", moved.NextScene);
            CampaignRefactorSupport.CEq("pier_nine", state.CurrentSceneId);
            CampaignRefactorSupport.CEq(1, state.FractureDelta);
            CampaignRefactorSupport.CTrue(state.PendingReroll is null);
            CampaignRefactorSupport.CEq("decode_ash_ledger", state.StepLog[^2].ChoiceId);
            CampaignRefactorSupport.CEq(false, state.StepLog[^2].Success);
            CampaignRefactorSupport.CEq("tally_to_pier", state.StepLog[^1].ChoiceId);
        });

        Test("Campaign-INV-53 case engine uses caller rolls only", () =>
        {
            var rng = new CampaignScriptRng(1, 2, 3, 4);
            var caseDef = AshLedger;
            var loaded = CaseEngine.LoadCase(Path.Combine(DataDir, "cases", "ash_ledger.json"));
            CampaignRefactorSupport.CEq("ash_ledger", loaded.GetProperty("id").GetString());
            var state = CaseEngine.StartCase(caseDef, heat: 7);
            CampaignRefactorSupport.CEq(7, state.Heat);
            CaseEngine.ApplyChoice(caseDef, state, "depart_for_pier_nine");
            CaseEngine.ApplyChoice(caseDef, state, "take_quiet_brief");
            var search = CaseEngine.ApplyChoice(caseDef, state, "search_pilings", roll: 20, target: 50);
            CampaignRefactorSupport.CEq(20, search.Test!.Roll);
            CampaignRefactorSupport.CEq(50, search.Test.Target);
            CampaignRefactorSupport.CEq(true, search.Success);
            CampaignRefactorSupport.CEq(0, rng.Calls);
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ApplyChoice(caseDef, state, "question_haulers", target: 40), "missing_roll");
            CampaignRefactorSupport.CThrowsCase(() => CaseEngine.ApplyChoice(caseDef, state, "question_haulers", roll: 20), "missing_target");
        });

        return tests;
    }
}
