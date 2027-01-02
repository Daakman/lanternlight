using VesperInquest.Core;

static class GridPickDecisionTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        IsoRoomView PartyRoom()
        {
            var view = GridTestSupport.OpenRoom();
            view.Actors.Add(GridTestSupport.Actor("lead", "Acolyte Vale", "retinue", 3, 3));
            view.Actors.Add(GridTestSupport.Actor("bren", "Acolyte Bren", "retinue", 4, 3));
            return view;
        }

        ExplorePickDecision Decide(IsoRoomView view, IsoRoomPick pick, bool hasActions = false, bool isWalking = false) =>
            ExplorePickDecider.Decide(view, pick, view.Actors.FirstOrDefault(a => a.Id == "lead"), hasActions, isWalking);

        Test("Grid Stage4 Grid-INV-50 decision strings and queue-while-walking first", () =>
        {
            GridTestSupport.Eq("Can't reach that.", ExplorePickDecider.UnreachableMessage);
            GridTestSupport.Eq("Acolyte Bren is with the retinue.", ExplorePickDecider.RetinueNote("Acolyte Bren"));
            var view = PartyRoom();
            var queued = Decide(view, new IsoRoomPick { X = 4, Y = 3, ActorId = "bren" }, isWalking: true);
            GridTestSupport.Eq(ExplorePickAction.QueuePick, queued.Action);
            GridTestSupport.True(queued.Message is null, "queue message");
            GridTestSupport.True(queued.Destination is null, "queue dest");
            var noWalkerWalk = ExplorePickDecider.Decide(view, new IsoRoomPick { X = 1, Y = 1 }, null, false, true);
            GridTestSupport.Eq(ExplorePickAction.QueuePick, noWalkerWalk.Action);
            var noWalker = ExplorePickDecider.Decide(view, new IsoRoomPick { X = 1, Y = 1 }, null, false, false);
            GridTestSupport.Eq(ExplorePickAction.None, noWalker.Action);
        });

        Test("Grid Stage4 Grid-INV-50 retinue note, self click, action priority", () =>
        {
            var view = PartyRoom();
            var note = Decide(view, new IsoRoomPick { X = 4, Y = 3, ActorId = "bren" });
            GridTestSupport.Eq(ExplorePickAction.ShowNotice, note.Action);
            GridTestSupport.Eq("Acolyte Bren is with the retinue.", note.Message);
            var byTile = Decide(view, new IsoRoomPick { X = 4, Y = 3 });
            GridTestSupport.Eq("Acolyte Bren is with the retinue.", byTile.Message);
            var self = Decide(view, new IsoRoomPick { X = 3, Y = 3, ActorId = "lead" });
            GridTestSupport.Eq(ExplorePickAction.None, self.Action);
            var action = Decide(view, new IsoRoomPick { X = 4, Y = 3, ActorId = "bren" }, hasActions: true);
            GridTestSupport.Eq(ExplorePickAction.OpenPopup, action.Action);
        });

        Test("Grid Stage4 Grid-INV-50 walk, popup, unreachable, and WalkToInteract destinations", () =>
        {
            var view = PartyRoom();
            var walk = Decide(view, new IsoRoomPick { X = 1, Y = 1 });
            GridTestSupport.Eq(ExplorePickAction.WalkTo, walk.Action);
            GridTestSupport.Eq((1, 1), walk.Destination!.Value);
            var wall = Decide(view, new IsoRoomPick { X = 0, Y = 0 });
            GridTestSupport.Eq(ExplorePickAction.ShowNotice, wall.Action);
            GridTestSupport.Eq("Can't reach that.", wall.Message);

            view.Actors.Add(GridTestSupport.Actor("npc:ivel", "Magister Ivelle", "npc", 3, 4));
            var adj = Decide(view, new IsoRoomPick { X = 3, Y = 4, ActorId = "npc:ivel" });
            GridTestSupport.Eq(ExplorePickAction.OpenPopup, adj.Action);

            var far = GridTestSupport.OpenRoom();
            far.Actors.Add(GridTestSupport.Actor("lead", "Acolyte Vale", "retinue", 1, 1));
            far.Actors.Add(GridTestSupport.Actor("npc:ivel", "Magister Ivelle", "npc", 4, 4));
            var approach = ExplorePickDecider.Decide(far, new IsoRoomPick { X = 4, Y = 4, ActorId = "npc:ivel" },
                far.Actors[0], false, false);
            GridTestSupport.Eq(ExplorePickAction.WalkToInteract, approach.Action);
            GridTestSupport.Eq((3, 3), approach.Destination!.Value);

            foreach (var (x, y) in new[] { (1, 1), (1, 2), (1, 3), (2, 1), (2, 3), (3, 1), (3, 2), (3, 3) })
                view.TileAt(x, y)!.HalfCover = true;
            view.Interactables.Add(new IsoRoomInteractable { Id = "door", Kind = "exit", Label = "Door", X = 2, Y = 2 });
            var blocked = Decide(view, new IsoRoomPick { X = 2, Y = 2 }, hasActions: true);
            GridTestSupport.Eq(ExplorePickAction.ShowNotice, blocked.Action);
            GridTestSupport.Eq("Can't reach that.", blocked.Message);
        });

        return tests;
    }
}
