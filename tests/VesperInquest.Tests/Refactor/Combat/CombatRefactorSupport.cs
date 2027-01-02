using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VesperInquest.Core;

/// <summary>Shared helpers for Stage 4 Combat characterization tests.
/// Calls only public facades and contract types that survive the rewrite.</summary>
static class CombatRefactorSupport
{
    public static string DataDir() => TestPaths.FindDataDir();

    public static TurnOrderCatalog Catalog() =>
        TacticalLoop.LoadTurnOrder(Path.Combine(DataDir(), "turn_order.json"));

    public static JsonElement Maps() =>
        TacticalGrid.LoadTacticalMaps(Path.Combine(DataDir(), "tactical_maps.json"));

    public static LoopCombatant Fighter(
        string id, string faction, int x, int y,
        int agility = 40, int melee = 45, int marksmanship = 45, int tgh = 35, int wp = 40,
        int wounds = 12, int range = 1, string role = "bruiser")
    {
        return new LoopCombatant
        {
            Id = id,
            Faction = faction,
            Agility = agility,
            Melee = melee,
            Marksmanship = marksmanship,
            Tgh = tgh,
            Wp = wp,
            Wounds = wounds,
            WoundsMax = Math.Max(wounds, 12),
            Armour = 0,
            WeaponDamageSides = 10,
            WeaponBonus = 0,
            WeaponPen = 0,
            WeaponRange = range,
            WeaponClip = range > 1 ? 8 : 0,
            Ammo = range > 1 ? 8 : 0,
            ReloadActions = 1,
            WeaponRofSingle = range > 1 ? 1 : 0,
            WeaponRofSemi = range > 1 ? 3 : 0,
            WeaponRofFull = range > 1 ? 6 : 0,
            AiRole = role,
            X = x,
            Y = y,
            Facing = faction == "lanternate" ? "n" : "s",
        };
    }

    public static TacticalEncounterState Start(
        IReadOnlyList<LoopCombatant> roster, int seed, string mapId = "pier_nine_warehouse") =>
        TacticalLoop.StartTacticalEncounter(mapId, roster, seed, Catalog(), Maps());

    public static uint MixSeed(int seed, string mapId)
    {
        var catalog = Catalog();
        var mask = TacticalLoop.LcgMask(catalog);
        return (((uint)seed & mask) ^ TacticalLoop.Fnv1a32(mapId, catalog)) & mask;
    }

    public static void AdvanceTo(TacticalEncounterState state, string unitId)
    {
        var catalog = Catalog();
        var maps = Maps();
        var guard = 0;
        while (state.Status == "active" && TacticalLoop.CurrentCombatant(state)!.Id != unitId && guard++ < 24)
        {
            if (state.PendingReaction is not null)
            {
                TacticalLoop.ResolvePendingReaction(state, "take_hit", catalog);
                continue;
            }
            var current = TacticalLoop.CurrentCombatant(state)!;
            if (TacticalLoop.IsPlayerFaction(current.Faction, catalog))
                TacticalLoop.ExecuteAction(state, "end_turn", catalog, maps);
            else
                TacticalLoop.RunAiTurn(state, catalog, maps);
        }
        AssertEq(unitId, TacticalLoop.CurrentCombatant(state)!.Id, "advance to " + unitId);
    }

    public static void AdvanceToPlayer(TacticalEncounterState state)
    {
        var catalog = Catalog();
        var maps = Maps();
        var guard = 0;
        while (state.Status == "active" && guard++ < 24)
        {
            if (state.PendingReaction is not null)
            {
                TacticalLoop.ResolvePendingReaction(state, "take_hit", catalog);
                continue;
            }
            var current = TacticalLoop.CurrentCombatant(state)!;
            if (TacticalLoop.IsPlayerFaction(current.Faction, catalog)) return;
            TacticalLoop.RunAiTurn(state, catalog, maps);
        }
        AssertTrue(state.Status != "active" || TacticalLoop.IsPlayerFaction(TacticalLoop.CurrentCombatant(state)!.Faction, catalog),
            "expected a player turn");
    }

    public static string StateHash(TacticalEncounterState state)
    {
        var blob = TacticalLoop.SerializeEncounter(state);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(blob));
        return Convert.ToHexString(bytes);
    }

    public static void AssertLegalState(TacticalEncounterState state, string what)
    {
        AssertTrue(TacticalLoop.Statuses.Contains(state.Status), what + " status " + state.Status);
        AssertTrue(state.RoundNumber >= 1, what + " round");
        AssertTrue(state.TurnIndex >= 0 && (state.InitiativeOrder.Count == 0 || state.TurnIndex < state.InitiativeOrder.Count),
            what + " turn index");
        foreach (var id in state.InitiativeOrder)
            AssertTrue(state.Combatants.ContainsKey(id), what + " initiative id " + id);
        foreach (var (id, combatant) in state.Combatants)
        {
            AssertTrue(state.Board.Units.ContainsKey(id), what + " board unit " + id);
            AssertTrue(combatant.Wounds >= 0, what + " negative wounds " + id);
            AssertTrue(combatant.WoundsMax >= 1, what + " wounds max " + id);
            AssertTrue(combatant.CriticalDamage >= 0, what + " crit " + id);
            AssertTrue(!double.IsNaN(combatant.Wounds) && !double.IsInfinity(combatant.Wounds), what + " nan wounds");
        }
        if (state.Status == "active")
        {
            var current = TacticalLoop.CurrentCombatant(state);
            AssertTrue(current is not null, what + " missing current");
        }
    }

    public static string SaveDir() =>
        Path.Combine(Path.GetTempPath(), "vesper-combat-refactor-" + Guid.NewGuid().ToString("N"));

    public static GameShell Fresh(int seed = 42) =>
        new(DataDir(), seed: seed, saveDirectory: SaveDir());

    public static void FinishWizard(GameShell shell, string name = "Acolyte Vale")
    {
        shell.StartNewCampaign();
        shell.SetCharGenName(name);
        AssertTrue(shell.AdvanceCharGen());
        shell.SelectHomeworld("lantern_archive");
        AssertTrue(shell.AdvanceCharGen());
        shell.SelectBackground("archive_copyist");
        AssertTrue(shell.AdvanceCharGen());
        shell.SelectCareer("case_scribe");
        AssertTrue(shell.AdvanceCharGen());
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        AssertTrue(shell.AdvanceCharGen());
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        AssertTrue(shell.AdvanceCharGen());
        shell.RollOmenPackage();
        AssertTrue(shell.AdvanceCharGen());
        shell.SelectLoadout("enforcer_kit");
        AssertTrue(shell.AdvanceCharGen());
        AssertTrue(shell.FinishCharGen(), shell.LastError);
        AssertTrue(shell.ChooseCase("take_bren_along"), shell.LastError);
    }

    public static Dictionary<string, object?> ReadShellSave(GameShell shell, string slot = "emberreach")
    {
        AssertTrue(shell.SaveGame(slot), shell.LastError);
        var path = Path.Combine(shell.SaveDirectory, slot + ".json");
        var loaded = SaveLoad.DeserializeSave(SaveLoad.ParseObject(File.ReadAllText(path)));
        var payload = loaded["payload"] as Dictionary<string, object?>
            ?? throw new InvalidOperationException("save payload missing");
        return payload["shell"] as Dictionary<string, object?>
            ?? throw new InvalidOperationException("save shell missing");
    }

    public static void AssertEq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void AssertTrue(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what.Length > 0 ? what : "expected true");
    }

    public static void AssertThrowsCode(Action body, string code)
    {
        try { body(); }
        catch (TacticalLoopException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected TacticalLoopException {code}");
    }

    public static void AssertThrows<TException>(Action body) where TException : Exception
    {
        try { body(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }
}
