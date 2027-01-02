using System.Text.Json;
using VesperInquest.Core;

/// <summary>Catalog-INV-16..20, 37..40: shell_content validation and typed lookups.</summary>
static class CatalogRefactorShellTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var dataDir = CatalogRefactorTemp.DataDir;
        var data = GameData.LoadFromDirectory(dataDir);
        var content = ShellContent.FromGameData(data);

        Test("Catalog-INV-16 ValidateShellContentData re-reads maps and bestiary from disk", () =>
        {
            data.ValidateShellContentData(dataDir);
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.Delete(Path.Combine(tmp, "tactical_maps.json"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json: missing tactical_maps.json for cross-reference checks");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.Delete(Path.Combine(tmp, "bestiary.json"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json: missing bestiary.json for cross-reference checks");
            });
        });

        Test("Catalog-INV-17 default_greeting must contain {npc}", () =>
        {
            CatalogRefactorAssert.Eq("{npc} looks up from the work at hand. \"What do you need to know?\"",
                data["shell_content"].GetProperty("dialogue").GetProperty("default_greeting").GetString());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "shell_content.json", n => n["dialogue"]!["default_greeting"] = "Hello there");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json dialogue.default_greeting must include {npc}");
            });
        });

        Test("Catalog-INV-18 skirmish key equals id and title/hub exist", () =>
        {
            CatalogRefactorAssert.Eq("title", content.Skirmish("title").GetProperty("id").GetString());
            CatalogRefactorAssert.Eq("hub", content.Skirmish("hub").GetProperty("id").GetString());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "shell_content.json", n => n["skirmishes"]!["title"]!["id"] = "other");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json: skirmish key 'title' must match id 'other'");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "shell_content.json", n => n["skirmishes"]!.AsObject().Remove("title"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json: missing skirmish 'title'");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "shell_content.json", n => n["skirmishes"]!.AsObject().Remove("hub"));
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json: missing skirmish 'hub'");
            });
        });

        Test("Catalog-INV-19 companions assigned_id, unique roster, integer seed_offset", () =>
        {
            CatalogRefactorAssert.Eq("companion_bren", content.AssignedCompanionId);
            CatalogRefactorAssert.Eq("Acolyte Vale", content.DefaultLeadName);
            CatalogRefactorAssert.Eq("Acolyte Bren", content.CompanionName("companion_bren"));
            CatalogRefactorAssert.Eq("Acolyte Sera", content.CompanionName("companion_sera"));
            CatalogRefactorAssert.Eq("Acolyte Holt", content.CompanionName("companion_holt"));
            CatalogRefactorAssert.Eq(3, content.CompanionSeedOffset("companion_bren"));
            CatalogRefactorAssert.Eq(5, content.CompanionSeedOffset("companion_sera"));
            CatalogRefactorAssert.Eq(7, content.CompanionSeedOffset("companion_holt"));
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "shell_content.json", n => n["companions"]!["assigned_id"] = "companion_missing");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json: assigned_id 'companion_missing' is not on the companion roster");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "shell_content.json", n =>
                {
                    var roster = n["companions"]!["roster"]!.AsArray();
                    roster.Add(roster[0]!.DeepClone());
                });
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json: duplicate companion id 'companion_bren'");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "shell_content.json", n => n["companions"]!["roster"]![0]!["seed_offset"] = "3");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json: companion 'companion_bren' needs an integer seed_offset");
            });
        });

        Test("Catalog-INV-20 ValidateIsoRoomsData passes dataDir so case bindings run", () =>
        {
            data.ValidateIsoRoomsData(dataDir);
            CatalogRefactorAssert.Eq(IsoRoomCatalog.Load(dataDir).GetRawText(), data["iso_rooms"].GetRawText());
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "iso_rooms.json", n => n["bindings"]![0]!["case_id"] = "not_a_case");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "iso_rooms.json: binding 'not_a_case:magister_briefing' uses unknown case 'not_a_case'");
            });
        });

        Test("Catalog-INV-37 MapForCase uses case map or default_case_map", () =>
        {
            CatalogRefactorAssert.Eq("pier_nine_warehouse", content.MapForCase("ash_ledger"));
            CatalogRefactorAssert.Eq("st_vael_cloister", content.MapForCase("cinder_choir"));
            CatalogRefactorAssert.Eq("sealed_lantern_vault", content.MapForCase("lantern_vault"));
            CatalogRefactorAssert.Eq("pier_nine_warehouse", content.MapForCase(null));
            CatalogRefactorAssert.Eq("pier_nine_warehouse", content.MapForCase(""));
            CatalogRefactorAssert.Eq("pier_nine_warehouse", content.MapForCase("unknown_case"));
        });

        Test("Catalog-INV-38 MapForEncounter prefers MapId, then conflict, then case", () =>
        {
            CatalogRefactorAssert.Eq("shrine_under_pier",
                content.MapForEncounter("ash_ledger", new CaseEncounter { ConflictId = "unlight_shrine" }));
            CatalogRefactorAssert.Eq("shrine_under_pier",
                content.MapForEncounter("ash_ledger", new CaseEncounter { MapId = "shrine_under_pier", ConflictId = "unlight_shrine" }));
            CatalogRefactorAssert.Eq("pier_nine_warehouse",
                content.MapForEncounter("ash_ledger", new CaseEncounter { ConflictId = "cinder_warehouse" }));
            CatalogRefactorAssert.Eq("st_vael_cloister",
                content.MapForEncounter("cinder_choir", new CaseEncounter { MapId = "", ConflictId = "" }));
            CatalogRefactorAssert.Eq("sealed_lantern_vault",
                content.MapForEncounter("lantern_vault", new CaseEncounter { MapId = "sealed_lantern_vault" }));
        });

        Test("Catalog-INV-39 DialogueGreeting uses per-npc text or ordinal {npc} replace", () =>
        {
            CatalogRefactorAssert.Eq(
                "Ivelle does not rise. The warrant stays under her hand. \"Ask what you need. The harbour will not wait on courtesy.\"",
                content.DialogueGreeting("Magister Ivelle"));
            CatalogRefactorAssert.Eq(
                "Clerk Holm keeps one hand under the desk and the other on the blotter. \"Ask, then. The tally office answers slow, and only in ink.\"",
                content.DialogueGreeting("Clerk Holm"));
            CatalogRefactorAssert.Eq(
                "Night haulers looks up from the work at hand. \"What do you need to know?\"",
                content.DialogueGreeting("Night haulers"));
            CatalogRefactorAssert.Eq(
                "{NPC} looks up from the work at hand. \"What do you need to know?\"".Replace("{npc}", "{NPC}", StringComparison.Ordinal),
                content.DialogueGreeting("{NPC}"));
        });

        Test("Catalog-INV-40 SkirmishStartMessage falls back to briefing and recruits may be empty", () =>
        {
            CatalogRefactorAssert.Eq("Quick tactical skirmish on Pier Nine.", content.SkirmishStartMessage("title"));
            CatalogRefactorAssert.Eq("Quick tactical skirmish on Pier Nine. Clear the warehouse floor.", content.SkirmishBriefing("title"));
            CatalogRefactorAssert.Eq("A Safe House drill spills onto the warehouse grid.", content.SkirmishStartMessage("hub"));
            CatalogRefactorAssert.Eq("A Safe House drill spills onto the warehouse grid.", content.SkirmishBriefing("hub"));
            CatalogRefactorAssert.Eq("pier_nine_warehouse", content.SkirmishMapId("title"));
            CatalogRefactorAssert.Seq(["gutter_knife_pack", "ash_broker_runner"], content.SkirmishEnemyIds("title"));
            var recruits = content.SkirmishRecruits("title");
            CatalogRefactorAssert.Eq(2, recruits.Count);
            CatalogRefactorAssert.Eq("Acolyte Vale", recruits[0].Name);
            CatalogRefactorAssert.Eq(0, recruits[0].SeedOffset);
            CatalogRefactorAssert.Eq("Acolyte Bren", recruits[1].Name);
            CatalogRefactorAssert.Eq(3, recruits[1].SeedOffset);
            CatalogRefactorAssert.Eq(0, content.SkirmishRecruits("hub").Count);
            CatalogRefactorAssert.Throws<InvalidDataException>(() => content.Skirmish("nope"),
                "shell_content.json: missing skirmish 'nope'");
            CatalogRefactorAssert.Throws<InvalidDataException>(() => content.CompanionById("nope"),
                "shell_content.json: unknown companion 'nope'");
            CatalogRefactorAssert.Eq(data["shell_content"].GetRawText(), content.Root.GetRawText());
        });

        return tests;
    }
}
