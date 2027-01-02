using System.Reflection;
using System.Text.RegularExpressions;
using VesperInquest.Core;

/// <summary>Headless architecture and project-file contracts for Renderer.
/// These surfaces survive the Stage 6 folder move.</summary>
static class RendererArchitectureTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Renderer-INV-01 core assembly has no Godot reference or using", () =>
        {
            var core = typeof(GameShell).Assembly;
            RendererTestSupport.True(
                core.GetReferencedAssemblies().All(a => a.Name is null || !a.Name.Contains("Godot", StringComparison.OrdinalIgnoreCase)),
                "Core references a Godot assembly");
            var coreRoot = Path.Combine(RendererTestSupport.RepoRoot, "src", "VesperInquest.Core");
            foreach (var file in Directory.GetFiles(coreRoot, "*.cs", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(file);
                RendererTestSupport.True(!text.Contains("using Godot", StringComparison.Ordinal), file + " has using Godot");
                foreach (var typeName in RendererTestSupport.RendererTypeNames)
                {
                    if (typeName is "Shell" or "Game2D") continue;
                    RendererTestSupport.True(!Regex.IsMatch(text, @"\b" + typeName + @"\b"), file + " names Renderer type " + typeName);
                }
                RendererTestSupport.True(!Regex.IsMatch(text, @"\bpartial class Game2D\b"), file + " declares Game2D");
                RendererTestSupport.True(!Regex.IsMatch(text, @"\bpartial class Shell\b"), file + " declares Shell");
            }
            var csproj = File.ReadAllText(Path.Combine(coreRoot, "VesperInquest.Core.csproj"));
            RendererTestSupport.True(!csproj.Contains("Godot", StringComparison.OrdinalIgnoreCase), "Core csproj mentions Godot");
        });

        Test("Renderer-INV-03 surviving Godot node types stay in the global namespace", () =>
        {
            foreach (var typeName in RendererTestSupport.RendererTypeNames)
            {
                var source = RendererTestSupport.ReadTypeSource(typeName);
                RendererTestSupport.True(
                    !Regex.IsMatch(source, @"^\s*namespace\s+", RegexOptions.Multiline),
                    typeName + " source declares a namespace");
                RendererTestSupport.True(
                    Regex.IsMatch(source, @"public\s+partial\s+class\s+" + typeName + @"\b")
                    || Regex.IsMatch(source, @"public\s+class\s+" + typeName + @"\b"),
                    typeName + " is not a public class");
            }
        });

        Test("Renderer-INV-04 project.godot main scene viewport stretch renderer assembly", () =>
        {
            var text = File.ReadAllText(Path.Combine(RendererTestSupport.GodotRoot, "project.godot"));
            RendererTestSupport.True(text.Contains("run/main_scene=\"res://Game2D.tscn\"", StringComparison.Ordinal), "main scene");
            RendererTestSupport.True(text.Contains("window/size/viewport_width=1280", StringComparison.Ordinal), "viewport width");
            RendererTestSupport.True(text.Contains("window/size/viewport_height=720", StringComparison.Ordinal), "viewport height");
            RendererTestSupport.True(text.Contains("window/stretch/mode=\"canvas_items\"", StringComparison.Ordinal), "stretch mode");
            RendererTestSupport.True(text.Contains("window/stretch/aspect=\"keep\"", StringComparison.Ordinal), "stretch aspect");
            RendererTestSupport.True(text.Contains("renderer/rendering_method=\"gl_compatibility\"", StringComparison.Ordinal), "renderer");
            RendererTestSupport.True(text.Contains("project/assembly_name=\"VesperInquest\"", StringComparison.Ordinal), "assembly name");
        });

        Test("Renderer-INV-09 FindDataDir candidate list and missing-data exception stay identical", () =>
        {
            var game2d = RendererTestSupport.ReadTypeSource("Game2D");
            var shell = RendererTestSupport.ReadTypeSource("Shell");
            const string candidates = "\"res://data\", \"../data\", \"data\", \"res://../data\"";
            RendererTestSupport.True(game2d.Contains(candidates, StringComparison.Ordinal), "Game2D FindDataDir candidates");
            RendererTestSupport.True(shell.Contains(candidates, StringComparison.Ordinal), "Shell FindDataDir candidates");
            const string missing = "could not locate data/chargen.json";
            RendererTestSupport.True(game2d.Contains(missing, StringComparison.Ordinal), "Game2D missing-data text");
            RendererTestSupport.True(shell.Contains(missing, StringComparison.Ordinal), "Shell missing-data text");
        });

        Test("Renderer-INV-51 Renderer sources never construct RNG types", () =>
        {
            string[] banned = ["TurnOrderRng", "ShellLcg", "new Random", "RandInt(", "RollD100(", "IShellRandom"];
            foreach (var file in RendererTestSupport.RendererOwnedSources())
            {
                var text = File.ReadAllText(file);
                foreach (var token in banned)
                    RendererTestSupport.True(!text.Contains(token, StringComparison.Ordinal), Path.GetFileName(file) + " contains " + token);
            }
        });

        Test("Renderer-INV-52 Renderer sources never write the golden transcript", () =>
        {
            foreach (var file in RendererTestSupport.RendererOwnedSources())
            {
                var text = File.ReadAllText(file);
                RendererTestSupport.True(!text.Contains("emberreach_seed42_cases3", StringComparison.Ordinal), Path.GetFileName(file) + " names the golden file");
                RendererTestSupport.True(!text.Contains("--write-golden", StringComparison.Ordinal), Path.GetFileName(file) + " writes golden");
            }
            var golden = Path.Combine(RendererTestSupport.RepoRoot, "tests", "golden", "emberreach_seed42_cases3.txt");
            RendererTestSupport.True(File.Exists(golden), "golden transcript missing");
        });

        Test("Renderer-INV-54 Godot csproj keeps Core reference, compile remove, and FuzzSupport link", () =>
        {
            var csproj = File.ReadAllText(Path.Combine(RendererTestSupport.GodotRoot, "VesperInquest.csproj"));
            RendererTestSupport.True(csproj.Contains(@"..\src\VesperInquest.Core\VesperInquest.Core.csproj", StringComparison.Ordinal), "Core reference");
            RendererTestSupport.True(csproj.Contains("update_real_input_report.cs", StringComparison.Ordinal), "compile remove");
            RendererTestSupport.True(csproj.Contains("FuzzSupport.cs", StringComparison.Ordinal), "FuzzSupport link");
            var nuget = File.ReadAllText(Path.Combine(RendererTestSupport.GodotRoot, "nuget.config"));
            RendererTestSupport.True(nuget.Contains("local-feed", StringComparison.Ordinal), "nuget local-feed");
            RendererTestSupport.True(nuget.Contains("Godot*", StringComparison.Ordinal), "nuget Godot mapping");
        });

        Test("Renderer-INV-49 named save slots are slot_1 slot_2 slot_3", () =>
        {
            RendererTestSupport.Eq(3, GameShell.NamedSaveSlots.Length, "slot count");
            RendererTestSupport.Eq("slot_1", GameShell.NamedSaveSlots[0]);
            RendererTestSupport.Eq("slot_2", GameShell.NamedSaveSlots[1]);
            RendererTestSupport.Eq("slot_3", GameShell.NamedSaveSlots[2]);
        });

        Test("Renderer-INV-04 scenes Game2D.tscn and Shell.tscn keep their root node types", () =>
        {
            var game2d = File.ReadAllText(Path.Combine(RendererTestSupport.GodotRoot, "Game2D.tscn"));
            var shell = File.ReadAllText(Path.Combine(RendererTestSupport.GodotRoot, "Shell.tscn"));
            RendererTestSupport.True(game2d.Contains("[node name=\"Game2D\" type=\"Node2D\"]", StringComparison.Ordinal), "Game2D root");
            RendererTestSupport.True(shell.Contains("[node name=\"Shell\" type=\"Control\"]", StringComparison.Ordinal), "Shell root");
        });

        Test("Renderer-INV-01 Core public API used by Renderer stays on GameShell", () =>
        {
            var shell = typeof(GameShell);
            RendererTestSupport.True(shell.GetProperty("Seed") is not null, "Seed");
            RendererTestSupport.True(shell.GetProperty("SaveDirectory") is not null, "SaveDirectory");
            RendererTestSupport.True(shell.GetMethod("QuickSkirmish") is not null, "QuickSkirmish");
            RendererTestSupport.Eq("VesperInquest.Core", typeof(IsoMath).Namespace);
            _ = typeof(IsoMath).GetMethod("TileToScreen", BindingFlags.Public | BindingFlags.Static);
        });

        return tests;
    }
}
