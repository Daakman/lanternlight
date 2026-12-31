using VesperInquest.Core;
using VesperInquest.Playtester;

static class PlaytestFixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-playtest-fix-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh() => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: SaveDir());

        void WalkToOmen(GameShell shell)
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
        }

        void FinishLead(GameShell shell)
        {
            WalkToOmen(shell);
            shell.RollOmenPackage();
            True(shell.AdvanceCharGen());
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            True(shell.FinishCharGen(), shell.LastError);
        }

        Test("omen package rolls once and locks until a new chargen session", () =>
        {
            var shell = Fresh();
            WalkToOmen(shell);
            True(shell.CharGenScreen().CanRollOmenPackage, "fresh omen step should allow a roll");
            shell.RollOmenPackage();
            var first = shell.CharGenScreen();
            True(first.WoundsRoll is not null && first.SparksRoll is not null && first.OmenRoll is not null);
            True(!first.CanRollOmenPackage, "omen package stayed unlocked after the first roll");
            var wounds = first.WoundsRoll;
            var sparks = first.SparksRoll;
            var omen = first.OmenRoll;
            shell.RollOmenPackage();
            var locked = shell.CharGenScreen();
            Eq(wounds, locked.WoundsRoll);
            Eq(sparks, locked.SparksRoll);
            Eq(omen, locked.OmenRoll);
            True(shell.LastError.Contains("only once", StringComparison.OrdinalIgnoreCase), shell.LastError);
            shell.StartNewCampaign();
            WalkToOmen(shell);
            True(shell.CharGenScreen().CanRollOmenPackage, "new chargen session did not reset the omen lock");
            True(shell.CharGenScreen().OmenRoll is null, "new chargen session kept the previous omen roll");
        });

        Test("characteristic rolls can still be repeated", () =>
        {
            var shell = Fresh();
            shell.StartNewCampaign();
            shell.SetCharGenName("Acolyte Vale");
            True(shell.AdvanceCharGen());
            shell.SelectHomeworld("lantern_archive");
            True(shell.AdvanceCharGen());
            shell.SelectBackground("archive_copyist");
            True(shell.AdvanceCharGen());
            shell.SelectCareer("case_scribe");
            True(shell.AdvanceCharGen());
            shell.RollCharacteristics();
            var first = new Dictionary<string, int>(shell.CharGenScreen().Characteristics);
            True(first.Count > 0, "characteristics were not rolled");
            shell.RollCharacteristics();
            True(shell.CharGenScreen().Characteristics.Count > 0, "characteristic reroll was blocked");
            True(string.IsNullOrEmpty(shell.LastError), shell.LastError);
        });

        Test("magister study keeps a single Acolyte Bren and Ivelle explains the leave-behind", () =>
        {
            var catalog = IsoRoomCatalog.Load(TestPaths.FindDataDir());
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "magister_briefing", "The Magister's Study", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                room,
                [("lead", "Acolyte Vale", "acolyte"), (GameShell.CompanionBrenId, "Acolyte Bren", "companion")],
                [
                    new IsoRoomChoice { Id = "dialogue:open:Magister Ivelle", Label = "Speak with Magister Ivelle" },
                    new IsoRoomChoice { Id = "dialogue:open:Acolyte Bren", Label = "Speak with Acolyte Bren" },
                    new IsoRoomChoice { Id = "take_bren_along", Label = "Tell Acolyte Bren to come with you" },
                    new IsoRoomChoice { Id = "leave_bren_at_safehouse", Label = "Tell Acolyte Bren to stay behind" },
                    new IsoRoomChoice { Id = "depart_for_pier_nine", Label = "[Travel → Pier Nine]", Travels = true, Destination = "Pier Nine" },
                ],
                null);
            Eq(1, view.Actors.Count(actor => actor.Name == "Acolyte Bren"));
            var bren = view.Actors.First(actor => actor.Name == "Acolyte Bren");
            True(view.Interactables.Any(item => item.X == bren.X && item.Y == bren.Y && item.ChoiceId == "take_bren_along"),
                "come-with-you choice was not bound to Acolyte Bren");
            True(view.Interactables.Any(item => item.X == bren.X && item.Y == bren.Y && item.ChoiceId == "leave_bren_at_safehouse"),
                "stay-behind choice was not bound to Acolyte Bren");

            var shell = Fresh();
            FinishLead(shell);
            True(shell.Case().Choices.Any(choice => choice.Id == "dialogue:open:Magister Ivelle"));
            True(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            var ask = shell.Case().Choices.FirstOrDefault(choice => choice.Id == "ask_about_acolyte_bren");
            True(ask is not null, "Ivelle is missing the Bren leave-behind question");
            True(!ask!.Label.Contains("target", StringComparison.OrdinalIgnoreCase));
            True(shell.ChooseCase("ask_about_acolyte_bren"), shell.LastError);
            True(shell.Case().OutcomeNarrative.Contains("Safe House"), shell.Case().OutcomeNarrative);
            True(shell.Case().OutcomeNarrative.Contains("retinue") || shell.Case().OutcomeNarrative.Contains("Bren"), shell.Case().OutcomeNarrative);
            True(!shell.Case().OutcomeNarrative.Contains(" cell", StringComparison.OrdinalIgnoreCase));
        });

        Test("leaving the safe house or study requires a Bren come-or-stay decision", () =>
        {
            var shell = Fresh();
            FinishLead(shell);
            True(!shell.BrenDutyDecided, "Bren duty started decided");
            True(!shell.ChooseCase("depart_for_pier_nine"), "study travel succeeded before deciding with Bren");
            True(shell.LastError.Contains("Acolyte Bren"), shell.LastError);
            shell.OpenHub();
            shell.LeaveSafehouse();
            Eq(ShellScreen.Hub, shell.Screen);
            True(shell.LastError.Contains("Acolyte Bren"), shell.LastError);
            True(shell.ChooseCase("dialogue:open:Acolyte Bren"), shell.LastError);
            Eq("Acolyte Bren", shell.Case().DialogueNpc);
            True(shell.Case().Choices.Any(choice => choice.Id == "take_bren_along"));
            True(shell.Case().Choices.Any(choice => choice.Id == "leave_bren_at_safehouse"));
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
            True(shell.BrenDutyDecided);
            shell.OpenHub();
            shell.LeaveSafehouse();
            Eq(ShellScreen.Case, shell.Screen);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            Eq("pier_nine", shell.Case().SceneId);
        });

        Test("playtester Hub offers the Bren duty decision so Leave is not a dead end", () =>
        {
            var shell = Fresh();
            FinishLead(shell);
            True(!shell.BrenDutyDecided, "Bren duty started decided");
            shell.OpenHub();
            shell.LeaveSafehouse();
            Eq(ShellScreen.Hub, shell.Screen);
            True(shell.LastError.Contains("Acolyte Bren"), shell.LastError);
            PlayerScreen.Render(shell, out var actions);
            var brenAction = actions.FirstOrDefault(action =>
                action.Label.StartsWith("Leave Acolyte Bren", StringComparison.Ordinal)
                || action.Label.StartsWith("Take Acolyte Bren", StringComparison.Ordinal));
            True(brenAction is not null, "Hub render offers no Acolyte Bren duty decision");
            True(brenAction!.Apply(), "Hub Bren duty action was rejected: " + shell.LastError);
            True(shell.BrenDutyDecided, "Hub Bren duty action did not decide Bren");
            Eq(ShellScreen.Case, shell.Screen);
        });

        Test("exploration pathfinding walks around blocked tiles and stops adjacent to interact", () =>
        {
            var catalog = IsoRoomCatalog.Load(TestPaths.FindDataDir());
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "magister_briefing", "The Magister's Study", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                room,
                [("lead", "Acolyte Vale", "acolyte")],
                [new IsoRoomChoice { Id = "dialogue:open:Magister Ivelle", Label = "Speak with Magister Ivelle" }],
                null);
            var lead = view.Actors.First(actor => actor.Kind == "retinue");
            var ivelle = view.Actors.First(actor => actor.Name == "Magister Ivelle");
            True(!IsoExploreMove.CanInteract(view, lead.X, lead.Y, ivelle.X, ivelle.Y, lead.Id) || IsoExploreMove.Chebyshev(lead.X, lead.Y, ivelle.X, ivelle.Y) <= 1);
            var dest = IsoExploreMove.NearestApproach(view, lead.X, lead.Y, ivelle.X, ivelle.Y, lead.Id);
            True(dest is not null, "no approach tile beside Magister Ivelle");
            True(IsoExploreMove.CanInteract(view, dest!.Value.X, dest.Value.Y, ivelle.X, ivelle.Y, lead.Id), "approach tile is not adjacent");
            var path = IsoExploreMove.FindPath(view, lead.X, lead.Y, dest.Value.X, dest.Value.Y, lead.Id);
            True(path.Count >= 1, "path to Ivelle was empty");
            True(path[0] == (lead.X, lead.Y), "path did not start on the walker");
            True(path[^1] == dest.Value, "path did not end on the approach tile");
            foreach (var step in path)
                True(IsoExploreMove.IsWalkable(view, step.X, step.Y, lead.Id) || step == (lead.X, lead.Y), $"path stepped onto blocked tile {step}");
        });

        Test("exploration interactions bind to NPCs props or exits rather than empty gold tiles", () =>
        {
            var catalog = IsoRoomCatalog.Load(TestPaths.FindDataDir());
            var pier = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "pier_nine", "Pier Nine", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                pier,
                [("lead", "Acolyte Vale", "acolyte")],
                [
                    new IsoRoomChoice { Id = "search_pilings", Label = "Search the pilings" },
                    new IsoRoomChoice { Id = "take_quiet_brief", Label = "Change into plain clothes" },
                    new IsoRoomChoice { Id = "go_warehouse_from_search", Label = "[Travel → Cinder Warehouse]", Travels = true, Destination = "Cinder Warehouse" },
                ],
                null);
            foreach (var item in view.Interactables)
            {
                var onNpc = view.Actors.Any(actor => actor.Kind == "npc" && actor.X == item.X && actor.Y == item.Y);
                var onProp = view.Props.Any(prop => prop.X == item.X && prop.Y == item.Y);
                True(onNpc || onProp || item.Kind == "exit", $"interactable {item.Id} sat on an empty tile ({item.X},{item.Y})");
            }
            True(view.Interactables.Any(item => item.ChoiceId == "search_pilings"), "search pilings missing");
            var search = view.Interactables.First(item => item.ChoiceId == "search_pilings");
            True(view.Props.Any(prop => prop.X == search.X && prop.Y == search.Y), "search pilings was not attached to a world object");

            var house = IsoRoomCatalog.BuildSafehouseView(
                IsoRoomCatalog.Resolve(catalog, null, null, "Safe House", safehouse: true),
                [("lead", "Acolyte Vale", "acolyte")]);
            foreach (var action in new[] { "downtime", "loadout", "spend_xp", "save", "leave" })
            {
                var item = house.Interactables.First(row => row.Action == action);
                True(house.Props.Any(prop => prop.X == item.X && prop.Y == item.Y), action + " was not attached to a Safe House object");
            }
        });

        Test("hovering a person reports the actor so the background tile can stay unhighlighted", () =>
        {
            var catalog = IsoRoomCatalog.Load(TestPaths.FindDataDir());
            var room = IsoRoomCatalog.Resolve(catalog, "ash_ledger", "magister_briefing", "The Magister's Study", safehouse: false);
            var view = IsoRoomCatalog.BuildCaseView(
                room,
                [("lead", "Acolyte Vale", "acolyte")],
                [new IsoRoomChoice { Id = "dialogue:open:Magister Ivelle", Label = "Speak with Magister Ivelle" }],
                null);
            var ivelle = view.Actors.First(actor => actor.Name == "Magister Ivelle");
            var centre = IsoRoomCatalog.Project(ivelle.X, ivelle.Y);
            var pick = IsoRoomCatalog.PickExplore(centre.X, centre.Y - 20f, view);
            True(pick is not null, "NPC hover pick missed");
            Eq(ivelle.Id, pick!.ActorId);
            Eq("Magister Ivelle", pick.HoverLabel);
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
