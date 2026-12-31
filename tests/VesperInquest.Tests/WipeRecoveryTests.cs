using VesperInquest.Core;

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

        // Drives a fresh shell to the warehouse fight and forces a defeat,
        // the same way AuditFixTests does: every player combatant at 0
        // wounds and down, status refreshed, then LeaveBattle.
        void ForceDefeatAtWarehouse(GameShell shell)
        {
            FinishWizard(shell);
            Choose(shell, "depart_for_pier_nine");
            Choose(shell, "demand_escort");
            Choose(shell, "go_warehouse_loud");
            Choose(shell, "force_warehouse");
            Eq(ShellScreen.Battle, shell.Screen);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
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

        Test("wipe recovery: a mixed dead and downed wipe recovers every member", () =>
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
            True(!fallen.Snapshot.Dead, "dead fighter should recover from a wipe");
            Eq(1, fallen.Snapshot.Wounds, "dead fighter wounds after hub recovery");
            Eq(fallen.Snapshot.MaxCriticalDamage - 1, fallen.Snapshot.CriticalDamage, "dead fighter critical damage should cap at max-1");
            foreach (var member in active.Skip(1))
            {
                True(!member.Snapshot.Dead, $"{member.Name} should recover from a wipe");
                Eq(1, member.Snapshot.Wounds, $"{member.Name} wounds after hub recovery");
                Eq(2, member.Snapshot.CriticalDamage, $"{member.Name} critical damage after hub recovery");
            }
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
