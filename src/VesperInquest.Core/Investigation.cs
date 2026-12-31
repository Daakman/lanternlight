using System.Text.Json;

namespace VesperInquest.Core;

public sealed class Clue
{
    public required string Id { get; set; }
    public string Title { get; set; } = "";
    public string Category { get; set; } = "physical";
    public string Source { get; set; } = "";
    public List<string> LinkedLeadIds { get; set; } = [];
}

public sealed class Lead
{
    public required string Id { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = "uninvestigated";
    public int RequiredClueCount { get; set; } = 1;
    public List<string> PrerequisiteClueIds { get; set; } = [];
    public bool Covert { get; set; }
    public string SkillId { get; set; } = "awareness";
    public string? ClueOnSuccess { get; set; }
    public string? InsightClueId { get; set; }
}

public sealed class HeatEvent
{
    public string EventId { get; set; } = "";
    public int Delta { get; set; }
    public string Reason { get; set; } = "";
    public int Heat { get; set; }
    public int Clock { get; set; }
    public int Discretion { get; set; }
}

/// <summary>Acolyte retinue cover plus the Magister's case board.</summary>
public sealed class InvestigationState
{
    public int Discretion { get; set; } = 50;
    public List<Clue> Clues { get; set; } = [];
    public List<Lead> Leads { get; set; } = [];
    public List<HeatEvent> HeatEvents { get; set; } = [];
    public int Heat { get; set; }
    public int Clock { get; set; }
    public string CaseId { get; set; } = "";
    public string ConclusionLeadId { get; set; } = "";
    public List<string> RequiredLeadIds { get; set; } = [];
    public List<Clue> ClueCatalog { get; set; } = [];
}

public sealed record DiscretionBand(
    string Id,
    string Label,
    int Min,
    int Max,
    int CovertModifier,
    int RequisitionModifier,
    int Discretion);

public sealed record DiscretionAdjustResult(
    int Old,
    int Discretion,
    int Delta,
    string BandId,
    string BandLabel,
    int CovertModifier,
    int RequisitionModifier,
    string Reason,
    string? EventId = null,
    int Heat = 0,
    int Clock = 0);

public sealed record RequisitionResult(
    bool Success,
    int Roll,
    int Target,
    int Dos,
    int Dof,
    string ItemId,
    int DiscretionDelta,
    int PeerBonus,
    int StreetwiseBonus,
    string Availability,
    int AvailabilityModifier,
    int SealBonus,
    int ScrutinyModifier,
    int CraftsmanshipModifier,
    int QuantityModifier,
    IReadOnlyList<string> Inventory);

public sealed record CaseProgress(
    int ClueCount,
    IReadOnlyList<string> ClueIds,
    IReadOnlyList<string> ResolvedLeads,
    IReadOnlyList<string> ActiveLeads,
    IReadOnlyList<string> UninvestigatedLeads,
    IReadOnlyList<string> DeadEndLeads,
    bool RequiredResolved,
    bool ConclusionUnlocked,
    bool CaseComplete,
    int Heat,
    int Clock,
    int Discretion);

public sealed record InvestigationResult(
    bool Success,
    int Roll,
    int Target,
    int Dos,
    int Dof,
    string LeadId,
    string SkillId,
    string LeadStatus,
    string? ClueId,
    string? InsightClueId,
    int CovertModifier,
    int ConditionModifier,
    CaseProgress Progress);

/// <summary>Retinue Discretion, Sway requisition, and Magister case boards.
/// Ported from prototype/investigation.py.</summary>
public static class Investigation
{
    public static string Norm(string value) =>
        new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    public static void EnsureInvestigationState(MemberSnapshot character, GameData? data = null)
    {
        var lo = 0;
        var hi = 100;
        if (data is not null)
        {
            var cfg = data["investigation"].GetProperty("sway");
            lo = JsonHelpers.IntOr(cfg, "min", 0);
            hi = JsonHelpers.IntOr(cfg, "max", 100);
        }
        character.Sway = Math.Clamp(character.Sway, lo, hi);
        character.Inventory ??= [];
    }

    public static bool OwnedTalent(MemberSnapshot character, string talentId, string talentName)
    {
        if (character.TalentCounts.GetValueOrDefault(talentId) > 0)
            return true;
        var names = character.Talents.Select(Norm).ToHashSet();
        return names.Contains(Norm(talentId)) || names.Contains(Norm(talentName));
    }

    public static InvestigationState NewInvestigationState(GameData data, JsonElement? caseTemplate = null, int? discretion = null)
    {
        var payload = data["investigation"];
        var discretionCfg = payload.GetProperty("discretion");
        var inv = payload.GetProperty("investigation");
        var investigationState = new InvestigationState
        {
            Discretion = Math.Clamp(discretion ?? discretionCfg.GetProperty("default").GetInt32(),
                discretionCfg.GetProperty("min").GetInt32(), discretionCfg.GetProperty("max").GetInt32()),
            Heat = JsonHelpers.IntOr(inv, "default_heat", 0),
            Clock = JsonHelpers.IntOr(inv, "default_clock", 0),
        };
        var template = caseTemplate ?? payload.GetProperty("sample_case");
        investigationState.CaseId = template.GetProperty("id").GetString() ?? "";
        investigationState.ConclusionLeadId = template.TryGetProperty("conclusion_lead_id", out var conclusion)
            ? conclusion.GetString() ?? "" : "";
        investigationState.RequiredLeadIds = JsonHelpers.StringList(template, "required_lead_ids");
        investigationState.ClueCatalog = template.GetProperty("clues").EnumerateArray().Select(ReadClue).ToList();
        investigationState.Leads = template.GetProperty("leads").EnumerateArray().Select(ReadLead).ToList();
        return investigationState;
    }

    public static DiscretionBand GetDiscretionBand(int discretion, GameData data)
    {
        var cfg = data["investigation"].GetProperty("discretion");
        var score = Math.Clamp(discretion, cfg.GetProperty("min").GetInt32(), cfg.GetProperty("max").GetInt32());
        foreach (var band in cfg.GetProperty("bands").EnumerateArray())
        {
            var min = band.GetProperty("min").GetInt32();
            var max = band.GetProperty("max").GetInt32();
            if (min <= score && score <= max)
            {
                return new DiscretionBand(
                    band.GetProperty("id").GetString()!,
                    band.GetProperty("label").GetString()!,
                    min, max,
                    band.GetProperty("covert_modifier").GetInt32(),
                    JsonHelpers.IntOr(band, "requisition_modifier", 0),
                    score);
            }
        }
        throw new InvalidOperationException($"no Discretion band covers {score}");
    }

    public static DiscretionAdjustResult AdjustDiscretion(InvestigationState investigationState, int delta, GameData data, string reason = "")
    {
        var cfg = data["investigation"].GetProperty("discretion");
        var old = investigationState.Discretion;
        investigationState.Discretion = Math.Clamp(old + delta, cfg.GetProperty("min").GetInt32(), cfg.GetProperty("max").GetInt32());
        var band = GetDiscretionBand(investigationState.Discretion, data);
        LogHeat(investigationState, "adjust_discretion", investigationState.Discretion - old, string.IsNullOrEmpty(reason) ? "adjust_discretion" : reason, 0, data);
        return new DiscretionAdjustResult(old, investigationState.Discretion, investigationState.Discretion - old, band.Id, band.Label,
            band.CovertModifier, band.RequisitionModifier, reason);
    }

    public static DiscretionAdjustResult ApplyDiscretionEvent(InvestigationState investigationState, string eventId, GameData data)
    {
        var events = data["investigation"].GetProperty("discretion").GetProperty("events");
        var ev = GameData.ById(events, eventId, "discretion event");
        var result = AdjustDiscretion(investigationState, ev.GetProperty("delta").GetInt32(), data,
            ev.TryGetProperty("label", out var label) ? label.GetString() ?? eventId : eventId);
        var heatDelta = JsonHelpers.IntOr(ev, "heat", 0);
        if (heatDelta != 0)
            LogHeat(investigationState, eventId, ev.GetProperty("delta").GetInt32(),
                ev.TryGetProperty("label", out var heatLabel) ? heatLabel.GetString() ?? eventId : eventId,
                heatDelta, data);
        return result with { EventId = eventId, Heat = investigationState.Heat, Clock = investigationState.Clock };
    }

    public static RequisitionResult RequisitionItem(IRng rng, MemberSnapshot character, string itemId, GameData data,
        InvestigationState? investigationState = null, bool flashSeal = false, int modifier = 0,
        string? craftsmanship = null, string? quantity = null, string channel = "official")
    {
        EnsureInvestigationState(character, data);
        var payload = data["investigation"];
        var req = payload.GetProperty("requisition");
        var (item, _) = LookupItem(itemId, data);
        var availability = AvailabilityOf(item, itemId, data);
        var availabilityModifier = payload.GetProperty("availability_modifiers").GetProperty(availability).GetInt32();
        var craftKey = craftsmanship ?? JsonHelpers.StringOr(req, "default_craftsmanship", "common");
        var qtyKey = quantity ?? JsonHelpers.StringOr(req, "default_quantity", "single");
        var craftsmanshipModifier = req.GetProperty("craftsmanship").GetProperty(craftKey).GetInt32();
        var quantityModifier = req.GetProperty("quantity").GetProperty(qtyKey).GetInt32();
        var (talentTotal, peerBonus, streetwiseBonus) = TalentBonus(character, data, channel);
        var sealBonus = flashSeal ? req.GetProperty("seal_trade").GetProperty("sway_bonus").GetInt32() : 0;
        var scrutiny = 0;
        var discretionDelta = 0;
        if (investigationState is not null)
        {
            scrutiny = GetDiscretionBand(investigationState.Discretion, data).RequisitionModifier;
            if (flashSeal)
            {
                var trade = req.GetProperty("seal_trade");
                var before = investigationState.Discretion;
                AdjustDiscretion(investigationState, trade.GetProperty("discretion_delta").GetInt32(), data,
                    trade.TryGetProperty("label", out var tradeLabel) ? tradeLabel.GetString() ?? "flash seal" : "flash seal");
                discretionDelta = investigationState.Discretion - before;
            }
        }
        var target = character.Sway + availabilityModifier + talentTotal + sealBonus
                     + scrutiny + craftsmanshipModifier + quantityModifier + modifier;
        var result = Dice.RollTest(rng, target);
        if (result.Success && !character.Inventory.Contains(itemId))
            character.Inventory.Add(itemId);
        return new RequisitionResult(
            result.Success, result.Roll, target, result.DegreesOfSuccess, result.DegreesOfFailure,
            itemId, discretionDelta, peerBonus, streetwiseBonus, availability, availabilityModifier,
            sealBonus, scrutiny, craftsmanshipModifier, quantityModifier, character.Inventory.ToList());
    }

    public static CaseProgress AddClue(InvestigationState investigationState, Clue clue)
    {
        if (investigationState.Clues.All(c => c.Id != clue.Id))
            investigationState.Clues.Add(CloneClue(clue));
        return CheckCaseProgress(investigationState);
    }

    public static CaseProgress CheckCaseProgress(InvestigationState investigationState)
    {
        var discovered = investigationState.Clues.Select(c => c.Id).ToHashSet();
        var resolved = new List<string>();
        var active = new List<string>();
        var uninvestigated = new List<string>();
        var deadEnd = new List<string>();
        foreach (var lead in investigationState.Leads)
        {
            var linkedFound = discovered.Where(cid => CatalogClue(investigationState, cid).LinkedLeadIds.Contains(lead.Id)).ToList();
            var prereqsMet = lead.PrerequisiteClueIds.All(discovered.Contains);
            var successClueFound = !string.IsNullOrEmpty(lead.ClueOnSuccess) && discovered.Contains(lead.ClueOnSuccess);
            if (lead.Status != "dead_end" && prereqsMet &&
                (linkedFound.Count >= lead.RequiredClueCount || (successClueFound && lead.RequiredClueCount <= 1)))
                lead.Status = "resolved";
            switch (lead.Status)
            {
                case "resolved": resolved.Add(lead.Id); break;
                case "dead_end": deadEnd.Add(lead.Id); break;
                case "active": active.Add(lead.Id); break;
                default: uninvestigated.Add(lead.Id); break;
            }
        }
        var required = investigationState.RequiredLeadIds.Count > 0
            ? investigationState.RequiredLeadIds
            : investigationState.Leads.Where(l => l.Id != investigationState.ConclusionLeadId).Select(l => l.Id).ToList();
        var requiredResolved = required.Count > 0 && required.All(resolved.Contains);
        var conclusionUnlocked = !string.IsNullOrEmpty(investigationState.ConclusionLeadId) && requiredResolved;
        var conclusionResolved = string.IsNullOrEmpty(investigationState.ConclusionLeadId)
            ? requiredResolved
            : resolved.Contains(investigationState.ConclusionLeadId);
        return new CaseProgress(
            discovered.Count, discovered.OrderBy(id => id).ToList(), resolved, active, uninvestigated, deadEnd,
            requiredResolved, conclusionUnlocked, conclusionResolved && requiredResolved,
            investigationState.Heat, investigationState.Clock, investigationState.Discretion);
    }

    public static InvestigationResult InvestigateLead(IRng rng, MemberSnapshot character, InvestigationState investigationState, string leadId,
        string skillId, string difficulty, GameData data, object? clueOnSuccess = null, int modifier = 0)
    {
        EnsureInvestigationState(character, data);
        var lead = investigationState.Leads.FirstOrDefault(l => l.Id == leadId)
                   ?? throw new KeyNotFoundException($"unknown lead: '{leadId}'");
        var discovered = investigationState.Clues.Select(c => c.Id).ToHashSet();
        if (lead.Status == "dead_end")
            throw new InvalidOperationException($"lead '{leadId}' is a dead end");
        if (lead.PrerequisiteClueIds.Any(prereq => !discovered.Contains(prereq)))
            throw new InvalidOperationException($"lead '{leadId}' is missing prerequisite clues");
        if (lead.Status == "uninvestigated")
            lead.Status = "active";
        var skill = GameData.ById(data["skills"].GetProperty("skills"), skillId, "skill");
        var conditionModifier = VesperInquest.Core.Conditions.GetConditionTestModifier(character, data);
        var covertModifier = lead.Covert ? GetDiscretionBand(investigationState.Discretion, data).CovertModifier : 0;
        var target = SkillTests.Target(
            character,
            skill.GetProperty("characteristic").GetString()!,
            skillId,
            data,
            modifier - data.DifficultyPenalty(difficulty) + covertModifier,
            investigationState.Heat,
            lead.Covert);
        var result = Dice.RollTest(rng, target);
        string? clueId = null;
        string? insightId = null;
        var extraDos = JsonHelpers.IntOr(data["investigation"].GetProperty("investigation"), "extra_insight_dos", 2);
        if (result.Success)
        {
            if (clueOnSuccess is Clue clueObj)
            {
                AddClue(investigationState, clueObj);
                clueId = clueObj.Id;
            }
            else
            {
                var chosen = clueOnSuccess as string ?? lead.ClueOnSuccess;
                if (!string.IsNullOrEmpty(chosen))
                {
                    AddClue(investigationState, CatalogClue(investigationState, chosen, leadId));
                    clueId = chosen;
                }
            }
            if (result.DegreesOfSuccess >= extraDos && !string.IsNullOrEmpty(lead.InsightClueId))
            {
                AddClue(investigationState, CatalogClue(investigationState, lead.InsightClueId, leadId));
                insightId = lead.InsightClueId;
            }
        }
        else
        {
            if (lead.Covert)
            {
                var heatDelta = JsonHelpers.IntOr(data["investigation"].GetProperty("investigation"), "failed_covert_heat", 1);
                LogHeat(investigationState, "failed_covert", 0, $"failed covert lead {leadId}", heatDelta, data);
            }
            if (result.DegreesOfFailure >= 3)
                lead.Status = "dead_end";
        }
        var progress = CheckCaseProgress(investigationState);
        lead = investigationState.Leads.First(l => l.Id == leadId);
        return new InvestigationResult(
            result.Success, result.Roll, target, result.DegreesOfSuccess, result.DegreesOfFailure,
            leadId, skillId, lead.Status, clueId, insightId, covertModifier, conditionModifier, progress);
    }

    private static void LogHeat(InvestigationState investigationState, string eventId, int delta, string reason, int heatDelta, GameData data)
    {
        var clockMax = JsonHelpers.IntOr(data["investigation"].GetProperty("investigation"), "clock_max", 6);
        investigationState.Heat = Math.Max(0, investigationState.Heat + heatDelta);
        if (heatDelta != 0)
            investigationState.Clock = Math.Clamp(investigationState.Clock + heatDelta, 0, clockMax);
        investigationState.HeatEvents.Add(new HeatEvent
        {
            EventId = eventId, Delta = delta, Reason = reason,
            Heat = investigationState.Heat, Clock = investigationState.Clock, Discretion = investigationState.Discretion,
        });
    }

    private static (JsonElement Item, string Source) LookupItem(string itemId, GameData data)
    {
        foreach (var piece in data["armour"].GetProperty("armour").EnumerateArray())
            if (piece.GetProperty("id").GetString() == itemId)
                return (piece, "armour");
        foreach (var item in data["gear"].GetProperty("gear").EnumerateArray())
            if (item.GetProperty("id").GetString() == itemId)
                return (item, "gear");
        throw new KeyNotFoundException($"unknown item: '{itemId}'");
    }

    private static string AvailabilityOf(JsonElement item, string itemId, GameData data)
    {
        if (item.TryGetProperty("availability", out var avail) && avail.ValueKind == JsonValueKind.String)
            return avail.GetString()!;
        var mapped = data["investigation"].GetProperty("item_availability");
        if (mapped.TryGetProperty(itemId, out var fallback))
            return fallback.GetString()!;
        return JsonHelpers.StringOr(data["investigation"].GetProperty("requisition"), "default_availability", "common");
    }

    private static (int Total, int Peer, int Street) TalentBonus(MemberSnapshot character, GameData data, string channel)
    {
        var peer = 0;
        var street = 0;
        foreach (var entry in data["investigation"].GetProperty("requisition").GetProperty("talent_bonuses").EnumerateArray())
        {
            var talentId = entry.GetProperty("talent_id").GetString()!;
            var talentName = entry.TryGetProperty("talent_name", out var name) ? name.GetString() ?? talentId : talentId;
            if (!OwnedTalent(character, talentId, talentName))
                continue;
            var bonus = JsonHelpers.IntOr(entry, "bonus", 0);
            var entryChannel = entry.TryGetProperty("channel", out var ch) ? ch.GetString() : "";
            if (entryChannel == "official") peer += bonus;
            else if (entryChannel == "street") street += bonus;
        }
        return channel == "street" ? (street, peer, street) : (peer + street, peer, street);
    }

    private static Clue CatalogClue(InvestigationState investigationState, string clueId, string leadId = "")
    {
        var found = investigationState.ClueCatalog.FirstOrDefault(c => c.Id == clueId) ?? investigationState.Clues.FirstOrDefault(c => c.Id == clueId);
        if (found is not null)
            return CloneClue(found);
        return new Clue
        {
            Id = clueId, Title = clueId, Category = "physical", Source = leadId,
            LinkedLeadIds = string.IsNullOrEmpty(leadId) ? [] : [leadId],
        };
    }

    private static Clue ReadClue(JsonElement entry) => new()
    {
        Id = entry.GetProperty("id").GetString()!,
        Title = entry.TryGetProperty("title", out var title) ? title.GetString() ?? entry.GetProperty("id").GetString()! : entry.GetProperty("id").GetString()!,
        Category = entry.TryGetProperty("category", out var cat) ? cat.GetString() ?? "physical" : "physical",
        Source = entry.TryGetProperty("source", out var source) ? source.GetString() ?? "" : "",
        LinkedLeadIds = JsonHelpers.StringList(entry, "linked_lead_ids"),
    };

    private static Lead ReadLead(JsonElement entry) => new()
    {
        Id = entry.GetProperty("id").GetString()!,
        Title = entry.TryGetProperty("title", out var title) ? title.GetString() ?? entry.GetProperty("id").GetString()! : entry.GetProperty("id").GetString()!,
        Status = entry.TryGetProperty("status", out var status) ? status.GetString() ?? "uninvestigated" : "uninvestigated",
        RequiredClueCount = JsonHelpers.IntOr(entry, "required_clue_count", 1),
        PrerequisiteClueIds = JsonHelpers.StringList(entry, "prerequisite_clue_ids"),
        Covert = JsonHelpers.BoolOr(entry, "covert", false),
        SkillId = entry.TryGetProperty("skill_id", out var skill) ? skill.GetString() ?? "awareness" : "awareness",
        ClueOnSuccess = entry.TryGetProperty("clue_on_success", out var clue) && clue.ValueKind == JsonValueKind.String ? clue.GetString() : null,
        InsightClueId = entry.TryGetProperty("insight_clue_id", out var insight) && insight.ValueKind == JsonValueKind.String ? insight.GetString() : null,
    };

    private static Clue CloneClue(Clue clue) => new()
    {
        Id = clue.Id, Title = clue.Title, Category = clue.Category, Source = clue.Source,
        LinkedLeadIds = clue.LinkedLeadIds.ToList(),
    };
}
