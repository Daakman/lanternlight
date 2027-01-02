using VesperInquest.Core;

/// <summary>Headless Session states that Renderer INV-33/34/35/59/60 read.</summary>
static class RendererCaseContractTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        GameShell Fresh() => new(TestPaths.FindDataDir(), seed: 42,
            saveDirectory: Path.Combine(Path.GetTempPath(), "vesper-renderer-case-" + Guid.NewGuid().ToString("N")));

        void Finish(GameShell shell, bool decideBren)
        {
            shell.StartNewCampaign();
            shell.SetCharGenName("Acolyte Vale");
            RendererTestSupport.True(shell.AdvanceCharGen());
            shell.SelectHomeworld("lantern_archive");
            RendererTestSupport.True(shell.AdvanceCharGen());
            shell.SelectBackground("archive_copyist");
            RendererTestSupport.True(shell.AdvanceCharGen());
            shell.SelectCareer("case_scribe");
            RendererTestSupport.True(shell.AdvanceCharGen());
            shell.SetStatMode("rolled");
            shell.RollCharacteristics();
            RendererTestSupport.True(shell.AdvanceCharGen());
            var gen = shell.CharGenScreen();
            shell.SelectSkill(gen.Skills[0].Id);
            shell.SelectTalent(gen.Talents[0].Id);
            RendererTestSupport.True(shell.AdvanceCharGen());
            shell.RollOmenPackage();
            RendererTestSupport.True(shell.AdvanceCharGen());
            shell.SelectLoadout("enforcer_kit");
            RendererTestSupport.True(shell.AdvanceCharGen());
            RendererTestSupport.True(shell.FinishCharGen());
            if (decideBren)
                RendererTestSupport.True(shell.ChooseCase("take_bren_along"), shell.LastError);
        }

        Test("Renderer-INV-33 CaseView outcome key fields after Ivelle answer", () =>
        {
            var shell = Fresh();
            Finish(shell, true);
            RendererTestSupport.True(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            RendererTestSupport.True(shell.ChooseCase("ask_why_pier_nine"), shell.LastError);
            var view = shell.Case();
            RendererTestSupport.Eq("magister_briefing", view.SceneId);
            RendererTestSupport.True(view.InDialogue, "dialogue");
            RendererTestSupport.True(view.OutcomeNarrative.StartsWith("Ivelle taps the warrant.", StringComparison.Ordinal), view.OutcomeNarrative);
            RendererTestSupport.True(!view.PendingReroll, "no reroll");
            var key = view.SceneId + "|" + view.OutcomeNarrative + "|" + view.PendingReroll;
            RendererTestSupport.Eq("magister_briefing|" + view.OutcomeNarrative + "|False", key);
        });

        Test("Renderer-INV-34 pending encounter clears choices; failed search sets PendingReroll", () =>
        {
            var shell = Fresh();
            Finish(shell, true);
            RendererTestSupport.True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            shell.ForcedRoll = 1;
            RendererTestSupport.True(shell.ChooseCase("take_quiet_brief"), shell.LastError);
            shell.ForcedRoll = 100;
            RendererTestSupport.True(shell.ChooseCase("search_pilings"), shell.LastError);
            RendererTestSupport.True(shell.Case().PendingReroll, "PendingReroll");
            RendererTestSupport.True(shell.Case().Choices.Any(choice => choice.IsReroll), "reroll choice");
            shell.ForcedRoll = 1;
            var reroll = shell.Case().Choices.First(choice => choice.Id.StartsWith("reroll:", StringComparison.Ordinal));
            RendererTestSupport.True(shell.ChooseCase(reroll.Id), shell.LastError);
            RendererTestSupport.True(shell.ChooseCase("go_warehouse_from_search"), shell.LastError);
            RendererTestSupport.True(shell.ChooseCase("force_warehouse"), shell.LastError);
            RendererTestSupport.True(shell.Case().PendingEncounter, "pending encounter");
            RendererTestSupport.Eq(0, shell.Case().Choices.Count, "choices cleared");
        });

        Test("Renderer-INV-35 incomplete ending scene has zero Case choices", () =>
        {
            var shell = Fresh();
            Finish(shell, true);
            shell.CampaignState!.CaseState!.CurrentSceneId = "clean_purge";
            shell.CampaignState.CaseState.Completed = false;
            var view = shell.Case();
            RendererTestSupport.Eq("clean_purge", view.SceneId);
            RendererTestSupport.Eq(0, view.Choices.Count);
            RendererTestSupport.True(!view.PendingEncounter);
            RendererTestSupport.True(!view.Completed);
        });

        Test("Renderer-INV-60 study choices include the three Bren duty ids before the decision", () =>
        {
            var shell = Fresh();
            Finish(shell, false);
            var ids = shell.Case().Choices.Select(choice => choice.Id).ToList();
            RendererTestSupport.True(ids.Contains("take_bren_along"));
            RendererTestSupport.True(ids.Contains("leave_bren_at_safehouse"));
            RendererTestSupport.True(ids.Contains("dialogue:open:Acolyte Bren"));
            RendererTestSupport.Eq("Tell Acolyte Bren to come with you",
                shell.Case().Choices.First(choice => choice.Id == "take_bren_along").Label);
            RendererTestSupport.Eq("Tell Acolyte Bren to stay behind",
                shell.Case().Choices.First(choice => choice.Id == "leave_bren_at_safehouse").Label);
            RendererTestSupport.Eq("Speak with Acolyte Bren",
                shell.Case().Choices.First(choice => choice.Id == "dialogue:open:Acolyte Bren").Label);
        });

        Test("Renderer-INV-59 Bren tile interactables already carry the three duty labels", () =>
        {
            var shell = Fresh();
            Finish(shell, false);
            var catalog = IsoRoomCatalog.Load(TestPaths.FindDataDir());
            var view = shell.Case();
            var room = IsoRoomCatalog.Resolve(catalog, view.CaseId, view.SceneId, view.SceneTitle, safehouse: false);
            var choices = view.Choices.Select(choice => new IsoRoomChoice
            {
                Id = choice.Id,
                Label = choice.Label,
                Travels = choice.Travels,
                Destination = choice.Destination,
                IsReroll = choice.IsReroll,
            }).ToList();
            var board = IsoRoomCatalog.BuildCaseView(room, [("lead", "Acolyte Vale", "acolyte")], choices, null);
            var bren = board.Actors.First(actor => actor.Name == "Acolyte Bren");
            var labels = board.InteractablesAt(bren.X, bren.Y).Select(item => item.Label).ToList();
            RendererTestSupport.True(labels.Contains("Tell Acolyte Bren to come with you"));
            RendererTestSupport.True(labels.Contains("Tell Acolyte Bren to stay behind"));
            RendererTestSupport.True(labels.Contains("Speak with Acolyte Bren"));
        });

        return tests;
    }
}
