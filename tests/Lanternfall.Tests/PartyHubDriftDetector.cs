using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using Lanternfall.Core;

/// <summary>
/// Field-by-field comparison of <see cref="CellParty"/> member state against
/// <see cref="CampaignHubState.Members"/>. Task 5 records drift only; Task 6
/// is the single-owner refactor that must drive this detector to zero.
/// </summary>
static class PartyHubDriftDetector
{
    public const string Task6Reference = "Task 6";

    /// <summary>
    /// Known party/hub divergences observed on current <c>main</c>. Each entry
    /// is an expected failure until Task 6 makes one store the owner.
    /// Matching is field name plus a step-category substring so a new field,
    /// or a known field drifting in a new category, still fails the suite.
    /// </summary>
    public static readonly KnownDriftEntry[] KnownDrift =
    [
        new("notes", "", Task6Reference,
            "CellParty.Notes is set to 'Emberreach retinue' at chargen; CampaignHubState.Notes stays empty. Present from chargen through save/load."),
        new("snapshot.wounds", "downtime resolve", Task6Reference,
            "ResolveDowntime heals hub snapshots only. Party wounds stay at the post-battle value until SaveGame copies hub onto party."),
        new("snapshot.wounds", "after downtime", Task6Reference,
            "Wound drift from ResolveDowntime remains visible on the next case until a hub-to-party copy."),
        new("snapshot.wounds", "use_pier_nine_mark", Task6Reference,
            "Wound drift from ResolveDowntime remains visible on the next case until a hub-to-party copy."),
        new("snapshot.xp", "downtime resolve", Task6Reference,
            "drill_and_study awards XP on the hub snapshot only. Party XP stays unchanged until SaveGame copies hub onto party."),
        new("snapshot.xp", "after downtime", Task6Reference,
            "XP drift from drill_and_study remains visible on the next case until a hub-to-party copy."),
        new("snapshot.xp", "use_pier_nine_mark", Task6Reference,
            "XP drift from drill_and_study remains visible on the next case until a hub-to-party copy."),
        new("snapshot.xp_total", "downtime resolve", Task6Reference,
            "drill_and_study awards XP on the hub snapshot only. Party xp_total stays unchanged until SaveGame copies hub onto party."),
        new("snapshot.xp_total", "after downtime", Task6Reference,
            "xp_total drift from drill_and_study remains visible on the next case until a hub-to-party copy."),
        new("snapshot.xp_total", "use_pier_nine_mark", Task6Reference,
            "xp_total drift from drill_and_study remains visible on the next case until a hub-to-party copy."),
    ];

    static readonly HashSet<string> SnapshotSkip = new(StringComparer.Ordinal)
    {
        // Derived from stored wound / critical-damage fields.
        nameof(MemberSnapshot.Dead),
        nameof(MemberSnapshot.Incapacitated),
        nameof(MemberSnapshot.LightlyWounded),
    };

    public static IReadOnlyList<PartyHubDivergence> Collect(GameShell shell, string step)
    {
        if (shell.Party is null || shell.CampaignState is null)
            return [];
        return Collect(shell.Party, shell.CampaignState.Hub, step);
    }

    public static IReadOnlyList<PartyHubDivergence> Collect(CellParty party, CampaignHubState hub, string step)
    {
        var found = new List<PartyHubDivergence>();
        ComparePartyHubFields(party, hub, step, found);

        var hubById = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
        foreach (var hubMember in hub.Members)
        {
            var id = SaveLoad.Str(hubMember, "id");
            if (string.IsNullOrEmpty(id))
            {
                found.Add(Div(step, "", "hub.id", "(missing)", Format(hubMember), "hub member is missing an id"));
                continue;
            }
            if (!hubById.TryAdd(id, hubMember))
                found.Add(Div(step, id, "hub.id", id, id, "duplicate hub member id"));
        }

        var partyIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in party.Members)
        {
            partyIds.Add(member.Id);
            if (!hubById.TryGetValue(member.Id, out var hubMember))
            {
                found.Add(Div(step, member.Id, "roster", "present", "missing", "party member is missing from the hub roster"));
                continue;
            }
            CompareMember(step, member, hubMember, found);
        }

        foreach (var hubId in hubById.Keys)
        {
            if (!partyIds.Contains(hubId))
                found.Add(Div(step, hubId, "roster", "missing", "present", "hub member is missing from the party roster"));
        }

        return found;
    }

    public static void AssertNoUnexpectedDrift(GameShell shell, string step)
    {
        if (shell.Party is null || shell.CampaignState is null)
            return;
        AssertNoUnexpectedDrift(shell.Party, shell.CampaignState.Hub, step);
    }

    public static void AssertNoUnexpectedDrift(CellParty party, CampaignHubState hub, string step)
    {
        var unexpected = Unexpected(Collect(party, hub, step));
        if (unexpected.Count == 0)
            return;
        throw new InvalidOperationException(FormatReport(unexpected, unexpectedOnly: true));
    }

    public static IReadOnlyList<PartyHubDivergence> Unexpected(IEnumerable<PartyHubDivergence> divergences) =>
        divergences.Where(item => !IsKnown(item)).ToList();

    public static IReadOnlyList<PartyHubDivergence> Known(IEnumerable<PartyHubDivergence> divergences) =>
        divergences.Where(IsKnown).ToList();

    public static bool IsKnown(PartyHubDivergence divergence) =>
        KnownDrift.Any(entry => entry.Matches(divergence));

    public static IReadOnlyList<string> KnownFields =>
        KnownDrift.Select(entry => entry.Field).Distinct(StringComparer.Ordinal).ToList();

    public static string FormatReport(IEnumerable<PartyHubDivergence> divergences, bool unexpectedOnly = false)
    {
        var rows = divergences.ToList();
        if (rows.Count == 0)
            return unexpectedOnly ? "no unexpected party/hub drift" : "no party/hub drift";
        var sb = new StringBuilder();
        sb.Append(unexpectedOnly ? "unexpected party/hub drift" : "party/hub drift");
        sb.Append(" (").Append(rows.Count).AppendLine("):");
        foreach (var row in rows)
        {
            sb.Append("  [").Append(row.Step).Append("] member=").Append(row.MemberId)
                .Append(" field=").Append(row.Field)
                .Append(" party=").Append(row.PartyValue)
                .Append(" hub=").Append(row.HubValue);
            if (!string.IsNullOrEmpty(row.Note))
                sb.Append(" (").Append(row.Note).Append(')');
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    static void ComparePartyHubFields(CellParty party, CampaignHubState hub, string step, List<PartyHubDivergence> found)
    {
        CompareValue(step, "", "stash", party.SharedStash, hub.Stash, found);
        CompareValue(step, "", "notes", party.Notes ?? "", hub.Notes ?? "", found);
    }

    static void CompareMember(string step, PartyMember party, Dictionary<string, object?> hub, List<PartyHubDivergence> found)
    {
        CompareValue(step, party.Id, "id", party.Id, SaveLoad.Str(hub, "id"), found);
        CompareValue(step, party.Id, "name", party.Name, SaveLoad.Str(hub, "name"), found);
        CompareValue(step, party.Id, "role", party.Role, SaveLoad.Str(hub, "role"), found);
        CompareValue(step, party.Id, "formation_slot", party.FormationSlot, SaveLoad.Str(hub, "formation_slot"), found);
        CompareValue(step, party.Id, "active", party.Active, SaveLoad.Bool(hub, "active", true), found);

        var hubSnap = SnapshotFromHub(hub);
        CompareValue(step, party.Id, "snapshot.name", party.Snapshot.Name, hubSnap.Name, found);
        if (!string.Equals(party.Name, party.Snapshot.Name, StringComparison.Ordinal))
            found.Add(Div(step, party.Id, "name_vs_snapshot", party.Name, party.Snapshot.Name, "party callsign/name disagrees with party snapshot name"));
        var hubName = SaveLoad.Str(hub, "name");
        if (!string.Equals(hubName, hubSnap.Name, StringComparison.Ordinal))
            found.Add(Div(step, party.Id, "hub_name_vs_snapshot", hubName, hubSnap.Name, "hub callsign/name disagrees with hub snapshot name"));

        foreach (var prop in typeof(MemberSnapshot).GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!prop.CanRead || SnapshotSkip.Contains(prop.Name))
                continue;
            if (prop.GetIndexParameters().Length > 0)
                continue;
            var field = "snapshot." + ToSnake(prop.Name);
            CompareValue(step, party.Id, field, prop.GetValue(party.Snapshot), prop.GetValue(hubSnap), found);
        }
    }

    static MemberSnapshot SnapshotFromHub(Dictionary<string, object?> hub)
    {
        if (hub.TryGetValue("snapshot", out var snap) && snap is Dictionary<string, object?> dict)
            return MemberSnapshot.FromDict(dict);
        if (hub.TryGetValue("character", out var character) && character is Dictionary<string, object?> charDict)
            return MemberSnapshot.FromDict(charDict);
        return MemberSnapshot.FromDict(hub);
    }

    static void CompareValue(string step, string memberId, string field, object? partyValue, object? hubValue, List<PartyHubDivergence> found)
    {
        if (ValuesEqual(partyValue, hubValue))
            return;
        found.Add(Div(step, memberId, field, Format(partyValue), Format(hubValue), ""));
    }

    static bool ValuesEqual(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return left is null && right is null;
        if (left is string || right is string || left.GetType().IsPrimitive || right.GetType().IsPrimitive
            || left is decimal || right is decimal)
            return string.Equals(Convert.ToString(left, CultureInfo.InvariantCulture), Convert.ToString(right, CultureInfo.InvariantCulture), StringComparison.Ordinal);

        if (left is IDictionary leftDict && right is IDictionary rightDict)
            return DictEqual(leftDict, rightDict);
        if (left is IEnumerable leftList && right is IEnumerable rightList && left is not string && right is not string)
            return ListEqual(leftList, rightList);
        return Equals(left, right);
    }

    static bool DictEqual(IDictionary left, IDictionary right)
    {
        if (left.Count != right.Count) return false;
        foreach (DictionaryEntry entry in left)
        {
            if (!right.Contains(entry.Key)) return false;
            if (!ValuesEqual(entry.Value, right[entry.Key])) return false;
        }
        return true;
    }

    static bool ListEqual(IEnumerable left, IEnumerable right)
    {
        var a = left.Cast<object?>().ToList();
        var b = right.Cast<object?>().ToList();
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (!ValuesEqual(a[i], b[i])) return false;
        return true;
    }

    static string Format(object? value)
    {
        if (value is null) return "null";
        if (value is string text) return text.Length == 0 ? "\"\"" : text;
        if (value is bool flag) return flag ? "true" : "false";
        if (value is IDictionary dict)
        {
            var parts = new List<string>();
            foreach (DictionaryEntry entry in dict)
                parts.Add(Format(entry.Key) + "=" + Format(entry.Value));
            parts.Sort(StringComparer.Ordinal);
            return "{" + string.Join(", ", parts) + "}";
        }
        if (value is IEnumerable list && value is not string)
            return "[" + string.Join(", ", list.Cast<object?>().Select(Format)) + "]";
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? value.ToString() ?? "";
    }

    static PartyHubDivergence Div(string step, string memberId, string field, string party, string hub, string note) =>
        new(step, memberId, field, party, hub, note);

    static string ToSnake(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c))
            {
                if (i > 0) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}

sealed record PartyHubDivergence(
    string Step,
    string MemberId,
    string Field,
    string PartyValue,
    string HubValue,
    string Note);

sealed record KnownDriftEntry(string Field, string StepContains, string Task, string Reason)
{
    public bool Matches(PartyHubDivergence divergence) =>
        string.Equals(Field, divergence.Field, StringComparison.Ordinal)
        && (StepContains.Length == 0 || divergence.Step.Contains(StepContains, StringComparison.OrdinalIgnoreCase));
}
