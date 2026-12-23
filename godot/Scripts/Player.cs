using Godot;
using System;
using System.Collections.Generic;

/// <summary>
/// Top-down character controller: WASD in screen space, wheel zoom on
/// the room-locked Camera2D. Flat ground only in Phase 3a; the figure is
/// drawn in _Draw and tinted by outfit. No physics bodies in 2D: the
/// player is clamped to the active room and hotspots are proximity-
/// based, so collisions were never load-bearing.
///
/// The camera is a sibling of the player (see AttachCamera), pinned to
/// the active room's centre by Main via SetRoomCentre. It never
/// follows the player, so neighbouring rooms stay out of frame.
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
    private Camera2D? _camera;

    // Zoom floor keeps one 12x12 room (192 px + walls) filling the
    // 1280x720 view: at 3.0 the view shows 427x240 px, so the next
    // room's near wall (221 px from this room's centre) stays hidden.
    // Never let the wheel drop below it or the whole map shows again.
    private const float MinZoom = 3.0f;
    private const float MaxZoom = 4.0f;

    // Active room: 12x12 world units at 16 px/unit, inset to 5.8 units
    // so the player stays inside the walls/floor. Every hotspot sits
    // within 5.6 units of the centre, so this never blocks reaching one.
    private Vector2 _roomCentre;
    private const float RoomHalfPx = 5.8f * 16f;

    /// <summary>Create the Camera2D as a sibling under <paramref name="parent"/>
    /// (not under the player) so it can stay pinned to the room centre
    /// while the player walks. Called by Main once the player is in the tree.</summary>
    public void AttachCamera(Node parent)
    {
        if (_camera is not null) return;
        _camera = new Camera2D
        {
            // DragCenter makes Position the centre of the view.
            AnchorMode = Camera2D.AnchorModeEnum.DragCenter,
            // No smoothing: the camera must not lag or drift off centre.
            PositionSmoothingEnabled = false,
            Zoom = new Vector2(MinZoom, MinZoom),
        };
        parent.AddChild(_camera);
        _camera.GlobalPosition = _roomCentre;
        _camera.MakeCurrent();
    }

    /// <summary>Pin the camera on the active room's centre and clamp the
    /// player into that room. Main calls this on every teleport.</summary>
    public void SetRoomCentre(Vector2 centre)
    {
        _roomCentre = centre;
        if (_camera is not null)
        {
            if (_camera.IsInsideTree()) _camera.GlobalPosition = centre;
            else _camera.Position = centre;
        }
        ClampToRoom();
    }

    public void SetOutfitColor(Color color)
    {
        _outfit = color;
        QueueRedraw();
    }

    public void TeleportTo(Vector2 position)
    {
        GlobalPosition = position;
        ClampToRoom();
        QueueRedraw();
    }

    public override void _Input(InputEvent e)
    {
        if (e is InputEventMouseButton button && button.Pressed && InputEnabled && _camera is not null)
        {
            if (button.ButtonIndex == MouseButton.WheelUp)
                SetZoom(_camera.Zoom.X + 0.1f);
            else if (button.ButtonIndex == MouseButton.WheelDown)
                SetZoom(_camera.Zoom.X - 0.1f);
        }
    }

    private void SetZoom(float zoom)
    {
        if (_camera is null) return;
        var z = Math.Clamp(zoom, MinZoom, MaxZoom);
        _camera.Zoom = new Vector2(z, z);
    }

    private void ClampToRoom()
    {
        GlobalPosition = new Vector2(
            Math.Clamp(GlobalPosition.X, _roomCentre.X - RoomHalfPx, _roomCentre.X + RoomHalfPx),
            Math.Clamp(GlobalPosition.Y, _roomCentre.Y - RoomHalfPx, _roomCentre.Y + RoomHalfPx));
    }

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
        ClampToRoom();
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
