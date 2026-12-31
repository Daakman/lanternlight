using VesperInquest.TestSupport;

static class EnvVarRenameTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        static void Eq<T>(T expected, T actual, string what = "")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
        }
        // Dictionary-backed getter: deterministic, no real environment.
        static Func<string, string?> Getter(Dictionary<string, string?> values) =>
            name => values.TryGetValue(name, out var value) ? value : null;

        Test("env rename: new VESPER_ name wins over legacy name", () =>
        {
            var values = new Dictionary<string, string?>
            {
                ["VESPER_FUZZ_STRICT"] = "1",
                ["LANTERNFALL_FUZZ_STRICT"] = "0",
            };
            Eq("1", VesperEnvironment.Get("FUZZ_STRICT", Getter(values)));
            Eq("1", VesperEnvironment.Get("FUZZ_STRICT", "default", Getter(values)));
            Eq(1, VesperEnvironment.GetInt("FUZZ_STRICT", 99, Getter(values)));
        });

        Test("env rename: legacy name is used when new name is absent", () =>
        {
            var values = new Dictionary<string, string?> { ["LANTERNFALL_FUZZ_STEPS"] = "12" };
            Eq("12", VesperEnvironment.Get("FUZZ_STEPS", Getter(values)));
            Eq(12, VesperEnvironment.GetInt("FUZZ_STEPS", 36, Getter(values)));
        });

        Test("env rename: legacy name is used when new name is empty", () =>
        {
            var values = new Dictionary<string, string?>
            {
                ["VESPER_PLAYTEST_WIDTH"] = "",
                ["LANTERNFALL_PLAYTEST_WIDTH"] = "1920",
            };
            Eq("1920", VesperEnvironment.Get("PLAYTEST_WIDTH", Getter(values)));
            Eq(1920, VesperEnvironment.GetInt("PLAYTEST_WIDTH", 1280, Getter(values)));
        });

        Test("env rename: neither name set gives the default", () =>
        {
            var empty = Getter(new Dictionary<string, string?>());
            Eq(null, VesperEnvironment.Get("REPORT", empty));
            Eq("fallback", VesperEnvironment.Get("REPORT", "fallback", empty));
            Eq(720, VesperEnvironment.GetInt("PLAYTEST_HEIGHT", 720, empty));
        });

        Test("env rename: unparsable int falls back to the default", () =>
        {
            var values = new Dictionary<string, string?> { ["VESPER_FUZZ_SEEDS"] = "many" };
            Eq(2, VesperEnvironment.GetInt("FUZZ_SEEDS", 2, Getter(values)));
            var emptyNew = new Dictionary<string, string?>
            {
                ["VESPER_FUZZ_SEEDS"] = "",
                ["LANTERNFALL_FUZZ_SEEDS"] = "not-a-number",
            };
            Eq(2, VesperEnvironment.GetInt("FUZZ_SEEDS", 2, Getter(emptyNew)));
        });

        Test("env rename: real environment reads VESPER_ first, then legacy, then default", () =>
        {
            const string suffix = "RENAME_PROBE";
            var names = new[] { "VESPER_" + suffix, "LANTERNFALL_" + suffix };
            var saved = names.ToDictionary(name => name, name => Environment.GetEnvironmentVariable(name));
            try
            {
                foreach (var name in names) Environment.SetEnvironmentVariable(name, null);
                Eq("default", VesperEnvironment.Get(suffix, "default"));

                Environment.SetEnvironmentVariable(names[1], "legacy");
                Eq("legacy", VesperEnvironment.Get(suffix, "default"));

                Environment.SetEnvironmentVariable(names[0], "");
                Eq("legacy", VesperEnvironment.Get(suffix, "default"));

                Environment.SetEnvironmentVariable(names[0], "new");
                Eq("new", VesperEnvironment.Get(suffix, "default"));
            }
            finally
            {
                foreach (var (name, value) in saved) Environment.SetEnvironmentVariable(name, value);
            }
        });

        return tests;
    }
}
