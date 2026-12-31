using System.Text.Json;
using VesperInquest.Core;

static class WalkFixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        var catalog = IsoRoomCatalog.Load(TestPaths.FindDataDir());
        (string Id, string Name, string Role)[] party =
        [
            ("lead", "Acolyte Vale", "acolyte"),
            ("bren", "Acolyte Bren", "companion"),
        ];

        IsoRoomView CaseView(string caseId, string sceneId, string title) =>
            IsoRoomCatalog.BuildCaseView(
                IsoRoomCatalog.Resolve(catalog, caseId, sceneId, title, safehouse: false),
                party,
                [],
                null);

        Test("retinue never spawns on an NPC tile in the three overlap rooms", () =>
        {
            foreach (var (caseId, sceneId, title) in new[]
            {
                ("cinder_choir", "quarantine_ward", "Fracture Ward"),
                ("lantern_vault", "broker_exchange", "Ash-Broker Exchange"),
                ("lantern_vault", "parish_refuge", "Parish Refuge"),
            })
            {
                var view = CaseView(caseId, sceneId, title);
                var npc = view.Actors.FirstOrDefault(actor => actor.Kind == "npc");
                True(npc is not null, title + " has no NPC");
                Eq(6, npc!.X, title + " NPC x");
                Eq(5, npc.Y, title + " NPC y");
                var tiles = view.Actors.Select(actor => (actor.X, actor.Y)).ToList();
                Eq(tiles.Count, tiles.Distinct().Count(), title + " has two characters on one tile");
                var lead = view.Actors.First(actor => actor.Id == "lead");
                True(Math.Max(Math.Abs(lead.X - 6), Math.Abs(lead.Y - 5)) == 1, title + " lead did not move to the nearest free tile");
                foreach (var actor in view.Actors)
                {
                    var tile = view.TileAt(actor.X, actor.Y);
                    True(tile is not null && !tile.Impassable && !tile.HalfCover && !tile.FullCover,
                        title + " placed " + actor.Name + " on a blocked tile");
                }
            }
        });

        Test("every case room keeps each character on its own free tile", () =>
        {
            foreach (var binding in catalog.GetProperty("bindings").EnumerateArray())
            {
                var caseId = binding.GetProperty("case_id").GetString() ?? "";
                var sceneId = binding.GetProperty("scene_id").GetString() ?? "";
                var view = CaseView(caseId, sceneId, sceneId);
                var tiles = view.Actors.Select(actor => (actor.X, actor.Y)).ToList();
                Eq(tiles.Count, tiles.Distinct().Count(), caseId + "/" + sceneId + " has two characters on one tile");
                foreach (var actor in view.Actors.Where(actor => actor.Kind == "retinue"))
                {
                    var tile = view.TileAt(actor.X, actor.Y);
                    True(tile is not null && !tile.Impassable && !tile.HalfCover && !tile.FullCover,
                        caseId + "/" + sceneId + " placed " + actor.Name + " on a blocked tile");
                }
            }
        });

        Test("a blocked retinue slot falls back to the nearest free tile", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "pier_nine", "Pier Nine", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                room,
                party,
                [],
                null,
                [new IsoRoomSlot { X = 10, Y = 5 }, new IsoRoomSlot { X = 10, Y = 5 }]);
            var haulers = view.Actors.First(actor => actor.Kind == "npc" && actor.X == 10 && actor.Y == 5);
            var lead = view.Actors.First(actor => actor.Id == "lead");
            var bren = view.Actors.First(actor => actor.Id == "bren");
            True(lead.X != haulers.X || lead.Y != haulers.Y, "lead spawned on the NPC");
            Eq(1, Math.Max(Math.Abs(lead.X - 10), Math.Abs(lead.Y - 5)), "lead fallback is not adjacent");
            var tiles = view.Actors.Select(actor => (actor.X, actor.Y)).ToList();
            Eq(tiles.Count, tiles.Distinct().Count(), "duplicate slot put two characters on one tile");
            True(bren.X != lead.X || bren.Y != lead.Y, "bren overlaps lead");
        });

        Test("a click inside the floor diamond behind a character walks there", () =>
        {
            var view = CaseView("ash_ledger", "magister_briefing", "The Magister's Study");
            var ivelle = view.Actors.First(actor => actor.Name == "Magister Ivelle");
            CheckBehind(view, ivelle, "Ivelle");
            foreach (var member in view.Actors.Where(actor => actor.Kind == "retinue"))
                CheckBehind(view, member, member.Name);
        });

        Test("clicking a character's own tile or upper body still picks the character", () =>
        {
            var view = CaseView("ash_ledger", "magister_briefing", "The Magister's Study");
            foreach (var actor in view.Actors)
            {
                var centre = IsoRoomCatalog.Project(actor.X, actor.Y);
                var own = IsoRoomCatalog.PickExplore(centre.X, centre.Y, view);
                True(own is not null, actor.Name + " own tile pick missed");
                Eq(actor.Id, own!.ActorId, actor.Name + " own tile did not pick the character");

                var upper = IsoRoomCatalog.PickExplore(centre.X, centre.Y - 20f, view);
                True(upper is not null, actor.Name + " upper body pick missed");
                Eq(actor.Id, upper!.ActorId, actor.Name + " upper body did not pick the character");
                True(upper.HitUpright, actor.Name + " upper body click was not an upright hit");
            }
        });

        Test("a character's upper body wins over another character standing on the tile behind", () =>
        {
            var view = CaseView("lantern_vault", "parish_refuge", "Parish Refuge");
            var witness = view.Actors.First(actor => actor.Kind == "npc");
            var lead = view.Actors.First(actor => actor.Id == "lead");
            lead.X = witness.X - 1;
            lead.Y = witness.Y - 1;
            var centre = IsoRoomCatalog.Project(witness.X, witness.Y);
            var upper = IsoRoomCatalog.PickExplore(centre.X, centre.Y - 20f, view);
            True(upper is not null, "upper body pick missed");
            Eq(witness.Id, upper!.ActorId, "upper body click went to the character behind");
            var behind = IsoRoomCatalog.Project(lead.X, lead.Y);
            var own = IsoRoomCatalog.PickExplore(behind.X, behind.Y, view);
            Eq(lead.Id, own!.ActorId, "click on the tile behind did not pick the character standing there");
        });

        Test("a neighbouring retinue silhouette cannot steal an NPC tile click", () =>
        {
            var view = CaseView("cinder_choir", "quarantine_ward", "Fracture Ward");
            var npc = view.Actors.First(actor => actor.Kind == "npc");
            var centre = IsoRoomCatalog.Project(npc.X, npc.Y);
            foreach (var (dx, dy) in new[] { (0f, 0f), (-20f, 0f), (20f, 0f), (0f, 8f) })
            {
                var pick = IsoRoomCatalog.PickExplore(centre.X + dx, centre.Y + dy, view);
                True(pick is not null, "NPC tile pick missed");
                Eq(npc.Id, pick!.ActorId, $"NPC tile click at offset {dx},{dy} was stolen");
            }
        });

        Test("an exit stays reachable when a character stands just inside the doorway", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "magister_briefing", "The Magister's Study", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                room,
                party,
                [new IsoRoomChoice { Id = "go", Label = "[Travel] Depart", Travels = true, Destination = "Pier Nine" }],
                null);
            var exit = view.Interactables.First(item => item.Kind == "exit");
            Eq(6, exit.X);
            Eq(9, exit.Y);
            var lead = view.Actors.First(actor => actor.Id == "lead");
            var clear = IsoExploreMove.NearestApproach(view, lead.X, lead.Y, exit.X, exit.Y, "lead");
            Eq((6, 8), clear!.Value, "clear doorway approach");

            var ivelle = view.Actors.First(actor => actor.Name == "Magister Ivelle");
            ivelle.X = 6;
            ivelle.Y = 8;
            True(!IsoExploreMove.IsWalkable(view, 6, 8, "lead"), "staged character should occupy the approach");
            True(IsoExploreMove.CanInteract(view, 5, 8, exit.X, exit.Y, "lead"), "left side of the doorway should reach the exit");
            True(IsoExploreMove.CanInteract(view, 7, 8, exit.X, exit.Y, "lead"), "right side of the doorway should reach the exit");
            var approach = IsoExploreMove.NearestApproach(view, lead.X, lead.Y, exit.X, exit.Y, "lead");
            True(approach is not null, "exit approach not found with a character in the doorway");
            True(approach!.Value == (5, 8) || approach.Value == (7, 8), $"unexpected approach {approach.Value}");
            True(IsoExploreMove.FindPath(view, lead.X, lead.Y, approach.Value.X, approach.Value.Y, "lead").Count > 0, "no path to the doorway side");
        });

        Test("a character on a diagonal side tile does not block walking or interacting in the open", () =>
        {
            var view = DoorView(characterOnApproach: false);
            view.Actors.Add(new IsoRoomActor { Id = "bren", Name = "Bren", Kind = "retinue", X = 2, Y = 3 });
            True(IsoExploreMove.CanInteract(view, 2, 2, 3, 3, "lead"), "character on a side tile blocked a diagonal interact");
            var path = IsoExploreMove.FindPath(view, 2, 2, 3, 3, "lead");
            Eq(2, path.Count, "character on a side tile forced a detour");
        });

        Test("walls and cover still block diagonal corners", () =>
        {
            foreach (var terrain in new[] { "wall", "cover" })
            {
                var view = DoorView(characterOnApproach: false);
                var side = view.TileAt(3, 4)!;
                if (terrain == "wall") side.Impassable = true;
                else side.HalfCover = true;
                True(!IsoExploreMove.IsOpenCorner(view, 3, 4), terrain + " should block a corner");
                True(!IsoExploreMove.CanInteract(view, 2, 4, 3, 5, "lead"), "diagonal across " + terrain + " was allowed");
                var path = IsoExploreMove.FindPath(view, 2, 3, 3, 4, "lead");
                True(path.Count != 2, "path cut the " + terrain + " corner");
            }
        });

        return tests;
    }

    static void CheckBehind(IsoRoomView view, IsoRoomActor actor, string who)
    {
        var behindX = actor.X - 1;
        var behindY = actor.Y - 1;
        var behindTile = view.TileAt(behindX, behindY);
        if (behindTile is null || behindTile.Impassable) return;
        if (view.Actors.Any(other => other.X == behindX && other.Y == behindY)) return;
        if (view.InteractableAt(behindX, behindY) is not null) return;
        var centre = IsoRoomCatalog.Project(behindX, behindY);
        // Lower half of the tile behind, straight behind the character.
        foreach (var (dx, dy) in new[] { (-18f, 0f), (18f, 0f), (-14f, 6f), (14f, 6f), (0f, -8f), (0f, 0f) })
        {
            var pick = IsoRoomCatalog.PickExplore(centre.X + dx, centre.Y + dy, view);
            True(pick is not null, who + " behind pick missed");
            Eq(behindX, pick!.X, who + " click behind did not land on the tile behind");
            Eq(behindY, pick.Y, who + " click behind did not land on the tile behind");
            True(pick.ActorId is null, who + " click behind hit a character");
        }
    }

    // 7x7 room. Exit door at (3,5) on the bottom edge is a wall tile; (3,4)
    // is the only straight approach. Lead starts at (3,2).
    static IsoRoomView DoorView(bool characterOnApproach)
    {
        var view = new IsoRoomView { RoomId = "door", Name = "Door", Width = 7, Height = 6 };
        for (var y = 0; y < 6; y++)
            for (var x = 0; x < 7; x++)
            {
                var wall = x == 0 || y == 0 || x == 6 || y == 5;
                view.Tiles.Add(new IsoRoomTile { X = x, Y = y, Impassable = wall && !(x == 3 && y == 5) ? true : wall && !(x == 3 && y == 5) });
            }
        view.Tiles.First(tile => tile.X == 3 && tile.Y == 5).Impassable = true;
        view.Interactables.Add(new IsoRoomInteractable { Id = "exit:door", Kind = "exit", Label = "Door", X = 3, Y = 5 });
        view.Actors.Add(new IsoRoomActor { Id = "lead", Name = "Lead", Kind = "retinue", X = 3, Y = 2 });
        if (characterOnApproach)
            view.Actors.Add(new IsoRoomActor { Id = "bren", Name = "Bren", Kind = "retinue", X = 3, Y = 4 });
        return view;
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
