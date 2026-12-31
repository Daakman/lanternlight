using VesperInquest.Core;

static class TransitionGuardTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        ShellTransitionContext TitleCtx() => new(false, null, false, false, false, false, false);
        ShellTransitionContext CaseCtx() => new(true, "case", true, false, true, false, false);
        ShellTransitionContext DowntimeCtx() => new(true, "downtime", false, false, true, false, false);
        ShellTransitionContext BattleCtx() => new(true, "case", true, false, true, true, true);
        ShellTransitionContext DefeatCtx() => new(true, "case", true, false, true, false, true);
        ShellTransitionContext EpilogueCtx() => new(true, "complete", false, true, true, false, false);

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-transition-" + Guid.NewGuid().ToString("N"));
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

        Test("transition guard: valid screens are allowed", () =>
        {
            True(ShellTransitions.CanEnter(ShellScreen.Title, TitleCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.Load, TitleCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.CharGen, TitleCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.Case, CaseCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.Hub, CaseCtx()), "Safe House is legal mid-case");
            True(ShellTransitions.CanEnter(ShellScreen.Hub, DowntimeCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.Battle, BattleCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.Epilogue, EpilogueCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.Save, CaseCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.Loadout, CaseCtx()));
            True(ShellTransitions.CanEnter(ShellScreen.SpendXp, DowntimeCtx()));
            True(ShellTransitions.CanResolveDowntime("downtime"));
            True(ShellTransitions.CanRetryAfterDefeat(DefeatCtx()));
            Eq(ShellScreen.Case, ShellTransitions.ScreenForCampaign(CaseCtx()));
            Eq(ShellScreen.Hub, ShellTransitions.ScreenForCampaign(DowntimeCtx()));
            Eq(ShellScreen.Battle, ShellTransitions.ScreenForCampaign(BattleCtx()));
            Eq(ShellScreen.Epilogue, ShellTransitions.ScreenForCampaign(EpilogueCtx()));
            Eq(ShellScreen.Case, ShellTransitions.ScreenForCampaign(DefeatCtx()), "pending encounter stays on the case until retry");
        });

        Test("transition guard: invalid screens are rejected with a clear reason", () =>
        {
            Eq("no active case", ShellTransitions.RejectReason(ShellScreen.Case, DowntimeCtx()));
            Eq("no active case", ShellTransitions.RejectReason(ShellScreen.Case, new(true, "case", false, false, true, false, false)));
            Eq("no campaign", ShellTransitions.RejectReason(ShellScreen.Case, TitleCtx()));
            Eq("no campaign", ShellTransitions.RejectReason(ShellScreen.Hub, TitleCtx()));
            Eq("no encounter", ShellTransitions.RejectReason(ShellScreen.Battle, CaseCtx()));
            Eq("campaign is not complete", ShellTransitions.RejectReason(ShellScreen.Epilogue, CaseCtx()));
            Eq("nothing to save", ShellTransitions.RejectReason(ShellScreen.Save, TitleCtx()));
            Eq("no retinue", ShellTransitions.RejectReason(ShellScreen.Loadout, TitleCtx()));
            Eq("no campaign", ShellTransitions.RejectReason(ShellScreen.SpendXp, TitleCtx()));
            Eq("character creation requires no active campaign", ShellTransitions.RejectReason(ShellScreen.CharGen, CaseCtx()));
            True(!ShellTransitions.CanResolveDowntime("case"), "downtime cannot resolve mid-case");
            True(!ShellTransitions.CanRetryAfterDefeat(CaseCtx()), "retry needs a pending encounter");
            Throws(() => ShellTransitions.Require(ShellScreen.Case, DowntimeCtx()));
        });

        Test("transition guard: campaign walk uses only legal screens", () =>
        {
            var shell = Fresh();
            Eq(ShellScreen.Title, shell.Screen);
            shell.StartNewCampaign();
            Eq(ShellScreen.CharGen, shell.Screen);
            FinishWizard(shell);
            Eq(ShellScreen.Case, shell.Screen);
            True(shell.CampaignState!.CaseState is not null);
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            shell.LeaveSafehouse();
            Eq(ShellScreen.Case, shell.Screen);
            shell.OpenSave();
            Eq(ShellScreen.Save, shell.Screen);
            shell.CloseSave();
            Eq(ShellScreen.Case, shell.Screen);
            shell.OpenLoadout();
            Eq(ShellScreen.Loadout, shell.Screen);
            shell.CloseLoadout();
            Eq(ShellScreen.Case, shell.Screen);
        });

        Test("transition guard: Bren duty between cases stays on the Safe House", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            // The between-cases Bren bug set Screen to Case with no active case.
            // Drive to downtime the same way WipeRecoveryTests does.
            void Choose(string choiceId)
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
            Choose("take_quiet_brief");
            Choose("search_pilings");
            Choose("follow_ash_stain");
            Choose("decode_ash_ledger");
            Choose("tally_to_warehouse");
            Choose("force_warehouse");
            Choose("take_brand_after_fight");
            Choose("warehouse_to_shrine");
            Choose("ambush_choir");
            Choose("shrine_fight_to_confrontation");
            foreach (var member in shell.Party!.Members)
            {
                member.Snapshot.Wounds = Math.Max(1, member.Snapshot.MaxWounds);
                member.Snapshot.CriticalDamage = 0;
            }
            Choose("loud_purge");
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
            True(shell.CampaignState.CaseState is null, "downtime must clear the active case");
            True(!ShellTransitions.CanEnter(ShellScreen.Case, shell.TransitionContext()), "Case is illegal between cases");
            True(shell.ToggleBrenAccompanying(), shell.LastError);
            Eq("", shell.LastError);
            Eq(ShellScreen.Hub, shell.Screen);
        });

        Test("transition guard: downtime cannot resolve mid-case and wipe retry stays possible", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(!shell.ResolveDowntime());
            Eq("the retinue is not in downtime", shell.LastError);
            Eq(ShellScreen.Case, shell.Screen);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            True(shell.ChooseCase("demand_escort"), shell.LastError);
            True(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            Eq(ShellScreen.Battle, shell.Screen);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            Eq(ShellScreen.Case, shell.Screen);
            True(shell.CampaignState!.CaseState!.PendingEncounter is not null);
            True(!shell.ResolveDowntime(), "downtime still cannot resolve while the case is open");
            True(ShellTransitions.CanRetryAfterDefeat(shell.TransitionContext()));
            shell.OpenHub();
            Eq(ShellScreen.Hub, shell.Screen);
            foreach (var member in shell.Party!.Members.Where(m => m.Active && !m.Snapshot.Dead))
                Eq(1, member.Snapshot.Wounds, $"{member.Name} patched for retry");
            True(shell.EnterPendingEncounter(), shell.LastError);
            Eq(ShellScreen.Battle, shell.Screen);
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

    static void Throws(Action body)
    {
        try { body(); }
        catch (ShellRuleException) { return; }
        throw new InvalidOperationException("expected ShellRuleException");
    }
}
