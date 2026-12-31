using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Fixed-angle 2D isometric tactical board driven by GameShell
/// battle state. Floor diamonds, extruded walls, cover props, reachable
/// and attackable overlays, and Y-sorted unit tokens.</summary>
public partial class TacticalBoard2D : Node2D
{
    static readonly Color Slate = new("2a241c");
    static readonly Color SlateAlt = new("32281e");
    static readonly Color Ember = new("3a2a1c");
    static readonly Color Reach = new("d4a01766");
    static readonly Color Attack = new("8b3a2a88");
    static readonly Color Hover = new("e8dcc855");
    static readonly Color Difficult = new("243028");
    static readonly Color Hazard = new("4a2418");
    static readonly Color Lantern = new("e0a02022");

    readonly Dictionary<string, UnitToken2D> _tokens = new(StringComparer.Ordinal);
    Node2D _sorted = null!;
    IsoBoardView _view = new();
    int? _hoverX;
    int? _hoverY;

    public IsoBoardView View => _view;
    public string HoverText { get; private set; } = "";
    public int TokenCount => _tokens.Count;
    public event Action<int, int>? TileClicked;

    public override void _Ready()
    {
        _sorted = new Node2D { Name = "SortedProps", YSortEnabled = true };
        AddChild(_sorted);
        YSortEnabled = false;
    }

    public void Bind(IsoBoardView view)
    {
        _view = view;
        RebuildTokens();
        RebuildProps();
        QueueRedraw();
    }

    public void SetHover(int? x, int? y)
    {
        _hoverX = x;
        _hoverY = y;
        var tile = x is int hx && y is int hy ? _view.TileAt(hx, hy) : null;
        HoverText = tile?.HoverText ?? "";
        QueueRedraw();
    }

    public bool TryPick(Vector2 world, out int x, out int y) =>
        IsoMath.TryScreenToTile(world.X, world.Y, _view.Width, _view.Height, out x, out y);

    Vector2 EventWorld(InputEventMouse mouse) =>
        GetGlobalTransformWithCanvas().AffineInverse() * mouse.Position;

    public void ClickTile(int x, int y) => TileClicked?.Invoke(x, y);

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || _view.Width <= 0) return;
        if (@event is InputEventMouseMotion motion)
        {
            var world = EventWorld(motion);
            if (TryPick(world, out var x, out var y))
                SetHover(x, y);
            else
                SetHover(null, null);
        }
        else if (@event is InputEventMouseButton mouse && mouse.Pressed && mouse.ButtonIndex == MouseButton.Left)
        {
            var world = EventWorld(mouse);
            if (TryPick(world, out var x, out var y))
                ClickTile(x, y);
        }
    }

    public override void _Draw()
    {
        if (_view.Width <= 0) return;
        foreach (var (x, y) in _view.DrawOrder)
        {
            var tile = _view.TileAt(x, y);
            if (tile is null) continue;
            DrawFloor(tile);
        }
        DrawLanternWash();
    }

    void DrawFloor(IsoBoardTile tile)
    {
        var corners = Corners(tile.X, tile.Y);
        var fill = tile.Terrain switch
        {
            "difficult" => Difficult,
            "hazard" => Hazard,
            "impassable" => new Color("1c1814"),
            _ => ((tile.X + tile.Y) & 1) == 0 ? Slate : SlateAlt,
        };
        if (tile.HalfCover || tile.FullCover) fill = Ember;
        DrawColoredPolygon(corners, fill);
        DrawPolyline([.. corners, corners[0]], new Color("1a1612"), 1f);
        if (tile.Reachable)
            DrawColoredPolygon(corners, Reach);
        if (tile.Attackable)
            DrawColoredPolygon(corners, Attack);
        if (_hoverX == tile.X && _hoverY == tile.Y)
            DrawColoredPolygon(corners, Hover);
        if (tile.HalfCover || tile.FullCover)
        {
            var centre = IsoMath.TileToScreen(tile.X, tile.Y);
            var mark = tile.FullCover ? "▣" : "▢";
            DrawString(ThemeDB.FallbackFont, new Vector2(centre.X - 8, centre.Y + 4), mark, HorizontalAlignment.Left, -1, 10, new Color("d4a017"));
        }
    }

    void RebuildProps()
    {
        foreach (var child in _sorted.GetChildren().ToArray())
        {
            if (child is IsoProp2D prop)
            {
                _sorted.RemoveChild(prop);
                prop.QueueFree();
            }
        }
        foreach (var tile in _view.Tiles.Where(t => t.Impassable || t.HalfCover || t.FullCover))
        {
            var prop = new IsoProp2D { Name = $"Prop_{tile.X}_{tile.Y}" };
            _sorted.AddChild(prop);
            prop.Bind(tile);
        }
    }

    void DrawLanternWash()
    {
        var bounds = IsoMath.BoardBounds(_view.Width, _view.Height);
        var centre = new Vector2((bounds.MinX + bounds.MaxX) * 0.5f, (bounds.MinY + bounds.MaxY) * 0.5f);
        DrawCircle(centre, 220f, Lantern);
    }

    void RebuildTokens()
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tile in _view.Tiles.Where(t => t.UnitId is not null))
        {
            live.Add(tile.UnitId!);
            if (!_tokens.TryGetValue(tile.UnitId!, out var token))
            {
                token = new UnitToken2D { Name = "Unit_" + tile.UnitId };
                _sorted.AddChild(token);
                _tokens[tile.UnitId!] = token;
            }
            token.Bind(tile);
        }
        foreach (var id in _tokens.Keys.ToList())
        {
            if (live.Contains(id)) continue;
            _tokens[id].QueueFree();
            _tokens.Remove(id);
        }
    }

    static Vector2[] Corners(int x, int y) =>
        IsoMath.DiamondCorners(x, y).Select(p => new Vector2(p.X, p.Y)).ToArray();
}
