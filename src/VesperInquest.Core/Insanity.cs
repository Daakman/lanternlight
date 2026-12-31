using System.Text.Json;

namespace VesperInquest.Core;

/// <summary>One Mental Fracture disorder and its current severity.</summary>
public sealed class DisorderState
{
    public required string Id { get; set; }
    public string Severity { get; set; } = "minor";
}

/// <summary>Mental Fracture stage snapshot. Ported from prototype/insanity.py.</summary>
public sealed record InsanityStage(
    string Id,
    string Label,
    int Min,
    int Max,
    int? Threshold,
    string? TraumaSeverity,
    string? DisorderSeverity,
    bool EscalateExisting,
    bool WillpowerTest,
    bool MindShattered,
    int Fracture);

public sealed record TraumaOutcome(
    int Roll,
    string Id,
    string Name,
    bool WillpowerTest,
    bool Mitigated,
    int? TestRoll,
    int? TestTarget,
    bool? TestSuccess,
    int FracturePoints);

public sealed record DisorderChange(
    string Id,
    string Severity,
    bool Escalated,
    string? Previous,
    string? RolledId,
    int? Roll);

public sealed record InsanityThresholdEvent(
    int Threshold,
    string StageId,
    string? TraumaSeverity,
    TraumaOutcome Trauma,
    int DisorderTestRoll,
    int DisorderTestTarget,
    bool DisorderTestSuccess,
    DisorderChange? Disorder);

public sealed record InsanityResult(
    int Old,
    int New,
    int Gained,
    int Requested,
    IReadOnlyList<int> ThresholdsCrossed,
    IReadOnlyList<InsanityThresholdEvent> Events,
    IReadOnlyList<DisorderState> Disorders,
    bool MindShattered,
    InsanityStage Stage);

public sealed record FearResult(
    int FearRating,
    string RatingLabel,
    int RatingModifier,
    int TalentBonus,
    int Modifier,
    int Target,
    int Roll,
    bool Success,
    int DegreesOfFailure,
    int? ShockRoll,
    int? ShockTotal,
    string? ShockId,
    string? ShockName,
    int ShockFracturePoints,
    int FractureAwarded,
    int JadedReduction,
    InsanityResult? InsanityResult,
    DisorderChange? ShockDisorder);

/// <summary>Mental Fracture (insanity), Trauma, Disorders, Fear, and Shock.
/// Ported from prototype/insanity.py.</summary>
public static class Insanity
{
    public static InsanityStage GetInsanityStage(int insanity, GameData data)
    {
        if (insanity is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(insanity), "insanity must be 0..100");
        foreach (var stage in data["insanity"].GetProperty("stages").EnumerateArray())
        {
            var min = stage.GetProperty("min").GetInt32();
            var max = stage.GetProperty("max").GetInt32();
            if (min <= insanity && insanity <= max)
            {
                int? threshold = stage.TryGetProperty("threshold", out var t) && t.ValueKind == JsonValueKind.Number
                    ? t.GetInt32() : null;
                var trauma = stage.TryGetProperty("trauma_severity", out var ts) && ts.ValueKind == JsonValueKind.String
                    ? ts.GetString() : null;
                var disorder = stage.TryGetProperty("disorder_severity", out var ds) && ds.ValueKind == JsonValueKind.String
                    ? ds.GetString() : null;
                return new InsanityStage(
                    stage.GetProperty("id").GetString()!,
                    stage.GetProperty("label").GetString()!,
                    min, max, threshold, trauma, disorder,
                    JsonHelpers.BoolOr(stage, "escalate_existing", false),
                    JsonHelpers.BoolOr(stage, "willpower_test", false),
                    JsonHelpers.BoolOr(stage, "mind_shattered", false),
                    insanity);
            }
        }
        throw new InvalidOperationException($"no insanity stage for {insanity}");
    }

    private static List<string> SeverityOrder(JsonElement payload) =>
        payload.GetProperty("severity_order").EnumerateArray().Select(v => v.GetString()!).ToList();

    private static int SeverityRank(JsonElement payload, string severity)
    {
        var order = SeverityOrder(payload);
        var idx = order.IndexOf(severity);
        return idx < 0 ? 0 : idx;
    }

    private static string EscalateSeverity(JsonElement payload, string severity)
    {
        var order = SeverityOrder(payload);
        var idx = SeverityRank(payload, severity);
        return order[Math.Min(idx + 1, order.Count - 1)];
    }

    private static string DisorderId(Dictionary<string, object?> entry) =>
        Convert.ToString(entry.GetValueOrDefault("id")) ?? "";

    private static string DisorderSeverity(Dictionary<string, object?> entry) =>
        Convert.ToString(entry.GetValueOrDefault("severity")) ?? "minor";

    private static Dictionary<string, object?>? FindDisorder(MemberSnapshot character, string disorderId) =>
        character.Disorders.FirstOrDefault(d => DisorderId(d) == disorderId);

    private static DisorderChange AssignOrEscalate(MemberSnapshot character, JsonElement payload, string disorderId, string severity, bool escalateExisting)
    {
        var existing = FindDisorder(character, disorderId);
        if (existing is not null)
        {
            var old = DisorderSeverity(existing);
            existing["severity"] = EscalateSeverity(payload, old);
            return new DisorderChange(disorderId, DisorderSeverity(existing), true, old, disorderId, null);
        }
        if (escalateExisting && character.Disorders.Count > 0)
        {
            var target = character.Disorders[0];
            var old = DisorderSeverity(target);
            target["severity"] = EscalateSeverity(payload, old);
            return new DisorderChange(DisorderId(target), DisorderSeverity(target), true, old, disorderId, null);
        }
        character.Disorders.Add(new Dictionary<string, object?> { ["id"] = disorderId, ["severity"] = severity });
        return new DisorderChange(disorderId, severity, false, null, disorderId, null);
    }

    private static TraumaOutcome ResolveTrauma(IRng rng, MemberSnapshot character, JsonElement payload, int testModifier)
    {
        var roll = Dice.RollD100(rng);
        var entry = Corruption.LookupBand(payload.GetProperty("trauma"), roll);
        var immediate = entry.GetProperty("immediate");
        var insanityPoints = JsonHelpers.IntOr(immediate, "fracture_points", 0);
        var needsTest = JsonHelpers.BoolOr(entry, "willpower_test", false);
        int? testRoll = null, testTarget = null;
        bool? testSuccess = null;
        var mitigated = false;
        if (needsTest)
        {
            var result = Dice.RollTest(rng, character.Characteristics["wp"] + testModifier);
            testRoll = result.Roll;
            testTarget = result.Target;
            testSuccess = result.Success;
            if (result.Success)
            {
                mitigated = true;
                if (entry.TryGetProperty("mitigated", out var mit))
                    insanityPoints = JsonHelpers.IntOr(mit, "fracture_points", 0);
                else
                    insanityPoints = 0;
            }
        }
        return new TraumaOutcome(
            roll, entry.GetProperty("id").GetString()!, entry.GetProperty("name").GetString()!,
            needsTest, mitigated, testRoll, testTarget, testSuccess, insanityPoints);
    }

    private static (List<int> Crossed, List<InsanityThresholdEvent> Events, int Extra) ProcessThresholds(
        IRng rng, MemberSnapshot character, GameData data, JsonElement payload, int old, int neu, int testModifier)
    {
        var crossed = payload.GetProperty("thresholds").EnumerateArray()
            .Select(v => v.GetInt32()).Where(t => old < t && t <= neu).ToList();
        var events = new List<InsanityThresholdEvent>();
        var extra = 0;
        foreach (var threshold in crossed)
        {
            var stage = GetInsanityStage(threshold, data);
            var trauma = ResolveTrauma(rng, character, payload, testModifier);
            extra += trauma.FracturePoints;
            var disorderTest = Dice.RollTest(rng, character.Characteristics["wp"] + testModifier);
            DisorderChange? disorder = null;
            if (!disorderTest.Success)
            {
                var disorderRoll = Dice.RollD100(rng);
                var rolled = Corruption.LookupBand(payload.GetProperty("disorders"), disorderRoll);
                var rolledId = rolled.GetProperty("id").GetString()!;
                disorder = AssignOrEscalate(
                    character, payload, rolledId, stage.DisorderSeverity ?? "minor", stage.EscalateExisting)
                    with { Roll = disorderRoll, RolledId = rolledId };
            }
            events.Add(new InsanityThresholdEvent(
                threshold, stage.Id, stage.TraumaSeverity, trauma,
                disorderTest.Roll, disorderTest.Target, disorderTest.Success, disorder));
        }
        return (crossed, events, extra);
    }

    /// <summary>Add Mental Fracture, resolve newly crossed thresholds, and flag a shattered mind.</summary>
    public static InsanityResult GainInsanity(IRng rng, MemberSnapshot character, int points, GameData data, int testModifier = 0)
    {
        if (points < 0)
            throw new ArgumentOutOfRangeException(nameof(points), "insanity gain must be >= 0");
        Corruption.EnsureAfflictionState(character);
        var payload = data["insanity"];
        var old = character.Fracture;
        var neu = Math.Min(JsonHelpers.IntOr(payload, "max", 100), old + points);
        character.Fracture = neu;
        var allCrossed = new List<int>();
        var events = new List<InsanityThresholdEvent>();
        var pending = neu;
        var cursor = old;
        for (var safety = 0; safety < 8; safety++)
        {
            var (crossed, batch, extra) = ProcessThresholds(rng, character, data, payload, cursor, pending, testModifier);
            allCrossed.AddRange(crossed);
            events.AddRange(batch);
            if (extra <= 0)
                break;
            cursor = character.Fracture;
            character.Fracture = Math.Min(JsonHelpers.IntOr(payload, "max", 100), character.Fracture + extra);
            pending = character.Fracture;
            if (pending == cursor)
                break;
        }
        if (character.Fracture >= JsonHelpers.IntOr(payload, "shattered_at", 100))
            character.MindShattered = true;
        return new InsanityResult(
            old, character.Fracture, character.Fracture - old, points, allCrossed, events,
            character.Disorders.Select(d => new DisorderState { Id = DisorderId(d), Severity = DisorderSeverity(d) }).ToList(),
            character.MindShattered, GetInsanityStage(character.Fracture, data));
    }

    /// <summary>Lower Mental Fracture. Disorders persist. Shattered minds cannot recover.</summary>
    public static Dictionary<string, object?> ReduceInsanity(MemberSnapshot character, int points)
    {
        if (points < 0)
            throw new ArgumentOutOfRangeException(nameof(points), "insanity reduction must be >= 0");
        Corruption.EnsureAfflictionState(character);
        var old = character.Fracture;
        if (character.MindShattered)
        {
            return new Dictionary<string, object?>
            {
                ["ok"] = false, ["reason"] = "mind shattered",
                ["old"] = old, ["new"] = old, ["removed"] = 0,
                ["disorders"] = character.Disorders.Select(d => new Dictionary<string, object?>(d)).ToList(),
                ["mind_shattered"] = true,
            };
        }
        character.Fracture = Math.Max(0, old - points);
        return new Dictionary<string, object?>
        {
            ["ok"] = true, ["reason"] = "",
            ["old"] = old, ["new"] = character.Fracture, ["removed"] = old - character.Fracture,
            ["disorders"] = character.Disorders.Select(d => new Dictionary<string, object?>(d)).ToList(),
            ["mind_shattered"] = character.MindShattered,
        };
    }

    private static JsonElement FearRating(JsonElement payload, int fearRating)
    {
        foreach (var entry in payload.GetProperty("fear_ratings").EnumerateArray())
            if (entry.GetProperty("rating").GetInt32() == fearRating)
                return entry;
        throw new ArgumentOutOfRangeException(nameof(fearRating), $"fear rating must be 1-4, got {fearRating}");
    }

    /// <summary>Willpower test versus Fear. Failure rolls Shock as d100 + 10 * DoF.</summary>
    public static FearResult ResolveFearTest(IRng rng, MemberSnapshot character, int fearRating, GameData data, int modifier = 0)
    {
        Corruption.EnsureAfflictionState(character);
        var payload = data["insanity"];
        var rating = FearRating(payload, fearRating);
        var talentBonus = Corruption.TalentEffectBonus(character, data, "fear_test_bonus")
                        + Corruption.TalentEffectBonus(character, data, "corruption_resist_bonus");
        var ratingModifier = rating.GetProperty("modifier").GetInt32();
        var target = character.Characteristics["wp"] + ratingModifier + modifier + talentBonus;
        var result = Dice.RollTest(rng, target);
        if (result.Success)
        {
            return new FearResult(
                fearRating, rating.GetProperty("label").GetString()!, ratingModifier, talentBonus, modifier,
                result.Target, result.Roll, true, result.DegreesOfFailure,
                null, null, null, null, 0, 0, 0, null, null);
        }
        var shockRoll = Dice.RollD100(rng);
        var shockTotal = shockRoll + 10 * result.DegreesOfFailure;
        var shock = Corruption.LookupBand(payload.GetProperty("shock"), shockTotal);
        var shockPoints = JsonHelpers.IntOr(shock, "fracture_points", 0);
        var awarded = shockPoints;
        var reduction = Corruption.TalentEffectBonus(character, data, "shock_fracture_reduction");
        if (reduction != 0)
            awarded = Math.Max(0, awarded - reduction);
        InsanityResult? insanityResult = null;
        if (awarded > 0)
            insanityResult = GainInsanity(rng, character, awarded, data, testModifier: modifier);
        DisorderChange? shockDisorder = null;
        if (shock.TryGetProperty("effects", out var effects)
            && JsonHelpers.BoolOr(effects, "gain_disorder", false)
            && !character.MindShattered)
        {
            var disorderRoll = Dice.RollD100(rng);
            var rolled = Corruption.LookupBand(payload.GetProperty("disorders"), disorderRoll);
            var rolledId = rolled.GetProperty("id").GetString()!;
            shockDisorder = AssignOrEscalate(character, payload, rolledId, "severe", false)
                with { Roll = disorderRoll, RolledId = rolledId };
        }
        return new FearResult(
            fearRating, rating.GetProperty("label").GetString()!, ratingModifier, talentBonus, modifier,
            result.Target, result.Roll, false, result.DegreesOfFailure,
            shockRoll, shockTotal, shock.GetProperty("id").GetString(), shock.GetProperty("name").GetString(),
            shockPoints, awarded, reduction, insanityResult, shockDisorder);
    }
}
