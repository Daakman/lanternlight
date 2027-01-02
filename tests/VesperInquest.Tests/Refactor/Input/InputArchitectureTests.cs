using System.Reflection;
using VesperInquest.Core;

/// <summary>Architecture and source-contract pins for Input-INV-01, 02, 34, 35.</summary>
static class InputArchitectureTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Input-INV-01 Core assembly never references Godot", () =>
        {
            var refs = InputTestKit.CoreAssembly().GetReferencedAssemblies();
            foreach (var reference in refs)
            {
                var name = reference.Name ?? "";
                InputTestKit.True(
                    !name.Contains("Godot", StringComparison.OrdinalIgnoreCase),
                    "Core referenced " + name);
            }
            InputTestKit.True(refs.All(r => r.Name is not "GodotSharp" and not "GodotSharpEditor"),
                "Core must stay BCL-only");
        });

        Test("Input-INV-02 Input-owned sources never call GameShell or Session methods", () =>
        {
            var files = InputTestKit.InputOwnedSources().ToList();
            InputTestKit.True(files.Count > 0, "no Input-owned source found");
            foreach (var path in files)
            {
                var text = File.ReadAllText(path);
                InputTestKit.True(!text.Contains("GameShell", StringComparison.Ordinal),
                    Path.GetFileName(path) + " mentions GameShell");
                InputTestKit.True(!text.Contains("VesperInquest.Core.Session", StringComparison.Ordinal),
                    Path.GetFileName(path) + " mentions Session");
            }
        });

        Test("Input-INV-34 every Input-owned .cs file is at most 400 physical lines", () =>
        {
            var files = InputTestKit.InputOwnedSources().ToList();
            InputTestKit.True(files.Count > 0, "no Input-owned source found");
            foreach (var path in files)
            {
                var lines = File.ReadAllLines(path).Length;
                InputTestKit.True(lines <= 400, Path.GetFileName(path) + " has " + lines + " lines");
            }
        });

        Test("Input-INV-35 IsoCamera2D class name and zoom constants stay pinned in source", () =>
        {
            var matches = InputTestKit.FindFilesNamed("IsoCamera2D.cs").ToList();
            InputTestKit.Eq(1, matches.Count, "IsoCamera2D.cs count");
            var text = File.ReadAllText(matches[0]);
            InputTestKit.True(text.Contains("class IsoCamera2D", StringComparison.Ordinal), "class name");
            InputTestKit.True(text.Contains("MinZoom = 0.55f", StringComparison.Ordinal), "MinZoom");
            InputTestKit.True(text.Contains("MaxZoom = 1.85f", StringComparison.Ordinal), "MaxZoom");
            InputTestKit.True(text.Contains("void SetBoard(", StringComparison.Ordinal), "SetBoard");
            InputTestKit.True(text.Contains("void FocusTile(", StringComparison.Ordinal), "FocusTile");
            InputTestKit.True(text.Contains("void Pan(", StringComparison.Ordinal), "Pan");
            InputTestKit.True(text.Contains("void ZoomBy(", StringComparison.Ordinal), "ZoomBy");
            InputTestKit.True(text.Contains("void RefreshClamp(", StringComparison.Ordinal), "RefreshClamp");
        });

        Test("Input-INV-01 Core project file lists no Godot package", () =>
        {
            var csproj = Path.Combine(InputTestKit.RepoRoot(), "src", "VesperInquest.Core", "VesperInquest.Core.csproj");
            var text = File.ReadAllText(csproj);
            InputTestKit.True(!text.Contains("Godot", StringComparison.OrdinalIgnoreCase), "Core csproj mentions Godot");
            InputTestKit.Eq("VesperInquest.Core", InputTestKit.CoreAssembly().GetName().Name);
            InputTestKit.True(typeof(IsoMath).GetTypeInfo().Assembly == InputTestKit.CoreAssembly(), "IsoMath assembly");
        });

        return tests;
    }
}
