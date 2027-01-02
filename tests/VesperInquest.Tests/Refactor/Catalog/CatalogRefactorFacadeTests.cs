using System.Text.Json;
using VesperInquest.Core;

/// <summary>Catalog-INV-41..47: chargen, downtime, bestiary, campaign, iso rooms, dual loader paths.</summary>
static class CatalogRefactorFacadeTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var dataDir = CatalogRefactorTemp.DataDir;

        Test("Catalog-INV-41 LoadChargenData clones, validates order, and does not lock LCG numbers", () =>
        {
            var catalog = CharGen.LoadChargenData(Path.Combine(dataDir, "chargen.json"));
            CatalogRefactorAssert.Seq(["mel", "mrk", "str", "tgh", "agil", "int", "per", "wp", "prs"],
                catalog.Root.GetProperty("characteristic_ids").EnumerateArray().Select(v => v.GetString()!));
            CatalogRefactorAssert.Eq(18, catalog.Root.GetProperty("skill_ids").GetArrayLength());
            CatalogRefactorAssert.Eq(24, catalog.Root.GetProperty("talent_ids").GetArrayLength());
            CatalogRefactorAssert.Eq(23, catalog.Root.GetProperty("gear_ids").GetArrayLength());
            CatalogRefactorAssert.Eq(6, catalog.Root.GetProperty("homeworlds").GetArrayLength());
            CatalogRefactorAssert.Eq(6, catalog.Root.GetProperty("backgrounds").GetArrayLength());
            CatalogRefactorAssert.Eq(6, catalog.Root.GetProperty("careers").GetArrayLength());
            CatalogRefactorAssert.Eq(10, catalog.Root.GetProperty("omens").GetArrayLength());
            CatalogRefactorAssert.Eq(1664525, catalog.Root.GetProperty("lcg").GetProperty("multiplier").GetInt32());
            var disk = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "chargen.json"))).RootElement.Clone();
            CharGen.ValidateChargenData(disk);
            CatalogRefactorAssert.Eq(disk.GetRawText(), catalog.Root.GetRawText());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "chargen.json", n =>
                {
                    var arr = n["characteristic_ids"]!.AsArray();
                    var first = arr[0]!.DeepClone();
                    arr[0] = arr[1]!.DeepClone();
                    arr[1] = first;
                });
                CatalogRefactorAssert.Throws<CharGenException>(
                    () => CharGen.LoadChargenData(Path.Combine(tmp, "chargen.json")),
                    "characteristic_ids must list the nine d100 stats", "invalid_characteristics");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "chargen.json", n => n["lcg"]!["multiplier"] = "x");
                CatalogRefactorAssert.Throws<CharGenException>(
                    () => CharGen.LoadChargenData(Path.Combine(tmp, "chargen.json")),
                    "lcg.multiplier must be an integer", "invalid_lcg");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "chargen.json", n => n["lcg"]!["multiplier"] = 1);
                var loaded = CharGen.LoadChargenData(Path.Combine(tmp, "chargen.json"));
                CatalogRefactorAssert.Eq(1, loaded.Root.GetProperty("lcg").GetProperty("multiplier").GetInt32());
            });
        });

        Test("Catalog-INV-42 LoadDowntime validates reputation span, tiers, and cycle_mix", () =>
        {
            var catalog = Downtime.LoadDowntimeFromDirectory(dataDir);
            CatalogRefactorAssert.Eq(7, catalog.Root.GetProperty("cycle_days").GetInt32());
            CatalogRefactorAssert.Eq(-100, catalog.Root.GetProperty("reputation").GetProperty("min").GetInt32());
            CatalogRefactorAssert.Eq(100, catalog.Root.GetProperty("reputation").GetProperty("max").GetInt32());
            CatalogRefactorAssert.Seq(
                ["hunted", "hostile", "cold", "wary", "open", "tolerated", "trusted", "sworn_ally"],
                catalog.Root.GetProperty("reputation").GetProperty("tiers").EnumerateArray().Select(t => t.GetProperty("id").GetString()!));
            CatalogRefactorAssert.Eq(5, catalog.Root.GetProperty("factions").GetArrayLength());
            CatalogRefactorAssert.Eq(8, catalog.Root.GetProperty("actions").GetArrayLength());
            CatalogRefactorAssert.Eq(6, catalog.Root.GetProperty("upgrades").GetArrayLength());
            CatalogRefactorAssert.Eq(8, catalog.Root.GetProperty("rumors").GetArrayLength());
            CatalogRefactorAssert.Eq(2246822519L, catalog.Root.GetProperty("lcg").GetProperty("cycle_mix").GetInt64());
            var disk = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "downtime.json"))).RootElement.Clone();
            var validated = Downtime.ValidateDowntime(disk);
            CatalogRefactorAssert.Eq(catalog.Root.GetRawText(), validated.Root.GetRawText());
            CatalogRefactorAssert.Eq(catalog.Root.GetRawText(), Downtime.LoadDowntime(Path.Combine(dataDir, "downtime.json")).Root.GetRawText());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "downtime.json", n => n["reputation"]!["min"] = -99);
                CatalogRefactorAssert.Throws<DowntimeException>(() => Downtime.LoadDowntimeFromDirectory(tmp),
                    "reputation must span -100..100", "invalid_reputation");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "downtime.json", n => n["lcg"]!.AsObject().Remove("cycle_mix"));
                CatalogRefactorAssert.Throws<DowntimeException>(() => Downtime.LoadDowntimeFromDirectory(tmp),
                    "lcg.cycle_mix must be an integer", "invalid_lcg");
            });
        });

        Test("Catalog-INV-43 LoadBestiary locks characteristic and armour location order", () =>
        {
            var catalog = Bestiary.LoadBestiary(Path.Combine(dataDir, "bestiary.json"));
            CatalogRefactorAssert.Eq(20, catalog.Adversaries.Count);
            CatalogRefactorAssert.Eq("gutter_knife_pack", catalog.Adversaries[0].Id);
            CatalogRefactorAssert.Eq(4, catalog.FactionIds.Count);
            CatalogRefactorAssert.Seq(["mel", "mrk", "str", "tgh", "agil", "int", "per", "wp", "prs"], catalog.CharacteristicIds);
            CatalogRefactorAssert.Seq(["head", "body", "left_arm", "right_arm", "left_leg", "right_leg"], catalog.ArmourLocations);
            CatalogRefactorAssert.Seq(["minion", "troop", "elite", "master", "abomination"], catalog.ThreatTiers);
            CatalogRefactorAssert.Seq(["skirmisher", "bruiser", "sniper", "channeler", "controller", "boss"], catalog.AiRoles);
            var disk = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "bestiary.json"))).RootElement.Clone();
            var validated = Bestiary.ValidateBestiary(disk);
            CatalogRefactorAssert.Eq(catalog.Adversaries.Count, validated.Adversaries.Count);
            CatalogRefactorAssert.Eq(catalog.Root.GetRawText(), validated.Root.GetRawText());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "bestiary.json", n =>
                {
                    var arr = n["characteristic_ids"]!.AsArray();
                    var first = arr[0]!.DeepClone();
                    arr[0] = arr[1]!.DeepClone();
                    arr[1] = first;
                });
                CatalogRefactorAssert.Throws<BestiaryException>(
                    () => Bestiary.LoadBestiary(Path.Combine(tmp, "bestiary.json")),
                    "characteristic_ids must list the nine d100 stats", "invalid_characteristics");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "bestiary.json", n =>
                {
                    var arr = n["armour_locations"]!.AsArray();
                    var first = arr[0]!.DeepClone();
                    arr[0] = arr[1]!.DeepClone();
                    arr[1] = first;
                });
                CatalogRefactorAssert.Throws<BestiaryException>(
                    () => Bestiary.LoadBestiary(Path.Combine(tmp, "bestiary.json")),
                    "armour_locations must list all six hit locations", "invalid_locations");
            });
        });

        Test("Catalog-INV-44 LoadCampaign stores cloned cases and locks chapter order", () =>
        {
            var bestiary = Bestiary.LoadBestiary(Path.Combine(dataDir, "bestiary.json"));
            var campaign = Campaign.LoadCampaign(Path.Combine(dataDir, "campaigns", "emberreach_arc.json"), dataDir, bestiary);
            CatalogRefactorAssert.Eq("emberreach_arc", campaign.Root.GetProperty("id").GetString());
            CatalogRefactorAssert.Eq("The Emberreach Arc", campaign.Root.GetProperty("title").GetString());
            CatalogRefactorAssert.Seq(["case", "downtime", "case", "downtime", "case", "epilogue"],
                campaign.Root.GetProperty("chapters").EnumerateArray().Select(c => c.GetProperty("type").GetString()!));
            CatalogRefactorAssert.Eq(3, campaign.Cases.Count);
            CatalogRefactorAssert.True(campaign.Cases.ContainsKey("ash_ledger"));
            CatalogRefactorAssert.True(campaign.Cases.ContainsKey("cinder_choir"));
            CatalogRefactorAssert.True(campaign.Cases.ContainsKey("lantern_vault"));
            CatalogRefactorAssert.Eq("The Ash-Ledger of Pier Nine", campaign.Cases["ash_ledger"].GetProperty("title").GetString());
            CatalogRefactorAssert.Eq(6, campaign.Cases["ash_ledger"].GetProperty("clues").EnumerateObject().Count());
            CatalogRefactorAssert.Eq(9, campaign.Cases["ash_ledger"].GetProperty("scenes").EnumerateObject().Count());
            CatalogRefactorAssert.Eq(7, campaign.Cases["cinder_choir"].GetProperty("clues").EnumerateObject().Count());
            CatalogRefactorAssert.Eq(12, campaign.Cases["cinder_choir"].GetProperty("scenes").EnumerateObject().Count());
            CatalogRefactorAssert.Eq(dataDir, campaign.DataDir);
            var disk = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "campaigns", "emberreach_arc.json"))).RootElement.Clone();
            var validated = Campaign.ValidateCampaign(disk, dataDir, bestiary);
            CatalogRefactorAssert.Eq(campaign.Root.GetRawText(), validated.Root.GetRawText());
            CatalogRefactorAssert.Eq(campaign.Cases["ash_ledger"].GetRawText(), validated.Cases["ash_ledger"].GetRawText());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "campaigns/emberreach_arc.json", n => n["chapters"]![0]!["type"] = "downtime");
                CatalogRefactorAssert.Throws<CampaignException>(
                    () => Campaign.LoadCampaign(Path.Combine(tmp, "campaigns", "emberreach_arc.json"), tmp),
                    "chapter 0 must be case", "invalid_chapter_order");
            });
        });

        Test("Catalog-INV-45 IsoRoomCatalog.Load clones and validates without building a view", () =>
        {
            var loaded = IsoRoomCatalog.Load(dataDir);
            CatalogRefactorAssert.Eq("emberreach_safehouse", loaded.GetProperty("safehouse_id").GetString());
            CatalogRefactorAssert.Eq(23, loaded.GetProperty("rooms").GetArrayLength());
            CatalogRefactorAssert.Eq(24, loaded.GetProperty("bindings").GetArrayLength());
            CatalogRefactorAssert.Eq("emberreach_safehouse", loaded.GetProperty("rooms")[0].GetProperty("id").GetString());
            var disk = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "iso_rooms.json"))).RootElement.Clone();
            IsoRoomCatalog.Validate(disk, dataDir);
            CatalogRefactorAssert.Eq(disk.GetRawText(), loaded.GetRawText());
            IsoRoomCatalog.Validate(disk, null);
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "iso_rooms.json", n => n["rooms"] = new System.Text.Json.Nodes.JsonArray());
                CatalogRefactorAssert.Throws<InvalidDataException>(() => IsoRoomCatalog.Load(tmp),
                    "iso_rooms.json: expected a non-empty 'rooms' list");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "iso_rooms.json", n => n["bindings"]![0]!["case_id"] = "not_a_case");
                var mutated = JsonDocument.Parse(File.ReadAllText(Path.Combine(tmp, "iso_rooms.json"))).RootElement.Clone();
                IsoRoomCatalog.Validate(mutated, null);
                CatalogRefactorAssert.Throws<InvalidDataException>(() => IsoRoomCatalog.Validate(mutated, tmp),
                    "iso_rooms.json: binding 'not_a_case:magister_briefing' uses unknown case 'not_a_case'");
            });
        });

        Test("Catalog-INV-46 GameShell ctor loads catalogs in bind-chargen-downtime-bestiary-campaign-turn-maps-gamedata order", () =>
        {
            var saveDir = Path.Combine(Path.GetTempPath(), "vesper-catalog-shell-" + Guid.NewGuid().ToString("N"));
            try
            {
                var shell = new GameShell(dataDir, seed: 42, saveDirectory: saveDir);
                CatalogRefactorAssert.Eq(42, shell.Seed);
                CatalogRefactorAssert.Eq("Vesper Inquest", shell.Title().Title);
                CatalogRefactorAssert.Eq("The Emberreach Arc", shell.Title().Subtitle);
                CatalogRefactorTemp.WithCopy(tmp =>
                {
                    File.Delete(Path.Combine(tmp, "chargen.json"));
                    File.Delete(Path.Combine(tmp, "combat.json"));
                    CatalogRefactorAssert.ThrowsFile(
                        () => new GameShell(tmp, seed: 42, saveDirectory: saveDir),
                        "chargen.json");
                });
                CatalogRefactorTemp.WithCopy(tmp =>
                {
                    File.Delete(Path.Combine(tmp, "combat.json"));
                    CatalogRefactorAssert.ThrowsFile(
                        () => new GameShell(tmp, seed: 42, saveDirectory: saveDir),
                        "combat.json");
                });
                var data = GameData.LoadFromDirectory(dataDir);
                var content = ShellContent.FromGameData(data);
                CatalogRefactorAssert.Eq("companion_bren", content.AssignedCompanionId);
                CatalogRefactorAssert.Eq(TacticalCombatCatalog.Load(dataDir).MaxCriticalDamage, TacticalLoop.CombatCatalog(dataDir).MaxCriticalDamage);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
                CatalogRefactorTemp.RestoreProcessCaches();
            }
        });

        Test("Catalog-INV-47 failed facade loads throw current exception types and return nothing", () =>
        {
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.WriteAllText(Path.Combine(tmp, "chargen.json"), "{not json");
                CatalogRefactorAssert.Throws<JsonException>(() => CharGen.LoadChargenData(Path.Combine(tmp, "chargen.json")));
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "tactical_maps.json", n => n["schema_version"] = 2);
                CatalogRefactorAssert.Throws<TacticalGridException>(
                    () => TacticalGrid.LoadTacticalMaps(Path.Combine(tmp, "tactical_maps.json")),
                    "schema_version must be 1", "invalid_schema");
            });
            var missingDir = Path.Combine(Path.GetTempPath(), "vesper-catalog-missing-dir-" + Guid.NewGuid().ToString("N"));
            var missing = CatalogRefactorAssert.Throws<DirectoryNotFoundException>(
                () => GameData.LoadFromDirectory(missingDir));
            CatalogRefactorAssert.True(missing.Message.Contains("characteristics.json", StringComparison.Ordinal), missing.Message);
            CatalogRefactorAssert.Eq(Path.GetFullPath(dataDir), Path.GetFullPath(CaseEngine.DefaultDataDir()));
            CatalogRefactorAssert.True(File.Exists(Path.Combine(CaseEngine.DefaultDataDir(), "cases", "ash_ledger.json")));
            CatalogRefactorAssert.Eq(Path.GetFullPath(dataDir), Path.GetFullPath(CharGen.DefaultDataDir()));
            CatalogRefactorAssert.Eq(Path.GetFullPath(dataDir), Path.GetFullPath(Bestiary.DefaultDataDir()));
            CatalogRefactorAssert.Eq(Path.GetFullPath(dataDir), Path.GetFullPath(Downtime.DefaultDataDir()));
            CatalogRefactorAssert.Eq(Path.GetFullPath(dataDir), Path.GetFullPath(TacticalLoop.DefaultDataDir()));
            CatalogRefactorAssert.Eq(Path.GetFullPath(dataDir), Path.GetFullPath(TacticalGrid.DefaultDataDir()));
        });

        return tests;
    }
}
