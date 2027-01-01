using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;

/// <summary>
/// Task 8e: GameShell maps, dialogue, skirmishes, and companions load from
/// <c>data/shell_content.json</c> and fail loudly when the file is malformed.
/// </summary>
static class ShellContentTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("shell content loads maps, dialogue, skirmishes, and companions", () =>
        {
            var data = GameData.LoadFromDirectory(TestPaths.FindDataDir());
            var content = ShellContent.FromGameData(data);
            Eq("pier_nine_warehouse", content.MapForCase("ash_ledger"));
            Eq("st_vael_cloister", content.MapForCase("cinder_choir"));
            Eq("sealed_lantern_vault", content.MapForCase("lantern_vault"));
            Eq("pier_nine_warehouse", content.MapForCase(null));
            Eq("shrine_under_pier", content.MapForEncounter("ash_ledger", new CaseEncounter { ConflictId = "unlight_shrine" }));
            Eq("shrine_under_pier", content.MapForEncounter("ash_ledger", new CaseEncounter { MapId = "shrine_under_pier", ConflictId = "unlight_shrine" }));
            Eq("pier_nine_warehouse", content.MapForEncounter("ash_ledger", new CaseEncounter { ConflictId = "cinder_warehouse" }));
            True(content.DialogueGreeting("Magister Ivelle").Contains("Ivelle does not rise"), content.DialogueGreeting("Magister Ivelle"));
            Eq("Clerk Holm keeps one hand under the desk and the other on the blotter. \"Ask, then. The tally office answers slow, and only in ink.\"", content.DialogueGreeting("Clerk Holm"));
            Eq("The harbour watch keeps one eye on the lamp and one on the water. \"Coin, Lanternate, or weather — which is it?\"", content.DialogueGreeting("Harbour watch"));
            Eq("The ash-broker runner sets his tally slate down with too much care. \"Talking costs. The stacks hear everything, and I hear the stacks.\"", content.DialogueGreeting("Broker Sallow"));
            Eq("The broker does not look up from the tins. \"Customers buy ash. The Lanternate buys names. I sell neither at this hour.\"", content.DialogueGreeting("Broker Vell"));
            Eq("Night haulers looks up from the work at hand. \"What do you need to know?\"", content.DialogueGreeting("Night haulers"));
            Eq("pier_nine_warehouse", content.SkirmishMapId("title"));
            True(content.SkirmishEnemyIds("title").SequenceEqual(new[] { "gutter_knife_pack", "ash_broker_runner" }));
            Eq("Quick tactical skirmish on Pier Nine. Clear the warehouse floor.", content.SkirmishBriefing("title"));
            Eq("Quick tactical skirmish on Pier Nine.", content.SkirmishStartMessage("title"));
            Eq("A Safe House drill spills onto the warehouse grid.", content.SkirmishBriefing("hub"));
            Eq("Acolyte Vale", content.DefaultLeadName);
            Eq(GameShell.CompanionBrenId, content.AssignedCompanionId);
            Eq("Acolyte Bren", content.CompanionName(GameShell.CompanionBrenId));
            Eq("Acolyte Sera", content.CompanionName(GameShell.CompanionSeraId));
            Eq("Acolyte Holt", content.CompanionName(GameShell.CompanionHoltId));
            Eq(3, content.CompanionSeedOffset(GameShell.CompanionBrenId));
            var recruits = content.SkirmishRecruits("title");
            Eq(2, recruits.Count);
            Eq("Acolyte Vale", recruits[0].Name);
            Eq(0, recruits[0].SeedOffset);
            Eq("Acolyte Bren", recruits[1].Name);
            Eq(3, recruits[1].SeedOffset);
        });

        Test("shell content map, enemy, and item ids resolve in shipped catalogs", () =>
        {
            var dataDir = TestPaths.FindDataDir();
            var data = GameData.LoadFromDirectory(dataDir);
            data.ValidateShellContentData(dataDir);
            var maps = TacticalGrid.LoadTacticalMaps(Path.Combine(dataDir, "tactical_maps.json"));
            var bestiary = Bestiary.LoadBestiary(Path.Combine(dataDir, "bestiary.json"));
            var content = ShellContent.FromGameData(data);
            foreach (var caseId in new[] { "ash_ledger", "cinder_choir", "lantern_vault" })
                _ = TacticalGrid.GetMap(content.MapForCase(caseId), maps);
            foreach (var enemyId in content.SkirmishEnemyIds("title").Concat(content.SkirmishEnemyIds("hub")))
                True(bestiary.Adversaries.Any(entry => entry.Id == enemyId), enemyId);
            var itemIds = data["weapons"].GetProperty("weapons").EnumerateArray()
                .Concat(data["gear"].GetProperty("gear").EnumerateArray())
                .Concat(data["armour"].GetProperty("armour").EnumerateArray())
                .Select(entry => entry.GetProperty("id").GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            True(itemIds.Contains("enforcer_rifle"));
            True(itemIds.Contains("field_apothecary_kit"));
        });

        Test("quick skirmish still opens the Pier Nine warehouse fight", () =>
        {
            var saveDir = Path.Combine(Path.GetTempPath(), "vesperinquest-shell-content-" + Guid.NewGuid().ToString("N"));
            try
            {
                var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: saveDir);
                shell.QuickSkirmish();
                Eq("", shell.LastError);
                True(shell.Screen == ShellScreen.Battle, "skirmish did not open");
                Eq("pier_nine_warehouse", shell.Encounter!.MapId);
                True(shell.Encounter.Combatants.Values.Any(unit => unit.TemplateId == "gutter_knife_pack"));
                True(shell.Encounter.Combatants.Values.Any(unit => unit.TemplateId == "ash_broker_runner"));
                Eq("Quick tactical skirmish on Pier Nine.", shell.LastMessage);
            }
            finally
            {
                if (Directory.Exists(saveDir)) Directory.Delete(saveDir, true);
            }
        });

        Test("missing shell_content.json fails loudly", () =>
        {
            WithCopiedData(tmp =>
            {
                File.Delete(Path.Combine(tmp, "shell_content.json"));
                Throws<FileNotFoundException>(() => GameData.LoadFromDirectory(tmp));
            });
        });

        Test("malformed shell_content.json fails loudly", () =>
        {
            WithCopiedData(tmp =>
            {
                File.WriteAllText(Path.Combine(tmp, "shell_content.json"), "{not json");
                Throws<JsonException>(() => GameData.LoadFromDirectory(tmp));
            });
        });

        Test("unknown shell content map id fails loudly", () =>
        {
            WithMutatedShellContent(tmp =>
            {
                var node = ReadShellContent(tmp);
                node["maps"]!["case_maps"]!["ash_ledger"] = "not_a_map";
                WriteShellContent(tmp, node);
            }, "unknown id");
        });

        Test("unknown shell content enemy id fails loudly", () =>
        {
            WithMutatedShellContent(tmp =>
            {
                var node = ReadShellContent(tmp);
                node["skirmishes"]!["title"]!["enemy_ids"] = new JsonArray("not_a_foe");
                WriteShellContent(tmp, node);
            }, "unknown id");
        });

        Test("unknown shell content item id fails loudly", () =>
        {
            WithMutatedShellContent(tmp =>
            {
                var node = ReadShellContent(tmp);
                node["companions"]!["roster"]![0]!["item_ids"] = new JsonArray("not_an_item");
                WriteShellContent(tmp, node);
            }, "unknown id");
        });

        Test("missing shell content skirmish fails loudly", () =>
        {
            WithMutatedShellContent(tmp =>
            {
                var node = ReadShellContent(tmp);
                node["skirmishes"]!.AsObject().Remove("title");
                WriteShellContent(tmp, node);
            }, "missing skirmish");
        });

        Test("duplicate companion id fails loudly", () =>
        {
            WithMutatedShellContent(tmp =>
            {
                var node = ReadShellContent(tmp);
                var roster = node["companions"]!["roster"]!.AsArray();
                roster.Add(roster[0]!.DeepClone());
                WriteShellContent(tmp, node);
            }, "duplicate companion");
        });

        return tests;
    }

    static void WithMutatedShellContent(Action<string> mutate, string expected)
    {
        WithCopiedData(tmp =>
        {
            mutate(tmp);
            try
            {
                GameData.LoadFromDirectory(tmp);
                throw new InvalidOperationException("expected shell content validation to fail");
            }
            catch (InvalidDataException ex)
            {
                True(ex.Message.Contains(expected, StringComparison.OrdinalIgnoreCase), ex.Message);
            }
        });
    }

    static void WithCopiedData(Action<string> body)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "vesperinquest-shell-data-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(TestPaths.FindDataDir(), tmp);
        try { body(tmp); }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    static JsonNode ReadShellContent(string dataDir) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(dataDir, "shell_content.json")))!;

    static void WriteShellContent(string dataDir, JsonNode node) =>
        File.WriteAllText(Path.Combine(dataDir, "shell_content.json"), node.ToJsonString());

    static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, dest));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, dest), overwrite: true);
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }

    static void Throws<TException>(Action body) where TException : Exception
    {
        try { body(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }
}
