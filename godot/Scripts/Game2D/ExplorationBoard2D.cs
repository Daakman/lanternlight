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

    readonly Dictionary<string, ExplorationToken2D> _tokens = new(StringComparer.Ordinal);
    Node2D _sorted = null!;
    IsoRoomView _view = new();
    int? _hoverX;
    int? _hoverY;
    IsoRoomPick? _hoverPick;

    public IsoRoomView View => _view;
    public string HoverText { get; private set; } = "";
    public IsoRoomPick? HoverPick => _hoverPick;
    public int TokenCount => _tokens.Count;
    public int InteractableCount => _view.Interactables.Count;
    public bool HoverHighlightsBackgroundTile { get; private set; }
    public string? SelectedActorId { get; set; }
    public event Action<int, int>? TileClicked;
    public event Action<IsoRoomPick>? Picked;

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
        ApplyHover();
        QueueRedraw();
    }

    public void SetHover(int? x, int? y)
    {
        _hoverX = x;
        _hoverY = y;
        _hoverPick = x is int hx && y is int hy
            ? new IsoRoomPick
            {
                X = hx,
                Y = hy,
                HoverLabel = IsoRoomCatalog.HoverLabelFor(_view, hx, hy),
                InteractableId = _view.InteractableAt(hx, hy)?.Id,
                ActorId = _view.Actors.FirstOrDefault(actor => actor.X == hx && actor.Y == hy)?.Id,
            }
            : null;
        ApplyHover();
        QueueRedraw();
    }

    public void SetActorScreenPosition(string actorId, Vector2 screen)
    {
        if (_tokens.TryGetValue(actorId, out var token))
            token.SetScreenPosition(screen);
    }

    public void SetHoverPick(IsoRoomPick? pick)
    {
        _hoverPick = pick;
        _hoverX = pick?.X;
        _hoverY = pick?.Y;
        ApplyHover();
        QueueRedraw();
    }

    public bool TryPick(Vector2 world, out int x, out int y)
    {
        var pick = IsoRoomCatalog.PickExplore(world.X, world.Y, _view);
        if (pick is null)
        {
            x = 0;
            y = 0;
            return false;
        }
        x = pick.X;
        y = pick.Y;
        return true;
    }

    public IsoRoomPick? Pick(Vector2 world) => IsoRoomCatalog.PickExplore(world.X, world.Y, _view);

    Vector2 EventWorld(InputEventMouse mouse) =>
        GetGlobalTransformWithCanvas().AffineInverse() * mouse.Position;

    public void ClickTile(int x, int y) => TileClicked?.Invoke(x, y);

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || _view.Width <= 0) return;
        if (@event is InputEventMouseMotion motion)
        {
            SetHoverPick(Pick(EventWorld(motion)));
        }
        else if (@event is InputEventMouseButton mouse && mouse.Pressed && mouse.ButtonIndex == MouseButton.Left)
        {
            var pick = Pick(EventWorld(mouse));
            if (pick is null) return;
            Picked?.Invoke(pick);
            ClickTile(pick.X, pick.Y);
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
        if (_hoverPick is { } hover && !string.IsNullOrWhiteSpace(hover.HoverLabel))
        {
            var centre = IsoMath.TileToScreen(hover.X, hover.Y);
            var font = ThemeDB.FallbackFont;
            var label = hover.HoverLabel;
            var width = Math.Clamp(label.Length * 7, 96, 220);
            var lines = WrapLabel(label, 28);
            var height = 8 + lines.Count * 14;
            var origin = new Vector2(centre.X - width * 0.5f, centre.Y - 42 - (lines.Count - 1) * 14);
            DrawRect(new Rect2(origin.X - 6, origin.Y - 14, width + 12, height), new Color("1a1612ee"));
            DrawRect(new Rect2(origin.X - 6, origin.Y - 14, width + 12, height), new Color("d4a017"), false, 1f);
            for (var i = 0; i < lines.Count; i++)
                DrawString(font, origin + new Vector2(0, i * 14), lines[i], HorizontalAlignment.Center, width, 12, new Color("e8dcc8"));
        }
    }

    void DrawFloor(IsoRoomTile tile)
    {
        var corners = IsoMath.DiamondCorners(tile.X, tile.Y).Select(p => new Vector2(p.X, p.Y)).ToArray();
        var fill = tile.Impassable ? new Color("1c1814") : FloorColor(tile);
        DrawColoredPolygon(corners, fill);
        DrawPolyline([.. corners, corners[0]], new Color("1a1612"), 1f);
        var hovered = _hoverX == tile.X && _hoverY == tile.Y && HoverHighlightsBackgroundTile;
        if (hovered)
        {
            DrawColoredPolygon(corners, Hover);
            DrawPolyline([.. corners, corners[0]], new Color("d4a017"), 2f);
        }
        if (!string.IsNullOrEmpty(tile.InteractableLabel) && !tile.Impassable && tile.InteractableKind is "exit")
        {
            var centre = IsoMath.TileToScreen(tile.X, tile.Y);
            var font = ThemeDB.FallbackFont;
            var text = Concise(tile.InteractableLabel);
            var width = Mathf.Max(48f, font.GetStringSize(text, HorizontalAlignment.Left, -1, 9).X + 6f);
            DrawString(font, new Vector2(centre.X - width * 0.5f, centre.Y + 22), text, HorizontalAlignment.Center, width, 9, hovered ? new Color("f0d878") : new Color("e8dcc8"));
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

    static string Concise(string label)
    {
        var clean = label.Replace("[Travel → ", "").Replace("]", "");
        return clean;
    }

    static List<string> WrapLabel(string label, int maxChars)
    {
        var lines = new List<string>();
        var remaining = label.Trim();
        while (remaining.Length > maxChars)
        {
            var cut = remaining.LastIndexOf(' ', maxChars);
            if (cut < 8) cut = maxChars;
            lines.Add(remaining[..cut].TrimEnd());
            remaining = remaining[cut..].TrimStart();
        }
        if (remaining.Length > 0) lines.Add(remaining);
        return lines.Count == 0 ? [label] : lines;
    }

    void ApplyHover()
    {
        HoverText = _hoverPick?.HoverLabel ?? "";
        var hoveringPerson = _hoverPick is { } hover
            && (!string.IsNullOrEmpty(hover.ActorId)
                || _view.Actors.Any(actor => actor.X == hover.X && actor.Y == hover.Y));
        HoverHighlightsBackgroundTile = _hoverPick is not null && !hoveringPerson;
        foreach (var token in _tokens.Values)
        {
            token.SetHovered(_hoverPick is { } pick && token.TileX == pick.X && token.TileY == pick.Y);
            token.SetSelected(!string.IsNullOrEmpty(SelectedActorId) && token.ActorId == SelectedActorId);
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
            token.SetSelected(!string.IsNullOrEmpty(SelectedActorId) && token.ActorId == SelectedActorId);
        }
        foreach (var id in _tokens.Keys.ToList())
        {
            if (live.Contains(id)) continue;
            _tokens[id].QueueFree();
            _tokens.Remove(id);
        }
    }
}
