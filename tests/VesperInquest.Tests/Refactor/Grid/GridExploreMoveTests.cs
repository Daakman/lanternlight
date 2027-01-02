using VesperInquest.Core;

static class GridExploreMoveTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Grid Stage4 Grid-INV-33 exploration walkable rejects cover, walls, and other occupants", () =>
        {
            var view = GridTestSupport.OpenRoom();
            view.Actors.Add(GridTestSupport.Actor("lead", "Acolyte Vale", "retinue", 2, 2));
            GridTestSupport.True(IsoExploreMove.IsWalkable(view, 3, 2, "lead"), "open");
            GridTestSupport.True(IsoExploreMove.IsWalkable(view, 2, 2, "lead"), "own tile");
            GridTestSupport.True(!IsoExploreMove.IsWalkable(view, 2, 2, null), "own tile without walker id");
            GridTestSupport.True(!IsoExploreMove.IsWalkable(view, 0, 0, "lead"), "wall");
            GridTestSupport.True(!IsoExploreMove.IsWalkable(view, -1, 2, "lead"), "oob");
            view.TileAt(3, 2)!.HalfCover = true;
            GridTestSupport.True(!IsoExploreMove.IsWalkable(view, 3, 2, "lead"), "half cover blocks walk");
            view.TileAt(3, 2)!.HalfCover = false;
            view.TileAt(3, 2)!.FullCover = true;
            GridTestSupport.True(!IsoExploreMove.IsWalkable(view, 3, 2, "lead"), "full cover blocks walk");
            view.TileAt(3, 2)!.FullCover = false;
            view.Actors.Add(GridTestSupport.Actor("npc", "N", "npc", 3, 2));
            GridTestSupport.True(!IsoExploreMove.IsWalkable(view, 3, 2, "lead"), "occupant blocks");
            GridTestSupport.Eq(4, IsoExploreMove.Chebyshev(2, 5, 5, 1));
            GridTestSupport.True(IsoExploreMove.IsAdjacent(1, 1, 1, 1), "same tile adjacent");
            GridTestSupport.True(IsoExploreMove.IsAdjacent(1, 1, 2, 2), "diag adjacent");
            GridTestSupport.True(!IsoExploreMove.IsAdjacent(1, 1, 3, 1), "distance 2");
        });

        Test("Grid Stage4 Grid-INV-34 INV-35 open corner ignores occupants; diagonal needs both corners", () =>
        {
            var view = GridTestSupport.OpenRoom();
            view.Actors.Add(GridTestSupport.Actor("lead", "Acolyte Vale", "retinue", 1, 1));
            view.Actors.Add(GridTestSupport.Actor("npc", "N", "npc", 2, 1));
            GridTestSupport.True(IsoExploreMove.IsOpenCorner(view, 2, 1), "occupant does not close corner");
            GridTestSupport.True(!IsoExploreMove.IsOpenCorner(view, 0, 1), "wall closes corner");
            view.TileAt(3, 2)!.HalfCover = true;
            GridTestSupport.True(!IsoExploreMove.IsOpenCorner(view, 3, 2), "half cover closes corner");
            GridTestSupport.True(!IsoExploreMove.IsOpenCorner(view, 9, 9), "oob corner");

            var blocked = GridTestSupport.OpenRoom();
            blocked.TileAt(2, 1)!.Impassable = true;
            blocked.TileAt(1, 2)!.Impassable = true;
            blocked.Actors.Add(GridTestSupport.Actor("lead", "L", "retinue", 1, 1));
            GridTestSupport.Eq(0, IsoExploreMove.FindPath(blocked, 1, 1, 2, 2, "lead").Count);
            blocked.TileAt(2, 1)!.Impassable = false;
            var one = IsoExploreMove.FindPath(blocked, 1, 1, 2, 2, "lead");
            GridTestSupport.Seq([(1, 1), (2, 1), (2, 2)], one, "one corner open detour");
            blocked.TileAt(1, 2)!.Impassable = false;
            GridTestSupport.Seq([(1, 1), (2, 2)], IsoExploreMove.FindPath(blocked, 1, 1, 2, 2, "lead"), "both corners open");
        });

        Test("Grid Stage4 Grid-INV-36 explore FindPath uniform cost, empty fail, start==dest even unwalkable", () =>
        {
            var view = GridTestSupport.OpenRoom();
            view.Actors.Add(GridTestSupport.Actor("lead", "L", "retinue", 1, 1));
            GridTestSupport.Seq([(0, 0)], IsoExploreMove.FindPath(view, 0, 0, 0, 0, "lead"), "unwalkable start==dest");
            GridTestSupport.Eq(0, IsoExploreMove.FindPath(view, 1, 1, 0, 0, "lead").Count);
            GridTestSupport.Seq([(1, 1), (2, 1), (3, 1), (4, 1)],
                IsoExploreMove.FindPath(view, 1, 1, 4, 1, "lead"), "east walk");
            GridTestSupport.Seq([(2, 2), (3, 2)],
                IsoExploreMove.FindPath(view, 2, 2, 3, 2, "lead"), "one step");
            view.TileAt(3, 2)!.HalfCover = true;
            GridTestSupport.Eq(0, IsoExploreMove.FindPath(view, 2, 2, 3, 2, "lead").Count);
        });

        Test("Grid Stage4 Grid-INV-37 CanInteract orthogonal, diagonal corners, step-aside exception", () =>
        {
            var view = GridTestSupport.OpenRoom();
            view.Actors.Add(GridTestSupport.Actor("lead", "L", "retinue", 2, 2));
            GridTestSupport.True(IsoExploreMove.CanInteract(view, 2, 2, 3, 2, "lead"), "ortho");
            GridTestSupport.True(IsoExploreMove.CanInteract(view, 2, 2, 3, 3, "lead"), "diag open");
            GridTestSupport.True(!IsoExploreMove.CanInteract(view, 2, 2, 4, 4, "lead"), "far");
            view.TileAt(3, 2)!.HalfCover = true;
            GridTestSupport.True(!IsoExploreMove.CanInteract(view, 2, 2, 3, 3, "lead"), "one closed corner");
            view.Actors.Add(GridTestSupport.Actor("ally", "A", "retinue", 2, 3));
            GridTestSupport.True(IsoExploreMove.CanInteract(view, 2, 2, 3, 3, "lead"), "step-aside ally");
            GridTestSupport.True(IsoExploreMove.CanInteract(view, 2, 2, 3, 3, null), "step-aside null walker");
            view.TileAt(2, 3)!.HalfCover = true;
            GridTestSupport.True(!IsoExploreMove.CanInteract(view, 2, 2, 3, 3, "lead"), "both corners closed");
            var moveView = GridTestSupport.OpenRoom();
            moveView.TileAt(3, 2)!.HalfCover = true;
            moveView.Actors.Add(GridTestSupport.Actor("lead", "L", "retinue", 2, 2));
            moveView.Actors.Add(GridTestSupport.Actor("ally", "A", "retinue", 2, 3));
            GridTestSupport.Seq([(2, 2), (1, 3), (2, 4), (3, 3)],
                IsoExploreMove.FindPath(moveView, 2, 2, 3, 3, "lead"),
                "movement never uses step-aside");
        });

        Test("Grid Stage4 Grid-INV-38 NearestApproach neighbour order then self, first shorter wins", () =>
        {
            var view = GridTestSupport.OpenRoom();
            view.Actors.Add(GridTestSupport.Actor("lead", "L", "retinue", 1, 1));
            view.TileAt(4, 4)!.HalfCover = true;
            var far = IsoExploreMove.NearestApproach(view, 1, 1, 4, 4, "lead");
            GridTestSupport.True(far is not null, "far approach");
            GridTestSupport.Eq((3, 3), far!.Value);
            var adj = IsoExploreMove.NearestApproach(view, 3, 4, 4, 4, "lead");
            GridTestSupport.Eq((3, 4), adj!.Value);
            var onCover = IsoExploreMove.NearestApproach(view, 4, 4, 4, 4, "lead");
            GridTestSupport.Eq((3, 4), onCover!.Value, "standing on unwalkable target leaves");
            view.TileAt(4, 4)!.HalfCover = false;
            var onOpen = IsoExploreMove.NearestApproach(view, 4, 4, 4, 4, "lead");
            GridTestSupport.Eq((4, 4), onOpen!.Value);

            var open = GridTestSupport.OpenRoom();
            open.Actors.Add(GridTestSupport.Actor("lead", "L", "retinue", 2, 2));
            var first = IsoExploreMove.NearestApproach(open, 2, 2, 4, 2, "lead");
            GridTestSupport.Eq((3, 2), first!.Value, "west neighbour of target is first shortest");
        });

        return tests;
    }
}
