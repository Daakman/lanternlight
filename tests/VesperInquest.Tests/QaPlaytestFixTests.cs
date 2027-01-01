using VesperInquest.Core;

static class QaPlaytestFixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var dataDir = TestPaths.FindDataDir();
        var catalog = IsoRoomCatalog.Load(dataDir);

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-qa-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh() => new(dataDir, seed: 42, saveDirectory: SaveDir());

        void FinishWizard(GameShell shell)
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
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
        }

        Test("companion exploration tag uses a short name instead of a lone number", () =>
        {
            Eq("YOU", IsoRoomCatalog.ExplorationCallsign(0, "Acolyte Vale"));
            Eq("Bren", IsoRoomCatalog.ExplorationCallsign(1, "Acolyte Bren"));
            True(IsoRoomCatalog.ExplorationCallsign(1, "Acolyte Bren") != "1");
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "pier_nine", "Pier Nine", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                room,
                [("lead", "Acolyte Vale", "acolyte"), ("companion_bren", "Acolyte Bren", "companion")],
                [new IsoRoomChoice { Id = "search_pilings", Label = "Search the pilings" }],
                null);
            var bren = view.Actors.First(actor => actor.Name == "Acolyte Bren");
            Eq("Bren", bren.Callsign);
            True(bren.Callsign.Any(char.IsLetter), "companion tag should be a name, not a lone number");
        });

        Test("safe house view draws a stay-behind Bren token", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, null, null, "Safe House", safehouse: true);
            var view = IsoRoomCatalog.BuildSafehouseView(room,
            [
                ("lead", "Acolyte Vale", "acolyte"),
                ("companion_bren", "Acolyte Bren", "companion"),
            ]);
            True(view.Actors.Any(actor => actor.Id == "companion_bren" && actor.Name == "Acolyte Bren"),
                "stay-behind Bren missing from the Safe House");
            Eq("Bren", view.Actors.First(actor => actor.Id == "companion_bren").Callsign);
        });

        Test("safe house leave plate does not intersect token name or callsign labels", () =>
        {
            var room = IsoRoomCatalog.Resolve(catalog, null, null, "Safe House", safehouse: true);
            var view = IsoRoomCatalog.BuildSafehouseView(room,
            [
                ("lead", "Acolyte Vale", "acolyte"),
                ("companion_bren", "Acolyte Bren", "companion"),
            ]);
            var leave = view.Interactables.First(item => item.Action == "leave");
            var plateText = "Leave the Safe House";
            var plateWidth = IsoLabelLayout.EstimateTextWidth(plateText, IsoLabelLayout.ExitFontSize) + 12f;
            var plateHeight = IsoLabelLayout.LabelLineHeight + 8f;
            var labels = view.Actors.SelectMany(actor => IsoLabelLayout.TokenLabelRects(actor)).ToList();
            var plate = IsoLabelLayout.PlaceExitPlate(leave.X, leave.Y, plateWidth, plateHeight, view.Width, view.Height, labels);
            foreach (var actor in view.Actors)
            {
                foreach (var label in IsoLabelLayout.TokenLabelRects(actor))
                    True(!plate.Intersects(label), $"{actor.Name} label intersects the leave plate");
            }
            True(plate.Width > 40f && plate.Height >= 14f, "leave plate collapsed");
        });

        Test("exit plate sweep finds a clear spot when the usual candidates are blocked", () =>
        {
            // Block the four primary candidates for a 120x22 plate on the
            // (6,9) door tile of a 12x10 room: lifted, below, left, right.
            var centre = IsoMath.TileToScreen(6, 9);
            IsoScreenRect Blocked(float top, float left) => new(left, top, 120f, 22f);
            var avoid = new List<IsoScreenRect>
            {
                Blocked(centre.Y - IsoLabelLayout.ExitPlateLift - 22f, centre.X - 60f),
                Blocked(centre.Y + 18f, centre.X - 60f),
                Blocked(centre.Y - 11f, centre.X - 128f),
                Blocked(centre.Y - 11f, centre.X + 8f),
            };
            var plate = IsoLabelLayout.PlaceExitPlate(6, 9, 120f, 22f, 12, 10, avoid);
            foreach (var blocker in avoid)
                True(!plate.Intersects(blocker), $"exit plate {plate} still intersects blocker {blocker}");
            var bounds = IsoMath.BoardBounds(12, 10);
            True(plate.X >= bounds.MinX + 2f - 0.01f && plate.Y >= bounds.MinY + 2f - 0.01f
                && plate.Right <= bounds.MaxX - 2f + 0.01f && plate.Bottom <= bounds.MaxY - 2f + 0.01f,
                $"exit plate {plate} escaped board bounds {bounds}");
        });

        Test("Magister's Study and Harbour Tally Office exit plates avoid token labels and each other", () =>
        {
            void CheckRoom(string caseId, string sceneId, string travelLabel, string destination)
            {
                var room = IsoRoomCatalog.Resolve(catalog, caseId, sceneId, sceneId, safehouse: false);
                var view = IsoRoomCatalog.BuildCaseView(room,
                    [("lead", "Acolyte Vale", "acolyte"), ("companion_bren", "Acolyte Bren", "companion")],
                    [new IsoRoomChoice { Id = "travel", Label = travelLabel, Travels = true, Destination = destination }],
                    null);
                var exitTiles = view.Tiles
                    .Where(tile => tile.InteractableKind == "exit" && !string.IsNullOrEmpty(tile.InteractableLabel))
                    .ToList();
                True(exitTiles.Count > 0, $"{sceneId} has no exit tile");
                var tokenAvoid = view.Actors.SelectMany(actor => IsoLabelLayout.TokenAvoidRects(actor)).ToList();
                var placed = new List<IsoScreenRect>();
                var bounds = IsoMath.BoardBounds(view.Width, view.Height);
                foreach (var tile in exitTiles)
                {
                    var avoid = new List<IsoScreenRect>(tokenAvoid);
                    avoid.AddRange(placed);
                    var plate = IsoLabelLayout.PlaceExitPlate(
                        tile.X, tile.Y, 140f, IsoLabelLayout.LabelLineHeight + 8f, view.Width, view.Height, avoid);
                    foreach (var blocker in tokenAvoid)
                        True(!plate.Intersects(blocker), $"{sceneId} exit plate {plate} intersects token label {blocker}");
                    foreach (var other in placed)
                        True(!plate.Intersects(other), $"{sceneId} exit plate {plate} intersects earlier plate {other}");
                    True(plate.X >= bounds.MinX + 2f - 0.01f && plate.Y >= bounds.MinY + 2f - 0.01f
                        && plate.Right <= bounds.MaxX - 2f + 0.01f && plate.Bottom <= bounds.MaxY - 2f + 0.01f,
                        $"{sceneId} exit plate {plate} escaped board bounds {bounds}");
                    placed.Add(plate);
                }
            }
            CheckRoom("ash_ledger", "magister_briefing", "Leave the study", "Pier Nine");
            CheckRoom("ash_ledger", "tally_office", "Return to Pier Nine", "Pier Nine");
        });

        Test("progression characteristic advances use chargen display names", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.OpenHub();
            shell.OpenSpendXp();
            var view = shell.SpendXp();
            True(view.Characteristics.Count > 0, "SpendXp listed no characteristic advances");
            foreach (var advance in view.Characteristics)
            {
                var expected = advance.Id switch
                {
                    "mel" => "Melee (MEL)",
                    "mrk" => "Marksmanship (MRK)",
                    "str" => "Strength (STR)",
                    "tgh" => "Toughness (TGH)",
                    "agil" => "Agility (AGIL)",
                    "int" => "Intelligence (INT)",
                    "per" => "Perception (PER)",
                    "wp" => "Willpower (WP)",
                    "prs" => "Presence (PRS)",
                    _ => advance.Id.ToUpperInvariant(),
                };
                Eq(expected, advance.Label, $"characteristic advance '{advance.Id}' label");
            }
        });

        Test("wipe leaves no fieldable acolyte and retry tells the player to use the Safe House", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            True(shell.ChooseCase("demand_escort"), shell.LastError);
            True(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            Eq(ShellScreen.Battle, shell.Screen);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            True(shell.Party!.Members.Where(member => member.Active)
                .All(member => member.Snapshot.Wounds <= 0 || member.Snapshot.Incapacitated),
                "wipe should leave no standing active acolyte");
            True(!shell.EnterPendingEncounter(), "wiped retinue should not enter the grid");
            True(shell.LastError.Contains("Safe House", StringComparison.OrdinalIgnoreCase), shell.LastError);
            True(shell.LastMessage.Contains("Safe House", StringComparison.OrdinalIgnoreCase), shell.LastMessage);
            True(shell.LastError.Contains("patched up", StringComparison.OrdinalIgnoreCase)
                || shell.LastError.Contains("Return to the Safe House", StringComparison.OrdinalIgnoreCase),
                shell.LastError);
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
