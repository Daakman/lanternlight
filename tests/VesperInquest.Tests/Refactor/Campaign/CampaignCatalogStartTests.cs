using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignCatalogStartTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-22 emberreach chapters chain case downtime epilogue", () =>
        {
            var campaign = Emberreach;
            CampaignRefactorSupport.CSeq(["case", "downtime", "case", "downtime", "case", "epilogue"],
                campaign.Root.GetProperty("chapters").EnumerateArray().Select(ch => ch.GetProperty("type").GetString()!));
            CampaignRefactorSupport.CSeq(["case_ash_ledger", "downtime_after_ash", "case_cinder_choir", "downtime_after_choir", "case_lantern_vault", "epilogue"],
                campaign.Root.GetProperty("chapters").EnumerateArray().Select(ch => ch.GetProperty("id").GetString()!));
            var payload = JsonNode.Parse(File.ReadAllText(Path.Combine(DataDir, "campaigns", "emberreach_arc.json")))!.AsObject();
            payload["chapters"]![0]!["type"] = "downtime";
            CampaignRefactorSupport.CThrowsCampaign(() => Campaign.ValidateCampaign(JsonDocument.Parse(payload.ToJsonString()).RootElement.Clone(), DataDir), "invalid_chapter_order");
        });

        Test("Campaign-INV-23 each campaign case has three endings and nine scenes", () =>
        {
            var campaign = Emberreach;
            foreach (var (caseId, scenes, endings) in new[] { ("ash_ledger", 9, 3), ("cinder_choir", 12, 3), ("lantern_vault", 12, 3) })
            {
                var caseDef = campaign.Cases[caseId];
                CampaignRefactorSupport.CEq(scenes, caseDef.GetProperty("scenes").EnumerateObject().Count(), caseId);
                var endingIds = caseDef.GetProperty("scenes").EnumerateObject()
                    .Where(scene => scene.Value.TryGetProperty("ending", out var ending) && ending.ValueKind == JsonValueKind.True)
                    .Select(scene => scene.Name).ToList();
                CampaignRefactorSupport.CEq(endings, endingIds.Count, caseId);
                CampaignRefactorSupport.CTrue(endingIds.Count >= 3);
                CampaignRefactorSupport.CTrue(scenes >= 9);
            }
        });

        Test("Campaign-INV-24 epilogue tiers fallback and titles", () =>
        {
            var tiers = Emberreach.Root.GetProperty("epilogue_tiers");
            CampaignRefactorSupport.CEq(9, tiers.GetArrayLength());
            CampaignRefactorSupport.CTrue(tiers.GetArrayLength() >= 4);
            CampaignRefactorSupport.CEq(1, tiers.EnumerateArray().Count(tier => tier.TryGetProperty("fallback", out var fallback) && fallback.ValueKind == JsonValueKind.True));
            var titles = tiers.EnumerateArray().Select(tier => tier.GetProperty("title").GetString()!).ToHashSet();
            CampaignRefactorSupport.CEq(7, titles.Count);
            CampaignRefactorSupport.CTrue(titles.Count >= 4);
            CampaignRefactorSupport.CEq("compromised_watch", tiers.EnumerateArray().Single(tier => tier.TryGetProperty("fallback", out var fb) && fb.ValueKind == JsonValueKind.True).GetProperty("id").GetString());
        });

        Test("Campaign-INV-25 start campaign clamps meters and fills factions", () =>
        {
            var campaign = Emberreach;
            var created = Campaign.StartCampaign(campaign, discretion: 140, seals: -3, seed: 42, sway: 40);
            CampaignRefactorSupport.CEq(100, created.Hub.Discretion);
            CampaignRefactorSupport.CEq(0, created.Seals);
            CampaignRefactorSupport.CEq(0, created.Hub.Heat);
            CampaignRefactorSupport.CEq(0, created.CaseState!.Heat);
            CampaignRefactorSupport.CEq(0, created.ChapterIndex);
            CampaignRefactorSupport.CEq("case", created.Phase);
            CampaignRefactorSupport.CEq("ash_ledger", created.CurrentCaseId);
            CampaignRefactorSupport.CEq("magister_briefing", created.CaseState.CurrentSceneId);
            foreach (var faction in new[] { "lanternate_curia", "dock_guilds", "cinder_parishes", "ash_brokers", "hollow_watchers" })
            {
                CampaignRefactorSupport.CEq(0, created.Hub.FactionStanding[faction], faction);
                CampaignRefactorSupport.CEq(0, created.FactionStandingDeltas[faction], faction);
            }
            var low = Campaign.StartCampaign(campaign, discretion: -8, seals: 2, seed: 7);
            CampaignRefactorSupport.CEq(0, low.Hub.Discretion);
            CampaignRefactorSupport.CEq(2, low.Seals);
            CampaignRefactorSupport.CEq(0, low.Hub.Heat);
        });

        Test("Campaign-INV-26 begin current case copies flags heat seals and modifiers", () =>
        {
            var campaign = Emberreach;
            var hub = Hub(Member("vess", "Vess"));
            hub.Heat = 4;
            hub.Discretion = 50;
            var state = Campaign.StartCampaign(campaign, hub, discretion: 50, seals: 2, seed: 42, sway: 40);
            CampaignRefactorSupport.CEq(4, state.CaseState!.Heat);
            CampaignRefactorSupport.CEq(2, state.CaseState.Seals);
            CampaignRefactorSupport.CEq(50, state.CaseState.Discretion);
            CampaignRefactorSupport.CEq(50, state.Hub.Discretion);
            var again = Campaign.BeginCurrentCase(campaign, state);
            CampaignRefactorSupport.CTrue(ReferenceEquals(state.CaseState, again));

            PlayAshClean(campaign, state);
            CampaignRefactorSupport.CEq("downtime", state.Phase);
            CampaignRefactorSupport.CTrue(state.CampaignFlags.Contains("ash_ledger_clean"));
            foreach (var id in state.Hub.ListMembers().Select(m => Convert.ToString(m["id"])!))
                Campaign.AssignCampaignDowntime(state, id, "lay_low");
            Campaign.ResolveCampaignDowntime(campaign, state);
            CampaignRefactorSupport.CEq("cinder_choir", state.CurrentCaseId);
            CampaignRefactorSupport.CTrue(state.CaseState!.CluesFound.Contains("pier_nine_mark"));
            CampaignRefactorSupport.CTrue(state.CaseState.Flags.Contains("ash_ledger_clean"));
            CampaignRefactorSupport.CTrue(state.CaseState.Flags.Contains("pier_nine_closed_quietly"));
            CampaignRefactorSupport.CEq(state.Hub.Heat, state.CaseState.Heat);
            CampaignRefactorSupport.CEq(state.Seals, state.CaseState.Seals);
            CampaignRefactorSupport.CEq(state.CaseState.Discretion, state.Hub.Discretion);
        });

        Test("Campaign-INV-27 apply campaign choice copies discretion heat and seals", () =>
        {
            var campaign = Emberreach;
            var hub = Hub(Member("vess", "Vess"));
            hub.Heat = 6;
            var state = Campaign.StartCampaign(campaign, hub, discretion: 50, seals: 1, seed: 42, sway: 40);
            state.CaseState!.Heat = 1;
            Campaign.ApplyCampaignChoice(campaign, state, "depart_for_pier_nine", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "flash_authority", settleOnComplete: false);
            CampaignRefactorSupport.CEq(state.CaseState!.Discretion, state.Hub.Discretion);
            CampaignRefactorSupport.CEq(state.Hub.Heat, state.CaseState.Heat);
            CampaignRefactorSupport.CEq(6, state.CaseState.Heat);
            CampaignRefactorSupport.CEq(state.CaseState.Seals, state.Seals);
            CampaignRefactorSupport.CEq(0, state.Seals);
        });

        Test("Campaign-INV-28 decline and reroll omit the heat copy", () =>
        {
            var campaign = Emberreach;
            var hub = Hub(Member("vess", "Vess"));
            hub.Heat = 3;
            var state = Campaign.StartCampaign(campaign, hub, discretion: 50, seals: 2, seed: 42, sway: 40);
            Campaign.ApplyCampaignChoice(campaign, state, "depart_for_pier_nine", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "take_quiet_brief", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "search_pilings", 20, 50, settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "follow_ash_stain", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "decode_ash_ledger", 90, 40, lanternSparks: 1, settleOnComplete: false);
            CampaignRefactorSupport.CEq(true, state.CaseState!.PendingReroll is not null);
            state.CaseState.Heat = 11;
            state.Hub.Heat = 3;
            Campaign.DeclineCampaignReroll(campaign, state, settleOnComplete: false);
            CampaignRefactorSupport.CEq(11, state.CaseState.Heat);
            CampaignRefactorSupport.CEq(3, state.Hub.Heat);
            CampaignRefactorSupport.CEq(state.CaseState.Discretion, state.Hub.Discretion);
            CampaignRefactorSupport.CEq(state.CaseState.Seals, state.Seals);

            state = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess")), discretion: 50, seals: 2, seed: 42, sway: 40);
            state.Hub.Heat = 3;
            Campaign.ApplyCampaignChoice(campaign, state, "depart_for_pier_nine", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "take_quiet_brief", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "search_pilings", 20, 50, settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "follow_ash_stain", settleOnComplete: false);
            Campaign.ApplyCampaignChoice(campaign, state, "decode_ash_ledger", 90, 40, lanternSparks: 1, settleOnComplete: false);
            state.CaseState!.Heat = 12;
            state.Hub.Heat = 4;
            var reroll = Campaign.RerollCampaignChoice(campaign, state, 10, 40, lanternSparks: 1, settleOnComplete: false);
            CampaignRefactorSupport.CEq(1, Convert.ToInt32(reroll["sparks_spent"]));
            CampaignRefactorSupport.CEq(12, state.CaseState.Heat);
            CampaignRefactorSupport.CEq(4, state.Hub.Heat);
        });

        Test("Campaign-INV-29 default settle advances a completed case", () =>
        {
            var campaign = Emberreach;
            var stay = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess")), seed: 42, sway: 40);
            PlayAshClean(campaign, stay, settleOnComplete: false);
            CampaignRefactorSupport.CEq(true, stay.CaseState!.Completed);
            CampaignRefactorSupport.CEq("case", stay.Phase);
            CampaignRefactorSupport.CEq(0, stay.ChapterIndex);
            CampaignRefactorSupport.CEq(0, stay.CompletedEndings.Count);
            var settled = Campaign.SettleCompletedCase(campaign, stay);
            CampaignRefactorSupport.CEq("clean_purge", Convert.ToString(settled["ending_id"]));
            CampaignRefactorSupport.CEq("downtime", stay.Phase);
            CampaignRefactorSupport.CEq(1, stay.ChapterIndex);

            var auto = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess")), seed: 42, sway: 40);
            PlayAshClean(campaign, auto, settleOnComplete: true);
            CampaignRefactorSupport.CEq("downtime", auto.Phase);
            CampaignRefactorSupport.CEq(1, auto.CompletedEndings.Count);
            CampaignRefactorSupport.CTrue(auto.CaseState is null);
        });

        Test("Campaign-INV-36 downtime wrappers require living downtime phase", () =>
        {
            var campaign = Emberreach;
            var state = Campaign.StartCampaign(campaign, Hub(Member("vess", "Vess")), seed: 42, sway: 40);
            CampaignRefactorSupport.CThrowsCampaign(() => Campaign.AssignCampaignDowntime(state, "vess", "lay_low"), "not_downtime_chapter");
            CampaignRefactorSupport.CThrowsCampaign(() => Campaign.ResolveCampaignDowntime(campaign, state), "not_downtime_chapter");
            PlayAshClean(campaign, state);
            CampaignRefactorSupport.CEq("downtime", state.Phase);
            var assigned = Campaign.AssignCampaignDowntime(state, "vess", "lay_low");
            CampaignRefactorSupport.CEq(true, assigned["ok"]);
            var resolved = Campaign.ResolveCampaignDowntime(campaign, state);
            CampaignRefactorSupport.CEq(1, Convert.ToInt32(resolved["cycle"]));
            CampaignRefactorSupport.CEq("case", state.Phase);
            CampaignRefactorSupport.CEq("cinder_choir", state.CurrentCaseId);
            state.Completed = true;
            state.Phase = "complete";
            CampaignRefactorSupport.CThrowsCampaign(() => Campaign.AssignCampaignDowntime(state, "vess", "lay_low"), "campaign_completed");
            CampaignRefactorSupport.CThrowsCampaign(() => Campaign.ApplyCampaignChoice(campaign, state, "depart_for_pier_nine"), "campaign_completed");
        });

        return tests;
    }
}
