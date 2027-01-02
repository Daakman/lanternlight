using VesperInquest.Core;

static class GridRoomViewTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Grid Stage4 Grid-INV-42 BaseView cover flags and prop rewrite on open tiles", () =>
        {
            var layout = new IsoRoomLayout { Id = "r", Name = "R", Width = 6, Height = 6, Authored = true };
            for (var y = 0; y < 6; y++)
            {
                for (var x = 0; x < 6; x++)
                {
                    var wall = x == 0 || y == 0 || x == 5 || y == 5;
                    layout.Tiles.Add(new IsoRoomTile
                    {
                        X = x, Y = y, Terrain = wall ? "impassable" : "open", Impassable = wall,
                    });
                }
            }
            layout.Tiles.First(t => t.X == 1 && t.Y == 1).Terrain = "low_cover";
            layout.Tiles.First(t => t.X == 1 && t.Y == 2).Terrain = "high_cover";
            layout.Props.Add(new IsoRoomProp { Id = "p", Kind = "pillar", X = 2, Y = 2, Label = "Pillar" });
            layout.Props.Add(new IsoRoomProp { Id = "a", Kind = "altar", X = 3, Y = 2, Label = "Altar" });
            layout.Props.Add(new IsoRoomProp { Id = "c", Kind = "crate", X = 4, Y = 2, Label = "Crate" });
            var view = IsoRoomCatalog.BuildSafehouseView(layout, [("lead", "Acolyte Vale", "acolyte")]);
            GridTestSupport.True(view.TileAt(0, 0)!.Impassable, "wall");
            GridTestSupport.True(view.TileAt(1, 1)!.HalfCover, "low_cover flag");
            GridTestSupport.True(view.TileAt(1, 2)!.FullCover, "high_cover flag");
            GridTestSupport.Eq("high_cover", view.TileAt(2, 2)!.Terrain);
            GridTestSupport.True(view.TileAt(2, 2)!.FullCover, "pillar");
            GridTestSupport.Eq("high_cover", view.TileAt(3, 2)!.Terrain);
            GridTestSupport.True(view.TileAt(3, 2)!.FullCover, "altar");
            GridTestSupport.Eq("low_cover", view.TileAt(4, 2)!.Terrain);
            GridTestSupport.True(view.TileAt(4, 2)!.HalfCover, "crate");
            GridTestSupport.Eq(36, view.DrawOrder.Count);
        });

        Test("Grid Stage4 Grid-INV-43 exit tiles open on fallback; door prop then makes cover", () =>
        {
            var fallback = IsoRoomCatalog.GenerateFallback("ash_ledger", "unbound_scene", "An Unbound Chamber");
            var exit = fallback.Hotspots.Single(h => h.Kind == "exit");
            GridTestSupport.Eq(5, exit.X);
            GridTestSupport.Eq(8, exit.Y);
            var layoutTile = fallback.Tiles.First(t => t.X == 5 && t.Y == 8);
            GridTestSupport.Eq("open", layoutTile.Terrain);
            GridTestSupport.True(!layoutTile.Impassable, "fallback exit opened");

            var rooms = GridTestSupport.Rooms();
            var safe = IsoRoomCatalog.Resolve(rooms, null, null, "Safe House", safehouse: true);
            var layoutDoor = safe.Tiles.First(t => t.X == 6 && t.Y == 9);
            GridTestSupport.Eq("open", layoutDoor.Terrain);
            GridTestSupport.True(!layoutDoor.Impassable, "authored exit opened");
            var view = IsoRoomCatalog.BuildSafehouseView(safe, [("lead", "Acolyte Vale", "acolyte")]);
            var door = view.TileAt(6, 9)!;
            GridTestSupport.Eq("low_cover", door.Terrain);
            GridTestSupport.True(door.HalfCover, "door prop cover");
            GridTestSupport.True(!IsoExploreMove.IsWalkable(view, 6, 9, "lead"), "exit approached by adjacency");

            var pier = IsoRoomCatalog.Resolve(rooms, "ash_ledger", "pier_nine", "Pier Nine", safehouse: false);
            GridTestSupport.True(!pier.Tiles.First(t => t.X == 12 && t.Y == 9).Impassable, "pier warehouse exit open");
            GridTestSupport.True(!pier.Tiles.First(t => t.X == 2 && t.Y == 9).Impassable, "pier tally exit open");
        });

        Test("Grid Stage4 Grid-INV-44 NPCs placed before retinue; later duplicate names hidden", () =>
        {
            var rooms = GridTestSupport.Rooms();
            var briefing = IsoRoomCatalog.Resolve(rooms, "ash_ledger", "magister_briefing", "The Magister's Study", false);
            var hidden = IsoRoomCatalog.BuildCaseView(
                briefing,
                [("lead", "Acolyte Vale", "acolyte"), ("dup", "Magister Ivelle", "companion"), ("bren2", "Acolyte Bren", "companion")],
                [],
                null);
            GridTestSupport.True(hidden.Actors.Any(a => a.Id == "npc:ivelle" && a.X == 6 && a.Y == 2), "npc first");
            GridTestSupport.True(hidden.Actors.Any(a => a.Id == "lead"), "lead kept");
            GridTestSupport.True(hidden.Actors.All(a => a.Id != "dup"), "later duplicate name hidden");
            GridTestSupport.True(hidden.Actors.All(a => a.Id != "bren2"), "Bren name matches room NPC");

            var leadMatch = IsoRoomCatalog.BuildCaseView(
                briefing, [("lead", "Magister Ivelle", "acolyte")], [], null);
            GridTestSupport.True(leadMatch.Actors.Any(a => a.Id == "lead" && a.Name == "Magister Ivelle"),
                "index 0 never hidden");
            GridTestSupport.True(leadMatch.Actors.Any(a => a.Kind == "npc" && a.Name == "Magister Ivelle"),
                "npc still placed");
        });

        Test("Grid Stage4 Grid-INV-45 non-empty dialogueNpc stamps and skips choice bind", () =>
        {
            var rooms = GridTestSupport.Rooms();
            var briefing = IsoRoomCatalog.Resolve(rooms, "ash_ledger", "magister_briefing", "The Magister's Study", false);
            var view = IsoRoomCatalog.BuildCaseView(
                briefing,
                [("lead", "Acolyte Vale", "acolyte")],
                [new IsoRoomChoice { Id = "take_bren_along", Label = "Take Acolyte Bren along" }],
                "Magister Ivelle");
            GridTestSupport.Eq(2, view.Interactables.Count);
            GridTestSupport.True(view.Interactables.All(i => string.IsNullOrEmpty(i.ChoiceId)), "choices not bound");
            GridTestSupport.True(view.Interactables.Any(i => i.Id == "npc:ivelle" && i.Label == "Magister Ivelle"), "npc stamp");
            GridTestSupport.True(view.Interactables.Any(i => i.Id == "npc:bren"), "bren npc stamp");
            GridTestSupport.Eq("Magister Ivelle", view.TileAt(6, 2)!.InteractableLabel);
        });

        Test("Grid Stage4 Grid-INV-46 Bren choice anchors snap to Acolyte Bren", () =>
        {
            var rooms = GridTestSupport.Rooms();
            var briefing = IsoRoomCatalog.Resolve(rooms, "ash_ledger", "magister_briefing", "The Magister's Study", false);
            foreach (var choice in new[]
                     {
                         new IsoRoomChoice { Id = "take_bren_along", Label = "Take him" },
                         new IsoRoomChoice { Id = "leave_bren_at_safehouse", Label = "Leave him" },
                         new IsoRoomChoice { Id = "dialogue:open:Acolyte Bren", Label = "Talk" },
                         new IsoRoomChoice { Id = "other", Label = "Ask Acolyte Bren" },
                     })
            {
                var view = IsoRoomCatalog.BuildCaseView(
                    briefing, [("lead", "Acolyte Vale", "acolyte")], [choice], null);
                var bound = view.Interactables.First(i => i.ChoiceId == choice.Id);
                GridTestSupport.Eq(9, bound.X, choice.Id + " x");
                GridTestSupport.Eq(7, bound.Y, choice.Id + " y");
            }
        });

        Test("Grid Stage4 Grid-INV-47 fallback FNV seed fixes width, height, props, and empty title", () =>
        {
            void Check(string caseId, string sceneId, string title, uint seed, int w, int h, int props, string name)
            {
                GridTestSupport.Eq(seed, GridTestSupport.Fnv1a32(caseId + "/" + sceneId + "/" + title), "seed " + title);
                var room = IsoRoomCatalog.GenerateFallback(caseId, sceneId, title);
                GridTestSupport.Eq(false, room.Authored);
                GridTestSupport.Eq("fallback:" + caseId + ":" + sceneId, room.Id);
                GridTestSupport.Eq(name, room.Name);
                GridTestSupport.Eq(w, room.Width);
                GridTestSupport.Eq(h, room.Height);
                GridTestSupport.Eq(props, room.Props.Count);
                GridTestSupport.Eq(10 + (int)(seed % 3), room.Width);
                GridTestSupport.Eq(8 + (int)((seed >> 3) % 3), room.Height);
            }
            Check("ash_ledger", "unbound_scene", "An Unbound Chamber", 132842385u, 10, 9, 2, "An Unbound Chamber");
            Check("ash_ledger", "clean_purge", "A Clean Purge", 3723730497u, 10, 9, 4, "A Clean Purge");
            Check("", "", "", 2731697891u, 12, 9, 2, "Emberreach chamber");
            var skipped = IsoRoomCatalog.GenerateFallback("cinder_choir", "clean_purge", "A Clean Purge");
            GridTestSupport.Eq(4231829712u, GridTestSupport.Fnv1a32("cinder_choir/clean_purge/A Clean Purge"));
            GridTestSupport.Eq(10, skipped.Width);
            GridTestSupport.Eq(8, skipped.Height);
            GridTestSupport.Eq(3, skipped.Props.Count, "prop on retinue slot skipped");
            GridTestSupport.True(skipped.Props.All(p => p.Id != "prop_0"), "prop_0 skipped");
            var again = IsoRoomCatalog.GenerateFallback("ash_ledger", "unbound_scene", "An Unbound Chamber");
            GridTestSupport.Eq(7, again.Props[0].X);
            GridTestSupport.Eq(5, again.Props[0].Y);
            GridTestSupport.Eq("crate", again.Props[0].Kind);
            GridTestSupport.Eq("stone", again.Floor);
        });

        Test("Grid Stage4 Grid-INV-48 INV-49 NPC palette hash and exploration callsigns", () =>
        {
            GridTestSupport.Eq("3f6b45", IsoRoomCatalog.RetinueBodyColorHex);
            GridTestSupport.Eq("5b7fa6", IsoRoomCatalog.NpcBodyColor("ivelle", "Magister Ivelle"));
            GridTestSupport.Eq("a5b9ce", IsoRoomCatalog.NpcTrimColor("5b7fa6"));
            GridTestSupport.Eq("9b5c8a", IsoRoomCatalog.NpcBodyColor("bren", "Acolyte Bren"));
            var unknown = IsoRoomCatalog.NpcBodyColor("ghost", "Unknown Shade");
            GridTestSupport.Eq("a87f9e", unknown);
            GridTestSupport.Eq(unknown, IsoRoomCatalog.NpcBodyColor("ghost", "Unknown Shade"));
            GridTestSupport.True(!string.Equals(unknown, IsoRoomCatalog.RetinueBodyColorHex, StringComparison.OrdinalIgnoreCase),
                "fallback never retinue green");
            GridTestSupport.Eq("9b5c8a", IsoRoomCatalog.NpcBodyColor("newcomer", "Newcomer Test"));
            GridTestSupport.Eq("e07a4f", IsoRoomCatalog.NpcBodyColor("x", "Y"));
            GridTestSupport.Eq("cfb9ca", IsoRoomCatalog.NpcTrimColor("a87f9e"));

            GridTestSupport.Eq("YOU", IsoRoomCatalog.ExplorationCallsign(0, "Acolyte Vale"));
            GridTestSupport.Eq("YOU", IsoRoomCatalog.ExplorationCallsign(0, ""));
            GridTestSupport.Eq("Bren", IsoRoomCatalog.ExplorationCallsign(1, "Acolyte Bren"));
            GridTestSupport.Eq("Ally", IsoRoomCatalog.ExplorationCallsign(1, "  "));
            GridTestSupport.Eq("Bren", IsoRoomCatalog.ExplorationCallsign(2, "Bren"));
        });

        Test("Grid Stage4 Grid-INV-45 travel label arrow and BestProp first-prop fallback", () =>
        {
            var rooms = GridTestSupport.Rooms();
            var pier = IsoRoomCatalog.Resolve(rooms, "ash_ledger", "pier_nine", "Pier Nine", false);
            var travel = IsoRoomCatalog.BuildCaseView(
                pier,
                [("lead", "Acolyte Vale", "acolyte")],
                [new IsoRoomChoice { Id = "go", Label = "Leave", Travels = true, Destination = "Cinder Warehouse" }],
                null);
            var exit = travel.Interactables.First(i => i.Kind == "exit");
            GridTestSupport.Eq("[Travel → Cinder Warehouse]", exit.Label);
            GridTestSupport.Eq(12, exit.X);
            GridTestSupport.Eq(9, exit.Y);
            var kept = IsoRoomCatalog.BuildCaseView(
                pier,
                [("lead", "Acolyte Vale", "acolyte")],
                [new IsoRoomChoice { Id = "go", Label = "[Travel → Already]", Travels = true, Destination = "Cinder Warehouse" }],
                null);
            GridTestSupport.Eq("[Travel → Already]", kept.Interactables.First(i => i.Kind == "exit").Label);

            var unrelated = IsoRoomCatalog.BuildCaseView(
                pier,
                [("lead", "Acolyte Vale", "acolyte")],
                [new IsoRoomChoice { Id = "zzz_unrelated", Label = "Zzz unrelated" }],
                null);
            var bound = unrelated.Interactables.First(i => i.ChoiceId == "zzz_unrelated");
            GridTestSupport.Eq(pier.Props[0].X, bound.X);
            GridTestSupport.Eq(pier.Props[0].Y, bound.Y);

            var reroll = IsoRoomCatalog.BuildCaseView(
                pier,
                [("lead", "Acolyte Vale", "acolyte")],
                [new IsoRoomChoice { Id = "reroll_x", Label = "Reroll", IsReroll = true }],
                null);
            GridTestSupport.True(reroll.Interactables.All(i => i.ChoiceId != "reroll_x"), "reroll excluded");
        });

        return tests;
    }
}
