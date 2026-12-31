using System.Text.Json;

namespace VesperInquest.Core;

/// <summary>Typed reader for <c>data/shell_content.json</c>. GameShell and its
/// controllers take case maps, dialogue, skirmishes, and companions from here.</summary>
public sealed class ShellContent
{
    public JsonElement Root { get; }

    ShellContent(JsonElement root) => Root = root;

    public static ShellContent FromGameData(GameData data) => new(data["shell_content"]);

    public string DefaultLeadName => RequiredString(Root, "default_lead_name", "shell_content.json");

    public string AssignedCompanionId =>
        RequiredString(Root.GetProperty("companions"), "assigned_id", "shell_content.json companions");

    public string MapForCase(string? caseId)
    {
        var maps = Root.GetProperty("maps");
        if (!string.IsNullOrEmpty(caseId)
            && maps.GetProperty("case_maps").TryGetProperty(caseId, out var mapped)
            && mapped.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(mapped.GetString()))
            return mapped.GetString()!;
        return RequiredString(maps, "default_case_map", "shell_content.json maps");
    }

    public string MapForEncounter(string? caseId, CaseEncounter encounter)
    {
        if (!string.IsNullOrEmpty(encounter.MapId)) return encounter.MapId;
        var maps = Root.GetProperty("maps");
        if (!string.IsNullOrEmpty(encounter.ConflictId)
            && maps.GetProperty("conflict_maps").TryGetProperty(encounter.ConflictId, out var mapped)
            && mapped.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(mapped.GetString()))
            return mapped.GetString()!;
        return MapForCase(caseId);
    }

    public string DialogueGreeting(string npc)
    {
        var dialogue = Root.GetProperty("dialogue");
        if (dialogue.GetProperty("greetings").TryGetProperty(npc, out var greeting)
            && greeting.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(greeting.GetString()))
            return greeting.GetString()!;
        var template = RequiredString(dialogue, "default_greeting", "shell_content.json dialogue");
        return template.Replace("{npc}", npc, StringComparison.Ordinal);
    }

    public JsonElement Skirmish(string id)
    {
        if (!Root.GetProperty("skirmishes").TryGetProperty(id, out var skirmish) || skirmish.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"shell_content.json: missing skirmish '{id}'");
        return skirmish;
    }

    public string SkirmishMapId(string id) => RequiredString(Skirmish(id), "map_id", $"shell_content.json skirmish '{id}'");

    public string[] SkirmishEnemyIds(string id)
    {
        var enemies = Skirmish(id).GetProperty("enemy_ids");
        return enemies.EnumerateArray().Select(entry => entry.GetString() ?? "").Where(value => value.Length > 0).ToArray();
    }

    public string SkirmishBriefing(string id) => RequiredString(Skirmish(id), "briefing", $"shell_content.json skirmish '{id}'");

    public string SkirmishStartMessage(string id)
    {
        var skirmish = Skirmish(id);
        if (skirmish.TryGetProperty("start_message", out var message) && message.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(message.GetString()))
            return message.GetString()!;
        return SkirmishBriefing(id);
    }

    public IReadOnlyList<(string Name, int SeedOffset)> SkirmishRecruits(string id)
    {
        var skirmish = Skirmish(id);
        if (!skirmish.TryGetProperty("defaults", out var defaults) || defaults.ValueKind != JsonValueKind.Object
            || !defaults.TryGetProperty("recruits", out var recruits) || recruits.ValueKind != JsonValueKind.Array)
            return [];
        var rows = new List<(string Name, int SeedOffset)>();
        foreach (var recruit in recruits.EnumerateArray())
        {
            rows.Add((
                RequiredString(recruit, "name", $"shell_content.json skirmish '{id}' recruit"),
                recruit.GetProperty("seed_offset").GetInt32()));
        }
        return rows;
    }

    public JsonElement CompanionById(string id)
    {
        foreach (var companion in Root.GetProperty("companions").GetProperty("roster").EnumerateArray())
        {
            if (companion.GetProperty("id").GetString() == id)
                return companion;
        }
        throw new InvalidDataException($"shell_content.json: unknown companion '{id}'");
    }

    public string CompanionName(string id) => RequiredString(CompanionById(id), "name", $"shell_content.json companion '{id}'");

    public int CompanionSeedOffset(string id) => CompanionById(id).GetProperty("seed_offset").GetInt32();

    static string RequiredString(JsonElement obj, string key, string where)
    {
        if (!obj.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"{where}: missing '{key}'");
        return value.GetString()!;
    }
}
