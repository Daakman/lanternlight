using VesperInquest.Core;
using VesperInquest.Playtester;

static class WipeRecoveryTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-wipe-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh() => new(TestPaths.FindDataDir(), seed: 42, saveDirectory: SaveDir());

        void FinishWizard(GameShell shell, string name = "Acolyte Vale")
        {
            shell.StartNewCampaign();
            shell.SetCharGenName(name);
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

        void Choose(GameShell shell, string choiceId)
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

        // Walks an already-created campaign along the loud warehouse path
        // to the warehouse fight. Callers that need a member Dead before
        // the battle set that state after FinishWizard and before this.
        void WalkWarehousePath(GameShell shell)
        {
            Choose(shell, "depart_for_pier_nine");
            Choose(shell, "demand_escort");
            Choose(shell, "go_warehouse_loud");
            Choose(shell, "force_warehouse");
            Eq(ShellScreen.Battle, shell.Screen);
        }

        // Drives a fresh shell to the warehouse fight and forces a defeat,
        // the same way AuditFixTests does: every player combatant at 0
        // wounds and down, status refreshed, then LeaveBattle.
        void ForceDefeatAtWarehouse(GameShell shell)
        {
            FinishWizard(shell);
            WalkWarehousePath(shell);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            True(shell.CampaignState!.CaseState!.PendingEncounter is not null, "pending encounter cleared after defeat");
        }

        // Defeats the warehouse fight after configuring the player
        // combatants, so a test can set one fighter Dead (critical at
        // the cap) and another merely downed before leaving the battle.
        void DefeatWarehouseWith(GameShell shell, Action<List<LoopCombatant>> configure)
        {
            var units = shell.Encounter!.Combatants.Values
                .Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).ToList();
            True(units.Count >= 1, "need at least one fighter in the warehouse fight");
            configure(units);
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            True(shell.CampaignState!.CaseState!.PendingEncounter is not null, "pending encounter cleared after defeat");
        }

        Test("wipe recovery: hub patches a wiped retinue to exactly one wound and retry succeeds", () =>
        {
            var shell = Fresh();
            ForceDefeatAtWarehouse(shell);
            // LeaveBattle writes combat wounds back before any recovery.
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
                Eq(0, member.Snapshot.Wounds, $"{member.Name} wounds before hub");
            // Simulate critical damage taken in the fight; recovery must keep it.
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
                member.Snapshot.CriticalDamage = 2;
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
            {
                True(!member.Snapshot.Dead, $"{member.Name} should not be dead");
                Eq(1, member.Snapshot.Wounds, $"{member.Name} wounds after hub recovery");
                Eq(2, member.Snapshot.CriticalDamage, $"{member.Name} critical damage after hub recovery");
            }
            True(shell.EnterPendingEncounter(), shell.LastError);
            Eq(ShellScreen.Battle, shell.Screen);
        });

        Test("wipe recovery: hub leaves a standing retinue untouched while a fight is pending", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            Choose(shell, "depart_for_pier_nine");
            Choose(shell, "demand_escort");
            Choose(shell, "go_warehouse_loud");
            Choose(shell, "force_warehouse");
            Eq(ShellScreen.Battle, shell.Screen);
            var units = shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).ToList();
            True(units.Count >= 2, "need two fighters");
            units[0].Wounds = 5;
            units[0].CriticalDamage = 0;
            foreach (var unit in units.Skip(1))
            {
                unit.Wounds = 0;
                unit.Alive = false;
                unit.CriticalDamage = 3;
            }
            TacticalLoop.RetreatEncounter(shell.Encounter);
            shell.LeaveBattle();
            True(shell.CampaignState!.CaseState!.PendingEncounter is not null, "retreat should leave the encounter pending");
            var active = shell.Party!.Members.Where(m => m.Active).ToList();
            var before = active.Select(m => (m.Snapshot.Wounds, m.Snapshot.CriticalDamage)).ToList();
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            for (var i = 0; i < active.Count; i++)
            {
                Eq(before[i].Wounds, active[i].Snapshot.Wounds, $"{active[i].Name} wounds changed while a member stood");
                Eq(before[i].CriticalDamage, active[i].Snapshot.CriticalDamage, $"{active[i].Name} critical damage changed while a member stood");
            }
        });

        Test("wipe recovery: a mixed dead and downed wipe recovers only the downed", () =>
        {
            var shell = Fresh();
            ForceDefeatAtWarehouse(shell);
            var active = shell.Party!.Members.Where(m => m.Active).ToList();
            True(active.Count >= 2, "need at least two active members for the dead-member probe");
            var fallen = active[0];
            fallen.Snapshot.Wounds = 0;
            fallen.Snapshot.CriticalDamage = fallen.Snapshot.MaxCriticalDamage;
            True(fallen.Snapshot.Dead, "probe member should be dead");
            foreach (var member in active.Skip(1))
            {
                member.Snapshot.Wounds = 0;
                member.Snapshot.CriticalDamage = 2;
            }
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            True(fallen.Snapshot.Dead, "dead fighter should stay dead after a wipe");
            Eq(0, fallen.Snapshot.Wounds, "dead fighter wounds after hub recovery");
            Eq(fallen.Snapshot.MaxCriticalDamage, fallen.Snapshot.CriticalDamage, "dead fighter critical damage should not be capped down");
            foreach (var member in active.Skip(1))
            {
                True(!member.Snapshot.Dead, $"{member.Name} should recover from a wipe");
                Eq(1, member.Snapshot.Wounds, $"{member.Name} wounds after hub recovery");
                Eq(2, member.Snapshot.CriticalDamage, $"{member.Name} critical damage after hub recovery");
            }
        });

        Test("wipe recovery: a fighter who died in the wipe stays Dead while a downed fighter recovers", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            WalkWarehousePath(shell);
            DefeatWarehouseWith(shell, units =>
            {
                units[0].Wounds = 0;
                units[0].Alive = false;
                units[0].CriticalDamage = units[0].MaxCriticalDamage;
                units[0].Dead = true;
                foreach (var unit in units.Skip(1))
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                    unit.CriticalDamage = 4;
                }
            });
            var active = shell.Party!.Members.Where(m => m.Active).ToList();
            True(active.Count >= 2, "need at least two active members");
            var vale = active[0];
            var bren = shell.Party.MemberById(GameShell.CompanionBrenId)!;
            True(vale.Snapshot.Dead, "Vale should be Dead after WriteBattleWounds");
            Eq(0, vale.Snapshot.Wounds, "Vale wounds before hub");
            Eq(vale.Snapshot.MaxCriticalDamage, vale.Snapshot.CriticalDamage, "Vale critical damage before hub");
            Eq(0, bren.Snapshot.Wounds, "Bren wounds before hub");
            Eq(4, bren.Snapshot.CriticalDamage, "Bren critical damage before hub");
            var sparksBefore = vale.Snapshot.SparksMax;
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            True(vale.Snapshot.Dead, "Vale should stay Dead after wipe recovery");
            Eq(0, vale.Snapshot.Wounds, "Vale wounds after hub recovery");
            Eq(vale.Snapshot.MaxCriticalDamage, vale.Snapshot.CriticalDamage, "Vale critical damage should not be capped down");
            Eq(sparksBefore, vale.Snapshot.SparksMax, "wipe recovery must not burn a Lantern-Spark");
            True(!bren.Snapshot.Dead, "Bren should recover from the wipe");
            Eq(1, bren.Snapshot.Wounds, "Bren wounds after hub recovery");
            Eq(4, bren.Snapshot.CriticalDamage, "Bren critical damage after hub recovery");
            Eq(vale.Id, shell.PendingSparksMemberId, "an un-offered death should still get its Lantern-Spark choice");
            PlayerScreen.Render(shell, out var actions);
            True(ActionGuard.ApplyRequested(shell, actions, "Accept the death", new VesperInquest.TestSupport.FuzzReportData(), 1, 42), "playtester should be able to accept the death");
            True(vale.Snapshot.Dead, "accepting the death should leave Vale Dead");
        });

        Test("wipe recovery: a downed fighter recovers at one wound, critical capped at max-1, and damage-over-time cleared", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            WalkWarehousePath(shell);
            DefeatWarehouseWith(shell, units =>
            {
                foreach (var unit in units)
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                    unit.CriticalDamage = unit.MaxCriticalDamage - 1;
                    if (!unit.Conditions.Contains("bleeding")) unit.Conditions.Add("bleeding");
                    unit.ConditionRounds["bleeding"] = 2;
                    if (!unit.Conditions.Contains("stunned")) unit.Conditions.Add("stunned");
                    unit.ConditionRounds["stunned"] = 3;
                }
            });
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
            {
                True(!member.Snapshot.Dead, $"{member.Name} should not be dead");
                Eq(1, member.Snapshot.Wounds, $"{member.Name} wounds after hub recovery");
                Eq(member.Snapshot.MaxCriticalDamage - 1, member.Snapshot.CriticalDamage, $"{member.Name} critical damage should cap at max-1");
                True(!member.Snapshot.Conditions.ContainsKey("bleeding"), $"{member.Name} damage-over-time should be cleared");
                Eq(3, member.Snapshot.Conditions.GetValueOrDefault("stunned"), $"{member.Name} non-damaging stun should survive recovery");
            }
        });

        Test("wipe recovery: a fighter already Dead before the battle stays Dead", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var vale = shell.Party!.Members[0];
            vale.Snapshot.Wounds = 0;
            vale.Snapshot.CriticalDamage = vale.Snapshot.MaxCriticalDamage;
            True(vale.Snapshot.Dead, "Vale should be Dead before the battle");
            WalkWarehousePath(shell);
            // The Dead fighter sits the fight out; only the standing
            // fighter takes the grid and is downed.
            DefeatWarehouseWith(shell, units =>
            {
                foreach (var unit in units)
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                    unit.CriticalDamage = 4;
                }
            });
            var bren = shell.Party.MemberById(GameShell.CompanionBrenId)!;
            True(vale.Snapshot.Dead, "Vale should still be Dead before the hub");
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            True(vale.Snapshot.Dead, "Vale should stay Dead after a later wipe");
            Eq(0, vale.Snapshot.Wounds, "Vale wounds after hub recovery");
            Eq(vale.Snapshot.MaxCriticalDamage, vale.Snapshot.CriticalDamage, "Vale critical damage should not be capped down");
            True(!bren.Snapshot.Dead, "Bren should recover from the wipe");
            Eq(1, bren.Snapshot.Wounds, "Bren wounds after hub recovery");
        });

        Test("wipe recovery: save and load after the wipe keeps the Dead Dead", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            WalkWarehousePath(shell);
            DefeatWarehouseWith(shell, units =>
            {
                units[0].Wounds = 0;
                units[0].Alive = false;
                units[0].CriticalDamage = units[0].MaxCriticalDamage;
                units[0].Dead = true;
                foreach (var unit in units.Skip(1))
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                    unit.CriticalDamage = 4;
                }
            });
            True(shell.Party!.Members[0].Snapshot.Dead, "Vale should be Dead before saving");
            var valeMaxCritical = shell.Party!.Members[0].Snapshot.MaxCriticalDamage;
            True(shell.SaveGame("wipe-dead"), shell.LastError);
            True(shell.LoadGame("wipe-dead"), shell.LastError);
            True(shell.Party!.Members[0].Snapshot.Dead, "Vale should still be Dead after load");
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            True(shell.Party!.Members[0].Snapshot.Dead, "Vale should stay Dead after save, load, and recovery");
            Eq(0, shell.Party!.Members[0].Snapshot.Wounds, "Vale wounds after recovery");
            Eq(valeMaxCritical, shell.Party!.Members[0].Snapshot.CriticalDamage, "Vale critical damage after recovery");
            var bren = shell.Party.MemberById(GameShell.CompanionBrenId)!;
            True(!bren.Snapshot.Dead, "Bren should recover after save and load");
            Eq(1, bren.Snapshot.Wounds, "Bren wounds after recovery");
            True(shell.SaveGame("wipe-dead"), shell.LastError);
            True(shell.LoadGame("wipe-dead"), shell.LastError);
            shell.OpenHub();
            True(shell.Party!.Members[0].Snapshot.Dead, "Vale should stay Dead after saving and loading the recovered hub");
            Eq(0, shell.Party!.Members[0].Snapshot.Wounds, "Vale wounds after loading the recovered hub");
        });

        Test("wipe recovery: a declined Lantern-Spark death gets no second chance in a wipe", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var vale = shell.Party!.Members[0];
            vale.Snapshot.Wounds = 0;
            vale.Snapshot.CriticalDamage = vale.Snapshot.MaxCriticalDamage;
            shell.OfferSparksSurvival();
            Eq(vale.Id, shell.PendingSparksMemberId);
            True(shell.ResolveSparksChoice(false), shell.LastError);
            True(vale.Snapshot.Dead, "Vale should stay Dead after declining");
            WalkWarehousePath(shell);
            DefeatWarehouseWith(shell, units =>
            {
                foreach (var unit in units)
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                    unit.CriticalDamage = 4;
                }
            });
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            True(vale.Snapshot.Dead, "Vale should stay Dead after a wipe");
            True(string.IsNullOrEmpty(shell.PendingSparksMemberId), "a declined death should not be offered again");
            var bren = shell.Party.MemberById(GameShell.CompanionBrenId)!;
            True(!bren.Snapshot.Dead, "Bren should recover from the wipe");
            Eq(1, bren.Snapshot.Wounds, "Bren wounds after hub recovery");
        });

        Test("wipe recovery: a Dead fighter with no Lantern-Sparks stays Dead and gets no offer", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var vale = shell.Party!.Members[0];
            vale.Snapshot.SparksMax = 0;
            vale.Snapshot.SparksCurrent = 0;
            vale.Snapshot.Wounds = 0;
            vale.Snapshot.CriticalDamage = vale.Snapshot.MaxCriticalDamage;
            True(vale.Snapshot.Dead, "Vale should be Dead before the battle");
            WalkWarehousePath(shell);
            DefeatWarehouseWith(shell, units =>
            {
                foreach (var unit in units)
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                    unit.CriticalDamage = 4;
                }
            });
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            True(vale.Snapshot.Dead, "Vale should stay Dead after a wipe");
            Eq(0, vale.Snapshot.Wounds, "Vale wounds after hub recovery");
            True(string.IsNullOrEmpty(shell.PendingSparksMemberId), "a fighter with no Lantern-Sparks should get no offer");
            var bren = shell.Party.MemberById(GameShell.CompanionBrenId)!;
            True(!bren.Snapshot.Dead, "Bren should recover from the wipe");
            Eq(1, bren.Snapshot.Wounds, "Bren wounds after hub recovery");
        });

        Test("wipe recovery: hub does not heal when no encounter is pending", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.CampaignState!.CaseState!.PendingEncounter is null, "probe should start with no pending encounter");
            foreach (var member in shell.Party!.Members)
            {
                member.Snapshot.Wounds = 0;
                member.Snapshot.CriticalDamage = 4;
            }
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            foreach (var member in shell.Party!.Members)
            {
                Eq(0, member.Snapshot.Wounds, $"{member.Name} healed with no pending encounter");
                Eq(4, member.Snapshot.CriticalDamage, $"{member.Name} critical damage changed with no pending encounter");
            }
        });

        Test("Bren duty toggle between cases keeps the hub screen", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            // Walk the first case to its debrief, then settle into downtime:
            // the between-cases state where Bren's duty can be changed from
            // the Safe House.
            Choose(shell, "depart_for_pier_nine");
            Choose(shell, "take_quiet_brief");
            Choose(shell, "search_pilings");
            Choose(shell, "follow_ash_stain");
            Choose(shell, "decode_ash_ledger");
            Choose(shell, "tally_to_warehouse");
            Choose(shell, "force_warehouse");
            Choose(shell, "take_brand_after_fight");
            Choose(shell, "warehouse_to_shrine");
            Choose(shell, "ambush_choir");
            Choose(shell, "shrine_fight_to_confrontation");
            foreach (var member in shell.Party!.Members)
            {
                member.Snapshot.Wounds = Math.Max(1, member.Snapshot.MaxWounds);
                member.Snapshot.CriticalDamage = 0;
            }
            Choose(shell, "loud_purge");
            if (shell.Screen == ShellScreen.Battle)
            {
                foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                }
                Eq("victory", TacticalLoop.RefreshStatus(shell.Encounter));
                shell.LeaveBattle();
            }
            True(shell.ChooseCase("continue_from_ending"), shell.LastError);
            Eq(ShellScreen.Hub, shell.Screen);
            Eq("downtime", shell.CampaignState!.Phase);
            var brenActiveBefore = shell.Party!.MemberById(GameShell.CompanionBrenId)!.Active;
            True(shell.ToggleBrenAccompanying(), shell.LastError);
            Eq("", shell.LastError);
            Eq(ShellScreen.Hub, shell.Screen);
            Eq(!brenActiveBefore, shell.Party!.MemberById(GameShell.CompanionBrenId)!.Active);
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
