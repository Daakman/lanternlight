using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>Cross-file reference checks for case and adventure JSON.</summary>
public static class ContentValidator
{
    static readonly HashSet<string> AdventureSpecialDestinations =
    [
        "__party__", "__notebook__", "__save_quit__", "__workers_fight__",
        "__confrontation__", "__debrief__",
    ];

    public static void ValidateDataDirectory(string dataDir)
    {
        var skills = LoadIds(Path.Combine(dataDir, "skills.json"), "skills");
        var weapons = LoadIds(Path.Combine(dataDir, "weapons.json"), "weapons");
        var gear = LoadIds(Path.Combine(dataDir, "gear.json"), "gear");
        var armour = LoadIds(Path.Combine(dataDir, "armour.json"), "armour");
        var enemies = LoadIds(Path.Combine(dataDir, "enemies.json"), "enemies");
        var bestiary = Bestiary.LoadBestiary(Path.Combine(dataDir, "bestiary.json"));
        var adversaryIds = bestiary.Adversaries.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        var items = weapons.Concat(gear).Concat(armour).ToHashSet(StringComparer.Ordinal);

        var casesDir = Path.Combine(dataDir, "cases");
        var campaignClues = CampaignClueIds(dataDir);
        foreach (var path in Directory.GetFiles(casesDir, "*.json").OrderBy(p => p, StringComparer.Ordinal))
            ValidateCaseFile(path, skills, bestiary, campaignClues);

        var adventuresDir = Path.Combine(dataDir, "adventures");
        foreach (var path in Directory.GetFiles(adventuresDir, "*.json").OrderBy(p => p, StringComparer.Ordinal))
            ValidateAdventureFile(path, skills, enemies, items);
    }

    public static void ValidateCaseFile(string path, HashSet<string> skills, BestiaryCatalog bestiary, HashSet<string>? knownClues = null)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var caseDef = CaseEngine.ValidateCase(doc.RootElement.Clone());
        CaseEngine.ValidateCaseAgainstBestiary(caseDef, bestiary);
        var adversaryIds = bestiary.Adversaries.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        var clueIds = knownClues ?? (caseDef.TryGetProperty("clues", out var localClues) && localClues.ValueKind == JsonValueKind.Object
            ? localClues.EnumerateObject().Select(clue => clue.Name).ToHashSet(StringComparer.Ordinal)
            : []);
        foreach (var scene in caseDef.GetProperty("scenes").EnumerateObject())
        {
            if (!scene.Value.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var choice in choices.EnumerateArray())
            {
                var choiceId = choice.GetProperty("id").GetString() ?? "";
                foreach (var key in new[] { "requires_clues", "forbids_clues" })
                {
                    if (!choice.TryGetProperty(key, out var clueList) || clueList.ValueKind != JsonValueKind.Array) continue;
                    foreach (var clue in clueList.EnumerateArray())
                    {
                        var clueId = clue.GetString() ?? "";
                        if (!clueIds.Contains(clueId))
                            throw new InvalidOperationException($"{Path.GetFileName(path)} choice '{choiceId}' references unknown clue '{clueId}'");
                    }
                }
                if (choice.TryGetProperty("skill_check", out var skill) && skill.ValueKind == JsonValueKind.Object
                    && skill.TryGetProperty("skill", out var skillId) && skillId.ValueKind == JsonValueKind.String)
                {
                    var id = skillId.GetString() ?? "";
                    if (!skills.Contains(id))
                        throw new InvalidOperationException($"{Path.GetFileName(path)} choice '{choiceId}' references unknown skill '{id}'");
                }
                foreach (var blobName in new[] { "effects", "on_success", "on_failure" })
                {
                    if (!choice.TryGetProperty(blobName, out var blob) || blob.ValueKind != JsonValueKind.Object) continue;
                    if (blob.TryGetProperty("add_clues", out var added) && added.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var clue in added.EnumerateArray())
                        {
                            var clueId = clue.GetString() ?? "";
                            if (!clueIds.Contains(clueId))
                                throw new InvalidOperationException($"{Path.GetFileName(path)} choice '{choiceId}' adds unknown clue '{clueId}'");
                        }
                    }
                    if (!blob.TryGetProperty("encounter", out var encounter) || encounter.ValueKind != JsonValueKind.Object) continue;
                    foreach (var adversary in encounter.GetProperty("adversary_ids").EnumerateArray())
                    {
                        var adversaryId = adversary.GetString() ?? "";
                        if (!adversaryIds.Contains(adversaryId))
                            throw new InvalidOperationException($"{Path.GetFileName(path)} choice '{choiceId}' references unknown enemy '{adversaryId}'");
                    }
                }
            }
            if (scene.Value.TryGetProperty("ending", out var ending) && ending.ValueKind == JsonValueKind.True)
            {
                if (!scene.Value.TryGetProperty("debrief", out var debrief) || debrief.ValueKind != JsonValueKind.Object)
                    throw new InvalidOperationException($"{Path.GetFileName(path)} ending '{scene.Name}' needs a debrief");
            }
        }
    }

    public static void ValidateAdventureFile(string path, HashSet<string> skills, HashSet<string> enemies, HashSet<string> items)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var adv = doc.RootElement;
        var adventureId = adv.GetProperty("id").GetString() ?? Path.GetFileNameWithoutExtension(path);
        var scenes = adv.GetProperty("scenes");
        var sceneIds = scenes.EnumerateObject().Select(scene => scene.Name).ToHashSet(StringComparer.Ordinal);
        var clues = adv.GetProperty("clues").EnumerateObject().Select(clue => clue.Name).ToHashSet(StringComparer.Ordinal);
        if (adv.TryGetProperty("confrontation", out var confrontation) && confrontation.ValueKind == JsonValueKind.Object
            && confrontation.TryGetProperty("enemy_templates", out var templates) && templates.ValueKind == JsonValueKind.Array)
        {
            foreach (var enemy in templates.EnumerateArray())
            {
                var enemyId = enemy.GetString() ?? "";
                if (!enemies.Contains(enemyId))
                    throw new InvalidOperationException($"{adventureId} confrontation references unknown enemy '{enemyId}'");
            }
        }
        foreach (var scene in scenes.EnumerateObject())
        {
            if (!scene.Value.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException($"{adventureId} scene '{scene.Name}' has no choices list");
            foreach (var choice in choices.EnumerateArray())
            {
                var choiceId = choice.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                if (choice.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.String)
                {
                    var dest = next.GetString() ?? "";
                    if (!sceneIds.Contains(dest) && !AdventureSpecialDestinations.Contains(dest))
                        throw new InvalidOperationException($"{adventureId} choice '{choiceId}' points to unknown destination '{dest}'");
                }
                if (choice.TryGetProperty("skill", out var skill) && skill.ValueKind == JsonValueKind.String)
                {
                    var skillId = skill.GetString() ?? "";
                    if (!skills.Contains(skillId))
                        throw new InvalidOperationException($"{adventureId} choice '{choiceId}' references unknown skill '{skillId}'");
                }
                foreach (var key in new[] { "requires_clue", "gives_clue" })
                {
                    if (choice.TryGetProperty(key, out var clue) && clue.ValueKind == JsonValueKind.String)
                    {
                        var clueId = clue.GetString() ?? "";
                        if (!clues.Contains(clueId))
                            throw new InvalidOperationException($"{adventureId} choice '{choiceId}' references unknown clue '{clueId}'");
                    }
                }
                foreach (var key in new[] { "requires_clue_any_of", "requires_clues", "gives_clues" })
                {
                    if (!choice.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array) continue;
                    foreach (var clue in list.EnumerateArray())
                    {
                        var clueId = clue.GetString() ?? "";
                        if (!clues.Contains(clueId))
                            throw new InvalidOperationException($"{adventureId} choice '{choiceId}' references unknown clue '{clueId}'");
                    }
                }
                if (choice.TryGetProperty("requires_item", out var item) && item.ValueKind == JsonValueKind.String)
                {
                    var itemId = item.GetString() ?? "";
                    if (!items.Contains(itemId))
                        throw new InvalidOperationException($"{adventureId} choice '{choiceId}' references unknown item '{itemId}'");
                }
            }
        }
    }

    static HashSet<string> CampaignClueIds(string dataDir)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in Directory.GetFiles(Path.Combine(dataDir, "cases"), "*.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("clues", out var clues) || clues.ValueKind != JsonValueKind.Object) continue;
            foreach (var clue in clues.EnumerateObject())
                ids.Add(clue.Name);
        }
        var campaignPath = Path.Combine(dataDir, "campaigns", "emberreach_arc.json");
        if (File.Exists(campaignPath))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(campaignPath));
            CollectBonusClues(doc.RootElement, ids);
        }
        return ids;
    }

    static void CollectBonusClues(JsonElement element, HashSet<string> ids)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("bonus_clues", out var clues) && clues.ValueKind == JsonValueKind.Array)
                foreach (var clue in clues.EnumerateArray())
                    if (clue.ValueKind == JsonValueKind.String) ids.Add(clue.GetString()!);
            foreach (var prop in element.EnumerateObject())
                CollectBonusClues(prop.Value, ids);
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                CollectBonusClues(item, ids);
        }
    }

    static HashSet<string> LoadIds(string path, string key)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in doc.RootElement.GetProperty(key).EnumerateArray())
            ids.Add(entry.GetProperty("id").GetString()!);
        return ids;
    }
}
