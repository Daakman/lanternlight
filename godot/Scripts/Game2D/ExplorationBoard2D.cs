using Godot;
using VesperInquest.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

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
    readonly List<DrawnExitLabel> _drawnExitLabels = [];
    readonly List<LabelPlateSpec> _drawnLabelPlates = [];
    Node2D _sorted = null!;
    ExplorationLabelLayer _labels = null!;
    IsoRoomView _view = new();
    int? _hoverX;
    int? _hoverY;
    IsoRoomPick? _hoverPick;
    IsoScreenRect? _drawerAvoid;
    Rect2? _drawerViewport;

    public IsoRoomView View => _view;

    /// <summary>Read-only debug view of the exit labels last handed to the
    /// topmost label layer (see <see cref="RefreshLabelLayer"/>).
    /// <see cref="DrawnExitLabel.Text"/> is the full label
    /// (wrapped lines rejoined with a space, never ellipsised) and
    /// <see cref="DrawnExitLabel.ViewportRect"/> is recomputed against the
    /// current camera transform when this property is read.</summary>
    public IReadOnlyList<DrawnExitLabel> DrawnExitLabels =>
        _drawnExitLabels
            .Select(entry => new DrawnExitLabel
            {
                Text = entry.Text,
                Lines = entry.Lines,
                LineWidths = entry.LineWidths,
                X = entry.X,
                Y = entry.Y,
                WorldRect = entry.WorldRect,
                ViewportRect = ToViewportRect(entry.WorldRect),
            })
            .ToList();

    /// <summary>Read-only debug view of every label plate last handed to
    /// the topmost label layer, exit plates first and the hover plate
    /// last when one is shown. A hovered exit contributes only its exit
    /// plate, so hovering an exit yields the same count as
    /// <see cref="DrawnExitLabels"/>.</summary>
    public IReadOnlyList<LabelPlateSpec> DrawnLabelPlates => _drawnLabelPlates.ToList();

    Rect2 ToViewportRect(Rect2 worldRect)
    {
        if (!IsInsideTree()) return worldRect;
        var transform = GetGlobalTransformWithCanvas();
        var a = transform * worldRect.Position;
        var b = transform * worldRect.End;
        var topLeft = new Vector2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
        var bottomRight = new Vector2(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        return new Rect2(topLeft, bottomRight - topLeft);
    }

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
        // Label plates must paint after every Y-sorted prop and token: a
        // parent's _Draw always runs before its children, so plates drawn
        // here were buried under the front wall prisms (IsoProp2D). The
        // label layer is the last child, so its _Draw runs last.
        _labels = new ExplorationLabelLayer { Name = "LabelLayer" };
        AddChild(_labels);
    }

    public void Bind(IsoRoomView view)
    {
        _view = view;
        RebuildTokens();
        RebuildProps();
        ApplyHover();
        RefreshLabelLayer();
    }

    /// <summary>Keeps exit plates off the open outcome drawer. Pass null
    /// when the drawer is closed. The rect is in viewport coordinates.</summary>
    public void SetDrawerAvoid(Rect2? viewportRect)
    {
        IsoScreenRect? next = null;
        Rect2? nextViewport = null;
        if (viewportRect is { } rect && rect.Size.X > 0f && rect.Size.Y > 0f && IsInsideTree())
        {
            nextViewport = rect;
            var inv = GetGlobalTransformWithCanvas().AffineInverse();
            var a = inv * rect.Position;
            var b = inv * rect.End;
            var left = Math.Min(a.X, b.X);
            var top = Math.Min(a.Y, b.Y);
            next = new IsoScreenRect(left, top, Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
        }
        if (Equals(_drawerAvoid, next) && _drawerViewport == nextViewport) return;
        _drawerAvoid = next;
        _drawerViewport = nextViewport;
        RefreshLabelLayer();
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
        RefreshLabelLayer();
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
        RefreshLabelLayer();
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
        // Exit and hover plates are NOT drawn here: this parent _Draw runs
        // before the Y-sorted SortedRoom children, so any plate painted
        // here can be covered by a wall or cover prism in front of its
        // tile. They are computed in RefreshLabelLayer and painted by the
        // LabelLayer child, which draws after every prop and token.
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
    }

    internal const int LabelFontSize = 12;
    const float ExitLabelMaxWidth = 200f;
    const float HoverLabelMaxWidth = 240f;
    internal const float LabelLineHeight = 14f;

    /// <summary>Compute every label plate (exit plates first, then the
    /// hover plate unless the hovered tile already shows an exit plate)
    /// and hand them to the topmost label layer. Exit plates
    /// sit above their tile centre, in the room interior, instead of
    /// below it in the front-wall band where the neighbouring wall
    /// prisms used to paint over them. Lines are wrapped by measured
    /// pixel width and drawn with no width cap: a capped
    /// <see cref="CanvasItem.DrawString"/> truncates over-long text with
    /// an ellipsis. Plates are clamped inside the board bounds so an
    /// edge tile cannot push them off the visible board. Also records
    /// exactly what was handed to the layer in
    /// <see cref="_drawnExitLabels"/>.</summary>
    void RefreshLabelLayer()
    {
        _drawnExitLabels.Clear();
        var specs = new List<LabelPlateSpec>();
        if (_labels is not null && _view.Width > 0)
        {
            var font = ThemeDB.FallbackFont;
            var tokenAvoid = _view.Actors.SelectMany(actor => IsoLabelLayout.TokenAvoidRects(actor, (label, size) =>
                font.GetStringSize(label, HorizontalAlignment.Left, -1, size).X)).ToList();
            var placedPlates = new List<IsoScreenRect>();
            foreach (var tile in _view.Tiles)
            {
                if (tile.Impassable || tile.InteractableKind is not "exit"
                    || string.IsNullOrEmpty(tile.InteractableLabel)) continue;
                var text = Concise(tile.InteractableLabel);
                if (text.Length == 0) continue;
                var centre = IsoMath.TileToScreen(tile.X, tile.Y);
                var hovered = _hoverX == tile.X && _hoverY == tile.Y && HoverHighlightsBackgroundTile;
                // Plates already placed for earlier exit tiles are avoid
                // rects too, so two exit plates can never share a spot.
                var avoid = new List<IsoScreenRect>(tokenAvoid);
                avoid.AddRange(placedPlates);
                if (_drawerAvoid is { } drawer)
                    avoid.Add(drawer);
                var spec = ComputeExitPlate(font, centre, text, tile.X, tile.Y,
                    hovered ? new Color("f0d878") : new Color("e8dcc8"), avoid);
                spec = LiftPlateAboveDrawer(spec, avoid);
                specs.Add(spec);
                placedPlates.Add(new IsoScreenRect(spec.WorldRect.Position.X, spec.WorldRect.Position.Y, spec.WorldRect.Size.X, spec.WorldRect.Size.Y));
                _drawnExitLabels.Add(new DrawnExitLabel
                {
                    Text = string.Join(" ", spec.Lines),
                    Lines = spec.Lines,
                    LineWidths = spec.LineWidths,
                    X = tile.X,
                    Y = tile.Y,
                    WorldRect = spec.WorldRect,
                    ViewportRect = spec.WorldRect,
                });
            }
            // An exit tile already draws its exit plate above, so a hover
            // plate on the same tile would overlap it. Keep the (highlighted)
            // exit plate and suppress the duplicate hover plate; every
            // other hovered tile, prop, hotspot, and NPC still gets one.
            if (_hoverPick is { } hover && !string.IsNullOrWhiteSpace(hover.HoverLabel)
                && !_drawnExitLabels.Any(entry => entry.X == hover.X && entry.Y == hover.Y))
            {
                var text = Concise(hover.HoverLabel);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    var centre = IsoMath.TileToScreen(hover.X, hover.Y);
                    var hoverAvoid = new List<IsoScreenRect>(tokenAvoid);
                    hoverAvoid.AddRange(placedPlates);
                    specs.Add(ComputeHoverPlate(font, centre, text, hoverAvoid));
                }
            }
        }
        _drawnLabelPlates.Clear();
        _drawnLabelPlates.AddRange(specs);
        if (_labels is not null)
        {
            _labels.SetSpecs(specs);
            _labels.QueueRedraw();
        }
        QueueRedraw();
    }

    LabelPlateSpec ComputeExitPlate(
        Font font, IsoMath.Point centre, string text, int tileX, int tileY, Color color,
        IReadOnlyList<IsoScreenRect> avoid)
    {
        var lines = WrapLabel(font, text, ExitLabelMaxWidth);
        var lineWidths = lines
            .Select(line => font.GetStringSize(line, HorizontalAlignment.Left, -1, LabelFontSize).X)
            .ToArray();
        var plateWidth = lineWidths.Max() + 12f;
        var plateHeight = lines.Count * LabelLineHeight + 8f;
        var placed = IsoLabelLayout.PlaceExitPlate(tileX, tileY, plateWidth, plateHeight, _view.Width, _view.Height, avoid);
        return new LabelPlateSpec(new Rect2(placed.X, placed.Y, placed.Width, placed.Height), lines, lineWidths, color);
    }

    LabelPlateSpec LiftPlateAboveDrawer(LabelPlateSpec spec, IReadOnlyList<IsoScreenRect> avoid)
    {
        if (!IsInsideTree()) return spec;
        bool Clear(Rect2 rect)
        {
            var world = new IsoScreenRect(rect.Position.X, rect.Position.Y, rect.Size.X, rect.Size.Y);
            if (avoid.Any(item => world.Intersects(item))) return false;
            return _drawerViewport is not { } drawer || !ToViewportRect(rect).Intersects(drawer);
        }

        if (Clear(spec.WorldRect)) return spec;
        var world = spec.WorldRect;
        if (_drawerViewport is { } drawer)
        {
            var viewport = ToViewportRect(world);
            var targetTop = drawer.Position.Y - viewport.Size.Y - 8f;
            var inv = GetGlobalTransformWithCanvas().AffineInverse();
            var worldTop = inv * new Vector2(viewport.Position.X, targetTop);
            world.Position = new Vector2(world.Position.X, worldTop.Y);
        }
        if (Clear(world)) return spec with { WorldRect = world };
        foreach (var dx in new[] { -world.Size.X - 8f, world.Size.X + 8f, -world.Size.X * 0.5f, world.Size.X * 0.5f })
        {
            var candidate = new Rect2(spec.WorldRect.Position.X + dx, world.Position.Y, world.Size.X, world.Size.Y);
            if (Clear(candidate)) return spec with { WorldRect = candidate };
            candidate.Position = new Vector2(candidate.Position.X, spec.WorldRect.Position.Y);
            if (Clear(candidate)) return spec with { WorldRect = candidate };
        }
        return spec with { WorldRect = world };
    }

    public IReadOnlyList<Rect2> TokenViewportRects()
    {
        var font = ThemeDB.FallbackFont;
        return _view.Actors.SelectMany(actor => IsoLabelLayout.TokenAvoidRects(actor, (label, size) =>
                font.GetStringSize(label, HorizontalAlignment.Left, -1, size).X))
            .Select(rect => ToViewportRect(new Rect2(rect.X, rect.Y, rect.Width, rect.Height)))
            .ToList();
    }

    static LabelPlateSpec ComputePlate(
        Font font, IsoMath.Point centre, string text, float maxWidth, Color color,
        Func<float, float> topFor, int boardWidth, int boardHeight)
    {
        var lines = WrapLabel(font, text, maxWidth);
        var lineWidths = lines
            .Select(line => font.GetStringSize(line, HorizontalAlignment.Left, -1, LabelFontSize).X)
            .ToArray();
        var plateWidth = lineWidths.Max() + 12f;
        var plateHeight = lines.Count * LabelLineHeight + 8f;
        var bounds = IsoMath.BoardBounds(boardWidth, boardHeight);
        var left = Math.Clamp(
            centre.X - plateWidth * 0.5f,
            bounds.MinX + 2f,
            Math.Max(bounds.MinX + 2f, bounds.MaxX - plateWidth - 2f));
        var top = Math.Clamp(
            topFor(plateHeight),
            bounds.MinY + 2f,
            Math.Max(bounds.MinY + 2f, bounds.MaxY - plateHeight - 2f));
        return new LabelPlateSpec(new Rect2(left, top, plateWidth, plateHeight), lines, lineWidths, color);
    }

    LabelPlateSpec ComputePlate(
        Font font, IsoMath.Point centre, string text, float maxWidth, Color color,
        Func<float, float> topFor) =>
        ComputePlate(font, centre, text, maxWidth, color, topFor, _view.Width, _view.Height);

    /// <summary>Hover plate above its tile, shifted up (then down) until
    /// it clears every exit plate and token label, so a hover plate can
    /// never paint over another label.</summary>
    LabelPlateSpec ComputeHoverPlate(Font font, IsoMath.Point centre, string text, IReadOnlyList<IsoScreenRect> avoid)
    {
        var lines = WrapLabel(font, text, HoverLabelMaxWidth);
        var plateHeight = lines.Count * LabelLineHeight + 8f;
        var shifts = new[] { 0f, -(plateHeight + 8f), -(plateHeight + 8f) * 2f, -(plateHeight + 8f) * 3f, plateHeight + 8f, (plateHeight + 8f) * 2f };
        var fallback = ComputePlate(font, centre, text, HoverLabelMaxWidth, new Color("e8dcc8"),
            height => centre.Y - 34f - height);
        foreach (var shift in shifts)
        {
            var candidate = ComputePlate(font, centre, text, HoverLabelMaxWidth, new Color("e8dcc8"),
                height => centre.Y - 34f - height + shift);
            var world = new IsoScreenRect(candidate.WorldRect.Position.X, candidate.WorldRect.Position.Y, candidate.WorldRect.Size.X, candidate.WorldRect.Size.Y);
            if (avoid.All(item => !world.Intersects(item)))
                return candidate;
        }
        return fallback;
    }

    /// <summary>Greedy word wrap against the measured width of each line,
    /// hard-breaking a single word that is wider than the cap.</summary>
    static List<string> WrapLabel(Font font, string text, float maxWidth) =>
        IsoLabelLayout.WrapLabel(text, maxWidth, value => TextWidth(font, value));

    static float TextWidth(Font font, string text) =>
        font.GetStringSize(text, HorizontalAlignment.Left, -1, LabelFontSize).X;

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

    /// <summary>Strip UI tag segments from a board label. Travel choices
    /// arrive as "[Travel → Destination] Human label" (see
    /// GameShell.ChoiceLabel), so the whole leading bracketed segment is
    /// dropped and the human label kept; a label that is only the tag
    /// falls back to the destination inside it. Any remaining "[...]"
    /// segments are dropped too, so no stray bracket can survive: the
    /// previous version only trimmed a trailing ']', which left the
    /// mid-string ']' after the destination on screen.</summary>
    static string Concise(string label)
    {
        var clean = label.Trim();
        if (clean.StartsWith('['))
        {
            var close = clean.IndexOf(']');
            if (close > 0)
            {
                var inner = clean[1..close].Trim();
                var rest = clean[(close + 1)..].Trim();
                if (rest.Length > 0)
                    clean = rest;
                else
                {
                    var arrow = inner.IndexOf('→');
                    clean = arrow >= 0 ? inner[(arrow + 1)..].Trim() : "";
                }
            }
        }
        var result = new StringBuilder(clean.Length);
        for (var i = 0; i < clean.Length; i++)
        {
            if (clean[i] == '[')
            {
                while (i < clean.Length && clean[i] != ']') i++;
                continue;
            }
            result.Append(clean[i]);
        }
        return string.Join(" ", result.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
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

/// <summary>One exit label as drawn on the board: its full text, the exact
/// wrapped lines and measured widths passed to the draw call, the tile it
/// belongs to, and the world and viewport rectangles of its backing
/// plate.</summary>
public readonly record struct DrawnExitLabel
{
    public string Text { get; init; }
    public IReadOnlyList<string> Lines { get; init; }
    public IReadOnlyList<float> LineWidths { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public Rect2 WorldRect { get; init; }
    public Rect2 ViewportRect { get; init; }
}

/// <summary>One label plate for <see cref="ExplorationLabelLayer"/>:
/// world-space backing rect, wrapped lines, measured widths, and ink
/// colour. Computed by <see cref="ExplorationBoard2D"/> so the layer
/// stays a pure painter.</summary>
public readonly record struct LabelPlateSpec(
    Rect2 WorldRect,
    IReadOnlyList<string> Lines,
    float[] LineWidths,
    Color Color);

/// <summary>Topmost child of <see cref="ExplorationBoard2D"/>: paints
/// exit and hover label plates after every Y-sorted prop and token.
/// Keeping plates off the board's own _Draw is what makes them visible:
/// a parent's _Draw always runs before its children, so plates drawn
/// there were buried under the front wall prisms. Plates are drawn with
/// a no-width-cap DrawString so long lines are never ellipsised.</summary>
public partial class ExplorationLabelLayer : Node2D
{
    IReadOnlyList<LabelPlateSpec> _specs = [];

    public void SetSpecs(IReadOnlyList<LabelPlateSpec> specs) => _specs = specs;

    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        foreach (var spec in _specs)
        {
            var rect = spec.WorldRect;
            DrawRect(rect, new Color("1a1612ee"));
            // Keep the plate border at least one screen pixel wide when the
            // window scale shrinks the board, so left and bottom edges do not drop out.
            var screenScale = GetViewport().GetFinalTransform().X.Length() * GetGlobalTransformWithCanvas().X.Length();
            var borderWidth = screenScale > 0.01f ? Math.Max(1f, 1f / screenScale) : 1f;
            DrawRect(rect, new Color("d4a017"), false, borderWidth);
            for (var i = 0; i < spec.Lines.Count; i++)
            {
                var lineX = rect.Position.X + (rect.Size.X - spec.LineWidths[i]) * 0.5f;
                var baseline = rect.Position.Y + 4f + ExplorationBoard2D.LabelLineHeight * i + font.GetAscent(ExplorationBoard2D.LabelFontSize);
                DrawString(
                    font,
                    new Vector2(lineX, baseline),
                    spec.Lines[i],
                    HorizontalAlignment.Left,
                    -1,
                    ExplorationBoard2D.LabelFontSize,
                    spec.Color);
            }
        }
    }
}
