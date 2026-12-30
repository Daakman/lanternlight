using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>Shared d100 skill-test target: characteristic, training, gear,
/// talents, prepared downtime, and Heat. Numbers come from data.</summary>
public static class SkillTests
{
    public static bool IsTrained(MemberSnapshot character, string skillId) =>
        character.SkillTiers.GetValueOrDefault(skillId) >= 1 || character.Skills.ContainsKey(skillId);

    public static int UntrainedPenalty(GameData data) =>
        JsonHelpers.IntOr(data["skills"], "untrained_penalty", -20);

    public static int TrainedBonus(GameData data) =>
        JsonHelpers.IntOr(data["skills"], "trained_bonus", 10);

    public static int SkillContribution(MemberSnapshot character, string skillId, GameData data)
    {
        if (string.IsNullOrWhiteSpace(skillId))
            return 0;
        if (!IsTrained(character, skillId))
            return UntrainedPenalty(data);
        var stored = character.Skills.GetValueOrDefault(skillId);
        return stored == 0 ? TrainedBonus(data) : stored;
    }

    public static int GearSkillBonus(MemberSnapshot character, string skillId, GameData data)
    {
        if (string.IsNullOrWhiteSpace(skillId))
            return 0;
        var total = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var itemId in character.EquippedGear.Concat(character.Gear).Concat(character.Inventory))
        {
            if (string.IsNullOrWhiteSpace(itemId) || !seen.Add(itemId))
                continue;
            if (!TryGear(data, itemId, out var gear))
                continue;
            if (!gear.TryGetProperty("skill_bonuses", out var bonuses) || bonuses.ValueKind != JsonValueKind.Object)
                continue;
            if (bonuses.TryGetProperty(skillId, out var bonus) && bonus.ValueKind == JsonValueKind.Number)
                total += bonus.GetInt32();
        }
        return total;
    }

    public static int TalentSkillBonus(MemberSnapshot character, string skillId, GameData data)
    {
        if (string.IsNullOrWhiteSpace(skillId))
            return 0;
        var total = 0;
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            if (!TalentRules.Owns(character, talent))
                continue;
            var effects = talent.GetProperty("effects");
            if (!effects.TryGetProperty("skill_bonus", out var bonuses) || bonuses.ValueKind != JsonValueKind.Object)
                continue;
            if (bonuses.TryGetProperty(skillId, out var bonus) && bonus.ValueKind == JsonValueKind.Number)
            {
                var id = talent.GetProperty("id").GetString() ?? "";
                if (character.TalentCounts.GetValueOrDefault(id) > 0)
                    continue;
                total += bonus.GetInt32();
            }
        }
        return total;
    }

    public static int HeatModifier(int heat, GameData data, bool covert)
    {
        if (!data["investigation"].TryGetProperty("heat_bands", out var bands) || bands.ValueKind != JsonValueKind.Array)
            return 0;
        foreach (var band in bands.EnumerateArray())
        {
            var min = JsonHelpers.IntOr(band, "min", 0);
            var max = JsonHelpers.IntOr(band, "max", 20);
            if (heat < min || heat > max)
                continue;
            return covert
                ? JsonHelpers.IntOr(band, "covert_modifier", 0)
                : JsonHelpers.IntOr(band, "test_modifier", 0);
        }
        return 0;
    }

    public static int Target(
        MemberSnapshot character,
        string characteristic,
        string skillId,
        GameData data,
        int modifier = 0,
        int heat = 0,
        bool covert = false,
        int preparedBonus = 0)
    {
        var characteristicValue = character.Characteristics.GetValueOrDefault(characteristic);
        return characteristicValue
            + SkillContribution(character, skillId, data)
            + GearSkillBonus(character, skillId, data)
            + TalentSkillBonus(character, skillId, data)
            + TalentRules.FellowshipBonus(character, data, characteristic)
            + preparedBonus
            + HeatModifier(heat, data, covert)
            + modifier
            + Conditions.GetConditionTestModifier(character, data);
    }

    static bool TryGear(GameData data, string itemId, out JsonElement gear)
    {
        foreach (var item in data["gear"].GetProperty("gear").EnumerateArray())
        {
            if (item.GetProperty("id").GetString() == itemId)
            {
                gear = item;
                return true;
            }
        }
        gear = default;
        return false;
    }
}
