using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

public sealed class SaveLoadException : InvalidOperationException
{
    public string Code { get; }
    public string? Field { get; }
    public SaveLoadException(string code, string message, string? field = null) : base(message)
    {
        Code = code;
        Field = field;
    }

    public Dictionary<string, object?> ToDict()
    {
        var payload = new Dictionary<string, object?> { ["ok"] = false, ["code"] = Code, ["error"] = Message };
        if (!string.IsNullOrEmpty(Field)) payload["field"] = Field;
        return payload;
    }
}

/// <summary>Versioned save/load serialization. Ported from prototype/save_load.py.</summary>
public static class SaveLoad
{
    public const int CurrentSchemaVersion = 2;
    public const int MaxRngCalls = 250_000;
    public const uint MaxRngState = uint.MaxValue;
    static readonly Regex SlotNameRe = new("^[a-zA-Z0-9_-]{1,48}\\z", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    static readonly string[] RequiredEnvelopeFields =
        ["schema_version", "campaign_id", "slot_name", "saved_at_utc", "checksum", "payload"];
    static readonly string[] RequiredPayloadFields =
        ["party", "investigation_state", "world_flags", "encounter_log", "campaign", "shell"];

    public static string Str(IDictionary<string, object?> payload, string key, string fallback = "")
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return fallback;
        return value as string ?? Convert.ToString(value) ?? fallback;
    }

    public static int Int(IDictionary<string, object?> payload, string key, int fallback = 0)
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return fallback;
        return ToInt32(value, key);
    }

    public static int ToInt32(object? value, string key = "value")
    {
        if (value is null) throw new SaveLoadException("invalid_save", $"{key} must be an integer", key);
        try
        {
            return value switch
            {
                int i => i,
                long l => l is >= int.MinValue and <= int.MaxValue
                    ? (int)l
                    : throw new SaveLoadException("invalid_save", $"{key} is out of range", key),
                uint u => u <= int.MaxValue
                    ? (int)u
                    : throw new SaveLoadException("invalid_save", $"{key} is out of range", key),
                ulong ul => ul <= (ulong)int.MaxValue
                    ? (int)ul
                    : throw new SaveLoadException("invalid_save", $"{key} is out of range", key),
                short s => s,
                byte b => b,
                JsonElement el when el.ValueKind == JsonValueKind.Number => el.TryGetInt32(out var n)
                    ? n
                    : throw new SaveLoadException("invalid_save", $"{key} is out of range", key),
                _ => throw new SaveLoadException("invalid_save", $"{key} must be an integer", key),
            };
        }
        catch (SaveLoadException) { throw; }
        catch (Exception ex) when (ex is OverflowException or FormatException or InvalidCastException)
        {
            throw new SaveLoadException("invalid_save", $"{key} must be an integer", key);
        }
    }

    public static long Long(IDictionary<string, object?> payload, string key, long fallback = 0)
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return fallback;
        try
        {
            return value switch
            {
                int i => i,
                long l => l,
                uint u => u,
                ulong ul => ul <= long.MaxValue
                    ? (long)ul
                    : throw new SaveLoadException("invalid_save", $"{key} is out of range", key),
                short s => s,
                byte b => b,
                JsonElement el when el.ValueKind == JsonValueKind.Number => el.TryGetInt64(out var n)
                    ? n
                    : throw new SaveLoadException("invalid_save", $"{key} is out of range", key),
                _ => throw new SaveLoadException("invalid_save", $"{key} must be an integer", key),
            };
        }
        catch (SaveLoadException) { throw; }
        catch (Exception ex) when (ex is OverflowException or FormatException or InvalidCastException)
        {
            throw new SaveLoadException("invalid_save", $"{key} must be an integer", key);
        }
    }

    public static uint UInt(IDictionary<string, object?> payload, string key, uint fallback = 0)
    {
        var value = Long(payload, key, fallback);
        if (value < 0 || value > MaxRngState)
            throw new SaveLoadException("invalid_save", $"{key} must be 0..{MaxRngState}", key);
        return (uint)value;
    }

    public static bool Bool(IDictionary<string, object?> payload, string key, bool fallback = false)
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return fallback;
        try
        {
            return value switch
            {
                bool b => b,
                JsonElement el when el.ValueKind is JsonValueKind.True or JsonValueKind.False => el.GetBoolean(),
                _ => throw new SaveLoadException("invalid_save", $"{key} must be a boolean", key),
            };
        }
        catch (SaveLoadException) { throw; }
        catch (Exception ex) when (ex is FormatException or InvalidCastException)
        {
            throw new SaveLoadException("invalid_save", $"{key} must be a boolean", key);
        }
    }

    public static Dictionary<string, int> IntMap(IDictionary<string, object?> payload, string key)
    {
        var map = new Dictionary<string, int>();
        if (!payload.TryGetValue(key, out var value) || value is null) return map;
        if (value is Dictionary<string, object?> dict)
        {
            foreach (var pair in dict) map[pair.Key] = ToInt32(pair.Value, pair.Key);
        }
        return map;
    }

    public static List<string> StrList(IDictionary<string, object?> payload, string key)
    {
        var list = new List<string>();
        if (!payload.TryGetValue(key, out var value) || value is null) return list;
        if (value is List<object?> items)
        {
            foreach (var item in items) if (item is not null) list.Add(Convert.ToString(item) ?? "");
        }
        else if (value is List<string> strings) list.AddRange(strings);
        return list;
    }

    public static List<Dictionary<string, object?>> DisorderList(IDictionary<string, object?> payload, string key)
    {
        var list = new List<Dictionary<string, object?>>();
        if (!payload.TryGetValue(key, out var value) || value is not List<object?> items) return list;
        foreach (var item in items)
        {
            if (item is Dictionary<string, object?> dict) list.Add(new Dictionary<string, object?>(dict));
            else if (item is not null) list.Add(new Dictionary<string, object?> { ["id"] = Convert.ToString(item) });
        }
        return list;
    }

    public static object? FromJsonElement(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => FromJsonElement(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Select(FromJsonElement).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => ReadInteger(element),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        _ => throw new SaveLoadException("malformed_json", "unsupported JSON token"),
    };

    static object ReadInteger(JsonElement element)
    {
        if (element.TryGetInt32(out var i32)) return i32;
        if (element.TryGetInt64(out var i64)) return i64;
        throw new SaveLoadException("invalid_payload", "canonical payload numbers must be integers");
    }

    public static Dictionary<string, object?> ParseObject(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new SaveLoadException("malformed_json", "save data must be a JSON object");
            return (Dictionary<string, object?>)FromJsonElement(doc.RootElement)!;
        }
        catch (SaveLoadException) { throw; }
        catch (JsonException ex)
        {
            throw new SaveLoadException("malformed_json", $"save text is not valid JSON: {ex.Message}");
        }
    }

    static object? Canonicalize(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b,
        int i => i,
        long l => l,
        uint u => (long)u,
        ulong ul => ul <= long.MaxValue ? (long)ul : throw new SaveLoadException("invalid_payload", "canonical payload numbers must be integers"),
        float or double or decimal => throw new SaveLoadException("invalid_payload", "canonical payload numbers must be integers"),
        Dictionary<string, object?> dict => dict.ToDictionary(p => p.Key, p => Canonicalize(p.Value)),
        IDictionary<string, object?> dict => dict.ToDictionary(p => p.Key, p => Canonicalize(p.Value)),
        List<object?> list => list.Select(Canonicalize).ToList(),
        IEnumerable<object?> seq => seq.Select(Canonicalize).ToList(),
        _ => throw new SaveLoadException("invalid_payload", $"unsupported canonical value type {value.GetType().Name}"),
    };

    public static string CanonicalJson(object? value)
    {
        var builder = new StringBuilder();
        WriteCanonical(builder, Canonicalize(value));
        return builder.ToString();
    }

    static void WriteCanonical(StringBuilder builder, object? value)
    {
        switch (value)
        {
            case null:
                builder.Append("null");
                break;
            case bool b:
                builder.Append(b ? "true" : "false");
                break;
            case int i:
                builder.Append(i);
                break;
            case long l:
                builder.Append(l);
                break;
            case string s:
                WriteString(builder, s);
                break;
            case Dictionary<string, object?> dict:
                builder.Append('{');
                var first = true;
                foreach (var key in dict.Keys.OrderBy(k => k, StringComparer.Ordinal))
                {
                    if (!first) builder.Append(',');
                    first = false;
                    WriteString(builder, key);
                    builder.Append(':');
                    WriteCanonical(builder, dict[key]);
                }
                builder.Append('}');
                break;
            case List<object?> list:
                builder.Append('[');
                for (var i = 0; i < list.Count; i++)
                {
                    if (i > 0) builder.Append(',');
                    WriteCanonical(builder, list[i]);
                }
                builder.Append(']');
                break;
            default:
                throw new SaveLoadException("invalid_payload", $"unsupported canonical value type {value.GetType().Name}");
        }
    }

    static void WriteString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (ch < 0x20) builder.Append("\\u").Append(((int)ch).ToString("x4"));
                    else builder.Append(ch);
                    break;
            }
        }
        builder.Append('"');
    }

    public static string PayloadChecksum(object payload)
    {
        var canonical = CanonicalJson(payload);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static Dictionary<string, object?> DefaultCampaignSection() => [];

    public static Dictionary<string, object?> DefaultShellSection() => [];

    static Dictionary<string, object?> NormalizePayload(Dictionary<string, object?> payload)
    {
        var normalized = new Dictionary<string, object?>(payload);
        if (!normalized.TryGetValue("campaign", out var campaign) || campaign is not Dictionary<string, object?>)
            normalized["campaign"] = DefaultCampaignSection();
        if (!normalized.TryGetValue("shell", out var shell) || shell is not Dictionary<string, object?>)
            normalized["shell"] = DefaultShellSection();
        return normalized;
    }

    public static Dictionary<string, object?> DefaultInvestigationState() => new()
    {
        ["discretion"] = 50,
        ["sway"] = new Dictionary<string, object?>(),
        ["clues"] = new List<object?>(),
        ["leads"] = new List<object?>(),
        ["heat_events"] = new List<object?>(),
        ["heat"] = 0,
        ["clock"] = 0,
        ["case_id"] = "",
        ["conclusion_lead_id"] = "",
        ["required_lead_ids"] = new List<object?>(),
    };

    /// <summary>Pre-rename save keys mapped onto their current names. Applied
    /// recursively to loaded payloads so old saves keep working after the
    /// terminology rename; the new key wins when both are present.</summary>
    static readonly Dictionary<string, string> LegacyKeyRenames = new()
    {
        ["fate"] = "sparks_points",
        ["fate_max"] = "sparks_max",
        ["fate_current"] = "sparks_current",
        ["fate_points"] = "sparks_points",
        ["insanity"] = "fracture",
        ["insanity_points"] = "fracture_points",
        ["insanity_delta"] = "fracture_delta",
        ["insanity_total"] = "fracture_total",
        ["subtlety"] = "discretion",
        ["subtlety_delta"] = "discretion_delta",
        ["subtlety_shift"] = "discretion_shift",
        ["influence"] = "sway",
        ["influence_delta"] = "sway_delta",
        ["influence_bonus"] = "sway_bonus",
        ["influence_reward"] = "sway_reward",
        ["influence_stipend"] = "sway_stipend",
        ["starting_fate_points"] = "starting_sparks",
        ["starting_fate_points_legacy"] = "starting_sparks_legacy",
        ["starting_fate_max"] = "starting_sparks_max",
        ["starting_influence"] = "starting_sway",
        ["cell_insanity"] = "retinue_fracture",
        ["cell_corruption"] = "retinue_corruption",
        ["min_cell_insanity"] = "min_retinue_fracture",
        ["max_cell_insanity"] = "max_retinue_fracture",
        ["min_cell_corruption"] = "min_retinue_corruption",
        ["max_cell_corruption"] = "max_retinue_corruption",
        ["ghost_cell"] = "ghost_retinue",
        ["fail_insanity"] = "fail_fracture",
        ["shock_insanity_reduction"] = "shock_fracture_reduction",
        ["fellowship_penalty"] = "presence_penalty",
        ["fettered"] = "restrained",
        ["unfettered"] = "steady",
        ["perils_of_the_fall"] = "hollow_backlash",
        ["push_bonus_min"] = "overdrive_bonus_min",
        ["push_bonus_max"] = "overdrive_bonus_max",
        ["push_bonus"] = "overdrive_bonus",
        ["ripple_bonus_per_push"] = "ripple_bonus_per_overdrive",
        // Pre-rename characteristic ids. Applied recursively, so old `ws` /
        // `bs` / `fel` keys inside nested party-snapshot characteristic maps,
        // chargen drafts, and tactical state all land on the current ids.
        ["ws"] = "mel",
        ["bs"] = "mrk",
        ["fel"] = "prs",
        ["ws_bonus"] = "mel_bonus",
        ["total_bs_modifier"] = "total_mrk_modifier",
        ["range_bs_modifier"] = "range_mrk_modifier",
        ["cover_bs_modifier"] = "cover_mrk_modifier",
        ["bs_modifier"] = "mrk_modifier",
        ["expected_bs"] = "expected_mrk",
        ["ws_eligible"] = "mel_eligible",
        ["ws_cost"] = "mel_cost",
        ["reroll_tied_lowest_ws"] = "reroll_tied_lowest_mel",
        ["fate_declined"] = "sparks_declined",
        ["pending_fate_member"] = "pending_sparks_member",
        ["insanity_event"] = "fracture_event",
        ["insanity_gained"] = "fracture_gained",
        ["insanity_awarded"] = "fracture_awarded",
        ["spend_fate"] = "spend_sparks",
        ["refresh_fate"] = "refresh_sparks",
        ["out_of_fate_rejected"] = "out_of_sparks_rejected",
    };

    /// <summary>Pre-rename party-sense ids (scene, ending, epilogue, choice,
    /// encounter, flag, and resolved-choice ids) mapped onto their retinue
    /// wording. Unlike <see cref="LegacyKeyRenames"/>, these appear as string
    /// values and as resolved-choice dictionary keys, not only as payload
    /// keys, so <see cref="RenameLegacyKeys"/> maps them wherever an exact
    /// string match occurs. Only exact id matches are renamed; prose is
    /// never rewritten.</summary>
    static readonly Dictionary<string, string> LegacyIdRenames = new()
    {
        ["cell_exposed"] = "retinue_exposed",
        ["cell_burned"] = "retinue_burned",
        ["cell_burned_vault"] = "retinue_burned_vault",
        ["exposed_cell"] = "retinue_exposed",
        ["ask_if_cell_burns"] = "ask_if_retinue_burns",
        ["pier_nine_cell_named"] = "pier_nine_retinue_named",
        ["choir_cell_named"] = "choir_retinue_named",
    };

    /// <summary>Maps a pre-rename party-sense id onto its retinue wording,
    /// leaving every other id unchanged. Used by the save-load migration
    /// and by the direct case/campaign progress importers so old saves and
    /// old progress JSON keep resolving against the current data ids.</summary>
    internal static string NormalizeLegacyId(string id) =>
        LegacyIdRenames.TryGetValue(id, out var current) ? current : id;

    internal static List<string> NormalizeLegacyIds(IEnumerable<string> ids) =>
        ids.Select(NormalizeLegacyId).ToList();

    /// <summary>Maps pre-rename homeworld ids onto their current ids so legacy
    /// saves and old chargen inputs still resolve. The only homeworld-id
    /// normalization site: <see cref="CharGen"/> and <see cref="Party"/> delegate here.</summary>
    internal static string NormalizeHomeworldId(string homeworldId) => homeworldId switch
    {
        "feral_world" => "bracken_world",
        "voidborn" => "shipborn",
        _ => homeworldId,
    };

    internal static Dictionary<string, object?> RenameLegacyKeys(Dictionary<string, object?> node)
    {
        var renamed = new Dictionary<string, object?>();
        foreach (var pair in node)
        {
            var key = pair.Key;
            if (LegacyKeyRenames.TryGetValue(pair.Key, out var newKey))
            {
                if (node.ContainsKey(newKey)) continue;
                key = newKey;
            }
            else if (LegacyIdRenames.TryGetValue(pair.Key, out var idKey))
            {
                if (node.ContainsKey(idKey)) continue;
                key = idKey;
            }
            object? value = pair.Value switch
            {
                Dictionary<string, object?> dict => RenameLegacyKeys(dict),
                List<object?> list => list.Select(item => item switch
                {
                    Dictionary<string, object?> dict => (object?)RenameLegacyKeys(dict),
                    string text => NormalizeLegacyId(text),
                    _ => item,
                }).ToList(),
                string text when pair.Key is "homeworld_id" or "homeworld" => NormalizeHomeworldId(NormalizeLegacyId(text)),
                string text => NormalizeLegacyId(text),
                _ => pair.Value,
            };
            renamed[key] = value;
        }
        return renamed;
    }

    static string SlugId(string name, int index)
    {
        var chars = (name ?? "").Select(ch => char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '_').ToArray();
        var slug = new string(chars).Trim('_');
        return string.IsNullOrEmpty(slug) ? $"member_{index + 1}" : slug;
    }

    static Dictionary<string, object?> LegacyMember(object? entry, int index)
    {
        if (entry is Dictionary<string, object?> dict && dict.ContainsKey("id") && dict.ContainsKey("snapshot"))
            return PartyMember.FromDict(dict).ToDict();
        Dictionary<string, object?> snapshotSrc;
        if (entry is Dictionary<string, object?> raw)
        {
            if (raw.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> snapDict)
                snapshotSrc = snapDict;
            else
                snapshotSrc = raw;
        }
        else snapshotSrc = [];
        var snapshot = MemberSnapshot.FromDict(snapshotSrc);
        var memberId = entry is Dictionary<string, object?> idSrc ? Str(idSrc, "id") : "";
        if (string.IsNullOrEmpty(memberId)) memberId = SlugId(snapshot.Name, index);
        var role = entry is Dictionary<string, object?> roleSrc && !string.IsNullOrEmpty(Str(roleSrc, "role"))
            ? Str(roleSrc, "role") : "acolyte";
        var slot = entry is Dictionary<string, object?> slotSrc && !string.IsNullOrEmpty(Str(slotSrc, "formation_slot"))
            ? Str(slotSrc, "formation_slot") : "mid";
        var active = entry is not Dictionary<string, object?> activeSrc || !activeSrc.ContainsKey("active") || Bool(activeSrc, "active", true);
        return new PartyMember
        {
            Id = memberId,
            Name = string.IsNullOrEmpty(snapshot.Name) ? memberId : snapshot.Name,
            Role = role,
            FormationSlot = slot,
            Active = active,
            Snapshot = snapshot,
        }.ToDict();
    }

    static Dictionary<string, object?> MigrateV0ToV1(Dictionary<string, object?> data)
    {
        var payloadSrc = data.TryGetValue("payload", out var payloadObj) && payloadObj is Dictionary<string, object?> p
            ? p : new Dictionary<string, object?>();
        object? characters = null;
        foreach (var key in new[] { "characters", "party" })
            if (data.TryGetValue(key, out var found) && found is not null) { characters = found; break; }
        if (characters is null)
            foreach (var key in new[] { "characters", "party" })
                if (payloadSrc.TryGetValue(key, out var found) && found is not null) { characters = found; break; }
        characters ??= new List<object?>();

        RetinueParty party;
        if (characters is Dictionary<string, object?> partyDict && partyDict.ContainsKey("members"))
        {
            party = RetinueParty.FromDict(partyDict);
        }
        else
        {
            if (characters is not List<object?> list)
                throw new SaveLoadException("missing_field", "legacy save needs a characters or party list", "characters");
            var members = new List<object?>();
            for (var i = 0; i < list.Count; i++) members.Add(LegacyMember(list[i], i));
            var seals = data.ContainsKey("currency") ? Int(data, "currency")
                : data.ContainsKey("seals") ? Int(data, "seals")
                : Int(payloadSrc, "seals", 0);
            var maxSize = data.ContainsKey("max_size") ? Int(data, "max_size") : Math.Max(4, members.Count == 0 ? 4 : members.Count);
            party = RetinueParty.FromDict(new Dictionary<string, object?>
            {
                ["max_size"] = maxSize,
                ["members"] = members,
                ["leader_id"] = data.TryGetValue("leader_id", out var leader) ? leader : (members.Count > 0 && members[0] is Dictionary<string, object?> first ? first["id"] : null),
                ["seals"] = seals,
                ["shared_stash"] = data.TryGetValue("shared_stash", out var stash) ? stash : payloadSrc.GetValueOrDefault("shared_stash") ?? new List<object?>(),
                ["notes"] = Str(data, "notes"),
                ["flags"] = data.TryGetValue("flags", out var flags) ? flags : new List<object?>(),
            });
            if (party.MaxSize < party.Members.Count)
                party.MaxSize = Math.Min(6, Math.Max(party.Members.Count, 1));
        }

        var investigation = DefaultInvestigationState();
        var invSrc = data.TryGetValue("investigation_state", out var inv) ? inv
            : payloadSrc.GetValueOrDefault("investigation_state");
        if (invSrc is Dictionary<string, object?> invDict)
            foreach (var pair in invDict) investigation[pair.Key] = pair.Value;

        var worldFlags = data.TryGetValue("world_flags", out var wf) ? wf
            : payloadSrc.GetValueOrDefault("world_flags") ?? data.GetValueOrDefault("flags") ?? new List<object?>();
        var encounterLog = data.TryGetValue("encounter_log", out var el) ? el
            : payloadSrc.GetValueOrDefault("encounter_log") ?? new List<object?>();
        var campaignId = string.IsNullOrEmpty(Str(data, "campaign_id"))
            ? (string.IsNullOrEmpty(Str(payloadSrc, "campaign_id")) ? "legacy" : Str(payloadSrc, "campaign_id"))
            : Str(data, "campaign_id");
        var slotName = string.IsNullOrEmpty(Str(data, "slot_name")) ? "legacy" : Str(data, "slot_name");
        var savedAt = string.IsNullOrEmpty(Str(data, "saved_at_utc")) ? "1970-01-01T00:00:00Z" : Str(data, "saved_at_utc");
        var migratedPayload = RenameLegacyKeys(new Dictionary<string, object?>
        {
            ["party"] = party.ToDict(),
            ["investigation_state"] = investigation,
            ["world_flags"] = worldFlags as List<object?> ?? StrList(new Dictionary<string, object?> { ["world_flags"] = worldFlags }, "world_flags").Cast<object?>().ToList(),
            ["encounter_log"] = encounterLog as List<object?> ?? new List<object?>(),
        });
        return new Dictionary<string, object?>
        {
            ["schema_version"] = 1,
            ["campaign_id"] = campaignId,
            ["slot_name"] = slotName,
            ["saved_at_utc"] = savedAt,
            ["checksum"] = PayloadChecksum(migratedPayload),
            ["payload"] = migratedPayload,
            ["migrated_from"] = 0,
        };
    }

    static void VerifyLegacyChecksum(Dictionary<string, object?> data)
    {
        // Stored v1 saves were always written with a checksum, so a missing or
        // empty one means the file is damaged. Only an in-memory v0 hop skips this.
        if (!data.TryGetValue("checksum", out var stored) || stored is null || (stored is string text && text.Length == 0))
            throw new SaveLoadException("missing_field", "missing required field checksum", "checksum");
        if (!data.TryGetValue("payload", out var payloadObj) || payloadObj is not Dictionary<string, object?> payload)
            throw new SaveLoadException("missing_field", "missing required field payload", "payload");
        var expected = PayloadChecksum(payload);
        var actual = Str(data, "checksum");
        if (actual != expected)
            throw new SaveLoadException("checksum_mismatch", "save checksum does not match payload");
    }

    public static Dictionary<string, object?> MigrateSaveData(object? data)
    {
        if (data is string text) data = ParseObject(text);
        if (data is not Dictionary<string, object?> dict)
            throw new SaveLoadException("malformed_json", "save data must be a JSON object");
        var version = dict.ContainsKey("schema_version") ? Int(dict, "schema_version", 0) : 0;
        if (version > CurrentSchemaVersion)
            throw new SaveLoadException("unsupported_schema", $"schema version {version} is newer than {CurrentSchemaVersion}");
        if (version == CurrentSchemaVersion) return new Dictionary<string, object?>(dict);
        var wasMigratedFromV0 = false;
        if (version <= 0)
        {
            dict = MigrateV0ToV1(dict);
            version = 1;
            wasMigratedFromV0 = true;
        }
        if (version == 1)
        {
            // Only an in-memory v0 hop may skip checksum verification. A stored
            // migrated_from key on disk is untrusted and cannot bypass it.
            if (!wasMigratedFromV0)
                VerifyLegacyChecksum(dict);
            return MigrateV1ToV2(dict);
        }
        throw new SaveLoadException("unsupported_schema", $"no migration path from schema version {version}");
    }

    static (List<object?> Remaining, Dictionary<string, object?> Campaign, Dictionary<string, object?> Shell) LiftV1Stash(object? encounterLog)
    {
        var remaining = new List<object?>();
        Dictionary<string, object?>? campaign = null;
        Dictionary<string, object?>? shell = null;
        foreach (var entry in encounterLog as List<object?> ?? [])
        {
            if (entry is Dictionary<string, object?> dict)
            {
                if (campaign is null && dict.ContainsKey("campaign_id") && !dict.ContainsKey("shell_screen"))
                {
                    campaign = new Dictionary<string, object?>(dict);
                    continue;
                }
                if (shell is null && dict.ContainsKey("shell_screen"))
                {
                    shell = new Dictionary<string, object?>(dict);
                    continue;
                }
            }
            remaining.Add(entry);
        }
        return (remaining, campaign ?? [], shell ?? []);
    }

    static Dictionary<string, object?> MigrateV1ToV2(Dictionary<string, object?> data)
    {
        if (!data.TryGetValue("payload", out var payloadObj) || payloadObj is not Dictionary<string, object?> payloadSrc)
            throw new SaveLoadException("missing_field", "missing required field payload", "payload");
        var encounterLog = payloadSrc.GetValueOrDefault("encounter_log") ?? data.GetValueOrDefault("encounter_log") ?? new List<object?>();
        var (remaining, liftedCampaign, liftedShell) = LiftV1Stash(encounterLog);
        var campaign = payloadSrc.TryGetValue("campaign", out var campaignObj) && campaignObj is Dictionary<string, object?> campaignDict
            ? new Dictionary<string, object?>(campaignDict) : liftedCampaign;
        var shell = payloadSrc.TryGetValue("shell", out var shellObj) && shellObj is Dictionary<string, object?> shellDict
            ? new Dictionary<string, object?>(shellDict) : liftedShell;
        var investigation = payloadSrc.GetValueOrDefault("investigation_state") as Dictionary<string, object?>
            ?? DefaultInvestigationState();
        var worldFlags = payloadSrc.GetValueOrDefault("world_flags") as List<object?> ?? [];
        var migratedPayload = RenameLegacyKeys(new Dictionary<string, object?>
        {
            ["party"] = payloadSrc.GetValueOrDefault("party") as Dictionary<string, object?> ?? new Dictionary<string, object?>(),
            ["investigation_state"] = investigation,
            ["world_flags"] = worldFlags,
            ["encounter_log"] = remaining,
            ["campaign"] = campaign,
            ["shell"] = shell,
        });
        var migratedFrom = data.ContainsKey("migrated_from") ? Int(data, "migrated_from", 1) : 1;
        return new Dictionary<string, object?>
        {
            ["schema_version"] = CurrentSchemaVersion,
            ["campaign_id"] = string.IsNullOrEmpty(Str(data, "campaign_id"))
                ? (string.IsNullOrEmpty(Str(payloadSrc, "campaign_id")) ? "legacy" : Str(payloadSrc, "campaign_id"))
                : Str(data, "campaign_id"),
            ["slot_name"] = string.IsNullOrEmpty(Str(data, "slot_name")) ? "legacy" : Str(data, "slot_name"),
            ["saved_at_utc"] = string.IsNullOrEmpty(Str(data, "saved_at_utc")) ? "1970-01-01T00:00:00Z" : Str(data, "saved_at_utc"),
            ["checksum"] = PayloadChecksum(migratedPayload),
            ["payload"] = migratedPayload,
            ["migrated_from"] = migratedFrom,
        };
    }

    static void RequireFields(IDictionary<string, object?> payload, IEnumerable<string> fields, string prefix = "")
    {
        foreach (var field in fields)
        {
            if (!payload.ContainsKey(field))
            {
                var name = string.IsNullOrEmpty(prefix) ? field : $"{prefix}.{field}";
                throw new SaveLoadException("missing_field", $"missing required field {name}", name);
            }
        }
    }

    public static Dictionary<string, object?> BuildPayload(object party, IDictionary<string, object?>? investigationState = null,
        IEnumerable<string>? worldFlags = null, IEnumerable<object?>? encounterLog = null,
        IDictionary<string, object?>? campaign = null, IDictionary<string, object?>? shell = null)
    {
        Dictionary<string, object?> partyDict = party switch
        {
            RetinueParty retinue => retinue.ToDict(),
            Dictionary<string, object?> dict => RetinueParty.FromDict(dict).ToDict(),
            _ => throw new SaveLoadException("invalid_payload", "party must be a RetinueParty or dict"),
        };
        var investigation = DefaultInvestigationState();
        if (investigationState is not null)
            foreach (var pair in investigationState) investigation[pair.Key] = pair.Value;
        return new Dictionary<string, object?>
        {
            ["party"] = partyDict,
            ["investigation_state"] = investigation,
            ["world_flags"] = (worldFlags ?? []).Cast<object?>().ToList(),
            ["encounter_log"] = (encounterLog ?? []).ToList(),
            ["campaign"] = campaign is null ? DefaultCampaignSection() : new Dictionary<string, object?>(campaign),
            ["shell"] = shell is null ? DefaultShellSection() : new Dictionary<string, object?>(shell),
        };
    }

    public static Dictionary<string, object?> SerializeSave(string campaignId, string slotName, string savedAtUtc,
        Dictionary<string, object?>? payload = null, object? party = null,
        IDictionary<string, object?>? investigationState = null, IEnumerable<string>? worldFlags = null,
        IEnumerable<object?>? encounterLog = null, IDictionary<string, object?>? campaign = null,
        IDictionary<string, object?>? shell = null)
    {
        payload ??= BuildPayload(party ?? throw new SaveLoadException("invalid_payload", "payload or party is required"),
            investigationState, worldFlags, encounterLog, campaign, shell);
        payload = NormalizePayload(payload);
        RequireFields(payload, RequiredPayloadFields);
        var canonicalPayload = (Dictionary<string, object?>)Canonicalize(payload)!;
        return new Dictionary<string, object?>
        {
            ["schema_version"] = CurrentSchemaVersion,
            ["campaign_id"] = campaignId,
            ["slot_name"] = slotName,
            ["saved_at_utc"] = savedAtUtc,
            ["checksum"] = PayloadChecksum(payload),
            ["payload"] = canonicalPayload,
        };
    }

    public static string SerializeSaveText(string campaignId, string slotName, string savedAtUtc,
        Dictionary<string, object?>? payload = null, object? party = null,
        IDictionary<string, object?>? investigationState = null, IEnumerable<string>? worldFlags = null,
        IEnumerable<object?>? encounterLog = null, IDictionary<string, object?>? campaign = null,
        IDictionary<string, object?>? shell = null)
        => CanonicalJson(SerializeSave(campaignId, slotName, savedAtUtc, payload, party, investigationState, worldFlags, encounterLog, campaign, shell));

    public static Dictionary<string, object?> DeserializeSave(object data)
    {
        Dictionary<string, object?> parsed = data switch
        {
            string text => ParseObject(text),
            Dictionary<string, object?> dict => dict,
            _ => throw new SaveLoadException("malformed_json", "save data must be a JSON object"),
        };
        var migrated = MigrateSaveData(parsed);
        RequireFields(migrated, RequiredEnvelopeFields);
        if (migrated["payload"] is not Dictionary<string, object?> payload)
            throw new SaveLoadException("missing_field", "payload must be an object", "payload");
        RequireFields(payload, RequiredPayloadFields, "payload");
        var expected = PayloadChecksum(payload);
        var actual = Str(migrated, "checksum");
        if (actual != expected)
            throw new SaveLoadException("checksum_mismatch", "save checksum does not match payload");
        // Checksum verified against the stored payload; now map pre-rename
        // keys onto their current names for the in-memory representation.
        payload = RenameLegacyKeys(payload);
        if (payload["party"] is not Dictionary<string, object?> partyDict)
            throw new SaveLoadException("missing_field", "payload.party must be an object", "payload.party");
        var party = RetinueParty.FromDict(partyDict);
        ValidatePartyRanges(party);
        ValidateEncounterLog(payload["encounter_log"] as List<object?> ?? []);
        if (payload["campaign"] is not Dictionary<string, object?> campaign)
            throw new SaveLoadException("missing_field", "payload.campaign must be an object", "payload.campaign");
        if (payload["shell"] is not Dictionary<string, object?> shell)
            throw new SaveLoadException("missing_field", "payload.shell must be an object", "payload.shell");
        ValidateShellRng(shell);
        return new Dictionary<string, object?>
        {
            ["schema_version"] = Int(migrated, "schema_version"),
            ["campaign_id"] = Str(migrated, "campaign_id"),
            ["slot_name"] = Str(migrated, "slot_name"),
            ["saved_at_utc"] = Str(migrated, "saved_at_utc"),
            ["checksum"] = expected,
            ["payload"] = new Dictionary<string, object?>
            {
                ["party"] = party.ToDict(),
                ["investigation_state"] = payload["investigation_state"] as Dictionary<string, object?> ?? DefaultInvestigationState(),
                ["world_flags"] = payload["world_flags"] as List<object?> ?? [],
                ["encounter_log"] = payload["encounter_log"] as List<object?> ?? [],
                ["campaign"] = new Dictionary<string, object?>(campaign),
                ["shell"] = new Dictionary<string, object?>(shell),
            },
            ["party"] = party,
        };
    }

    public static string ValidateSlotName(string slotName)
    {
        var name = slotName ?? "";
        if (!SlotNameRe.IsMatch(name))
            throw new SaveLoadException("invalid_slot", "slot name must match ^[a-zA-Z0-9_-]{1,48}$", "slot_name");
        return name;
    }

    static string SlotPath(string directory, string slotName)
    {
        var slot = ValidateSlotName(slotName);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var path = Path.GetFullPath(Path.Combine(root, slot + ".json"));
        var parent = Path.GetDirectoryName(path);
        if (parent is not null) parent = Path.TrimEndingDirectorySeparator(parent);
        if (!string.Equals(parent, root, StringComparison.Ordinal))
            throw new SaveLoadException("invalid_slot", "slot path escaped the save directory", "slot_name");
        return path;
    }

    static Dictionary<string, object?> Fail(Exception exc) => exc switch
    {
        SaveLoadException save => save.ToDict(),
        _ => new Dictionary<string, object?> { ["ok"] = false, ["code"] = "io_error", ["error"] = exc.Message },
    };

    public static Dictionary<string, object?> SaveSlot(string directory, string slotName, object envelope)
    {
        try
        {
            var path = SlotPath(directory, slotName);
            Directory.CreateDirectory(directory);
            var loaded = DeserializeSave(envelope is string text ? text : envelope);
            var payload = (Dictionary<string, object?>)loaded["payload"]!;
            var checksum = PayloadChecksum(payload);
            var toWrite = new Dictionary<string, object?>
            {
                ["schema_version"] = loaded["schema_version"],
                ["campaign_id"] = loaded["campaign_id"],
                ["slot_name"] = slotName,
                ["saved_at_utc"] = loaded["saved_at_utc"],
                ["checksum"] = checksum,
                ["payload"] = payload,
            };
            var tmp = Path.Combine(directory, $".{slotName}.{Guid.NewGuid():N}.tmp");
            try
            {
                var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(CanonicalJson(toWrite));
                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                File.Move(tmp, path, overwrite: true);
            }
            catch
            {
                if (File.Exists(tmp)) File.Delete(tmp);
                throw;
            }
            return new() { ["ok"] = true, ["slot_name"] = slotName, ["path"] = path, ["checksum"] = checksum };
        }
        catch (Exception ex) { return Fail(ex); }
    }

    public static Dictionary<string, object?> LoadSlot(string directory, string slotName)
    {
        try
        {
            var path = SlotPath(directory, slotName);
            if (!File.Exists(path))
                return new() { ["ok"] = false, ["code"] = "missing_slot", ["error"] = $"slot {slotName} does not exist" };
            var loaded = DeserializeSave(File.ReadAllText(path, Encoding.UTF8));
            loaded["ok"] = true;
            loaded["path"] = path;
            return loaded;
        }
        catch (Exception ex) { return Fail(ex); }
    }

    public static Dictionary<string, object?> ListSlots(string directory)
    {
        try
        {
            if (!Directory.Exists(directory))
                return new() { ["ok"] = true, ["slots"] = new List<object?>() };
            var slots = Directory.GetFiles(directory, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => name is not null && SlotNameRe.IsMatch(name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .Cast<object?>()
                .ToList();
            return new() { ["ok"] = true, ["slots"] = slots };
        }
        catch (Exception ex) { return Fail(ex); }
    }

    public static Dictionary<string, object?> DeleteSlot(string directory, string slotName)
    {
        try
        {
            var path = SlotPath(directory, slotName);
            if (!File.Exists(path))
                return new() { ["ok"] = false, ["code"] = "missing_slot", ["error"] = $"slot {slotName} does not exist" };
            File.Delete(path);
            return new() { ["ok"] = true, ["slot_name"] = slotName };
        }
        catch (Exception ex) { return Fail(ex); }
    }

    static void ValidatePartyRanges(RetinueParty party)
    {
        if (party.MaxSize < Party.MinPartySize || party.MaxSize > Party.MaxPartySize)
            throw new SaveLoadException("invalid_party", $"max_size must be {Party.MinPartySize}..{Party.MaxPartySize}", "payload.party.max_size");
        if (party.Members.Count < 1 || party.Members.Count > Party.MaxPartySize)
            throw new SaveLoadException("invalid_party", $"party size must be 1..{Party.MaxPartySize}", "payload.party.members");
        if (party.Seals < 0)
            throw new SaveLoadException("invalid_party", "seals must be >= 0", "payload.party.seals");
        foreach (var member in party.Members)
        {
            var snap = member.Snapshot;
            if (snap.Crowns < 0)
                throw new SaveLoadException("invalid_party", "crowns must be >= 0", "payload.party.members.snapshot.crowns");
            if (snap.MaxWounds < 1 || snap.MaxWounds > 100)
                throw new SaveLoadException("invalid_party", "max_wounds must be 1..100", "payload.party.members.snapshot.max_wounds");
            if (snap.Wounds < 0 || snap.Wounds > snap.MaxWounds)
                throw new SaveLoadException("invalid_party", "wounds must be 0..max_wounds", "payload.party.members.snapshot.wounds");
            if (snap.Sway < 0 || snap.Sway > 100)
                throw new SaveLoadException("invalid_party", "sway must be 0..100", "payload.party.members.snapshot.sway");
            foreach (var pair in snap.Characteristics)
            {
                if (pair.Value < 1 || pair.Value > 100)
                    throw new SaveLoadException("invalid_party", "characteristics must be 1..100", "payload.party.members.snapshot.characteristics");
            }
            if (snap.Corruption < 0 || snap.Corruption > 100)
                throw new SaveLoadException("invalid_party", "corruption must be 0..100", "payload.party.members.snapshot.corruption");
            if (snap.Fracture < 0 || snap.Fracture > 100)
                throw new SaveLoadException("invalid_party", "fracture must be 0..100", "payload.party.members.snapshot.fracture");
            if (snap.SparksMax < 0 || snap.SparksMax > 20 || snap.SparksCurrent < 0 || snap.SparksCurrent > snap.SparksMax)
                throw new SaveLoadException("invalid_party", "Lantern-Spark values are out of range", "payload.party.members.snapshot.sparks_current");
            if (snap.Xp < 0 || snap.XpTotal < 0 || snap.XpSpent < 0)
                throw new SaveLoadException("invalid_party", "xp values must be >= 0", "payload.party.members.snapshot.xp");
            if (snap.CareerRank < 1 || snap.CareerRank > 20)
                throw new SaveLoadException("invalid_party", "career_rank must be 1..20", "payload.party.members.snapshot.career_rank");
            if (string.IsNullOrWhiteSpace(member.Id))
                throw new SaveLoadException("invalid_party", "member id is required", "payload.party.members.id");
        }
        if (!string.IsNullOrEmpty(party.LeaderId) && party.MemberById(party.LeaderId) is null)
            throw new SaveLoadException("invalid_party", "leader_id must name a roster member", "payload.party.leader_id");
        var ids = party.Members.Select(member => member.Id).ToList();
        if (ids.Count != ids.Distinct(StringComparer.Ordinal).Count())
            throw new SaveLoadException("invalid_party", "member ids must be unique", "payload.party.members.id");
    }

    static void ValidateEncounterLog(List<object?> encounterLog)
    {
        foreach (var entry in encounterLog.OfType<Dictionary<string, object?>>())
        {
            if (!entry.ContainsKey("rng_calls")) continue;
            var calls = Int(entry, "rng_calls", 0);
            if (calls < 0 || calls > MaxRngCalls)
                throw new SaveLoadException("invalid_save", $"rng_calls must be 0..{MaxRngCalls}", "payload.encounter_log.rng_calls");
        }
    }

    static void ValidateShellRng(Dictionary<string, object?> shell)
    {
        if (shell.ContainsKey("rng_calls"))
        {
            var calls = Int(shell, "rng_calls", 0);
            if (calls < 0 || calls > MaxRngCalls)
                throw new SaveLoadException("invalid_save", $"rng_calls must be 0..{MaxRngCalls}", "payload.shell.rng_calls");
        }
        if (shell.ContainsKey("rng_state"))
        {
            var state = Long(shell, "rng_state", 0);
            if (state < 0 || state > MaxRngState)
                throw new SaveLoadException("invalid_save", $"rng_state must be 0..{MaxRngState}", "payload.shell.rng_state");
        }
    }
}
