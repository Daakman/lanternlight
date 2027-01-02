using System.Text;
using VesperInquest.Core;

static class PersistenceTestSupport
{
    public static readonly int[] Seeds = [1, 42, 99, 2027];
    public const string Stamp = "1970-01-01T00:00:00Z";

    public static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what.Length > 0 ? what : "expected true");
    }

    public static void ThrowsCode(Action body, string code, string? message = null)
    {
        try { body(); }
        catch (SaveLoadException ex)
        {
            Eq(code, ex.Code, "exception code");
            if (message is not null) Eq(message, ex.Message, "exception message");
            return;
        }
        throw new InvalidOperationException($"expected SaveLoadException {code}");
    }

    public static string TempDir(string prefix) =>
        Path.Combine(Path.GetTempPath(), "vesper-persist-" + prefix + "-" + Guid.NewGuid().ToString("N"));

    public static void Cleanup(string dir)
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    public static GameShell Fresh(string saveDir, int seed = 42) =>
        new(TestPaths.FindDataDir(), seed, saveDir);

    public static void FinishLead(GameShell shell, string name = "Acolyte Vale")
    {
        shell.StartNewCampaign();
        shell.SetCharGenName(name);
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectHomeworld("lantern_archive");
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectBackground("archive_copyist");
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectCareer("case_scribe");
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SetStatMode("rolled");
        shell.RollCharacteristics();
        True(shell.AdvanceCharGen(), shell.LastError);
        var gen = shell.CharGenScreen();
        shell.SelectSkill(gen.Skills[0].Id);
        shell.SelectTalent(gen.Talents[0].Id);
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.RollOmenPackage();
        True(shell.AdvanceCharGen(), shell.LastError);
        shell.SelectLoadout("enforcer_kit");
        True(shell.AdvanceCharGen(), shell.LastError);
        True(shell.FinishCharGen(), shell.LastError);
        True(shell.ChooseCase("take_bren_along"), shell.LastError);
    }

    public static void Choose(GameShell shell, string choiceId)
    {
        if (shell.Screen == ShellScreen.Battle)
        {
            True(shell.AutoFight(), "fight before choice");
            True(shell.Encounter is { Status: "victory" }, $"fight ended {shell.Encounter?.Status}");
            shell.LeaveBattle();
        }
        if (shell.Screen == ShellScreen.Hub && shell.CampaignState?.Phase == "case")
            shell.LeaveSafehouse();
        shell.ForcedRoll = 1;
        True(shell.ChooseCase(choiceId), $"{choiceId}: {shell.LastError}");
    }

    public static void WalkWarehouseFight(GameShell shell)
    {
        Choose(shell, "depart_for_pier_nine");
        Choose(shell, "demand_escort");
        Choose(shell, "go_warehouse_loud");
        Choose(shell, "force_warehouse");
        Eq(ShellScreen.Battle, shell.Screen, "warehouse battle");
    }

    public static void ForceWarehouseDefeat(GameShell shell, bool killLead)
    {
        var players = shell.Encounter!.Combatants.Values.Where(c => c.Faction == "lanternate").ToList();
        True(players.Count >= 1, "need player combatants");
        for (var i = 0; i < players.Count; i++)
        {
            players[i].Wounds = 0;
            players[i].Alive = false;
            if (killLead && i == 0)
            {
                players[i].CriticalDamage = players[i].MaxCriticalDamage;
                players[i].Dead = true;
            }
            else
            {
                players[i].CriticalDamage = 4;
            }
        }
        Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter), "forced defeat");
        shell.LeaveBattle();
    }

    public static void ForceLeadDeathKeepOthers(GameShell shell)
    {
        var players = shell.Encounter!.Combatants.Values.Where(c => c.Faction == "lanternate").ToList();
        True(players.Count >= 2, "need two player combatants");
        players[0].Wounds = 0;
        players[0].Alive = false;
        players[0].CriticalDamage = players[0].MaxCriticalDamage;
        players[0].Dead = true;
        foreach (var foe in shell.Encounter.Combatants.Values.Where(c => c.Faction != "lanternate"))
        {
            foe.Wounds = 0;
            foe.Alive = false;
        }
        Eq("victory", TacticalLoop.RefreshStatus(shell.Encounter), "forced victory after lead death");
        shell.LeaveBattle();
    }

    public static Dictionary<string, object?> ReadEnvelope(string saveDir, string slot)
    {
        var path = Path.Combine(saveDir, slot + ".json");
        return SaveLoad.ParseObject(File.ReadAllText(path, Encoding.UTF8));
    }

    public static Dictionary<string, object?> PayloadOf(Dictionary<string, object?> envelope) =>
        (Dictionary<string, object?>)envelope["payload"]!;

    public static Dictionary<string, object?> ShellOf(Dictionary<string, object?> envelope) =>
        (Dictionary<string, object?>)PayloadOf(envelope)["shell"]!;

    public static string PayloadCanonical(string saveDir, string slot)
    {
        var loaded = SaveLoad.DeserializeSave(File.ReadAllText(Path.Combine(saveDir, slot + ".json"), Encoding.UTF8));
        return SaveLoad.CanonicalJson(loaded["payload"]);
    }

    public static void WriteMutatedSlot(string saveDir, string slot, Action<Dictionary<string, object?>> mutate)
    {
        var envelope = ReadEnvelope(saveDir, slot);
        mutate(envelope);
        var payload = PayloadOf(envelope);
        envelope["checksum"] = SaveLoad.PayloadChecksum(payload);
        File.WriteAllText(Path.Combine(saveDir, slot + ".json"), SaveLoad.CanonicalJson(envelope), new UTF8Encoding(false));
    }

    public static Dictionary<string, object?> ValidSnapshot(string name = "Acolyte Vale") => new()
    {
        ["name"] = name,
        ["homeworld_id"] = "lantern_archive",
        ["career_id"] = "case_scribe",
        ["characteristics"] = new Dictionary<string, object?>
        {
            ["mel"] = 30, ["mrk"] = 30, ["str"] = 30, ["tgh"] = 30, ["agil"] = 30,
            ["int"] = 30, ["per"] = 30, ["wp"] = 30, ["prs"] = 30,
        },
        ["max_wounds"] = 10,
        ["wounds"] = 10,
        ["career_rank"] = 1,
        ["sparks_max"] = 2,
        ["sparks_current"] = 2,
        ["corruption"] = 0,
        ["fracture"] = 0,
        ["sway"] = 25,
        ["crowns"] = 0,
        ["xp"] = 0,
        ["xp_total"] = 0,
        ["xp_spent"] = 0,
        ["inventory"] = new List<object?> { "enforcer_rifle" },
        ["gear"] = new List<object?> { "enforcer_rifle" },
    };

    public static Dictionary<string, object?> ValidParty(int members = 1, int maxSize = 4, int seals = 1)
    {
        var list = new List<object?>();
        for (var i = 0; i < members; i++)
        {
            list.Add(new Dictionary<string, object?>
            {
                ["id"] = "member_" + (i + 1),
                ["name"] = "Acolyte " + (i + 1),
                ["role"] = "acolyte",
                ["formation_slot"] = "mid",
                ["active"] = true,
                ["snapshot"] = ValidSnapshot("Acolyte " + (i + 1)),
            });
        }
        return new Dictionary<string, object?>
        {
            ["max_size"] = maxSize,
            ["members"] = list,
            ["leader_id"] = members > 0 ? "member_1" : null,
            ["seals"] = seals,
            ["shared_stash"] = new List<object?>(),
            ["notes"] = "",
            ["flags"] = new List<object?>(),
        };
    }

    public static Dictionary<string, object?> ValidEnvelope(
        Dictionary<string, object?>? party = null,
        Dictionary<string, object?>? shell = null,
        Dictionary<string, object?>? campaign = null,
        List<object?>? encounterLog = null,
        int schema = 2)
    {
        var payload = SaveLoad.BuildPayload(
            party ?? ValidParty(),
            campaign: campaign ?? SaveLoad.DefaultCampaignSection(),
            shell: shell ?? SaveLoad.DefaultShellSection(),
            encounterLog: encounterLog);
        var envelope = SaveLoad.SerializeSave("emberreach_arc", "slot_a", Stamp, payload);
        envelope["schema_version"] = schema;
        return envelope;
    }

    public static Dictionary<string, object?> SnapshotOf(Dictionary<string, object?> party, int index = 0)
    {
        var members = (List<object?>)party["members"]!;
        var member = (Dictionary<string, object?>)members[index]!;
        return (Dictionary<string, object?>)member["snapshot"]!;
    }
}
