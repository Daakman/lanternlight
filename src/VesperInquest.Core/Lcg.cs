namespace VesperInquest.Core;

/// <summary>Shared 32-bit LCG, FNV-1a, and high-bit inclusive range mapping.</summary>
public static class Lcg
{
    public const uint Multiplier = 1664525;
    public const uint Increment = 1013904223;
    public const uint FnvOffset = 2166136261;
    public const uint FnvPrime = 16777619;

    public static uint LcgNext(uint state) => Multiplier * state + Increment;

    public static uint Fnv1a32(string text)
    {
        var value = FnvOffset;
        foreach (var ch in text)
        {
            value ^= ch;
            value *= FnvPrime;
        }
        return value;
    }

    public static int RangeInclusive(uint state, int minInclusive, int maxInclusive)
    {
        var span = (uint)(maxInclusive - minInclusive + 1);
        return minInclusive + (int)(((ulong)state * span) >> 32);
    }
}
