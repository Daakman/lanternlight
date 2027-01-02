using Godot;
using VesperInquest.Core;
using System.Linq;
using System.Threading.Tasks;

/// <summary>Board geometry, Y-sort, token positions, picks, labels.</summary>
static class RendererBoardTests
{
    public static async Task BattleGeometry(RendererHarness h)
    {
        var ui = h.Ui;
        var sorted = ui.Board.GetNode<Node2D>("SortedProps");
        RendererAssert.True(!ui.Board.YSortEnabled, "tactical board itself is not Y-sorted");
        RendererAssert.True(sorted.YSortEnabled, "SortedProps is Y-sorted");
        var order = ui.Board.View.DrawOrder;
        RendererAssert.Eq(18 * 12, order.Count, "warehouse draw order count");
        RendererAssert.Eq((0, 0), order[0], "draw 0");
        RendererAssert.Eq((0, 1), order[1], "draw 1");
        RendererAssert.Eq((1, 0), order[2], "draw 2");
        RendererAssert.Eq((0, 2), order[3], "draw 3");

        AssertUnit(h, "knife_1", 8, 1, 224f, 144f);
        AssertUnit(h, "knife_2", 10, 1, 288f, 176f);
        AssertUnit(h, "acolyte_1", 3, 10, -224f, 208f);
        AssertUnit(h, "acolyte_2", 5, 10, -160f, 240f);

        var props = ui.Board.View.Tiles.Count(t => t.Impassable || t.HalfCover || t.FullCover);
        RendererAssert.Eq(76, props, "warehouse prop tile count");
        RendererAssert.Eq(76, sorted.GetChildren().OfType<IsoProp2D>().Count(), "bound prop nodes");

        RendererAssert.True(ui.Board.TryPick(new Vector2(224f, 144f), out var px, out var py), "pick knife_1");
        RendererAssert.Eq(8, px);
        RendererAssert.Eq(1, py);
        ui.Board.SetHover(8, 1);
        RendererAssert.True(ui.Board.HoverText.Contains("(8, 1)", StringComparison.Ordinal), "hover text tile");
        var hiddenBoard = new TacticalBoard2D { Visible = false };
        h.Ui.AddChild(hiddenBoard);
        await h.Frames(1);
        hiddenBoard.Bind(ui.Board.View);
        var clicked = false;
        hiddenBoard.TileClicked += (_, _) => clicked = true;
        hiddenBoard._UnhandledInput(new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left, Position = new Vector2(224f, 144f) });
        RendererAssert.True(!clicked, "Renderer-INV-39 hidden board ignores click");
        hiddenBoard.QueueFree();

        var token = h.UnitToken("knife_1");
        var canvas = token.GetGlobalTransformWithCanvas() * Vector2.Zero;
        RendererAssert.Vec(768f, 280f, canvas, "knife_1 canvas at 1280x720");

        foreach (var size in new[] { new Vector2I(1920, 1080), new Vector2I(800, 600), new Vector2I(640, 360), new Vector2I(1280, 720) })
        {
            DisplayServer.WindowSetSize(size);
            await h.Frames(3);
            var view = ui.GetViewport().GetVisibleRect().Size;
            RendererAssert.Near(1280f, view.X, "stretch keep viewport width at " + size.X);
            RendererAssert.Near(720f, view.Y, "stretch keep viewport height at " + size.Y);
            var again = h.UnitToken("knife_1").GetGlobalTransformWithCanvas() * Vector2.Zero;
            RendererAssert.Vec(768f, 280f, again, "knife_1 canvas stays put at window " + size.X + "x" + size.Y);
            RendererAssert.Vec(224f, 144f, h.UnitToken("knife_1").Position, "knife_1 board pos at " + size.X);
        }
    }

    public static async Task ExploreGeometry(RendererHarness h)
    {
        await h.EnterCase();
        var ui = h.Ui;
        RendererAssert.Eq(ShellScreen.Case, h.Shell.Screen, "case screen");
        RendererAssert.True(ui.ExploreVisible, "Renderer-INV-13 case shows exploration");
        RendererAssert.True(!ui.BoardVisible, "case hides tactical board");
        RendererAssert.Eq("Case File", h.OverlayStatus().Text, "case status title");
        RendererAssert.Eq("magister_study", ui.Explore.View.RoomId, "study room");
        RendererAssert.Eq(12, ui.Explore.View.Width, "study width");
        RendererAssert.Eq(10, ui.Explore.View.Height, "study height");
        RendererAssert.Eq("timber", ui.Explore.View.Floor, "study floor");
        RendererAssert.Eq(3, ui.Explore.TokenCount, "study tokens");
        RendererAssert.Eq(4, ui.Explore.InteractableCount, "study interactables");
        RendererAssert.Eq("LabelLayer", ui.Explore.GetChild(ui.Explore.GetChildCount() - 1).Name.ToString(), "Renderer-INV-40 label layer last");
        var sorted = ui.Explore.GetNode<Node2D>("SortedRoom");
        RendererAssert.True(sorted.YSortEnabled, "SortedRoom Y-sort");
        RendererAssert.True(!ui.Explore.YSortEnabled, "explore board not Y-sorted");

        AssertActor(h, "npc:ivelle", 6, 2, 128f, 128f);
        AssertActor(h, "npc:bren", 9, 7, 64f, 256f);
        AssertActor(h, "acolyte_vale_1", 6, 5, 32f, 176f);
        RendererAssert.Eq("8f6fb8", IsoRoomCatalog.NpcBodyColor("npc:ivelle", "Magister Ivelle"), "Ivelle token colour");
        RendererAssert.Eq("d1666b", IsoRoomCatalog.NpcBodyColor("npc:bren", "Acolyte Bren"), "Bren token colour");
        RendererAssert.Eq("3f6b45", IsoRoomCatalog.RetinueBodyColorHex, "retinue colour");

        RendererAssert.Eq("acolyte_vale_1", ui.SelectedWalkerId, "Renderer-INV-29 default walker");
        RendererAssert.Eq((6, 5), ui.WalkerTile, "walker tile");
        RendererAssert.True(!ui.MapClickBlocked(), "Renderer-INV-50 fresh case MapClickBlocked");
        RendererAssert.Eq("", ui.FirstBlockingFullRect(), "fresh case no blocking rect");

        var upright = ui.ExploreActorUprightPoint("Magister Ivelle");
        RendererAssert.Vec(128f, 108f, upright, "Renderer-INV-57 Ivelle upright");
        RendererAssert.Vec(0f, 0f, ui.ExploreActorUprightPoint("No Such Person"), "Renderer-INV-57 missing name");
        var pick = ui.Explore.Pick(new Vector2(128f, 128f));
        RendererAssert.True(pick is not null, "explore pick centre");
        RendererAssert.Eq("npc:ivelle", pick!.ActorId, "pick Ivelle");
        RendererAssert.Eq(6, pick.X);
        RendererAssert.Eq(2, pick.Y);

        RendererAssert.Eq(1, ui.Explore.DrawnExitLabels.Count, "one exit plate");
        var exit = ui.Explore.DrawnExitLabels[0];
        RendererAssert.Eq(6, exit.X);
        RendererAssert.Eq(9, exit.Y);
        RendererAssert.Eq("Depart for Pier Nine", exit.Text, "Renderer-INV-42 Concise exit text");
        RendererAssert.True(!exit.Text.Contains('['), "exit text has no travel tag");
        RendererAssert.Eq(1, ui.Explore.DrawnLabelPlates.Count, "exit plate only");

        ui.Explore.SetHover(6, 9);
        RendererAssert.Eq(1, ui.Explore.DrawnExitLabels.Count, "hovered exit still one exit label");
        RendererAssert.Eq(1, ui.Explore.DrawnLabelPlates.Count, "Renderer-INV-41 hover plate suppressed on exit");
        ui.Explore.SetHover(6, 5);
        RendererAssert.True(!ui.Explore.HoverHighlightsBackgroundTile, "hovering retinue does not highlight floor");
        ui.Explore.SetHover(6, 2);
        RendererAssert.True(!ui.Explore.HoverHighlightsBackgroundTile, "hovering Ivelle does not highlight floor");
        ui.Explore.SetHover(1, 1);
        RendererAssert.True(ui.Explore.HoverHighlightsBackgroundTile, "empty tile hover highlights floor");
        var hoverLabel = IsoRoomCatalog.HoverLabelFor(ui.Explore.View, 6, 2);
        RendererAssert.True(!string.IsNullOrWhiteSpace(hoverLabel), "Ivelle hover label");
        ui.Explore.SetHoverPick(ui.Explore.Pick(new Vector2(128f, 128f)));
        RendererAssert.True(ui.Explore.DrawnLabelPlates.Count >= 2, "hover plate added off-exit");
    }

    static void AssertUnit(RendererHarness h, string id, int x, int y, float sx, float sy)
    {
        var token = h.UnitToken(id);
        RendererAssert.Eq(x, token.TileX, id + " TileX");
        RendererAssert.Eq(y, token.TileY, id + " TileY");
        RendererAssert.Vec(sx, sy, token.Position, id + " position");
    }

    static void AssertActor(RendererHarness h, string id, int x, int y, float sx, float sy)
    {
        var token = h.ExploreToken(id);
        RendererAssert.Eq(x, token.TileX, id + " TileX");
        RendererAssert.Eq(y, token.TileY, id + " TileY");
        RendererAssert.Vec(sx, sy, token.Position, id + " position");
    }
}
