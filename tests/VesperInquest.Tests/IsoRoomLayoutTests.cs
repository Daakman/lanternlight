using System.Text.Json;
using VesperInquest.Core;
using System.Linq;

static class IsoRoomLayoutTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var dataDir = TestPaths.FindDataDir();
        var catalog = IsoRoomCatalog.Load(dataDir);

        Test("iso rooms catalog loads the Emberreach Safe House", () =>
        {
            Eq("emberreach_safehouse", catalog.GetProperty("safehouse_id").GetString());
            var room = IsoRoomCatalog.Resolve(catalog, null, null, "Safe House", safehouse: true);
            True(room.Authored, "safe house should be hand-authored");
            Eq("emberreach_safehouse", room.Id);
            True(room.Width >= 6 && room.Height >= 6, "safe house too small");
            True(room.Hotspots.Any(hotspot => hotspot.Action == "spend_xp"), "spend xp hotspot missing");
            True(room.Hotspots.Any(hotspot => hotspot.Action == "loadout"), "loadout hotspot missing");
        });

        Test("iso rooms bind every non-ending Emberreach scene", () =>
        {
            foreach (var caseId in new[] { "ash_ledger", "cinder_choir", "lantern_vault" })
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "cases", caseId + ".json")));
                foreach (var scene in doc.RootElement.GetProperty("scenes").EnumerateObject())
                {
                    var ending = scene.Value.TryGetProperty("ending", out var endingEl) && endingEl.ValueKind == JsonValueKind.True;
                    var title = scene.Value.GetProperty("title").GetString() ?? scene.Name;
                    var room = IsoRoomCatalog.Resolve(catalog, caseId, scene.Name, title, safehouse: false);
                    True(room.Width >= 6 && room.Height >= 6, room.Id);
                    True(room.Tiles.Count == room.Width * room.Height, "tile count " + room.Id);
                    if (!ending)
                        True(room.Authored, $"{caseId}:{scene.Name} should have a hand-authored room");
                }
            }
        });

        Test("iso fallback rooms are deterministic and project with IsoMath", () =>
        {
            var a = IsoRoomCatalog.GenerateFallback("ash_ledger", "clean_purge", "A Clean Purge");
            var b = IsoRoomCatalog.GenerateFallback("ash_ledger", "clean_purge", "A Clean Purge");
            Eq(a.Width, b.Width);
            Eq(a.Height, b.Height);
            Eq(a.Floor, b.Floor);
            var view = IsoRoomCatalog.BuildSafehouseView(a, [("lead", "Acolyte Vale", "acolyte")]);
            True(view.Actors.Count == 1, "fallback retinue missing");
            var centre = IsoRoomCatalog.Project(view.Actors[0].X, view.Actors[0].Y);
            True(IsoRoomCatalog.TryPick(centre.X, centre.Y, view, out var px, out var py), "pick failed");
            Eq(view.Actors[0].X, px);
            Eq(view.Actors[0].Y, py);
        });

        Test("iso case view places travel exits and retinue", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "pier_nine", "Pier Nine", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                room,
                [("lead", "Acolyte Vale", "acolyte"), ("bren", "Acolyte Bren", "companion")],
                [
                    new IsoRoomChoice { Id = "search_pilings", Label = "Search the pilings" },
                    new IsoRoomChoice { Id = "go_warehouse_from_search", Label = "[Travel → Cinder Warehouse]", Travels = true, Destination = "Cinder Warehouse" },
                ],
                null);
            True(view.Actors.Any(actor => actor.Kind == "retinue" && actor.Name == "Acolyte Vale"), "lead missing");
            True(view.Interactables.Any(item => item.Kind == "exit" && item.Label.Contains("[Travel")), "travel exit missing");
            True(view.Interactables.Any(item => item.ChoiceId == "search_pilings"), "search hotspot missing");
        });

        Test("iso explore pick hits an NPC nameplate above the floor diamond", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "magister_briefing", "The Magister's Study", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                room,
                [("lead", "Acolyte Vale", "acolyte")],
                [new IsoRoomChoice { Id = "dialogue:open:Magister Ivelle", Label = "Speak with Magister Ivelle" }],
                null);
            var ivelle = view.Actors.First(actor => actor.Name == "Magister Ivelle");
            var centre = IsoRoomCatalog.Project(ivelle.X, ivelle.Y);
            var pick = IsoRoomCatalog.PickExplore(centre.X, centre.Y - 20f, view);
            True(pick is not null, "upright NPC pick missed");
            Eq(ivelle.X, pick!.X);
            Eq(ivelle.Y, pick.Y);
            True(pick.HitUpright, "nameplate click was not treated as an upright hit");
            Eq("Magister Ivelle", pick.HoverLabel);
            var floor = IsoRoomCatalog.PickExplore(centre.X, centre.Y, view);
            True(floor is not null, "floor diamond pick missed");
            Eq(ivelle.X, floor!.X);
            Eq(ivelle.Y, floor.Y);
        });

        Test("iso case view binds every unused choice to a map interactable", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "pier_nine", "Pier Nine", safehouse: false);
            var choices = new[]
            {
                new IsoRoomChoice { Id = "search_pilings", Label = "Search the pilings" },
                new IsoRoomChoice { Id = "plain_clothes", Label = "Change into plain clothes" },
                new IsoRoomChoice { Id = "go_warehouse_from_search", Label = "[Travel → Cinder Warehouse]", Travels = true, Destination = "Cinder Warehouse" },
            };
            var view = IsoRoomCatalog.BuildCaseView(room, [("lead", "Acolyte Vale", "acolyte")], choices, null);
            foreach (var choice in choices)
                True(view.Interactables.Any(item => item.ChoiceId == choice.Id), "unbound choice " + choice.Id);
        });

        Test("iso safe house view keeps downtime loadout xp save and leave on the map", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, null, null, "Safe House", safehouse: true);
            var view = IsoRoomCatalog.BuildSafehouseView(room, [("lead", "Acolyte Vale", "acolyte")]);
            foreach (var action in new[] { "downtime", "loadout", "spend_xp", "save", "leave" })
                True(view.Interactables.Any(item => item.Action == action), "missing safe house action " + action);
        });

        Test("iso explore pick keeps a hotspot diamond ahead of a neighbouring retinue silhouette", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, null, null, "Safe House", safehouse: true);
            var view = IsoRoomCatalog.BuildSafehouseView(room, [("lead", "Acolyte Vale", "acolyte")]);
            var downtime = view.Interactables.First(item => item.Action == "downtime");
            var centre = IsoRoomCatalog.Project(downtime.X, downtime.Y);
            var pick = IsoRoomCatalog.PickExplore(centre.X, centre.Y, view);
            True(pick is not null, "downtime diamond pick missed");
            Eq(downtime.X, pick!.X);
            Eq(downtime.Y, pick.Y);
            Eq(downtime.Id, pick.InteractableId);
        });

        // Resolve every authored room through its real binding (or the
        // safe-house path), so no room escapes the exit audit below.
        List<(string Id, IsoRoomLayout Layout)> AllRooms()
        {
            var safehouseId = catalog.GetProperty("safehouse_id").GetString()!;
            var bindings = new Dictionary<string, (string CaseId, string SceneId)>(StringComparer.Ordinal);
            foreach (var binding in catalog.GetProperty("bindings").EnumerateArray())
                bindings[binding.GetProperty("room_id").GetString()!] = (
                    binding.GetProperty("case_id").GetString()!,
                    binding.GetProperty("scene_id").GetString()!);
            var result = new List<(string Id, IsoRoomLayout Layout)>();
            foreach (var roomElement in catalog.GetProperty("rooms").EnumerateArray())
            {
                var id = roomElement.GetProperty("id").GetString()!;
                if (id == safehouseId)
                    result.Add((id, IsoRoomCatalog.Resolve(catalog, null, null, "Safe House", safehouse: true)));
                else
                {
                    True(bindings.TryGetValue(id, out var binding), $"room {id} has no binding");
                    result.Add((id, IsoRoomCatalog.Resolve(catalog, binding.CaseId, binding.SceneId, id, safehouse: false)));
                }
            }
            return result;
        }

        // Build a case view that exposes every authored exit hotspot as an
        // interactable, the way a scene with all its travel choices would.
        IsoRoomView ViewWithAllHotspots(IsoRoomLayout room)
        {
            var choices = room.Hotspots.Select(hotspot =>
                    hotspot.Kind == "exit" && !string.IsNullOrEmpty(hotspot.Destination)
                        ? new IsoRoomChoice
                        {
                            Id = "go_" + hotspot.Id,
                            Label = "[Travel → " + hotspot.Destination + "]",
                            Travels = true,
                            Destination = hotspot.Destination,
                        }
                        : new IsoRoomChoice { Id = hotspot.ChoiceId, Label = hotspot.Label })
                .Where(choice => !string.IsNullOrEmpty(choice.Id))
                .ToList();
            return IsoRoomCatalog.BuildCaseView(room, [("lead", "Acolyte Vale", "acolyte")], choices, null);
        }

        void AssertExitReachable(IsoRoomView view, IsoRoomInteractable exit)
        {
            var tile = view.TileAt(exit.X, exit.Y);
            True(tile is not null, $"exit {exit.Id} tile missing in {view.RoomId}");
            True(!tile!.Impassable, $"exit {exit.Id} at {exit.X},{exit.Y} in {view.RoomId} is impassable");
            Eq("exit", tile.InteractableKind, $"exit {exit.Id} tile kind in {view.RoomId}");
            True(!string.IsNullOrEmpty(tile.InteractableLabel), $"exit {exit.Id} tile has no label in {view.RoomId}");
            var lead = view.Actors.First(actor => actor.Id == "lead");
            var approach = IsoExploreMove.NearestApproach(view, lead.X, lead.Y, exit.X, exit.Y, "lead");
            True(approach is not null, $"exit {exit.Id} at {exit.X},{exit.Y} in {view.RoomId} has no approach tile");
            True(IsoExploreMove.FindPath(view, lead.X, lead.Y, approach!.Value.X, approach.Value.Y, "lead").Count > 0,
                $"exit {exit.Id} at {exit.X},{exit.Y} in {view.RoomId} has no walk path to its approach");
        }

        Test("iso room exits sit on drawable tiles reachable by a walk path", () =>
        {
            foreach (var (_, layout) in AllRooms())
            {
                IsoRoomView view = layout.Id == IsoRoomCatalog.SafehouseRoomId
                    ? IsoRoomCatalog.BuildSafehouseView(layout, [("lead", "Acolyte Vale", "acolyte")])
                    : ViewWithAllHotspots(layout);
                var expected = layout.Hotspots.Where(hotspot => hotspot.Kind == "exit").ToList();
                var exits = view.Interactables.Where(item => item.Kind == "exit").ToList();
                Eq(expected.Count, exits.Count, $"room {layout.Id} exit interactable count");
                foreach (var exit in exits)
                    AssertExitReachable(view, exit);
            }
        });

        Test("iso Pier Nine side doors are drawable exits reachable by a walk path", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "pier_nine", "Pier Nine", safehouse: false);
            var view = ViewWithAllHotspots(room);
            var exits = view.Interactables.Where(item => item.Kind == "exit").ToList();
            Eq(2, exits.Count, "Pier Nine exit count");
            True(exits.Any(exit => exit.X == 12 && exit.Y == 9), "warehouse door missing");
            True(exits.Any(exit => exit.X == 2 && exit.Y == 9), "tally door missing");
            foreach (var exit in exits)
                AssertExitReachable(view, exit);
        });

        Test("iso dynamically anchored travel exits sit on drawable reachable tiles", () =>
        {
            foreach (var (_, layout) in AllRooms())
            {
                var view = IsoRoomCatalog.BuildCaseView(layout, [("lead", "Acolyte Vale", "acolyte")],
                    [new IsoRoomChoice { Id = "go_nowhere", Label = "[Travel → Nowhere in particular]", Travels = true, Destination = "Nowhere in particular" }],
                    null);
                var exits = view.Interactables.Where(item => item.Kind == "exit").ToList();
                Eq(1, exits.Count, $"room {layout.Id} dynamic travel exit count");
                AssertExitReachable(view, exits[0]);
            }
        });

        Test("iso fallback exits sit on drawable tiles reachable by a walk path", () =>
        {
            foreach (var (caseId, sceneId) in new[] { ("ash_ledger", "unbound_scene"), ("cinder_choir", "clean_purge"), ("lantern_vault", "deep_stacks") })
            {
                var layout = IsoRoomCatalog.GenerateFallback(caseId, sceneId, "An Unbound Chamber");
                var view = IsoRoomCatalog.BuildCaseView(layout, [("lead", "Acolyte Vale", "acolyte")],
                    [new IsoRoomChoice { Id = "go_out", Label = "[Travel → The way out]", Travels = true, Destination = "The way out" }],
                    null);
                var exits = view.Interactables.Where(item => item.Kind == "exit").ToList();
                Eq(1, exits.Count, "fallback exit count " + layout.Id);
                AssertExitReachable(view, exits[0]);
            }
        });

        void AssertPerimeterOnlyExitsOpen(IsoRoomLayout layout)
        {
            Eq(layout.Width * layout.Height, layout.Tiles.Count, $"room {layout.Id} tile count");
            var exitPositions = layout.Hotspots
                .Where(hotspot => hotspot.Kind == "exit")
                .Select(hotspot => (hotspot.X, hotspot.Y))
                .ToHashSet();
            foreach (var tile in layout.Tiles)
            {
                var perimeter = tile.X == 0 || tile.Y == 0
                    || tile.X == layout.Width - 1 || tile.Y == layout.Height - 1;
                if (!perimeter) continue;
                if (exitPositions.Contains((tile.X, tile.Y)))
                {
                    True(tile.Terrain != "impassable", $"room {layout.Id} exit tile {tile.X},{tile.Y} is impassable");
                    True(!tile.Impassable, $"room {layout.Id} exit tile {tile.X},{tile.Y} flagged impassable");
                }
                else
                {
                    Eq("impassable", tile.Terrain, $"room {layout.Id} non-exit perimeter tile {tile.X},{tile.Y} is open");
                    True(tile.Impassable, $"room {layout.Id} non-exit perimeter tile {tile.X},{tile.Y} not flagged impassable");
                }
            }
            foreach (var (x, y) in exitPositions)
            {
                var tile = layout.Tiles.FirstOrDefault(tile => tile.X == x && tile.Y == y);
                True(tile is not null, $"room {layout.Id} exit tile {x},{y} missing");
                True(tile!.Terrain != "impassable" && !tile.Impassable, $"room {layout.Id} exit tile {x},{y} is impassable");
            }
        }

        Test("iso room perimeters are open only at exit tiles", () =>
        {
            var rooms = AllRooms();
            True(rooms.Count > 0, "no authored rooms loaded");
            foreach (var (_, layout) in rooms)
                AssertPerimeterOnlyExitsOpen(layout);
            // The rooms that used to carry an unused middle doorway: the
            // middle of the bottom wall stays shut where no exit sits.
            var pierNine = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "pier_nine", "Pier Nine", safehouse: false);
            True(pierNine.Tiles.First(tile => tile.X == 7 && tile.Y == 9).Impassable, "Pier Nine middle doorway should be shut");
            True(!pierNine.Tiles.First(tile => tile.X == 2 && tile.Y == 9).Impassable, "Pier Nine tally exit should be open");
            True(!pierNine.Tiles.First(tile => tile.X == 12 && tile.Y == 9).Impassable, "Pier Nine warehouse exit should be open");
            var chapel = IsoRoomCatalog.Resolve(catalog, "cinder_choir", "ash_chapel", "Ash Chapel", safehouse: false);
            True(chapel.Tiles.First(tile => tile.X == 7 && tile.Y == 11).Impassable, "ash_chapel middle doorway should be shut");
            foreach (var (_, layout) in rooms.Where(room => !room.Layout.Hotspots.Any(hotspot => hotspot.Kind == "exit")))
                True(layout.Tiles.All(tile => tile.Impassable
                    || (tile.X != 0 && tile.Y != 0 && tile.X != layout.Width - 1 && tile.Y != layout.Height - 1)),
                    $"exit-less room {layout.Id} has an open perimeter tile");
        });

        Test("iso fallback room perimeters are open only at exit tiles", () =>
        {
            foreach (var (caseId, sceneId, title) in new[]
                     {
                         ("ash_ledger", "unbound_scene", "An Unbound Chamber"),
                         ("ash_ledger", "clean_purge", "A Clean Purge"),
                         ("cinder_choir", "clean_purge", "A Clean Purge"),
                         ("lantern_vault", "deep_stacks", "Deep Stacks"),
                         ("lantern_vault", "unbound_scene", "An Unbound Chamber"),
                     })
            {
                var layout = IsoRoomCatalog.GenerateFallback(caseId, sceneId, title);
                AssertPerimeterOnlyExitsOpen(layout);
                var exit = layout.Hotspots.Single(hotspot => hotspot.Kind == "exit");
                Eq(layout.Width / 2, exit.X, "fallback exit x " + layout.Id);
                Eq(layout.Height - 1, exit.Y, "fallback exit y " + layout.Id);
            }
        });

        Test("iso dynamic travel exits on a perimeter sit on authored exit tiles", () =>
        {
            foreach (var (_, layout) in AllRooms())
            {
                var view = IsoRoomCatalog.BuildCaseView(layout, [("lead", "Acolyte Vale", "acolyte")],
                    [new IsoRoomChoice { Id = "go_nowhere", Label = "[Travel → Nowhere in particular]", Travels = true, Destination = "Nowhere in particular" }],
                    null);
                var exit = view.Interactables.Single(item => item.Kind == "exit");
                var perimeter = exit.X == 0 || exit.Y == 0 || exit.X == view.Width - 1 || exit.Y == view.Height - 1;
                if (!perimeter) continue;
                True(layout.Hotspots.Any(hotspot => hotspot.Kind == "exit" && hotspot.X == exit.X && hotspot.Y == exit.Y),
                    $"room {layout.Id} dynamic exit on perimeter tile {exit.X},{exit.Y} has no authored exit there");
                var tile = view.TileAt(exit.X, exit.Y);
                True(tile is not null && !tile.Impassable, $"room {layout.Id} dynamic exit tile {exit.X},{exit.Y} is impassable");
            }
        });

        Test("iso rooms loader rejects an out-of-bounds hotspot", () =>
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(dataDir, "iso_rooms.json")))!;
            node["rooms"]![0]!["hotspots"]![0]!["x"] = 99;
            using var doc = JsonDocument.Parse(node.ToJsonString());
            try
            {
                IsoRoomCatalog.Validate(doc.RootElement.Clone(), dataDir);
                throw new InvalidOperationException("expected out-of-bounds hotspot to fail");
            }
            catch (InvalidDataException ex)
            {
                True(ex.Message.Contains("out of bounds", StringComparison.OrdinalIgnoreCase), ex.Message);
            }
        });

        return tests;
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
