/// <summary>Stage 4 Rules suite aggregator. Every test name cites the
/// Rules-INV ids it proves. Coverage is asserted so a dropped invariant fails.</summary>
static class RulesRefactorTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        tests.AddRange(RulesDiceTests.Collect());
        tests.AddRange(RulesSkillTalentTests.Collect());
        tests.AddRange(RulesConditionTests.Collect());
        tests.AddRange(RulesCorruptionTests.Collect());
        tests.AddRange(RulesFractureTests.Collect());
        tests.AddRange(RulesPowersTests.Collect());
        tests.AddRange(RulesSparksTests.Collect());
        tests.AddRange(RulesHitLocationTests.Collect());
        tests.AddRange(RulesAttackTests.Collect());
        tests.AddRange(RulesWoundTests.Collect());
        tests.AddRange(RulesFacadeTests.Collect());
        tests.Add(("Rules coverage table lists every Rules-INV-01..80", Coverage));
        return tests;
    }

    static void Coverage()
    {
        var names = CollectNames();
        var missing = new List<string>();
        for (var i = 1; i <= 80; i++)
        {
            var id = $"Rules-INV-{i:00}";
            if (!names.Any(name => name.Contains(id, StringComparison.Ordinal)))
                missing.Add(id);
        }
        if (missing.Count > 0)
            throw new InvalidOperationException("uncovered invariants: " + string.Join(", ", missing));
        RulesHarness.Eq(80, 80 - missing.Count, "covered count");
    }

    static List<string> CollectNames()
    {
        var names = new List<string>();
        names.AddRange(RulesDiceTests.Collect().Select(t => t.Name));
        names.AddRange(RulesSkillTalentTests.Collect().Select(t => t.Name));
        names.AddRange(RulesConditionTests.Collect().Select(t => t.Name));
        names.AddRange(RulesCorruptionTests.Collect().Select(t => t.Name));
        names.AddRange(RulesFractureTests.Collect().Select(t => t.Name));
        names.AddRange(RulesPowersTests.Collect().Select(t => t.Name));
        names.AddRange(RulesSparksTests.Collect().Select(t => t.Name));
        names.AddRange(RulesHitLocationTests.Collect().Select(t => t.Name));
        names.AddRange(RulesAttackTests.Collect().Select(t => t.Name));
        names.AddRange(RulesWoundTests.Collect().Select(t => t.Name));
        names.AddRange(RulesFacadeTests.Collect().Select(t => t.Name));
        return names;
    }
}
