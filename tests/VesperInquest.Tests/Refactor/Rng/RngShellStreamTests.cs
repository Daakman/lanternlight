using System.Text.Json;
using VesperInquest.Core;

/// <summary>Shell LCG and legacy CountingRandom sequences through the GameShell facade.</summary>
static class RngShellStreamTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rng-INV-08 Rng-INV-12 GameShell seeds Shell LCG and omen draws Next ranges", () =>
        {
            AssertOmen(0, 2, 3, 82, 3519870697L);
            AssertOmen(1, 2, 4, 51, 2165703038L);
            AssertOmen(42, 2, 1, 58, 2479403867L);
            AssertOmen(-1, 2, 2, 14, 579071060L);
        });

        Test("Rng-INV-12 live shell save writes rng_state equal to the starting seed before any draw", () =>
        {
            WithSaveDir(dir =>
            {
                var shell = new GameShell(TestPaths.FindDataDir(), seed: 42, saveDirectory: dir);
                shell.QuickSkirmish();
                RngRefactorAssert.True(shell.SaveGame("fresh"), shell.LastError);
                var blob = ReadShell(dir, "fresh");
                RngRefactorAssert.True(blob.TryGetProperty("rng_state", out var state), "live save must write rng_state");
                RngRefactorAssert.Eq(42L, state.GetInt64());
                RngRefactorAssert.True(!blob.TryGetProperty("rng_calls", out _), "live save must omit rng_calls");
            });
        });

        Test("Rng-INV-12 negative GameShell seed stores unchecked uint rng_state", () =>
        {
            WithSaveDir(dir =>
            {
                var shell = new GameShell(TestPaths.FindDataDir(), seed: -1, saveDirectory: dir);
                shell.QuickSkirmish();
                RngRefactorAssert.True(shell.SaveGame("neg"), shell.LastError);
                RngRefactorAssert.Eq(4294967295L, ReadShell(dir, "neg").GetProperty("rng_state").GetInt64());
            });
        });

        Test("Rng-INV-08 shell case d100 is one Next(1,101) draw, not the two-draw map", () =>
        {
            WithSaveDir(dir =>
            {
                var shell = FinishLead(dir, 42);
                RngRefactorAssert.True(shell.SaveGame("after_omen"), shell.LastError);
                RngRefactorAssert.Eq(2479403867L, ReadShell(dir, "after_omen").GetProperty("rng_state").GetInt64());
                ReachPier(shell);
                shell.ForcedRoll = null;
                RngRefactorAssert.True(shell.ChooseCase("search_pilings"), shell.LastError);
                RngRefactorAssert.Eq(23, LastCaseRoll(shell), "seed 42 fourth shell draw is Next(1,101) == 23");
                RngRefactorAssert.True(shell.SaveGame("after_case"), shell.LastError);
                RngRefactorAssert.Eq(955863294L, ReadShell(dir, "after_case").GetProperty("rng_state").GetInt64());
            });
        });

        Test("Rng-INV-13 restoring rng_state continues the Shell LCG and does not use CountingRandom", () =>
        {
            WithSaveDir(dir =>
            {
                var original = FinishLead(dir, 42);
                RngRefactorAssert.True(original.SaveGame("live"), original.LastError);
                var loaded = new GameShell(TestPaths.FindDataDir(), seed: 99, saveDirectory: dir);
                RngRefactorAssert.True(loaded.LoadGame("live"), loaded.LastError);
                ReachPier(loaded);
                RngRefactorAssert.True(loaded.ChooseCase("search_pilings"), loaded.LastError);
                RngRefactorAssert.Eq(23, LastCaseRoll(loaded));
                RngRefactorAssert.True(loaded.SaveGame("live2"), loaded.LastError);
                var blob = ReadShell(dir, "live2");
                RngRefactorAssert.True(blob.TryGetProperty("rng_state", out var state));
                RngRefactorAssert.Eq(955863294L, state.GetInt64());
                RngRefactorAssert.True(!blob.TryGetProperty("rng_calls", out _));
            });
        });

        Test("Rng-INV-14 restoring a save without rng_state uses CountingRandom Skip(rng_calls)", () =>
        {
            WithSaveDir(dir =>
            {
                var original = FinishLead(dir, 42);
                RngRefactorAssert.True(original.SaveGame("legacy"), original.LastError);
                RewriteAsLegacy(dir, "legacy", rngCalls: 3);
                var loaded = new GameShell(TestPaths.FindDataDir(), seed: 7, saveDirectory: dir);
                RngRefactorAssert.True(loaded.LoadGame("legacy"), loaded.LastError);
                ReachPier(loaded);
                RngRefactorAssert.True(loaded.ChooseCase("search_pilings"), loaded.LastError);
                RngRefactorAssert.Eq(53, LastCaseRoll(loaded),
                    "CountingRandom(42) after Skip(3) Next(1,101) is 53");
                RngRefactorAssert.True(loaded.SaveGame("legacy2"), loaded.LastError);
                var blob = ReadShell(dir, "legacy2");
                RngRefactorAssert.True(!blob.TryGetProperty("rng_state", out _), "legacy stream has null State");
                RngRefactorAssert.Eq(4, blob.GetProperty("rng_calls").GetInt32());
            });
        });

        Test("Rng-INV-14 preserved CountingRandom seed 42 first Next(1,101) values", () =>
        {
            var oracle = new Random(42);
            int[] expected = [67, 15, 13, 53, 17, 27, 73, 52];
            for (var i = 0; i < expected.Length; i++)
                RngRefactorAssert.Eq(expected[i], oracle.Next(1, 101), $"System.Random(42) draw {i}");
            oracle = new Random(42);
            for (var i = 0; i < 3; i++)
                RngRefactorAssert.Eq(0, oracle.Next(0, 1), "Skip uses Next(0,1)");
            RngRefactorAssert.Eq(53, oracle.Next(1, 101));
        });

        Test("Rng-INV-27 ShellRng inclusive RandInt matches exclusive Next through MakeShellRng Focus path seed", () =>
        {
            // Public surviving surface: GameShell omen Next(1,6)/Next(1,11)/Next(1,101)
            // equals Lcg.RangeInclusive after one advance, which is ShellRng.RandInt(min,max)
            // mapped through Next(min, max+1).
            var state = 42u;
            state = Lcg.LcgNext(state);
            RngRefactorAssert.Eq(2, Lcg.RangeInclusive(state, 1, 5));
            state = Lcg.LcgNext(state);
            RngRefactorAssert.Eq(1, Lcg.RangeInclusive(state, 1, 10));
            state = Lcg.LcgNext(state);
            RngRefactorAssert.Eq(58, Lcg.RangeInclusive(state, 1, 100));
        });

        Test("Rng-INV-09 shell draws do not move TurnOrderRng or LcgRng started from the same numeric seed", () =>
        {
            WithSaveDir(dir =>
            {
                var encounter = new TurnOrderRng(42u, RngRefactorAssert.TurnOrder());
                var downtime = new LcgRng(42, RngRefactorAssert.DowntimeCatalogLive());
                var shell = FinishLead(dir, 42);
                RngRefactorAssert.Eq(42u, encounter.State);
                RngRefactorAssert.Eq(42u, downtime.State);
                RngRefactorAssert.Eq(26, encounter.RandInt(1, 100));
                RngRefactorAssert.Eq(26, downtime.RandInt(1, 100));
                ReachPier(shell);
                RngRefactorAssert.True(shell.ChooseCase("search_pilings"), shell.LastError);
                RngRefactorAssert.Eq(1083814273u, encounter.State);
                RngRefactorAssert.Eq(1083814273u, downtime.State);
            });
        });

        return tests;
    }

    static void AssertOmen(int seed, int wounds, int sparks, int omen, long stateAfter)
    {
        WithSaveDir(dir =>
        {
            var shell = AdvanceToOmen(dir, seed);
            shell.RollOmenPackage();
            var view = shell.CharGenScreen();
            RngRefactorAssert.Eq(wounds, view.WoundsRoll, $"wounds seed {seed}");
            RngRefactorAssert.Eq(sparks, view.SparksRoll, $"sparks seed {seed}");
            RngRefactorAssert.Eq(omen, view.OmenRoll, $"omen seed {seed}");
            FinishFromOmen(shell);
            RngRefactorAssert.True(shell.SaveGame("omen"), shell.LastError);
            RngRefactorAssert.Eq(stateAfter, ReadShell(dir, "omen").GetProperty("rng_state").GetInt64(), $"state seed {seed}");
        });
    }

    static GameShell AdvanceToOmen(string dir, int seed)
    {
        var shell = new GameShell(TestPaths.FindDataDir(), seed: seed, saveDirectory: dir);
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        RngRefactorAssert.True(shell.AdvanceCharGen());
        shell.SelectHomeworld("lantern_archive");
        RngRefactorAssert.True(shell.AdvanceCharGen());
        shell.SelectBackground("archive_copyist");
        RngRefactorAssert.True(shell.AdvanceCharGen());
        shell.SelectCareer("case_scribe");
        RngRefactorAssert.True(shell.AdvanceCharGen());
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        RngRefactorAssert.True(shell.AdvanceCharGen());
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        RngRefactorAssert.True(shell.AdvanceCharGen());
        return shell;
    }

    static void FinishFromOmen(GameShell shell)
    {
        RngRefactorAssert.True(shell.AdvanceCharGen());
        shell.SelectLoadout("enforcer_kit");
        RngRefactorAssert.True(shell.AdvanceCharGen());
        RngRefactorAssert.True(shell.FinishCharGen());
        RngRefactorAssert.True(shell.ChooseCase("take_bren_along"), shell.LastError);
    }

    static GameShell FinishLead(string dir, int seed)
    {
        var shell = AdvanceToOmen(dir, seed);
        shell.RollOmenPackage();
        FinishFromOmen(shell);
        return shell;
    }

    static void ReachPier(GameShell shell)
    {
        RngRefactorAssert.True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
    }

    static int LastCaseRoll(GameShell shell)
    {
        var caseState = shell.CampaignState!.CaseState!;
        if (caseState.PendingReroll is { } pending)
            return pending.Roll;
        var roll = caseState.StepLog.Last().Roll;
        if (roll is null)
            throw new InvalidOperationException("case choice recorded no d100 roll");
        return roll.Value;
    }

    static JsonElement ReadShell(string dir, string slot)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, slot + ".json")));
        return doc.RootElement.GetProperty("payload").GetProperty("shell").Clone();
    }

    static void RewriteAsLegacy(string dir, string slot, int rngCalls)
    {
        var path = Path.Combine(dir, slot + ".json");
        var envelope = SaveLoad.ParseObject(File.ReadAllText(path));
        var payload = (Dictionary<string, object?>)envelope["payload"]!;
        var shellBlob = (Dictionary<string, object?>)payload["shell"]!;
        shellBlob.Remove("rng_state");
        shellBlob["rng_calls"] = rngCalls;
        envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
        File.WriteAllText(path, SaveLoad.CanonicalJson(envelope));
    }

    static void WithSaveDir(Action<string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "vesper-rng-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { body(dir); }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
