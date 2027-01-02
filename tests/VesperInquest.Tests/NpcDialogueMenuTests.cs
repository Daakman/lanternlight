using System.Text.Json;
using VesperInquest.Core;

/// <summary>
/// Every named NPC in <c>data/iso_rooms.json</c> must open a menu when
/// clicked at scene start. The check mirrors <c>Game2D.ActionsForPick</c>
/// against the real <c>GameShell.Case()</c> choice list (including the
/// synthesized <c>dialogue:open:&lt;npc&gt;</c> choices) and the
/// <c>IsoRoomCatalog.BuildCaseView</c> board, so a data change that
/// strands an NPC fails here instead of on the board.
/// </summary>
static class NpcDialogueMenuTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-npc-menu-" + Guid.NewGuid().ToString("N"));

        GameShell Fresh(string? saveDir = null) => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: saveDir ?? SaveDir());

        void FinishWizard(GameShell shell, string name = "Acolyte Vale")
        {
            shell.StartNewCampaign();
            shell.SetCharGenName(name);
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

        void JumpTo(GameShell shell, string caseId, string sceneId)
        {
            var caseDef = CaseEngine.LoadCase(Path.Combine(TestPaths.FindDataDir(), "cases", caseId + ".json"));
            shell.CampaignState!.CaseState = CaseEngine.StartCase(caseDef, 50, 0);
            shell.CampaignState.CurrentCaseId = caseId;
            shell.CampaignState.Phase = "case";
            shell.CampaignState.CaseState.CurrentSceneId = sceneId;
        }

        List<(string Id, string Name, string Role)> RetinueRows(GameShell shell) =>
            shell.Party!.Members
                .Where(member => member.Active)
                .Select(member => (member.Id, string.IsNullOrEmpty(member.Name) ? member.Snapshot.Name : member.Name, member.Role))
                .ToList();

        Test("every named NPC in iso_rooms.json opens a menu at scene start", () =>
        {
            var dataDir = TestPaths.FindDataDir();
            var catalog = IsoRoomCatalog.Load(dataDir);
            var shell = Fresh();
            FinishWizard(shell);
            var checkedNpcs = 0;
            foreach (var binding in catalog.GetProperty("bindings").EnumerateArray())
            {
                var caseId = binding.GetProperty("case_id").GetString()!;
                var sceneId = binding.GetProperty("scene_id").GetString()!;
                JumpTo(shell, caseId, sceneId);
                var caseView = shell.Case();
                var room = IsoRoomCatalog.Resolve(catalog, caseId, sceneId, caseView.SceneTitle, safehouse: false);
                var choices = caseView.Choices.Select(choice => new IsoRoomChoice
                {
                    Id = choice.Id,
                    Label = choice.Label,
                    Travels = choice.Travels,
                    Destination = choice.Destination,
                    IsReroll = choice.IsReroll,
                }).ToList();
                var view = IsoRoomCatalog.BuildCaseView(room, RetinueRows(shell), choices, null);
                foreach (var actor in view.Actors.Where(actor => actor.Kind == "npc"))
                {
                    checkedNpcs++;
                    var actions = MirroredActions(view, actor, caseView.Choices);
                    True(actions.Count > 0,
                        $"{caseId}/{sceneId}: clicking {actor.Name} at {actor.X},{actor.Y} opens no menu. " +
                        $"Interactables: {string.Join(" | ", view.InteractablesAt(actor.X, actor.Y).Select(i => $"{i.Kind} choice={i.ChoiceId} label={i.Label}"))}. " +
                        $"Choices: {string.Join(" | ", caseView.Choices.Select(c => c.Id))}");
                }
            }
            True(checkedNpcs >= 12, "expected at least 12 named NPCs across the bindings, checked " + checkedNpcs);
        });

        Test("the four formerly stranded NPCs open a Question dialogue menu", () =>
        {
            var dataDir = TestPaths.FindDataDir();
            var catalog = IsoRoomCatalog.Load(dataDir);
            var shell = Fresh();
            FinishWizard(shell);
            foreach (var (caseId, sceneId, npc) in new[]
                     {
                         ("ash_ledger", "pier_nine", "Harbour watch"),
                         ("ash_ledger", "tally_office", "Clerk Holm"),
                         ("ash_ledger", "cinder_warehouse", "Broker Sallow"),
                         ("lantern_vault", "broker_exchange", "Broker Vell"),
                     })
            {
                JumpTo(shell, caseId, sceneId);
                var caseView = shell.Case();
                var room = IsoRoomCatalog.Resolve(catalog, caseId, sceneId, caseView.SceneTitle, safehouse: false);
                var choices = caseView.Choices.Select(choice => new IsoRoomChoice
                {
                    Id = choice.Id,
                    Label = choice.Label,
                    Travels = choice.Travels,
                    Destination = choice.Destination,
                    IsReroll = choice.IsReroll,
                }).ToList();
                var view = IsoRoomCatalog.BuildCaseView(room, RetinueRows(shell), choices, null);
                var actor = view.Actors.FirstOrDefault(row => row.Kind == "npc" && row.Name == npc);
                True(actor is not null, $"{caseId}/{sceneId}: {npc} actor missing from the board");
                var actions = MirroredActions(view, actor!, caseView.Choices);
                True(actions.Any(action => action == $"Question {npc}"),
                    $"{caseId}/{sceneId}: clicking {npc} offers [{string.Join(" | ", actions)}], expected a 'Question {npc}' dialogue menu");
            }
        });

        Test("the four NPC dialogues open, answer, and close with their greeting", () =>
        {
            var dataDir = TestPaths.FindDataDir();
            using var contentDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "shell_content.json")));
            var greetings = contentDoc.RootElement.GetProperty("dialogue").GetProperty("greetings");
            var shell = Fresh();
            FinishWizard(shell);
            foreach (var (caseId, sceneId, npc, investigation, flavor) in new[]
                     {
                         ("ash_ledger", "pier_nine", "Harbour watch", "bribe_watch", "ask_watch_lamp"),
                         ("ash_ledger", "tally_office", "Clerk Holm", "intimidate_clerk", "ask_clerk_second_book"),
                         ("ash_ledger", "cinder_warehouse", "Broker Sallow", null, "ask_runner_stacks"),
                         ("lantern_vault", "broker_exchange", "Broker Vell", "press_broker", "ask_broker_tins"),
                     })
            {
                JumpTo(shell, caseId, sceneId);
                var view = shell.Case();
                True(view.Choices.Any(choice => choice.Id == $"dialogue:open:{npc}"),
                    $"{caseId}/{sceneId}: no 'Question {npc}' opener at scene start");
                if (investigation is not null)
                    True(!view.Choices.Any(choice => choice.Id == investigation),
                        $"{caseId}/{sceneId}: {investigation} leaked to the scene top level instead of the dialogue submenu");
                True(shell.ChooseCase($"dialogue:open:{npc}"), shell.LastError);
                var talk = shell.Case();
                True(talk.InDialogue, $"{caseId}/{sceneId}: dialogue with {npc} did not open");
                Eq(npc, talk.DialogueNpc);
                Eq(greetings.GetProperty(npc).GetString(), talk.DialoguePrompt);
                True(talk.Choices.Any(choice => choice.Id == "dialogue:close"), $"{npc}: no step-back choice");
                True(talk.Choices.All(choice => choice.Description.Length > 0), $"{npc}: a dialogue choice lacks a description");
                True(talk.Choices.Any(choice => choice.Id == flavor), $"{npc}: flavor question {flavor} missing");
                if (investigation is not null)
                    True(talk.Choices.Any(choice => choice.Id == investigation), $"{npc}: {investigation} missing from the dialogue");
                True(shell.ChooseCase(flavor), shell.LastError);
                var answered = shell.Case();
                True(answered.InDialogue, $"{npc}: answering left the dialogue");
                True(answered.OutcomeNarrative.Length > 20, $"{npc}: flavor answer printed no narrative: {answered.OutcomeNarrative}");
                True(!answered.Choices.Any(choice => choice.Id == flavor), $"{npc}: resolved flavor question {flavor} stayed available");
                if (investigation is not null)
                    True(answered.Choices.Any(choice => choice.Id == investigation),
                        $"{npc}: answering one question hid the remaining {investigation}");
                True(shell.ChooseCase("dialogue:close"), shell.LastError);
                var back = shell.Case();
                True(!back.InDialogue, $"{npc}: step back left the dialogue open");
                if (investigation is not null)
                    True(back.Choices.Any(choice => choice.Id == $"dialogue:open:{npc}"),
                        $"{npc}: opener vanished while {investigation} is still unanswered");
                else
                    // Broker Sallow: the flavor question was the only scene-start
                    // topic, so the opener disappears until infiltration unlocks
                    // question_broker (covered by the next test).
                    True(!back.Choices.Any(choice => choice.Id == $"dialogue:open:{npc}"),
                        $"{npc}: opener should disappear once its only scene-start question is answered");
            }
        });

        Test("Broker Sallow's runner question stays gated until the stacks are infiltrated", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            JumpTo(shell, "ash_ledger", "cinder_warehouse");
            True(shell.ChooseCase("dialogue:open:Broker Sallow"), shell.LastError);
            True(!shell.Case().Choices.Any(choice => choice.Id == "question_broker"),
                "question_broker leaked before the infiltrated flag");
            True(shell.ChooseCase("dialogue:close"), shell.LastError);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("infiltrate_stacks"), shell.LastError);
            True(shell.CampaignState!.CaseState!.Flags.Contains("infiltrated"), "infiltrate_stacks did not set the flag");
            True(shell.ChooseCase("dialogue:open:Broker Sallow"), shell.LastError);
            var talk = shell.Case();
            True(talk.Choices.Any(choice => choice.Id == "question_broker"),
                "question_broker did not appear in Broker Sallow's dialogue after infiltration");
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("question_broker"), shell.LastError);
            True(shell.CampaignState!.CaseState!.CluesFound.Contains("clerk_confession"),
                "question_broker on success did not grant clerk_confession");
        });

        Test("every dialogue_npc names a bound NPC and has a greeting", () =>
        {
            var dataDir = TestPaths.FindDataDir();
            using var catalogDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "iso_rooms.json")));
            var roomById = catalogDoc.RootElement.GetProperty("rooms").EnumerateArray()
                .ToDictionary(room => room.GetProperty("id").GetString()!, room => room);
            var npcNamesByScene = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var binding in catalogDoc.RootElement.GetProperty("bindings").EnumerateArray())
            {
                var roomId = binding.GetProperty("room_id").GetString()!;
                var names = new HashSet<string>(StringComparer.Ordinal);
                if (roomById[roomId].TryGetProperty("npcs", out var npcs))
                    foreach (var npc in npcs.EnumerateArray())
                        names.Add(npc.GetProperty("name").GetString()!);
                npcNamesByScene[binding.GetProperty("case_id").GetString()! + ":" + binding.GetProperty("scene_id").GetString()!] = names;
            }
            using var contentDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "shell_content.json")));
            var greetings = contentDoc.RootElement.GetProperty("dialogue").GetProperty("greetings");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var caseId in new[] { "ash_ledger", "cinder_choir", "lantern_vault" })
            {
                using var caseDoc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "cases", caseId + ".json")));
                foreach (var scene in caseDoc.RootElement.GetProperty("scenes").EnumerateObject())
                {
                    if (!scene.Value.TryGetProperty("choices", out var choices)) continue;
                    foreach (var choice in choices.EnumerateArray())
                    {
                        if (!choice.TryGetProperty("dialogue_npc", out var npcEl)) continue;
                        var npc = npcEl.GetString()!;
                        seen.Add(npc);
                        True(npcNamesByScene.TryGetValue(caseId + ":" + scene.Name, out var names) && names.Contains(npc),
                            $"{caseId}/{scene.Name}: choice {choice.GetProperty("id").GetString()} names dialogue_npc '{npc}', which is not an NPC in the bound room");
                        True(greetings.TryGetProperty(npc, out var greeting) && greeting.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(greeting.GetString()),
                            $"dialogue_npc '{npc}' has no greeting in shell_content.json");
                    }
                }
            }
            True(seen.Count >= 5, "expected dialogue_npc topics for Ivelle and the four NPC menus, saw " + seen.Count);
        });

        return tests;
    }

    // Mirror of Game2D.ActionsForPick, reduced to the labels a click on
    // the NPC's tile would offer. Bren is special-cased by the board
    // exactly as in Game2D.
    static List<string> MirroredActions(IsoRoomView view, IsoRoomActor actor, IReadOnlyList<ShellCaseChoice> choices)
    {
        var actions = new List<string>();
        foreach (var item in view.InteractablesAt(actor.X, actor.Y))
        {
            if (!string.IsNullOrEmpty(item.Action))
            {
                actions.Add(item.Label);
                continue;
            }
            if (!string.IsNullOrEmpty(item.ChoiceId))
            {
                var choice = choices.FirstOrDefault(row => row.Id == item.ChoiceId);
                actions.Add(choice is null ? item.Label : choice.Label);
                continue;
            }
            if (!string.IsNullOrEmpty(item.Label) && item.Kind == "npc")
            {
                var speak = choices.FirstOrDefault(choice =>
                    choice.Label.Contains(item.Label, StringComparison.OrdinalIgnoreCase)
                    || choice.Id.StartsWith("dialogue:open:", StringComparison.Ordinal)
                        && choice.Label.Contains(item.Label, StringComparison.OrdinalIgnoreCase));
                if (speak is not null) actions.Add(speak.Label);
            }
        }
        if (actor.Kind == "npc")
        {
            if (actor.Name.Contains("Acolyte Bren", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var id in new[] { "take_bren_along", "leave_bren_at_safehouse", "dialogue:open:Acolyte Bren" })
                {
                    var duty = choices.FirstOrDefault(choice => choice.Id == id);
                    if (duty is not null) actions.Add(duty.Label);
                }
            }
            else if (actions.Count == 0)
            {
                var speak = choices.FirstOrDefault(choice =>
                    choice.Label.Contains(actor.Name, StringComparison.OrdinalIgnoreCase)
                    || choice.Id == "dialogue:open:" + actor.Name);
                if (speak is not null) actions.Add(speak.Label);
            }
        }
        return actions.GroupBy(row => row, StringComparer.Ordinal).Select(group => group.First()).ToList();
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
