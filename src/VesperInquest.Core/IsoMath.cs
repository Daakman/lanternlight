namespace VesperInquest.Core;

/// <summary>Pure diamond-isometric projection for the 2D tactical board.
/// No Godot dependency: tile (x, y) maps to a screen-space diamond whose
/// centre is TileToScreen, and picking walks the inverse plus a diamond
/// containment test so edge clicks stay on the intended tile.</summary>
public static class IsoMath
{
    public const float DefaultTileWidth = 64f;
    public const float DefaultTileHeight = 32f;

    public readonly record struct Point(float X, float Y);

    public static Point TileToScreen(int tileX, int tileY, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight)
    {
        var halfW = tileWidth * 0.5f;
        var halfH = tileHeight * 0.5f;
        return new Point((tileX - tileY) * halfW, (tileX + tileY) * halfH);
    }

    public static Point[] DiamondCorners(int tileX, int tileY, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight)
    {
        var centre = TileToScreen(tileX, tileY, tileWidth, tileHeight);
        var halfW = tileWidth * 0.5f;
        var halfH = tileHeight * 0.5f;
        return
        [
            new Point(centre.X, centre.Y - halfH),
            new Point(centre.X + halfW, centre.Y),
            new Point(centre.X, centre.Y + halfH),
            new Point(centre.X - halfW, centre.Y),
        ];
    }

    public static bool ContainsDiamond(float screenX, float screenY, int tileX, int tileY, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight)
    {
        var centre = TileToScreen(tileX, tileY, tileWidth, tileHeight);
        var halfW = tileWidth * 0.5f;
        var halfH = tileHeight * 0.5f;
        if (halfW <= 0f || halfH <= 0f) return false;
        var dx = Math.Abs(screenX - centre.X) / halfW;
        var dy = Math.Abs(screenY - centre.Y) / halfH;
        return dx + dy <= 1.0001f;
    }

    public static (float TileX, float TileY) ScreenToFractionalTile(float screenX, float screenY, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight)
    {
        var halfW = tileWidth * 0.5f;
        var halfH = tileHeight * 0.5f;
        var a = screenX / halfW;
        var b = screenY / halfH;
        return ((a + b) * 0.5f, (b - a) * 0.5f);
    }

    public static bool TryScreenToTile(float screenX, float screenY, int width, int height, out int tileX, out int tileY, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight)
    {
        tileX = 0;
        tileY = 0;
        if (width <= 0 || height <= 0) return false;
        var (fx, fy) = ScreenToFractionalTile(screenX, screenY, tileWidth, tileHeight);
        var guessX = (int)MathF.Round(fx);
        var guessY = (int)MathF.Round(fy);
        var bestDist = float.MaxValue;
        var found = false;
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var x = guessX + dx;
                var y = guessY + dy;
                if (x < 0 || y < 0 || x >= width || y >= height) continue;
                if (!ContainsDiamond(screenX, screenY, x, y, tileWidth, tileHeight)) continue;
                var centre = TileToScreen(x, y, tileWidth, tileHeight);
                var dist = (screenX - centre.X) * (screenX - centre.X) + (screenY - centre.Y) * (screenY - centre.Y);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    tileX = x;
                    tileY = y;
                    found = true;
                }
            }
        }
        return found;
    }

    /// <summary>Painter / Y-sort key: higher x+y is closer to the camera.</summary>
    public static int Depth(int tileX, int tileY) => tileX + tileY;

    public static int CompareDepth(int ax, int ay, int bx, int by)
    {
        var depth = Depth(ax, ay).CompareTo(Depth(bx, by));
        if (depth != 0) return depth;
        var x = ax.CompareTo(bx);
        return x != 0 ? x : ay.CompareTo(by);
    }

    public static IEnumerable<(int X, int Y)> DrawOrder(int width, int height)
    {
        var tiles = new List<(int X, int Y)>(Math.Max(0, width) * Math.Max(0, height));
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                tiles.Add((x, y));
        tiles.Sort((a, b) => CompareDepth(a.X, a.Y, b.X, b.Y));
        return tiles;
    }

    public static (float MinX, float MinY, float MaxX, float MaxY) BoardBounds(int width, int height, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight)
    {
        if (width <= 0 || height <= 0)
            return (0f, 0f, 0f, 0f);
        var halfW = tileWidth * 0.5f;
        var halfH = tileHeight * 0.5f;
        var minX = float.MaxValue;
        var minY = float.MaxValue;
        var maxX = float.MinValue;
        var maxY = float.MinValue;
        foreach (var (x, y) in new[] { (0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1) })
        {
            var centre = TileToScreen(x, y, tileWidth, tileHeight);
            minX = Math.Min(minX, centre.X - halfW);
            maxX = Math.Max(maxX, centre.X + halfW);
            minY = Math.Min(minY, centre.Y - halfH);
            maxY = Math.Max(maxY, centre.Y + halfH);
        }
        return (minX, minY, maxX, maxY);
    }

    public static Point ClampCamera(Point camera, float zoom, float viewWidth, float viewHeight, int boardWidth, int boardHeight, float tileWidth = DefaultTileWidth, float tileHeight = DefaultTileHeight, float padding = 48f)
    {
        var bounds = BoardBounds(boardWidth, boardHeight, tileWidth, tileHeight);
        var halfViewW = viewWidth * 0.5f / Math.Max(0.01f, zoom);
        var halfViewH = viewHeight * 0.5f / Math.Max(0.01f, zoom);
        var minCamX = bounds.MinX - padding + halfViewW;
        var maxCamX = bounds.MaxX + padding - halfViewW;
        var minCamY = bounds.MinY - padding + halfViewH;
        var maxCamY = bounds.MaxY + padding - halfViewH;
        var x = minCamX > maxCamX ? (bounds.MinX + bounds.MaxX) * 0.5f : Math.Clamp(camera.X, minCamX, maxCamX);
        var y = minCamY > maxCamY ? (bounds.MinY + bounds.MaxY) * 0.5f : Math.Clamp(camera.Y, minCamY, maxCamY);
        return new Point(x, y);
    }
}
