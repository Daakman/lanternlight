using Godot;
using System;
using System.Collections.Generic;

/// <summary>
/// Top-down character controller: WASD in screen space, wheel zoom on
/// the following Camera2D. Flat ground only in Phase 3a; the figure is
/// drawn in _Draw and tinted by outfit. No physics bodies in 2D: the
/// player is clamped to the ground plane and hotspots are proximity-
/// based, so collisions were never load-bearing.
/// </summary>
public partial class Player : Node2D
{
    public float Speed = 72f; // px/s (4.5 world units/s at 16 px/unit)
    public bool InputEnabled { get; set; } = true;

    private static readonly Color Skin = new(0.85f, 0.7f, 0.55f);
    private Color _outfit = new(0.69f, 0.23f, 0.19f);
    private Vector2 _facing = Vector2.Down;
    private float _bobTime;
    private bool _moving;
    private Camera2D _camera = null!;

    // Ground plane: 115 x 34 world units at 16 px/unit, centred on origin.
    private const float GroundHalfX = 115f * 16f / 2f;
    private const float GroundHalfY = 34f * 16f / 2f;

    public override void _Ready()
    {
        _camera = new Camera2D
        {
            PositionSmoothingEnabled = true,
            PositionSmoothingSpeed = 6f,
            Zoom = new Vector2(1.1f, 1.1f),
        };
        AddChild(_camera);
    }

    public void SetOutfitColor(Color color)
    {
        _outfit = color;
        QueueRedraw();
    }

    public void TeleportTo(Vector2 position)
    {
        GlobalPosition = position;
        QueueRedraw();
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseButton button && button.Pressed && InputEnabled)
        {
            if (button.ButtonIndex == MouseButton.WheelUp)
                SetZoom(_camera.Zoom.X + 0.1f);
            else if (button.ButtonIndex == MouseButton.WheelDown)
                SetZoom(_camera.Zoom.X - 0.1f);
        }
    }

    private void SetZoom(float zoom) { var z = Math.Clamp(zoom, 0.8f, 1.8f); _camera.Zoom = new Vector2(z, z); }

    public override void _Process(double delta)
    {
        var inputDir = Vector2.Zero;
        if (InputEnabled)
        {
            if (Input.IsPhysicalKeyPressed(Key.W)) inputDir.Y -= 1f;
            if (Input.IsPhysicalKeyPressed(Key.S)) inputDir.Y += 1f;
            if (Input.IsPhysicalKeyPressed(Key.A)) inputDir.X -= 1f;
            if (Input.IsPhysicalKeyPressed(Key.D)) inputDir.X += 1f;
        }
        _moving = inputDir.LengthSquared() > 0f;
        if (_moving)
        {
            _facing = inputDir.Normalized();
            _bobTime += (float)delta * 10f;
            GlobalPosition += inputDir.Normalized() * Speed * (float)delta;
        }
        GlobalPosition = new Vector2(
            Math.Clamp(GlobalPosition.X, -GroundHalfX, GroundHalfX),
            Math.Clamp(GlobalPosition.Y, -GroundHalfY, GroundHalfY));
        QueueRedraw();
    }

    public override void _Draw()
    {
        // Soft shadow, then a simple standing figure: body, head, and a
        // facing indicator. The bob offsets the body while walking.
        var bob = _moving ? MathF.Sin(_bobTime) * 1.5f : 0f;
        DrawEllipse(new Vector2(0, 10), new Vector2(11, 4.5f), new Color(0, 0, 0, 0.3f));
        DrawCircle(new Vector2(0, bob - 2), 10f, _outfit);
        DrawCircle(new Vector2(0, bob - 12), 5.5f, Skin);
        var tip = _facing * 14f + new Vector2(0, bob - 2);
        var perp = new Vector2(-_facing.Y, _facing.X) * 4f;
        DrawColoredPolygon(new[] { tip, new Vector2(0, bob - 2) + perp, new Vector2(0, bob - 2) - perp },
            _outfit.Darkened(0.35f));
    }

    private void DrawEllipse(Vector2 centre, Vector2 radii, Color color)
    {
        var pts = new List<Vector2>();
        for (var i = 0; i < 20; i++)
        {
            var a = i / 20f * MathF.PI * 2f;
            pts.Add(new Vector2(centre.X + MathF.Cos(a) * radii.X, centre.Y + MathF.Sin(a) * radii.Y));
        }
        DrawColoredPolygon(pts.ToArray(), color);
    }
}
