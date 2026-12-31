/// <summary>
/// Shared repo-relative path lookup for the C# test harness.
/// Walks up from the test assembly directory until <c>data/characteristics.json</c> is found.
/// </summary>
static class TestPaths
{
    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "data", "characteristics.json")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/characteristics.json from " + AppContext.BaseDirectory);
    }

    public static string FindDataDir() => Path.Combine(FindRepoRoot(), "data");

    public static string FindTestsDir() => Path.Combine(FindRepoRoot(), "tests");
}
