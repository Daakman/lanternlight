using VesperInquest.Core;

/// <summary>Shared deterministic helpers for the Stage 4 Session suite.
/// Tests drive the public GameShell facade only.</summary>
static class SessionHarness
{
    public static void Pin<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void Hold(bool condition, string what = "")
    {
        if (!condition)
            throw new InvalidOperationException(what.Length > 0 ? what : "expected true");
    }

    public static void Boom<TException>(Action body, string? message = null) where TException : Exception
    {
        try { body(); }
        catch (TException ex)
        {
            if (message is not null)
                Pin(message, ex.Message, typeof(TException).Name);
            return;
        }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }

    public static string SaveDir() =>
        Path.Combine(Path.GetTempPath(), "vesper-session-" + Guid.NewGuid().ToString("N"));

    public static GameShell Fresh(string? saveDir = null, int seed = 42) =>
        new(TestPaths.FindDataDir(), seed, saveDir ?? SaveDir());

    public static void FinishWizard(GameShell shell, string career = "case_scribe", string name = "Acolyte Vale")
    {
        shell.StartNewCampaign();
        shell.SetCharGenName(name);
        Hold(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectHomeworld("lantern_archive");
        Hold(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectBackground("archive_copyist");
        Hold(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectCareer(career);
        Hold(shell.AdvanceCharGen(), shell.LastError);
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        Hold(shell.AdvanceCharGen(), shell.LastError);
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        Hold(shell.AdvanceCharGen(), shell.LastError);
        shell.RollOmenPackage();
        Hold(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectLoadout("enforcer_kit");
        Hold(shell.AdvanceCharGen(), shell.LastError);
        Hold(shell.FinishCharGen(), shell.LastError);
    }

    public static void ReadyCase(GameShell shell, string career = "case_scribe")
    {
        FinishWizard(shell, career);
        Hold(shell.ChooseCase("take_bren_along"), shell.LastError);
    }

    public static void WalkToPierQuiet(GameShell shell)
    {
        Hold(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
        Hold(shell.ChooseCase("take_quiet_brief"), shell.LastError);
        Pin("pier_nine", shell.Case().SceneId);
    }

    public static void WalkWarehouseLoud(GameShell shell)
    {
        shell.ForcedRoll = 1;
        Hold(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
        Hold(shell.ChooseCase("demand_escort"), shell.LastError);
        Hold(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
        shell.ForcedRoll = 1;
        Hold(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
        Pin(ShellScreen.Battle, shell.Screen);
    }

    public static void DefeatActiveEncounter(GameShell shell)
    {
        Hold(shell.Encounter is not null, "encounter required");
        foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
        {
            unit.Wounds = 0;
            unit.Alive = false;
        }
        Pin("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
        shell.LeaveBattle();
    }

    public static void WinActiveEncounter(GameShell shell)
    {
        Hold(shell.Encounter is not null, "encounter required");
        foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
        {
            unit.Wounds = 0;
            unit.Alive = false;
        }
        Pin("victory", TacticalLoop.RefreshStatus(shell.Encounter));
        shell.LeaveBattle();
    }

    /// <summary>Replica of the Shell LCG after construction. Chargen omen
    /// consumes three draws; Session case tests then consume one d100.</summary>
    public sealed class ShellStream
    {
        uint _state;
        public int Calls { get; private set; }
        public ShellStream(int seed) => _state = unchecked((uint)seed);

        public int Next(int minInclusive, int maxExclusive)
        {
            Calls++;
            _state = Lcg.LcgNext(_state);
            return Lcg.RangeInclusive(_state, minInclusive, maxExclusive - 1);
        }

        public int D100() => Next(1, 101);

        public int DiceD100()
        {
            var tens = Next(0, 10);
            var units = Next(1, 11);
            var mapped = tens * 10 + units;
            return mapped == 100 ? 100 : mapped;
        }
    }

    public static ShellStream AfterOmen(int seed = 42)
    {
        var stream = new ShellStream(seed);
        stream.Next(1, 6);
        stream.Next(1, 11);
        stream.Next(1, 101);
        return stream;
    }

    public static void WithSaveDir(Action<string> body)
    {
        var dir = SaveDir();
        try { body(dir); }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
