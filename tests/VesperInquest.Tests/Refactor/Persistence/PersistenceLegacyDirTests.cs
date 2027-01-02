using System.Text;
using VesperInquest.Core;

static class PersistenceLegacyDirTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        (string Root, string Current, string LegacySaves, string CurrentSaves) Fixture()
        {
            var root = PersistenceTestSupport.TempDir("legacy-dir");
            var current = Path.Combine(root, "Vesper Inquest");
            var legacySaves = Path.Combine(root, LegacySaveDirectoryMigration.LegacyProjectDirectoryName, "saves");
            Directory.CreateDirectory(legacySaves);
            return (root, current, legacySaves, Path.Combine(current, "saves"));
        }

        Test("Persistence-INV-36 copy json top directory only, skip existing, preserve sources, write marker", () =>
        {
            var (root, current, legacySaves, currentSaves) = Fixture();
            try
            {
                File.WriteAllText(Path.Combine(legacySaves, "b.json"), "legacy-b");
                File.WriteAllText(Path.Combine(legacySaves, "a.json"), "legacy-a");
                File.WriteAllText(Path.Combine(legacySaves, "notes.txt"), "ignore");
                Directory.CreateDirectory(Path.Combine(legacySaves, "nested"));
                File.WriteAllText(Path.Combine(legacySaves, "nested", "c.json"), "nested");
                Directory.CreateDirectory(currentSaves);
                File.WriteAllText(Path.Combine(currentSaves, "b.json"), "keep-b");
                LegacySaveDirectoryMigration.Migrate(current);
                PersistenceTestSupport.Eq("legacy-a", File.ReadAllText(Path.Combine(currentSaves, "a.json")));
                PersistenceTestSupport.Eq("keep-b", File.ReadAllText(Path.Combine(currentSaves, "b.json")));
                PersistenceTestSupport.True(!File.Exists(Path.Combine(currentSaves, "c.json")));
                PersistenceTestSupport.True(!File.Exists(Path.Combine(currentSaves, "notes.txt")));
                PersistenceTestSupport.Eq("legacy-a", File.ReadAllText(Path.Combine(legacySaves, "a.json")));
                PersistenceTestSupport.Eq("legacy-b", File.ReadAllText(Path.Combine(legacySaves, "b.json")));
                var marker = LegacySaveDirectoryMigration.GetMarkerPath(current);
                PersistenceTestSupport.True(File.Exists(marker));
                var markerBytes = File.ReadAllBytes(marker);
                PersistenceTestSupport.Eq("legacy save migration complete\n", Encoding.UTF8.GetString(markerBytes));
                PersistenceTestSupport.True(!(markerBytes.Length >= 3 && markerBytes[0] == 0xEF));
                File.Delete(Path.Combine(currentSaves, "a.json"));
                LegacySaveDirectoryMigration.Migrate(current);
                PersistenceTestSupport.True(!File.Exists(Path.Combine(currentSaves, "a.json")),
                    "marker blocks resurrection");
            }
            finally { PersistenceTestSupport.Cleanup(root); }
        });

        Test("Persistence-INV-36 GetLegacySavesDirectory and GetMarkerPath", () =>
        {
            PersistenceTestSupport.Eq("", LegacySaveDirectoryMigration.GetLegacySavesDirectory(""));
            PersistenceTestSupport.Eq("", LegacySaveDirectoryMigration.GetLegacySavesDirectory("   "));
            var current = Path.Combine(Path.GetTempPath(), "vesper-current-" + Guid.NewGuid().ToString("N"));
            var expected = Path.Combine(
                Path.GetDirectoryName(Path.GetFullPath(current))!,
                LegacySaveDirectoryMigration.LegacyProjectDirectoryName,
                "saves");
            PersistenceTestSupport.Eq(expected, LegacySaveDirectoryMigration.GetLegacySavesDirectory(current));
            PersistenceTestSupport.Eq(
                Path.Combine(current, LegacySaveDirectoryMigration.MigrationMarkerFileName),
                LegacySaveDirectoryMigration.GetMarkerPath(current));
            PersistenceTestSupport.Eq("saves", LegacySaveDirectoryMigration.SavesDirectoryName);
            PersistenceTestSupport.Eq(".legacy-save-migration-v1", LegacySaveDirectoryMigration.MigrationMarkerFileName);
        });

        Test("Persistence-INV-37 Migrate never throws and writes no marker on failure", () =>
        {
            LegacySaveDirectoryMigration.Migrate("");
            LegacySaveDirectoryMigration.Migrate("   ");
            var (root, current, legacySaves, _) = Fixture();
            try
            {
                File.WriteAllText(Path.Combine(legacySaves, "slot.json"), "payload");
                Directory.CreateDirectory(current);
                var blocker = Path.Combine(current, "saves");
                File.WriteAllText(blocker, "not-a-directory");
                LegacySaveDirectoryMigration.Migrate(current);
                PersistenceTestSupport.True(!File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)));
                PersistenceTestSupport.Eq("payload", File.ReadAllText(Path.Combine(legacySaves, "slot.json")));
            }
            finally { PersistenceTestSupport.Cleanup(root); }
        });

        Test("Persistence-Migrate blank saves name and missing legacy directory are no-ops", () =>
        {
            var (root, current, _, currentSaves) = Fixture();
            try
            {
                LegacySaveDirectoryMigration.Migrate(current, "");
                PersistenceTestSupport.True(!File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)));
                Directory.Delete(Path.Combine(root, LegacySaveDirectoryMigration.LegacyProjectDirectoryName), true);
                LegacySaveDirectoryMigration.Migrate(current);
                PersistenceTestSupport.True(!Directory.Exists(currentSaves) || Directory.GetFiles(currentSaves).Length == 0);
                PersistenceTestSupport.True(!File.Exists(LegacySaveDirectoryMigration.GetMarkerPath(current)));
            }
            finally { PersistenceTestSupport.Cleanup(root); }
        });

        return tests;
    }
}
