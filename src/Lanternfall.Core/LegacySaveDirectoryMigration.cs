using System.Text;

namespace Lanternfall.Core;

/// <summary>
/// One-time copy of save files left in the previous project user-data
/// directory after the project rename changed the name the engine uses
/// to derive the user-data directory. The previous directory is the
/// sibling of the current user-data directory under the previous
/// project name; no absolute or personal paths are involved.
///
/// Platform-neutral: front ends pass the current user-data directory
/// and tests use temporary directories. The copy never overwrites a
/// file already in the current saves directory and never deletes or
/// modifies the original files. A marker file in the current
/// user-data directory records a completed migration so a later
/// deleted save is not resurrected; the marker has no <c>.json</c>
/// extension and does not live in the saves directory, so it is never
/// treated as a save slot. Any I/O or access failure is swallowed
/// and leaves no marker, so the next launch retries.
/// </summary>
public static class LegacySaveDirectoryMigration
{
    // Previous project directory name. The only occurrence of that
    // name outside namespace and assembly identifiers; see the
    // documented exception in ForbiddenTermsTests.
    public const string LegacyProjectDirectoryName = "Lanternfall";

    public const string SavesDirectoryName = "saves";
    public const string MigrationMarkerFileName = ".legacy-save-migration-v1";

    /// <summary>Sibling saves directory under the previous project name,
    /// derived from the parent of <paramref name="currentUserDataDir"/>.
    /// Returns an empty string when the current directory has no parent.</summary>
    public static string GetLegacySavesDirectory(string currentUserDataDir)
    {
        if (string.IsNullOrWhiteSpace(currentUserDataDir)) return "";
        var parent = Directory.GetParent(Path.GetFullPath(currentUserDataDir))?.FullName;
        return parent is null ? "" : Path.Combine(parent, LegacyProjectDirectoryName, SavesDirectoryName);
    }

    public static string GetMarkerPath(string currentUserDataDir)
        => Path.Combine(currentUserDataDir, MigrationMarkerFileName);

    /// <summary>Copies <c>*.json</c> save files from the previous
    /// project saves directory into the current saves directory, once.
    /// Best-effort: failures never throw and never write the marker.</summary>
    public static void Migrate(string currentUserDataDir, string savesDirectoryName = SavesDirectoryName)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(currentUserDataDir) || string.IsNullOrWhiteSpace(savesDirectoryName))
                return;
            var currentFull = Path.GetFullPath(currentUserDataDir);
            var markerPath = Path.Combine(currentFull, MigrationMarkerFileName);
            if (File.Exists(markerPath)) return;
            var parent = Directory.GetParent(currentFull)?.FullName;
            if (parent is null) return;
            var legacyDirectory = Path.GetFullPath(Path.Combine(parent, LegacyProjectDirectoryName));
            if (string.Equals(legacyDirectory, currentFull, StringComparison.OrdinalIgnoreCase)) return;
            var legacySaves = Path.Combine(legacyDirectory, savesDirectoryName);
            var currentSaves = Path.Combine(currentFull, savesDirectoryName);
            if (string.Equals(Path.GetFullPath(legacySaves), Path.GetFullPath(currentSaves), StringComparison.OrdinalIgnoreCase))
                return;
            if (!Directory.Exists(legacySaves)) return;
            // Materialize before creating the destination, so a failed
            // enumeration leaves no marker and retries next launch.
            var sources = Directory.EnumerateFiles(legacySaves, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
                .ToList();
            Directory.CreateDirectory(currentSaves);
            foreach (var source in sources)
            {
                var destination = Path.Combine(currentSaves, Path.GetFileName(source)!);
                if (File.Exists(destination)) continue;
                File.Copy(source, destination, overwrite: false);
            }
            // Only after every copy succeeded (or was already present).
            File.WriteAllText(markerPath, "legacy save migration complete\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception)
        {
            // Startup must not crash on a missing, locked, or
            // unauthorized legacy directory. No marker is written, so
            // the copy is retried on the next launch.
        }
    }
}
