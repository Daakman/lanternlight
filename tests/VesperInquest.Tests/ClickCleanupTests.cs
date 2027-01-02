using VesperInquest.Core;

static class ClickCleanupTests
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

        IsoRoomChoice[] WardChoices() =>
        [
            new IsoRoomChoice { Id = "question_patients", Label = "Question a lucid patient about the midnight hymn" },
            new IsoRoomChoice { Id = "steady_ward", Label = "Steady a fracturing patient through the hymn" },
            new IsoRoomChoice { Id = "ward_to_chapel", Label = "[Travel] Return to the ash chapel", Travels = true, Destination = "Chapel of St. Vael" },
        ];

        IsoRoomChoice[] BrokerChoices() =>
        [
            new IsoRoomChoice { Id = "press_broker", Label = "Press the broker until the Curia clerk is named" },
            new IsoRoomChoice { Id = "lift_second_book", Label = "Slip the second book off the desk" },
        ];

        IsoRoomView Build(string caseId, string sceneId, string title, IsoRoomChoice[] choices) =>
            IsoRoomCatalog.BuildCaseView(
                IsoRoomCatalog.Resolve(catalog, caseId, sceneId, title, safehouse: false),
                party,
                choices,
                null);

        (float X, float Y)[] offsets = [(0f, 0f), (-18f, 0f), (18f, 0f), (-14f, 6f), (14f, 6f), (0f, -8f)];

        void ExpectFloor(IsoRoomView view, int x, int y, string what)
        {
            var centre = IsoRoomCatalog.Project(x, y);
            foreach (var (dx, dy) in offsets)
            {
                var pick = IsoRoomCatalog.PickExplore(centre.X + dx, centre.Y + dy, view);
                True(pick is not null, what + " pick missed");
                True(pick!.X == x && pick.Y == y, $"{what} offset {dx},{dy} picked {pick.X},{pick.Y} ({pick.InteractableId})");
            }
        }

        Test("clicking the floor tile behind Bren in the Fracture Ward picks that tile", () =>
        {
            var view = Build("cinder_choir", "quarantine_ward", "Fracture Ward", WardChoices());
            var bren = view.Actors.First(actor => actor.Id == "bren");
            Eq(5, bren.X, "bren x");
            Eq(5, bren.Y, "bren y");
            True(view.Actors.All(actor => actor.X != 4 || actor.Y != 4), "tile behind Bren is occupied");
            ExpectFloor(view, 4, 4, "behind Bren");
        });

        Test("clicking the floor tile behind the Broker Vell picks that tile", () =>
        {
            var view = Build("lantern_vault", "broker_exchange", "Ash-Broker Exchange", BrokerChoices());
            var broker = view.Actors.First(actor => actor.Kind == "npc");
            Eq(6, broker.X);
            Eq(5, broker.Y);
            // Bren spawns on 5,4, the tile straight behind the broker. Move him aside.
            var bren = view.Actors.First(actor => actor.Id == "bren");
            bren.X = 8;
            bren.Y = 6;
            ExpectFloor(view, 5, 4, "behind Broker Vell");
        });

        Test("hotspot props do not steal clicks on the floor tiles around them", () =>
        {
            foreach (var binding in catalog.GetProperty("bindings").EnumerateArray())
            {
                var caseId = binding.GetProperty("case_id").GetString() ?? "";
                var sceneId = binding.GetProperty("scene_id").GetString() ?? "";
                var view = Build(caseId, sceneId, sceneId, []);
                // Rebuild with every hotspot and exit present by binding all choices is not
                // needed: props alone carry the upright hit box.
                foreach (var prop in view.Props)
                {
                    foreach (var (nx, ny) in new[] { (prop.X + 1, prop.Y), (prop.X - 1, prop.Y), (prop.X, prop.Y + 1), (prop.X, prop.Y - 1), (prop.X + 1, prop.Y + 1), (prop.X - 1, prop.Y - 1), (prop.X + 1, prop.Y - 1), (prop.X - 1, prop.Y + 1) })
                    {
                        var tile = view.TileAt(nx, ny);
                        if (tile is null || tile.Impassable || tile.HalfCover || tile.FullCover) continue;
                        if (view.Actors.Any(actor => actor.X == nx && actor.Y == ny)) continue;
                        if (view.InteractableAt(nx, ny) is not null) continue;
                        if (view.Props.Any(other => other.X == nx && other.Y == ny)) continue;
                        var centre = IsoRoomCatalog.Project(nx, ny);
                        var pick = IsoRoomCatalog.PickExplore(centre.X, centre.Y, view);
                        True(pick is not null, "floor pick missed");
                        True(pick!.X == nx && pick.Y == ny,
                            $"{caseId}/{sceneId}: centre of floor {nx},{ny} beside {prop.Kind} {prop.X},{prop.Y} picked {pick.X},{pick.Y}");
                    }
                }
            }
        });

        Test("clicking a prop or hotspot on its own tile still picks it", () =>
        {
            var pier = Build("ash_ledger", "pier_nine", "Pier Nine",
            [
                new IsoRoomChoice { Id = "search_pilings", Label = "Search the pilings for ash that should have washed away" },
            ]);
            var pilings = pier.Props.First(prop => prop.X == 3 && prop.Y == 4);
            True(pilings is not null);
            var centre = IsoRoomCatalog.Project(3, 4);
            var pick = IsoRoomCatalog.PickExplore(centre.X, centre.Y, pier);
            True(pick is not null && pick.X == 3 && pick.Y == 4, "pilings tile did not pick the pilings");

            var ward = Build("cinder_choir", "quarantine_ward", "Fracture Ward", WardChoices());
            var cot = IsoRoomCatalog.Project(3, 4);
            var cotPick = IsoRoomCatalog.PickExplore(cot.X, cot.Y - 12f, ward);
            True(cotPick is not null && cotPick.X == 3 && cotPick.Y == 4, "cot upper part did not pick the cot");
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
