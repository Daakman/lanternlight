using System.Text.Json;

namespace VesperInquest.Core;

public sealed partial class GameShell
{
    IRng MakeShellRng() => new ShellRng(_rng);

    public int SkillTarget(MemberSnapshot lead, string characteristic, string skillId, int modifier = 0, bool covert = false)
    {
        var heat = CampaignState?.Hub.Heat ?? 0;
        var prepared = ConsumePreparedBonus(lead, skillId);
        return SkillTests.Target(lead, characteristic, skillId, _gameData, modifier, heat, covert, prepared);
    }

    int ConsumePreparedBonus(MemberSnapshot lead, string skillId)
    {
        if (CampaignState?.Hub is not { } hub || Party is null)
            return 0;
        var member = Party.Members.FirstOrDefault(entry => ReferenceEquals(entry.Snapshot, lead) || entry.Snapshot.Name == lead.Name);
        if (member is null)
            return 0;
        if (!hub.PreparedBonuses.TryGetValue(member.Id, out var prepared))
            return 0;
        var preparedSkill = Convert.ToString(prepared.GetValueOrDefault("skill_id")) ?? "";
        if (!string.Equals(preparedSkill, skillId, StringComparison.Ordinal))
            return 0;
        var expires = prepared.GetValueOrDefault("expires_cycle") is { } raw ? Convert.ToInt32(raw) : hub.Cycle + 1;
        if (hub.Cycle > expires)
        {
            hub.PreparedBonuses.Remove(member.Id);
            return 0;
        }
        var bonus = prepared.GetValueOrDefault("bonus") is { } bonusRaw ? Convert.ToInt32(bonusRaw) : 0;
        hub.PreparedBonuses.Remove(member.Id);
        return bonus;
    }

    public bool LearnPower(string powerId, string? memberId = null)
    {
        try
        {
            var member = RequirePowerMember(memberId);
            var result = Powers.LearnPower(member.Snapshot, powerId, _gameData);
            if (!result.Ok)
            {
                Fail(string.IsNullOrWhiteSpace(result.Reason) ? "that power cannot be learned" : result.Reason);
                return false;
            }
            LastError = "";
            LastMessage = $"{member.Name} learns {PowerName(powerId)}.";
            return true;
        }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    public bool FocusPower(string powerId, string? memberId = null, string mode = "unrestrained")
    {
        try
        {
            if (Screen == ShellScreen.Battle)
                return _battle.UsePower(powerId, _battle.SelectedTargetId);
            var member = RequirePowerMember(memberId);
            var result = Powers.FocusPower(MakeShellRng(), member.Snapshot, powerId, _gameData, mode);
            if (!result.Ok)
            {
                Fail(string.IsNullOrWhiteSpace(result.Reason) ? "that power cannot be focused" : result.Reason);
                return false;
            }
            LastError = "";
            LastMessage = FormatPowerResult(member.Name, powerId, result);
            return true;
        }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    public bool RequisitionItem(string itemId, string? memberId = null, bool flashSeal = false)
    {
        try
        {
            if (Party is null) { Fail("no retinue"); return false; }
            if (Screen != ShellScreen.Requisition)
            { Fail("open the requisition list first"); return false; }
            if (!_requisitionTried.Add(itemId))
            {
                Fail(CampaignState is { Phase: "downtime" }
                    ? "that store has already been asked for this downtime"
                    : "that store has already been asked for this case");
                return false;
            }
            var member = string.IsNullOrEmpty(memberId) ? Party.Members[0] : Party.MemberById(memberId) ?? throw new ShellRuleException("unknown_member", "unknown member");
            InvestigationState? investigationState = null;
            if (CampaignState is not null)
            {
                investigationState = new InvestigationState
                {
                    Discretion = CampaignState.Hub.Discretion,
                    Heat = CampaignState.Hub.Heat,
                };
            }
            var result = Investigation.RequisitionItem(MakeShellRng(), member.Snapshot, itemId, _gameData, investigationState, flashSeal);
            if (CampaignState is not null && investigationState is not null)
            {
                CampaignState.Hub.Discretion = investigationState.Discretion;
                CampaignState.Hub.Heat = investigationState.Heat;
                if (CampaignState.CaseState is not null)
                    CampaignState.CaseState.Discretion = investigationState.Discretion;
            }
            if (result.Success)
            {
                if (!member.Snapshot.Inventory.Contains(itemId))
                    member.Snapshot.Inventory.Add(itemId);
                if (!member.Snapshot.Gear.Contains(itemId) && IsGear(itemId))
                    member.Snapshot.Gear.Add(itemId);
                LastMessage = $"{member.Name} requisitions {ItemName(itemId)}.";
            }
            else
                LastMessage = $"{member.Name} is refused {ItemName(itemId)}.";
            LastError = "";
            return result.Success;
        }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
        catch (KeyNotFoundException ex) { Fail(ex.Message); return false; }
    }

    public bool FollowLead(string leadId)
    {
        try
        {
            var hub = RequireHub();
            var lead = hub.Leads.FirstOrDefault(entry => Convert.ToString(entry.GetValueOrDefault("id")) == leadId);
            if (lead is null) { Fail("that lead is not on the board"); return false; }
            var memberId = Convert.ToString(lead.GetValueOrDefault("member_id")) ?? "";
            var member = Party?.MemberById(memberId) ?? Party?.Members.FirstOrDefault();
            if (member is null) { Fail("no retinue"); return false; }
            var rumour = TalentRules.EffectInt(member.Snapshot, _gameData, "rumour_bonus");
            var target = SkillTarget(member.Snapshot, "per", "wits", rumour);
            var roll = ForcedRoll ?? RollD100();
            ForcedRoll = null;
            var test = Dice.ResolveTest(roll, target);
            hub.Leads.Remove(lead);
            var title = Convert.ToString(lead.GetValueOrDefault("title")) ?? "the rumour";
            if (test.Success)
            {
                if (CampaignState?.CaseState is { } caseState)
                {
                    var flag = "lead_" + leadId;
                    if (!caseState.Flags.Contains(flag))
                        caseState.Flags.Add(flag);
                    if (!caseState.CluesFound.Contains(flag))
                        caseState.CluesFound.Add(flag);
                }
                LastMessage = $"{member.Name} follows {title} and brings back something the case can use.";
            }
            else
            {
                var risk = lead.GetValueOrDefault("discretion_risk") is { } raw ? Convert.ToInt32(raw) : 0;
                if (risk != 0)
                    hub.Discretion = Math.Clamp(hub.Discretion - risk, 0, 100);
                LastMessage = $"{member.Name} follows {title} and comes back with nothing the case can use.";
            }
            LastError = "";
            return true;
        }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    public bool BurnSparks(string? memberId = null)
    {
        try
        {
            if (Party is null) { Fail("no retinue"); return false; }
            var member = string.IsNullOrEmpty(memberId)
                ? Party.Members.FirstOrDefault(entry => entry.Snapshot.Dead || entry.Snapshot.Wounds <= 0)
                : Party.MemberById(memberId);
            if (member is null) { Fail("no fallen acolyte can burn a Lantern-Spark"); return false; }
            if (!member.Snapshot.Dead && member.Snapshot.Wounds > 0)
            { Fail("a Lantern-Spark can be burned only to survive death"); return false; }
            var result = Sparks.BurnSparksToSurvive(member.Snapshot, _gameData);
            if (!result.Ok)
            {
                Fail("no Lantern-Spark remains to burn");
                return false;
            }
            LastError = "";
            LastMessage = $"{member.Name} burns a Lantern-Spark and stays among the living.";
            if (Screen == ShellScreen.Battle)
                _battle.RestoreBurnedMember(member.Id);
            return true;
        }
        catch (ShellRuleException ex) { Fail(ex.Message); return false; }
    }

    internal bool TryBurnSparksToSurvive(PartyMember member)
    {
        if (member.Snapshot.SparksMax <= 0)
            return false;
        if (!member.Snapshot.Dead && member.Snapshot.Wounds > 0 && member.Snapshot.CriticalDamage < member.Snapshot.MaxCriticalDamage)
            return false;
        var result = Sparks.BurnSparksToSurvive(member.Snapshot, _gameData);
        if (!result.Ok)
            return false;
        return true;
    }

    PartyMember RequirePowerMember(string? memberId)
    {
        if (Party is null) throw new ShellRuleException("no_retinue", "no retinue");
        if (!string.IsNullOrEmpty(memberId))
            return Party.MemberById(memberId) ?? throw new ShellRuleException("unknown_member", "unknown member");
        return Party.Members.FirstOrDefault(member => member.Snapshot.ChannelRating > 0)
            ?? Party.Members[0];
    }

    string PowerName(string powerId)
    {
        foreach (var power in _gameData["powers"].GetProperty("powers").EnumerateArray())
            if (power.GetProperty("id").GetString() == powerId)
                return power.GetProperty("name").GetString() ?? powerId;
        return powerId;
    }

    string ItemName(string itemId)
    {
        foreach (var catalog in new[] { "gear", "armour", "weapons" })
        {
            var key = catalog == "weapons" ? "weapons" : catalog;
            if (!_gameData[catalog].TryGetProperty(key, out var array)) continue;
            foreach (var item in array.EnumerateArray())
                if (item.GetProperty("id").GetString() == itemId)
                    return item.TryGetProperty("name", out var name) ? name.GetString() ?? itemId : itemId;
        }
        return itemId;
    }

    bool IsGear(string itemId)
    {
        foreach (var item in _gameData["gear"].GetProperty("gear").EnumerateArray())
            if (item.GetProperty("id").GetString() == itemId)
                return true;
        return false;
    }

    string FormatPowerResult(string memberName, string powerId, FocusPowerResult result)
    {
        var name = PowerName(powerId);
        if (!result.Success)
            return $"{memberName} fails to focus {name}.";
        var text = $"{memberName} focuses {name}.";
        if (result.Peril is not null)
            text += " The Hollow answers.";
        return text;
    }

    ShellScreen _requisitionReturn = ShellScreen.Hub;
    readonly HashSet<string> _requisitionTried = new(StringComparer.Ordinal);
    string? _requisitionCaseId;

    // Scope for the one-attempt-per-item limit: the active case, or a
    // per-period key during downtime. ChapterIndex advances between
    // downtime periods, so each downtime gets its own key while
    // re-entering the Safe House within the same downtime keeps it.
    string RequisitionScope() =>
        CampaignState is { Phase: "downtime" } ? $"downtime:{CampaignState.ChapterIndex}"
        : CampaignState?.CurrentCaseId ?? "";

    public void OpenRequisition()
    {
        try
        {
            if (Party is null) { Fail("no retinue"); return; }
            var caseId = RequisitionScope();
            if (_requisitionCaseId != caseId)
            {
                _requisitionTried.Clear();
                _requisitionCaseId = caseId;
            }
            _requisitionReturn = Screen is ShellScreen.Requisition ? _requisitionReturn : Screen;
            Screen = ShellScreen.Requisition;
            LastError = "";
        }
        catch (ShellRuleException ex) { Fail(ex.Message); }
    }

    public void CloseRequisition()
    {
        try
        {
            Screen = _requisitionReturn is ShellScreen.Requisition ? ShellScreen.Hub : _requisitionReturn;
            LastError = "";
        }
        catch (ShellRuleException ex) { Fail(ex.Message); }
    }

    public List<ShellOption> RequisitionChoices()
    {
        if (Party is null || Party.Members.Count == 0) return [];
        return RequisitionOptions(Party.Members[0].Snapshot);
    }

    public List<ShellOption> LearnablePowerChoices()
    {
        if (Party is null) return [];
        var member = Party.Members.FirstOrDefault(entry => entry.Snapshot.ChannelRating > 0);
        return member is null ? [] : LearnablePowers(member.Snapshot).Where(option => option.Enabled).ToList();
    }

    public List<ShellOption> KnownPowerChoices()
    {
        if (Party is null) return [];
        var member = Party.Members.FirstOrDefault(entry => entry.Snapshot.KnownPowers.Count > 0);
        return member is null ? [] : KnownPowerOptions(member.Snapshot);
    }

    public List<ShellOption> HubLeadChoices()
    {
        if (CampaignState?.Hub.Leads is not { Count: > 0 } leads) return [];
        return leads.Select(lead => new ShellOption
        {
            Id = Convert.ToString(lead.GetValueOrDefault("id")) ?? "",
            Label = Convert.ToString(lead.GetValueOrDefault("title")) ?? "a rumour",
            Detail = Convert.ToString(lead.GetValueOrDefault("hook")) ?? "",
        }).Where(option => option.Id.Length > 0).ToList();
    }

    internal List<ShellOption> LearnablePowers(MemberSnapshot snapshot)
    {
        var options = new List<ShellOption>();
        if (snapshot.ChannelRating <= 0)
            return options;
        foreach (var power in _gameData["powers"].GetProperty("powers").EnumerateArray())
        {
            var id = power.GetProperty("id").GetString() ?? "";
            var check = Powers.CanLearnPower(snapshot, id, _gameData);
            options.Add(new ShellOption
            {
                Id = id,
                Label = power.GetProperty("name").GetString() ?? id,
                Detail = power.GetProperty("description").GetString() ?? "",
                Enabled = check.Ok,
            });
        }
        return options;
    }

    internal List<ShellOption> KnownPowerOptions(MemberSnapshot snapshot)
    {
        var options = new List<ShellOption>();
        foreach (var powerId in snapshot.KnownPowers)
        {
            options.Add(new ShellOption
            {
                Id = powerId,
                Label = PowerName(powerId),
                Detail = "Focus this working.",
                Enabled = snapshot.ChannelRating > 0,
            });
        }
        return options;
    }

    internal List<ShellOption> RequisitionOptions(MemberSnapshot snapshot)
    {
        var owned = snapshot.Inventory.Concat(snapshot.Gear).ToHashSet(StringComparer.Ordinal);
        var options = new List<ShellOption>();
        foreach (var catalog in new[] { ("gear", "gear"), ("armour", "armour") })
        {
            foreach (var item in _gameData[catalog.Item1].GetProperty(catalog.Item2).EnumerateArray())
            {
                var id = item.GetProperty("id").GetString() ?? "";
                if (owned.Contains(id)) continue;
                options.Add(new ShellOption
                {
                    Id = id,
                    Label = item.TryGetProperty("name", out var name) ? name.GetString() ?? id : id,
                    Detail = item.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                    Enabled = !_requisitionTried.Contains(id),
                });
            }
        }
        return options;
    }
}
