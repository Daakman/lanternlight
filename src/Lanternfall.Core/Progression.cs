namespace Lanternfall.Core;

/// <summary>XP advances, fate points, and corruption/insanity meters.
/// Ported from prototype/progression.py.</summary>
public static class Progression
{
    private static readonly int[] Thresholds = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100];
    public static IReadOnlyList<int> CorruptionThresholds => Thresholds;
    public static IReadOnlyList<int> InsanityThresholds => Thresholds;

    private static int? NextThreshold(GameData data, int advanceCount)
    {
        var thresholds = data["careers"].GetProperty("advance_thresholds_xp");
        return advanceCount < thresholds.GetArrayLength() ? thresholds[advanceCount].GetInt32() : null;
    }

    public static bool AdvanceCharacteristic(GameData data, Character character, string characteristicId)
    {
        var count = character.CharacteristicAdvances.GetValueOrDefault(characteristicId);
        var cost = NextThreshold(data, count);
        if (cost is null || character.Xp < cost.Value)
            return false;
        character.Xp -= cost.Value;
        character.Characteristics[characteristicId] += 10;
        character.CharacteristicAdvances[characteristicId] = count + 1;
        return true;
    }

    public static bool AdvanceSkill(GameData data, Character character, string skillId)
    {
        _ = GameData.ById(data["skills"].GetProperty("skills"), skillId, "skill"); // validates the id
        var count = character.SkillAdvances.GetValueOrDefault(skillId);
        var cost = NextThreshold(data, count);
        if (cost is null || character.Xp < cost.Value)
            return false;
        character.Xp -= cost.Value;
        character.Skills[skillId] = character.Skills.GetValueOrDefault(skillId) + 10;
        character.SkillAdvances[skillId] = count + 1;
        return true;
    }

    public static void AwardXp(Character character, int amount)
    {
        if (amount < 0)
            throw new ArgumentOutOfRangeException(nameof(amount), "xp award must be >= 0");
        character.Xp += amount;
    }

    public static bool SpendFate(Character character)
    {
        if (character.FatePoints <= 0)
            return false;
        character.FatePoints--;
        return true;
    }

    /// <summary>Raises a 0-100 meter (capped) and returns the thresholds crossed.</summary>
    private static List<int> ApplyMeter(Func<int> get, Action<int> set, int amount)
    {
        if (amount < 0)
            throw new ArgumentOutOfRangeException(nameof(amount), "meter gain must be >= 0");
        var oldValue = get();
        var newValue = Math.Min(100, oldValue + amount);
        set(newValue);
        return Thresholds.Where(t => oldValue < t && t <= newValue).ToList();
    }

    /// <summary>Returns thresholds crossed (each triggers a consequence in Phase 2+).</summary>
    public static List<int> GainCorruption(Character character, int amount)
        => ApplyMeter(() => character.Corruption, v => character.Corruption = v, amount);

    public static List<int> GainInsanity(Character character, int amount)
        => ApplyMeter(() => character.Insanity, v => character.Insanity = v, amount);
}
