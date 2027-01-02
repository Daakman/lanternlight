using System.Text.RegularExpressions;



/// <summary>Shared lookups for Renderer characterization tests. Finds
/// surviving type sources by declaration so a later folder move still
/// locates the same public types.</summary>
static class RendererTestSupport
{
    public static readonly string[] RendererTypeNames =
    [
        "Game2D",
        "Shell",
        "TacticalBoard2D",
        "ExplorationBoard2D",
        "UnitToken2D",
        "ExplorationToken2D",
        "IsoProp2D",
        "ExplorationLabelLayer",
    ];

    public static string RepoRoot => TestPaths.FindRepoRoot();

    public static string GodotRoot => Path.Combine(RepoRoot, "godot");

    public static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void True(bool condition, string what = "")
    {
        if (!condition)
            throw new InvalidOperationException(what.Length > 0 ? what : "expected true");
    }

    public static IEnumerable<string> GodotCsFiles()
    {
        foreach (var file in Directory.GetFiles(GodotRoot, "*.cs", SearchOption.AllDirectories))
        {
            var normalised = file.Replace('\\', '/');
            if (normalised.Contains("/Tests/", StringComparison.Ordinal)) continue;
            if (normalised.Contains("/.godot/", StringComparison.Ordinal)) continue;
            yield return file;
        }
    }

    public static string ReadTypeSource(string typeName)
    {
        var hits = new List<string>();
        var pattern = new Regex(@"\b(partial\s+)?class\s+" + Regex.Escape(typeName) + @"\b");
        foreach (var file in GodotCsFiles())
        {
            var text = File.ReadAllText(file);
            if (pattern.IsMatch(text))
                hits.Add(text);
        }
        True(hits.Count > 0, "no source declares type " + typeName);
        return string.Join("\n", hits);
    }

    public static IReadOnlyList<string> RendererOwnedSources()
    {
        var files = new List<string>();
        foreach (var file in GodotCsFiles())
        {
            var text = File.ReadAllText(file);
            if (RendererTypeNames.Any(name =>
                    Regex.IsMatch(text, @"\b(partial\s+)?class\s+" + Regex.Escape(name) + @"\b")))
                files.Add(file);
        }
        True(files.Count >= RendererTypeNames.Length, "renderer type sources missing");
        return files;
    }
}
