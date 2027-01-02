using VesperInquest.Core;

namespace VesperInquest.Tests.Refactor.Entities;

/// <summary>Shared exact-value helpers for the Entities Stage 4 suite.</summary>
static class EntitiesKit
{
    public static GameData Data { get; } = GameData.LoadFromDirectory(TestPaths.FindDataDir());
    public static CharGenCatalog Chargen { get; } = CharGen.LoadChargenData(Path.Combine(TestPaths.FindDataDir(), "chargen.json"));
    public static BestiaryCatalog BestiaryCatalog { get; } = Bestiary.LoadBestiary(Path.Combine(TestPaths.FindDataDir(), "bestiary.json"));

    public static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void Seq(IEnumerable<string> expected, IEnumerable<string> actual, string what = "")
    {
        var left = expected.ToArray();
        var right = actual.ToArray();
        if (!left.SequenceEqual(right))
            throw new InvalidOperationException($"{what} expected [{string.Join(",", left)}], got [{string.Join(",", right)}]");
    }

    public static void True(bool condition, string what = "")
    {
        if (!condition)
            throw new InvalidOperationException(what.Length > 0 ? what : "expected true");
    }

    public static TException Throws<TException>(Action body, string what = "") where TException : Exception
    {
        try { body(); }
        catch (TException ex) { return ex; }
        throw new InvalidOperationException(what.Length > 0 ? what : $"expected {typeof(TException).Name}");
    }

    public static TException ThrowsCode<TException>(Action body, string code) where TException : Exception
    {
        try { body(); }
        catch (TException ex)
        {
            var got = ex switch
            {
                PartyException p => p.Code,
                CharGenException c => c.Code,
                BestiaryException b => b.Code,
                SaveLoadException s => s.Code,
                ShellRuleException r => r.Code,
                _ => "",
            };
            if (got == code) return ex;
            throw new InvalidOperationException($"expected {typeof(TException).Name} {code}, got {got}: {ex.Message}");
        }
        throw new InvalidOperationException($"expected {typeof(TException).Name} {code}");
    }

    public static MemberSnapshot Sheet(
        int wounds = 10, int maxWounds = 10, int critical = 0, int maxCritical = 10,
        int xpTotal = 0, int xpSpent = 0)
    {
        return new MemberSnapshot
        {
            Name = "Acolyte Vale",
            HomeworldId = "lantern_archive",
            CareerId = "lanternate_watcher",
            Characteristics = new Dictionary<string, int>
            {
                ["mel"] = 30, ["mrk"] = 30, ["str"] = 30, ["tgh"] = 30, ["agil"] = 30,
                ["int"] = 30, ["per"] = 40, ["wp"] = 35, ["prs"] = 40,
            },
            Skills = new Dictionary<string, int> { ["awareness"] = 10, ["interrogation"] = 10, ["intimidation"] = 10 },
            Talents = ["Sharp Watch"],
            MaxWounds = maxWounds,
            Wounds = wounds,
            CriticalDamage = critical,
            MaxCriticalDamage = maxCritical,
            Xp = Math.Max(0, xpTotal - xpSpent),
            XpTotal = xpTotal,
            XpSpent = xpSpent,
            SparksMax = 2,
            SparksCurrent = 2,
        };
    }

    public static PartyMember Recruit(string id, string name, string slot = "mid") => new()
    {
        Id = id,
        Name = name,
        FormationSlot = slot,
        Snapshot = new MemberSnapshot { Name = name },
    };

    public static GameShell FreshShell(int seed = 42)
    {
        var saveDir = Path.Combine(Path.GetTempPath(), "vi-entities-" + Guid.NewGuid().ToString("N"));
        return new GameShell(TestPaths.FindDataDir(), seed, saveDir);
    }

    public static void WalkWizard(GameShell shell, string name = "Acolyte Vale",
        string homeworld = "lantern_archive", string background = "archive_copyist",
        string career = "case_scribe", string loadout = "enforcer_kit")
    {
        shell.StartNewCampaign();
        shell.SetCharGenName(name);
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectHomeworld(homeworld);
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectBackground(background);
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectCareer(career);
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        True(shell.AdvanceCharGen(), shell.LastError);
        var view = shell.CharGenScreen();
        shell.SelectSkill(view.Skills[0].Id);
        shell.SelectTalent(view.Talents[0].Id);
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.RollOmenPackage();
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectLoadout(loadout);
        True(shell.AdvanceCharGen(), shell.LastError);
    }

    public sealed class CountingRng : IRng
    {
        public int Calls { get; private set; }
        public int RandInt(int minInclusive, int maxInclusive)
        {
            Calls++;
            return minInclusive;
        }
    }
}
