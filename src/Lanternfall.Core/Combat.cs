using System.Text.RegularExpressions;

namespace Lanternfall.Core;

/// <summary>Turn-based tactical combat resolution (Phase 1: single-target,
/// no grid yet). Flow: initiative -&gt; hit test (WS/BS) -&gt; optional dodge
/// (Agility, Hard) -&gt; damage roll -&gt; Toughness bonus -&gt; armour vs
/// penetration -&gt; wounds. Grid, movement, range bands and cover become
/// modifiers passed in as <c>modifiers</c>; the resolution does not change.
/// Ported from prototype/combat.py.</summary>
public static partial class Combat
{
    private static readonly Regex DamagePattern = new("^(\\d+)d(\\d+)([+-]\\d+)?$", RegexOptions.Compiled);

    public static int RollDamage(IRng rng, string expression)
    {
        var m = DamagePattern.Match(expression.Trim());
        if (!m.Success)
            throw new FormatException($"bad damage expression: '{expression}'");
        var count = int.Parse(m.Groups[1].Value);
        var sides = int.Parse(m.Groups[2].Value);
        var modifier = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        return Enumerable.Range(0, count).Sum(_ => Dice.RollDie(rng, sides)) + modifier;
    }

    public static int Initiative(IRng rng, Character character)
        => Dice.CharacteristicBonus(character.Characteristics["agil"]) * 10 + Dice.RollDie(rng, 10);

    public static List<Character> ResolveInitiative(IRng rng, IEnumerable<Character> combatants)
        => combatants.OrderByDescending(c => Initiative(rng, c)).ToList(); // stable: ties keep input order

    public static AttackResult Attack(GameData data, IRng rng, Character attacker, Character defender,
        string weaponId, int modifiers = 0, bool defenderDodges = false, int defenderModifier = 0, bool defenderBraced = false)
    {
        var weapon = GameData.ById(data["weapons"].GetProperty("weapons"), weaponId, "weapon");
        var charId = weapon.GetProperty("type").GetString() == "melee" ? "ws" : "bs";
        var target = attacker.Characteristics[charId] - data.DifficultyPenalty("normal") + modifiers + defenderModifier;
        var result = Dice.ResolveTest(Dice.RollD100(rng), target);
        if (!result.Success)
            return new AttackResult(Hit: false, TestRoll: result.Roll, TestTarget: target);

        if (defenderDodges)
        {
            var dodgeTarget = defender.Characteristics["agil"] - data.DifficultyPenalty("hard");
            if (Dice.RollD100(rng) <= dodgeTarget) // plain comparison, as in the Python original
                return new AttackResult(Hit: false, Dodged: true, TestRoll: result.Roll, TestTarget: target);
        }

        var raw = RollDamage(rng, weapon.GetProperty("damage").GetString()!);
        if (weapon.GetProperty("type").GetString() == "melee")
            raw += Dice.CharacteristicBonus(attacker.Characteristics["str"]);
        raw -= Dice.CharacteristicBonus(defender.Characteristics["tgh"]);
        var armourRating = defender.ArmourRating;
        var penetration = weapon.GetProperty("penetration").GetInt32();
        if (penetration < armourRating)
            raw -= armourRating - penetration;

        var damage = Math.Max(0, raw);
        if (defenderBraced && damage > 0)
            damage = Math.Max(0, damage / 2); // braced: absorb half, rounded down
        var outcome = defender.TakeDamage(damage);
        return new AttackResult(Hit: true, DamageRoll: raw, DamageDealt: damage,
            WoundsLost: outcome.WoundsLost, CriticalGained: outcome.CriticalGained,
            TestRoll: result.Roll, TestTarget: target);
    }

    public static Character MakeEnemy(GameData data, IRng rng, string name, string templateId)
    {
        var template = GameData.ById(data["enemies"].GetProperty("enemies"), templateId, "enemy template");
        var chars = JsonHelpers.IntMap(template, "characteristics");
        var maxWounds = Character.StartingWounds(data, rng, chars["tgh"], JsonHelpers.IntOr(template, "wounds_modifier", 0));
        return new Character
        {
            Name = name, HomeworldId = "n/a", CareerId = templateId,
            Characteristics = chars, Skills = [],
            Gear = JsonHelpers.StringList(template, "gear"),
            MaxWounds = maxWounds, Wounds = maxWounds,
            MaxCriticalDamage = data["combat"].GetProperty("critical_damage").GetProperty("max").GetInt32(),
            FatePoints = 0, ArmourRating = JsonHelpers.IntOr(template, "armour_rating", 0),
        };
    }
}

public sealed record AttackResult(
    bool Hit,
    bool Dodged = false,
    int DamageRoll = 0,   // raw roll before Toughness/armour/braced adjustments
    int DamageDealt = 0,
    int WoundsLost = 0,
    int CriticalGained = 0, // Phase 1.1: overkill spilled into crit pool
    int TestRoll = 0,
    int TestTarget = 0);
