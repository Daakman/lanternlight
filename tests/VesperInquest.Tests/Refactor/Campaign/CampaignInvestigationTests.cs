using VesperInquest.Core;
using static CampaignRefactorSupport;

static class CampaignInvestigationTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Campaign-INV-46 requisition target assembly and no duplicate inventory", () =>
        {
            var data = Rules;
            var character = Snapshot(Member("vess", "Vess"));
            Investigation.EnsureInvestigationState(character, data);
            CampaignRefactorSupport.CEq(25, character.Sway);
            var rng = new CampaignScriptRng(2, 3);
            var result = Investigation.RequisitionItem(rng, character, "field_dressing", data);
            CampaignRefactorSupport.CEq(2, rng.Calls);
            CampaignRefactorSupport.CEq(0, rng.Draws[0].Min);
            CampaignRefactorSupport.CEq(9, rng.Draws[0].Max);
            CampaignRefactorSupport.CEq(1, rng.Draws[1].Min);
            CampaignRefactorSupport.CEq(10, rng.Draws[1].Max);
            CampaignRefactorSupport.CEq(23, result.Roll);
            CampaignRefactorSupport.CEq(35, result.Target);
            CampaignRefactorSupport.CEq(true, result.Success);
            CampaignRefactorSupport.CEq("stocked", result.Availability);
            CampaignRefactorSupport.CEq(10, result.AvailabilityModifier);
            CampaignRefactorSupport.CEq(0, result.PeerBonus);
            CampaignRefactorSupport.CEq(0, result.StreetwiseBonus);
            CampaignRefactorSupport.CEq(0, result.CraftsmanshipModifier);
            CampaignRefactorSupport.CEq(0, result.QuantityModifier);
            CampaignRefactorSupport.CEq(0, result.ScrutinyModifier);
            CampaignRefactorSupport.CSeq(["field_dressing"], result.Inventory);

            character.Inventory = ["field_dressing"];
            rng = new CampaignScriptRng(0, 1);
            result = Investigation.RequisitionItem(rng, character, "field_dressing", data);
            CampaignRefactorSupport.CEq(true, result.Success);
            CampaignRefactorSupport.CEq(1, result.Roll);
            CampaignRefactorSupport.CEq(1, character.Inventory.Count(id => id == "field_dressing"));
            try
            {
                Investigation.RequisitionItem(new CampaignScriptRng(1, 1), character, "no_such_item", data);
                throw new InvalidOperationException("expected unknown item");
            }
            catch (KeyNotFoundException) { }
        });

        Test("Campaign-INV-47 official and street talent channels", () =>
        {
            var data = Rules;
            var character = Snapshot(Member("vess", "Vess"));
            character.Talents = ["Lanternate Standing", "Dock Sense"];
            Investigation.EnsureInvestigationState(character, data);
            var official = Investigation.RequisitionItem(new CampaignScriptRng(2, 3), character, "field_dressing", data, channel: "official");
            CampaignRefactorSupport.CEq(10, official.PeerBonus);
            CampaignRefactorSupport.CEq(10, official.StreetwiseBonus);
            CampaignRefactorSupport.CEq(55, official.Target);
            var street = Investigation.RequisitionItem(new CampaignScriptRng(2, 3), character, "field_dressing", data, channel: "street");
            CampaignRefactorSupport.CEq(10, street.PeerBonus);
            CampaignRefactorSupport.CEq(10, street.StreetwiseBonus);
            CampaignRefactorSupport.CEq(45, street.Target);
            CampaignRefactorSupport.CEq(true, Investigation.OwnedTalent(character, "lanternate_standing", "Lanternate Standing"));
            CampaignRefactorSupport.CEq("lanternatestanding", Investigation.Norm("Lanternate Standing"));
        });

        Test("Campaign-INV-48 covert failure heat and dof three dead end", () =>
        {
            var data = Rules;
            var character = Snapshot(Member("vess", "Vess"));
            var inv = Investigation.NewInvestigationState(data, discretion: 50);
            var fail = Investigation.InvestigateLead(new CampaignScriptRng(9, 10), character, inv, "trace_the_silence", "awareness", "normal", data);
            CampaignRefactorSupport.CEq(false, fail.Success);
            CampaignRefactorSupport.CEq(100, fail.Roll);
            CampaignRefactorSupport.CEq(48, fail.Target);
            CampaignRefactorSupport.CEq(5, fail.Dof);
            CampaignRefactorSupport.CEq("dead_end", fail.LeadStatus);
            CampaignRefactorSupport.CEq(1, inv.Heat);
            CampaignRefactorSupport.CEq(1, inv.Clock);
            CampaignRefactorSupport.CEq(1, inv.HeatEvents.Count);
            CampaignRefactorSupport.CEq("failed_covert", inv.HeatEvents[0].EventId);
            CampaignRefactorSupport.CEq(0, fail.CovertModifier);

            inv = Investigation.NewInvestigationState(data, discretion: 50);
            var mild = Investigation.InvestigateLead(new CampaignScriptRng(5, 1), character, inv, "trace_the_silence", "awareness", "normal", data);
            CampaignRefactorSupport.CEq(false, mild.Success);
            CampaignRefactorSupport.CEq(51, mild.Roll);
            CampaignRefactorSupport.CTrue(mild.Dof < 3);
            CampaignRefactorSupport.CEq("active", mild.LeadStatus);
            CampaignRefactorSupport.CEq(1, inv.Heat);
        });

        Test("Campaign-INV-49 insight clue needs success and dos threshold", () =>
        {
            var data = Rules;
            var character = Snapshot(Member("vess", "Vess"));
            var inv = Investigation.NewInvestigationState(data);
            var hit = Investigation.InvestigateLead(new CampaignScriptRng(1, 2), character, inv, "trace_the_silence", "awareness", "normal", data);
            CampaignRefactorSupport.CEq(true, hit.Success);
            CampaignRefactorSupport.CEq(12, hit.Roll);
            CampaignRefactorSupport.CEq(48, hit.Target);
            CampaignRefactorSupport.CEq(3, hit.Dos);
            CampaignRefactorSupport.CEq("cold_bell_token", hit.ClueId);
            CampaignRefactorSupport.CEq("foreman_pause", hit.InsightClueId);
            CampaignRefactorSupport.CEq("resolved", hit.LeadStatus);
            CampaignRefactorSupport.CTrue(hit.Progress.ClueIds.Contains("cold_bell_token"));
            CampaignRefactorSupport.CTrue(hit.Progress.ClueIds.Contains("foreman_pause"));

            inv = Investigation.NewInvestigationState(data);
            var narrow = Investigation.InvestigateLead(new CampaignScriptRng(4, 8), character, inv, "trace_the_silence", "awareness", "normal", data);
            CampaignRefactorSupport.CEq(true, narrow.Success);
            CampaignRefactorSupport.CEq(48, narrow.Roll);
            CampaignRefactorSupport.CEq(0, narrow.Dos);
            CampaignRefactorSupport.CEq("cold_bell_token", narrow.ClueId);
            CampaignRefactorSupport.CTrue(narrow.InsightClueId is null);
        });

        Test("Campaign-INV-50 add clue is idempotent and progress resolves leads", () =>
        {
            var data = Rules;
            var inv = Investigation.NewInvestigationState(data);
            CampaignRefactorSupport.CEq("unrung_watch", inv.CaseId);
            CampaignRefactorSupport.CEq("name_the_hand", inv.ConclusionLeadId);
            var first = Investigation.AddClue(inv, inv.ClueCatalog.Single(c => c.Id == "cold_bell_token"));
            CampaignRefactorSupport.CEq(1, first.ClueCount);
            CampaignRefactorSupport.CSeq(["cold_bell_token"], first.ClueIds);
            var second = Investigation.AddClue(inv, inv.ClueCatalog.Single(c => c.Id == "cold_bell_token"));
            CampaignRefactorSupport.CEq(1, second.ClueCount);
            CampaignRefactorSupport.CEq(1, inv.Clues.Count);
            Investigation.AddClue(inv, inv.ClueCatalog.Single(c => c.Id == "foreman_pause"));
            var progress = Investigation.CheckCaseProgress(inv);
            CampaignRefactorSupport.CSeq(["cold_bell_token", "foreman_pause"], progress.ClueIds);
            CampaignRefactorSupport.CTrue(progress.ResolvedLeads.Contains("trace_the_silence"));
            CampaignRefactorSupport.CEq(false, progress.RequiredResolved);
            CampaignRefactorSupport.CEq(false, progress.ConclusionUnlocked);

            var bands = new (int Score, string Id)[]
            {
                (0, "compromised"), (19, "compromised"), (20, "watched"), (39, "watched"),
                (40, "unnoticed"), (69, "unnoticed"), (70, "ghost_retinue"), (89, "ghost_retinue"),
                (90, "invisible"), (100, "invisible"), (-5, "compromised"), (150, "invisible"),
            };
            foreach (var (score, id) in bands)
                CampaignRefactorSupport.CEq(id, Investigation.GetDiscretionBand(score, data).Id, $"band {score}");

            var adjusted = Investigation.AdjustDiscretion(inv, -60, data, "probe");
            CampaignRefactorSupport.CEq(0, adjusted.Discretion);
            CampaignRefactorSupport.CEq("compromised", adjusted.BandId);
            CampaignRefactorSupport.CEq(1, inv.HeatEvents.Count);
            CampaignRefactorSupport.CEq(0, inv.Heat);
            var loud = Investigation.ApplyDiscretionEvent(inv, "loud_firefight", data);
            CampaignRefactorSupport.CEq(0, loud.Discretion);
            CampaignRefactorSupport.CEq(2, loud.Heat);
            CampaignRefactorSupport.CEq(2, loud.Clock);
        });

        Test("Campaign investigation flash seal and missing lead guards", () =>
        {
            var data = Rules;
            var character = Snapshot(Member("vess", "Vess"));
            var inv = Investigation.NewInvestigationState(data, discretion: 50);
            var flashed = Investigation.RequisitionItem(new CampaignScriptRng(2, 3), character, "field_dressing", data, inv, flashSeal: true);
            CampaignRefactorSupport.CEq(10, flashed.SealBonus);
            CampaignRefactorSupport.CEq(-10, flashed.DiscretionDelta);
            CampaignRefactorSupport.CEq(40, inv.Discretion);
            CampaignRefactorSupport.CEq(0, flashed.ScrutinyModifier);
            var noState = Investigation.RequisitionItem(new CampaignScriptRng(2, 3), Snapshot(Member("vess", "Vess")), "field_dressing", data, flashSeal: true);
            CampaignRefactorSupport.CEq(10, noState.SealBonus);
            CampaignRefactorSupport.CEq(0, noState.DiscretionDelta);
            CampaignRefactorSupport.CEq(45, noState.Target);

            try
            {
                Investigation.InvestigateLead(new CampaignScriptRng(1, 1), character, inv, "missing_lead", "awareness", "normal", data);
                throw new InvalidOperationException("expected unknown lead");
            }
            catch (KeyNotFoundException) { }
            try
            {
                Investigation.InvestigateLead(new CampaignScriptRng(1, 1), character, inv, "read_the_ledger", "wits", "normal", data);
                throw new InvalidOperationException("expected missing prereq");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("missing prerequisite")) { }
            try
            {
                Investigation.InvestigateLead(new CampaignScriptRng(1, 1), character, inv, "trace_the_silence", "awareness", "nope", data);
                throw new InvalidOperationException("expected bad difficulty");
            }
            catch (ArgumentException) { }
        });

        return tests;
    }
}
