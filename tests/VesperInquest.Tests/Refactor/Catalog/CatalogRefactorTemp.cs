using System.Text.Json.Nodes;
using VesperInquest.Core;

/// <summary>Temp copies of the shipped data tree. Catalog tests mutate copies only.</summary>
static class CatalogRefactorTemp
{
    public static string DataDir => TestPaths.FindDataDir();

    public static void WithCopy(Action<string> body)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "vesper-catalog-refactor-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(DataDir, tmp);
        try { body(tmp); }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    public static void Mutate(string dataDir, string relativePath, Action<JsonNode> mutate)
    {
        var path = Path.Combine(dataDir, relativePath);
        var node = JsonNode.Parse(File.ReadAllText(path))!;
        mutate(node);
        File.WriteAllText(path, node.ToJsonString());
    }

    public static JsonNode Read(string dataDir, string relativePath) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(dataDir, relativePath)))!;

    public static void RestoreProcessCaches()
    {
        var dataDir = DataDir;
        TacticalLoop.BindDataDirectory(dataDir);
        TacticalLoop.LoadTurnOrder();
        TacticalGrid.LoadTacticalMaps();
        _ = TacticalLoop.CombatCatalog(dataDir);
    }

    static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, dest));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, dest), overwrite: true);
    }
}
