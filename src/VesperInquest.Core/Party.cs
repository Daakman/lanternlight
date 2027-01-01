namespace VesperInquest.Core;

public sealed class PartyException : InvalidOperationException
{
    public string Code { get; }
    public PartyException(string code, string message) : base(message) => Code = code;
}

/// <summary>Result of one hit: damage past remaining wounds spills into the
/// separate critical-damage pool instead of killing outright.</summary>
public sealed record DamageOutcome(
    int WoundsLost,
    int CriticalGained,
    int CriticalDamage,
    bool Incapacitated,
    bool Dead);

/// <summary>Self-contained serialized character state for Emberreach v2.</summary>
public sealed class MemberSnapshot
{
    public string Name { get; set; } = "";
    public string HomeworldId { get; set; } = "";
    public string CareerId { get; set; } = "";
    public Dictionary<string, int> Characteristics { get; set; } = [];
    public Dictionary<string, int> Skills { get; set; } = [];
    public List<string> Talents { get; set; } = [];
    public List<string> Traits { get; set; } = [];
    public List<string> Gear { get; set; } = [];
    public int MaxWounds { get; set; } = 1;
    public int Wounds { get; set; } = 1;
    public int CriticalDamage { get; set; }
    public int MaxCriticalDamage { get; set; } = 10;
    public int Corruption { get; set; }
    public int Fracture { get; set; }
    public int Xp { get; set; }
    public int ArmourRating { get; set; }
    public Dictionary<string, int> ArmourByLocation { get; set; } = [];
    public bool Psychic { get; set; }
    public int XpTotal { get; set; }
    public int XpSpent { get; set; }
    public int CareerRank { get; set; } = 1;
    public string CareerRankTitle { get; set; } = "";
    public List<string> Blights { get; set; } = [];
    public List<Dictionary<string, object?>> Disorders { get; set; } = [];
    public bool LostToHollow { get; set; }
    public bool MindShattered { get; set; }
    public int ChannelRating { get; set; }
    public List<string> KnownPowers { get; set; } = [];
    public List<string> SustainedPowers { get; set; } = [];
    public int SparksMax { get; set; } = 2;
    public int SparksCurrent { get; set; } = 2;
    public int Fatigue { get; set; }
    public Dictionary<string, int> Conditions { get; set; } = [];
    public List<string> Inventory { get; set; } = [];
    public List<string> EquippedArmour { get; set; } = [];
    public List<string> EquippedGear { get; set; } = [];
    public string EquippedWeapon { get; set; } = "";
    public Dictionary<string, int> ConsumableUses { get; set; } = [];
    public int Crowns { get; set; }
    public int Sway { get; set; } = 25;
    public Dictionary<string, int> CharacteristicAdvances { get; set; } = [];
    public Dictionary<string, int> SkillAdvances { get; set; } = [];
    public Dictionary<string, int> SkillTiers { get; set; } = [];
    public Dictionary<string, int> TalentCounts { get; set; } = [];

    public int XpAvailable => Math.Max(0, XpTotal - XpSpent);
    public bool Dead => CriticalDamage >= MaxCriticalDamage;
    public bool Incapacitated => Wounds <= 0 || Dead;
    public bool LightlyWounded => !Incapacitated && Wounds < MaxWounds && CriticalDamage < 5;

    public int Bonus(string characteristicId) => Dice.CharacteristicBonus(Characteristics[characteristicId]);

    /// <summary>Applies post-armour damage. Damage up to remaining wounds reduces
    /// wounds; any excess fills the critical-damage pool (capped).</summary>
    public DamageOutcome TakeDamage(int amount)
    {
        if (amount <= 0)
            return new DamageOutcome(0, 0, CriticalDamage, Incapacitated, Dead);
        var woundsLost = Math.Min(amount, Math.Max(Wounds, 0));
        var excess = amount - woundsLost;
        Wounds = Math.Max(0, Wounds - woundsLost);
        var gained = Math.Min(excess, Math.Max(MaxCriticalDamage - CriticalDamage, 0));
        CriticalDamage += gained;
        return new DamageOutcome(woundsLost, gained, CriticalDamage, Incapacitated, Dead);
    }

    public Dictionary<string, object?> ToDict()
    {
        var payload = new Dictionary<string, object?>
    {
        ["name"] = Name,
        ["homeworld_id"] = HomeworldId,
        ["career_id"] = CareerId,
        ["characteristics"] = Characteristics.ToDictionary(p => p.Key, p => (object?)p.Value),
        ["skills"] = Skills.ToDictionary(p => p.Key, p => (object?)p.Value),
        ["talents"] = Talents.Cast<object?>().ToList(),
        ["traits"] = Traits.Cast<object?>().ToList(),
        ["gear"] = Gear.Cast<object?>().ToList(),
        ["max_wounds"] = MaxWounds,
        ["wounds"] = Wounds,
        ["critical_damage"] = CriticalDamage,
        ["max_critical_damage"] = MaxCriticalDamage,
        ["corruption"] = Corruption,
        ["fracture"] = Fracture,
        ["xp"] = Xp,
        ["armour_rating"] = ArmourRating,
        ["psychic"] = Psychic,
        ["xp_total"] = XpTotal,
        ["xp_spent"] = XpSpent,
        ["career_rank"] = CareerRank,
        ["career_rank_title"] = CareerRankTitle,
        ["blights"] = Blights.Cast<object?>().ToList(),
        ["disorders"] = Disorders.Select(d => (object?)d.ToDictionary(p => p.Key, p => p.Value)).ToList(),
        ["lost_to_hollow"] = LostToHollow,
        ["mind_shattered"] = MindShattered,
        ["channel_rating"] = ChannelRating,
        ["known_powers"] = KnownPowers.Cast<object?>().ToList(),
        ["sustained_powers"] = SustainedPowers.Cast<object?>().ToList(),
        ["sparks_max"] = SparksMax,
        ["sparks_current"] = SparksCurrent,
        ["fatigue"] = Fatigue,
        ["conditions"] = Conditions.ToDictionary(p => p.Key, p => (object?)p.Value),
        ["inventory"] = Inventory.Cast<object?>().ToList(),
        ["equipped_armour"] = EquippedArmour.Cast<object?>().ToList(),
        ["equipped_gear"] = EquippedGear.Cast<object?>().ToList(),
        ["crowns"] = Crowns,
        ["sway"] = Sway,
        };
        if (CharacteristicAdvances.Count > 0)
            payload["characteristic_advances"] = CharacteristicAdvances.ToDictionary(p => p.Key, p => (object?)p.Value);
        if (SkillAdvances.Count > 0)
            payload["skill_advances"] = SkillAdvances.ToDictionary(p => p.Key, p => (object?)p.Value);
        if (SkillTiers.Count > 0)
            payload["skill_tiers"] = SkillTiers.ToDictionary(p => p.Key, p => (object?)p.Value);
        if (TalentCounts.Count > 0)
            payload["talent_counts"] = TalentCounts.ToDictionary(p => p.Key, p => (object?)p.Value);
        if (ArmourByLocation.Count > 0)
            payload["armour_by_location"] = ArmourByLocation.ToDictionary(p => p.Key, p => (object?)p.Value);
        if (!string.IsNullOrEmpty(EquippedWeapon))
            payload["equipped_weapon"] = EquippedWeapon;
        if (ConsumableUses.Count > 0)
            payload["consumable_uses"] = ConsumableUses.ToDictionary(p => p.Key, p => (object?)p.Value);
        return payload;
    }

    public static MemberSnapshot FromDict(IDictionary<string, object?>? payload)
    {
        payload ??= new Dictionary<string, object?>();
        // Legacy save compatibility: pre-rename saves carry `insanity`,
        // `influence`, old characteristic ids (`ws` / `bs` / `fel`), and old
        // homeworld ids. Prefer the new keys, fall back to the legacy ones,
        // and normalize characteristic and homeworld ids on the way in.
        var homeworldId = SaveLoad.NormalizeHomeworldId(SaveLoad.Str(payload, "homeworld_id"));
        var snap = new MemberSnapshot
        {
            Name = SaveLoad.Str(payload, "name"),
            HomeworldId = homeworldId,
            CareerId = SaveLoad.Str(payload, "career_id"),
            Characteristics = NormalizeCharacteristicIds(SaveLoad.IntMap(payload, "characteristics")),
            Skills = SaveLoad.IntMap(payload, "skills"),
            Talents = SaveLoad.StrList(payload, "talents"),
            Traits = SaveLoad.StrList(payload, "traits"),
            Gear = SaveLoad.StrList(payload, "gear"),
            MaxWounds = SaveLoad.Int(payload, "max_wounds", 1),
            Wounds = payload.ContainsKey("wounds") ? SaveLoad.Int(payload, "wounds", 0) : SaveLoad.Int(payload, "max_wounds", 1),
            CriticalDamage = SaveLoad.Int(payload, "critical_damage", 0),
            MaxCriticalDamage = SaveLoad.Int(payload, "max_critical_damage", 10),
            Corruption = SaveLoad.Int(payload, "corruption", 0),
            Fracture = payload.ContainsKey("fracture") ? SaveLoad.Int(payload, "fracture", 0)
                : payload.ContainsKey("insanity") ? SaveLoad.Int(payload, "insanity", 0) : 0,
            Xp = SaveLoad.Int(payload, "xp", 0),
            ArmourRating = SaveLoad.Int(payload, "armour_rating", 0),
            ArmourByLocation = SaveLoad.IntMap(payload, "armour_by_location"),
            Psychic = SaveLoad.Bool(payload, "psychic", false),
            XpTotal = SaveLoad.Int(payload, "xp_total", 0),
            XpSpent = SaveLoad.Int(payload, "xp_spent", 0),
            CareerRank = SaveLoad.Int(payload, "career_rank", 1),
            CareerRankTitle = SaveLoad.Str(payload, "career_rank_title"),
            Blights = SaveLoad.StrList(payload, "blights"),
            Disorders = SaveLoad.DisorderList(payload, "disorders"),
            LostToHollow = SaveLoad.Bool(payload, "lost_to_hollow", false),
            MindShattered = SaveLoad.Bool(payload, "mind_shattered", false),
            ChannelRating = SaveLoad.Int(payload, "channel_rating", 0),
            KnownPowers = SaveLoad.StrList(payload, "known_powers"),
            SustainedPowers = SaveLoad.StrList(payload, "sustained_powers"),
            SparksMax = Sparks.ReadSparks(payload).SparksMax,
            SparksCurrent = Sparks.ReadSparks(payload).SparksCurrent,
            Fatigue = Math.Max(0, SaveLoad.Int(payload, "fatigue", 0)),
            Conditions = SaveLoad.IntMap(payload, "conditions"),
            Inventory = SaveLoad.StrList(payload, "inventory"),
            EquippedArmour = SaveLoad.StrList(payload, "equipped_armour"),
            EquippedGear = SaveLoad.StrList(payload, "equipped_gear"),
            EquippedWeapon = SaveLoad.Str(payload, "equipped_weapon"),
            ConsumableUses = SaveLoad.IntMap(payload, "consumable_uses"),
            Crowns = SaveLoad.Int(payload, "crowns", 0),
            Sway = payload.ContainsKey("sway") ? SaveLoad.Int(payload, "sway", 25)
                : payload.ContainsKey("influence") ? SaveLoad.Int(payload, "influence", 25) : 25,
        };
        // Legacy saves may carry overflow past the pool cap; clamp it so the
        // snapshot loads as at most dead, matching the tactical loader.
        snap.CriticalDamage = Math.Clamp(snap.CriticalDamage, 0, Math.Max(snap.MaxCriticalDamage, 0));
        snap.CharacteristicAdvances = NormalizeCharacteristicIds(SaveLoad.IntMap(payload, "characteristic_advances"));
        snap.SkillAdvances = SaveLoad.IntMap(payload, "skill_advances");
        snap.SkillTiers = SaveLoad.IntMap(payload, "skill_tiers");
        snap.TalentCounts = SaveLoad.IntMap(payload, "talent_counts");
        return snap;
    }

    /// <summary>Maps pre-rename characteristic ids (`ws` / `bs` / `fel`) onto
    /// their current ids (`mel` / `mrk` / `prs`). The new id wins when both
    /// are present, so direct hydration of old snapshots works even when the
    /// caller bypassed <see cref="SaveLoad.DeserializeSave"/>.</summary>
    static Dictionary<string, int> NormalizeCharacteristicIds(Dictionary<string, int> values)
    {
        var normalized = new Dictionary<string, int>(values.Count);
        foreach (var pair in values)
        {
            if (pair.Key is not ("ws" or "bs" or "fel"))
                normalized[pair.Key] = pair.Value;
        }
        foreach (var (legacy, current) in new[] { ("ws", "mel"), ("bs", "mrk"), ("fel", "prs") })
        {
            if (!normalized.ContainsKey(current) && values.TryGetValue(legacy, out var value))
                normalized[current] = value;
        }
        return normalized;
    }
}

public sealed class PartyMember
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "acolyte";
    public string FormationSlot { get; set; } = "mid";
    public bool Active { get; set; } = true;
    public MemberSnapshot Snapshot { get; set; } = new();

    public Dictionary<string, object?> ToDict() => new()
    {
        ["id"] = Id,
        ["name"] = Name,
        ["role"] = Role,
        ["formation_slot"] = FormationSlot,
        ["active"] = Active,
        ["snapshot"] = Snapshot.ToDict(),
    };

    public static PartyMember FromDict(IDictionary<string, object?> payload)
    {
        Dictionary<string, object?> snapshotPayload;
        if (payload.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> snapDict)
            snapshotPayload = snapDict;
        else if (payload.TryGetValue("character", out var character) && character is Dictionary<string, object?> charDict)
            snapshotPayload = charDict;
        else if (payload.ContainsKey("homeworld_id"))
            snapshotPayload = new Dictionary<string, object?>(payload);
        else
            snapshotPayload = [];
        var snapshot = MemberSnapshot.FromDict(snapshotPayload);
        var name = SaveLoad.Str(payload, "name");
        if (string.IsNullOrEmpty(name)) name = snapshot.Name;
        if (string.IsNullOrEmpty(snapshot.Name)) snapshot.Name = name;
        return new PartyMember
        {
            Id = SaveLoad.Str(payload, "id"),
            Name = name,
            Role = string.IsNullOrEmpty(SaveLoad.Str(payload, "role")) ? "acolyte" : SaveLoad.Str(payload, "role"),
            FormationSlot = string.IsNullOrEmpty(SaveLoad.Str(payload, "formation_slot")) ? "mid" : SaveLoad.Str(payload, "formation_slot"),
            Active = !payload.ContainsKey("active") || SaveLoad.Bool(payload, "active", true),
            Snapshot = snapshot,
        };
    }
}

public sealed class RetinueParty
{
    public int MaxSize { get; set; } = Party.DefaultPartySize;
    public List<PartyMember> Members { get; set; } = [];
    public string? LeaderId { get; set; }
    public int Seals { get; set; }
    public List<string> SharedStash { get; set; } = [];
    public string Notes { get; set; } = "";
    public List<string> Flags { get; set; } = [];

    public Dictionary<string, object?> ToDict() => new()
    {
        ["max_size"] = MaxSize,
        ["members"] = Members.Select(m => (object?)m.ToDict()).ToList(),
        ["leader_id"] = LeaderId,
        ["seals"] = Seals,
        ["shared_stash"] = SharedStash.Cast<object?>().ToList(),
        ["notes"] = Notes,
        ["flags"] = Flags.Cast<object?>().ToList(),
    };

    public static RetinueParty FromDict(IDictionary<string, object?>? payload)
    {
        payload ??= new Dictionary<string, object?>();
        var members = new List<PartyMember>();
        if (payload.TryGetValue("members", out var raw) && raw is List<object?> list)
        {
            foreach (var entry in list)
                if (entry is Dictionary<string, object?> dict)
                    members.Add(PartyMember.FromDict(dict));
        }
        var party = new RetinueParty
        {
            MaxSize = SaveLoad.Int(payload, "max_size", Party.DefaultPartySize),
            Members = members,
            LeaderId = payload.TryGetValue("leader_id", out var leader) ? leader as string : null,
            Seals = Math.Max(0, SaveLoad.Int(payload, "seals", 0)),
            SharedStash = SaveLoad.StrList(payload, "shared_stash"),
            Notes = SaveLoad.Str(payload, "notes"),
            Flags = SaveLoad.StrList(payload, "flags"),
        };
        if (!string.IsNullOrEmpty(party.LeaderId) && party.MemberById(party.LeaderId) is null)
            party.LeaderId = party.Members.Count > 0 ? party.Members[0].Id : null;
        if (party.LeaderId is null && party.Members.Count > 0)
            party.LeaderId = party.Members[0].Id;
        return party;
    }

    public PartyMember? MemberById(string memberId) => Members.FirstOrDefault(m => m.Id == memberId);

    public int IndexOf(string memberId)
    {
        for (var i = 0; i < Members.Count; i++)
            if (Members[i].Id == memberId) return i;
        return -1;
    }
}

public sealed record AssistTestResult(
    int Roll, int Target, bool Success, bool CriticalSuccess, bool CriticalFailure,
    int DegreesOfSuccess, int DegreesOfFailure, int LeadTarget, int Modifier,
    int AssistBonus, int AssistantsCounted);

public sealed record GroupMemberOutcome(
    int Index, int Roll, int Target, bool Success, bool CriticalSuccess, bool CriticalFailure,
    int DegreesOfSuccess, int DegreesOfFailure);

public sealed record GroupTestResult(
    bool Success, int PassCount, int RequiredCount, int MemberCount, int NetDegrees, int Modifier,
    IReadOnlyList<GroupMemberOutcome> Members);

/// <summary>Retinue party / squad management. Ported from prototype/party.py.</summary>
public static class Party
{
    public static readonly string[] FormationSlots = ["front", "mid", "rear"];
    public const int MinPartySize = 1;
    public const int MaxPartySize = 6;
    public const int DefaultPartySize = 4;
    public const int AssistBonusPer = 10;
    public const int AssistCap = 2;
    public const int AssistBonusMax = 20;

    public static RetinueParty NewParty(int maxSize = DefaultPartySize, int seals = 0, string notes = "")
    {
        if (maxSize < MinPartySize || maxSize > MaxPartySize)
            throw new PartyException("invalid_max_size", $"max_size must be {MinPartySize}..{MaxPartySize}");
        if (seals < 0)
            throw new PartyException("invalid_seals", "seals must be >= 0");
        return new RetinueParty { MaxSize = maxSize, Seals = seals, Notes = notes ?? "" };
    }

    static string RequireSlot(string slot)
    {
        if (!FormationSlots.Contains(slot))
            throw new PartyException("invalid_formation", "formation_slot must be one of front/mid/rear");
        return slot;
    }

    static PartyMember RequireMember(RetinueParty party, string memberId) =>
        party.MemberById(memberId) ?? throw new PartyException("unknown_member", $"no party member {memberId}");

    public static Dictionary<string, object?> AddMember(RetinueParty party, PartyMember member, string? formationSlot = null)
    {
        if (string.IsNullOrEmpty(member.Id))
            throw new PartyException("invalid_member", "member id is required");
        if (party.MemberById(member.Id) is not null)
            throw new PartyException("duplicate_member", $"member {member.Id} is already on the roster");
        if (party.Members.Count >= party.MaxSize)
            throw new PartyException("party_full", $"party is full ({party.MaxSize})");
        member.FormationSlot = RequireSlot(formationSlot ?? member.FormationSlot ?? "mid");
        if (string.IsNullOrEmpty(member.Name)) member.Name = member.Snapshot.Name;
        if (string.IsNullOrEmpty(member.Snapshot.Name)) member.Snapshot.Name = member.Name;
        party.Members.Add(member);
        if (string.IsNullOrEmpty(party.LeaderId)) party.LeaderId = member.Id;
        return new() { ["ok"] = true, ["member_id"] = member.Id, ["leader_id"] = party.LeaderId, ["size"] = party.Members.Count };
    }

    public static Dictionary<string, object?> RemoveMember(RetinueParty party, string memberId)
    {
        var index = party.IndexOf(memberId);
        if (index < 0) throw new PartyException("unknown_member", $"no party member {memberId}");
        party.Members.RemoveAt(index);
        var reassigned = false;
        if (party.LeaderId == memberId)
        {
            party.LeaderId = party.Members.Count > 0 ? party.Members[0].Id : null;
            reassigned = true;
        }
        return new()
        {
            ["ok"] = true,
            ["removed_id"] = memberId,
            ["leader_id"] = party.LeaderId,
            ["leader_reassigned"] = reassigned,
            ["size"] = party.Members.Count,
        };
    }

    public static Dictionary<string, object?> SetLeader(RetinueParty party, string memberId)
    {
        RequireMember(party, memberId);
        party.LeaderId = memberId;
        return new() { ["ok"] = true, ["leader_id"] = party.LeaderId };
    }

    public static Dictionary<string, object?> SetFormation(RetinueParty party, string memberId, string formationSlot)
    {
        var member = RequireMember(party, memberId);
        member.FormationSlot = RequireSlot(formationSlot);
        return new() { ["ok"] = true, ["member_id"] = memberId, ["formation_slot"] = member.FormationSlot };
    }

    public static Dictionary<string, object?> SwapOrder(RetinueParty party, int indexA, int indexB)
    {
        var size = party.Members.Count;
        if (indexA < 0 || indexB < 0 || indexA >= size || indexB >= size)
            throw new PartyException("invalid_index", "swap indices must be on the roster");
        (party.Members[indexA], party.Members[indexB]) = (party.Members[indexB], party.Members[indexA]);
        return new() { ["ok"] = true, ["order"] = party.Members.Select(m => (object?)m.Id).ToList() };
    }

    public static Dictionary<string, object?> AddSeals(RetinueParty party, int amount)
    {
        if (amount < 0) throw new PartyException("invalid_seals", "cannot add a negative seal amount");
        party.Seals += amount;
        return new() { ["ok"] = true, ["seals"] = party.Seals, ["delta"] = amount };
    }

    public static Dictionary<string, object?> SpendSeals(RetinueParty party, int amount)
    {
        if (amount < 0) throw new PartyException("invalid_seals", "cannot spend a negative seal amount");
        if (party.Seals < amount) throw new PartyException("insufficient_seals", "not enough seals");
        party.Seals -= amount;
        return new() { ["ok"] = true, ["seals"] = party.Seals, ["delta"] = -amount };
    }

    static List<string> InventoryOf(RetinueParty party, string? holder)
    {
        if (string.IsNullOrEmpty(holder) || holder == "stash") return party.SharedStash;
        return RequireMember(party, holder).Snapshot.Inventory;
    }

    public static Dictionary<string, object?> TransferStashItem(RetinueParty party, string itemId, string? fromHolder = "stash", string? toHolder = null)
    {
        if (string.IsNullOrEmpty(itemId)) throw new PartyException("invalid_item", "item id is required");
        if (toHolder is null) throw new PartyException("invalid_holder", "destination holder is required");
        var source = InventoryOf(party, fromHolder);
        var dest = InventoryOf(party, toHolder);
        if (!source.Remove(itemId))
            throw new PartyException("missing_item", $"{itemId} is not held by {fromHolder ?? "stash"}");
        dest.Add(itemId);
        return new()
        {
            ["ok"] = true,
            ["item_id"] = itemId,
            ["from_holder"] = fromHolder ?? "stash",
            ["to_holder"] = toHolder,
            ["shared_stash"] = party.SharedStash.Cast<object?>().ToList(),
        };
    }

    static int AssistantCount(object? qualifiedAssistants)
    {
        if (qualifiedAssistants is null) return 0;
        if (qualifiedAssistants is int n) return Math.Max(0, n);
        if (qualifiedAssistants is IEnumerable<string> names) return names.Count();
        if (qualifiedAssistants is IEnumerable<object?> objs) return objs.Count();
        return 0;
    }

    public static AssistTestResult ResolveAssistedTest(int leadTarget, int roll, object? qualifiedAssistants = null, int modifier = 0)
    {
        var counted = Math.Min(AssistCap, AssistantCount(qualifiedAssistants));
        var assistBonus = Math.Min(AssistBonusMax, counted * AssistBonusPer);
        var target = leadTarget + modifier + assistBonus;
        var result = Dice.ResolveTest(roll, target);
        return new AssistTestResult(
            result.Roll, result.Target, result.Success, result.CriticalSuccess, result.CriticalFailure,
            result.DegreesOfSuccess, result.DegreesOfFailure, leadTarget, modifier, assistBonus, counted);
    }

    public static GroupTestResult ResolveGroupTest(IReadOnlyList<int> memberTargets, IReadOnlyList<int> rolls, int modifier = 0)
    {
        if (memberTargets.Count != rolls.Count)
            throw new PartyException("mismatched_rolls", "each member needs a target and a roll");
        if (memberTargets.Count == 0)
            throw new PartyException("empty_group", "group test needs at least one member");
        var members = new List<GroupMemberOutcome>();
        var passCount = 0;
        var net = 0;
        for (var i = 0; i < memberTargets.Count; i++)
        {
            var result = Dice.ResolveTest(rolls[i], memberTargets[i] + modifier);
            members.Add(new GroupMemberOutcome(
                i, result.Roll, result.Target, result.Success, result.CriticalSuccess, result.CriticalFailure,
                result.DegreesOfSuccess, result.DegreesOfFailure));
            if (result.Success) passCount++;
            net += result.DegreesOfSuccess - result.DegreesOfFailure;
        }
        var required = (int)Math.Ceiling(memberTargets.Count / 2.0);
        return new GroupTestResult(passCount >= required, passCount, required, memberTargets.Count, net, modifier, members);
    }

    public static Dictionary<string, object?> ApplyRest(RetinueParty party, string kind, bool tendingSuccess = false)
    {
        if (kind is not ("short" or "long"))
            throw new PartyException("invalid_rest", "rest kind must be short or long");
        var tending = tendingSuccess || party.Flags.Contains("tending_success");
        var results = new List<object?>();
        foreach (var member in party.Members)
        {
            if (!member.Active) continue;
            var snap = member.Snapshot;
            var fatigueBefore = snap.Fatigue;
            var woundsBefore = snap.Wounds;
            var sparksBefore = snap.SparksCurrent;
            var healed = 0;
            if (kind == "short")
            {
                snap.Fatigue = Math.Max(0, snap.Fatigue - 1);
            }
            else
            {
                snap.Fatigue = 0;
                if (snap.LightlyWounded)
                {
                    var heal = tending ? 2 : 1;
                    var newWounds = Math.Min(snap.MaxWounds, snap.Wounds + heal);
                    healed = newWounds - snap.Wounds;
                    snap.Wounds = newWounds;
                }
                snap.SparksCurrent = snap.SparksMax;
            }
            results.Add(new Dictionary<string, object?>
            {
                ["member_id"] = member.Id,
                ["fatigue_before"] = fatigueBefore,
                ["fatigue"] = snap.Fatigue,
                ["wounds_before"] = woundsBefore,
                ["wounds"] = snap.Wounds,
                ["healed"] = healed,
                ["sparks_current_before"] = sparksBefore,
                ["sparks_current"] = snap.SparksCurrent,
                ["sparks_max"] = snap.SparksMax,
            });
        }
        return new()
        {
            ["ok"] = true,
            ["kind"] = kind,
            ["tending_success"] = tending,
            ["members"] = results,
        };
    }
}
