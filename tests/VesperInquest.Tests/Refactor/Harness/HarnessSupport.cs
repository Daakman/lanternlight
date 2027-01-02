using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using VesperInquest.Core;

/// <summary>Shared helpers for the Stage 4 Harness characterization suite.</summary>
static class HarnessSupport
{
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

    public static void Throws<TException>(Action body, string? messageContains = null) where TException : Exception
    {
        try { body(); }
        catch (TException ex)
        {
            if (messageContains is not null && !ex.Message.Contains(messageContains, StringComparison.Ordinal))
                throw new InvalidOperationException($"expected message containing '{messageContains}', got '{ex.Message}'");
            return;
        }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }

    public static string RepoRoot() => TestPaths.FindRepoRoot();
    public static string DataDir() => TestPaths.FindDataDir();
    public static string TestsDir() => TestPaths.FindTestsDir();

    public static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string TempDir(string prefix)
    {
        var dir = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static GameShell Fresh(string saveDir, int seed = 42) => new(DataDir(), seed, saveDir);

    public static void FinishWizard(GameShell shell)
    {
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        True(shell.AdvanceCharGen());
        shell.SelectHomeworld("lantern_archive");
        True(shell.AdvanceCharGen());
        shell.SelectBackground("archive_copyist");
        True(shell.AdvanceCharGen());
        shell.SelectCareer("case_scribe");
        True(shell.AdvanceCharGen());
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        True(shell.AdvanceCharGen());
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        True(shell.AdvanceCharGen());
        shell.RollOmenPackage();
        True(shell.AdvanceCharGen());
        shell.SelectLoadout("enforcer_kit");
        True(shell.AdvanceCharGen());
        True(shell.FinishCharGen(), shell.LastError);
        True(shell.ChooseCase("take_bren_along"), shell.LastError);
    }

    public static void FinishWizardWithoutBren(GameShell shell)
    {
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        True(shell.AdvanceCharGen());
        shell.SelectHomeworld("lantern_archive");
        True(shell.AdvanceCharGen());
        shell.SelectBackground("archive_copyist");
        True(shell.AdvanceCharGen());
        shell.SelectCareer("case_scribe");
        True(shell.AdvanceCharGen());
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        True(shell.AdvanceCharGen());
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        True(shell.AdvanceCharGen());
        shell.RollOmenPackage();
        True(shell.AdvanceCharGen());
        shell.SelectLoadout("enforcer_kit");
        True(shell.AdvanceCharGen());
        True(shell.FinishCharGen(), shell.LastError);
    }

    public static void Choose(GameShell shell, string choiceId)
    {
        if (shell.Screen == ShellScreen.Battle)
        {
            True(shell.AutoFight(), "fight before choice");
            True(shell.Encounter is { Status: "victory" }, $"fight ended {shell.Encounter?.Status}");
            shell.LeaveBattle();
        }
        shell.ForcedRoll = 1;
        True(shell.ChooseCase(choiceId), $"{choiceId}: {shell.LastError}");
    }

    public static void WalkWarehouseFight(GameShell shell)
    {
        Choose(shell, "depart_for_pier_nine");
        Choose(shell, "demand_escort");
        Choose(shell, "go_warehouse_loud");
        Choose(shell, "force_warehouse");
        Eq(ShellScreen.Battle, shell.Screen);
    }

    public static void ForceDefeatAndLeave(GameShell shell)
    {
        foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
        {
            unit.Wounds = 0;
            unit.Alive = false;
        }
        Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
        shell.LeaveBattle();
    }

    public static MemberSnapshot Hero(GameData data)
    {
        var snap = new MemberSnapshot
        {
            Name = "Hero",
            HomeworldId = "spire_city",
            CareerId = "lanternate_watcher",
            Characteristics = new Dictionary<string, int>
            {
                ["mel"] = 30, ["mrk"] = 30, ["str"] = 30, ["tgh"] = 30, ["agil"] = 30,
                ["int"] = 30, ["per"] = 40, ["wp"] = 35, ["prs"] = 40,
            },
            Skills = new Dictionary<string, int> { ["awareness"] = 10, ["interrogation"] = 10, ["intimidation"] = 10 },
            Talents = ["Sharp Watch"],
            MaxWounds = 12,
            Wounds = 12,
            SparksMax = 2,
            SparksCurrent = 2,
        };
        Progression.EnsureProgressionState(snap, data);
        return snap;
    }

    public static List<LoopCombatant> CriticalRoster(int wounds, int critical, int bonus)
    {
        return
        [
            new LoopCombatant
            {
                Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 35,
                Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = bonus,
                WeaponPen = 0, WeaponRange = 24, WeaponClip = 30, Ammo = 30, ReloadActions = 1,
                WeaponRofSingle = 1, WeaponRofSemi = 3, WeaponRofFull = 10, WeaponDamageType = "impact",
                X = 3, Y = 5, Facing = "n",
            },
            new LoopCombatant
            {
                Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
                Wounds = wounds, WoundsMax = 12, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
                WeaponPen = 0, WeaponRange = 1, CriticalDamage = critical, Alive = wounds > 0,
                X = 3, Y = 2, Facing = "s",
            },
        ];
    }

    public static string TestsDll() => Path.Combine(AppContext.BaseDirectory, "VesperInquest.Tests.dll");

    public static string PlaytesterDll()
    {
        var debug = Path.Combine(RepoRoot(), "src", "VesperInquest.Playtester", "bin", "Debug", "net10.0", "VesperInquest.Playtester.dll");
        if (File.Exists(debug)) return debug;
        EnsureBuilt("src/VesperInquest.Playtester/VesperInquest.Playtester.csproj");
        True(File.Exists(debug), "playtester assembly missing after build");
        return debug;
    }

    public static void EnsureBuilt(string projectRelative)
    {
        var result = Run("dotnet", ["build", Path.Combine(RepoRoot(), projectRelative), "-warnaserror", "--nologo", "-v", "q"], RepoRoot(), timeoutMs: 120000);
        Eq(0, result.ExitCode, "build " + projectRelative + "\n" + result.StdOut + result.StdErr);
    }

    public static ProcessResult Run(string fileName, IReadOnlyList<string> args, string workingDirectory, string? stdin = null, int timeoutMs = 60000, IDictionary<string, string>? env = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin is not null,
            UseShellExecute = false,
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        if (env is not null)
        {
            foreach (var pair in env)
                psi.Environment[pair.Key] = pair.Value;
        }
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("failed to start " + fileName);
        if (stdin is not null)
        {
            process.StandardInput.Write(stdin);
            process.StandardInput.Close();
        }
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new InvalidOperationException($"{fileName} timed out after {timeoutMs} ms");
        }
        return new ProcessResult(process.ExitCode, stdoutTask.GetAwaiter().GetResult(), stderrTask.GetAwaiter().GetResult());
    }

    public static ProcessResult RunPlaytester(params string[] args) =>
        Run("dotnet", ["exec", PlaytesterDll(), .. args], RepoRoot(), timeoutMs: 120000);

    public static ProcessResult RunPlaytesterStdin(string stdin, params string[] args) =>
        Run("dotnet", ["exec", PlaytesterDll(), .. args], RepoRoot(), stdin, timeoutMs: 30000);

    public static ProcessResult RunTests(params string[] args) =>
        Run("dotnet", ["exec", TestsDll(), .. args], RepoRoot(), timeoutMs: 60000);

    public static string Lf(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n');

    public static IEnumerable<string> SourceFiles(string relativeDir, string pattern)
    {
        var dir = Path.Combine(RepoRoot(), relativeDir);
        if (!Directory.Exists(dir)) return [];
        return Directory.GetFiles(dir, pattern, SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !path.Contains($"{Path.DirectorySeparatorChar}.godot{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
    }

    public static bool AnySourceContains(string relativeDir, string needle) =>
        SourceFiles(relativeDir, "*.cs").Any(path => File.ReadAllText(path).Contains(needle, StringComparison.Ordinal));

    public readonly record struct ProcessResult(int ExitCode, string StdOut, string StdErr);
}
