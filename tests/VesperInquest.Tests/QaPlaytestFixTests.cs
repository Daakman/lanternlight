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
