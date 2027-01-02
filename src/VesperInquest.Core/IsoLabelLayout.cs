namespace VesperInquest.Core;

/// <summary>Axis-aligned screen rect used to keep exit plates off token labels.</summary>
public readonly record struct IsoScreenRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;

    public bool Intersects(IsoScreenRect other) =>
        X < other.Right && Right > other.X && Y < other.Bottom && Bottom > other.Y;
}

/// <summary>Shared exploration label geometry. Godot draws with measured
/// font widths; tests use the same placement with a conservative estimate.</summary>
public static class IsoLabelLayout
{
    public const float CallsignBaseline = -34f;
    public const float NameBaseline = 22f;
    public const int CallsignSize = 10;
    public const int NameSize = 9;
    public const float ExitPlateLift = 58f;
    public const float LabelLineHeight = 14f;
    public const int ExitFontSize = 12;

    public static float EstimateTextWidth(string text, int size) =>
        Math.Max(24f, text.Length * size * 0.62f + 4f);

    public static IsoScreenRect TokenTagRect(IsoRoomActor actor, string text, int size, float baseline, float textWidth)
    {
        var centre = IsoMath.TileToScreen(actor.X, actor.Y);
        var width = Math.Max(24f, textWidth);
        var height = size + 4f;
        return new IsoScreenRect(centre.X - width * 0.5f, centre.Y + baseline - size, width, height);
    }

    public static IReadOnlyList<IsoScreenRect> TokenLabelRects(IsoRoomActor actor, Func<string, int, float>? measure = null)
    {
        measure ??= EstimateTextWidth;
        var tag = string.IsNullOrEmpty(actor.Callsign) ? actor.Name : actor.Callsign;
        return
        [
            TokenTagRect(actor, tag, CallsignSize, CallsignBaseline, measure(tag, CallsignSize)),
            TokenTagRect(actor, actor.Name, NameSize, NameBaseline, measure(actor.Name, NameSize)),
        ];
    }

    /// <summary>Token body, from the head at -28 to the footing at +10.</summary>
    public static IsoScreenRect TokenBodyRect(IsoRoomActor actor)
    {
        var centre = IsoMath.TileToScreen(actor.X, actor.Y);
        return new IsoScreenRect(centre.X - 18f, centre.Y - 28f, 36f, 38f);
    }

    public static IReadOnlyList<IsoScreenRect> TokenAvoidRects(IsoRoomActor actor, Func<string, int, float>? measure = null) =>
        [TokenBodyRect(actor), .. TokenLabelRects(actor, measure)];

    public static IsoScreenRect PlaceExitPlate(
        int tileX, int tileY, float plateWidth, float plateHeight,
        int boardWidth, int boardHeight, IReadOnlyList<IsoScreenRect> avoid)
    {
        var centre = IsoMath.TileToScreen(tileX, tileY);
        var bounds = IsoMath.BoardBounds(boardWidth, boardHeight);
        var candidates = new List<IsoScreenRect>
        {
            PlateAt(centre.X, centre.Y - ExitPlateLift - plateHeight, plateWidth, plateHeight, bounds),
            PlateAt(centre.X, centre.Y + 18f, plateWidth, plateHeight, bounds),
            PlateAt(centre.X - plateWidth - 8f, centre.Y - plateHeight * 0.5f, plateWidth, plateHeight, bounds),
            PlateAt(centre.X + 8f, centre.Y - plateHeight * 0.5f, plateWidth, plateHeight, bounds),
        };
        foreach (var candidate in candidates)
        {
            if (avoid.All(label => !candidate.Intersects(label)))
                return candidate;
        }
        foreach (var blocker in avoid.Where(label => label.Width > 0f && label.Height > 0f))
        {
            var lifted = PlateAt(centre.X, blocker.Y - plateHeight - 6f, plateWidth, plateHeight, bounds);
            if (avoid.All(label => !lifted.Intersects(label)))
                return lifted;
            var left = PlateAt(blocker.X - plateWidth * 0.5f - 6f, centre.Y - plateHeight * 0.5f, plateWidth, plateHeight, bounds);
            if (avoid.All(label => !left.Intersects(label)))
                return left;
            var right = PlateAt(blocker.Right + plateWidth * 0.5f + 6f, centre.Y - plateHeight * 0.5f, plateWidth, plateHeight, bounds);
            if (avoid.All(label => !right.Intersects(label)))
                return right;
        }
        // Last resort before giving up on a clear plate: sweep a grid of
        // offsets around the tile centre, preferring upward (into the
        // room interior, away from the front-wall band) and then
        // downward. PlateAt clamps every candidate inside the board, so
        // a hit here is both unobstructed and unclipped. Only when the
        // whole sweep is blocked do we fall back to the lifted plate.
        var baseTop = centre.Y - plateHeight * 0.5f;
        var step = plateHeight + 8f;
        for (var ring = 1; ring <= 8; ring++)
        {
            foreach (var dy in new[] { -step * ring, step * ring })
            foreach (var dx in new[] { 0f, -plateWidth - 8f, plateWidth + 8f, -plateWidth * 0.5f, plateWidth * 0.5f })
            {
                var scanned = PlateAt(centre.X + dx, baseTop + dy, plateWidth, plateHeight, bounds);
                if (avoid.All(label => !scanned.Intersects(label)))
                    return scanned;
            }
        }
        return candidates[0];
    }

    /// <summary>Greedy word wrap against a measured width, hard-breaking a
    /// single word that is wider than the cap.</summary>
    public static List<string> WrapLabel(string text, float maxWidth, Func<string, float> measure)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = string.IsNullOrEmpty(current) ? word : current + " " + word;
            if (measure(candidate) <= maxWidth)
            {
                current = candidate;
                continue;
            }
            if (!string.IsNullOrEmpty(current))
            {
                lines.Add(current);
                current = "";
            }
            if (measure(word) <= maxWidth)
            {
                current = word;
                continue;
            }
            var chunk = "";
            foreach (var ch in word)
            {
                var next = chunk + ch;
                if (chunk.Length > 0 && measure(next) > maxWidth)
                {
                    lines.Add(chunk);
                    chunk = ch.ToString();
                }
                else
                {
                    chunk = next;
                }
            }
            current = chunk;
        }
        if (current.Length > 0) lines.Add(current);
        return lines.Count == 0 ? [text] : lines;
    }

    static IsoScreenRect PlateAt(
        float centreX, float top, float plateWidth, float plateHeight,
        (float MinX, float MinY, float MaxX, float MaxY) bounds)
    {
        var left = Math.Clamp(
            centreX - plateWidth * 0.5f,
            bounds.MinX + 2f,
            Math.Max(bounds.MinX + 2f, bounds.MaxX - plateWidth - 2f));
        var clampedTop = Math.Clamp(
            top,
            bounds.MinY + 2f,
            Math.Max(bounds.MinY + 2f, bounds.MaxY - plateHeight - 2f));
        return new IsoScreenRect(left, clampedTop, plateWidth, plateHeight);
    }
}
