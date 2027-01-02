using VesperInquest.Core;

static class GridExplorePickTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Grid Stage4 Grid-INV-39 PickExplore diamond actor, upper-body steal, floor last", () =>
        {
            var rooms = GridTestSupport.Rooms();
            var layout = IsoRoomCatalog.Resolve(rooms, null, null, "Safe House", safehouse: true);
            var view = IsoRoomCatalog.BuildSafehouseView(layout, [("lead", "Acolyte Vale", "acolyte")]);
            var lead = view.Actors.First(a => a.Id == "lead");
            GridTestSupport.Eq(5, lead.X);
            GridTestSupport.Eq(4, lead.Y);
            var centre = IsoRoomCatalog.Project(lead.X, lead.Y);
            var floor = IsoRoomCatalog.PickExplore(centre.X, centre.Y, view);
            GridTestSupport.True(floor is not null, "floor pick");
            GridTestSupport.Eq(5, floor!.X);
            GridTestSupport.Eq(4, floor.Y);
            GridTestSupport.Eq("lead", floor.ActorId);
            GridTestSupport.Eq(false, floor.HitUpright);
            GridTestSupport.Eq("Acolyte Vale", floor.HoverLabel);

            var upper = IsoRoomCatalog.PickExplore(centre.X, centre.Y - 20f, view);
            GridTestSupport.True(upper is not null, "upper pick");
            GridTestSupport.Eq("lead", upper!.ActorId);
            GridTestSupport.Eq(true, upper.HitUpright);

            var downtime = view.Interactables.First(i => i.Action == "downtime");
            var dc = IsoRoomCatalog.Project(downtime.X, downtime.Y);
            var hot = IsoRoomCatalog.PickExplore(dc.X, dc.Y, view);
            GridTestSupport.Eq(downtime.X, hot!.X);
            GridTestSupport.Eq(downtime.Y, hot.Y);
            GridTestSupport.Eq(downtime.Id, hot.InteractableId);
            GridTestSupport.Eq(false, hot.HitUpright);
            GridTestSupport.Eq("Downtime board", hot.HoverLabel);

            GridTestSupport.True(IsoRoomCatalog.PickExplore(0f, 0f, new IsoRoomView { Width = 0, Height = 0 }) is null,
                "empty view");
            GridTestSupport.True(!IsoRoomCatalog.TryPick(0f, 0f, new IsoRoomView { Width = 0, Height = 0 }, out _, out _),
                "TryPick empty");
            GridTestSupport.True(IsoRoomCatalog.PickExplore(4000f, 4000f, view) is null, "off board");
        });

        Test("Grid Stage4 Grid-INV-39 front upper body steals a neighbour diamond interactable", () =>
        {
            var view = GridTestSupport.OpenRoom(8, 8);
            view.Interactables.Add(new IsoRoomInteractable { Id = "desk", Kind = "hotspot", Label = "Desk", X = 3, Y = 3 });
            view.Actors.Add(GridTestSupport.Actor("lead", "Acolyte Vale", "retinue", 3, 4));
            GridTestSupport.True(IsoMath.ContainsDiamond(-20f, 94f, 3, 3), "click still inside desk diamond");
            GridTestSupport.True(IsoRoomCatalog.OnUpperBody(-20f, 94f, 3, 4), "click on front upper body");
            var pick = IsoRoomCatalog.PickExplore(-20f, 94f, view);
            GridTestSupport.True(pick is not null, "steal pick");
            GridTestSupport.Eq(3, pick!.X);
            GridTestSupport.Eq(4, pick.Y);
            GridTestSupport.Eq("lead", pick.ActorId);
            GridTestSupport.Eq(true, pick.HitUpright);
            GridTestSupport.Eq("Acolyte Vale", pick.HoverLabel);
            var floor = IsoRoomCatalog.PickExplore(0f, 96f, view);
            GridTestSupport.Eq("desk", floor!.InteractableId);
            GridTestSupport.Eq(false, floor.HitUpright);
        });

        Test("Grid Stage4 Grid-INV-40 OnUpperBody strict edges; diamond top is floor", () =>
        {
            var centre = IsoMath.TileToScreen(2, 2);
            GridTestSupport.True(IsoRoomCatalog.OnUpperBody(centre.X, centre.Y - 20f, 2, 2), "inside");
            GridTestSupport.True(!IsoRoomCatalog.OnUpperBody(centre.X, centre.Y - 16f, 2, 2), "top edge excluded");
            GridTestSupport.True(IsoRoomCatalog.OnUpperBody(centre.X, centre.Y - 16.01f, 2, 2), "just above top");
            GridTestSupport.True(!IsoRoomCatalog.OnUpperBody(centre.X, centre.Y - 32f, 2, 2), "upper exclusive");
            GridTestSupport.True(IsoRoomCatalog.OnUpperBody(centre.X, centre.Y - 31.99f, 2, 2), "just below top cap");
            GridTestSupport.True(IsoRoomCatalog.OnUpperBody(centre.X + 12f, centre.Y - 20f, 2, 2), "half width inclusive");
            GridTestSupport.True(!IsoRoomCatalog.OnUpperBody(centre.X + 12.01f, centre.Y - 20f, 2, 2), "past half width");
            GridTestSupport.Eq(12f, IsoRoomCatalog.UpperBodyHalfWidth);
            GridTestSupport.Eq(32f, IsoRoomCatalog.UpperBodyTop);
            GridTestSupport.True(IsoRoomCatalog.ContainsActorHit(centre.X, centre.Y, 2, 2), "actor box centre");
            GridTestSupport.True(IsoRoomCatalog.ContainsActorHit(centre.X + 38f, centre.Y, 2, 2), "actor box edge");
            GridTestSupport.True(!IsoRoomCatalog.ContainsActorHit(centre.X + 38.01f, centre.Y, 2, 2), "actor box outside");
            GridTestSupport.Eq(38f, IsoRoomCatalog.ActorHitHalfWidth);
            GridTestSupport.Eq(32f, IsoRoomCatalog.ActorHitTop);
            GridTestSupport.Eq(30f, IsoRoomCatalog.ActorHitBottom);
        });

        Test("Grid Stage4 Grid-INV-41 HoverLabelFor priority npc, interactable, actor, prop, tile", () =>
        {
            var view = GridTestSupport.OpenRoom();
            view.Actors.Add(GridTestSupport.Actor("npc:x", "Magister Ivelle", "npc", 2, 2));
            view.Interactables.Add(new IsoRoomInteractable { Id = "i", Label = "Talk", X = 2, Y = 2 });
            view.Props.Add(new IsoRoomProp { Id = "p", Label = "Crate", X = 2, Y = 2 });
            view.TileAt(2, 2)!.HoverText = "tile";
            GridTestSupport.Eq("Magister Ivelle", IsoRoomCatalog.HoverLabelFor(view, 2, 2, propLabel: "Crate"));
            view.Actors[0].Kind = "retinue";
            GridTestSupport.Eq("Talk", IsoRoomCatalog.HoverLabelFor(view, 2, 2, propLabel: "Crate"));
            view.Interactables.Clear();
            GridTestSupport.Eq("Magister Ivelle", IsoRoomCatalog.HoverLabelFor(view, 2, 2, propLabel: "Crate"));
            view.Actors.Clear();
            GridTestSupport.Eq("Crate", IsoRoomCatalog.HoverLabelFor(view, 2, 2, propLabel: "Crate"));
            GridTestSupport.Eq("tile", IsoRoomCatalog.HoverLabelFor(view, 2, 2));
            GridTestSupport.Eq("", IsoRoomCatalog.HoverLabelFor(view, 3, 3));
        });

        Test("Grid Stage4 Grid-INV-55 InteractableAt returns the first interactable on the tile", () =>
        {
            var view = GridTestSupport.OpenRoom();
            view.Interactables.Add(new IsoRoomInteractable { Id = "first", X = 3, Y = 3, Label = "A" });
            view.Interactables.Add(new IsoRoomInteractable { Id = "second", X = 3, Y = 3, Label = "B" });
            GridTestSupport.Eq("first", view.InteractableAt(3, 3)!.Id);
            GridTestSupport.True(view.InteractablesAt(3, 3).Select(i => i.Id).SequenceEqual(["first", "second"]),
                "duplicates remain");
            GridTestSupport.True(view.InteractableAt(1, 1) is null, "empty tile");
            GridTestSupport.Eq(3, view.TileAt(3, 3)!.X);
        });

        return tests;
    }
}
