using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignDowntimeHubTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-37 hub meters stay inside catalog clamps", () =>
        {
            var catalog = Catalog;
            CampaignRefactorSupport.CEq(0, catalog.Root.GetProperty("hub_defaults").GetProperty("sway_min").GetInt32());
            CampaignRefactorSupport.CEq(100, catalog.Root.GetProperty("hub_defaults").GetProperty("sway_max").GetInt32());
            CampaignRefactorSupport.CEq(0, catalog.Root.GetProperty("hub_defaults").GetProperty("heat_min").GetInt32());
            CampaignRefactorSupport.CEq(20, catalog.Root.GetProperty("hub_defaults").GetProperty("heat_max").GetInt32());
            var hub = Hub(Member("vess", "Vess"));
            hub.Sway = 4;
            hub.Heat = 19;
            hub.Discretion = 2;
            Downtime.AssignDowntimeAction(hub, "vess", "lay_low", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            CampaignRefactorSupport.CTrue(hub.Sway is >= 0 and <= 100);
            CampaignRefactorSupport.CTrue(hub.Heat is >= 0 and <= 20);
            CampaignRefactorSupport.CTrue(hub.Discretion is >= 0 and <= 100);
            CampaignRefactorSupport.CEq(hub.Sway, Convert.ToInt32(result["sway"]));
            CampaignRefactorSupport.CEq(hub.Heat, Convert.ToInt32(result["heat"]));
            CampaignRefactorSupport.CEq(hub.Discretion, Convert.ToInt32(result["discretion"]));
            var standing = Downtime.AdjustFactionStanding(hub, "lanternate_curia", 200, catalog);
            CampaignRefactorSupport.CEq(100, Convert.ToInt32(standing["standing"]));
            standing = Downtime.AdjustFactionStanding(hub, "lanternate_curia", -400, catalog);
            CampaignRefactorSupport.CEq(-100, Convert.ToInt32(standing["standing"]));
        });

        Test("Campaign-INV-38 safe house upgrades next rank unique slots and tier", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess"));
            hub.Sway = 80;
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.UpgradeSafehouse(hub, "parish_crypt", catalog), "invalid_upgrade_path");
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.UpgradeSafehouse(hub, "cellar_bolt_hole", catalog), "invalid_upgrade_path");
            var loft = Downtime.UpgradeSafehouse(hub, "dockside_loft", catalog);
            CampaignRefactorSupport.CEq("dockside_loft", Convert.ToString(loft["safehouse_tier"]));
            CampaignRefactorSupport.CEq(72, Convert.ToInt32(loft["sway"]));
            CampaignRefactorSupport.CEq(3, Convert.ToInt32(loft["capacity"]));
            CampaignRefactorSupport.CEq(3, Convert.ToInt32(loft["upgrade_slots"]));

            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.InstallUpgrade(hub, "whisper_relay", catalog), "tier_too_low");
            var bench = Downtime.InstallUpgrade(hub, "apothecary_bench", catalog);
            CampaignRefactorSupport.CEq(66, Convert.ToInt32(bench["sway"]));
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.InstallUpgrade(hub, "apothecary_bench", catalog), "duplicate_upgrade");
            Downtime.InstallUpgrade(hub, "armoury_locker", catalog);
            Downtime.InstallUpgrade(hub, "warded_hearth", catalog);
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.InstallUpgrade(hub, "cipher_desk", catalog), "slots_full");
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.InstallUpgrade(hub, "no_such_upgrade", catalog), "unknown_upgrade");
            hub.Sway = 1;
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.UpgradeSafehouse(hub, "parish_crypt", catalog), "insufficient_sway");
        });

        Test("Campaign-INV-39 unpaid upkeep skips bonuses and paid clears flag", () =>
        {
            var catalog = Catalog;
            var unpaid = Hub(Member("vess", "Vess"));
            unpaid.Sway = 1;
            unpaid.Heat = 5;
            unpaid.Discretion = 50;
            Downtime.AssignDowntimeAction(unpaid, "vess", "lay_low", data: catalog);
            var unpaidResult = Downtime.ResolveDowntimeCycle(unpaid, catalog, DataDir);
            CampaignRefactorSupport.CEq(true, unpaidResult["upkeep_unpaid"]);
            CampaignRefactorSupport.CEq(0, Convert.ToInt32(unpaidResult["upkeep_paid"]));
            CampaignRefactorSupport.CEq(true, unpaid.UpkeepUnpaid);
            CampaignRefactorSupport.CEq(1, unpaid.Sway);
            CampaignRefactorSupport.CEq(8, Convert.ToInt32(unpaidResult["heat_before"]));
            CampaignRefactorSupport.CEq(5, unpaid.Heat);
            CampaignRefactorSupport.CEq(53, unpaid.Discretion);

            var paid = Hub(Member("vess", "Vess"));
            paid.Sway = 40;
            paid.UpkeepUnpaid = true;
            Downtime.AssignDowntimeAction(paid, "vess", "lay_low", data: catalog);
            var paidResult = Downtime.ResolveDowntimeCycle(paid, catalog, DataDir);
            CampaignRefactorSupport.CEq(false, paidResult["upkeep_unpaid"]);
            CampaignRefactorSupport.CEq(2, Convert.ToInt32(paidResult["upkeep_paid"]));
            CampaignRefactorSupport.CEq(false, paid.UpkeepUnpaid);
            CampaignRefactorSupport.CEq(38, paid.Sway);
        });

        Test("Campaign-INV-40 passive heat decay applies on unpaid cycles", () =>
        {
            var catalog = Catalog;
            CampaignRefactorSupport.CEq(1, catalog.Root.GetProperty("hub_defaults").GetProperty("passive_heat_decay").GetInt32());
            CampaignRefactorSupport.CEq(3, catalog.Root.GetProperty("hub_defaults").GetProperty("unpaid_upkeep_heat").GetInt32());
            var hub = Hub(Member("vess", "Vess"));
            hub.Sway = 0;
            hub.Heat = 4;
            Downtime.AssignDowntimeAction(hub, "vess", "recuperate", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            CampaignRefactorSupport.CEq(true, result["upkeep_unpaid"]);
            CampaignRefactorSupport.CEq(7, Convert.ToInt32(result["heat_before"]));
            CampaignRefactorSupport.CEq(6, hub.Heat);
        });

        Test("Campaign-INV-59 create hub defaults and first member sway", () =>
        {
            var catalog = Catalog;
            var empty = Downtime.CreateHub(data: catalog);
            CampaignRefactorSupport.CEq(0, empty.ListMembers().Count);
            CampaignRefactorSupport.CEq(25, empty.Sway);
            CampaignRefactorSupport.CEq(50, empty.Discretion);
            CampaignRefactorSupport.CEq(0, empty.Heat);
            CampaignRefactorSupport.CEq(0, empty.Cycle);
            CampaignRefactorSupport.CEq(1, empty.Seed);
            CampaignRefactorSupport.CEq("cellar_bolt_hole", empty.SafehouseTier);
            CampaignRefactorSupport.CEq("campaign", empty.CampaignId);
            var fromMember = Downtime.CreateHub(new List<object?> { Member("vess", "Vess", sway: 33) }, data: catalog);
            CampaignRefactorSupport.CEq(33, fromMember.Sway);
            CampaignRefactorSupport.CEq(1, fromMember.ListMembers().Count);
            var explicitSway = Downtime.CreateHub(new List<object?> { Member("vess", "Vess", sway: 33) }, sway: 12, data: catalog);
            CampaignRefactorSupport.CEq(12, explicitSway.Sway);
            CampaignRefactorSupport.CThrowsDowntime(() => empty.AttachParty(null!), "invalid_party");
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.MemberRecord(42), "invalid_member");
        });

        Test("Campaign hub xp spend uses play path plus five", () =>
        {
            var hub = Hub(Member("vess", "Vess", xp: 400));
            var listing = Downtime.ListMemberAdvances(hub, "vess", dataDir: DataDir);
            CampaignRefactorSupport.CEq("vess", Convert.ToString(listing["member_id"]));
            var chars = (List<Dictionary<string, object?>>)listing["characteristics"]!;
            var eligible = chars.First(row => row["eligible"] is true);
            var charId = Convert.ToString(eligible["id"])!;
            var before = Snapshot(Member("vess", "Vess", xp: 400)).Characteristics[charId];
            var liveBefore = SaveLoad.Int(
                ((Dictionary<string, object?>)hub.ListMembers()[0]["snapshot"]!)["characteristics"] as Dictionary<string, object?> ?? [],
                charId);
            var bought = Downtime.SpendMemberXp(hub, "vess", "characteristic", charId, dataDir: DataDir);
            CampaignRefactorSupport.CEq(true, bought["ok"]);
            CampaignRefactorSupport.CEq(Convert.ToInt32(eligible["cost"]), Convert.ToInt32(bought["cost"]));
            var after = MemberSnapshot.FromDict((Dictionary<string, object?>)hub.ListMembers()[0]["snapshot"]!);
            CampaignRefactorSupport.CEq(liveBefore + 5, after.Characteristics[charId]);
            CampaignRefactorSupport.CEq(before + 5, after.Characteristics[charId]);
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.SpendMemberXp(hub, "vess", "mystery", charId, dataDir: DataDir), "unknown_advance_kind");
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.SpendMemberXp(hub, "missing", "skill", "awareness", dataDir: DataDir), "unknown_member");
        });

        Test("Campaign downtime assign dead inactive and missing assignment", () =>
        {
            var catalog = Catalog;
            var hub = Hub(
                Member("vess", "Vess"),
                Member("dead", "Dead", dead: true),
                Member("idle", "Idle", active: false));
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.AssignDowntimeAction(hub, "dead", "lay_low", data: catalog), "member_dead");
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.AssignDowntimeAction(hub, "missing", "lay_low", data: catalog), "unknown_member");
            Downtime.AssignDowntimeAction(hub, "idle", "lay_low", data: catalog);
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.ResolveDowntimeCycle(hub, catalog, DataDir), "missing_assignment");
            CampaignRefactorSupport.CEq(0, hub.Cycle);
            Downtime.AssignDowntimeAction(hub, "vess", "recuperate", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            var rows = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>().ToList();
            CampaignRefactorSupport.CEq(3, rows.Count);
            CampaignRefactorSupport.CEq(false, rows[0]["skipped"]);
            CampaignRefactorSupport.CEq(true, rows[1]["skipped"]);
            CampaignRefactorSupport.CEq("dead", Convert.ToString(rows[1]["reason"]));
            CampaignRefactorSupport.CEq(true, rows[2]["skipped"]);
            CampaignRefactorSupport.CEq("inactive", Convert.ToString(rows[2]["reason"]));
            CampaignRefactorSupport.CEq(1, hub.Cycle);
            CampaignRefactorSupport.CEq(0, hub.Assignments.Count);
        });

        return tests;
    }
}
