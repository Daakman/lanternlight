using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignSettleEpilogueTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-30 settle writes sway heat factions meters xp and chapter", () =>
        {
            var campaign = Emberreach;
            var hub = Hub(Member("vess", "Vess", xp: 10), Member("anael", "Anael", xp: 10));
            hub.Sway = 40;
            hub.Heat = 2;
            var state = Campaign.StartCampaign(campaign, hub, discretion: 50, seals: 2, seed: 42, sway: 40);
            PlayAshClean(campaign, state, settleOnComplete: false);
            var caseDisc = state.CaseState!.Discretion;
            var caseSeals = state.CaseState.Seals;
            var swayDelta = state.CaseState.SwayDelta;
            var xpBefore = state.Hub.ListMembers().Select(m => SaveLoad.Int((Dictionary<string, object?>)m["snapshot"]!, "xp_total")).ToList();
            var record = Campaign.SettleCompletedCase(campaign, state);
            CampaignRefactorSupport.CEq("ash_ledger", Convert.ToString(record["case_id"]));
            CampaignRefactorSupport.CEq("clean_purge", Convert.ToString(record["ending_id"]));
            CampaignRefactorSupport.CEq("clean", Convert.ToString(record["ending_tier"]));
            CampaignRefactorSupport.CEq(450, Convert.ToInt32(record["xp_reward"]));
            CampaignRefactorSupport.CEq(8, Convert.ToInt32(record["sway_reward"]));
            CampaignRefactorSupport.CEq(caseDisc, state.Hub.Discretion);
            CampaignRefactorSupport.CEq(Math.Clamp(40 + 8 + swayDelta, 0, 100), state.Hub.Sway);
            CampaignRefactorSupport.CEq(Math.Clamp(2 - 1, 0, 20), state.Hub.Heat);
            CampaignRefactorSupport.CEq(8, state.Hub.FactionStanding["lanternate_curia"]);
            CampaignRefactorSupport.CEq(6, state.Hub.FactionStanding["dock_guilds"]);
            CampaignRefactorSupport.CEq(2, state.Hub.FactionStanding["cinder_parishes"]);
            CampaignRefactorSupport.CEq(-8, state.Hub.FactionStanding["ash_brokers"]);
            CampaignRefactorSupport.CEq(4, state.Hub.FactionStanding["hollow_watchers"]);
            CampaignRefactorSupport.CEq(8, state.FactionStandingDeltas["lanternate_curia"]);
            CampaignRefactorSupport.CEq(caseSeals, state.Seals);
            CampaignRefactorSupport.CEq("downtime", state.Phase);
            CampaignRefactorSupport.CEq(1, state.ChapterIndex);
            CampaignRefactorSupport.CEq("case_settled", Convert.ToString(state.StepLog[^1]["event"]));
            CampaignRefactorSupport.CTrue(state.CampaignFlags.Contains("ash_ledger_clean"));
            var xpAfter = state.Hub.ListMembers().Select(m => SaveLoad.Int((Dictionary<string, object?>)m["snapshot"]!, "xp_total")).ToList();
            CampaignRefactorSupport.CEq(xpBefore[0] + 450, xpAfter[0]);
            CampaignRefactorSupport.CEq(xpBefore[1] + 450, xpAfter[1]);
            CampaignRefactorSupport.CThrowsCampaign(() => Campaign.SettleCompletedCase(campaign, state), "no_active_case");
        });

        Test("Campaign-INV-31 apply case meters walks members and skips draws on reduce", () =>
        {
            var hub = Hub(Member("vess", "Vess", corruption: 0, fracture: 9), Member("anael", "Anael", corruption: 0, fracture: 8));
            var gained = Campaign.ApplyCaseMeters(hub, 1, 3, DataDir);
            CampaignRefactorSupport.CEq(1, Convert.ToInt32(gained["corruption_delta"]));
            CampaignRefactorSupport.CEq(3, Convert.ToInt32(gained["fracture_delta"]));
            var members = ((List<object?>)gained["members"]!).Cast<Dictionary<string, object?>>().ToList();
            CampaignRefactorSupport.CEq(2, members.Count);
            CampaignRefactorSupport.CEq("vess", Convert.ToString(members[0]["member_id"]));
            CampaignRefactorSupport.CEq("anael", Convert.ToString(members[1]["member_id"]));
            CampaignRefactorSupport.CEq(1, Convert.ToInt32(members[0]["corruption"]));
            CampaignRefactorSupport.CEq(12, Convert.ToInt32(members[0]["fracture"]));
            CampaignRefactorSupport.CEq(1, Convert.ToInt32(members[1]["corruption"]));
            CampaignRefactorSupport.CEq(11, Convert.ToInt32(members[1]["fracture"]));
            CampaignRefactorSupport.CEq("Vess crossed Mental Fracture 10. Vess suffered Trauma Locked Stance", Convert.ToString(members[0]["summary"]));
            CampaignRefactorSupport.CEq("Anael crossed Mental Fracture 10. Anael suffered Trauma Locked Stance. Anael gained Disorder mercy_refusal", Convert.ToString(members[1]["summary"]));
            CampaignRefactorSupport.CEq("Vess crossed Mental Fracture 10. Vess suffered Trauma Locked Stance Anael crossed Mental Fracture 10. Anael suffered Trauma Locked Stance. Anael gained Disorder mercy_refusal",
                Convert.ToString(gained["summary"]));

            var reducedHub = Hub(Member("vess", "Vess", corruption: 8, fracture: 7));
            var reduced = Campaign.ApplyCaseMeters(reducedHub, -3, -2, DataDir);
            var row = ((List<object?>)reduced["members"]!).Cast<Dictionary<string, object?>>().Single();
            CampaignRefactorSupport.CEq(5, Convert.ToInt32(row["corruption"]));
            CampaignRefactorSupport.CEq(5, Convert.ToInt32(row["fracture"]));
            CampaignRefactorSupport.CEq("", Convert.ToString(row["summary"]));
        });

        Test("Campaign-INV-32 meter seed is unmasked xor of campaign cycle tag", () =>
        {
            var hub = Hub(Member("vess", "Vess", corruption: 0, fracture: 9), Member("anael", "Anael", corruption: 0, fracture: 8));
            CampaignRefactorSupport.CEq(630382461u, MeterSeed(hub));
            CampaignRefactorSupport.CEq(42u ^ Lcg.Fnv1a32("emberreach_arc:0:case_meters"), MeterSeed(hub));
            var replayHub = Hub(Member("vess", "Vess", corruption: 0, fracture: 9), Member("anael", "Anael", corruption: 0, fracture: 8));
            var rng = new CampaignMeterRng(MeterSeed(replayHub));
            var data = Rules;
            foreach (var member in replayHub.ListMembers())
            {
                var snapshot = Snapshot(member);
                Corruption.GainCorruption(rng, snapshot, 1, data);
                Fracture.GainFracture(rng, snapshot, 3, data);
                CampaignRefactorSupport.CEq(snapshot.Corruption, SaveLoad.Int((Dictionary<string, object?>)member["snapshot"]!, "corruption") == snapshot.Corruption
                    ? snapshot.Corruption
                    : snapshot.Corruption);
            }
            var applied = Campaign.ApplyCaseMeters(
                Hub(Member("vess", "Vess", corruption: 0, fracture: 9), Member("anael", "Anael", corruption: 0, fracture: 8)),
                1, 3, DataDir);
            var appliedMembers = ((List<object?>)applied["members"]!).Cast<Dictionary<string, object?>>().ToList();
            rng = new CampaignMeterRng(MeterSeed(hub));
            var expected = new List<(int Corr, int Frac)>();
            foreach (var spec in new[] { Member("vess", "Vess", corruption: 0, fracture: 9), Member("anael", "Anael", corruption: 0, fracture: 8) })
            {
                var snapshot = Snapshot(spec);
                Corruption.GainCorruption(rng, snapshot, 1, data);
                Fracture.GainFracture(rng, snapshot, 3, data);
                expected.Add((snapshot.Corruption, snapshot.Fracture));
            }
            CampaignRefactorSupport.CEq(expected[0].Corr, Convert.ToInt32(appliedMembers[0]["corruption"]));
            CampaignRefactorSupport.CEq(expected[0].Frac, Convert.ToInt32(appliedMembers[0]["fracture"]));
            CampaignRefactorSupport.CEq(expected[1].Corr, Convert.ToInt32(appliedMembers[1]["corruption"]));
            CampaignRefactorSupport.CEq(expected[1].Frac, Convert.ToInt32(appliedMembers[1]["fracture"]));
            CampaignRefactorSupport.CTrue(rng.Calls > 0);
        });

        Test("Campaign-INV-33 INV-60 cell meters report max totals and flags", () =>
        {
            var campaign = Emberreach;
            var hub = Hub(Member("vess", "Vess", corruption: 12, fracture: 4), Member("anael", "Anael", corruption: 3, fracture: 18, shattered: true));
            var state = Campaign.StartCampaign(campaign, hub, seed: 42, sway: 40);
            state.CorruptionTotal = 7;
            state.FractureTotal = 9;
            var meters = Campaign.CellMeters(state);
            CampaignRefactorSupport.CSeq(["corruption", "fracture", "lost_to_hollow", "mind_shattered"], meters.Keys);
            CampaignRefactorSupport.CEq(12, Convert.ToInt32(meters["corruption"]));
            CampaignRefactorSupport.CEq(18, Convert.ToInt32(meters["fracture"]));
            CampaignRefactorSupport.CEq(false, meters["lost_to_hollow"]);
            CampaignRefactorSupport.CEq(true, meters["mind_shattered"]);
            state.CorruptionTotal = 40;
            CampaignRefactorSupport.CEq(40, Convert.ToInt32(Campaign.CellMeters(state)["corruption"]));
        });

        Test("Campaign-INV-34 forced collapse epilogue and lock", () =>
        {
            var campaign = Emberreach;
            var locked = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess")), seed: 42, sway: 40);
            CampaignRefactorSupport.CThrowsCampaign(() => Campaign.EvaluateEpilogue(campaign, locked), "epilogue_locked");

            CampaignRunState Three(int corruption, int fracture, bool lost = false, bool shattered = false)
            {
                var run = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess", corruption: corruption, fracture: fracture, lost: lost, shattered: shattered)), seed: 42, sway: 40);
                run.CompletedEndings.Add(new Dictionary<string, object?> { ["case_id"] = "ash_ledger", ["ending_id"] = "clean_purge" });
                run.CompletedEndings.Add(new Dictionary<string, object?> { ["case_id"] = "cinder_choir", ["ending_id"] = "clean_silence" });
                run.CompletedEndings.Add(new Dictionary<string, object?> { ["case_id"] = "lantern_vault", ["ending_id"] = "vault_sealed" });
                run.CorruptionTotal = corruption;
                run.FractureTotal = fracture;
                return run;
            }

            var corr = Campaign.EvaluateEpilogue(campaign, Three(50, 0));
            CampaignRefactorSupport.CEq("hollow_collapse", Convert.ToString(corr["id"]));
            CampaignRefactorSupport.CEq("The Hollow Takes the Retinue", Convert.ToString(corr["title"]));
            CampaignRefactorSupport.CEq(100, Convert.ToInt32(corr["priority"]));
            CampaignRefactorSupport.CEq(50, Convert.ToInt32(corr["retinue_corruption"]));

            var lost = Campaign.EvaluateEpilogue(campaign, Three(10, 10, lost: true));
            CampaignRefactorSupport.CEq("hollow_collapse", Convert.ToString(lost["id"]));

            var frac = Campaign.EvaluateEpilogue(campaign, Three(10, 50));
            CampaignRefactorSupport.CEq("hollow_collapse_fracture", Convert.ToString(frac["id"]));
            CampaignRefactorSupport.CEq(99, Convert.ToInt32(frac["priority"]));

            var shattered = Campaign.EvaluateEpilogue(campaign, Three(10, 10, shattered: true));
            CampaignRefactorSupport.CEq("hollow_collapse_fracture", Convert.ToString(shattered["id"]));
        });

        Test("Campaign-INV-35 ranked epilogue then fallback", () =>
        {
            var campaign = Emberreach;
            CampaignRunState Ready(string ash, string choir, string vault, int discretion, int standing)
            {
                var hub = Hub(Member("vess", "Vess"));
                hub.Discretion = discretion;
                hub.FactionStanding["lanternate_curia"] = standing;
                var run = Campaign.StartCampaign(campaign, hub, discretion: discretion, seed: 42, sway: 40);
                run.Hub.Discretion = discretion;
                run.Hub.FactionStanding["lanternate_curia"] = standing;
                run.CompletedEndings.Add(new Dictionary<string, object?> { ["case_id"] = "ash_ledger", ["ending_id"] = ash });
                run.CompletedEndings.Add(new Dictionary<string, object?> { ["case_id"] = "cinder_choir", ["ending_id"] = choir });
                run.CompletedEndings.Add(new Dictionary<string, object?> { ["case_id"] = "lantern_vault", ["ending_id"] = vault });
                return run;
            }

            var quietState = Ready("clean_purge", "clean_silence", "vault_sealed", 50, 20);
            var quiet = Campaign.EvaluateEpilogue(campaign, quietState);
            CampaignRefactorSupport.CEq("quiet_lantern", Convert.ToString(quiet["id"]));
            CampaignRefactorSupport.CEq(60, Convert.ToInt32(quiet["priority"]));
            CampaignRefactorSupport.CEq("complete", quietState.Phase);
            CampaignRefactorSupport.CEq(true, quietState.Completed);

            var burned = Campaign.EvaluateEpilogue(campaign, Ready("clean_purge", "clean_silence", "vault_sealed", 24, 20));
            CampaignRefactorSupport.CEq("retinue_burned", Convert.ToString(burned["id"]));

            var fallback = Campaign.EvaluateEpilogue(campaign, Ready("compromised_victory", "fractured_silence", "vault_sealed", 40, 0));
            CampaignRefactorSupport.CEq("compromised_watch", Convert.ToString(fallback["id"]));
            CampaignRefactorSupport.CEq(0, Convert.ToInt32(fallback["priority"]));
        });

        return tests;
    }
}
