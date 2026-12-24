using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lanternfall.Core;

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
    public const int CurrentSchemaVersion = 1;
    public const int MaxRngCalls = 250_000;
    static readonly Regex SlotNameRe = new("^[a-zA-Z0-9_-]{1,48}$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    static readonly string[] RequiredEnvelopeFields =
        ["schema_version", "campaign_id", "slot_name", "saved_at_utc", "checksum", "payload"];
    static readonly string[] RequiredPayloadFields =
        ["party", "investigation_state", "world_flags", "encounter_log"];

    public static string Str(IDictionary<string, object?> payload, string key, string fallback = "")
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return fallback;
        return value as string ?? Convert.ToString(value) ?? fallback;
    }

    public static int Int(IDictionary<string, object?> payload, string key, int fallback = 0)
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return fallback;
        return value switch
        {
            int i => i,
            long l => (int)l,
            JsonElement el when el.ValueKind == JsonValueKind.Number => el.GetInt32(),
            _ => Convert.ToInt32(value),
        };
    }

    public static bool Bool(IDictionary<string, object?> payload, string key, bool fallback = false)
    {
        if (!payload.TryGetValue(key, out var value) || value is null) return fallback;
        return value switch
        {
            bool b => b,
            JsonElement el when el.ValueKind is JsonValueKind.True or JsonValueKind.False => el.GetBoolean(),
            _ => Convert.ToBoolean(value),
        };
    }

    public static Dictionary<string, int> IntMap(IDictionary<string, object?> payload, string key)
    {
        var map = new Dictionary<string, int>();
        if (!payload.TryGetValue(key, out var value) || value is null) return map;
        if (value is Dictionary<string, object?> dict)
        {
            foreach (var pair in dict) map[pair.Key] = Convert.ToInt32(pair.Value);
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

    public static Dictionary<string, object?> DefaultInvestigationState() => new()
    {
        ["subtlety"] = 50,
        ["influence"] = new Dictionary<string, object?>(),
        ["clues"] = new List<object?>(),
        ["leads"] = new List<object?>(),
        ["heat_events"] = new List<object?>(),
        ["heat"] = 0,
        ["clock"] = 0,
        ["case_id"] = "",
        ["conclusion_lead_id"] = "",
        ["required_lead_ids"] = new List<object?>(),
    };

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

        CellParty party;
        if (characters is Dictionary<string, object?> partyDict && partyDict.ContainsKey("members"))
        {
            party = CellParty.FromDict(partyDict);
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
            party = CellParty.FromDict(new Dictionary<string, object?>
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
        var migratedPayload = new Dictionary<string, object?>
        {
            ["party"] = party.ToDict(),
            ["investigation_state"] = investigation,
            ["world_flags"] = worldFlags as List<object?> ?? StrList(new Dictionary<string, object?> { ["world_flags"] = worldFlags }, "world_flags").Cast<object?>().ToList(),
            ["encounter_log"] = encounterLog as List<object?> ?? new List<object?>(),
        };
        return new Dictionary<string, object?>
        {
            ["schema_version"] = CurrentSchemaVersion,
            ["campaign_id"] = campaignId,
            ["slot_name"] = slotName,
            ["saved_at_utc"] = savedAt,
            ["checksum"] = PayloadChecksum(migratedPayload),
            ["payload"] = migratedPayload,
            ["migrated_from"] = 0,
        };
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
        if (version <= 0) return MigrateV0ToV1(dict);
        throw new SaveLoadException("unsupported_schema", $"no migration path from schema version {version}");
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
        IEnumerable<string>? worldFlags = null, IEnumerable<object?>? encounterLog = null)
    {
        Dictionary<string, object?> partyDict = party switch
        {
            CellParty cell => cell.ToDict(),
            Dictionary<string, object?> dict => CellParty.FromDict(dict).ToDict(),
            _ => throw new SaveLoadException("invalid_payload", "party must be a CellParty or dict"),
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
        };
    }

    public static Dictionary<string, object?> SerializeSave(string campaignId, string slotName, string savedAtUtc,
        Dictionary<string, object?>? payload = null, object? party = null,
        IDictionary<string, object?>? investigationState = null, IEnumerable<string>? worldFlags = null,
        IEnumerable<object?>? encounterLog = null)
    {
        payload ??= BuildPayload(party ?? throw new SaveLoadException("invalid_payload", "payload or party is required"),
            investigationState, worldFlags, encounterLog);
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
        IEnumerable<object?>? encounterLog = null)
        => CanonicalJson(SerializeSave(campaignId, slotName, savedAtUtc, payload, party, investigationState, worldFlags, encounterLog));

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
        if (payload["party"] is not Dictionary<string, object?> partyDict)
            throw new SaveLoadException("missing_field", "payload.party must be an object", "payload.party");
        var party = CellParty.FromDict(partyDict);
        ValidatePartyRanges(party);
        ValidateEncounterLog(payload["encounter_log"] as List<object?> ?? []);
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
            var toWrite = new Dictionary<string, object?>
            {
                ["schema_version"] = loaded["schema_version"],
                ["campaign_id"] = loaded["campaign_id"],
                ["slot_name"] = slotName,
                ["saved_at_utc"] = loaded["saved_at_utc"],
                ["checksum"] = loaded["checksum"],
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
            return new() { ["ok"] = true, ["slot_name"] = slotName, ["path"] = path, ["checksum"] = loaded["checksum"] };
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

    static void ValidatePartyRanges(CellParty party)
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
            if (snap.Influence < 0 || snap.Influence > 100)
                throw new SaveLoadException("invalid_party", "influence must be 0..100", "payload.party.members.snapshot.influence");
            foreach (var pair in snap.Characteristics)
            {
                if (pair.Value < 1 || pair.Value > 100)
                    throw new SaveLoadException("invalid_party", "characteristics must be 1..100", "payload.party.members.snapshot.characteristics");
            }
            if (snap.Corruption < 0 || snap.Corruption > 100)
                throw new SaveLoadException("invalid_party", "corruption must be 0..100", "payload.party.members.snapshot.corruption");
            if (snap.Insanity < 0 || snap.Insanity > 100)
                throw new SaveLoadException("invalid_party", "insanity must be 0..100", "payload.party.members.snapshot.insanity");
            if (snap.FateMax < 0 || snap.FateMax > 20 || snap.FateCurrent < 0 || snap.FateCurrent > snap.FateMax)
                throw new SaveLoadException("invalid_party", "fate values are out of range", "payload.party.members.snapshot.fate_current");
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
}
