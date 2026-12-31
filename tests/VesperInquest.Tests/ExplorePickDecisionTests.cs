using VesperInquest.Core;

static class ExplorePickDecisionTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        // 6x6 room: border walls, interior 1..4 open.
        IsoRoomView Grid() => new IsoRoomView
        {
            RoomId = "test",
            Name = "Test Room",
            Width = 6,
            Height = 6,
        }.Also(view =>
        {
            for (var y = 0; y < 6; y++)
                for (var x = 0; x < 6; x++)
                    view.Tiles.Add(new IsoRoomTile { X = x, Y = y, Impassable = x == 0 || y == 0 || x == 5 || y == 5 });
        });

        static IsoRoomActor Actor(string id, string name, string kind, int x, int y) => new()
        {
            Id = id,
            Name = name,
            Kind = kind,
            X = x,
            Y = y,
        };

        static IsoRoomPick Pick(int x, int y, string? actorId = null) => new() { X = x, Y = y, ActorId = actorId };

        IsoRoomView PartyRoom()
        {
            var view = Grid();
            view.Actors.Add(Actor("lead", "Acolyte Vale", "retinue", 3, 3));
            view.Actors.Add(Actor("bren", "Acolyte Bren", "retinue", 4, 3));
            return view;
        }

        ExplorePickDecision Decide(IsoRoomView view, IsoRoomPick pick, bool hasActions = false, bool isWalking = false) =>
            ExplorePickDecider.Decide(view, pick, view.Actors.FirstOrDefault(actor => actor.Kind == "retinue" && actor.Id == "lead"), hasActions, isWalking);

        Test("clicking a retinue companion shows the retinue note", () =>
        {
            var view = PartyRoom();
            var decision = Decide(view, Pick(4, 3, "bren"));
            Eq(ExplorePickAction.ShowNotice, decision.Action);
            Eq("Acolyte Bren is with the retinue.", decision.Message);
            True(decision.Destination is null, "retinue note should have no destination");
        });

        Test("clicking a companion by tile without an actor id still shows the retinue note", () =>
        {
            var view = PartyRoom();
            var decision = Decide(view, Pick(4, 3));
            Eq(ExplorePickAction.ShowNotice, decision.Action);
            Eq("Acolyte Bren is with the retinue.", decision.Message);
        });

        Test("clicking the current walker does nothing", () =>
        {
            var view = PartyRoom();
            var decision = Decide(view, Pick(3, 3, "lead"));
            Eq(ExplorePickAction.None, decision.Action);
            True(decision.Message is null, "walker click should not show a notice");
            True(decision.Destination is null, "walker click should not walk");
        });

        Test("an action on a companion tile takes priority over the retinue note", () =>
        {
            var view = PartyRoom();
            // Bren is adjacent to the walker, so an action opens the popup.
            var decision = Decide(view, Pick(4, 3, "bren"), hasActions: true);
            Eq(ExplorePickAction.OpenPopup, decision.Action);
            True(decision.Message is null, "action priority should not show the retinue note");
        });

        Test("an interactable on a companion tile takes priority over the retinue note", () =>
        {
            var view = PartyRoom();
            view.Interactables.Add(new IsoRoomInteractable { Id = "exit:door", Kind = "exit", Label = "[Travel → Pier Nine]", X = 4, Y = 3 });
            var decision = Decide(view, Pick(4, 3, "bren"));
            Eq(ExplorePickAction.OpenPopup, decision.Action);
            True(decision.Message is null, "interactable priority should not show the retinue note");
        });

        Test("a far action on a companion tile walks to an approach instead of noting", () =>
        {
            var view = PartyRoom();
            var bren = view.Actors.First(actor => actor.Id == "bren");
            bren.X = 1;
            bren.Y = 1;
            view.Interactables.Add(new IsoRoomInteractable { Id = "exit:door", Kind = "exit", Label = "[Travel → Pier Nine]", X = 1, Y = 1 });
            var decision = Decide(view, Pick(1, 1, "bren"), hasActions: true);
            Eq(ExplorePickAction.WalkToInteract, decision.Action);
            True(decision.Destination is not null, "walk to interact needs a destination");
            var dest = decision.Destination!.Value;
            True(IsoExploreMove.CanInteract(view, dest.X, dest.Y, 1, 1, "lead"), "destination is not an approach to the target");
        });

        Test("an adjacent NPC click opens the popup", () =>
        {
            var view = PartyRoom();
            view.Actors.Add(Actor("npc:ivel", "Magister Ivelle", "npc", 3, 4));
            var decision = Decide(view, Pick(3, 4, "npc:ivel"));
            Eq(ExplorePickAction.OpenPopup, decision.Action);
        });

        Test("a far NPC click walks to an approach with a pending interact", () =>
        {
            var view = PartyRoom();
            view.Actors.Add(Actor("npc:ivel", "Magister Ivelle", "npc", 1, 1));
            var decision = Decide(view, Pick(1, 1, "npc:ivel"));
            Eq(ExplorePickAction.WalkToInteract, decision.Action);
            var dest = decision.Destination!.Value;
            True(IsoExploreMove.CanInteract(view, dest.X, dest.Y, 1, 1, "lead"), "destination is not an approach to the NPC");
        });

        Test("clicking a prop tile opens the popup when adjacent", () =>
        {
            var view = PartyRoom();
            view.Props.Add(new IsoRoomProp { Id = "crate", Kind = "crate", X = 3, Y = 4, Label = "Stacked crates" });
            var decision = Decide(view, Pick(3, 4));
            Eq(ExplorePickAction.OpenPopup, decision.Action);
        });

        Test("an unreachable interactable shows the unreachable feedback", () =>
        {
            var view = PartyRoom();
            // Surround the target with cover so no approach tile exists.
            foreach (var (x, y) in new[] { (1, 1), (1, 2), (1, 3), (2, 1), (2, 3), (3, 1), (3, 2), (3, 3) })
                view.TileAt(x, y)!.HalfCover = true;
            view.Interactables.Add(new IsoRoomInteractable { Id = "exit:door", Kind = "exit", Label = "Door", X = 2, Y = 2 });
            var decision = Decide(view, Pick(2, 2), hasActions: true);
            Eq(ExplorePickAction.ShowNotice, decision.Action);
            Eq("Can't reach that.", decision.Message);
        });

        Test("clicking a wall tile shows the unreachable feedback", () =>
        {
            var view = PartyRoom();
            var decision = Decide(view, Pick(0, 0));
            Eq(ExplorePickAction.ShowNotice, decision.Action);
            Eq("Can't reach that.", decision.Message);
        });

        Test("a walkable tile with no route shows the unreachable feedback", () =>
        {
            var view = PartyRoom();
            // The target stays open ground, but every neighbour is cover, so
            // diagonals are corner-blocked and no path exists.
            foreach (var (x, y) in new[] { (1, 1), (1, 2), (1, 3), (2, 1), (2, 3), (3, 1), (3, 2), (3, 3) })
                view.TileAt(x, y)!.HalfCover = true;
            True(IsoExploreMove.IsWalkable(view, 2, 2, "lead"), "test setup: target must be walkable");
            var decision = Decide(view, Pick(2, 2));
            Eq(ExplorePickAction.ShowNotice, decision.Action);
            Eq("Can't reach that.", decision.Message);
        });

        Test("clicking open floor walks there", () =>
        {
            var view = PartyRoom();
            var decision = Decide(view, Pick(1, 1));
            Eq(ExplorePickAction.WalkTo, decision.Action);
            Eq((1, 1), decision.Destination!.Value);
            True(decision.Message is null, "walk should not show a notice");
        });

        Test("a click while walking is queued for retarget", () =>
        {
            var view = PartyRoom();
            // Even a companion click, which would normally show the retinue
            // note, queues while a walk is in progress.
            var decision = Decide(view, Pick(4, 3, "bren"), isWalking: true);
            Eq(ExplorePickAction.QueuePick, decision.Action);
            True(decision.Message is null, "queued pick should not show a notice yet");
            True(decision.Destination is null, "queued pick should not walk yet");
        });

        Test("a mid-walk click queues even without a walker", () =>
        {
            var view = Grid();
            var decision = ExplorePickDecider.Decide(view, Pick(1, 1), walker: null, hasActions: false, isWalking: true);
            Eq(ExplorePickAction.QueuePick, decision.Action);
        });

        Test("no walker and not walking does nothing", () =>
        {
            var view = Grid();
            var decision = ExplorePickDecider.Decide(view, Pick(1, 1), walker: null, hasActions: false, isWalking: false);
            Eq(ExplorePickAction.None, decision.Action);
        });

        Test("retinue note and unreachable message helpers match the front end", () =>
        {
            Eq("Acolyte Bren is with the retinue.", ExplorePickDecider.RetinueNote("Acolyte Bren"));
            Eq("Can't reach that.", ExplorePickDecider.UnreachableMessage);
        });

        return tests;
    }

    static T Also<T>(this T value, Action<T> apply)
    {
        apply(value);
        return value;
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }
}
