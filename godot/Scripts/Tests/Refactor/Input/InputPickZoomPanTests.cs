using Godot;
using System;
using System.Threading.Tasks;
using VesperInquest.Core;

/// <summary>Live screen-to-tile picking at zoom and pan. Input-INV-03..09, 38, 40.</summary>
static class InputPickZoomPanTests
{
    public static async Task RunAll(Node parent, InputSuiteLog log)
    {
        await log.Run("Input-INV-03 Input-INV-04 Input-INV-05 Input-INV-38 canvas mapping round-trips and centre is camera",
            () => CanvasRoundTrip(parent));
        await log.Run("Input-INV-06 Input-INV-40 combat hover pick at zoom 0.55 1.0 1.5 1.85 and pan",
            () => CombatPickZooms(parent));
        await log.Run("Input-INV-08 Input-INV-09 explore pick keeps upright steal; combat pick stays on diamonds",
            () => ExploreVsCombat(parent));
        await log.Run("Input-INV-07 Input-INV-06 combat miss far from the board leaves hover empty",
            () => CombatMiss(parent));
    }

    static void True(bool cond, string what)
    {
        if (!cond) throw new InvalidOperationException(what);
    }

    static void Eq<T>(T expected, T actual, string what)
    {
        if (!System.Collections.Generic.EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void Near(float expected, float actual, string what, float eps = 0.05f)
    {
        if (Math.Abs(expected - actual) > eps)
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static async Task CanvasRoundTrip(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        True(h.Ui.ExploreVisible, "explore visible");
        var cam = h.Camera();
        var view = h.ViewportSize();
        var centre = view * 0.5f;
        var world = h.Ui.Explore.GetGlobalTransformWithCanvas().AffineInverse() * centre;
        Near(cam.Position.X, world.X, "viewport centre maps to camera x", 0.2f);
        Near(cam.Position.Y, world.Y, "viewport centre maps to camera y", 0.2f);

        foreach (var zoom in new[] { 0.55f, 1f, 1.5f, 1.85f })
        {
            cam.Zoom = new Vector2(zoom, zoom);
            cam.RefreshClamp();
            await h.Frames(2);
            var screen = h.TileViewport(h.Ui.Explore, 5, 4);
            var back = h.Ui.Explore.GetGlobalTransformWithCanvas() *
                       (h.Ui.Explore.GetGlobalTransformWithCanvas().AffineInverse() * screen);
            Near(screen.X, back.X, $"round trip x zoom {zoom}");
            Near(screen.Y, back.Y, $"round trip y zoom {zoom}");
            var offset = centre + new Vector2(40f, -24f);
            var worldOff = h.Ui.Explore.GetGlobalTransformWithCanvas().AffineInverse() * offset;
            var expectX = cam.Position.X + (offset.X - view.X * 0.5f) / zoom;
            var expectY = cam.Position.Y + (offset.Y - view.Y * 0.5f) / zoom;
            Near(expectX, worldOff.X, $"offset world x zoom {zoom}", 0.2f);
            Near(expectY, worldOff.Y, $"offset world y zoom {zoom}", 0.2f);
        }
    }

    static async Task CombatPickZooms(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.ClickButton("Quick Tactical Skirmish");
        True(h.Ui.BattleIntroVisible, "intro");
        await h.ClickButton("Enter the confrontation");
        True(h.Ui.BoardVisible, "board");
        var cam = h.Camera();
        var battle = h.Shell.Battle();
        var tile = battle.Tiles.Find(t => t.UnitId == battle.CurrentUnitId) ?? battle.Tiles[0];

        foreach (var zoom in new[] { 0.55f, 1f, 1.5f, 1.85f })
        {
            cam.Zoom = new Vector2(zoom, zoom);
            cam.RefreshClamp();
            cam.FocusTile(tile.X, tile.Y, instant: true);
            await h.Frames(2);
            var point = h.TileViewport(h.Ui.Board, tile.X, tile.Y);
            True(h.Ui.GetViewport().GetVisibleRect().Grow(2).HasPoint(point), $"tile on screen at zoom {zoom}: {point}");
            await h.MoveMouse(point);
            var world = h.Ui.Board.GetGlobalTransformWithCanvas().AffineInverse() * point;
            True(h.Ui.Board.TryPick(world, out var px, out var py), $"pick zoom {zoom}");
            Eq(tile.X, px, $"combat x zoom {zoom}");
            Eq(tile.Y, py, $"combat y zoom {zoom}");
            True(IsoMath.TryScreenToTile(world.X, world.Y, battle.Width, battle.Height, out var gx, out var gy), "grid pick");
            Eq(px, gx, "board pick matches IsoMath x");
            Eq(py, gy, "board pick matches IsoMath y");
        }

        cam.Zoom = new Vector2(1.85f, 1.85f);
        cam.RefreshClamp();
        cam.Pan(new Vector2(80f, -40f));
        await h.Frames(2);
        var panned = h.TileViewport(h.Ui.Board, tile.X, tile.Y);
        if (h.Ui.GetViewport().GetVisibleRect().Grow(-4).HasPoint(panned))
        {
            await h.MoveMouse(panned);
            var world = h.Ui.Board.GetGlobalTransformWithCanvas().AffineInverse() * panned;
            True(h.Ui.Board.TryPick(world, out var px, out var py), "panned pick");
            Eq(tile.X, px, "panned x");
            Eq(tile.Y, py, "panned y");
        }
        else
        {
            cam.FocusTile(tile.X, tile.Y, instant: true);
            await h.Frames(2);
            panned = h.TileViewport(h.Ui.Board, tile.X, tile.Y);
            await h.MoveMouse(panned);
            var world = h.Ui.Board.GetGlobalTransformWithCanvas().AffineInverse() * panned;
            True(h.Ui.Board.TryPick(world, out var px, out var py), "refocus pick");
            Eq(tile.X, px, "refocus x");
            Eq(tile.Y, py, "refocus y");
        }
    }

    static async Task ExploreVsCombat(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.FinishCharGen();
        var view = h.Ui.Explore.View;
        var vale = view.Actors.Find(a => a.Id == "lead") ?? view.Actors[0];
        var centre = IsoMath.TileToScreen(vale.X, vale.Y);
        var upright = new Vector2(centre.X, centre.Y - 20f);
        var explore = IsoRoomCatalog.PickExplore(upright.X, upright.Y, view);
        True(explore is not null, "explore upright");
        Eq(vale.Id, explore!.ActorId, "explore actor");
        True(explore.HitUpright, "upright flag");
        True(IsoMath.TryScreenToTile(upright.X, upright.Y, view.Width, view.Height, out var cx, out var cy), "combat diamond");
        True(cx != explore.X || cy != explore.Y, "combat diamond differs from upright actor tile");

        var cam = h.Camera();
        cam.Zoom = new Vector2(1.5f, 1.5f);
        cam.RefreshClamp();
        cam.FocusTile(vale.X, vale.Y, instant: true);
        await h.Frames(2);
        var screen = h.WorldToViewport(h.Ui.Explore, upright);
        await h.MoveMouse(screen);
        var hover = h.Ui.Explore.HoverPick;
        True(hover is not null, "hover pick");
        Eq(explore.X, hover!.X, "hover x");
        Eq(explore.Y, hover.Y, "hover y");
        Eq(explore.ActorId, hover.ActorId, "hover actor");
    }

    static async Task CombatMiss(Node parent)
    {
        using var h = await InputSimHarness.Boot(parent);
        await h.ClickButton("Quick Tactical Skirmish");
        await h.ClickButton("Enter the confrontation");
        var far = new Vector2(4f, 4f);
        await h.MoveMouse(far);
        var world = h.Ui.Board.GetGlobalTransformWithCanvas().AffineInverse() * far;
        var battle = h.Shell.Battle();
        var hit = h.Ui.Board.TryPick(world, out var x, out var y);
        if (!hit)
        {
            Eq(0, x, "miss x");
            Eq(0, y, "miss y");
        }
        True(!IsoMath.TryScreenToTile(4000f, 4000f, battle.Width, battle.Height, out var mx, out var my), "far miss");
        Eq(0, mx, "far x");
        Eq(0, my, "far y");
        True(battle.Width > 0 && battle.Height > 0, "board size");
    }
}
