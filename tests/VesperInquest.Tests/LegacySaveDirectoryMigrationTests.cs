using VesperInquest.Core;

static class LegacySaveDirectoryMigrationTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string TempRoot() => Path.Combine(Path.GetTempPath(), "vesperinquest-userdata-migration-" + Guid.NewGuid().ToString("N"));

        (string Root, string Current, string LegacySaves, string CurrentSaves) Fixture()
        {
            var root = TempRoot();
            var current = Path.Combine(root, "Vesper Inquest");
            var legacySaves = Path.Combine(root, LegacySaveDirectoryMigration.LegacyProjectDirectoryName, "saves");
            Directory.CreateDirectory(legacySaves);
            return (root, current, legacySaves, Path.Combine(current, "saves"));
        }

        void Cleanup(string root)
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        List<string> ListedSlots(string currentSaves)
        {
            var listed = SaveLoad.ListSlots(currentSaves);
            True(listed.TryGetValue("ok", out var ok) && ok is true, "ListSlots ok");
            return ((List<object?>)listed["slots"]!).Cast<string>().ToList();
        }

        Test("legacy save directory migration copies previous saves", () =>
        {
            var (root, current, legacySaves, currentSaves) = Fixture();
            try
            {
                File.WriteAllText(Path.Combine(legacySaves, "emberreach.json"), "{\"slot\":\"emberreach\"}");
                File.WriteAllText(Path.Combine(legacySaves, "slot_1.json"), "{\"slot\":\"slot_1\"}");
                LegacySaveDirectoryMigration.Migrate(current);
                Eq("{\"slot\":\"emberreach\"}", File.ReadAllText(Path.Combine(currentSaves, "emberreach.json")), "emberreach copied");
                Eq("{\"slot\":\"slot_1\"}", File.ReadAllText(Path.Combine(currentSaves, "slot_1.json")), "slot_1 copied");
                True(File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)), "marker written");
                Eq("emberreach,slot_1", string.Join(",", ListedSlots(currentSaves)), "copied slots listed");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration preserves originals", () =>
        {
            var (root, current, legacySaves, currentSaves) = Fixture();
            try
            {
                File.WriteAllText(Path.Combine(legacySaves, "emberreach.json"), "original");
                LegacySaveDirectoryMigration.Migrate(current);
                LegacySaveDirectoryMigration.Migrate(current);
                True(File.Exists(Path.Combine(legacySaves, "emberreach.json")), "original still exists");
                Eq("original", File.ReadAllText(Path.Combine(legacySaves, "emberreach.json")), "original unchanged");
                Eq("original", File.ReadAllText(Path.Combine(currentSaves, "emberreach.json")), "copy unchanged");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration does not overwrite existing current saves", () =>
        {
            var (root, current, legacySaves, currentSaves) = Fixture();
            try
            {
                Directory.CreateDirectory(currentSaves);
                File.WriteAllText(Path.Combine(currentSaves, "emberreach.json"), "current");
                File.WriteAllText(Path.Combine(legacySaves, "emberreach.json"), "legacy");
                File.WriteAllText(Path.Combine(legacySaves, "slot_2.json"), "legacy-only");
                LegacySaveDirectoryMigration.Migrate(current);
                Eq("current", File.ReadAllText(Path.Combine(currentSaves, "emberreach.json")), "current save kept");
                Eq("legacy-only", File.ReadAllText(Path.Combine(currentSaves, "slot_2.json")), "new save copied");
                True(File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)), "marker written");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration runs only once", () =>
        {
            var (root, current, legacySaves, currentSaves) = Fixture();
            try
            {
                File.WriteAllText(Path.Combine(legacySaves, "emberreach.json"), "legacy");
                LegacySaveDirectoryMigration.Migrate(current);
                True(File.Exists(Path.Combine(currentSaves, "emberreach.json")), "first run copied");
                File.Delete(Path.Combine(currentSaves, "emberreach.json"));
                File.WriteAllText(Path.Combine(legacySaves, "slot_1.json"), "late legacy save");
                LegacySaveDirectoryMigration.Migrate(current);
                True(!File.Exists(Path.Combine(currentSaves, "emberreach.json")), "deleted save not resurrected");
                True(!File.Exists(Path.Combine(currentSaves, "slot_1.json")), "late legacy save not copied");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration handles missing previous directory", () =>
        {
            var root = TempRoot();
            var current = Path.Combine(root, "Vesper Inquest");
            try
            {
                LegacySaveDirectoryMigration.Migrate(current);
                LegacySaveDirectoryMigration.Migrate(current);
                True(!File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)), "no marker without legacy directory");
                True(!Directory.Exists(Path.Combine(current, "saves")), "no saves directory created");
                True(Directory.GetParent(Path.GetFullPath(current))?.FullName is not null, "fixture has a parent");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration handles legacy directory without saves", () =>
        {
            var root = TempRoot();
            var current = Path.Combine(root, "Vesper Inquest");
            try
            {
                Directory.CreateDirectory(Path.Combine(root, LegacySaveDirectoryMigration.LegacyProjectDirectoryName));
                LegacySaveDirectoryMigration.Migrate(current);
                True(!File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)), "no marker without legacy saves");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration does not mark complete when copying fails", () =>
        {
            var (root, current, legacySaves, currentSaves) = Fixture();
            try
            {
                File.WriteAllText(Path.Combine(legacySaves, "emberreach.json"), "legacy");
                Directory.CreateDirectory(current);
                File.WriteAllText(currentSaves, "blocking file");
                LegacySaveDirectoryMigration.Migrate(current);
                True(!File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)), "no marker after failure");
                File.Delete(currentSaves);
                LegacySaveDirectoryMigration.Migrate(current);
                Eq("legacy", File.ReadAllText(Path.Combine(currentSaves, "emberreach.json")), "retry copies");
                True(File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)), "marker written after retry");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration derives previous directory from current parent", () =>
        {
            var root = TempRoot();
            try
            {
                var current = Path.Combine(root, "Vesper Inquest");
                Eq(Path.Combine(root, LegacySaveDirectoryMigration.LegacyProjectDirectoryName, "saves"),
                    LegacySaveDirectoryMigration.GetLegacySavesDirectory(current), "derived legacy saves directory");
                Eq("", LegacySaveDirectoryMigration.GetLegacySavesDirectory(""), "empty current directory");
                Eq("", LegacySaveDirectoryMigration.GetLegacySavesDirectory("   "), "blank current directory");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration marker is not a save slot", () =>
        {
            var (root, current, legacySaves, currentSaves) = Fixture();
            try
            {
                File.WriteAllText(Path.Combine(legacySaves, "emberreach.json"), "legacy");
                LegacySaveDirectoryMigration.Migrate(current);
                True(!File.Exists(Path.Combine(currentSaves, LegacySaveDirectoryMigration.MigrationMarkerFileName)), "marker not in saves directory");
                Eq("emberreach", string.Join(",", ListedSlots(currentSaves)), "only real slots listed");
            }
            finally { Cleanup(root); }
        });

        Test("legacy save directory migration ignores non-json files", () =>
        {
            var (root, current, legacySaves, currentSaves) = Fixture();
            try
            {
                File.WriteAllText(Path.Combine(legacySaves, "notes.txt"), "not a save");
                File.WriteAllText(Path.Combine(legacySaves, "emberreach.json"), "legacy");
                LegacySaveDirectoryMigration.Migrate(current);
                True(!File.Exists(Path.Combine(currentSaves, "notes.txt")), "non-json file not copied");
                True(File.Exists(Path.Combine(currentSaves, "emberreach.json")), "json save copied");
            }
            finally { Cleanup(root); }
        });

        return tests;
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }
}
