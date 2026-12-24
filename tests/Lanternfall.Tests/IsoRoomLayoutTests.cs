using System.Text.Json;
using Lanternfall.Core;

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
