using Godot;
using VesperInquest.Core;

/// <summary>Y-sorted isometric wall or cover prop.</summary>
public partial class IsoProp2D : Node2D
{
    IsoBoardTile _tile = new();

    public void Bind(IsoBoardTile tile)
    {
        _tile = tile;
        var centre = IsoMath.TileToScreen(tile.X, tile.Y);
        Position = new Vector2(centre.X, centre.Y);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var height = _tile.Impassable ? 22f : _tile.FullCover ? 16f : 9f;
        var corners = IsoMath.DiamondCorners(_tile.X, _tile.Y);
        Vector2 C(int i) => new(corners[i].X - Position.X, corners[i].Y - Position.Y);
        var baseCorners = new[] { C(0), C(1), C(2), C(3) };
        var top = baseCorners.Select(p => p - new Vector2(0, height)).ToArray();
        var left = new[] { baseCorners[3], baseCorners[2], top[2], top[3] };
        var right = new[] { baseCorners[1], baseCorners[2], top[2], top[1] };
        DrawColoredPolygon(left, new Color("2c261f"));
        DrawColoredPolygon(right, new Color("3a3228"));
        var topColor = _tile.Impassable ? new Color("4a4034") : _tile.FullCover ? new Color("5a4630") : new Color("6a5430");
        DrawColoredPolygon(top, topColor);
        DrawPolyline([.. top, top[0]], new Color("d4a01755"), 1f);
    }
}
