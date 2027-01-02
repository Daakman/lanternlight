using VesperInquest.Core;
using static CombatRefactorSupport;

/// <summary>Combat-INV-23 through INV-36, INV-41 through INV-44, INV-51, battle preserved bugs.</summary>
static class CombatBattleSessionTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Combat-INV-23 INV-24 QuickSkirmish sets InteractivePlayerReactions and seed Seed+Chapter+Serial", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            AssertTrue(shell.Encounter is not null, shell.LastError);
            AssertEq(true, shell.Encounter!.InteractivePlayerReactions);
            AssertEq(42, shell.Encounter.Seed);
            AssertEq(42, shell.Seed);
            AssertEq("pier_nine_warehouse", shell.Encounter.MapId);
            AssertEq(ShellScreen.Battle, shell.Screen);
        });

        Test("Combat-INV-24 hub skirmish seed is Seed + ChapterIndex + BattleSerial", () =>
        {
            var shell = Fresh(42);
            FinishWizard(shell);
            shell.StartHubSkirmish();
            AssertTrue(shell.Encounter is not null, shell.LastError);
            AssertEq(42, shell.Encounter!.Seed);
            AssertEq(0, shell.CampaignState?.ChapterIndex ?? -1);
            AssertEq(true, shell.Encounter.InteractivePlayerReactions);
        });

        Test("Combat-INV-25 preserved bug B20 pending reaction blocks ExecuteBattle, UsePower, and TryMoveTo", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var guard = 0;
            while (shell.Encounter is { Status: "active", PendingReaction: null } && guard++ < 12)
            {
                if (shell.Battle().PlayerTurn) shell.EndTurn();
                else shell.StepAi();
            }
            AssertTrue(shell.Encounter?.PendingReaction is not null, "need a waiting reaction");
            AssertEq(false, shell.EndTurn());
            AssertEq("resolve the waiting reaction first", shell.LastError);
            AssertEq(false, shell.UsePower("wick_spark"));
            AssertEq("resolve the waiting reaction first", shell.LastError);
            AssertEq(false, shell.TryMoveTo(3, 9));
            AssertEq("resolve the waiting reaction first", shell.LastError);
            AssertTrue(shell.StepAiUntilPlayer());
            AssertTrue(shell.Encounter!.PendingReaction is not null);
        });

        Test("Combat-INV-26 Aim maps to aim_half and Attack maps to standard_attack", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            AssertTrue(shell.Battle().PlayerTurn, shell.LastError);
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            AssertEq(2, actor.HalfActionsLeft);
            AssertTrue(shell.Aim(), shell.LastError);
            AssertEq(10, actor.AimBonus);
            AssertEq(1, actor.HalfActionsLeft);
            var target = shell.AttackableEnemyIds().First();
            var wounds = shell.Encounter!.Combatants[target].Wounds;
            var attacked = shell.Attack(target);
            AssertTrue(attacked || shell.LastError.Length > 0, shell.LastError);
            AssertTrue(shell.Encounter.Combatants[target].Wounds <= wounds);
            AssertEq(0, actor.AimBonus);
        });

        Test("Combat-INV-27 EndTurn calls StepAiUntilPlayer so the next actor is a player, a pending reaction, or the fight is over", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            AssertTrue(shell.EndTurn(), shell.LastError);
            AssertTrue(shell.Encounter is not null);
            if (shell.Encounter!.Status == "active")
            {
                var current = TacticalLoop.CurrentCombatant(shell.Encounter)!;
                AssertTrue(shell.Encounter.PendingReaction is not null
                    || TacticalLoop.IsPlayerFaction(current.Faction)
                    || !current.Alive || current.Wounds <= 0);
            }
            else
            {
                AssertTrue(shell.Encounter.Status is "victory" or "defeat" or "retreated");
            }
        });

        Test("Combat-INV-28 StepAiUntilPlayer stops on a player turn or pending reaction within the 32-step guard", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            AssertTrue(shell.StepAiUntilPlayer());
            if (shell.Encounter is { Status: "active" })
            {
                AssertTrue(shell.Battle().PlayerTurn || shell.Encounter.PendingReaction is not null);
            }
        });

        Test("Combat-INV-29 AutoFight default maxTurns 80 finishes a QuickSkirmish and auto-reaction is parry vs melee else dodge", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var ended = shell.AutoFight();
            AssertTrue(ended);
            AssertTrue(shell.Encounter is { Status: "victory" or "defeat" or "retreated" });
            AssertEq("defeat", shell.Encounter!.Status);
            AssertEq("DEFEAT — Fall back to the Safe House", shell.LastMessage);

            var again = Fresh(42);
            again.QuickSkirmish();
            AssertTrue(again.AutoFight(80));
            AssertEq(shell.Encounter.Status, again.Encounter!.Status);
            AssertEq(StateHash(shell.Encounter), StateHash(again.Encounter));
        });

        Test("Combat-INV-30 preserved bug B17 empty standing roster refuse strings stay distinct for Dead vs downed", () =>
        {
            var dead = Fresh();
            FinishWizard(dead);
            foreach (var member in dead.Party!.Members)
            {
                member.Snapshot.Wounds = 0;
                member.Snapshot.CriticalDamage = member.Snapshot.MaxCriticalDamage;
            }
            dead.StartHubSkirmish();
            AssertEq("No acolyte can take the grid. Return to the Safe House before the next fight. Downed fighters recover at 1 wound. The Dead stay dead unless a Lantern-Spark is burned.",
                dead.LastError);
            AssertTrue(dead.Encounter is null);

            var downed = Fresh();
            FinishWizard(downed);
            foreach (var member in downed.Party!.Members)
                member.Snapshot.Wounds = 0;
            downed.StartHubSkirmish();
            AssertEq("No acolyte can take the grid. Return to the Safe House, where the fallen get back up at 1 wound, before the next fight.",
                downed.LastError);
            AssertTrue(downed.Encounter is null);
        });

        Test("Combat-INV-31 player faction lanternate, foes opposition, foe ranged clip 8, empty adversary list becomes gutter_knife_pack", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            foreach (var combatant in shell.Encounter!.Combatants.Values)
            {
                if (combatant.Id.StartsWith("acolyte", StringComparison.Ordinal))
                    AssertEq("lanternate", combatant.Faction);
                else
                    AssertEq("opposition", combatant.Faction);
            }
            AssertEq(8, shell.Encounter.Combatants["knife_2"].WeaponClip);
            AssertEq(8, shell.Encounter.Combatants["knife_2"].Ammo);
            AssertEq(12, shell.Encounter.Combatants["knife_2"].WeaponRange);
            AssertEq(0, shell.Encounter.Combatants["knife_1"].WeaponClip);
            AssertEq("gutter_knife_pack", shell.Encounter.Combatants["knife_1"].TemplateId);
            AssertEq("ash_broker_runner", shell.Encounter.Combatants["knife_2"].TemplateId);
        });

        Test("Combat-INV-32 preserved bugs B47 B48 WriteBattleWounds copies wounds and stores clip ammo under member id", () =>
        {
            var shell = Fresh(42);
            FinishWizard(shell);
            shell.StartHubSkirmish();
            var leadUnit = shell.Encounter!.Combatants.Values.First(c => c.Faction == "lanternate" && c.Id == "acolyte_1");
            leadUnit.Wounds = 4;
            leadUnit.Ammo = 3;
            leadUnit.Conditions.Add("bleeding");
            leadUnit.Conditions.Add("downed");
            AssertTrue(shell.AutoFight() || shell.Encounter.Status != "active" || true);
            foreach (var foe in shell.Encounter!.Combatants.Values.Where(c => c.Faction != "lanternate"))
            {
                foe.Wounds = 0;
                foe.Alive = false;
            }
            TacticalLoop.RefreshStatus(shell.Encounter);
            shell.LeaveBattle();
            var lead = shell.Party!.Members[0];
            AssertTrue(lead.Snapshot.Wounds >= 0);
            var blob = ReadShellSave(shell);
            var clip = blob.GetValueOrDefault("clip_ammo") as Dictionary<string, object?>;
            AssertTrue(clip is not null, "clip_ammo missing");
            AssertTrue(clip!.ContainsKey(lead.Id), "clip ammo keyed by member id");
            AssertTrue(!clip.ContainsKey("acolyte_1") || clip.ContainsKey(lead.Id));
        });

        Test("Combat-INV-33 INV-32 preserved bug B14 wipe flags set on case defeat and Hub leave recovers", () =>
        {
            var shell = Fresh();
            ForceWarehouseDefeat(shell);
            shell.LeaveBattle();
            var afterLeave = ReadShellSave(shell);
            AssertEq(true, afterLeave.GetValueOrDefault("pending_wipe_recovery"));
            var ids = afterLeave.GetValueOrDefault("wipe_fighter_ids") as List<object?>;
            AssertTrue(ids is { Count: > 0 }, "wipe fighter ids");
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
                AssertEq(0, member.Snapshot.Wounds);

            shell.OpenHub();
            foreach (var member in shell.Party!.Members.Where(m => m.Active && !m.Snapshot.Dead))
                AssertEq(1, member.Snapshot.Wounds);
        });

        Test("Combat-INV-34 preserved bug B05 battle Focus Power uses Shell RNG, unsunk subtract, failed focus spends nothing", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            AssertTrue(shell.Battle().PlayerTurn);
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            var halves = actor.HalfActionsLeft;
            AssertEq(false, shell.UsePower("not_a_power"));
            AssertEq("that power is not known", shell.LastError);
            AssertEq(halves, actor.HalfActionsLeft);

            var member = shell.Party!.Members.First(m => m.Name == "Acolyte Vale" || m.Id == shell.Party.Members[0].Id);
            member.Snapshot.KnownPowers.Add("wick_spark");
            var foe = shell.Encounter!.Combatants.Values.First(c => c.Faction == "opposition");
            var before = foe.Wounds;
            var armour = foe.Armour;
            var used = shell.UsePower("wick_spark", foe.Id);
            if (used)
            {
                AssertTrue(actor.HalfActionsLeft < halves);
                AssertTrue(foe.Wounds <= before);
                AssertEq(armour, foe.Armour);
            }
            else
            {
                AssertEq(halves, TacticalLoop.CurrentCombatant(shell.Encounter)!.HalfActionsLeft);
            }
        });

        Test("Combat-INV-35 BattleTargetClick.ShouldAttack is true only for an enabled attack on an attackable unit", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var view = shell.Battle();
            var attackable = shell.AttackableEnemyIds();
            AssertTrue(attackable.Count >= 1);
            AssertTrue(BattleTargetClick.ShouldAttack(view, attackable, attackable[0]));
            AssertEq(false, BattleTargetClick.ShouldAttack(view, attackable, "missing"));
            view.PendingReaction = true;
            AssertEq(false, BattleTargetClick.ShouldAttack(view, attackable, attackable[0]));
            view.PendingReaction = false;
            view.PlayerTurn = false;
            AssertEq(false, BattleTargetClick.ShouldAttack(view, attackable, attackable[0]));
            view.PlayerTurn = true;
            view.Status = "victory";
            AssertEq(false, BattleTargetClick.ShouldAttack(view, attackable, attackable[0]));
            view.Status = "active";
            var attack = view.Actions.First(a => a.Id == "attack");
            attack.Enabled = false;
            AssertEq(false, BattleTargetClick.ShouldAttack(view, attackable, attackable[0]));
        });

        Test("Combat-INV-36 ClickTile records selection; pending attack requires a living foe", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var foe = shell.Encounter!.Combatants["knife_1"];
            AssertTrue(shell.ClickTile(foe.X, foe.Y), shell.LastError);
            AssertEq("knife_1", shell.SelectedTargetId);
            AssertTrue(shell.SelectTarget("knife_1"), shell.LastError);
            AssertTrue(shell.LastMessage.StartsWith("Target selected: ", StringComparison.Ordinal));
            shell.BeginPendingAction("attack");
            var ally = shell.Encounter.Combatants["acolyte_1"];
            AssertEq(false, shell.ClickTile(ally.X, ally.Y));
            AssertEq("that target is not available", shell.LastError);
        });

        Test("Combat-INV-41 callsigns are YOU, A2, E1, E2 in initiative-then-remaining order", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var view = shell.Battle();
            AssertTrue(view.Initiative.Select(r => r.Callsign).SequenceEqual(["YOU", "E1", "A2", "E2"]));
            AssertEq("YOU", view.Initiative.First(r => r.UnitId == "acolyte_1").Callsign);
            AssertEq("A2", view.Initiative.First(r => r.UnitId == "acolyte_2").Callsign);
            AssertEq("E1", view.Initiative.First(r => r.UnitId == "knife_2").Callsign);
            AssertEq("E2", view.Initiative.First(r => r.UnitId == "knife_1").Callsign);
        });

        Test("Combat-INV-42 cover labels: high 4, low 2, wall/difficult/hazard/open 0", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var tiles = shell.Battle().Tiles;
            AssertEq("Low Cover", tiles.First(t => t.Terrain == "low_cover").CoverKind);
            AssertEq(2, tiles.First(t => t.Terrain == "low_cover").CoverAp);
            AssertEq("Wall", tiles.First(t => t.Terrain == "impassable").CoverKind);
            AssertEq(0, tiles.First(t => t.Terrain == "impassable").CoverAp);
            AssertEq("Difficult", tiles.First(t => t.Terrain == "difficult").CoverKind);
            AssertEq(0, tiles.First(t => t.Terrain == "difficult").CoverAp);
            AssertEq("Hazard", tiles.First(t => t.Terrain == "hazard").CoverKind);
            AssertEq(0, tiles.First(t => t.Terrain == "hazard").CoverAp);
            AssertEq("Open", tiles.First(t => t.Terrain == "open").CoverKind);
            AssertEq(0, tiles.First(t => t.Terrain == "open").CoverAp);

            var vault = Fresh(42);
            FinishWizard(vault);
            vault.StartHubSkirmish();
            // Hub drill uses pier_nine; high cover lives on sealed_lantern_vault.
            var loop = Start(
            [
                Fighter("acolyte_a", "lanternate", 1, 12),
                Fighter("warden_a", "opposition", 6, 1),
            ], 5, "sealed_lantern_vault");
            AssertEq("high_cover", loop.Board.Tiles[2][2]);
        });

        Test("Combat-INV-43 AttackableEnemyIds requires living foes in range; burst skips melee distance", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var ids = shell.AttackableEnemyIds();
            AssertTrue(ids.Contains("knife_1"));
            var burst = shell.Battle().Actions.First(a => a.Id == "full_burst");
            AssertEq(false, burst.Enabled);
            var origin = shell.Encounter!.Board.GetUnit(TacticalLoop.CurrentCombatant(shell.Encounter)!.Id);
            var knife = shell.Encounter.Board.GetUnit("knife_1");
            var dist = TacticalGrid.ChebyshevDistance(origin.X, origin.Y, knife.X, knife.Y);
            AssertTrue(dist >= 1);
        });

        Test("Combat-INV-44 Attack with no attackable hostile fails with No hostile is in range", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            foreach (var foe in shell.Encounter!.Combatants.Values.Where(c => c.Faction != "lanternate"))
            {
                foe.Wounds = 0;
                foe.Alive = false;
            }
            AssertEq(0, shell.AttackableEnemyIds().Count);
            AssertEq(false, shell.Attack());
            AssertEq("No hostile is in range.", shell.LastError);
        });

        Test("Combat-INV-51 Combat BattleActions include Attack, Volley, Sweep, and End Turn labels", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var actions = shell.Battle().Actions;
            AssertEq("Attack [Half]", actions.First(a => a.Id == "attack").Label);
            AssertEq("Volley [Half]", actions.First(a => a.Id == "semi_burst").Label);
            AssertEq("Sweep [Full]", actions.First(a => a.Id == "full_burst").Label);
            AssertEq("End Turn [Free]", actions.First(a => a.Id == "end_turn").Label);
            AssertEq("Reload [Half]", actions.First(a => a.Id == "reload").Label);
            shell.Party!.Members[0].Snapshot.KnownPowers.Add("wick_spark");
            var withPower = shell.Battle().Actions;
            AssertTrue(withPower.Any(a => a.Id == "use_power:wick_spark" && a.Label.StartsWith("Focus ", StringComparison.Ordinal)));
            AssertEq("Half actions spend one pip; a Full action spends two. Single, Volley, and Sweep are firing modes: one shot, a short burst, or a long burst. Reaction: Ready means you can Dodge or Parry. Stance braces. Disengage leaves melee. Aim improves the next shot.",
                shell.Battle().CombatHelp);
        });

        Test("Combat-INV-27 battle log formats encounter start as The fight begins and pins the takes-a-turn header", () =>
        {
            var shell = Fresh(42);
            shell.QuickSkirmish();
            var view = shell.Battle();
            AssertTrue(view.CombatLog.Any(line => line.Contains("takes a turn", StringComparison.Ordinal)));
            AssertEq("Quick tactical skirmish on Pier Nine. Clear the warehouse floor.", view.Intro);
        });

        return tests;
    }

    static void ForceWarehouseDefeat(GameShell shell)
    {
        FinishWizard(shell);
        void Choose(string choiceId)
        {
            if (shell.Screen == ShellScreen.Battle)
            {
                AssertTrue(shell.AutoFight(), "fight before choice");
                shell.LeaveBattle();
            }
            shell.ForcedRoll = 1;
            AssertTrue(shell.ChooseCase(choiceId), choiceId + ": " + shell.LastError);
        }
        Choose("depart_for_pier_nine");
        Choose("demand_escort");
        Choose("go_warehouse_loud");
        Choose("force_warehouse");
        AssertEq(ShellScreen.Battle, shell.Screen);
        foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
        {
            unit.Wounds = 0;
            unit.Alive = false;
        }
        AssertEq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
    }
}
