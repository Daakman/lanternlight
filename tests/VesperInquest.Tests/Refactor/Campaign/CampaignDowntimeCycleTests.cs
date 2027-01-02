using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignDowntimeCycleTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-41 downtime d100 is two draws", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess"));
            CampaignRefactorSupport.CEq(2937741866u, CycleSeed(hub));
            var rng = new LcgRng((int)CycleSeed(hub), catalog);
            var tens = rng.RandInt(0, 9);
            var units = rng.RandInt(1, 10);
            CampaignRefactorSupport.CEq(2, tens);
            CampaignRefactorSupport.CEq(7, units);
            CampaignRefactorSupport.CEq(27, tens * 10 + units);
            Downtime.AssignDowntimeAction(hub, "vess", "recuperate", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            var test = (Dictionary<string, object?>)((Dictionary<string, object?>)((List<object?>)result["members"]!)[0]!)["test"]!;
            CampaignRefactorSupport.CEq(27, Convert.ToInt32(test["roll"]));
            CampaignRefactorSupport.CEq(45, Convert.ToInt32(test["target"]));
            CampaignRefactorSupport.CEq(true, test["success"]);
        });

        Test("Campaign-INV-42 cycle and affliction seeds", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess", corruption: 4));
            var cycleSeed = CycleSeed(hub);
            CampaignRefactorSupport.CEq(2937741866u, cycleSeed);
            var affliction = cycleSeed ^ Lcg.Fnv1a32($"{hub.CampaignId}:{hub.Cycle}:affliction");
            var cycleRng = new LcgRng((int)cycleSeed, catalog);
            var afflictionRng = new LcgRng((int)affliction, catalog);
            CampaignRefactorSupport.CEq(cycleSeed, cycleRng.State);
            CampaignRefactorSupport.CEq(affliction & 4294967295u, afflictionRng.State);
            CampaignRefactorSupport.CTrue(cycleRng.State != afflictionRng.State);

            hub.Cycle = 1;
            var next = CycleSeed(hub);
            CampaignRefactorSupport.CTrue(next != cycleSeed);
            CampaignRefactorSupport.CEq(next, new LcgRng((int)next, catalog).State);
        });

        Test("Campaign-INV-43 rumor pick sorts ids and draws once", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess"));
            Downtime.AssignDowntimeAction(hub, "vess", "gather_rumors", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            var row = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>().Single();
            var test = (Dictionary<string, object?>)row["test"]!;
            CampaignRefactorSupport.CEq(27, Convert.ToInt32(test["roll"]));
            CampaignRefactorSupport.CEq(48, Convert.ToInt32(test["target"]));
            CampaignRefactorSupport.CEq(true, test["success"]);
            var lead = (Dictionary<string, object?>)row["lead"]!;
            CampaignRefactorSupport.CEq("crypt_unquiet_names", Convert.ToString(lead["rumor_id"]));
            CampaignRefactorSupport.CEq("rumor_0_vess_crypt_unquiet_names", Convert.ToString(lead["id"]));
            CampaignRefactorSupport.CEq("cinder_parishes", Convert.ToString(lead["faction_id"]));
            CampaignRefactorSupport.CEq(5, Convert.ToInt32(lead["discretion_risk"]));
            CampaignRefactorSupport.CEq(0, Convert.ToInt32(lead["cycle"]));
            CampaignRefactorSupport.CEq(1, hub.FactionStanding["cinder_parishes"]);
            CampaignRefactorSupport.CEq(0, hub.FactionStanding["dock_guilds"]);
            CampaignRefactorSupport.CEq(1, ((List<object?>)result["leads"]!).Count);

            var rng = new LcgRng((int)CycleSeed(Hub(Member("vess", "Vess"))), catalog);
            rng.RandInt(0, 9);
            rng.RandInt(1, 10);
            var rumors = catalog.Root.GetProperty("rumors").EnumerateArray()
                .OrderBy(r => r.GetProperty("id").GetString(), StringComparer.Ordinal).ToList();
            rng.State = Lcg.LcgNext(rng.State);
            var picked = rumors[Lcg.RangeInclusive(rng.State, 0, rumors.Count - 1)];
            CampaignRefactorSupport.CEq("crypt_unquiet_names", picked.GetProperty("id").GetString());
        });

        Test("Campaign-INV-44 lcg rng masks seed and advances then maps", () =>
        {
            var catalog = Catalog;
            var rng = new LcgRng(42, catalog);
            CampaignRefactorSupport.CEq(42u, rng.State);
            CampaignRefactorSupport.CEq(26, rng.RandInt(1, 100));
            CampaignRefactorSupport.CEq(1083814273u, rng.State);
            CampaignRefactorSupport.CEq(9, rng.RandInt(1, 100));
            CampaignRefactorSupport.CEq(378494188u, rng.State);
            var two = new LcgRng(42, catalog);
            CampaignRefactorSupport.CEq(21, TwoDraw(two));
            CampaignRefactorSupport.CEq(378494188u, two.State);
            CampaignRefactorSupport.CEq(4294967295u, new LcgRng(-1, catalog).State);
            CampaignRefactorSupport.CThrowsDowntime(() => rng.RandInt(5, 4), "invalid_rng");
        });

        Test("Campaign-INV-45 downtime fnv and lcg wrappers ignore catalog constants", () =>
        {
            var catalog = Catalog;
            CampaignRefactorSupport.CEq(Lcg.Fnv1a32("emberreach_arc"), Downtime.Fnv1a32("emberreach_arc", catalog));
            CampaignRefactorSupport.CEq(2937741824u, Downtime.Fnv1a32("emberreach_arc", catalog));
            CampaignRefactorSupport.CEq(Lcg.LcgNext(42u), Downtime.LcgNext(42u, catalog));
            CampaignRefactorSupport.CEq((int)Lcg.LcgNext(42u), Downtime.LcgNext(42, catalog));
            var missing = Path.Combine(Path.GetTempPath(), "vesper-missing-downtime-dir");
            try
            {
                Downtime.Fnv1a32("emberreach_arc", dataDir: missing);
                throw new InvalidOperationException("expected missing catalog");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (DowntimeException) { }
        });

        Test("Campaign-INV-55 member tests ignore resolve dataDir", () =>
        {
            var temp = Path.Combine(Path.GetTempPath(), "vesper-campaign-inv55");
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            CopyDir(DataDir, temp);
            var skillsPath = Path.Combine(temp, "skills.json");
            var skills = JsonNode.Parse(File.ReadAllText(skillsPath))!.AsObject();
            skills["trained_bonus"] = 0;
            File.WriteAllText(skillsPath, skills.ToJsonString());
            var catalog = Downtime.LoadDowntime(Path.Combine(temp, "downtime.json"));
            var hub = Downtime.CreateHub(new List<object?> { Member("vess", "Vess") }, campaignId: "emberreach_arc", seed: 42, sway: 40, data: catalog);
            Downtime.AssignDowntimeAction(hub, "vess", "recuperate", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, temp);
            var test = (Dictionary<string, object?>)((Dictionary<string, object?>)((List<object?>)result["members"]!)[0]!)["test"]!;
            CampaignRefactorSupport.CEq(27, Convert.ToInt32(test["roll"]));
            CampaignRefactorSupport.CEq(45, Convert.ToInt32(test["target"]));
            Directory.Delete(temp, true);
        });

        Test("Campaign-INV-56 recuperate on dead snapshot skips assignment", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess", wounds: 4, fatigue: 3, crit: 2), Member("dead", "Dead", dead: true, wounds: 0, fatigue: 4, crit: 10));
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.AssignDowntimeAction(hub, "dead", "recuperate", data: catalog), "member_dead");
            Downtime.AssignDowntimeAction(hub, "vess", "recuperate", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            var rows = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>().ToDictionary(r => Convert.ToString(r["member_id"])!);
            CampaignRefactorSupport.CEq(true, rows["dead"]["skipped"]);
            CampaignRefactorSupport.CEq("dead", Convert.ToString(rows["dead"]["reason"]));
            var live = MemberSnapshot.FromDict((Dictionary<string, object?>)hub.MemberById("vess")!["snapshot"]!);
            CampaignRefactorSupport.CEq(true, Convert.ToInt32(rows["vess"]["healed"]) >= 0);
            CampaignRefactorSupport.CTrue(live.Wounds >= 4);
            var dead = MemberSnapshot.FromDict((Dictionary<string, object?>)hub.MemberById("dead")!["snapshot"]!);
            CampaignRefactorSupport.CEq(0, dead.Wounds);
            CampaignRefactorSupport.CEq(4, dead.Fatigue);
            CampaignRefactorSupport.CEq(10, dead.CriticalDamage);
        });

        Test("Campaign-INV-57 lay low stacks twice then stops", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess"), Member("anael", "Anael"), Member("bren", "Bren"));
            foreach (var id in new[] { "vess", "anael", "bren" })
                Downtime.AssignDowntimeAction(hub, id, "lay_low", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            var rows = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>().ToList();
            CampaignRefactorSupport.CEq(27, Convert.ToInt32(((Dictionary<string, object?>)rows[0]["test"]!)["roll"]));
            CampaignRefactorSupport.CEq(true, ((Dictionary<string, object?>)rows[0]["test"]!)["success"]);
            CampaignRefactorSupport.CEq(-2, Convert.ToInt32(rows[0]["heat_delta"]));
            CampaignRefactorSupport.CEq(3, Convert.ToInt32(rows[0]["discretion_delta"]));
            CampaignRefactorSupport.CEq(46, Convert.ToInt32(((Dictionary<string, object?>)rows[1]["test"]!)["roll"]));
            CampaignRefactorSupport.CEq(true, ((Dictionary<string, object?>)rows[1]["test"]!)["success"]);
            CampaignRefactorSupport.CEq(-2, Convert.ToInt32(rows[1]["heat_delta"]));
            CampaignRefactorSupport.CEq(3, Convert.ToInt32(rows[1]["discretion_delta"]));
            CampaignRefactorSupport.CEq(16, Convert.ToInt32(((Dictionary<string, object?>)rows[2]["test"]!)["roll"]));
            CampaignRefactorSupport.CEq(true, ((Dictionary<string, object?>)rows[2]["test"]!)["success"]);
            CampaignRefactorSupport.CEq(0, Convert.ToInt32(rows[2]["heat_delta"]));
            CampaignRefactorSupport.CEq(0, Convert.ToInt32(rows[2]["discretion_delta"]));
            CampaignRefactorSupport.CEq(0, hub.Heat);
            CampaignRefactorSupport.CEq(56, hub.Discretion);
        });

        Test("Campaign-INV-58 field maintenance restocks by index modulo", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess"));
            hub.DamagedGear["vess"] = ["stub_carbine", "mail_coat"];
            Downtime.InstallUpgrade(hub, "armoury_locker", catalog);
            Downtime.AssignDowntimeAction(hub, "vess", "field_maintenance", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            var row = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>().Single();
            CampaignRefactorSupport.CEq(true, row["success"]);
            var restocked = ((List<object?>)row["restocked"]!).Select(Convert.ToString).ToList();
            CampaignRefactorSupport.CSeq(["field_dressing", "vigil_draught"], restocked!);
            var repaired = ((List<object?>)row["repaired"]!).Select(Convert.ToString).ToList();
            CampaignRefactorSupport.CSeq(["stub_carbine", "mail_coat"], repaired!);
            CampaignRefactorSupport.CTrue(hub.Stash.Contains("field_dressing"));
            CampaignRefactorSupport.CTrue(hub.Stash.Contains("vigil_draught"));
            var inventory = MemberSnapshot.FromDict((Dictionary<string, object?>)hub.ListMembers()[0]["snapshot"]!).Inventory;
            CampaignRefactorSupport.CTrue(inventory.Contains("field_dressing"));
            CampaignRefactorSupport.CTrue(inventory.Contains("vigil_draught"));
        });

        Test("Campaign downtime drill contacts recuperate dead wounds stay", () =>
        {
            var catalog = Catalog;
            var hub = Hub(Member("vess", "Vess", wounds: 6, fatigue: 2, crit: 2));
            var assigned = Downtime.AssignDowntimeAction(hub, "vess", "drill_and_study", data: catalog);
            var assignment = (Dictionary<string, object?>)assigned["assignment"]!;
            CampaignRefactorSupport.CEq("lore_fall", Convert.ToString(assignment["skill_id"]));
            CampaignRefactorSupport.CThrowsDowntime(() => Downtime.AssignDowntimeAction(hub, "vess", "cultivate_contacts", data: catalog), "invalid_faction");
            Downtime.AssignDowntimeAction(hub, "vess", "cultivate_contacts", factionId: "dock_guilds", data: catalog);
            CampaignRefactorSupport.CEq("cultivate_contacts", hub.Assignments["vess"]["action_id"]);
            Downtime.AssignDowntimeAction(hub, "vess", "recuperate", data: catalog);
            var result = Downtime.ResolveDowntimeCycle(hub, catalog, DataDir);
            var row = ((List<object?>)result["members"]!).Cast<Dictionary<string, object?>>().Single();
            CampaignRefactorSupport.CEq(true, row["success"]);
            CampaignRefactorSupport.CEq(27, Convert.ToInt32(((Dictionary<string, object?>)row["test"]!)["roll"]));
            CampaignRefactorSupport.CTrue(Convert.ToInt32(row["healed"]) > 0);
            CampaignRefactorSupport.CTrue(Convert.ToInt32(row["wounds"]) > 6);
        });

        return tests;
    }

    static void CopyDir(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(source))
            CopyDir(dir, Path.Combine(dest, Path.GetFileName(dir)));
    }
}
