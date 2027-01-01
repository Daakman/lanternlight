using Godot;
using VesperInquest.Core;

/// <summary>Isometric unit token: silhouette, active-turn ring, wounds,
/// ammo pips, callsign, and a downed pose.</summary>
public partial class UnitToken2D : Node2D
{
    public string UnitId { get; private set; } = "";
    public int TileX { get; private set; }
    public int TileY { get; private set; }

    IsoBoardTile _tile = new();
    bool _attackable;

    public void Bind(IsoBoardTile tile)
    {
        _tile = tile;
        UnitId = tile.UnitId ?? "";
        TileX = tile.X;
        TileY = tile.Y;
        _attackable = tile.Attackable;
        var centre = IsoMath.TileToScreen(tile.X, tile.Y);
        Position = new Vector2(centre.X, centre.Y);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        var ally = _tile.IsAlly;
        var body = ally ? new Color("3f6b45") : new Color("7a3330");
        var trim = ally ? new Color("d4a017") : new Color("c45a3a");
        if (_tile.Downed)
        {
            body = new Color("3a342c");
            trim = new Color("6a6054");
        }

        if (_tile.Active && !_tile.Downed)
            DrawArc(Vector2.Zero, 18f, 0f, Mathf.Tau, 28, new Color("e0a020"), 2.4f);
        if (_attackable && !_tile.Downed)
            DrawArc(Vector2.Zero, 21f, 0f, Mathf.Tau, 28, new Color("c45a3a"), 1.6f);

        var silhouette = ally
            ? new[] { new Vector2(0, -16), new Vector2(9, -4), new Vector2(7, 12), new Vector2(-7, 12), new Vector2(-9, -4) }
            : new[] { new Vector2(0, -15), new Vector2(11, 2), new Vector2(6, 13), new Vector2(-6, 13), new Vector2(-11, 2) };
        DrawColoredPolygon(silhouette, body);
        DrawPolyline([.. silhouette, silhouette[0]], trim, 1.4f);

        var max = Mathf.Max(1, _tile.MaxWounds);
        var ratio = Mathf.Clamp(_tile.Wounds / (float)max, 0f, 1f);
        DrawRect(new Rect2(-14, 16, 28, 4), new Color("1a1612"));
        DrawRect(new Rect2(-14, 16, 28 * ratio, 4), _tile.Downed ? new Color("6a3030") : new Color("c45a3a"));

        if (!_tile.Melee && _tile.Clip > 0)
        {
            var display = AmmoDisplayLayout.Layout(_tile.Ammo, _tile.Clip);
            if (display.UseBarAndCount)
            {
                // Large magazines (over 16 rounds) draw as one bar plus an
                // exact count, staying inside the wound bar's 28 px width.
                DrawRect(new Rect2(-AmmoDisplayLayout.BarHalfWidth, AmmoDisplayLayout.TopY, AmmoDisplayLayout.BarHalfWidth * 2, AmmoDisplayLayout.BarHeight), new Color("1a1612"));
                DrawRect(new Rect2(-AmmoDisplayLayout.BarHalfWidth, AmmoDisplayLayout.TopY, AmmoDisplayLayout.BarHalfWidth * 2 * display.BarFillRatio, AmmoDisplayLayout.BarHeight), new Color("d4a017"));
                DrawString(font, new Vector2(-16, AmmoDisplayLayout.TopY + 15), display.CountText, HorizontalAlignment.Center, 32, 10, new Color("e8dcc8"));
            }
            else
            {
                foreach (var pip in display.Pips)
                    DrawRect(new Rect2(pip.X, pip.Y, AmmoDisplayLayout.PipWidth, AmmoDisplayLayout.PipHeight), pip.Filled ? new Color("d4a017") : new Color("3a342c"));
            }
        }

        var callsign = string.IsNullOrEmpty(_tile.Callsign) ? "?" : _tile.Callsign;
        DrawString(font, new Vector2(-16, -20), callsign, HorizontalAlignment.Center, 32, 11, new Color("e8dcc8"));
        if (_tile.Downed)
            DrawString(font, new Vector2(-16, 4), "DOWN", HorizontalAlignment.Center, 32, 9, new Color("a89880"));
    }
}
