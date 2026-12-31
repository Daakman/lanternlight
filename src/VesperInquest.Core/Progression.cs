using System.Text.Json;

namespace VesperInquest.Core;

/// <summary>Result of a can-buy check. Ported from prototype/progression.py.</summary>
public sealed record AdvanceCheck(
    bool Ok,
    string Reason,
    int? Cost = null,
    string? Aptitude = null,
    string? Tier = null,
    int? Bonus = null,
    int? NextTier = null,
    string? TierName = null,
    string? Talent = null,
    bool? Repeatable = null);

/// <summary>Rank number and career-specific title for a lifetime XP total.</summary>
public sealed record CareerRankInfo(int Rank, string Title, int XpMin, int? XpMax, int XpTotal);

/// <summary>XP advances, career ranks, talents, fate points, and corruption/insanity meters.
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

    private static string Norm(string value) =>
        new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    private static int InferSkillTier(int bonus, bool present)
    {
        if (bonus >= 20) return 3;
        if (bonus >= 10) return 2;
        if (present || bonus > 0) return 1;
        return 0;
    }

    private static void SyncXpBooks(MemberSnapshot character)
    {
        var xp = character.Xp;
        var spent = character.XpSpent;
        var total = character.XpTotal;
        if (total < xp + spent)
            total = xp + spent;
        var available = Math.Max(0, total - spent);
        if (xp > available)
        {
            total = xp + spent;
            available = xp;
        }
        character.XpTotal = total;
        character.XpSpent = spent;
        character.Xp = available;
    }

    private static JsonElement Scheme(GameData data, string careerId) =>
        data["progression"].GetProperty("career_schemes").GetProperty(careerId);

    private static List<string> Unlocked(JsonElement scheme, int rank, string key)
    {
        var unlocked = new List<string>();
        var seen = new HashSet<string>();
        var ranks = scheme.GetProperty("ranks");
        for (var r = 1; r <= rank; r++)
            foreach (var item in JsonHelpers.StringList(ranks.GetProperty(r.ToString()), key))
                if (seen.Add(item))
                    unlocked.Add(item);
        return unlocked;
    }

    private static string Aptitude(JsonElement scheme, string charId)
    {
        if (JsonHelpers.StringList(scheme, "primary_characteristics").Contains(charId))
            return "primary";
        if (JsonHelpers.StringList(scheme, "secondary_characteristics").Contains(charId))
            return "secondary";
        return "unaligned";
    }

    private static Dictionary<string, JsonElement> TalentLookup(GameData data)
    {
        var lookup = new Dictionary<string, JsonElement>();
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            lookup[Norm(talent.GetProperty("id").GetString()!)] = talent;
            lookup[Norm(talent.GetProperty("name").GetString()!)] = talent;
        }
        return lookup;
    }

    private static JsonElement? FindTalent(GameData data, string talentId)
    {
        var lookup = TalentLookup(data);
        return lookup.TryGetValue(Norm(talentId), out var talent) ? talent : null;
    }

    private static int OwnedTalentCount(MemberSnapshot character, JsonElement talent)
    {
        var id = talent.GetProperty("id").GetString()!;
        if (character.TalentCounts.TryGetValue(id, out var count) && count > 0)
            return count;
        var names = new HashSet<string>(character.Talents.Select(Norm));
        if (names.Contains(Norm(id)) || names.Contains(Norm(talent.GetProperty("name").GetString()!)))
            return 1;
        return 0;
    }

    private static bool HasSkill(MemberSnapshot character, string skillId) =>
        character.SkillTiers.GetValueOrDefault(skillId) >= 1 || character.Skills.ContainsKey(skillId);

    public static void EnsureProgressionState(MemberSnapshot character, GameData? data = null)
    {
        SyncXpBooks(character);
        foreach (var (skillId, bonus) in character.Skills)
            character.SkillTiers.TryAdd(skillId, InferSkillTier(bonus, true));
        if (data is not null)
        {
            var lookup = TalentLookup(data);
            foreach (var entry in character.Talents)
            {
                var key = lookup.TryGetValue(Norm(entry), out var talent)
                    ? talent.GetProperty("id").GetString()!
                    : entry;
                character.TalentCounts.TryAdd(key, 1);
            }
        }
        else
        {
            foreach (var entry in character.Talents)
                character.TalentCounts.TryAdd(entry, 1);
        }
        var rankInfo = GetCareerRank(character.XpTotal, character.CareerId, data);
        character.CareerRank = rankInfo.Rank;
        character.CareerRankTitle = rankInfo.Title;
    }

    public static CareerRankInfo GetCareerRank(int xpTotal, string? careerId = null, GameData? data = null)
    {
        if (xpTotal < 0)
            throw new ArgumentOutOfRangeException(nameof(xpTotal), "xp_total must be >= 0");
        var rank = 1;
        var xpMin = 0;
        int? xpMax = 499;
        if (data is not null)
        {
            foreach (var band in data["progression"].GetProperty("career_ranks").EnumerateArray())
            {
                var bandRank = band.GetProperty("rank").GetInt32();
                var bandMin = band.GetProperty("xp_min").GetInt32();
                int? bandMax = band.GetProperty("xp_max").ValueKind == JsonValueKind.Null
                    ? null : band.GetProperty("xp_max").GetInt32();
                if (xpTotal >= bandMin && (bandMax is null || xpTotal <= bandMax))
                {
                    rank = bandRank; xpMin = bandMin; xpMax = bandMax;
                    break;
                }
            }
        }
        else
        {
            (int Rank, int Min, int? Max)[] fallback =
            [
                (1, 0, 499), (2, 500, 999), (3, 1000, 1999), (4, 2000, 2999),
                (5, 3000, 5999), (6, 6000, 7999), (7, 8000, 9999), (8, 10000, null),
            ];
            foreach (var band in fallback)
                if (xpTotal >= band.Min && (band.Max is null || xpTotal <= band.Max))
                {
                    rank = band.Rank; xpMin = band.Min; xpMax = band.Max;
                    break;
                }
        }
        var title = $"Rank {rank}";
        if (careerId is not null && data is not null
            && data["progression"].GetProperty("rank_titles").TryGetProperty(careerId, out var titles))
            title = titles[rank - 1].GetString()!;
        return new CareerRankInfo(rank, title, xpMin, xpMax, xpTotal);
    }

    public static bool AdvanceCharacteristic(GameData data, MemberSnapshot character, string characteristicId)
    {
        EnsureProgressionState(character, data);
        var count = character.CharacteristicAdvances.GetValueOrDefault(characteristicId);
        var cost = NextThreshold(data, count);
        if (cost is null || character.Xp < cost.Value)
            return false;
        character.Xp -= cost.Value;
        character.XpSpent += cost.Value;
        character.Characteristics[characteristicId] += 10;
        character.CharacteristicAdvances[characteristicId] = count + 1;
        return true;
    }

    public static bool AdvanceSkill(GameData data, MemberSnapshot character, string skillId)
    {
        _ = GameData.ById(data["skills"].GetProperty("skills"), skillId, "skill");
        EnsureProgressionState(character, data);
        var count = character.SkillAdvances.GetValueOrDefault(skillId);
        var cost = NextThreshold(data, count);
        if (cost is null || character.Xp < cost.Value)
            return false;
        character.Xp -= cost.Value;
        character.XpSpent += cost.Value;
        character.Skills[skillId] = character.Skills.GetValueOrDefault(skillId) + 10;
        character.SkillAdvances[skillId] = count + 1;
        character.SkillTiers[skillId] = InferSkillTier(character.Skills[skillId], true);
        return true;
    }

    public static void AwardXp(MemberSnapshot character, int amount, GameData? data = null)
    {
        if (amount < 0)
            throw new ArgumentOutOfRangeException(nameof(amount), "xp award must be >= 0");
        EnsureProgressionState(character, data);
        character.XpTotal += amount;
        character.Xp = character.XpTotal - character.XpSpent;
        var rankInfo = GetCareerRank(character.XpTotal, character.CareerId, data);
        character.CareerRank = rankInfo.Rank;
        character.CareerRankTitle = rankInfo.Title;
    }

    public static AdvanceCheck CanBuyCharacteristicAdvance(MemberSnapshot character, string charId, GameData data)
    {
        EnsureProgressionState(character, data);
        var known = data["characteristics"].GetProperty("characteristics").EnumerateArray()
            .Any(c => c.GetProperty("id").GetString() == charId);
        if (!known)
            return new AdvanceCheck(false, $"unknown characteristic: {charId}");
        var scheme = Scheme(data, character.CareerId);
        var unlocked = Unlocked(scheme, character.CareerRank, "characteristics");
        if (!unlocked.Contains(charId))
            return new AdvanceCheck(false, $"{charId} is not unlocked at rank {character.CareerRank}");
        var cfg = data["progression"].GetProperty("characteristic_advance");
        var count = character.CharacteristicAdvances.GetValueOrDefault(charId);
        var max = cfg.GetProperty("max_advances").GetInt32();
        if (count >= max)
            return new AdvanceCheck(false, $"{charId} already has the maximum {max} advances");
        var aptitude = Aptitude(scheme, charId);
        var cost = cfg.GetProperty("costs").GetProperty(aptitude)[count].GetInt32();
        var tier = cfg.GetProperty("tiers")[count].GetProperty("id").GetString();
        if (character.XpAvailable < cost)
            return new AdvanceCheck(false, "insufficient XP", cost, aptitude, tier);
        return new AdvanceCheck(true, "", cost, aptitude, tier, cfg.GetProperty("bonus_per_advance").GetInt32());
    }

    public static bool BuyCharacteristicAdvance(MemberSnapshot character, string charId, GameData data)
    {
        var check = CanBuyCharacteristicAdvance(character, charId, data);
        if (!check.Ok) return false;
        character.XpSpent += check.Cost!.Value;
        character.Xp = character.XpTotal - character.XpSpent;
        character.Characteristics[charId] += data["progression"].GetProperty("characteristic_advance")
            .GetProperty("bonus_per_advance").GetInt32();
        character.CharacteristicAdvances[charId] = character.CharacteristicAdvances.GetValueOrDefault(charId) + 1;
        return true;
    }

    public static AdvanceCheck CanBuySkillAdvance(MemberSnapshot character, string skillId, GameData data, int? tier = null)
    {
        EnsureProgressionState(character, data);
        try { _ = GameData.ById(data["skills"].GetProperty("skills"), skillId, "skill"); }
        catch (KeyNotFoundException) { return new AdvanceCheck(false, $"unknown skill: {skillId}"); }
        var scheme = Scheme(data, character.CareerId);
        var unlocked = Unlocked(scheme, character.CareerRank, "skills");
        if (!unlocked.Contains(skillId))
            return new AdvanceCheck(false, $"{skillId} is not unlocked at rank {character.CareerRank}");
        var current = character.SkillTiers.GetValueOrDefault(skillId);
        var maxTier = data["progression"].GetProperty("skill_training").GetProperty("max_tier").GetInt32();
        var nextTier = current + 1;
        if (current >= maxTier)
            return new AdvanceCheck(false, $"{skillId} is already at +20");
        if (tier is not null && tier != nextTier)
            return new AdvanceCheck(false, "must buy skill tiers in order (Trained, then +10, then +20)");
        var cost = data["progression"].GetProperty("skill_training").GetProperty("costs")
            .GetProperty("career")[nextTier - 1].GetInt32();
        var tierInfo = data["progression"].GetProperty("skill_training").GetProperty("tiers")[nextTier - 1];
        var tierName = tierInfo.GetProperty("name").GetString();
        var bonus = tierInfo.GetProperty("bonus").GetInt32();
        if (character.XpAvailable < cost)
            return new AdvanceCheck(false, "insufficient XP", cost, NextTier: nextTier, TierName: tierName);
        return new AdvanceCheck(true, "", cost, NextTier: nextTier, TierName: tierName, Bonus: bonus);
    }

    public static bool BuySkillAdvance(MemberSnapshot character, string skillId, GameData data, int? tier = null)
    {
        var check = CanBuySkillAdvance(character, skillId, data, tier);
        if (!check.Ok) return false;
        character.XpSpent += check.Cost!.Value;
        character.Xp = character.XpTotal - character.XpSpent;
        var nextTier = check.NextTier!.Value;
        character.SkillTiers[skillId] = nextTier;
        if (nextTier == 1)
            character.Skills.TryAdd(skillId, 0);
        else
            character.Skills[skillId] = character.Skills.GetValueOrDefault(skillId) + 10;
        character.SkillAdvances[skillId] = nextTier;
        return true;
    }

    private static string? MissingTalentPrereq(MemberSnapshot character, JsonElement talent, GameData data)
    {
        var prereq = talent.GetProperty("prerequisites");
        var minRank = JsonHelpers.IntOr(prereq, "min_rank", 0);
        if (minRank > 0 && character.CareerRank < minRank)
            return $"requires rank {minRank}";
        foreach (var (cid, minimum) in JsonHelpers.IntMap(prereq, "characteristics"))
            if (character.Characteristics.GetValueOrDefault(cid) < minimum)
                return $"requires {cid} {minimum}";
        foreach (var skillId in JsonHelpers.StringList(prereq, "skills"))
            if (!HasSkill(character, skillId))
                return $"requires skill {skillId}";
        foreach (var req in JsonHelpers.StringList(prereq, "talents"))
        {
            var needed = FindTalent(data, req);
            if (needed is null || OwnedTalentCount(character, needed.Value) < 1)
                return $"requires talent {req}";
        }
        return null;
    }

    public static AdvanceCheck CanBuyTalent(MemberSnapshot character, string talentId, GameData data)
    {
        EnsureProgressionState(character, data);
        var talent = FindTalent(data, talentId);
        if (talent is null)
            return new AdvanceCheck(false, $"unknown talent: {talentId}");
        var id = talent.Value.GetProperty("id").GetString()!;
        var scheme = Scheme(data, character.CareerId);
        var unlocked = Unlocked(scheme, character.CareerRank, "talents");
        if (!unlocked.Contains(id))
            return new AdvanceCheck(false, $"{id} is not unlocked at rank {character.CareerRank}");
        var owned = OwnedTalentCount(character, talent.Value);
        var repeatable = talent.Value.GetProperty("repeatable").GetBoolean();
        if (owned > 0 && !repeatable)
            return new AdvanceCheck(false, $"{id} is already owned");
        if (repeatable && talent.Value.TryGetProperty("max_ranks", out var maxRanks)
            && owned >= maxRanks.GetInt32())
            return new AdvanceCheck(false, $"{id} already at max ranks ({maxRanks.GetInt32()})");
        var cost = talent.Value.GetProperty("xp_cost").GetInt32();
        var missing = MissingTalentPrereq(character, talent.Value, data);
        if (missing is not null)
            return new AdvanceCheck(false, missing, cost);
        if (character.XpAvailable < cost)
            return new AdvanceCheck(false, "insufficient XP", cost);
        return new AdvanceCheck(true, "", cost, Talent: id, Repeatable: repeatable);
    }

    private static void ApplyTalentEffects(MemberSnapshot character, JsonElement talent)
    {
        var effects = talent.GetProperty("effects");
        var wounds = JsonHelpers.IntOr(effects, "max_wounds", 0);
        if (wounds != 0)
        {
            character.MaxWounds += wounds;
            character.Wounds += wounds;
        }
        foreach (var (skillId, bonus) in JsonHelpers.IntMap(effects, "skill_bonus"))
        {
            character.Skills[skillId] = character.Skills.GetValueOrDefault(skillId) + bonus;
            character.SkillTiers[skillId] = Math.Max(character.SkillTiers.GetValueOrDefault(skillId),
                InferSkillTier(character.Skills[skillId], true));
        }
    }

    public static bool BuyTalent(MemberSnapshot character, string talentId, GameData data)
    {
        var check = CanBuyTalent(character, talentId, data);
        if (!check.Ok) return false;
        var talent = FindTalent(data, talentId)!.Value;
        var id = talent.GetProperty("id").GetString()!;
        var name = talent.GetProperty("name").GetString()!;
        character.XpSpent += talent.GetProperty("xp_cost").GetInt32();
        character.Xp = character.XpTotal - character.XpSpent;
        character.TalentCounts[id] = OwnedTalentCount(character, talent) + 1;
        if (!character.Talents.Contains(id) && !character.Talents.Contains(name))
            character.Talents.Add(id);
        ApplyTalentEffects(character, talent);
        return true;
    }

    public static Dictionary<string, object> ListAvailableAdvances(MemberSnapshot character, GameData data)
    {
        EnsureProgressionState(character, data);
        var scheme = Scheme(data, character.CareerId);
        var characteristics = new List<Dictionary<string, object?>>();
        foreach (var charId in Unlocked(scheme, character.CareerRank, "characteristics"))
        {
            var check = CanBuyCharacteristicAdvance(character, charId, data);
            characteristics.Add(new Dictionary<string, object?>
            {
                ["id"] = charId,
                ["advances"] = character.CharacteristicAdvances.GetValueOrDefault(charId),
                ["aptitude"] = Aptitude(scheme, charId),
                ["cost"] = check.Cost,
                ["tier"] = check.Tier,
                ["eligible"] = check.Ok,
                ["reason"] = check.Reason,
            });
        }
        var skills = new List<Dictionary<string, object?>>();
        foreach (var skillId in Unlocked(scheme, character.CareerRank, "skills"))
        {
            var check = CanBuySkillAdvance(character, skillId, data);
            skills.Add(new Dictionary<string, object?>
            {
                ["id"] = skillId,
                ["tier"] = character.SkillTiers.GetValueOrDefault(skillId),
                ["next_tier"] = check.NextTier,
                ["next_tier_name"] = check.TierName,
                ["cost"] = check.Cost,
                ["eligible"] = check.Ok,
                ["reason"] = check.Reason,
            });
        }
        var talents = new List<Dictionary<string, object?>>();
        foreach (var talentId in Unlocked(scheme, character.CareerRank, "talents"))
        {
            var talent = FindTalent(data, talentId)!.Value;
            var check = CanBuyTalent(character, talentId, data);
            talents.Add(new Dictionary<string, object?>
            {
                ["id"] = talentId,
                ["name"] = talent.GetProperty("name").GetString(),
                ["cost"] = talent.GetProperty("xp_cost").GetInt32(),
                ["owned"] = OwnedTalentCount(character, talent),
                ["repeatable"] = talent.GetProperty("repeatable").GetBoolean(),
                ["eligible"] = check.Ok,
                ["reason"] = check.Reason,
            });
        }
        return new Dictionary<string, object>
        {
            ["career_id"] = character.CareerId,
            ["career_rank"] = character.CareerRank,
            ["career_rank_title"] = character.CareerRankTitle,
            ["xp_total"] = character.XpTotal,
            ["xp_spent"] = character.XpSpent,
            ["xp_available"] = character.XpAvailable,
            ["characteristics"] = characteristics,
            ["skills"] = skills,
            ["talents"] = talents,
        };
    }

    public static bool SpendFate(MemberSnapshot character)
    {
        if (character.SparksCurrent <= 0)
            return false;
        character.SparksCurrent--;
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
    public static List<int> GainCorruption(MemberSnapshot character, int amount)
        => ApplyMeter(() => character.Corruption, v => character.Corruption = v, amount);

    public static List<int> GainInsanity(MemberSnapshot character, int amount)
        => ApplyMeter(() => character.Fracture, v => character.Fracture = v, amount);
}
