using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;

/// <summary>Catalog-INV-35, 36: ContentValidator directory lint and case-file messages.</summary>
static class CatalogRefactorValidatorTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var dataDir = CatalogRefactorTemp.DataDir;

        Test("Catalog-INV-35 ValidateDataDirectory succeeds on shipped data and skips GameData keys", () =>
        {
            ContentValidator.ValidateDataDirectory(dataDir);
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.Delete(Path.Combine(tmp, "characteristics.json"));
                File.Delete(Path.Combine(tmp, "combat.json"));
                ContentValidator.ValidateDataDirectory(tmp);
            });
            var caseFiles = Directory.GetFiles(Path.Combine(dataDir, "cases"), "*.json")
                .OrderBy(path => path, StringComparer.Ordinal)
                .Select(Path.GetFileName)
                .ToArray();
            CatalogRefactorAssert.Seq(["ash_ledger.json", "cinder_choir.json", "lantern_vault.json"], caseFiles!);
        });

        Test("Catalog-INV-36 case choice mismatches keep current exception text", () =>
        {
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                MutateFirstSkill(tmp, "not_a_skill");
                CatalogRefactorAssert.Throws<InvalidOperationException>(() => ContentValidator.ValidateDataDirectory(tmp),
                    "ash_ledger.json choice 'search_pilings' references unknown skill 'not_a_skill'");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "cases/ash_ledger.json", n =>
                {
                    foreach (var scene in n["scenes"]!.AsObject())
                    {
                        if (scene.Value?["choices"] is not JsonArray choices) continue;
                        foreach (var choice in choices)
                        {
                            if (choice?["requires_clues"] is JsonArray clues && clues.Count > 0)
                            {
                                clues[0] = "not_a_clue";
                                return;
                            }
                        }
                    }
                });
                var ex = CatalogRefactorAssert.Throws<InvalidOperationException>(() => ContentValidator.ValidateDataDirectory(tmp));
                CatalogRefactorAssert.True(ex.Message.Contains("references unknown clue 'not_a_clue'", StringComparison.Ordinal), ex.Message);
                CatalogRefactorAssert.True(ex.Message.StartsWith("ash_ledger.json choice '", StringComparison.Ordinal), ex.Message);
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "cases/ash_ledger.json", n =>
                {
                    foreach (var scene in n["scenes"]!.AsObject())
                    {
                        if (scene.Value?["ending"]?.GetValue<bool>() == true)
                        {
                            scene.Value.AsObject().Remove("debrief");
                            return;
                        }
                    }
                });
                CatalogRefactorAssert.Throws<CaseEngineException>(() => ContentValidator.ValidateDataDirectory(tmp),
                    "ending 'clean_purge' needs a debrief", "invalid_debrief");
            });

            var skills = LoadSkillIds(dataDir);
            var bestiary = Bestiary.LoadBestiary(Path.Combine(dataDir, "bestiary.json"));
            ContentValidator.ValidateCaseFile(Path.Combine(dataDir, "cases", "ash_ledger.json"), skills, bestiary);
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                MutateFirstSkill(tmp, "not_a_skill");
                CatalogRefactorAssert.Throws<InvalidOperationException>(
                    () => ContentValidator.ValidateCaseFile(Path.Combine(tmp, "cases", "ash_ledger.json"), skills, bestiary),
                    "ash_ledger.json choice 'search_pilings' references unknown skill 'not_a_skill'");
            });
        });

        return tests;
    }

    static void MutateFirstSkill(string dataDir, string skillId)
    {
        CatalogRefactorTemp.Mutate(dataDir, "cases/ash_ledger.json", n =>
        {
            foreach (var scene in n["scenes"]!.AsObject())
            {
                if (scene.Value?["choices"] is not JsonArray choices) continue;
                foreach (var choice in choices)
                {
                    if (choice?["skill_check"] is JsonObject skill)
                    {
                        skill["skill"] = skillId;
                        return;
                    }
                }
            }
        });
    }

    static HashSet<string> LoadSkillIds(string dataDir)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "skills.json")));
        return doc.RootElement.GetProperty("skills").EnumerateArray()
            .Select(entry => entry.GetProperty("id").GetString()!)
            .ToHashSet(StringComparer.Ordinal);
    }
}
