using System.Text.Json;

namespace Lanternfall.Core;

public sealed class DowntimeException : InvalidOperationException
{
    public string Code { get; }
    public DowntimeException(string code, string message) : base(message) => Code = code;
}

public sealed class DowntimeCatalog
{
    public JsonElement Root { get; }
    public DowntimeCatalog(JsonElement root) => Root = root;
}

public sealed class LcgRng : IRng
{
    private readonly DowntimeCatalog _catalog;
    public uint State { get; set; }

    public LcgRng(int seed, DowntimeCatalog catalog)
    {
        _catalog = catalog;
        var mask = LcgMask(catalog);
        State = (uint)seed & mask;
    }

    public int RandInt(int minInclusive, int maxInclusive)
    {
        if (maxInclusive < minInclusive)
            throw new DowntimeException("invalid_rng", "randint bounds are inverted");
        State = Downtime.LcgNext(State, _catalog);
        return Lcg.RangeInclusive(State, minInclusive, maxInclusive);
    }

    static uint LcgMask(DowntimeCatalog catalog) =>
        (uint)catalog.Root.GetProperty("lcg").GetProperty("modulus_mask").GetInt64();
}

/// <summary>Safe-house and between-case campaign hub. Ported from prototype/downtime.py.</summary>
public sealed class CampaignHubState
{
    public string CampaignId { get; set; } = "campaign";
    public int Cycle { get; set; }
    public int Seed { get; set; } = 1;
    public int Influence { get; set; } = 25;
    public int Subtlety { get; set; } = 50;
    public int Heat { get; set; }
    public string SafehouseTier { get; set; } = "cellar_bolt_hole";
    public List<string> Upgrades { get; set; } = [];
    public Dictionary<string, int> FactionStanding { get; set; } = [];
    public CellParty Party { get; set; } = new();
    public Dictionary<string, Dictionary<string, string>> Assignments { get; set; } = [];
    public List<Dictionary<string, object?>> Leads { get; set; } = [];
    public Dictionary<string, Dictionary<string, object?>> PreparedBonuses { get; set; } = [];
    public Dictionary<string, List<string>> DamagedGear { get; set; } = [];
    public List<string> Stash
    {
        get => Party.SharedStash;
        set => Party.SharedStash = value ?? [];
    }
    public string Notes
    {
        get => Party.Notes;
        set => Party.Notes = value ?? "";
    }
    public bool UpkeepUnpaid { get; set; }

    /// <summary>Bind this hub to <paramref name="party"/> as the sole member store.</summary>
    public void AttachParty(CellParty party) =>
        Party = party ?? throw new DowntimeException("invalid_party", "party must be a CellParty");

    /// <summary>
    /// Roster records currently stored on <see cref="Party"/>, in roster order.
    /// Each call returns fresh dictionaries converted from the live party members.
    /// </summary>
    public IReadOnlyList<Dictionary<string, object?>> ListMembers() =>
        Party.Members.Select(Downtime.MemberRecord).ToList();

    /// <summary>Look up one hub member record by id.</summary>
    public Dictionary<string, object?>? MemberById(string memberId)
    {
        var member = Party.MemberById(memberId);
        return member is null ? null : Downtime.MemberRecord(member);
    }

    /// <summary>
    /// Write <paramref name="members"/> onto <see cref="Party"/>. Existing
    /// <see cref="PartyMember"/> instances are updated in place when ids match.
    /// </summary>
    public void WriteMembers(IEnumerable<Dictionary<string, object?>> members)
    {
        var next = new List<PartyMember>();
        foreach (var entry in members)
        {
            var record = Downtime.MemberRecord(entry);
            var id = SaveLoad.Str(record, "id");
            var existing = Party.MemberById(id);
            if (existing is null)
            {
                next.Add(PartyMember.FromDict(record));
                continue;
            }
            existing.Name = SaveLoad.Str(record, "name");
            existing.Role = string.IsNullOrEmpty(SaveLoad.Str(record, "role")) ? "acolyte" : SaveLoad.Str(record, "role");
            existing.FormationSlot = string.IsNullOrEmpty(SaveLoad.Str(record, "formation_slot")) ? "mid" : SaveLoad.Str(record, "formation_slot");
            existing.Active = SaveLoad.Bool(record, "active", true);
            existing.Snapshot = record.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> snapDict
                ? MemberSnapshot.FromDict(snapDict)
                : MemberSnapshot.FromDict(null);
            next.Add(existing);
        }
        Party.Members = next;
        if (!string.IsNullOrEmpty(Party.LeaderId) && Party.MemberById(Party.LeaderId) is null)
            Party.LeaderId = Party.Members.Count > 0 ? Party.Members[0].Id : null;
        if (Party.LeaderId is null && Party.Members.Count > 0)
            Party.LeaderId = Party.Members[0].Id;
    }

    public Dictionary<string, object?> ToDict()
    {
        return new Dictionary<string, object?>
        {
            ["campaign_id"] = CampaignId,
            ["cycle"] = Cycle,
            ["seed"] = Seed,
            ["influence"] = Influence,
            ["subtlety"] = Subtlety,
            ["heat"] = Heat,
            ["safehouse_tier"] = SafehouseTier,
            ["upgrades"] = Upgrades.Cast<object?>().ToList(),
            ["faction_standing"] = FactionStanding.ToDictionary(p => p.Key, p => (object?)p.Value),
            ["members"] = ListMembers().Select(member => (object?)Downtime.MemberRecord(member)).ToList(),
            ["assignments"] = Assignments.ToDictionary(
                p => p.Key,
                p => (object?)new Dictionary<string, object?>
                {
                    ["action_id"] = p.Value.GetValueOrDefault("action_id") ?? "",
                    ["faction_id"] = p.Value.GetValueOrDefault("faction_id") ?? "",
                    ["skill_id"] = p.Value.GetValueOrDefault("skill_id") ?? "",
                }),
            ["leads"] = Leads.Select(lead => (object?)new Dictionary<string, object?>(lead)).ToList(),
            ["prepared_bonuses"] = PreparedBonuses.ToDictionary(
                p => p.Key,
                p => (object?)new Dictionary<string, object?>
                {
                    ["skill_id"] = Convert.ToString(p.Value.GetValueOrDefault("skill_id")) ?? "",
                    ["bonus"] = Convert.ToInt32(p.Value.GetValueOrDefault("bonus") ?? 0),
                    ["expires_cycle"] = Convert.ToInt32(p.Value.GetValueOrDefault("expires_cycle") ?? 0),
                }),
            ["damaged_gear"] = DamagedGear.ToDictionary(p => p.Key, p => (object?)p.Value.Cast<object?>().ToList()),
            ["stash"] = Stash.Cast<object?>().ToList(),
            ["notes"] = Notes,
            ["upkeep_unpaid"] = UpkeepUnpaid,
        };
    }

    public static CampaignHubState FromDict(IDictionary<string, object?>? payload, DowntimeCatalog? data = null, string? dataDir = null)
    {
        var catalog = Downtime.ResolveCatalog(data, dataDir);
        payload ??= new Dictionary<string, object?>();
        var defaults = catalog.Root.GetProperty("hub_defaults");
        var standing = new Dictionary<string, int>();
        var rawStanding = payload.TryGetValue("faction_standing", out var standingObj) && standingObj is Dictionary<string, object?> standingDict
            ? standingDict : new Dictionary<string, object?>();
        foreach (var factionId in Downtime.FactionIds(catalog))
        {
            standing[factionId] = rawStanding.ContainsKey(factionId)
                ? Convert.ToInt32(rawStanding[factionId])
                : catalog.Root.GetProperty("reputation").GetProperty("default").GetInt32();
        }
        var members = new List<PartyMember>();
        if (payload.TryGetValue("members", out var membersObj) && membersObj is List<object?> memberList)
        {
            foreach (var entry in memberList)
                if (entry is Dictionary<string, object?> dict)
                    members.Add(PartyMember.FromDict(Downtime.MemberRecord(dict)));
        }
        var assignments = new Dictionary<string, Dictionary<string, string>>();
        if (payload.TryGetValue("assignments", out var assignObj) && assignObj is Dictionary<string, object?> assignDict)
        {
            foreach (var pair in assignDict)
            {
                var entry = pair.Value as Dictionary<string, object?> ?? [];
                assignments[pair.Key] = new Dictionary<string, string>
                {
                    ["action_id"] = SaveLoad.Str(entry, "action_id"),
                    ["faction_id"] = SaveLoad.Str(entry, "faction_id"),
                    ["skill_id"] = SaveLoad.Str(entry, "skill_id"),
                };
            }
        }
        var prepared = new Dictionary<string, Dictionary<string, object?>>();
        if (payload.TryGetValue("prepared_bonuses", out var prepObj) && prepObj is Dictionary<string, object?> prepDict)
        {
            foreach (var pair in prepDict)
            {
                var entry = pair.Value as Dictionary<string, object?> ?? [];
                prepared[pair.Key] = new Dictionary<string, object?>
                {
                    ["skill_id"] = SaveLoad.Str(entry, "skill_id"),
                    ["bonus"] = SaveLoad.Int(entry, "bonus"),
                    ["expires_cycle"] = SaveLoad.Int(entry, "expires_cycle"),
                };
            }
        }
        var damaged = new Dictionary<string, List<string>>();
        if (payload.TryGetValue("damaged_gear", out var dmgObj) && dmgObj is Dictionary<string, object?> dmgDict)
        {
            foreach (var pair in dmgDict)
                damaged[pair.Key] = SaveLoad.StrList(new Dictionary<string, object?> { ["items"] = pair.Value }, "items");
        }
        var leads = new List<Dictionary<string, object?>>();
        if (payload.TryGetValue("leads", out var leadsObj) && leadsObj is List<object?> leadList)
        {
            foreach (var lead in leadList)
            {
                if (lead is Dictionary<string, object?> dict) leads.Add(new Dictionary<string, object?>(dict));
                else if (lead is not null) leads.Add(new Dictionary<string, object?> { ["id"] = Convert.ToString(lead) });
            }
        }
        var hub = new CampaignHubState
        {
            CampaignId = string.IsNullOrEmpty(SaveLoad.Str(payload, "campaign_id")) ? "campaign" : SaveLoad.Str(payload, "campaign_id"),
            Cycle = SaveLoad.Int(payload, "cycle", 0),
            Seed = payload.ContainsKey("seed") ? SaveLoad.Int(payload, "seed", 0) : 1,
            Influence = payload.ContainsKey("influence") ? SaveLoad.Int(payload, "influence", defaults.GetProperty("influence").GetInt32()) : defaults.GetProperty("influence").GetInt32(),
            Subtlety = payload.ContainsKey("subtlety") ? SaveLoad.Int(payload, "subtlety", defaults.GetProperty("subtlety").GetInt32()) : defaults.GetProperty("subtlety").GetInt32(),
            Heat = payload.ContainsKey("heat") ? SaveLoad.Int(payload, "heat", defaults.GetProperty("heat").GetInt32()) : defaults.GetProperty("heat").GetInt32(),
            SafehouseTier = string.IsNullOrEmpty(SaveLoad.Str(payload, "safehouse_tier")) ? defaults.GetProperty("starting_tier").GetString()! : SaveLoad.Str(payload, "safehouse_tier"),
            Upgrades = SaveLoad.StrList(payload, "upgrades"),
            FactionStanding = standing,
            Assignments = assignments,
            Leads = leads,
            PreparedBonuses = prepared,
            DamagedGear = damaged,
            Party = new CellParty
            {
                Members = members,
                SharedStash = SaveLoad.StrList(payload, "stash"),
                Notes = SaveLoad.Str(payload, "notes"),
                LeaderId = members.Count > 0 ? members[0].Id : null,
            },
            UpkeepUnpaid = SaveLoad.Bool(payload, "upkeep_unpaid", false),
        };
        Downtime.TierById(catalog, hub.SafehouseTier);
        return hub;
    }
}

public static class Downtime
{
    static readonly string[] RequiredTierIds = ["cellar_bolt_hole", "dockside_loft", "parish_crypt", "sanctified_manor"];
    static readonly string[] RequiredUpgradeIds = ["apothecary_bench", "warded_hearth", "cipher_desk", "armoury_locker", "watch_post", "whisper_relay"];
    static readonly string[] RequiredActionIds = ["recuperate", "purge_taint", "steady_mind", "lay_low", "drill_and_study", "field_maintenance", "cultivate_contacts", "gather_rumors"];
    static readonly string[] RequiredFactionIds = ["lanternate_curia", "dock_guilds", "cinder_parishes", "ash_brokers", "hollow_watchers"];
    static readonly string[] RequiredReputationTiers = ["hunted", "hostile", "cold", "wary", "open", "tolerated", "trusted", "sworn_ally"];

    public static string DefaultDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "downtime.json");
            if (File.Exists(candidate))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/downtime.json from " + AppContext.BaseDirectory);
    }

    static void Require(bool condition, string code, string message)
    {
        if (!condition) throw new DowntimeException(code, message);
    }

    static int AsInt(JsonElement value, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _), code, message);
        return value.GetInt32();
    }

    static string AsStr(JsonElement value, string code, string message)
    {
        Require(value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()), code, message);
        return value.GetString()!;
    }

    static int Clamp(int value, int lo, int hi) => Math.Max(lo, Math.Min(hi, value));

    public static DowntimeCatalog LoadDowntime(string? path = null)
    {
        var target = path ?? Path.Combine(DefaultDataDir(), "downtime.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(target));
        return ValidateDowntime(doc.RootElement.Clone());
    }

    public static DowntimeCatalog LoadDowntimeFromDirectory(string dataDir) =>
        LoadDowntime(Path.Combine(dataDir, "downtime.json"));

    internal static DowntimeCatalog ResolveCatalog(DowntimeCatalog? data, string? dataDir = null)
    {
        if (data is not null) return data;
        if (!string.IsNullOrWhiteSpace(dataDir)) return LoadDowntimeFromDirectory(dataDir);
        return LoadDowntime();
    }

    static GameData ResolveRules(GameData? data, string? dataDir = null)
    {
        if (data is not null) return data;
        if (!string.IsNullOrWhiteSpace(dataDir)) return GameData.LoadFromDirectory(dataDir);
        return GameData.LoadFromDirectory(DefaultDataDir());
    }

    public static DowntimeCatalog ValidateDowntime(JsonElement payload)
    {
        Require(payload.ValueKind == JsonValueKind.Object, "invalid_payload", "downtime.json must be an object");
        Require(payload.TryGetProperty("cycle_days", out var cycleDays), "invalid_cycle", "cycle_days must be an integer");
        Require(AsInt(cycleDays, "invalid_cycle", "cycle_days must be an integer") > 0, "invalid_cycle", "cycle_days must be positive");

        Require(payload.TryGetProperty("lcg", out var lcg) && lcg.ValueKind == JsonValueKind.Object, "invalid_lcg", "lcg constants are required");
        foreach (var key in new[] { "multiplier", "increment", "modulus_mask", "cycle_mix", "fnv_offset", "fnv_prime" })
        {
            Require(lcg.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number, "invalid_lcg", $"lcg.{key} must be an integer");
        }

        Require(payload.TryGetProperty("hub_defaults", out var defaults) && defaults.ValueKind == JsonValueKind.Object,
            "invalid_defaults", "hub_defaults are required");
        Require(defaults.TryGetProperty("starting_tier", out var startingTier), "invalid_defaults", "starting_tier is required");
        AsStr(startingTier, "invalid_defaults", "starting_tier is required");
        foreach (var key in new[] { "influence", "influence_min", "influence_max", "subtlety", "subtlety_min", "subtlety_max", "heat", "heat_min", "heat_max", "passive_heat_decay", "unpaid_upkeep_heat" })
        {
            Require(defaults.TryGetProperty(key, out var value), "invalid_defaults", $"hub_defaults.{key} must be an integer");
            AsInt(value, "invalid_defaults", $"hub_defaults.{key} must be an integer");
        }
        Require(defaults.TryGetProperty("over_capacity_heal_half", out var half) && half.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "invalid_defaults", "over_capacity_heal_half must be a boolean");

        Require(payload.TryGetProperty("reputation", out var reputation) && reputation.ValueKind == JsonValueKind.Object,
            "invalid_reputation", "reputation is required");
        var repMin = AsInt(reputation.GetProperty("min"), "invalid_reputation", "reputation.min must be an integer");
        var repMax = AsInt(reputation.GetProperty("max"), "invalid_reputation", "reputation.max must be an integer");
        AsInt(reputation.GetProperty("default"), "invalid_reputation", "reputation.default must be an integer");
        Require(repMin == -100 && repMax == 100, "invalid_reputation", "reputation must span -100..100");
        Require(reputation.TryGetProperty("tiers", out var repTiers) && repTiers.ValueKind == JsonValueKind.Array && repTiers.GetArrayLength() >= 6,
            "invalid_reputation", "reputation needs named tiers");
        var seenRep = new List<string>();
        var expectedNext = repMin;
        foreach (var tier in repTiers.EnumerateArray())
        {
            Require(tier.ValueKind == JsonValueKind.Object, "invalid_reputation", "reputation tiers must be objects");
            var tierId = AsStr(tier.GetProperty("id"), "invalid_reputation", "reputation tier id is required");
            AsStr(tier.GetProperty("label"), "invalid_reputation", $"{tierId}: label is required");
            var lo = AsInt(tier.GetProperty("min"), "invalid_reputation", $"{tierId}: min must be an integer");
            var hi = AsInt(tier.GetProperty("max"), "invalid_reputation", $"{tierId}: max must be an integer");
            Require(lo <= hi, "invalid_reputation", $"{tierId}: min must be <= max");
            Require(lo == expectedNext, "invalid_reputation", $"{tierId}: reputation bands must be contiguous");
            seenRep.Add(tierId);
            expectedNext = hi + 1;
        }
        Require(expectedNext == repMax + 1, "invalid_reputation", "reputation bands must cover -100..100");
        Require(seenRep.SequenceEqual(RequiredReputationTiers), "invalid_reputation", "reputation tiers must run from hunted to sworn_ally");

        Require(payload.TryGetProperty("factions", out var factions) && factions.ValueKind == JsonValueKind.Array && factions.GetArrayLength() >= 5,
            "invalid_factions", "five factions are required");
        var factionIds = new List<string>();
        foreach (var faction in factions.EnumerateArray())
        {
            Require(faction.ValueKind == JsonValueKind.Object, "invalid_factions", "faction entries must be objects");
            var factionId = AsStr(faction.GetProperty("id"), "invalid_factions", "faction id is required");
            AsStr(faction.GetProperty("name"), "invalid_factions", $"{factionId}: name is required");
            AsStr(faction.GetProperty("description"), "invalid_factions", $"{factionId}: description is required");
            factionIds.Add(factionId);
        }
        Require(factionIds.Count == factionIds.Distinct().Count(), "duplicate_faction", "faction ids must be unique");
        foreach (var required in RequiredFactionIds)
            Require(factionIds.Contains(required), "invalid_factions", $"missing faction {required}");

        Require(payload.TryGetProperty("safehouse_tiers", out var houseTiers) && houseTiers.ValueKind == JsonValueKind.Array && houseTiers.GetArrayLength() >= 4,
            "invalid_tiers", "four safe-house tiers are required");
        var tierIds = new List<string>();
        var ranks = new List<int>();
        foreach (var tier in houseTiers.EnumerateArray())
        {
            Require(tier.ValueKind == JsonValueKind.Object, "invalid_tiers", "safe-house tiers must be objects");
            var tierId = AsStr(tier.GetProperty("id"), "invalid_tiers", "tier id is required");
            AsStr(tier.GetProperty("name"), "invalid_tiers", $"{tierId}: name is required");
            var rank = AsInt(tier.GetProperty("rank"), "invalid_tiers", $"{tierId}: rank must be an integer");
            var capacity = AsInt(tier.GetProperty("capacity"), "invalid_tiers", $"{tierId}: capacity must be an integer");
            var upkeep = AsInt(tier.GetProperty("upkeep_influence"), "invalid_tiers", $"{tierId}: upkeep_influence must be an integer");
            var cost = AsInt(tier.GetProperty("upgrade_cost"), "invalid_tiers", $"{tierId}: upgrade_cost must be an integer");
            var slots = AsInt(tier.GetProperty("upgrade_slots"), "invalid_tiers", $"{tierId}: upgrade_slots must be an integer");
            Require(rank > 0 && capacity > 0 && upkeep >= 0 && cost >= 0 && slots >= 0, "invalid_tiers", $"{tierId}: rank/capacity/upkeep/cost/slots out of range");
            Require(tier.TryGetProperty("bonuses", out var bonuses) && bonuses.ValueKind == JsonValueKind.Object, "invalid_tiers", $"{tierId}: bonuses must be an integer map");
            foreach (var bonus in bonuses.EnumerateObject())
                AsInt(bonus.Value, "invalid_tiers", $"{tierId}: bonuses must be an integer map: {bonus.Name} must be an integer");
            AsStr(tier.GetProperty("description"), "invalid_tiers", $"{tierId}: description is required");
            tierIds.Add(tierId);
            ranks.Add(rank);
        }
        Require(tierIds.Count == tierIds.Distinct().Count(), "duplicate_tier", "safe-house tier ids must be unique");
        Require(ranks.OrderBy(v => v).SequenceEqual(Enumerable.Range(1, ranks.Count)), "invalid_tiers", "tier ranks must be 1..n");
        foreach (var required in RequiredTierIds)
            Require(tierIds.Contains(required), "invalid_tiers", $"missing safe-house tier {required}");
        Require(tierIds.Contains(startingTier.GetString()!), "invalid_defaults", "starting_tier must name a safe-house tier");

        Require(payload.TryGetProperty("upgrades", out var upgrades) && upgrades.ValueKind == JsonValueKind.Array && upgrades.GetArrayLength() >= 6,
            "invalid_upgrades", "six upgrades are required");
        var upgradeIds = new List<string>();
        foreach (var upgrade in upgrades.EnumerateArray())
        {
            Require(upgrade.ValueKind == JsonValueKind.Object, "invalid_upgrades", "upgrade entries must be objects");
            var upgradeId = AsStr(upgrade.GetProperty("id"), "invalid_upgrades", "upgrade id is required");
            AsStr(upgrade.GetProperty("name"), "invalid_upgrades", $"{upgradeId}: name is required");
            var minTier = AsStr(upgrade.GetProperty("min_tier"), "invalid_upgrades", $"{upgradeId}: min_tier is required");
            Require(tierIds.Contains(minTier), "invalid_upgrades", $"{upgradeId}: unknown min_tier '{minTier}'");
            var cost = AsInt(upgrade.GetProperty("influence_cost"), "invalid_upgrades", $"{upgradeId}: influence_cost must be an integer");
            Require(cost >= 0, "invalid_upgrades", $"{upgradeId}: influence_cost must be >= 0");
            var upkeep = AsInt(upgrade.GetProperty("upkeep_influence"), "invalid_upgrades", $"{upgradeId}: upkeep_influence must be an integer");
            Require(upkeep >= 0, "invalid_upgrades", $"{upgradeId}: upkeep_influence must be >= 0");
            Require(upgrade.TryGetProperty("bonuses", out var bonuses) && bonuses.ValueKind == JsonValueKind.Object, "invalid_upgrades", $"{upgradeId}: bonuses must be an integer map");
            AsStr(upgrade.GetProperty("description"), "invalid_upgrades", $"{upgradeId}: description is required");
            upgradeIds.Add(upgradeId);
        }
        Require(upgradeIds.Count == upgradeIds.Distinct().Count(), "duplicate_upgrade", "upgrade ids must be unique");
        foreach (var required in RequiredUpgradeIds)
            Require(upgradeIds.Contains(required), "invalid_upgrades", $"missing upgrade {required}");

        Require(payload.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array && actions.GetArrayLength() >= 8,
            "invalid_actions", "eight downtime actions are required");
        var actionIds = new List<string>();
        foreach (var action in actions.EnumerateArray())
        {
            Require(action.ValueKind == JsonValueKind.Object, "invalid_actions", "action entries must be objects");
            var actionId = AsStr(action.GetProperty("id"), "invalid_actions", "action id is required");
            AsStr(action.GetProperty("name"), "invalid_actions", $"{actionId}: name is required");
            AsStr(action.GetProperty("characteristic"), "invalid_actions", $"{actionId}: characteristic is required");
            AsStr(action.GetProperty("skill_id"), "invalid_actions", $"{actionId}: skill_id is required");
            Require(action.TryGetProperty("requires_test", out var requires) && requires.ValueKind is JsonValueKind.True or JsonValueKind.False,
                "invalid_actions", $"{actionId}: requires_test must be a boolean");
            AsStr(action.GetProperty("description"), "invalid_actions", $"{actionId}: description is required");
            actionIds.Add(actionId);
        }
        Require(actionIds.Count == actionIds.Distinct().Count(), "duplicate_action", "action ids must be unique");
        foreach (var required in RequiredActionIds)
            Require(actionIds.Contains(required), "invalid_actions", $"missing action {required}");

        Require(payload.TryGetProperty("consumable_restock", out var restock) && restock.ValueKind == JsonValueKind.Array && restock.GetArrayLength() > 0,
            "invalid_restock", "consumable_restock must be a non-empty list");
        foreach (var item in restock.EnumerateArray())
            AsStr(item, "invalid_restock", "consumable_restock ids must be strings");

        Require(payload.TryGetProperty("rumors", out var rumors) && rumors.ValueKind == JsonValueKind.Array && rumors.GetArrayLength() > 0,
            "invalid_rumors", "rumors must be a non-empty list");
        var rumorIds = new List<string>();
        foreach (var rumor in rumors.EnumerateArray())
        {
            Require(rumor.ValueKind == JsonValueKind.Object, "invalid_rumors", "rumor entries must be objects");
            var rumorId = AsStr(rumor.GetProperty("id"), "invalid_rumors", "rumor id is required");
            AsStr(rumor.GetProperty("title"), "invalid_rumors", $"{rumorId}: title is required");
            AsStr(rumor.GetProperty("hook"), "invalid_rumors", $"{rumorId}: hook is required");
            AsStr(rumor.GetProperty("threat_hint"), "invalid_rumors", $"{rumorId}: threat_hint is required");
            var factionId = AsStr(rumor.GetProperty("faction_id"), "invalid_rumors", $"{rumorId}: faction_id is required");
            Require(factionIds.Contains(factionId), "invalid_rumors", $"{rumorId}: unknown faction '{factionId}'");
            var risk = AsInt(rumor.GetProperty("subtlety_risk"), "invalid_rumors", $"{rumorId}: subtlety_risk must be an integer");
            Require(risk >= 0, "invalid_rumors", $"{rumorId}: subtlety_risk must be >= 0");
            rumorIds.Add(rumorId);
        }
        Require(rumorIds.Count == rumorIds.Distinct().Count(), "duplicate_rumor", "rumor ids must be unique");
        return new DowntimeCatalog(payload);
    }

    public static uint Fnv1a32(string text, DowntimeCatalog? data = null, string? dataDir = null)
    {
        _ = ResolveCatalog(data, dataDir);
        return Lcg.Fnv1a32(text);
    }

    public static uint LcgNext(uint state, DowntimeCatalog? data = null, string? dataDir = null)
    {
        _ = ResolveCatalog(data, dataDir);
        return Lcg.LcgNext(state);
    }

    public static int LcgNext(int state, DowntimeCatalog? data = null) => (int)LcgNext((uint)state, data);

    static uint CycleSeed(CampaignHubState hub, DowntimeCatalog catalog)
    {
        var lcg = catalog.Root.GetProperty("lcg");
        var mask = (uint)lcg.GetProperty("modulus_mask").GetInt64();
        var mixed = ((uint)hub.Seed & mask) ^ Fnv1a32(hub.CampaignId, catalog);
        mixed ^= (((uint)hub.Cycle & mask) * (uint)lcg.GetProperty("cycle_mix").GetInt64()) & mask;
        return mixed & mask;
    }

    public static JsonElement TierById(DowntimeCatalog catalog, string tierId)
    {
        foreach (var tier in catalog.Root.GetProperty("safehouse_tiers").EnumerateArray())
            if (tier.GetProperty("id").GetString() == tierId) return tier;
        throw new DowntimeException("unknown_tier", $"unknown safe-house tier '{tierId}'");
    }

    static JsonElement UpgradeById(DowntimeCatalog catalog, string upgradeId)
    {
        foreach (var upgrade in catalog.Root.GetProperty("upgrades").EnumerateArray())
            if (upgrade.GetProperty("id").GetString() == upgradeId) return upgrade;
        throw new DowntimeException("unknown_upgrade", $"unknown upgrade '{upgradeId}'");
    }

    static JsonElement ActionById(DowntimeCatalog catalog, string actionId)
    {
        foreach (var action in catalog.Root.GetProperty("actions").EnumerateArray())
            if (action.GetProperty("id").GetString() == actionId) return action;
        throw new DowntimeException("unknown_action", $"unknown downtime action '{actionId}'");
    }

    public static List<string> FactionIds(DowntimeCatalog catalog) =>
        catalog.Root.GetProperty("factions").EnumerateArray().Select(f => f.GetProperty("id").GetString()!).ToList();

    public static Dictionary<string, object?> GetFactionTier(int standing, DowntimeCatalog? data = null, string? dataDir = null)
    {
        var catalog = ResolveCatalog(data, dataDir);
        var reputation = catalog.Root.GetProperty("reputation");
        var score = Clamp(standing, reputation.GetProperty("min").GetInt32(), reputation.GetProperty("max").GetInt32());
        foreach (var tier in reputation.GetProperty("tiers").EnumerateArray())
        {
            var lo = tier.GetProperty("min").GetInt32();
            var hi = tier.GetProperty("max").GetInt32();
            if (lo <= score && score <= hi)
            {
                return new Dictionary<string, object?>
                {
                    ["id"] = tier.GetProperty("id").GetString(),
                    ["label"] = tier.GetProperty("label").GetString(),
                    ["min"] = lo,
                    ["max"] = hi,
                    ["standing"] = score,
                };
            }
        }
        throw new DowntimeException("invalid_reputation", $"no tier covers standing {score}");
    }

    public static Dictionary<string, object?> MemberRecord(object member)
    {
        Dictionary<string, object?> payload;
        if (member is PartyMember partyMember)
        {
            payload = partyMember.ToDict();
        }
        else if (member is Dictionary<string, object?> dict)
        {
            payload = dict;
        }
        else
        {
            throw new DowntimeException("invalid_member", "member must be a dict or PartyMember");
        }
        Dictionary<string, object?> snapshotPayload;
        if (payload.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> snapDict)
            snapshotPayload = snapDict;
        else if (payload.TryGetValue("character", out var character) && character is Dictionary<string, object?> charDict)
            snapshotPayload = charDict;
        else if (payload.ContainsKey("homeworld_id"))
            snapshotPayload = payload;
        else
            snapshotPayload = [];
        var snapshot = MemberSnapshot.FromDict(snapshotPayload);
        var name = SaveLoad.Str(payload, "name");
        if (string.IsNullOrEmpty(name)) name = snapshot.Name;
        if (string.IsNullOrEmpty(snapshot.Name)) snapshot.Name = name;
        var memberId = SaveLoad.Str(payload, "id");
        Require(!string.IsNullOrEmpty(memberId) || member is PartyMember, "invalid_member", "member id is required");
        if (string.IsNullOrEmpty(memberId) && member is PartyMember named) memberId = named.Id;
        Require(!string.IsNullOrEmpty(memberId), "invalid_member", "member id is required");
        return new Dictionary<string, object?>
        {
            ["id"] = memberId,
            ["name"] = name,
            ["role"] = string.IsNullOrEmpty(SaveLoad.Str(payload, "role")) ? "acolyte" : SaveLoad.Str(payload, "role"),
            ["formation_slot"] = string.IsNullOrEmpty(SaveLoad.Str(payload, "formation_slot")) ? "mid" : SaveLoad.Str(payload, "formation_slot"),
            ["active"] = !payload.ContainsKey("active") || SaveLoad.Bool(payload, "active", true),
            ["snapshot"] = snapshot.ToDict(),
        };
    }

    static MemberSnapshot SnapshotOf(Dictionary<string, object?> member) =>
        MemberSnapshot.FromDict(member.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> dict ? dict : []);

    static void WriteSnapshot(Dictionary<string, object?> member, MemberSnapshot snapshot)
    {
        member["snapshot"] = snapshot.ToDict();
        if (string.IsNullOrEmpty(SaveLoad.Str(member, "name"))) member["name"] = snapshot.Name;
    }

    public static CampaignHubState CreateHub(object? party = null, IDictionary<string, object?>? investigationState = null,
        string campaignId = "campaign", int seed = 1, int? influence = null, DowntimeCatalog? data = null,
        IDictionary<string, List<string>>? damagedGear = null, string notes = "", string? dataDir = null)
    {
        var catalog = ResolveCatalog(data, dataDir);
        var defaults = catalog.Root.GetProperty("hub_defaults");
        var investigation = SaveLoad.DefaultInvestigationState();
        if (investigationState is not null)
            foreach (var pair in investigationState) investigation[pair.Key] = pair.Value;
        CellParty cell;
        if (party is CellParty existing)
        {
            cell = existing;
        }
        else if (party is Dictionary<string, object?> partyDict)
        {
            cell = CellParty.FromDict(partyDict);
        }
        else
        {
            cell = Party.NewParty();
            if (party is IEnumerable<object?> list)
            {
                foreach (var entry in list)
                    cell.Members.Add(PartyMember.FromDict(MemberRecord(entry!)));
                if (cell.Members.Count > 0)
                    cell.LeaderId = cell.Members[0].Id;
            }
        }
        if (!string.IsNullOrEmpty(notes))
            cell.Notes = notes;
        var cellInfluence = influence ?? defaults.GetProperty("influence").GetInt32();
        if (influence is null && cell.Members.Count > 0)
            cellInfluence = cell.Members[0].Snapshot.Influence;
        var standing = FactionIds(catalog).ToDictionary(id => id, _ => catalog.Root.GetProperty("reputation").GetProperty("default").GetInt32());
        var hub = new CampaignHubState
        {
            CampaignId = string.IsNullOrEmpty(campaignId) ? "campaign" : campaignId,
            Cycle = 0,
            Seed = seed,
            Influence = Clamp(cellInfluence, defaults.GetProperty("influence_min").GetInt32(), defaults.GetProperty("influence_max").GetInt32()),
            Subtlety = Clamp(SaveLoad.Int(investigation, "subtlety", defaults.GetProperty("subtlety").GetInt32()), defaults.GetProperty("subtlety_min").GetInt32(), defaults.GetProperty("subtlety_max").GetInt32()),
            Heat = Clamp(SaveLoad.Int(investigation, "heat", defaults.GetProperty("heat").GetInt32()), defaults.GetProperty("heat_min").GetInt32(), defaults.GetProperty("heat_max").GetInt32()),
            SafehouseTier = defaults.GetProperty("starting_tier").GetString()!,
            FactionStanding = standing,
            Party = cell,
            DamagedGear = damagedGear?.ToDictionary(p => p.Key, p => p.Value.ToList()) ?? [],
        };
        return hub;
    }

    public static CampaignHubState HubFromSave(object save, int seed = 1, DowntimeCatalog? data = null, CampaignHubState? existingHub = null, string? dataDir = null)
    {
        var loaded = SaveLoad.DeserializeSave(save);
        var party = (CellParty)loaded["party"]!;
        var payload = (Dictionary<string, object?>)loaded["payload"]!;
        var investigation = payload["investigation_state"] as Dictionary<string, object?> ?? SaveLoad.DefaultInvestigationState();
        if (existingHub is null)
        {
            return CreateHub(party, investigation, SaveLoad.Str(loaded, "campaign_id", "campaign"), seed, data: data, dataDir: dataDir);
        }
        existingHub.AttachParty(party);
        var defaults = ResolveCatalog(data, dataDir).Root.GetProperty("hub_defaults");
        existingHub.Subtlety = Clamp(SaveLoad.Int(investigation, "subtlety", existingHub.Subtlety), defaults.GetProperty("subtlety_min").GetInt32(), defaults.GetProperty("subtlety_max").GetInt32());
        existingHub.Heat = Clamp(SaveLoad.Int(investigation, "heat", existingHub.Heat), defaults.GetProperty("heat_min").GetInt32(), defaults.GetProperty("heat_max").GetInt32());
        existingHub.CampaignId = SaveLoad.Str(loaded, "campaign_id", existingHub.CampaignId);
        return existingHub;
    }

    public static Dictionary<string, object?> InvestigationPatch(CampaignHubState hub) =>
        new() { ["subtlety"] = hub.Subtlety, ["heat"] = hub.Heat };

    public static Dictionary<string, object?> SerializeHub(CampaignHubState hub) => hub.ToDict();

    public static CampaignHubState DeserializeHub(object payload, DowntimeCatalog? data = null, string? dataDir = null)
    {
        if (payload is string text)
            payload = SaveLoad.ParseObject(text);
        if (payload is Dictionary<string, object?> dict)
            return CampaignHubState.FromDict(dict, data, dataDir);
        throw new DowntimeException("invalid_payload", "hub payload must be an object");
    }

    static void SpendInfluence(CampaignHubState hub, int amount, JsonElement defaults)
    {
        Require(amount >= 0, "invalid_influence", "cannot spend a negative Influence amount");
        Require(hub.Influence >= amount, "insufficient_influence", "not enough Influence");
        hub.Influence = Clamp(hub.Influence - amount, defaults.GetProperty("influence_min").GetInt32(), defaults.GetProperty("influence_max").GetInt32());
    }

    public static Dictionary<string, object?> UpgradeSafehouse(CampaignHubState hub, string targetTierId, DowntimeCatalog? data = null, string? dataDir = null)
    {
        var catalog = ResolveCatalog(data, dataDir);
        var current = TierById(catalog, hub.SafehouseTier);
        var target = TierById(catalog, targetTierId);
        Require(target.GetProperty("rank").GetInt32() == current.GetProperty("rank").GetInt32() + 1, "invalid_upgrade_path",
            "safe house may advance only to the next tier");
        SpendInfluence(hub, target.GetProperty("upgrade_cost").GetInt32(), catalog.Root.GetProperty("hub_defaults"));
        hub.SafehouseTier = target.GetProperty("id").GetString()!;
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["safehouse_tier"] = hub.SafehouseTier,
            ["influence"] = hub.Influence,
            ["capacity"] = target.GetProperty("capacity").GetInt32(),
            ["upgrade_slots"] = target.GetProperty("upgrade_slots").GetInt32(),
        };
    }

    public static Dictionary<string, object?> InstallUpgrade(CampaignHubState hub, string upgradeId, DowntimeCatalog? data = null, string? dataDir = null)
    {
        var catalog = ResolveCatalog(data, dataDir);
        var upgrade = UpgradeById(catalog, upgradeId);
        Require(!hub.Upgrades.Contains(upgradeId), "duplicate_upgrade", $"{upgradeId} is already installed");
        var current = TierById(catalog, hub.SafehouseTier);
        var needed = TierById(catalog, upgrade.GetProperty("min_tier").GetString()!);
        Require(current.GetProperty("rank").GetInt32() >= needed.GetProperty("rank").GetInt32(), "tier_too_low",
            $"{upgradeId} requires {upgrade.GetProperty("min_tier").GetString()}");
        Require(hub.Upgrades.Count < current.GetProperty("upgrade_slots").GetInt32(), "slots_full", "no free upgrade slots");
        SpendInfluence(hub, upgrade.GetProperty("influence_cost").GetInt32(), catalog.Root.GetProperty("hub_defaults"));
        hub.Upgrades.Add(upgradeId);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["upgrade_id"] = upgradeId,
            ["upgrades"] = hub.Upgrades.Cast<object?>().ToList(),
            ["influence"] = hub.Influence,
        };
    }

    public static Dictionary<string, object?> AssignDowntimeAction(CampaignHubState hub, string memberId, string actionId,
        string? factionId = null, string? skillId = null, DowntimeCatalog? data = null, string? dataDir = null)
    {
        var catalog = ResolveCatalog(data, dataDir);
        var member = hub.MemberById(memberId) ?? throw new DowntimeException("unknown_member", $"no hub member {memberId}");
        var action = ActionById(catalog, actionId);
        var snapshot = SnapshotOf(member);
        Require(!snapshot.Dead, "member_dead", $"{memberId} cannot take downtime actions");
        var chosenFaction = factionId ?? "";
        var chosenSkill = skillId ?? "";
        if (action.TryGetProperty("requires_faction", out var requiresFaction) && requiresFaction.ValueKind == JsonValueKind.True)
            Require(FactionIds(catalog).Contains(chosenFaction), "invalid_faction", $"{actionId} requires a known faction_id");
        if (actionId == "drill_and_study" && string.IsNullOrEmpty(chosenSkill))
            chosenSkill = action.TryGetProperty("default_skill_id", out var def) ? def.GetString()! : action.GetProperty("skill_id").GetString()!;
        hub.Assignments[memberId] = new Dictionary<string, string>
        {
            ["action_id"] = actionId,
            ["faction_id"] = chosenFaction,
            ["skill_id"] = chosenSkill,
        };
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["member_id"] = memberId,
            ["assignment"] = hub.Assignments[memberId].ToDictionary(p => p.Key, p => (object?)p.Value),
        };
    }

    public static Dictionary<string, object?> AdjustFactionStanding(CampaignHubState hub, string factionId, int delta, DowntimeCatalog? data = null, string? dataDir = null)
    {
        var catalog = ResolveCatalog(data, dataDir);
        Require(FactionIds(catalog).Contains(factionId), "invalid_faction", $"unknown faction '{factionId}'");
        var reputation = catalog.Root.GetProperty("reputation");
        var before = hub.FactionStanding.GetValueOrDefault(factionId, reputation.GetProperty("default").GetInt32());
        var after = Clamp(before + delta, reputation.GetProperty("min").GetInt32(), reputation.GetProperty("max").GetInt32());
        hub.FactionStanding[factionId] = after;
        var tier = GetFactionTier(after, catalog);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["faction_id"] = factionId,
            ["before"] = before,
            ["standing"] = after,
            ["delta"] = after - before,
            ["tier"] = tier["id"],
            ["tier_label"] = tier["label"],
        };
    }

    static Dictionary<string, int> PaidBonuses(CampaignHubState hub, DowntimeCatalog catalog)
    {
        var totals = new Dictionary<string, int>
        {
            ["recuperate_heal"] = 0, ["fatigue_clear"] = 0, ["taint_reduce"] = 0, ["fracture_reduce"] = 0,
            ["heat_decay"] = 0, ["subtlety_recover"] = 0, ["test_modifier"] = 0, ["recuperate_test"] = 0,
            ["taint_test"] = 0, ["fracture_test"] = 0, ["study_test"] = 0, ["rumor_test"] = 0, ["study_xp"] = 0,
            ["prepared_bonus"] = 0, ["maintenance_test"] = 0, ["restock_count"] = 0, ["repair_count"] = 0,
            ["lay_low_subtlety"] = 0, ["lay_low_test"] = 0, ["contact_test"] = 0, ["influence_gain"] = 0, ["standing_gain"] = 0,
        };
        if (hub.UpkeepUnpaid) return totals;
        void AddBonuses(JsonElement bonuses)
        {
            foreach (var bonus in bonuses.EnumerateObject())
                totals[bonus.Name] = totals.GetValueOrDefault(bonus.Name) + bonus.Value.GetInt32();
        }
        AddBonuses(TierById(catalog, hub.SafehouseTier).GetProperty("bonuses"));
        foreach (var upgradeId in hub.Upgrades)
            AddBonuses(UpgradeById(catalog, upgradeId).GetProperty("bonuses"));
        return totals;
    }

    static List<Dictionary<string, object?>> LivingActive(CampaignHubState hub)
    {
        var living = new List<Dictionary<string, object?>>();
        foreach (var member in hub.ListMembers())
        {
            var snapshot = SnapshotOf(member);
            if (SaveLoad.Bool(member, "active", true) && !snapshot.Dead) living.Add(member);
        }
        return living;
    }

    static int CharValue(MemberSnapshot snapshot, string cid) =>
        snapshot.Characteristics.GetValueOrDefault(cid, 30);

    static int SkillValue(MemberSnapshot snapshot, string skillId) =>
        snapshot.Skills.GetValueOrDefault(skillId, 0);

    static int RollD100(IRng rng) => rng.RandInt(0, 9) * 10 + rng.RandInt(1, 10);

    static Dictionary<string, object?> ResolveMemberTest(IRng rng, MemberSnapshot snapshot, string characteristic, string skillId, int modifier)
    {
        var target = CharValue(snapshot, characteristic) + SkillValue(snapshot, skillId) + modifier;
        var roll = RollD100(rng);
        var result = Dice.ResolveTest(roll, target);
        return new Dictionary<string, object?>
        {
            ["roll"] = result.Roll,
            ["target"] = result.Target,
            ["success"] = result.Success,
            ["critical_success"] = result.CriticalSuccess,
            ["critical_failure"] = result.CriticalFailure,
            ["degrees_of_success"] = result.DegreesOfSuccess,
            ["degrees_of_failure"] = result.DegreesOfFailure,
            ["dramatic_success"] = result.DramaticSuccess,
            ["dramatic_failure"] = result.DramaticFailure,
        };
    }

    static int AddInfluence(CampaignHubState hub, MemberSnapshot snapshot, int amount, JsonElement defaults)
    {
        if (amount == 0) return 0;
        hub.Influence = Clamp(hub.Influence + amount, defaults.GetProperty("influence_min").GetInt32(), defaults.GetProperty("influence_max").GetInt32());
        snapshot.Influence = Clamp(snapshot.Influence + amount, defaults.GetProperty("influence_min").GetInt32(), defaults.GetProperty("influence_max").GetInt32());
        return amount;
    }

    static JsonElement PickRumor(LcgRng rng, DowntimeCatalog catalog)
    {
        var rumors = catalog.Root.GetProperty("rumors").EnumerateArray()
            .OrderBy(r => r.GetProperty("id").GetString(), StringComparer.Ordinal).ToList();
        rng.State = LcgNext(rng.State, catalog);
        return rumors[Lcg.RangeInclusive(rng.State, 0, rumors.Count - 1)];
    }

    static int IntProp(JsonElement obj, string name, int fallback = 0) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : fallback;

    static bool BoolProp(JsonElement obj, string name, bool fallback = false) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;

    public static Dictionary<string, object?> ResolveDowntimeCycle(CampaignHubState hub, DowntimeCatalog? data = null, string? dataDir = null)
    {
        var catalog = ResolveCatalog(data, dataDir);
        var defaults = catalog.Root.GetProperty("hub_defaults");
        var living = LivingActive(hub);
        foreach (var member in living)
        {
            var memberId = SaveLoad.Str(member, "id");
            Require(hub.Assignments.ContainsKey(memberId), "missing_assignment", $"{memberId} has no downtime assignment");
            ActionById(catalog, hub.Assignments[memberId]["action_id"]);
        }

        var tier = TierById(catalog, hub.SafehouseTier);
        var upkeep = tier.GetProperty("upkeep_influence").GetInt32();
        foreach (var upgradeId in hub.Upgrades)
            upkeep += UpgradeById(catalog, upgradeId).GetProperty("upkeep_influence").GetInt32();
        var unpaid = hub.Influence < upkeep;
        var paid = 0;
        if (unpaid)
        {
            hub.UpkeepUnpaid = true;
            hub.Heat = Clamp(hub.Heat + defaults.GetProperty("unpaid_upkeep_heat").GetInt32(), defaults.GetProperty("heat_min").GetInt32(), defaults.GetProperty("heat_max").GetInt32());
        }
        else
        {
            hub.UpkeepUnpaid = false;
            paid = upkeep;
            hub.Influence = Clamp(hub.Influence - upkeep, defaults.GetProperty("influence_min").GetInt32(), defaults.GetProperty("influence_max").GetInt32());
        }

        var bonuses = PaidBonuses(hub, catalog);
        var heatDecay = defaults.GetProperty("passive_heat_decay").GetInt32() + bonuses.GetValueOrDefault("heat_decay");
        var heatBefore = hub.Heat;
        hub.Heat = Clamp(hub.Heat - heatDecay, defaults.GetProperty("heat_min").GetInt32(), defaults.GetProperty("heat_max").GetInt32());
        var subtletyBefore = hub.Subtlety;
        if (bonuses.GetValueOrDefault("subtlety_recover") != 0)
            hub.Subtlety = Clamp(hub.Subtlety + bonuses["subtlety_recover"], defaults.GetProperty("subtlety_min").GetInt32(), defaults.GetProperty("subtlety_max").GetInt32());

        var rng = new LcgRng((int)CycleSeed(hub, catalog), catalog);
        var afflictionSeed = CycleSeed(hub, catalog) ^ Fnv1a32($"{hub.CampaignId}:{hub.Cycle}:affliction", catalog);
        var afflictionRng = new LcgRng((int)afflictionSeed, catalog);
        var rules = ResolveRules(null, dataDir);
        var overCapacity = living.Count > tier.GetProperty("capacity").GetInt32();
        var layLowSuccesses = 0;
        var memberResults = new List<object?>();
        var generatedLeads = new List<object?>();

        var roster = hub.ListMembers().ToList();
        foreach (var member in roster)
        {
            var snapshot = SnapshotOf(member);
            var memberId = SaveLoad.Str(member, "id");
            if (snapshot.Dead || !SaveLoad.Bool(member, "active", true))
            {
                memberResults.Add(new Dictionary<string, object?>
                {
                    ["member_id"] = memberId,
                    ["skipped"] = true,
                    ["reason"] = snapshot.Dead ? "dead" : "inactive",
                });
                continue;
            }
            var assignment = hub.Assignments[memberId];
            var action = ActionById(catalog, assignment["action_id"]);
            var skillId = string.IsNullOrEmpty(assignment.GetValueOrDefault("skill_id")) ? action.GetProperty("skill_id").GetString()! : assignment["skill_id"];
            if (action.GetProperty("id").GetString() == "drill_and_study" && !string.IsNullOrEmpty(assignment.GetValueOrDefault("skill_id")))
                skillId = assignment["skill_id"];
            var modifier = bonuses.GetValueOrDefault("test_modifier");
            modifier += action.GetProperty("id").GetString() switch
            {
                "recuperate" => bonuses.GetValueOrDefault("recuperate_test"),
                "purge_taint" => bonuses.GetValueOrDefault("taint_test"),
                "steady_mind" => bonuses.GetValueOrDefault("fracture_test"),
                "lay_low" => bonuses.GetValueOrDefault("lay_low_test"),
                "drill_and_study" => bonuses.GetValueOrDefault("study_test"),
                "field_maintenance" => bonuses.GetValueOrDefault("maintenance_test"),
                "cultivate_contacts" => bonuses.GetValueOrDefault("contact_test"),
                "gather_rumors" => bonuses.GetValueOrDefault("rumor_test"),
                _ => 0,
            };

            Dictionary<string, object?>? test = null;
            if (BoolProp(action, "requires_test"))
                test = ResolveMemberTest(rng, snapshot, action.GetProperty("characteristic").GetString()!, skillId, modifier);
            var success = test is null || (bool)test["success"]!;
            var degrees = test is null ? 0 : (int)test["degrees_of_success"]!;
            var outcome = new Dictionary<string, object?>
            {
                ["member_id"] = memberId,
                ["action_id"] = action.GetProperty("id").GetString(),
                ["skipped"] = false,
                ["test"] = test,
                ["success"] = success,
            };

            switch (action.GetProperty("id").GetString())
            {
                case "recuperate":
                {
                    var heal = success ? IntProp(action, "heal_base") : IntProp(action, "heal_fail");
                    if (success && BoolProp(action, "use_toughness_bonus"))
                        heal += Dice.CharacteristicBonus(Math.Max(1, CharValue(snapshot, "tgh")));
                    if (success) heal += bonuses.GetValueOrDefault("recuperate_heal") + degrees;
                    if (overCapacity && defaults.GetProperty("over_capacity_heal_half").GetBoolean())
                        heal /= 2;
                    var beforeWounds = snapshot.Wounds;
                    if (!snapshot.Dead)
                        snapshot.Wounds = Math.Min(snapshot.MaxWounds, snapshot.Wounds + Math.Max(0, heal));
                    var fatigueClear = success ? bonuses.GetValueOrDefault("fatigue_clear") : IntProp(action, "fatigue_clear_fail", 1);
                    snapshot.Fatigue = Math.Max(0, snapshot.Fatigue - Math.Max(0, fatigueClear));
                    var critReduce = success ? IntProp(action, "critical_reduce_success") : 0;
                    snapshot.CriticalDamage = Math.Max(0, snapshot.CriticalDamage - critReduce);
                    outcome["healed"] = snapshot.Wounds - beforeWounds;
                    outcome["wounds"] = snapshot.Wounds;
                    outcome["fatigue"] = snapshot.Fatigue;
                    outcome["critical_damage"] = snapshot.CriticalDamage;
                    break;
                }
                case "purge_taint":
                {
                    if (snapshot.LostToHollow)
                    {
                        outcome["success"] = false;
                        outcome["reduced"] = 0;
                        outcome["corruption"] = snapshot.Corruption;
                        outcome["blocked"] = "lost_to_hollow";
                    }
                    else
                    {
                        var reduced = 0;
                        Dictionary<string, object?>? insanityEvent = null;
                        if (success)
                        {
                            reduced = IntProp(action, "reduce_base") + degrees + bonuses.GetValueOrDefault("taint_reduce");
                            reduced = Convert.ToInt32(Corruption.ReduceCorruption(snapshot, reduced)["removed"]);
                        }
                        else if (test is not null && (bool)test["dramatic_failure"]!)
                        {
                            var gained = IntProp(action, "fail_insanity");
                            if (gained > 0)
                                insanityEvent = InsanityCycleEvent(Insanity.GainInsanity(afflictionRng, snapshot, gained, rules));
                        }
                        outcome["reduced"] = reduced;
                        outcome["corruption"] = snapshot.Corruption;
                        outcome["insanity"] = snapshot.Insanity;
                        outcome["insanity_event"] = insanityEvent;
                        outcome["thresholds_crossed"] = insanityEvent is null
                            ? new List<object?>()
                            : insanityEvent["thresholds_crossed"];
                        outcome["disorders"] = snapshot.Disorders.Select(d => (object?)new Dictionary<string, object?>(d)).ToList();
                        outcome["mind_shattered"] = snapshot.MindShattered;
                    }
                    break;
                }
                case "steady_mind":
                {
                    if (snapshot.MindShattered)
                    {
                        outcome["success"] = false;
                        outcome["reduced"] = 0;
                        outcome["insanity"] = snapshot.Insanity;
                        outcome["blocked"] = "mind_shattered";
                    }
                    else
                    {
                        var reduced = 0;
                        if (success)
                        {
                            reduced = IntProp(action, "reduce_base") + degrees + bonuses.GetValueOrDefault("fracture_reduce");
                            reduced = Convert.ToInt32(Insanity.ReduceInsanity(snapshot, reduced)["removed"]);
                        }
                        outcome["reduced"] = reduced;
                        outcome["insanity"] = snapshot.Insanity;
                    }
                    break;
                }
                case "lay_low":
                {
                    var applied = layLowSuccesses < IntProp(action, "stack_cap", 2);
                    var heatDelta = 0;
                    var subtletyDelta = 0;
                    if (success && applied)
                    {
                        heatDelta = IntProp(action, "heat_decay");
                        subtletyDelta = IntProp(action, "subtlety_gain") + bonuses.GetValueOrDefault("lay_low_subtlety");
                        hub.Heat = Clamp(hub.Heat - heatDelta, defaults.GetProperty("heat_min").GetInt32(), defaults.GetProperty("heat_max").GetInt32());
                        hub.Subtlety = Clamp(hub.Subtlety + subtletyDelta, defaults.GetProperty("subtlety_min").GetInt32(), defaults.GetProperty("subtlety_max").GetInt32());
                        layLowSuccesses++;
                    }
                    else if (!success)
                    {
                        subtletyDelta = -IntProp(action, "subtlety_fail_loss");
                        hub.Subtlety = Clamp(hub.Subtlety + subtletyDelta, defaults.GetProperty("subtlety_min").GetInt32(), defaults.GetProperty("subtlety_max").GetInt32());
                    }
                    outcome["heat"] = hub.Heat;
                    outcome["subtlety"] = hub.Subtlety;
                    outcome["heat_delta"] = -heatDelta;
                    outcome["subtlety_delta"] = subtletyDelta;
                    break;
                }
                case "drill_and_study":
                {
                    var xp = success ? IntProp(action, "xp_success") : IntProp(action, "xp_fail");
                    if (success) xp += bonuses.GetValueOrDefault("study_xp");
                    Progression.AwardXp(snapshot, xp, rules);
                    Dictionary<string, object?>? prepared = null;
                    if (success)
                    {
                        var bonus = IntProp(action, "prepared_bonus") + bonuses.GetValueOrDefault("prepared_bonus");
                        prepared = new Dictionary<string, object?> { ["skill_id"] = skillId, ["bonus"] = bonus, ["expires_cycle"] = hub.Cycle + 1 };
                        hub.PreparedBonuses[memberId] = prepared;
                    }
                    outcome["xp_gained"] = xp;
                    outcome["xp"] = snapshot.Xp;
                    outcome["prepared_bonus"] = prepared;
                    break;
                }
                case "field_maintenance":
                {
                    var repaired = new List<string>();
                    var restocked = new List<string>();
                    if (success)
                    {
                        var repairCount = IntProp(action, "repair_count", 1) + bonuses.GetValueOrDefault("repair_count");
                        var damaged = hub.DamagedGear.GetValueOrDefault(memberId) ?? [];
                        while (damaged.Count > 0 && repaired.Count < repairCount)
                        {
                            repaired.Add(damaged[0]);
                            damaged.RemoveAt(0);
                        }
                        hub.DamagedGear[memberId] = damaged;
                        var restockCount = IntProp(action, "restock_count", 1) + bonuses.GetValueOrDefault("restock_count");
                        var catalogItems = catalog.Root.GetProperty("consumable_restock").EnumerateArray().Select(v => v.GetString()!).ToList();
                        for (var index = 0; index < restockCount; index++)
                        {
                            var itemId = catalogItems[index % catalogItems.Count];
                            snapshot.Inventory.Add(itemId);
                            hub.Stash.Add(itemId);
                            restocked.Add(itemId);
                        }
                    }
                    outcome["repaired"] = repaired.Cast<object?>().ToList();
                    outcome["restocked"] = restocked.Cast<object?>().ToList();
                    outcome["inventory"] = snapshot.Inventory.Cast<object?>().ToList();
                    break;
                }
                case "cultivate_contacts":
                {
                    var factionId = assignment.GetValueOrDefault("faction_id") ?? "";
                    var standingDelta = success ? IntProp(action, "standing_success") : IntProp(action, "standing_fail");
                    if (success) standingDelta += bonuses.GetValueOrDefault("standing_gain") + degrees;
                    var standing = AdjustFactionStanding(hub, factionId, standingDelta, catalog);
                    var influenceGain = success ? IntProp(action, "influence_success") : IntProp(action, "influence_fail");
                    if (success) influenceGain += bonuses.GetValueOrDefault("influence_gain");
                    AddInfluence(hub, snapshot, influenceGain, defaults);
                    outcome["faction_id"] = factionId;
                    outcome["standing"] = standing["standing"];
                    outcome["standing_delta"] = standing["delta"];
                    outcome["tier"] = standing["tier"];
                    outcome["influence_gain"] = influenceGain;
                    outcome["influence"] = hub.Influence;
                    break;
                }
                case "gather_rumors":
                {
                    Dictionary<string, object?>? lead = null;
                    if (success)
                    {
                        var rumor = PickRumor(rng, catalog);
                        lead = new Dictionary<string, object?>
                        {
                            ["id"] = $"rumor_{hub.Cycle}_{memberId}_{rumor.GetProperty("id").GetString()}",
                            ["rumor_id"] = rumor.GetProperty("id").GetString(),
                            ["title"] = rumor.GetProperty("title").GetString(),
                            ["hook"] = rumor.GetProperty("hook").GetString(),
                            ["threat_hint"] = rumor.GetProperty("threat_hint").GetString(),
                            ["faction_id"] = rumor.GetProperty("faction_id").GetString(),
                            ["subtlety_risk"] = rumor.GetProperty("subtlety_risk").GetInt32(),
                            ["member_id"] = memberId,
                            ["cycle"] = hub.Cycle,
                        };
                        hub.Leads.Add(lead);
                        generatedLeads.Add(lead);
                        AdjustFactionStanding(hub, rumor.GetProperty("faction_id").GetString()!, IntProp(action, "standing_success"), catalog);
                    }
                    else
                    {
                        hub.Subtlety = Clamp(hub.Subtlety - IntProp(action, "subtlety_fail_loss"), defaults.GetProperty("subtlety_min").GetInt32(), defaults.GetProperty("subtlety_max").GetInt32());
                    }
                    outcome["lead"] = lead;
                    outcome["subtlety"] = hub.Subtlety;
                    break;
                }
            }

            WriteSnapshot(member, snapshot);
            memberResults.Add(outcome);
        }
        hub.WriteMembers(roster);

        hub.Cycle += 1;
        hub.Assignments = [];
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["cycle"] = hub.Cycle,
            ["upkeep_paid"] = paid,
            ["upkeep_unpaid"] = unpaid,
            ["heat_before"] = heatBefore,
            ["heat"] = hub.Heat,
            ["subtlety_before"] = subtletyBefore,
            ["subtlety"] = hub.Subtlety,
            ["influence"] = hub.Influence,
            ["members"] = memberResults,
            ["leads"] = generatedLeads,
            ["meter_summary"] = CycleMeterSummary(memberResults),
            ["hub"] = hub.ToDict(),
        };
    }

    static Dictionary<string, object?> InsanityCycleEvent(InsanityResult result) => new()
    {
        ["old"] = result.Old,
        ["new"] = result.New,
        ["gained"] = result.Gained,
        ["thresholds_crossed"] = result.ThresholdsCrossed.Cast<object?>().ToList(),
        ["mind_shattered"] = result.MindShattered,
        ["events"] = result.Events.Select(evt => (object?)new Dictionary<string, object?>
        {
            ["threshold"] = evt.Threshold,
            ["trauma_name"] = evt.Trauma.Name,
            ["disorder"] = evt.Disorder is null ? null : new Dictionary<string, object?>
            {
                ["id"] = evt.Disorder.Id, ["severity"] = evt.Disorder.Severity, ["escalated"] = evt.Disorder.Escalated,
            },
        }).ToList(),
    };

    static string CycleMeterSummary(List<object?> memberResults)
    {
        var bits = new List<string>();
        foreach (var raw in memberResults)
        {
            if (raw is not Dictionary<string, object?> entry) continue;
            var name = Convert.ToString(entry.GetValueOrDefault("member_id")) ?? "retinue member";
            if (entry.GetValueOrDefault("insanity_event") is not Dictionary<string, object?> evt) continue;
            if (evt.GetValueOrDefault("thresholds_crossed") is List<object?> crossed && crossed.Count > 0)
                bits.Add($"{name} crossed Mental Fracture {string.Join(", ", crossed)}");
            if (evt.GetValueOrDefault("events") is List<object?> rows)
            {
                foreach (var row in rows.OfType<Dictionary<string, object?>>())
                {
                    if (row.GetValueOrDefault("disorder") is Dictionary<string, object?> disorder
                        && disorder.GetValueOrDefault("id") is string disorderId && disorderId.Length > 0)
                        bits.Add($"{name} gained Disorder {disorderId}");
                }
            }
            if (evt.GetValueOrDefault("mind_shattered") is true)
                bits.Add($"{name} is mind-shattered");
        }
        return string.Join(". ", bits);
    }

    static Dictionary<string, object?> HubMember(CampaignHubState hub, string memberId)
    {
        foreach (var member in hub.ListMembers())
            if (SaveLoad.Str(member, "id") == memberId)
                return member;
        throw new DowntimeException("unknown_member", $"unknown retinue member: {memberId}");
    }

    public static Dictionary<string, object> ListMemberAdvances(CampaignHubState hub, string memberId, GameData? data = null, string? dataDir = null)
    {
        var rules = ResolveRules(data, dataDir);
        var member = HubMember(hub, memberId);
        var snapshot = SnapshotOf(member);
        if (string.IsNullOrEmpty(snapshot.CareerId))
            throw new DowntimeException("missing_career", $"{memberId} has no career scheme");
        Dictionary<string, object> listing;
        try { listing = Progression.ListAvailableAdvances(snapshot, rules); }
        catch (KeyNotFoundException)
        {
            throw new DowntimeException("missing_career", $"{memberId} has no career scheme");
        }
        WriteSnapshot(member, snapshot);
        hub.WriteMembers(hub.ListMembers());
        listing["member_id"] = memberId;
        listing["name"] = SaveLoad.Str(member, "name", snapshot.Name);
        return listing;
    }

    public static Dictionary<string, object?> SpendMemberXp(CampaignHubState hub, string memberId, string kind, string advanceId,
        GameData? data = null, string? dataDir = null)
    {
        var rules = ResolveRules(data, dataDir);
        var member = HubMember(hub, memberId);
        var snapshot = SnapshotOf(member);
        if (string.IsNullOrEmpty(snapshot.CareerId))
            throw new DowntimeException("missing_career", $"{memberId} has no career scheme");
        AdvanceCheck check;
        Func<bool> buyer;
        switch (kind)
        {
            case "characteristic":
                check = Progression.CanBuyCharacteristicAdvance(snapshot, advanceId, rules);
                buyer = () => Progression.BuyCharacteristicAdvance(snapshot, advanceId, rules);
                break;
            case "skill":
                check = Progression.CanBuySkillAdvance(snapshot, advanceId, rules);
                buyer = () => Progression.BuySkillAdvance(snapshot, advanceId, rules);
                break;
            case "talent":
                check = Progression.CanBuyTalent(snapshot, advanceId, rules);
                buyer = () => Progression.BuyTalent(snapshot, advanceId, rules);
                break;
            default:
                throw new DowntimeException("unknown_advance_kind", $"unknown advance kind: {kind}");
        }
        if (!check.Ok)
            throw new DowntimeException("advance_rejected", string.IsNullOrEmpty(check.Reason) ? "cannot buy that advance" : check.Reason);
        if (!buyer())
            throw new DowntimeException("advance_rejected", string.IsNullOrEmpty(check.Reason) ? "cannot buy that advance" : check.Reason);
        var roster = hub.ListMembers().ToList();
        foreach (var entry in roster)
            if (SaveLoad.Str(entry, "id") == memberId)
                WriteSnapshot(entry, snapshot);
        hub.WriteMembers(roster);
        return new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["member_id"] = memberId,
            ["kind"] = kind,
            ["advance_id"] = advanceId,
            ["cost"] = check.Cost,
            ["xp_available"] = snapshot.XpAvailable,
            ["xp_spent"] = snapshot.XpSpent,
            ["snapshot"] = snapshot.ToDict(),
        };
    }
}
