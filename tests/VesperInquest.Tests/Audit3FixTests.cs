using System.Text.Json;
using VesperInquest.Core;

static class Audit3FixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-audit3-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh(string? saveDir = null) => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: saveDir ?? SaveDir());

        void FinishLead(GameShell shell)
        {
            shell.StartNewCampaign();
            shell.SetCharGenName("Acolyte Vale");
            True(shell.AdvanceCharGen());
            shell.SelectHomeworld("lantern_archive");
            True(shell.AdvanceCharGen());
            shell.SelectBackground("archive_copyist");
            True(shell.AdvanceCharGen());
            shell.SelectCareer("case_scribe");
            True(shell.AdvanceCharGen());
            shell.SetStatMode("rolled");
            shell.RollCharacteristics();
            True(shell.AdvanceCharGen());
            var gen = shell.CharGenScreen();
            shell.SelectSkill(gen.Skills[0].Id);
            shell.SelectTalent(gen.Talents[0].Id);
            True(shell.AdvanceCharGen());
            shell.RollOmenPackage();
            True(shell.AdvanceCharGen());
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            True(shell.FinishCharGen());
        }

        void DecideWithBren(GameShell shell)
        {
            True(shell.ChooseCase("dialogue:open:Acolyte Bren"), shell.LastError);
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
            True(shell.BrenDutyDecided);
        }

        Test("combat fallbacks use the bound data directory, not the default lookup", () =>
        {
            var custom = Path.Combine(Path.GetTempPath(), "vesperinquest-bound-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyDirectory(TestPaths.FindDataDir(), custom);
                TacticalLoop.BindDataDirectory(custom);
                List<LoopCombatant> Roster() =>
                [
                    new() { Id = "acolyte_1", Faction = "lanternate", Agility = 35, Melee = 35, Marksmanship = 35, Tgh = 35, Wp = 35, Wounds = 10, WoundsMax = 10, X = 3, Y = 10 },
                    new() { Id = "knife_1", Faction = "opposition", Agility = 30, Melee = 30, Marksmanship = 25, Tgh = 30, Wp = 25, Wounds = 6, WoundsMax = 6, TemplateId = "gutter_knife_pack", AiRole = "skirmisher", X = 8, Y = 1 },
                ];
                // No catalog, grid catalog, or bestiary is passed: every
                // fallback must resolve through the bound folder.
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", Roster(), 42);
                Eq("active", state.Status);
                var begun = TacticalLoop.BeginTurn(state);
                True(begun.Begin?.Ok == true || begun.Advance is not null);
                var guard = 0;
                while (state.Status == "active" && guard++ < 32)
                {
                    var current = TacticalLoop.CurrentCombatant(state)!;
                    if (TacticalLoop.IsPlayerFaction(current.Faction))
                        TacticalLoop.ExecuteAction(state, "end_turn");
                    else
                        TacticalLoop.RunAiTurn(state);
                }
                True(state.Status != "active" || state.RoundNumber >= 2,
                    $"turns did not advance (status={state.Status}, round={state.RoundNumber})");

                // Removing bestiary.json from the bound copy must break the
                // template AI fallback instead of falling back to the default
                // data directory, where the file still exists.
                File.Delete(Path.Combine(custom, "bestiary.json"));
                var second = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", Roster(), 42);
                var advances = 0;
                while (second.Status == "active" && TacticalLoop.CurrentCombatant(second) is { Faction: "lanternate" } && advances++ < 8)
                    TacticalLoop.ExecuteAction(second, "end_turn");
                Throws<FileNotFoundException>(() => TacticalLoop.RunAiTurn(second));

                // Same for the grid: with tactical_maps.json gone from the
                // bound copy, starting an encounter must fail, not silently
                // use the default lookup.
                File.Delete(Path.Combine(custom, "tactical_maps.json"));
                Throws<FileNotFoundException>(() => TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", Roster(), 42));
            }
            finally
            {
                TacticalLoop.BindDataDirectory(null);
                if (Directory.Exists(custom)) Directory.Delete(custom, true);
            }
        });

        IsoRoomView OpenView(params (int X, int Y)[] blocked)
        {
            var blockedSet = blocked.ToHashSet();
            var view = new IsoRoomView { RoomId = "probe", Name = "Probe", Width = 3, Height = 3 };
            for (var y = 0; y < 3; y++)
                for (var x = 0; x < 3; x++)
                    view.Tiles.Add(new IsoRoomTile { X = x, Y = y, Impassable = blockedSet.Contains((x, y)) });
            view.Actors.Add(new IsoRoomActor { Id = "lead", Name = "Lead", Kind = "retinue", X = 0, Y = 0 });
            return view;
        }

        Test("FindPath does not cut across a blocked corner", () =>
        {
            var view = OpenView((1, 0));
            var path = IsoExploreMove.FindPath(view, 0, 0, 1, 1, "lead");
            True(path.Count == 3, $"expected a two-step detour, got {string.Join("->", path)}");
            Eq((0, 0), path[0]);
            Eq((0, 1), path[1]);
            Eq((1, 1), path[2]);

            var sealedCorner = OpenView((1, 0), (0, 1));
            Eq(0, IsoExploreMove.FindPath(sealedCorner, 0, 0, 1, 1, "lead").Count);

            var open = OpenView();
            var direct = IsoExploreMove.FindPath(open, 0, 0, 1, 1, "lead");
            Eq(2, direct.Count);
        });

        Test("CanInteract rejects a diagonal across a blocked corner", () =>
        {
            var blocked = OpenView((1, 0));
            True(!IsoExploreMove.CanInteract(blocked, 0, 0, 1, 1, "lead"));
            True(IsoExploreMove.CanInteract(blocked, 0, 1, 1, 1, "lead"), "orthogonal adjacency should still work");
            True(!IsoExploreMove.CanInteract(blocked, 0, 0, 2, 2, "lead"), "non-adjacent should fail");
            True(IsoExploreMove.CanInteract(OpenView(), 0, 0, 1, 1, "lead"), "open diagonal should work");
        });

        Test("NearestApproach stays consistent with the corner rule", () =>
        {
            var blocked = OpenView((1, 0));
            var dest = IsoExploreMove.NearestApproach(blocked, 0, 0, 1, 1, "lead");
            True(dest is not null, "no approach tile found");
            Eq((0, 1), dest!.Value);
            True(IsoExploreMove.CanInteract(blocked, dest.Value.X, dest.Value.Y, 1, 1, "lead"));

            var open = OpenView();
            var already = IsoExploreMove.NearestApproach(open, 0, 0, 1, 1, "lead");
            Eq((0, 0), already!.Value);
        });

        Test("bren_duty_decided is parsed before replacement and kept on failed load", () =>
        {
            var dir = SaveDir();
            try
            {
                var undecided = Fresh(dir);
                FinishLead(undecided);
                True(!undecided.BrenDutyDecided);
                True(undecided.SaveGame("bren_undecided"));

                var decided = Fresh(dir);
                FinishLead(decided);
                DecideWithBren(decided);
                True(decided.LoadGame("bren_undecided"));
                True(!decided.BrenDutyDecided, "load did not restore the undecided flag");

                DecideWithBren(decided);
                var path = Path.Combine(dir, "bren_undecided.json");
                var valid = File.ReadAllText(path);

                // A save that cannot be parsed fails before anything is applied.
                File.WriteAllText(path, "{not a save}");
                True(!decided.LoadGame("bren_undecided"));
                True(decided.BrenDutyDecided, "unparsable save changed the Bren decision");

                // A save that parses, carries bren_duty_decided = false, and then
                // fails later: skirmish_only is read while the loaded screen is
                // restored, after the saved Bren flag has been applied.
                File.WriteAllText(path, valid);
                var envelope = SaveLoad.ParseObject(valid);
                var payload = (Dictionary<string, object?>)envelope["payload"]!;
                var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
                True(shellBlob["bren_duty_decided"] is false, "saved flag should be undecided");
                shellBlob["skirmish_only"] = new List<object?>();
                envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
                File.WriteAllText(path, SaveLoad.CanonicalJson(envelope));
                True(!decided.LoadGame("bren_undecided"), "tampered save should fail to load");
                True(decided.BrenDutyDecided, "failed load kept the saved Bren flag instead of rolling back");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        });


        Test("FromJson without a data directory uses the bound data directory's maps", () =>
        {
            var custom = Path.Combine(Path.GetTempPath(), "vesperinquest-bound-maps-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyDirectory(TestPaths.FindDataDir(), custom);
                List<LoopCombatant> Roster() =>
                [
                    new() { Id = "acolyte_1", Faction = "lanternate", Agility = 35, Melee = 35, Marksmanship = 35, Tgh = 35, Wp = 35, Wounds = 10, WoundsMax = 10, X = 3, Y = 10 },
                    new() { Id = "knife_1", Faction = "opposition", Agility = 30, Melee = 30, Marksmanship = 25, Tgh = 30, Wp = 25, Wounds = 6, WoundsMax = 6, TemplateId = "gutter_knife_pack", AiRole = "skirmisher", X = 8, Y = 1 },
                ];
                var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", Roster(), 42);
                var saved = System.Text.Json.Nodes.JsonNode.Parse(TacticalLoop.SerializeEncounter(state))!.AsObject();
                var marked = false;
                foreach (var row in saved["board"]!["tiles"]!.AsArray())
                {
                    var cells = row!.AsArray();
                    for (var x = 0; x < cells.Count && !marked; x++)
                    {
                        if (cells[x]!.GetValue<string>() != "open") continue;
                        cells[x] = "probe_floor";
                        marked = true;
                    }
                    if (marked) break;
                }
                True(marked, "no open tile to mark");

                // The custom copy adds a terrain the default maps do not have,
                // and the saved board uses it.
                var mapsPath = Path.Combine(custom, "tactical_maps.json");
                var maps = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(mapsPath))!.AsObject();
                var terrain = maps["terrain"]!.AsObject();
                var probe = terrain["open"]!.DeepClone().AsObject();
                probe["id"] = "probe_floor";
                terrain["probe_floor"] = probe;
                File.WriteAllText(mapsPath, maps.ToJsonString());

                using var doc = JsonDocument.Parse(saved.ToJsonString());
                var payload = doc.RootElement.Clone();
                TacticalLoop.BindDataDirectory(custom);
                var restored = TacticalEncounterState.FromJson(payload);
                True(restored.Board.Tiles.Any(row => row.Contains("probe_floor")), "restored board lost the custom terrain");

                // Unbound again, the same payload is checked against the
                // default maps, which do not know the custom terrain.
                TacticalLoop.BindDataDirectory(null);
                Throws<TacticalGridException>(() => TacticalEncounterState.FromJson(payload));
            }
            finally
            {
                TacticalLoop.BindDataDirectory(null);
                if (Directory.Exists(custom)) Directory.Delete(custom, true);
            }
        });

        return tests;
    }

    static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        foreach (var sub in Directory.GetDirectories(source))
            CopyDirectory(sub, Path.Combine(destination, Path.GetFileName(sub)));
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

    static void Throws<TException>(Action body) where TException : Exception
    {
        try { body(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }
}
