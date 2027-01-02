using System.Reflection;
using VesperInquest.Core;

/// <summary>Shared asserts and repo lookup for Stage 4 Input characterization tests.</summary>
static class InputTestKit
{
    public static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void True(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    public static void Near(float expected, float actual, string what, float eps = 0.0001f)
    {
        if (Math.Abs(expected - actual) > eps)
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static string RepoRoot() => TestPaths.FindRepoRoot();

    public static IEnumerable<string> FindFilesNamed(string fileName)
    {
        var root = RepoRoot();
        foreach (var path in Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories))
        {
            if (path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || path.Contains($"{Path.DirectorySeparatorChar}.nuget-packages{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;
            yield return path;
        }
    }

    public static IEnumerable<string> InputOwnedSources()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in new[]
                 {
                     "IsoCamera2D.cs", "ViewportTransform.cs", "IsoPicker.cs", "FocusSnapshot.cs",
                     "FocusRouter.cs", "IsoCameraModel.cs", "GodotFocusSnapshot.cs",
                 })
        {
            foreach (var path in FindFilesNamed(name))
                if (seen.Add(path)) yield return path;
        }

        var root = RepoRoot();
        foreach (var folder in new[]
                 {
                     Path.Combine(root, "src", "VesperInquest.Core", "Input"),
                     Path.Combine(root, "godot", "Scripts", "Input"),
                 })
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var path in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                if (seen.Add(path)) yield return path;
        }
    }

    public static Assembly CoreAssembly() => typeof(IsoMath).Assembly;

    public static IsoRoomView StudyView()
    {
        var catalog = IsoRoomCatalog.Load(TestPaths.FindDataDir());
        (string Id, string Name, string Role)[] party =
        [
            ("lead", "Acolyte Vale", "acolyte"),
            ("bren", "Acolyte Bren", "companion"),
        ];
        return IsoRoomCatalog.BuildCaseView(
            IsoRoomCatalog.Resolve(catalog, "emberreach", "magister_briefing", "Magister's Study", safehouse: false),
            party,
            [],
            null);
    }

    public static IsoRoomView WardView()
    {
        var catalog = IsoRoomCatalog.Load(TestPaths.FindDataDir());
        (string Id, string Name, string Role)[] party =
        [
            ("lead", "Acolyte Vale", "acolyte"),
            ("bren", "Acolyte Bren", "companion"),
        ];
        return IsoRoomCatalog.BuildCaseView(
            IsoRoomCatalog.Resolve(catalog, "cinder_choir", "quarantine_ward", "Fracture Ward", safehouse: false),
            party,
            [],
            null);
    }
}
