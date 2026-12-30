using Lanternfall.Core;

/// <summary>Regression coverage for the ten game bugs found by the fuzz
/// probes and the deep Godot fuzz walks.</summary>
static class FuzzGameBugTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "lanternfall-fuzz-bug-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh() => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: SaveDir());

        void FinishWizard(GameShell shell)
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
            True(shell.FinishCharGen());
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
        }

        GameShell Campaign()
        {
            var shell = Fresh();
            FinishWizard(shell);
            return shell;
        }

        GameShell CampaignBattle()
        {
            var shell = Campaign();
            foreach (var id in new[] { "depart_for_pier_nine", "demand_escort", "go_warehouse_loud", "force_warehouse" })
            {
                shell.ForcedRoll = 1;
                True(shell.ChooseCase(id), id + ": " + shell.LastError);
            }
            shell.ForcedRoll = null;
            Eq(ShellScreen.Battle, shell.Screen);
            shell.StepAiUntilPlayer();
            True(shell.Battle().PlayerTurn, "campaign battle never reached a player turn");
            return shell;
        }

        Test("fuzz bug: null case choice is rejected without throwing", () =>
        {
            var shell = Campaign();
            True(!shell.ChooseCase(null!), "null choice was accepted");
            True(shell.LastError.Length > 0, "null choice left no error");
            Eq(ShellScreen.Case, shell.Screen);
        });

        Test("fuzz bug: unknown NPC dialogue is rejected on the case screen", () =>
        {
            var shell = Campaign();
            True(!shell.ChooseCase("dialogue:open:Zz Unknown Person"), "unknown NPC dialogue was accepted");
            True(shell.LastError.Contains("not here", StringComparison.OrdinalIgnoreCase), shell.LastError);
            True(!shell.Case().InDialogue, "unknown NPC opened a conversation");
        });

        Test("fuzz bug: unknown NPC dialogue is rejected on the hub and in battle", () =>
        {
            var hub = Campaign();
            hub.OpenHub();
            Eq(ShellScreen.Hub, hub.Screen);
            True(!hub.ChooseCase("dialogue:open:Zz Unknown Person"), "hub accepted unknown NPC dialogue");
            Eq(ShellScreen.Hub, hub.Screen);

            var battle = CampaignBattle();
            True(!battle.ChooseCase("dialogue:open:Zz Unknown Person"), "battle accepted unknown NPC dialogue");
            Eq(ShellScreen.Battle, battle.Screen);
        });

        Test("fuzz bug: closing dialogue is rejected in battle", () =>
        {
            var shell = CampaignBattle();
            True(!shell.ChooseCase("dialogue:close"), "battle accepted dialogue close");
            Eq(ShellScreen.Battle, shell.Screen);
        });

        Test("fuzz bug: case choices are rejected on the hub", () =>
        {
            var shell = Campaign();
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            True(!shell.ChooseCase("depart_for_pier_nine"), "hub accepted a case choice");
            Eq(ShellScreen.Hub, shell.Screen);
            Eq("magister_briefing", shell.CampaignState!.CaseState!.CurrentSceneId);
        });

        Test("fuzz bug: case choices are rejected on the loadout screen", () =>
        {
            var shell = Campaign();
            shell.OpenLoadout();
            Eq(ShellScreen.Loadout, shell.Screen);
            True(!shell.ChooseCase("depart_for_pier_nine"), "loadout accepted a case choice");
            Eq(ShellScreen.Loadout, shell.Screen);
            Eq("magister_briefing", shell.CampaignState!.CaseState!.CurrentSceneId);
        });

        Test("fuzz bug: unknown and dead attack targets are rejected", () =>
        {
            var shell = CampaignBattle();
            True(!shell.Attack("zz_no_such_unit"), "unknown attack target was accepted");
            True(shell.LastError.Contains("not available", StringComparison.OrdinalIgnoreCase), shell.LastError);

            var attackable = shell.AttackableEnemyIds();
            True(attackable.Count > 0, "no living foe to mark dead");
            var foe = shell.Encounter!.Combatants[attackable[0]];
            foe.Wounds = 0;
            foe.Alive = false;
            True(!shell.Attack(foe.Id), "dead attack target was accepted");
            True(shell.LastError.Contains("not available", StringComparison.OrdinalIgnoreCase), shell.LastError);
        });

        Test("fuzz bug: unknown consumable is rejected without throwing", () =>
        {
            var shell = Campaign();
            shell.OpenLoadout();
            var lead = shell.Party!.Members[0].Id;
            True(!shell.UseConsumable(lead, "zz_no_such_item"), "unknown consumable was accepted");
            True(shell.LastError.Contains("unknown gear", StringComparison.OrdinalIgnoreCase), shell.LastError);
        });

        Test("fuzz bug: unknown armour is rejected without throwing", () =>
        {
            var shell = Campaign();
            shell.OpenLoadout();
            var lead = shell.Party!.Members[0].Id;
            True(!shell.EquipArmourPiece(lead, "zz_no_such_armour"), "unknown armour was accepted");
            True(shell.LastError.Contains("unknown armour", StringComparison.OrdinalIgnoreCase), shell.LastError);
        });

        Test("fuzz bug: reload is disabled for a weapon with no magazine", () =>
        {
            var shell = CampaignBattle();
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            actor.WeaponRange = 1;
            var reload = shell.Battle().Actions.Single(action => action.Id == "reload");
            True(!reload.Enabled, "reload stayed enabled for a melee weapon");
            True(reload.Reason.Contains("magazine", StringComparison.OrdinalIgnoreCase), reload.Reason);
            True(!shell.Reload(), "melee reload was accepted");
            True(shell.LastError.Contains("magazine", StringComparison.OrdinalIgnoreCase), shell.LastError);
        });

        Test("fuzz bug: jammed roster click selects the target and does not attack", () =>
        {
            var shell = CampaignBattle();
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            True(actor.WeaponRange > 1, "jam test needs a ranged weapon");
            actor.Jammed = true;
            var battle = shell.Battle();
            var attack = battle.Actions.Single(action => action.Id == "attack");
            True(!attack.Enabled, "attack stayed enabled while jammed");
            var attackable = shell.AttackableEnemyIds();
            True(attackable.Count > 0, "no attackable foe for the jam click test");
            var target = attackable[0];
            True(shell.SelectTarget(target), shell.LastError);
            True(!BattleTargetClick.ShouldAttack(shell.Battle(), shell.AttackableEnemyIds(), target),
                "jammed roster click would still attack");
            var wounds = shell.Encounter!.Combatants[target].Wounds;
            True(!shell.Attack(target), "jammed attack was accepted");
            Eq(wounds, shell.Encounter.Combatants[target].Wounds);
        });

        return tests;
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }
}
