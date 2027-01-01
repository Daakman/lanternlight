using VesperInquest.Core;

static class UiActionGuardTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-ui-guard-" + Guid.NewGuid().ToString("N"));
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
            True(shell.FinishCharGen(), shell.LastError);
            True(shell.ChooseCase("take_bren_along"), shell.LastError);
        }

        GameShell SkirmishShell()
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            shell.StepAiUntilPlayer();
            True(shell.Battle().PlayerTurn, shell.LastError);
            return shell;
        }

        LoopCombatant Current(GameShell shell) => TacticalLoop.CurrentCombatant(shell.Encounter!)!;

        void PlaceFoeAt(GameShell shell, int x, int y)
        {
            var foe = shell.Encounter!.Combatants.Values.First(c => !TacticalLoop.IsPlayerFaction(c.Faction));
            foe.X = x;
            foe.Y = y;
            var unit = shell.Encounter.Board.GetUnit(foe.Id);
            unit.X = x;
            unit.Y = y;
        }

        ShellOption Kit(GameShell shell, string memberId)
        {
            shell.OpenLoadout(memberId);
            return shell.Loadout().Consumables.First(c => c.Id == "field_apothecary_kit");
        }

        Test("loadout disables a healing kit at full wounds and enables it when injured", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Wounds = lead.Snapshot.MaxWounds;
            True(!Kit(shell, lead.Id).Enabled, "kit offered at full wounds");
            lead.Snapshot.Wounds = Math.Max(1, lead.Snapshot.MaxWounds - 2);
            True(Kit(shell, lead.Id).Enabled, "kit withheld from an injured member");
        });

        Test("loadout keeps a healing kit enabled at full wounds when it clears a held condition", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Wounds = lead.Snapshot.MaxWounds;
            lead.Snapshot.Conditions["bleeding"] = 1;
            True(Kit(shell, lead.Id).Enabled, "kit withheld although it would stop the bleeding");
            lead.Snapshot.Conditions.Remove("bleeding");
            True(!Kit(shell, lead.Id).Enabled, "kit offered at full wounds with nothing to clear");
        });

        Test("loadout disables a healing kit for a dead member but keeps a non-healing consumable enabled", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.CriticalDamage = lead.Snapshot.MaxCriticalDamage;
            lead.Snapshot.Wounds = 0;
            True(!Kit(shell, lead.Id).Enabled, "healing kit offered to a dead member");
            if (!lead.Snapshot.Inventory.Contains("vigil_draught") && !lead.Snapshot.Gear.Contains("vigil_draught"))
                lead.Snapshot.Inventory.Add("vigil_draught");
            lead.Snapshot.ConsumableUses["vigil_draught"] = 1;
            shell.OpenLoadout(lead.Id);
            var draught = shell.Loadout().Consumables.First(c => c.Id == "vigil_draught");
            True(draught.Enabled, "non-healing consumable withheld from a dead member");
        });

        Test("battle actions disable attack and bursts when no hostile is in range", () =>
        {
            var shell = SkirmishShell();
            var actor = Current(shell);
            actor.WeaponRange = 1;
            actor.WeaponRofSemi = 3;
            actor.WeaponRofFull = 6;
            actor.WeaponClip = 8;
            actor.Ammo = 8;
            actor.WeaponSpent = false;
            actor.Jammed = false;
            PlaceFoeAt(shell, 16, 1);
            True(shell.AttackableEnemyIds().Count == 0);
            var battle = shell.Battle();
            foreach (var id in new[] { "attack", "semi_burst", "full_burst" })
            {
                var action = battle.Actions.First(a => a.Id == id);
                True(!action.Enabled, $"{id} stayed enabled out of range");
                Eq("no hostile is in range", action.Reason);
            }
            True(!shell.Attack());
            Eq("No hostile is in range.", shell.LastError);
            True(!shell.SemiBurst());
            Eq("No hostile is in range.", shell.LastError);
            True(!shell.FullBurst());
            Eq("No hostile is in range.", shell.LastError);
        });

        Test("battle actions enable attack and bursts when a hostile is in range", () =>
        {
            var shell = SkirmishShell();
            var actor = Current(shell);
            actor.WeaponRange = 24;
            actor.WeaponRofSemi = 3;
            actor.WeaponRofFull = 6;
            actor.WeaponClip = 8;
            actor.Ammo = 8;
            actor.WeaponSpent = false;
            actor.Jammed = false;
            var board = shell.Encounter!.Board;
            var foeX = actor.X + 2 <= board.Width - 1 ? actor.X + 2 : actor.X - 2;
            PlaceFoeAt(shell, foeX, actor.Y);
            True(shell.AttackableEnemyIds().Count > 0);
            var battle = shell.Battle();
            foreach (var id in new[] { "attack", "semi_burst", "full_burst" })
                True(battle.Actions.First(a => a.Id == id).Enabled, $"{id} disabled with a hostile in range");
        });

        Test("battle actions show Volley and Sweep labels with no numeric odds", () =>
        {
            var shell = SkirmishShell();
            var battle = shell.Battle();
            Eq("Volley [Half]", battle.Actions.First(a => a.Id == "semi_burst").Label);
            Eq("Sweep [Full]", battle.Actions.First(a => a.Id == "full_burst").Label);
            True(battle.Actions.All(a => !a.Label.Contains("Semi-Auto") && !a.Label.Contains("Full-Auto")), "old burst label leaked");
            True(battle.CombatHelp.Contains("Volley") && battle.CombatHelp.Contains("Sweep"), "combat help missing Volley/Sweep");
            foreach (var action in battle.Actions)
                True(!action.Label.Contains('+') && !action.Label.Contains('%'), $"numeric odds in player label: {action.Label}");
        });

        Test("battle actions disable bursts when the only hostile is adjacent", () =>
        {
            var shell = SkirmishShell();
            var actor = Current(shell);
            actor.WeaponRange = 24;
            actor.WeaponRofSemi = 3;
            actor.WeaponRofFull = 6;
            actor.WeaponClip = 8;
            actor.Ammo = 8;
            actor.WeaponSpent = false;
            actor.Jammed = false;
            var board = shell.Encounter!.Board;
            var foeX = actor.X < board.Width - 1 ? actor.X + 1 : actor.X - 1;
            PlaceFoeAt(shell, foeX, actor.Y);
            var battle = shell.Battle();
            True(battle.Actions.First(a => a.Id == "attack").Enabled, "attack disabled against an adjacent hostile");
            foreach (var id in new[] { "semi_burst", "full_burst" })
            {
                var action = battle.Actions.First(a => a.Id == id);
                True(!action.Enabled, $"{id} stayed enabled against an adjacent hostile");
                Eq("no hostile is in range", action.Reason);
            }
        });

        Test("a prone unit offers no reachable move tiles and its move actions are disabled", () =>
        {
            var shell = SkirmishShell();
            var actor = Current(shell);
            if (!actor.Conditions.Contains("prone")) actor.Conditions.Add("prone");
            True(!TacticalLoop.CanMove(actor, TacticalLoop.LoadTurnOrder()));
            Eq(0, shell.ReachableMoveTiles().Count);
            var battle = shell.Battle();
            foreach (var id in new[] { "half_move", "full_move", "disengage" })
            {
                var action = battle.Actions.First(a => a.Id == id);
                True(!action.Enabled, $"{id} stayed enabled for a prone unit");
                Eq("cannot move", action.Reason);
            }
            True(!shell.TryMoveTo(actor.X + 1, actor.Y));
            True(!shell.LastError.Contains("cannot move", StringComparison.OrdinalIgnoreCase),
                "TryMoveTo reported a UI error for an immobilized unit: " + shell.LastError);
        });

        Test("aiming leaves a half action and the unit can still move", () =>
        {
            var shell = SkirmishShell();
            var actor = Current(shell);
            foreach (var condition in new[] { "prone", "pinned", "stunned", "downed", "unconscious" })
                actor.Conditions.Remove(condition);
            True(actor.HalfActionsLeft >= 1);
            True(shell.Aim(), shell.LastError);
            Eq(1, Current(shell).HalfActionsLeft);
            True(shell.ReachableMoveTiles().Count > 0, "no move tiles offered after Aim");
            True(shell.Battle().Actions.First(a => a.Id == "half_move").Enabled,
                "Half Move disabled after Aim with a half action left");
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
