using Godot;
using VesperInquest.Core;

/// <summary>Pan, zoom, and board-clamped follow for the isometric combat camera.</summary>
public partial class IsoCamera2D : Camera2D
{
    public const float MinZoom = 0.55f;
    public const float MaxZoom = 1.85f;

    int _boardWidth = 18;
    int _boardHeight = 12;
    bool _dragging;
    Vector2 _lastMouse;
    Vector2 _target;
    bool _hasTarget;

    public override void _Ready()
    {
        Enabled = true;
        Zoom = new Vector2(1f, 1f);
        PositionSmoothingEnabled = false;
    }

    public void SetBoard(int width, int height)
    {
        _boardWidth = Math.Max(1, width);
        _boardHeight = Math.Max(1, height);
        ClampToBoard();
    }

    public void FocusTile(int x, int y, bool instant = false)
    {
        var centre = IsoMath.TileToScreen(x, y);
        _target = new Vector2(centre.X, centre.Y);
        _hasTarget = true;
        if (instant)
        {
            Position = _target;
            ClampToBoard();
        }
    }

    public void Pan(Vector2 delta)
    {
        Position += delta / Zoom.X;
        _hasTarget = false;
        ClampToBoard();
    }

    public void ZoomBy(float factor)
    {
        var next = Mathf.Clamp(Zoom.X * factor, MinZoom, MaxZoom);
        Zoom = new Vector2(next, next);
        ClampToBoard();
    }

    public void RefreshClamp() => ClampToBoard();

    public override void _Process(double delta)
    {
        if (!Enabled) return;
        var pan = Vector2.Zero;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) pan.X -= 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) pan.X += 1;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) pan.Y -= 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) pan.Y += 1;
        if (pan != Vector2.Zero)
            Pan(pan.Normalized() * 420f * (float)delta);

        if (_hasTarget)
        {
            Position = Position.Lerp(_target, 1f - Mathf.Exp(-6f * (float)delta));
            ClampToBoard();
            if (Position.DistanceTo(_target) < 0.6f)
                _hasTarget = false;
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Enabled) return;
        if (@event is InputEventMouseButton mouse)
        {
            if (mouse.ButtonIndex is MouseButton.Middle or MouseButton.Right)
            {
                _dragging = mouse.Pressed;
                _lastMouse = mouse.Position;
                if (mouse.Pressed) _hasTarget = false;
            }
            else if (mouse.Pressed && mouse.ButtonIndex == MouseButton.WheelUp)
                ZoomBy(1.08f);
            else if (mouse.Pressed && mouse.ButtonIndex == MouseButton.WheelDown)
                ZoomBy(1f / 1.08f);
        }
        else if (@event is InputEventMouseMotion motion && _dragging)
        {
            Pan(_lastMouse - motion.Position);
            _lastMouse = motion.Position;
        }
    }

    void ClampToBoard()
    {
        var view = GetViewportRect().Size;
        var clamped = IsoMath.ClampCamera(
            new IsoMath.Point(Position.X, Position.Y),
            Zoom.X,
            view.X,
            view.Y,
            _boardWidth,
            _boardHeight);
        Position = new Vector2(clamped.X, clamped.Y);
    }
}
