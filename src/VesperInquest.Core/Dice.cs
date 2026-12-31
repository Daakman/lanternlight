namespace VesperInquest.Core;

/// <summary>Source of randomness. Implementations take an inclusive range,
/// mirroring Python's random.Random.randint(a, b). Tests inject a stub.</summary>
public interface IRng
{
    int RandInt(int minInclusive, int maxInclusive);
}

/// <summary>System.Random-backed RNG. Seedable for demos and parity tests.</summary>
public sealed class RandomRng : IRng
{
    private readonly Random _random;
    public RandomRng(int? seed = null) => _random = seed.HasValue ? new Random(seed.Value) : new Random();
    public int RandInt(int minInclusive, int maxInclusive) => _random.Next(minInclusive, maxInclusive + 1);
}

/// <summary>Outcome of a d100 roll-under test (design/02-mechanics-spec.md).
/// 01 = critical success, 100 (00) = critical failure; a margin of 10+ is
/// dramatic. Ported from prototype/dice.py.</summary>
public sealed record TestResult(
    int Roll,
    int Target,
    bool Success,
    bool CriticalSuccess = false,
    bool CriticalFailure = false,
    bool DramaticSuccess = false,
    bool DramaticFailure = false)
{
    public int Margin => Target - Roll;

    /// <summary>Whole tens by which a successful roll beat the target (0 on failure).</summary>
    public int DegreesOfSuccess => Success ? Math.Max(0, (Target - Roll) / 10) : 0;

    /// <summary>Whole tens by which a failed roll missed the target (0 on success).</summary>
    public int DegreesOfFailure => !Success ? Math.Max(0, (Roll - Target) / 10) : 0;
}

public static class Dice
{
    public static int RollDie(IRng rng, int sides)
    {
        if (sides < 2)
            throw new ArgumentOutOfRangeException(nameof(sides), "die must have at least 2 sides");
        return rng.RandInt(1, sides);
    }

    /// <summary>Percentile roll: tens die 0-9, units die 1-10, giving 1..100.</summary>
    public static int RollD100(IRng rng) => rng.RandInt(0, 9) * 10 + rng.RandInt(1, 10);

    /// <summary>Tens digit of a percentage characteristic: floor((value - 1) / 10).</summary>
    public static int CharacteristicBonus(int value)
    {
        if (value < 1)
            throw new ArgumentOutOfRangeException(nameof(value), "characteristic must be >= 1");
        return (value - 1) / 10;
    }

    public static TestResult ResolveTest(int roll, int target)
    {
        if (roll is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(roll), "roll must be 1..100");
        var criticalSuccess = roll == 1;
        var criticalFailure = roll == 100;
        // 01 always succeeds and 100 always fails, even when the target is
        // <= 0 or >= 100.
        var success = criticalSuccess || (!criticalFailure && roll <= target);
        return new TestResult(
            roll, target, success, criticalSuccess, criticalFailure,
            DramaticSuccess: success && target - roll >= 10,
            DramaticFailure: !success && roll - target >= 10);
    }

    public static TestResult RollTest(IRng rng, int target) => ResolveTest(RollD100(rng), target);

    /// <summary>Roll a damage expression such as <c>1d10+2</c> or <c>2d5</c>.</summary>
    public static int RollDamage(IRng rng, string expression)
    {
        var match = System.Text.RegularExpressions.Regex.Match(expression.Trim(), @"^(\d+)d(\d+)([+-]\d+)?$");
        if (!match.Success)
            throw new FormatException($"bad damage expression: '{expression}'");
        var count = int.Parse(match.Groups[1].Value);
        var sides = int.Parse(match.Groups[2].Value);
        var modifier = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
        var total = 0;
        for (var i = 0; i < count; i++) total += RollDie(rng, sides);
        return total + modifier;
    }
}
