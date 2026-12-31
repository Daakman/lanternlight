using System.Text.Json;
using VesperInquest.Core;

static class InvestigationParity
{
    public static List<(string Name, Action Body)> Collect(GameData data)
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        JsonElement Fixtures()
        {
            return JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.FindTestsDir(), "investigation_parity_fixtures.json"))).RootElement.Clone();
        }

        MemberSnapshot FixtureCharacter(JsonElement spec)
        {
            var fixtures = Fixtures();
            var baseSpec = fixtures.GetProperty("base_character");
            var chars = baseSpec.GetProperty("characteristics").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
            if (spec.TryGetProperty("characteristics", out var charOver))
                foreach (var p in charOver.EnumerateObject()) chars[p.Name] = p.Value.GetInt32();
            var skills = baseSpec.GetProperty("skills").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());
            var talents = spec.TryGetProperty("talents", out var talentOver)
                ? talentOver.EnumerateArray().Select(v => v.GetString()!).ToList()
                : baseSpec.GetProperty("talents").EnumerateArray().Select(v => v.GetString()!).ToList();
            return new MemberSnapshot
            {
                Name = baseSpec.GetProperty("name").GetString()!,
                HomeworldId = baseSpec.GetProperty("homeworld_id").GetString()!,
                CareerId = baseSpec.GetProperty("career_id").GetString()!,
                Characteristics = chars,
                Skills = skills,
                Talents = talents,
                Sway = spec.TryGetProperty("sway", out var inf) ? inf.GetInt32() : baseSpec.GetProperty("sway").GetInt32(),
                Fatigue = spec.TryGetProperty("fatigue", out var fat) ? fat.GetInt32() : 0,
                MaxWounds = baseSpec.GetProperty("max_wounds").GetInt32(),
                Wounds = baseSpec.GetProperty("wounds").GetInt32(),
            };
        }

        Test("investigation data file loads", () =>
        {
            Eq(50, data["investigation"].GetProperty("discretion").GetProperty("default").GetInt32());
            Eq(25, data["investigation"].GetProperty("sway").GetProperty("default").GetInt32());
            Eq(-60, data["investigation"].GetProperty("availability_modifiers").GetProperty("fabled").GetInt32());
            var generated = new MemberSnapshot { Name = "Hero", HomeworldId = "foundry_world", CareerId = "case_scribe" };
            Eq(25, generated.Sway);
        });

        Test("legacy saves hydrate default sway", () =>
        {
            var generated = new MemberSnapshot { Name = "Hero", HomeworldId = "spire_city", CareerId = "lanternate_watcher" };
            generated.Sway = 41;
            var payload = generated.ToDict();
            Eq(41, MemberSnapshot.FromDict(payload).Sway);
            payload.Remove("sway");
            Eq(25, MemberSnapshot.FromDict(payload).Sway);
        });

        Test("discretion band parity fixtures", () =>
        {
            foreach (var fixture in Fixtures().GetProperty("discretion_bands").EnumerateArray())
            {
                var band = Investigation.GetDiscretionBand(fixture.GetProperty("discretion").GetInt32(), data);
                Eq(fixture.GetProperty("id").GetString(), band.Id);
                Eq(fixture.GetProperty("label").GetString(), band.Label);
                Eq(fixture.GetProperty("covert_modifier").GetInt32(), band.CovertModifier);
                Eq(fixture.GetProperty("requisition_modifier").GetInt32(), band.RequisitionModifier);
            }
        });

        Test("adjust discretion parity fixtures", () =>
        {
            foreach (var fixture in Fixtures().GetProperty("adjust_discretion").EnumerateArray())
            {
                var investigationState = Investigation.NewInvestigationState(data, discretion: fixture.GetProperty("discretion").GetInt32());
                var result = Investigation.AdjustDiscretion(investigationState, fixture.GetProperty("delta").GetInt32(), data, fixture.GetProperty("reason").GetString()!);
                var expected = fixture.GetProperty("expected");
                var id = fixture.GetProperty("id").GetString();
                Eq(expected.GetProperty("discretion").GetInt32(), result.Discretion, id);
                Eq(expected.GetProperty("delta").GetInt32(), result.Delta, id);
                Eq(expected.GetProperty("band_id").GetString(), result.BandId, id);
                Eq(expected.GetProperty("covert_modifier").GetInt32(), result.CovertModifier, id);
            }
        });

        Test("discretion event parity fixtures", () =>
        {
            foreach (var fixture in Fixtures().GetProperty("discretion_events").EnumerateArray())
            {
                var investigationState = Investigation.NewInvestigationState(data, discretion: fixture.GetProperty("start").GetInt32());
                var result = Investigation.ApplyDiscretionEvent(investigationState, fixture.GetProperty("id").GetString()!, data);
                var expected = fixture.GetProperty("expected");
                var id = fixture.GetProperty("id").GetString();
                Eq(expected.GetProperty("discretion").GetInt32(), result.Discretion, id);
                Eq(expected.GetProperty("delta").GetInt32(), result.Delta, id);
                Eq(expected.GetProperty("band_id").GetString(), result.BandId, id);
                Eq(expected.GetProperty("heat").GetInt32(), result.Heat, id);
                Eq(expected.GetProperty("clock").GetInt32(), result.Clock, id);
            }
        });

        Test("requisition parity fixtures", () =>
        {
            foreach (var fixture in Fixtures().GetProperty("requisition").EnumerateArray())
            {
                var character = FixtureCharacter(fixture);
                InvestigationState? investigationState = null;
                if (fixture.TryGetProperty("discretion", out var discretion) || BoolOr(fixture, "flash_seal", false))
                    investigationState = Investigation.NewInvestigationState(data, discretion: fixture.TryGetProperty("discretion", out discretion) ? discretion.GetInt32() : 50);
                var result = Investigation.RequisitionItem(
                    new StubRng(Values(fixture)), character, fixture.GetProperty("item_id").GetString()!, data,
                    investigationState, BoolOr(fixture, "flash_seal", false));
                var expected = fixture.GetProperty("expected");
                var id = fixture.GetProperty("id").GetString();
                Eq(expected.GetProperty("success").GetBoolean(), result.Success, id);
                Eq(expected.GetProperty("roll").GetInt32(), result.Roll, id);
                Eq(expected.GetProperty("target").GetInt32(), result.Target, id);
                if (expected.TryGetProperty("dos", out var dos)) Eq(dos.GetInt32(), result.Dos, id);
                if (expected.TryGetProperty("dof", out var dof)) Eq(dof.GetInt32(), result.Dof, id);
                if (expected.TryGetProperty("availability", out var avail)) Eq(avail.GetString(), result.Availability, id);
                if (expected.TryGetProperty("peer_bonus", out var peer)) Eq(peer.GetInt32(), result.PeerBonus, id);
                if (expected.TryGetProperty("streetwise_bonus", out var street)) Eq(street.GetInt32(), result.StreetwiseBonus, id);
                if (expected.TryGetProperty("seal_bonus", out var seal)) Eq(seal.GetInt32(), result.SealBonus, id);
                if (expected.TryGetProperty("scrutiny_modifier", out var scrutiny)) Eq(scrutiny.GetInt32(), result.ScrutinyModifier, id);
                Eq(expected.TryGetProperty("discretion_delta", out var sd) ? sd.GetInt32() : 0, result.DiscretionDelta, id);
                Eq(expected.GetProperty("inventory_contains").GetBoolean(), character.Inventory.Contains(fixture.GetProperty("item_id").GetString()!), id);
                if (expected.TryGetProperty("discretion", out var left)) Eq(left.GetInt32(), investigationState!.Discretion, id);
            }
        });

        Test("investigation lead parity fixtures", () =>
        {
            foreach (var fixture in Fixtures().GetProperty("investigation").EnumerateArray())
            {
                var character = FixtureCharacter(fixture);
                var investigationState = Investigation.NewInvestigationState(data, discretion: fixture.GetProperty("discretion").GetInt32());
                var result = Investigation.InvestigateLead(
                    new StubRng(Values(fixture)), character, investigationState,
                    fixture.GetProperty("lead_id").GetString()!,
                    fixture.GetProperty("skill_id").GetString()!,
                    fixture.GetProperty("difficulty").GetString()!,
                    data);
                var expected = fixture.GetProperty("expected");
                var id = fixture.GetProperty("id").GetString();
                Eq(expected.GetProperty("success").GetBoolean(), result.Success, id);
                Eq(expected.GetProperty("roll").GetInt32(), result.Roll, id);
                Eq(expected.GetProperty("target").GetInt32(), result.Target, id);
                if (expected.TryGetProperty("dos", out var dos)) Eq(dos.GetInt32(), result.Dos, id);
                if (expected.TryGetProperty("dof", out var dof)) Eq(dof.GetInt32(), result.Dof, id);
                Eq(NullString(expected, "clue_id"), result.ClueId, id);
                if (expected.TryGetProperty("insight_clue_id", out _))
                    Eq(NullString(expected, "insight_clue_id"), result.InsightClueId, id);
                Eq(expected.GetProperty("lead_status").GetString(), result.LeadStatus, id);
                if (expected.TryGetProperty("covert_modifier", out var covert)) Eq(covert.GetInt32(), result.CovertModifier, id);
                if (expected.TryGetProperty("condition_modifier", out var cond)) Eq(cond.GetInt32(), result.ConditionModifier, id);
                if (expected.TryGetProperty("clue_count", out var count)) Eq(count.GetInt32(), result.Progress.ClueCount, id);
                if (expected.TryGetProperty("resolved_leads", out var resolved))
                    True(resolved.EnumerateArray().Select(v => v.GetString()).SequenceEqual(result.Progress.ResolvedLeads), id);
                if (expected.TryGetProperty("heat", out var heat)) Eq(heat.GetInt32(), investigationState.Heat, id);
                if (expected.TryGetProperty("case_complete", out var complete)) Eq(complete.GetBoolean(), result.Progress.CaseComplete, id);
            }
        });

        Test("case completion parity fixture", () =>
        {
            var character = FixtureCharacter(Fixtures().GetProperty("base_character"));
            var investigationState = Investigation.NewInvestigationState(data);
            var spec = Fixtures().GetProperty("case_completion");
            foreach (var step in spec.GetProperty("steps").EnumerateArray())
            {
                Investigation.InvestigateLead(new StubRng(Values(step)), character, investigationState,
                    step.GetProperty("lead_id").GetString()!, step.GetProperty("skill_id").GetString()!,
                    "normal", data);
            }
            var progress = Investigation.CheckCaseProgress(investigationState);
            var expected = spec.GetProperty("expected");
            Eq(expected.GetProperty("clue_count").GetInt32(), progress.ClueCount);
            True(expected.GetProperty("resolved_leads").EnumerateArray().Select(v => v.GetString()).SequenceEqual(progress.ResolvedLeads));
            True(progress.ConclusionUnlocked);
            True(progress.CaseComplete);
        });

        Test("add clue is idempotent", () =>
        {
            var investigationState = Investigation.NewInvestigationState(data);
            Investigation.AddClue(investigationState, investigationState.ClueCatalog[0]);
            Investigation.AddClue(investigationState, investigationState.ClueCatalog[0]);
            Eq(1, Investigation.CheckCaseProgress(investigationState).ClueCount);
        });

        return tests;
    }

    static void Eq<T>(T expected, T actual, string? what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }
    static void True(bool condition, string? what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }
    static int[] Values(JsonElement spec) =>
        spec.TryGetProperty("values", out var values)
            ? values.EnumerateArray().Select(v => v.GetInt32()).ToArray()
            : [];
    static bool BoolOr(JsonElement obj, string name, bool fallback)
        => obj.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : fallback;
    static string? NullString(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.GetString() : null;

    sealed class RandomRng : IRng
    {
        private readonly Random _random;
        public RandomRng(int seed) => _random = new Random(seed);
        public int RandInt(int minInclusive, int maxInclusive) => _random.Next(minInclusive, maxInclusive + 1);
    }

    sealed class StubRng : IRng
    {
        private readonly Queue<int> _values;
        public StubRng(IEnumerable<int> values) => _values = new Queue<int>(values);
        public int RandInt(int minInclusive, int maxInclusive)
        {
            var v = _values.Dequeue();
            if (v < minInclusive || v > maxInclusive)
                throw new InvalidOperationException($"stub value {v} outside [{minInclusive},{maxInclusive}]");
            return v;
        }
    }
}
