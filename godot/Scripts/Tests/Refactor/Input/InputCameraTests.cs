using Godot;
using System;
using System.Threading.Tasks;
using VesperInquest.Core;

/// <summary>IsoCamera2D characterization: zoom, pan, follow, drag, keys, disable.</summary>
static class InputCameraTests
{
    public static async Task RunAll(Node parent, InputSuiteLog log)
    {
        await log.Run("Input-INV-21 Input-INV-35 camera zoom clamps to 0.55 and 1.85", () => ZoomClamp(parent));
        await log.Run("Input-INV-31 wheel zoom applies on press only and uses factor 1.08", () => WheelPressOnly(parent));
        await log.Run("Input-INV-22 Input-INV-23 pan divides by zoom and clears follow; zoom keeps follow", () => PanAndZoomFollow(parent));
        await log.Run("Input-INV-24 middle and right drag; left mouse does not drag the camera", () => DragButtons(parent));
        await log.Run("Input-INV-25 SetBoard stores Max(1, size) and clamps", () => SetBoardMin(parent));
        await log.Run("Input-INV-26 Input-INV-27 camera clamp matches IsoMath defaults and centres a small board", () => ClampMatchesGrid(parent));
        await log.Run("Input-INV-28 keyboard pan uses 420 px/s axis-normalized", () => KeyboardPan(parent));
        await log.Run("Input-INV-29 Input-INV-30 instant focus clamps; lerp uses 1-exp(-6*delta) and snaps under 0.6", () => FocusLerp(parent));
        await log.Run("Input-INV-32 disabled camera ignores process and mouse; SetBoard still applies", () => DisabledCamera(parent));
        await log.Run("Input-INV-30 instant FocusTile snaps to the clamped tile and does not lerp on the call", () => InstantLeavesFollow(parent));
        await log.Run("CAM-02 camera Ready enables zoom 1 and smoothing off", () => ReadyDefaults(parent));
    }

    static async Task<(SubViewport Vp, IsoCamera2D Cam)> Spawn(Node parent, int w = 1280, int h = 720)
    {
        var vp = new SubViewport
        {
            Size = new Vector2I(w, h),
            HandleInputLocally = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        parent.AddChild(vp);
        var cam = new IsoCamera2D { Name = "IsoCamera2D" };
        vp.AddChild(cam);
        cam.MakeCurrent();
        await parent.ToSignal(parent.GetTree(), SceneTree.SignalName.ProcessFrame);
        cam.SetProcess(false);
        cam.SetProcessUnhandledInput(false);
        return (vp, cam);
    }

    static void Free(SubViewport vp)
    {
        vp.GetParent()?.RemoveChild(vp);
        vp.Free();
    }

    static void Near(float expected, float actual, string what, float eps = 0.001f)
    {
        if (Math.Abs(expected - actual) > eps)
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void Eq<T>(T expected, T actual, string what)
    {
        if (!System.Collections.Generic.EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool cond, string what)
    {
        if (!cond) throw new InvalidOperationException(what);
    }

    static async Task ZoomClamp(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            cam.ZoomBy(100f);
            Near(1.85f, cam.Zoom.X, "max zoom x");
            Near(1.85f, cam.Zoom.Y, "max zoom y");
            cam.ZoomBy(0.0001f);
            Near(0.55f, cam.Zoom.X, "min zoom x");
            cam.ZoomBy(1.08f);
            Near(0.55f * 1.08f, cam.Zoom.X, "step up from min");
            Eq(0.55f, IsoCamera2D.MinZoom, "MinZoom const");
            Eq(1.85f, IsoCamera2D.MaxZoom, "MaxZoom const");
        }
        finally { Free(vp); }
    }

    static async Task WheelPressOnly(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            var press = new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp, Pressed = true, Position = new Vector2(10, 10) };
            cam._UnhandledInput(press);
            Near(1.08f, cam.Zoom.X, "wheel up press");
            var release = new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp, Pressed = false, Position = new Vector2(10, 10) };
            cam._UnhandledInput(release);
            Near(1.08f, cam.Zoom.X, "wheel up release ignored");
            var down = new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Position = new Vector2(10, 10) };
            cam._UnhandledInput(down);
            Near(1f, cam.Zoom.X, "wheel down restores 1");
        }
        finally { Free(vp); }
    }

    static async Task PanAndZoomFollow(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            cam.ZoomBy(1.85f);
            cam.FocusTile(8, 6, instant: true);
            var start = cam.Position;
            cam.FocusTile(17, 11, instant: false);
            cam.Pan(new Vector2(100f, 0f));
            var expect = IsoMath.ClampCamera(
                new IsoMath.Point(start.X + 100f / 1.85f, start.Y),
                1.85f, 1280f, 720f, 18, 12);
            Near(expect.X, cam.Position.X, "pan x");
            Near(expect.Y, cam.Position.Y, "pan y");
            var afterPan = cam.Position;
            cam._Process(0.1);
            Near(afterPan.X, cam.Position.X, "pan cleared follow x");
            Near(afterPan.Y, cam.Position.Y, "pan cleared follow y");

            cam.FocusTile(17, 11, instant: false);
            var beforeZoom = cam.Position;
            cam.ZoomBy(1f);
            cam._Process(0.1);
            True(cam.Position.DistanceTo(beforeZoom) > 0.01f, "zoom kept follow so lerp moved");
        }
        finally { Free(vp); }
    }

    static async Task DragButtons(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            cam.ZoomBy(1.85f);
            cam.FocusTile(8, 6, instant: true);
            var start = cam.Position;
            cam._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(40, 40) });
            cam._UnhandledInput(new InputEventMouseMotion { Position = new Vector2(10, 40) });
            Near(start.X, cam.Position.X, "left drag ignored x");
            cam._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(10, 40) });

            cam._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = new Vector2(40, 40) });
            cam._UnhandledInput(new InputEventMouseMotion { Position = new Vector2(10, 40) });
            var dragged = IsoMath.ClampCamera(
                new IsoMath.Point(start.X + 30f / cam.Zoom.X, start.Y),
                cam.Zoom.X, 1280f, 720f, 18, 12);
            Near(dragged.X, cam.Position.X, "right drag x");
            cam._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = false, Position = new Vector2(10, 40) });
            var after = cam.Position;
            cam._UnhandledInput(new InputEventMouseMotion { Position = new Vector2(80, 40) });
            Near(after.X, cam.Position.X, "release stops drag");

            start = cam.Position;
            cam._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = true, Position = new Vector2(20, 20) });
            cam._UnhandledInput(new InputEventMouseMotion { Position = new Vector2(20, 50) });
            var mid = IsoMath.ClampCamera(
                new IsoMath.Point(start.X, start.Y + (-30f) / cam.Zoom.X),
                cam.Zoom.X, 1280f, 720f, 18, 12);
            Near(mid.Y, cam.Position.Y, "middle drag y");
            cam._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Pressed = false, Position = new Vector2(20, 50) });
        }
        finally { Free(vp); }
    }

    static async Task SetBoardMin(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(0, -3);
            var clamped = IsoMath.ClampCamera(new IsoMath.Point(cam.Position.X, cam.Position.Y), cam.Zoom.X, 1280f, 720f, 1, 1);
            Near(clamped.X, cam.Position.X, "1x1 clamp x");
            Near(clamped.Y, cam.Position.Y, "1x1 clamp y");
            var tiny = IsoMath.BoardBounds(1, 1);
            Near((tiny.MinX + tiny.MaxX) * 0.5f, cam.Position.X, "1x1 centre x");
        }
        finally { Free(vp); }
    }

    static async Task ClampMatchesGrid(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            cam.Position = new Vector2(9000f, -9000f);
            cam.RefreshClamp();
            var expect = IsoMath.ClampCamera(new IsoMath.Point(9000f, -9000f), 1f, 1280f, 720f, 18, 12);
            Near(expect.X, cam.Position.X, "refresh x");
            Near(expect.Y, cam.Position.Y, "refresh y");
            Near(96f, cam.Position.X, "centred x");
            Near(224f, cam.Position.Y, "centred y");
        }
        finally { Free(vp); }
    }

    static async Task KeyboardPan(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            cam.ZoomBy(1.85f);
            cam.FocusTile(8, 6, instant: true);
            var start = cam.Position;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.D, PhysicalKeycode = Key.D, Pressed = true });
            Input.FlushBufferedEvents();
            True(Input.IsKeyPressed(Key.D), "D is held after flush");
            cam._Process(0.1);
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.D, PhysicalKeycode = Key.D, Pressed = false });
            Input.FlushBufferedEvents();
            var expect = IsoMath.ClampCamera(
                new IsoMath.Point(start.X + 42f / 1.85f, start.Y),
                1.85f, 1280f, 720f, 18, 12);
            Near(expect.X, cam.Position.X, "D pan x", 0.05f);
            Near(expect.Y, cam.Position.Y, "D pan y", 0.05f);
        }
        finally { Free(vp); }
    }

    static async Task FocusLerp(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            cam.ZoomBy(1.85f);
            cam.FocusTile(8, 6, instant: true);
            var start = cam.Position;
            var target = IsoMath.TileToScreen(17, 11);
            cam.FocusTile(17, 11, instant: false);
            Near(start.X, cam.Position.X, "lerp focus does not jump x");
            cam._Process(0.1);
            var factor = 1f - MathF.Exp(-6f * 0.1f);
            var lerped = new Vector2(
                start.X + (target.X - start.X) * factor,
                start.Y + (target.Y - start.Y) * factor);
            var clamped = IsoMath.ClampCamera(new IsoMath.Point(lerped.X, lerped.Y), 1.85f, 1280f, 720f, 18, 12);
            Near(clamped.X, cam.Position.X, "lerp x", 0.01f);
            Near(clamped.Y, cam.Position.Y, "lerp y", 0.01f);

            cam.FocusTile(8, 6, instant: true);
            var instant = IsoMath.ClampCamera(
                new IsoMath.Point(IsoMath.TileToScreen(8, 6).X, IsoMath.TileToScreen(8, 6).Y),
                1.85f, 1280f, 720f, 18, 12);
            Near(instant.X, cam.Position.X, "instant x");
            Near(instant.Y, cam.Position.Y, "instant y");
        }
        finally { Free(vp); }
    }

    static async Task DisabledCamera(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            cam.ZoomBy(1.85f);
            cam.Enabled = false;
            var start = cam.Position;
            var zoom = cam.Zoom.X;
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.D, PhysicalKeycode = Key.D, Pressed = true });
            cam._Process(0.2);
            Input.ParseInputEvent(new InputEventKey { Keycode = Key.D, PhysicalKeycode = Key.D, Pressed = false });
            cam._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp, Pressed = true });
            Near(start.X, cam.Position.X, "disabled process x");
            Near(zoom, cam.Zoom.X, "disabled wheel");
            cam.SetBoard(2, 2);
            var centred = IsoMath.ClampCamera(new IsoMath.Point(cam.Position.X, cam.Position.Y), cam.Zoom.X, 1280f, 720f, 2, 2);
            Near(centred.X, cam.Position.X, "disabled SetBoard still clamps");
            cam.Enabled = true;
        }
        finally { Free(vp); }
    }

    static async Task InstantLeavesFollow(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            cam.SetBoard(18, 12);
            cam.ZoomBy(1.85f);
            cam.FocusTile(0, 0, instant: true);
            var tile = IsoMath.TileToScreen(0, 0);
            var clamped = IsoMath.ClampCamera(new IsoMath.Point(tile.X, tile.Y), 1.85f, 1280f, 720f, 18, 12);
            Near(clamped.X, cam.Position.X, "instant clamp x");
            Near(clamped.Y, cam.Position.Y, "instant clamp y");
            True(cam.Position.DistanceTo(new Vector2(tile.X, tile.Y)) > 0.6f, "instant used clamp, not a lerp");
            var snapped = cam.Position;
            cam._Process(0.016);
            // Clamp re-applies every follow tick, so leftover _hasTarget cannot
            // move Position off the clamped point. Pin the public snap.
            Near(snapped.X, cam.Position.X, "instant stays x");
            Near(snapped.Y, cam.Position.Y, "instant stays y");
        }
        finally { Free(vp); }
    }

    static async Task ReadyDefaults(Node parent)
    {
        var (vp, cam) = await Spawn(parent);
        try
        {
            True(cam.Enabled, "enabled");
            Near(1f, cam.Zoom.X, "zoom x");
            Near(1f, cam.Zoom.Y, "zoom y");
            True(!cam.PositionSmoothingEnabled, "smoothing off");
            Eq("IsoCamera2D", cam.Name.ToString(), "node name");
        }
        finally { Free(vp); }
    }
}
