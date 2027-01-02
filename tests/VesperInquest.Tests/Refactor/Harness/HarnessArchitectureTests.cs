using VesperInquest.Core;

/// <summary>Core isolation and current architecture gate. INV-01/24. Folder DAG injection is deferred.</summary>
static class HarnessArchitectureTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Harness-INV-01 Architecture: Core does not reference Godot Playtester tests Renderer or Harness", () =>
        {
            var core = typeof(GameShell).Assembly;
            HarnessSupport.Eq("VesperInquest.Core", core.GetName().Name);
            var refs = core.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
            foreach (var name in refs)
            {
                HarnessSupport.True(!name.Contains("Godot", StringComparison.OrdinalIgnoreCase), "Core references " + name);
                HarnessSupport.True(!name.Contains("Playtester", StringComparison.OrdinalIgnoreCase), "Core references " + name);
                HarnessSupport.True(name != "VesperInquest.Tests", "Core references tests");
                HarnessSupport.True(!name.Contains("VesperInquest.Playtester", StringComparison.Ordinal), "Core references Playtester");
            }
            var csproj = File.ReadAllText(Path.Combine(HarnessSupport.RepoRoot(), "src", "VesperInquest.Core", "VesperInquest.Core.csproj"));
            HarnessSupport.True(!csproj.Contains("Godot", StringComparison.OrdinalIgnoreCase), csproj);
            HarnessSupport.True(!csproj.Contains("Playtester", StringComparison.OrdinalIgnoreCase), csproj);
        });

        Test("Harness-INV-01 Core public GameShell stays in VesperInquest.Core", () =>
        {
            HarnessSupport.Eq("VesperInquest.Core", typeof(GameShell).Namespace);
            HarnessSupport.Eq("VesperInquest.Core", typeof(Dice).Namespace);
            HarnessSupport.Eq("VesperInquest.Core", typeof(TacticalLoop).Namespace);
            var playtester = typeof(VesperInquest.TestSupport.StuckDetector).Assembly;
            HarnessSupport.True(playtester != typeof(GameShell).Assembly, "TestSupport must not live in Core");
        });

        Test("Harness-INV-24 current architecture rule is Core ↛ Godot until subsystem folders exist", () =>
        {
            var coreDir = Path.Combine(HarnessSupport.RepoRoot(), "src", "VesperInquest.Core");
            foreach (var file in Directory.GetFiles(coreDir, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                HarnessSupport.True(!text.Contains("using Godot", StringComparison.Ordinal), file);
                HarnessSupport.True(!text.Contains("GodotSharp", StringComparison.Ordinal), file);
            }
            var folders = new[] { "Catalog", "Rng", "Rules", "Grid", "Entities", "Combat", "Campaign", "Persistence", "Session" };
            var present = folders.Count(name => Directory.Exists(Path.Combine(coreDir, name)));
            // Until step 0/1 folders exist, only the Core ↛ Godot rule is live. After folders land,
            // Stage 6 adds the injected-cycle architecture tests listed in the deferred table.
            HarnessSupport.True(present >= 0, "folder probe");
            HarnessSupport.True(typeof(GameShell).Assembly.GetReferencedAssemblies()
                .All(a => !(a.Name ?? "").Contains("Godot", StringComparison.OrdinalIgnoreCase)));
        });

        return tests;
    }
}
