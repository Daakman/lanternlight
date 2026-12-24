using Godot;
using Lanternfall.Core;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Isometric exploration room: floor, props, retinue, NPCs,
/// hotspots, and travel exits driven by <see cref="IsoRoomView"/>.</summary>
public partial class ExplorationBoard2D : Node2D
{
    static readonly Color Stone = new("2c261f");
    static readonly Color StoneAlt = new("342c24");
    static readonly Color Dock = new("243038");
    static readonly Color Timber = new("3a2e22");
    static readonly Color Chapel = new("2a2428");
    static readonly Color Vault = new("22262c");
    static readonly Color Ash = new("322820");
    static readonly Color Hover = new("e8dcc855");
    static readonly Color Hot = new("d4a01755");
    static readonly Color Exit = new("3f6b4566");

    readonly Dictionary<string, ExplorationToken2D> _tokens = new(StringComparer.Ordinal);
    Node2D _sorted = null!;
    IsoRoomView _view = new();
    int? _hoverX;
    int? _hoverY;

    public IsoRoomView View => _view;
    public string HoverText { get; private set; } = "";
    public int TokenCount => _tokens.Count;
    public int InteractableCount => _view.Interactables.Count;
    public event Action<int, int>? TileClicked;

    public override void _Ready()
    {
        _sorted = new Node2D { Name = "SortedRoom", YSortEnabled = true };
        AddChild(_sorted);
    }

    public void Bind(IsoRoomView view)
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
        IsoRoomCatalog.TryPick(world.X, world.Y, _view, out x, out y);

    public void ClickTile(int x, int y) => TileClicked?.Invoke(x, y);

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || _view.Width <= 0) return;
        if (@event is InputEventMouseButton mouse && mouse.Pressed && mouse.ButtonIndex == MouseButton.Left)
        {
            var world = GetGlobalMousePosition();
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
    }

    void DrawFloor(IsoRoomTile tile)
    {
        var corners = IsoMath.DiamondCorners(tile.X, tile.Y).Select(p => new Vector2(p.X, p.Y)).ToArray();
        var fill = tile.Impassable ? new Color("1c1814") : FloorColor(tile);
        DrawColoredPolygon(corners, fill);
        DrawPolyline([.. corners, corners[0]], new Color("1a1612"), 1f);
        if (!string.IsNullOrEmpty(tile.InteractableKind))
            DrawColoredPolygon(corners, tile.InteractableKind == "exit" ? Exit : Hot);
        if (_hoverX == tile.X && _hoverY == tile.Y)
            DrawColoredPolygon(corners, Hover);
        if (!string.IsNullOrEmpty(tile.InteractableLabel) && !tile.Impassable)
        {
            var centre = IsoMath.TileToScreen(tile.X, tile.Y);
            DrawString(ThemeDB.FallbackFont, new Vector2(centre.X - 28, centre.Y + 18), Short(tile.InteractableLabel), HorizontalAlignment.Center, 56, 9, new Color("e8dcc8"));
        }
    }

    Color FloorColor(IsoRoomTile tile)
    {
        var alt = ((tile.X + tile.Y) & 1) == 0;
        return _view.Floor switch
        {
            "dock" => alt ? Dock : new Color("2a3840"),
            "timber" => alt ? Timber : new Color("443628"),
            "chapel" => alt ? Chapel : new Color("322c30"),
            "vault" => alt ? Vault : new Color("2a3038"),
            "ash" => alt ? Ash : new Color("3a3026"),
            _ => alt ? Stone : StoneAlt,
        };
    }

    static string Short(string label) => label.Length <= 18 ? label : label[..16] + "…";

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
            var prop = new IsoProp2D { Name = $"RoomProp_{tile.X}_{tile.Y}" };
            _sorted.AddChild(prop);
            prop.Bind(new IsoBoardTile
            {
                X = tile.X,
                Y = tile.Y,
                Impassable = tile.Impassable,
                HalfCover = tile.HalfCover,
                FullCover = tile.FullCover,
            });
        }
    }

    void RebuildTokens()
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var actor in _view.Actors)
        {
            live.Add(actor.Id);
            if (!_tokens.TryGetValue(actor.Id, out var token))
            {
                token = new ExplorationToken2D { Name = "Actor_" + actor.Id };
                _sorted.AddChild(token);
                _tokens[actor.Id] = token;
            }
            token.Bind(actor);
        }
        foreach (var id in _tokens.Keys.ToList())
        {
            if (live.Contains(id)) continue;
            _tokens[id].QueueFree();
            _tokens.Remove(id);
        }
    }
}
