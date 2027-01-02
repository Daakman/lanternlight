namespace VesperInquest.Core;

/// <summary>One ammo pip in token-local coordinates. X is the left edge,
/// Y is the top edge, and the pip is <see cref="AmmoDisplayLayout.PipWidth"/>
/// by <see cref="AmmoDisplayLayout.PipHeight"/> pixels.</summary>
public readonly record struct AmmoPip(float X, float Y, bool Filled);

/// <summary>
/// Deterministic layout for the ammo display under a unit token. Magazines
/// up to 16 rounds draw as pips wrapped in rows of eight, centred on the
/// token and never wider than 16 px either side of its centre. Larger
/// magazines draw as a proportional bar plus an exact "loaded/capacity"
/// count instead, so a 30-round magazine stays readable without stacking
/// pips down the board.
/// </summary>
public sealed class AmmoDisplay
{
    public required bool UseBarAndCount { get; init; }
    public required IReadOnlyList<AmmoPip> Pips { get; init; }
    public required string CountText { get; init; }
    public required float BarFillRatio { get; init; }
}

public static class AmmoDisplayLayout
{
    public const int MaxPipsPerRow = 8;
    public const int MaxPipRows = 2;
    public const int PipWidth = 3;
    public const int PipPitch = 4;
    public const int PipHeight = 3;
    public const float TopY = 22f;
    public const float RowPitch = 5f;
    public const float BarHalfWidth = 14f;
    public const float BarHeight = 4f;

    public static AmmoDisplay Layout(int ammo, int clip)
    {
        var capacity = Math.Max(0, clip);
        var loaded = Math.Clamp(ammo, 0, capacity);
        if (capacity > MaxPipsPerRow * MaxPipRows)
        {
            return new AmmoDisplay
            {
                UseBarAndCount = true,
                Pips = [],
                CountText = $"{loaded}/{capacity}",
                BarFillRatio = capacity == 0 ? 0f : loaded / (float)capacity,
            };
        }

        var pips = new List<AmmoPip>(capacity);
        var remaining = capacity;
        var index = 0;
        for (var row = 0; remaining > 0 && row < MaxPipRows; row++)
        {
            var inRow = Math.Min(MaxPipsPerRow, remaining);
            // Centre each row: an 8-pip row spans -15.5 to 15.5, inside the
            // 32 px callsign footprint the token already draws.
            var startX = -((inRow - 1) * (float)PipPitch + PipWidth) * 0.5f;
            for (var column = 0; column < inRow; column++)
            {
                pips.Add(new AmmoPip(startX + column * PipPitch, TopY + row * RowPitch, index < loaded));
                index++;
            }
            remaining -= inRow;
        }

        return new AmmoDisplay
        {
            UseBarAndCount = false,
            Pips = pips,
            CountText = "",
            BarFillRatio = 0f,
        };
    }
}
