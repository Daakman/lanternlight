using VesperInquest.Core;
using static SessionHarness;

/// <summary>Wipe recovery Hub gate, Dead stay Dead, Lantern-Spark survival offers.</summary>
static class SessionWipeSparksTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Session-INV-19 preserved bug B14, fix later: leave-battle Case return does not recover a wipe", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            WalkWarehouseLoud(shell);
            DefeatActiveEncounter(shell);
            Pin(ShellScreen.Case, shell.Screen);
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
            {
                Pin(0, member.Snapshot.Wounds, member.Name);
                Hold(!member.Snapshot.Dead, member.Name);
            }
            Hold(shell.CampaignState!.CaseState!.PendingEncounter is not null);
            Pin<string?>(null, shell.PendingSparksMemberId);
        });

        Test("Session-INV-16 INV-18 OpenHub recovers downed fighters to 1 wound", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            WalkWarehouseLoud(shell);
            DefeatActiveEncounter(shell);
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
                member.Snapshot.CriticalDamage = 2;
            shell.OpenHub();
            Pin(ShellScreen.Hub, shell.Screen);
            Pin("The fallen are patched up enough to stand.", shell.LastMessage);
            foreach (var member in shell.Party.Members.Where(m => m.Active))
            {
                Hold(!member.Snapshot.Dead, member.Name);
                Pin(1, member.Snapshot.Wounds, member.Name);
                Pin(2, member.Snapshot.CriticalDamage, member.Name);
            }
            Pin<string?>(null, shell.PendingSparksMemberId);
        });

        Test("Session-INV-18 critical damage caps at MaxCriticalDamage-1 and bleeding clears, stun stays", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            WalkWarehouseLoud(shell);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
                unit.CriticalDamage = unit.MaxCriticalDamage - 1;
                if (!unit.Conditions.Contains("bleeding")) unit.Conditions.Add("bleeding");
                unit.ConditionRounds["bleeding"] = 2;
                if (!unit.Conditions.Contains("stunned")) unit.Conditions.Add("stunned");
                unit.ConditionRounds["stunned"] = 3;
            }
            Pin("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            shell.OpenHub();
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
            {
                Hold(!member.Snapshot.Dead, member.Name);
                Pin(1, member.Snapshot.Wounds, member.Name);
                Pin(member.Snapshot.MaxCriticalDamage - 1, member.Snapshot.CriticalDamage, member.Name);
                Hold(!member.Snapshot.Conditions.ContainsKey("bleeding"), member.Name);
                Pin(3, member.Snapshot.Conditions.GetValueOrDefault("stunned"), member.Name);
            }
        });

        Test("Session-INV-17 preserved bug B18, fix later: preserved bug B28, fix later: Dead stay Dead and recovery never burns a Spark", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            WalkWarehouseLoud(shell);
            var units = shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).ToList();
            Hold(units.Count >= 2);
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
            Pin("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            var vale = shell.Party!.Members[0];
            var bren = shell.Party.MemberById(GameShell.CompanionBrenId)!;
            Hold(vale.Snapshot.Dead);
            Pin(0, vale.Snapshot.Wounds);
            var sparksMax = vale.Snapshot.SparksMax;
            var sparksCurrent = vale.Snapshot.SparksCurrent;
            shell.OpenHub();
            Hold(vale.Snapshot.Dead);
            Pin(0, vale.Snapshot.Wounds);
            Pin(vale.Snapshot.MaxCriticalDamage, vale.Snapshot.CriticalDamage);
            Pin(sparksMax, vale.Snapshot.SparksMax);
            Pin(sparksCurrent, vale.Snapshot.SparksCurrent);
            Hold(!bren.Snapshot.Dead);
            Pin(1, bren.Snapshot.Wounds);
            Pin(4, bren.Snapshot.CriticalDamage);
            Pin(vale.Id, shell.PendingSparksMemberId);
        });

        Test("Session-INV-16 hub skirmish wipe recovers on LeaveBattle because the return screen is Hub", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            shell.OpenHub();
            shell.StartHubSkirmish();
            Pin(ShellScreen.Battle, shell.Screen);
            DefeatActiveEncounter(shell);
            Pin(ShellScreen.Hub, shell.Screen);
            Pin("The fallen are patched up enough to stand.", shell.LastMessage);
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
            {
                Hold(!member.Snapshot.Dead, member.Name);
                Pin(1, member.Snapshot.Wounds, member.Name);
            }
        });

        Test("Session-INV-20 sparks offer order, decline memory, and empty resolve Fail", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            var vale = shell.Party!.Members[0];
            var bren = shell.Party.MemberById(GameShell.CompanionBrenId)!;
            vale.Snapshot.Wounds = 0;
            vale.Snapshot.CriticalDamage = vale.Snapshot.MaxCriticalDamage;
            bren.Snapshot.Wounds = 0;
            bren.Snapshot.CriticalDamage = bren.Snapshot.MaxCriticalDamage;
            Hold(vale.Snapshot.Dead);
            Hold(bren.Snapshot.Dead);
            Hold(vale.Snapshot.SparksMax > 0);
            shell.OfferSparksSurvival();
            Pin(vale.Id, shell.PendingSparksMemberId);
            Hold(shell.ResolveSparksChoice(false), shell.LastError);
            Pin("Acolyte Vale does not burn a Lantern-Spark.", shell.LastMessage);
            Hold(vale.Snapshot.Dead);
            Pin(bren.Id, shell.PendingSparksMemberId);
            Hold(shell.ResolveSparksChoice(false), shell.LastError);
            Pin("Acolyte Bren does not burn a Lantern-Spark.", shell.LastMessage);
            Pin<string?>(null, shell.PendingSparksMemberId);
            Hold(!shell.ResolveSparksChoice(false));
            Pin("no Lantern-Spark choice is waiting", shell.LastError);
            shell.OfferSparksSurvival();
            Pin<string?>(null, shell.PendingSparksMemberId);
        });

        Test("Session-INV-20 accept burns a Spark, restores 1 wound, and offers the next Dead member", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            var vale = shell.Party!.Members[0];
            var max = vale.Snapshot.SparksMax;
            Hold(max >= 1);
            vale.Snapshot.Wounds = 0;
            vale.Snapshot.CriticalDamage = vale.Snapshot.MaxCriticalDamage;
            shell.OfferSparksSurvival();
            Pin(vale.Id, shell.PendingSparksMemberId);
            Hold(shell.ResolveSparksChoice(true), shell.LastError);
            Pin("Acolyte Vale burns a Lantern-Spark and stays among the living.", shell.LastMessage);
            Hold(!vale.Snapshot.Dead);
            Pin(1, vale.Snapshot.Wounds);
            Pin(max - 1, vale.Snapshot.SparksMax);
            Pin<string?>(null, shell.PendingSparksMemberId);
        });

        Test("Session-INV-20 SparksMax 0 Dead member is skipped", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            var vale = shell.Party!.Members[0];
            vale.Snapshot.SparksMax = 0;
            vale.Snapshot.SparksCurrent = 0;
            vale.Snapshot.Wounds = 0;
            vale.Snapshot.CriticalDamage = vale.Snapshot.MaxCriticalDamage;
            shell.OfferSparksSurvival();
            Pin<string?>(null, shell.PendingSparksMemberId);
            Hold(vale.Snapshot.Dead);
        });

        Test("Session-INV-20 OfferSparksSurvival clears the pending id while wipe recovery is still pending", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            WalkWarehouseLoud(shell);
            DefeatActiveEncounter(shell);
            Pin(ShellScreen.Case, shell.Screen);
            shell.OfferSparksSurvival();
            Pin<string?>(null, shell.PendingSparksMemberId);
            foreach (var member in shell.Party!.Members.Where(m => m.Active))
                Pin(0, member.Snapshot.Wounds, member.Name);
        });

        Test("Session-INV-16 OpenHub with no wipe leaves wounds unchanged", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            foreach (var member in shell.Party!.Members)
            {
                member.Snapshot.Wounds = 0;
                member.Snapshot.CriticalDamage = 4;
            }
            shell.OpenHub();
            foreach (var member in shell.Party.Members)
            {
                Pin(0, member.Snapshot.Wounds, member.Name);
                Pin(4, member.Snapshot.CriticalDamage, member.Name);
            }
            Hold(shell.LastMessage != "The fallen are patched up enough to stand.");
        });

        Test("Session-INV-07 BurnSparks refuses a living unwounded member", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            Hold(!shell.BurnSparks(shell.Party!.Members[0].Id));
            Pin("a Lantern-Spark can be burned only to survive death", shell.LastError);
            Pin(shell.LastError, shell.LastMessage);
        });

        return tests;
    }
}
