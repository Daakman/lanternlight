using System.Reflection;
using System.Text.Json;
using VesperInquest.Core;
using static SessionHarness;

/// <summary>Constructor, public API, Focus Power routing, and preserved Session bugs.</summary>
static class SessionContractTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Session-INV-26 constructor rejects missing save directory and defaults seed 42", () =>
        {
            Boom<ArgumentException>(() => new GameShell(TestPaths.FindDataDir(), 42, null),
                "saveDirectory is required and must be a non-empty path. (Parameter 'saveDirectory')");
            Boom<ArgumentException>(() => new GameShell(TestPaths.FindDataDir(), 42, ""),
                "saveDirectory is required and must be a non-empty path. (Parameter 'saveDirectory')");
            Boom<ArgumentException>(() => new GameShell(TestPaths.FindDataDir(), 42, "   "),
                "saveDirectory is required and must be a non-empty path. (Parameter 'saveDirectory')");
            var shell = new GameShell(TestPaths.FindDataDir(), saveDirectory: SaveDir());
            Pin(42, shell.Seed);
            Pin(ShellScreen.Title, shell.Screen);
            Pin("", shell.LastError);
            Pin("", shell.LastMessage);
            Pin("companion_bren", GameShell.CompanionBrenId);
            Pin("companion_sera", GameShell.CompanionSeraId);
            Pin("companion_holt", GameShell.CompanionHoltId);
            Pin("slot_1,slot_2,slot_3", string.Join(",", GameShell.NamedSaveSlots));
        });

        Test("Session-INV-27 preserved bug B33, fix later: constructor binds the data directory for process-wide catalogs", () =>
        {
            TacticalLoop.BindDataDirectory(null);
            var shell = Fresh();
            Pin(ShellScreen.Title, shell.Screen);
            var maps = TacticalLoop.BoundMaps();
            Pin(JsonValueKind.Object, maps.ValueKind);
            Hold(Directory.Exists(shell.SaveDirectory));
        });

        Test("Session-INV-28 constructor throws when assigned companion id is not companion_bren", () =>
        {
            var src = TestPaths.FindDataDir();
            var tmp = Path.Combine(Path.GetTempPath(), "vesper-session-data-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyDirectory(src, tmp);
                var path = Path.Combine(tmp, "shell_content.json");
                var text = File.ReadAllText(path).Replace("\"assigned_id\": \"companion_bren\"", "\"assigned_id\": \"companion_sera\"");
                File.WriteAllText(path, text);
                Boom<InvalidDataException>(() => new GameShell(tmp, 42, SaveDir()),
                    "shell_content.json companion ids must match the public GameShell companion constants");
            }
            finally
            {
                if (Directory.Exists(tmp))
                    Directory.Delete(tmp, true);
            }
        });

        Test("Session-INV-29 out-of-battle FocusPower uses the caller mode; battle FocusPower ignores mode", () =>
        {
            var restrained = Fresh();
            ReadyCase(restrained, "wick_listener");
            var rlead = restrained.Party!.Members[0];
            Pin(1, rlead.Snapshot.ChannelRating);
            rlead.Snapshot.Xp = 500;
            rlead.Snapshot.XpTotal = 500;
            Hold(restrained.LearnPower("wick_spark", rlead.Id), restrained.LastError);
            Pin("Acolyte Vale learns Wick-Spark.", restrained.LastMessage);
            Hold(restrained.FocusPower("wick_spark", rlead.Id, "restrained"), restrained.LastError);
            Pin("Acolyte Vale focuses Wick-Spark.", restrained.LastMessage);
            Pin(9, rlead.Snapshot.Wounds);
            var badMode = Fresh();
            ReadyCase(badMode, "wick_listener");
            badMode.Party!.Members[0].Snapshot.Xp = 500;
            badMode.Party.Members[0].Snapshot.XpTotal = 500;
            Hold(badMode.LearnPower("wick_spark", badMode.Party.Members[0].Id), badMode.LastError);
            Hold(!badMode.FocusPower("wick_spark", badMode.Party.Members[0].Id, "nope"));
            Pin("unknown casting mode: nope", badMode.LastError);

            var unrestrained = Fresh();
            ReadyCase(unrestrained, "wick_listener");
            var ulead = unrestrained.Party!.Members[0];
            ulead.Snapshot.Xp = 500;
            ulead.Snapshot.XpTotal = 500;
            Hold(unrestrained.LearnPower("wick_spark", ulead.Id), unrestrained.LastError);
            Hold(unrestrained.FocusPower("wick_spark", ulead.Id, "unrestrained"), unrestrained.LastError);
            Pin("Acolyte Vale focuses Wick-Spark.", unrestrained.LastMessage);
            Pin(9, ulead.Snapshot.Wounds);

            var battleA = Fresh();
            ReadyCase(battleA, "wick_listener");
            battleA.Party!.Members[0].Snapshot.Xp = 500;
            battleA.Party.Members[0].Snapshot.XpTotal = 500;
            Hold(battleA.LearnPower("wick_spark", battleA.Party.Members[0].Id), battleA.LastError);
            WalkWarehouseLoud(battleA);
            Hold(battleA.Battle().PlayerTurn);
            Hold(battleA.FocusPower("wick_spark", battleA.Party.Members[0].Id, "nope"), battleA.LastError);
            Pin("Acolyte Vale focuses Wick-Spark.", battleA.LastMessage);
            var battleMsg = battleA.LastMessage;
            var battleWounds = battleA.Party.Members[0].Snapshot.Wounds;
            var battleCorr = battleA.Party.Members[0].Snapshot.Corruption;

            var battleB = Fresh();
            ReadyCase(battleB, "wick_listener");
            battleB.Party!.Members[0].Snapshot.Xp = 500;
            battleB.Party.Members[0].Snapshot.XpTotal = 500;
            Hold(battleB.LearnPower("wick_spark", battleB.Party.Members[0].Id), battleB.LastError);
            WalkWarehouseLoud(battleB);
            Hold(battleB.FocusPower("wick_spark", battleB.Party.Members[0].Id, "unrestrained"), battleB.LastError);
            Pin(battleMsg, battleB.LastMessage);
            Pin(battleWounds, battleB.Party.Members[0].Snapshot.Wounds);
            Pin(battleCorr, battleB.Party.Members[0].Snapshot.Corruption);
        });

        Test("Session-INV-30 battle Focus Power draws from the Shell stream", () =>
        {
            var shell = Fresh();
            ReadyCase(shell, "wick_listener");
            shell.Party!.Members[0].Snapshot.Xp = 500;
            shell.Party.Members[0].Snapshot.XpTotal = 500;
            Hold(shell.LearnPower("wick_spark", shell.Party.Members[0].Id), shell.LastError);
            WalkWarehouseLoud(shell);
            Hold(shell.FocusPower("wick_spark", shell.Party.Members[0].Id), shell.LastError);
            Pin("Acolyte Vale focuses Wick-Spark.", shell.LastMessage);
            Hold(shell.Screen == ShellScreen.Battle);

            var after = Fresh();
            ReadyCase(after, "wick_listener");
            after.Party!.Members[0].Snapshot.Xp = 500;
            after.Party.Members[0].Snapshot.XpTotal = 500;
            Hold(after.LearnPower("wick_spark", after.Party.Members[0].Id), after.LastError);
            Hold(after.FocusPower("wick_spark", after.Party.Members[0].Id), after.LastError);
            WalkToPierQuiet(after);
            after.ForcedTarget = 44;
            Hold(after.ChooseCase("search_pilings"), after.LastError);
            Hold(after.Case().PendingReroll);
            var hit = Fresh();
            ReadyCase(hit, "wick_listener");
            hit.Party!.Members[0].Snapshot.Xp = 500;
            hit.Party.Members[0].Snapshot.XpTotal = 500;
            Hold(hit.LearnPower("wick_spark", hit.Party.Members[0].Id), hit.LastError);
            Hold(hit.FocusPower("wick_spark", hit.Party.Members[0].Id), hit.LastError);
            WalkToPierQuiet(hit);
            hit.ForcedTarget = 45;
            Hold(hit.ChooseCase("search_pilings"), hit.LastError);
            Hold(!hit.Case().PendingReroll);
        });

        Test("Session-INV-35 Core Session types do not reference Godot", () =>
        {
            var refs = typeof(GameShell).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "");
            Hold(refs.All(name => !name.Contains("Godot", StringComparison.OrdinalIgnoreCase)), string.Join(",", refs));
            Hold(typeof(GameShell).Assembly.GetTypes().All(t => t.Namespace is null || !t.Namespace.Contains("Godot", StringComparison.Ordinal)));
        });

        Test("Session-INV-36 hub skirmish does not consume the Shell investigation stream", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            shell.OpenHub();
            shell.StartHubSkirmish();
            WinActiveEncounter(shell);
            Pin(ShellScreen.Hub, shell.Screen);
            shell.LeaveSafehouse();
            WalkToPierQuiet(shell);
            shell.ForcedTarget = 23;
            Hold(shell.ChooseCase("search_pilings"), shell.LastError);
            Hold(!shell.Case().PendingReroll);
        });

        Test("Session-INV-37 public GameShell methods and defaults survive as listed", () =>
        {
            var type = typeof(GameShell);
            void Has(string name, int args)
            {
                var match = type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(m => m.Name == name && !m.IsSpecialName)
                    .ToArray();
                Hold(match.Length >= 1, "missing " + name);
                Hold(match.Any(m => m.GetParameters().Length == args || m.GetParameters().Count(p => !p.IsOptional) <= args && m.GetParameters().Length >= args),
                    name + " arity");
            }
            Has("Title", 0); Has("CharGenScreen", 0); Has("Hub", 0); Has("Case", 0); Has("Battle", 0);
            Has("Epilogue", 0); Has("SpendXp", 0); Has("Loadout", 0); Has("GoTitle", 0);
            Has("StartNewCampaign", 0); Has("OpenLoad", 0); Has("OpenSave", 0); Has("CloseSave", 0);
            Has("OpenHub", 0); Has("LeaveSafehouse", 0); Has("LaunchNextCase", 0); Has("ContinueFromCase", 0);
            Has("ReturnFromEpilogue", 0); Has("OpenLoadout", 1); Has("CloseLoadout", 0);
            Has("OpenSpendXp", 1); Has("CloseSpendXp", 0); Has("OpenRequisition", 0); Has("CloseRequisition", 0);
            Has("ChooseCase", 1); Has("RerollCase", 1); Has("ToggleBrenAccompanying", 0);
            Has("UpgradeSafehouse", 0); Has("InstallUpgrade", 1); Has("AssignDowntime", 4);
            Has("AssignAllDowntime", 1); Has("ResolveDowntime", 0); Has("SkillTarget", 5);
            Has("LearnPower", 2); Has("FocusPower", 3); Has("RequisitionItem", 3); Has("FollowLead", 1);
            Has("BurnSparks", 1); Has("OfferSparksSurvival", 0); Has("ResolveSparksChoice", 1);
            Has("RequisitionChoices", 0); Has("LearnablePowerChoices", 0); Has("KnownPowerChoices", 0);
            Has("HubLeadChoices", 0); Has("BeginPendingAction", 1); Has("ClickTile", 2);
            Has("SelectTarget", 1); Has("HalfMove", 2); Has("FullMove", 2); Has("Disengage", 2);
            Has("Aim", 0); Has("Attack", 1); Has("SemiBurst", 1); Has("FullBurst", 1);
            Has("Reload", 0); Has("ClearJam", 0); Has("DefensiveStance", 0); Has("EndTurn", 0);
            Has("UsePower", 2); Has("EndSustainedPower", 1); Has("ReachableMoveTiles", 0);
            Has("AttackableEnemyIds", 0); Has("UnitAmmo", 0); Has("TryMoveTo", 2);
            Has("StepAi", 0); Has("StepAiUntilPlayer", 0); Has("AutoFight", 1);
            Has("StartHubSkirmish", 0); Has("LeaveBattle", 0); Has("EnterPendingEncounter", 0);
            Has("ResolveReaction", 1); Has("QuickSkirmish", 0); Has("SetArrivalState", 2);
            Has("TransitionContext", 0); Has("SaveGame", 2); Has("LoadGame", 1); Has("ListSaveSlots", 0);
            Has("FinishCharGen", 0); Has("BuyAdvance", 3); Has("EquipWeapon", 2);
            Has("EquipArmourPiece", 2); Has("UseConsumable", 2);

            var ctor = type.GetConstructors().Single();
            Pin(3, ctor.GetParameters().Length);
            Pin(42, ctor.GetParameters()[1].DefaultValue);
            Hold(ctor.GetParameters()[0].HasDefaultValue);
            Hold(ctor.GetParameters()[2].HasDefaultValue);

            var focus = type.GetMethod("FocusPower")!;
            Pin("unrestrained", focus.GetParameters()[2].DefaultValue);
            var save = type.GetMethod("SaveGame")!;
            Pin("emberreach", save.GetParameters()[0].DefaultValue);
            Pin(true, save.GetParameters()[1].DefaultValue);
            var load = type.GetMethod("LoadGame")!;
            Pin("emberreach", load.GetParameters()[0].DefaultValue);
            var auto = type.GetMethod("AutoFight")!;
            Pin(80, auto.GetParameters()[0].DefaultValue);
            var assignAll = type.GetMethod("AssignAllDowntime")!;
            Pin("recuperate", assignAll.GetParameters()[0].DefaultValue);

            var ex = new ShellRuleException("invalid_transition", "no encounter");
            Pin("invalid_transition", ex.Code);
            Pin("no encounter", ex.Message);
        });

        Test("Session-INV-38 preserved bug B26, fix later: shell exposes no heal shrug initiative or bonus-DoS spark spend APIs", () =>
        {
            var names = typeof(GameShell).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Select(m => m.Name)
                .ToHashSet(StringComparer.Ordinal);
            Hold(!names.Contains("SpendSparks"));
            Hold(!names.Contains("HealWithSparks"));
            Hold(!names.Contains("ShrugWithSparks"));
            Hold(names.Contains("BurnSparks"));
            Hold(names.Contains("RerollCase"));
            Hold(names.Contains("ResolveSparksChoice"));
        });

        Test("Session-INV-37 CharacteristicDisplayName strings stay locked through chargen summary", () =>
        {
            var shell = Fresh();
            shell.StartNewCampaign();
            shell.SetCharGenName("Acolyte Vale");
            Hold(shell.AdvanceCharGen());
            shell.SelectHomeworld("lantern_archive");
            Hold(shell.AdvanceCharGen());
            shell.SelectBackground("archive_copyist");
            Hold(shell.AdvanceCharGen());
            shell.SelectCareer("case_scribe");
            Hold(shell.AdvanceCharGen());
            shell.SetStatMode("rolled");
            shell.RollCharacteristics();
            Hold(shell.AdvanceCharGen());
            Pin("Melee (MEL) 28  Marksmanship (MRK) 28  Strength (STR) 17  Toughness (TGH) 30  Agility (AGIL) 33  Intelligence (INT) 35  Perception (PER) 33  Willpower (WP) 36  Presence (PRS) 29",
                shell.CharGenScreen().Summary);
        });

        Test("Session-INV-29 LearnPower with no retinue fails exactly", () =>
        {
            var shell = Fresh();
            Hold(!shell.LearnPower("wick_spark"));
            Pin("no retinue", shell.LastError);
            Hold(!shell.FocusPower("wick_spark"));
            Pin("no retinue", shell.LastError);
        });

        return tests;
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
