using System.Text.Json;

namespace Lanternfall.Core;

/// <summary>Talent ownership and effect lookup. Starting talents are stored
/// as names; purchased talents are stored as ids. Both match.</summary>
public static class TalentRules
{
    public static string Norm(string value) =>
        value.Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

    public static bool Owns(MemberSnapshot character, JsonElement talent) =>
        OwnedCount(character, talent) > 0;

    public static bool Owns(MemberSnapshot character, GameData data, string talentId)
    {
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            var id = talent.GetProperty("id").GetString() ?? "";
            var name = talent.GetProperty("name").GetString() ?? "";
            if (Norm(id) == Norm(talentId) || Norm(name) == Norm(talentId))
                return Owns(character, talent);
        }
        return character.Talents.Any(entry => Norm(entry) == Norm(talentId));
    }

    public static int OwnedCount(MemberSnapshot character, JsonElement talent)
    {
        var id = talent.GetProperty("id").GetString() ?? "";
        if (character.TalentCounts.GetValueOrDefault(id) > 0)
            return character.TalentCounts[id];
        var names = new HashSet<string>(character.Talents.Select(Norm));
        if (names.Contains(Norm(id)) || names.Contains(Norm(talent.GetProperty("name").GetString() ?? "")))
            return 1;
        return 0;
    }

    public static int EffectInt(MemberSnapshot character, GameData data, string effectKey)
    {
        var total = 0;
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            var count = OwnedCount(character, talent);
            if (count <= 0) continue;
            total += JsonHelpers.IntOr(talent.GetProperty("effects"), effectKey, 0) * count;
        }
        return total;
    }

    public static bool EffectFlag(MemberSnapshot character, GameData data, string effectKey)
    {
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            if (!Owns(character, talent)) continue;
            if (JsonHelpers.BoolOr(talent.GetProperty("effects"), effectKey, false))
                return true;
        }
        return false;
    }

    public static int FellowshipBonus(MemberSnapshot character, GameData data, string characteristic)
    {
        if (!string.Equals(characteristic, "fel", StringComparison.Ordinal))
            return 0;
        return EffectInt(character, data, "fellowship_bonus");
    }

    public static readonly string[] HookedEffectKeys =
    [
        "initiative_bonus", "ranged_called_shot_bonus", "stun_resist_bonus", "max_wounds",
        "skill_bonus", "fellowship_bonus", "reload_actions", "melee_attack_bonus", "extra_dodge",
        "incoming_ranged_penalty", "survive_on_zero_wounds", "fear_test_bonus", "ranged_defence_bonus",
        "reroll_initiative", "shock_insanity_reduction", "corruption_resist_bonus", "ranged_damage_bonus",
        "critical_survive", "rumour_bonus",
    ];

    public static int InitiativeBonus(IEnumerable<string> talents, GameData data)
    {
        var total = 0;
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            var id = talent.GetProperty("id").GetString() ?? "";
            var name = talent.GetProperty("name").GetString() ?? "";
            if (!talents.Any(entry => Norm(entry) == Norm(id) || Norm(entry) == Norm(name)))
                continue;
            total += JsonHelpers.IntOr(talent.GetProperty("effects"), "initiative_bonus", 0);
        }
        return total;
    }

    public static int CombatEffectInt(IEnumerable<string> talents, string effectKey)
    {
        var data = GameData.LoadFromDirectory(TacticalLoopDataDir());
        var total = 0;
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            var id = talent.GetProperty("id").GetString() ?? "";
            var name = talent.GetProperty("name").GetString() ?? "";
            if (!talents.Any(entry => Norm(entry) == Norm(id) || Norm(entry) == Norm(name)))
                continue;
            total += JsonHelpers.IntOr(talent.GetProperty("effects"), effectKey, 0);
        }
        return total;
    }

    public static bool CombatEffectFlag(IEnumerable<string> talents, string effectKey)
    {
        var data = GameData.LoadFromDirectory(TacticalLoopDataDir());
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            var id = talent.GetProperty("id").GetString() ?? "";
            var name = talent.GetProperty("name").GetString() ?? "";
            if (!talents.Any(entry => Norm(entry) == Norm(id) || Norm(entry) == Norm(name)))
                continue;
            if (JsonHelpers.BoolOr(talent.GetProperty("effects"), effectKey, false))
                return true;
        }
        return false;
    }

    static string TacticalLoopDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "talents.json");
            if (File.Exists(candidate))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        return Path.Combine(Directory.GetCurrentDirectory(), "data");
    }

    /// <summary>Apply immediate talent effects that change the snapshot.
    /// Skill bonuses stay on the test path so they are not written twice.</summary>
    public static void ApplyStartingTalentEffects(MemberSnapshot character, GameData data)
    {
        foreach (var talent in data["talents"].GetProperty("talents").EnumerateArray())
        {
            if (!Owns(character, talent)) continue;
            var wounds = JsonHelpers.IntOr(talent.GetProperty("effects"), "max_wounds", 0);
            if (wounds == 0) continue;
            var id = talent.GetProperty("id").GetString() ?? "";
            if (character.TalentCounts.GetValueOrDefault(id) > 0)
                continue;
            character.MaxWounds += wounds;
            character.Wounds += wounds;
        }
    }
}
