using System.Text.Json;
using VesperInquest.Core;

static class CombatAuditFixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        TurnOrderCatalog Catalog() => TacticalLoop.LoadTurnOrder();
        JsonElement Maps() => TacticalGrid.LoadTacticalMaps();

        string SaveDir() => Path.Combine(Path.GetTempPath(), "vesperinquest-combat-audit-" + Guid.NewGuid().ToString("N"));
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

        LoopCombatant Fighter(string id, string faction, int x, int y, int range = 1, int agility = 40, string role = "bruiser") => new()
        {
            Id = id,
            Faction = faction,
            Agility = agility,
            Melee = 40,
            Marksmanship = 40,
            Tgh = 35,
            Wp = 40,
            Wounds = 12,
            WoundsMax = 12,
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

        TacticalEncounterState Start(List<LoopCombatant> roster, int seed = 7) =>
            TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, seed, Catalog(), Maps());

        void AdvanceTo(TacticalEncounterState state, string unitId)
        {
            var guard = 0;
            while (state.Status == "active" && TacticalLoop.CurrentCombatant(state)!.Id != unitId && guard++ < 16)
            {
                var current = TacticalLoop.CurrentCombatant(state)!;
                if (current.Faction == "lanternate")
                    TacticalLoop.ExecuteAction(state, "end_turn", Catalog(), Maps());
                else
                    TacticalLoop.RunAiTurn(state, Catalog(), Maps());
            }
            Eq(unitId, TacticalLoop.CurrentCombatant(state)!.Id);
        }

        void SnapshotUnchanged(TacticalEncounterState state, string actorId, int halves, int ammo, uint rng, int log, bool foeReaction)
        {
            Eq(halves, state.Combatants[actorId].HalfActionsLeft);
            Eq(ammo, state.Combatants[actorId].Ammo);
            Eq(rng, state.RngState);
            Eq(log, state.CombatLog.Count);
            True(state.PendingReaction is null);
            var foe = state.Combatants.Values.First(c => c.Faction != state.Combatants[actorId].Faction);
            Eq(foeReaction, foe.ReactionAvailable);
        }

        Test("C1 rejected actions spend nothing and leave log, ammo, RNG, and reactions unchanged", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var state = Start(
            [
                Fighter("acolyte_a", "lanternate", 3, 10, range: 24),
                Fighter("knife_a", "opposition", 8, 1, range: 1),
            ]);
            AdvanceTo(state, "acolyte_a");
            var actor = state.Combatants["acolyte_a"];
            var halves = actor.HalfActionsLeft;
            var ammo = actor.Ammo;
            var rng = state.RngState;
            var log = state.CombatLog.Count;
            var foeReaction = state.Combatants["knife_a"].ReactionAvailable;

            void Reject(Action body, string code)
            {
                ThrowsCode(body, code);
                SnapshotUnchanged(state, "acolyte_a", halves, ammo, rng, log, foeReaction);
            }

            Reject(() => TacticalLoop.ExecuteAction(state, "half_move", catalog, maps), "missing_destination");
            Reject(() => TacticalLoop.ExecuteAction(state, "half_move", catalog, maps, destX: -1, destY: 10), "out_of_bounds");
            Reject(() => TacticalLoop.ExecuteAction(state, "half_move", catalog, maps, destX: 0, destY: 10), "blocked");
            Reject(() => TacticalLoop.ExecuteAction(state, "half_move", catalog, maps, destX: 3, destY: 10), "same_tile");
            Reject(() => TacticalLoop.ExecuteAction(state, "disengage", catalog, maps, destX: 3, destY: 9), "not_engaged");
            Reject(() => TacticalLoop.ExecuteAction(state, "standard_attack", catalog, maps), "missing_target");
            Reject(() => TacticalLoop.ExecuteAction(state, "standard_attack", catalog, maps, targetId: "nobody"), "unknown_unit");
            Reject(() => TacticalLoop.ExecuteAction(state, "clear_jam", catalog, maps), "not_jammed");
            Reject(() => TacticalLoop.ExecuteAction(state, "use_power", catalog, maps), "missing_target");
            Reject(() => TacticalLoop.ExecuteAction(state, "semi_burst", catalog, maps, targetId: "nobody"), "unknown_unit");
            Reject(() => TacticalLoop.ExecuteAction(state, "full_burst", catalog, maps, targetId: "nobody"), "unknown_unit");
            Reject(() => TacticalLoop.ExecuteAction(state, "charge", catalog, maps, targetId: "knife_a"), "missing_destination");
        });

        Test("C1b a failed move does not trigger opportunity attacks", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var state = Start(
            [
                Fighter("acolyte_a", "lanternate", 5, 5, range: 1, agility: 30),
                Fighter("knife_a", "opposition", 5, 6, range: 1),
            ]);
            AdvanceTo(state, "acolyte_a");
            var halves = state.Combatants["acolyte_a"].HalfActionsLeft;
            var rng = state.RngState;
            var log = state.CombatLog.Count;
            True(state.Combatants["knife_a"].ReactionAvailable);
            ThrowsCode(() => TacticalLoop.ExecuteAction(state, "half_move", catalog, maps, destX: 0, destY: 5), "blocked");
            Eq(halves, state.Combatants["acolyte_a"].HalfActionsLeft);
            Eq(rng, state.RngState);
            Eq(log, state.CombatLog.Count);
            True(state.Combatants["knife_a"].ReactionAvailable);
            ThrowsCode(() => TacticalLoop.ExecuteAction(state, "half_move", catalog, maps, destX: 5, destY: 1), "insufficient_mp");
            Eq(halves, state.Combatants["acolyte_a"].HalfActionsLeft);
            True(state.Combatants["knife_a"].ReactionAvailable);
            Eq(5, state.Combatants["acolyte_a"].X);
            Eq(5, state.Combatants["acolyte_a"].Y);
        });

        Test("H1 pending tile attacks cannot hit an ally and ResolveAttack rejects friendly fire", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var state = Start(
            [
                Fighter("acolyte_a", "lanternate", 3, 10, range: 24),
                Fighter("acolyte_b", "lanternate", 5, 10, range: 24),
                Fighter("knife_a", "opposition", 8, 1, range: 1),
            ]);
            AdvanceTo(state, "acolyte_a");
            var rng = new TurnOrderRng(state.RngState, catalog);
            ThrowsCode(() => TacticalLoop.ResolveAttack(state, "acolyte_a", "acolyte_b", rng, catalog, maps, melee: false, reaction: ""), "friendly_fire");
            Eq(12, state.Combatants["acolyte_b"].Wounds);
            ThrowsCode(() => TacticalLoop.ExecuteAction(state, "use_power", catalog, maps, targetId: "acolyte_b"), "friendly_fire");
            Eq(state.Combatants["acolyte_a"].HalfActionsLeft, 2);

            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            shell.StepAiUntilPlayer();
            var battle = shell.Battle();
            True(battle.PlayerTurn, shell.LastError);
            var ally = shell.Encounter!.Combatants.Values.First(c =>
                TacticalLoop.IsPlayerFaction(c.Faction) && c.Id != battle.CurrentUnitId);
            var allyUnit = shell.Encounter.Board.GetUnit(ally.Id);
            var wounds = ally.Wounds;
            var halves = TacticalLoop.CurrentCombatant(shell.Encounter)!.HalfActionsLeft;
            shell.BeginPendingAction("attack");
            True(!shell.ClickTile(allyUnit.X, allyUnit.Y));
            Eq("that target is not available", shell.LastError);
            Eq(wounds, ally.Wounds);
            Eq(halves, TacticalLoop.CurrentCombatant(shell.Encounter)!.HalfActionsLeft);
        });

        Test("M5 Attack reports when no hostile is in range", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            shell.StepAiUntilPlayer();
            True(shell.Battle().PlayerTurn, shell.LastError);
            foreach (var foe in shell.Encounter!.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                var unit = shell.Encounter.Board.GetUnit(foe.Id);
                unit.X = 16;
                unit.Y = 1;
                foe.X = 16;
                foe.Y = 1;
            }
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter)!;
            actor.WeaponRange = 1;
            True(shell.AttackableEnemyIds().Count == 0);
            True(!shell.Attack());
            Eq("No hostile is in range.", shell.LastError);
        });

        Test("M8 downed units do not engage or grant gang-up", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var board = TacticalBoard.FromMap("pier_nine_warehouse", maps);
            board.PlaceUnit(new GridUnit { Id = "a1", Faction = "lanternate", X = 5, Y = 5, MovementPoints = 4 }, maps);
            board.PlaceUnit(new GridUnit { Id = "a2", Faction = "lanternate", X = 6, Y = 5, MovementPoints = 4 }, maps);
            board.PlaceUnit(new GridUnit { Id = "e1", Faction = "opposition", X = 5, Y = 6, MovementPoints = 4 }, maps);
            True(TacticalGrid.IsEngaged(board, "a1", maps));
            var living = TacticalGrid.EvaluateMeleeEngagement(board, "a1", "e1", maps);
            Eq(2, living.AllyCount);
            board.Units["a2"].Fighting = false;
            var downedAlly = TacticalGrid.EvaluateMeleeEngagement(board, "a1", "e1", maps);
            Eq(1, downedAlly.AllyCount);
            Eq(0, downedAlly.GangBonus);
            board.Units["e1"].Fighting = false;
            True(!TacticalGrid.IsEngaged(board, "a1", maps));
            True(board.UnitAt(5, 6) is not null, "downed units still occupy their tile");

            var state = Start(
            [
                Fighter("acolyte_a", "lanternate", 5, 5),
                Fighter("acolyte_b", "lanternate", 6, 5),
                Fighter("knife_a", "opposition", 5, 6),
            ]);
            state.Combatants["acolyte_b"].Wounds = 0;
            state.Combatants["acolyte_b"].Alive = false;
            state.Board.GetUnit("acolyte_b").Fighting = false;
            var context = TacticalGrid.EvaluateMeleeEngagement(state.Board, "acolyte_a", "knife_a", maps);
            True(!context.AlliesEngaging.Contains("acolyte_b"));
            Eq(1, context.AllyCount);
        });

        Test("M9 reachable move tiles exclude the mover's own tile", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            shell.StepAiUntilPlayer();
            var battle = shell.Battle();
            True(battle.PlayerTurn, shell.LastError);
            var current = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            shell.BeginPendingAction("half_move");
            battle = shell.Battle();
            var own = battle.Tiles.First(t => t.X == current.X && t.Y == current.Y);
            True(!own.Reachable, "own tile must not be marked reachable");
            True(shell.ReachableMoveTiles().All(t => t.X != current.X || t.Y != current.Y));
            var halves = current.HalfActionsLeft;
            shell.BeginPendingAction("half_move");
            True(!shell.ClickTile(current.X, current.Y) || current.HalfActionsLeft == halves);
            Eq(halves, TacticalLoop.CurrentCombatant(shell.Encounter!)!.HalfActionsLeft);
        });

        Test("melee controllers close on the nearest reachable foe and attack when adjacent", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var preacher = Fighter("singer_1", "opposition", 7, 2, range: 1, agility: 30, role: "controller");
            preacher.TemplateId = "ash_preacher";
            preacher.WeaponRange = 1;
            var player = Fighter("acolyte_a", "lanternate", 3, 10, range: 24);
            var state = TacticalLoop.StartTacticalEncounter("shrine_under_pier", [player, preacher], 11, catalog, maps);
            AdvanceTo(state, "singer_1");
            var startDist = TacticalGrid.ChebyshevDistance(
                state.Combatants["singer_1"].X, state.Combatants["singer_1"].Y,
                state.Combatants["acolyte_a"].X, state.Combatants["acolyte_a"].Y);
            True(startDist > 1, "preacher starts out of melee");
            var first = TacticalLoop.RunAiTurn(state, catalog, maps, Bestiary.LoadBestiary(Path.Combine(TestPaths.FindDataDir(), "bestiary.json")));
            True(first.Actions.Any(a => a.ActionId is "half_move" or "full_move" or "standard_attack"),
                "melee controller should close or strike, not aim in place");
            True(!first.Actions.Any(a => a.ActionId == "aim_half"), "melee controller should not spend the turn aiming");
            var guard = 0;
            while (state.Status == "active" && guard++ < 20)
            {
                var dist = TacticalGrid.ChebyshevDistance(
                    state.Combatants["singer_1"].X, state.Combatants["singer_1"].Y,
                    state.Combatants["acolyte_a"].X, state.Combatants["acolyte_a"].Y);
                if (dist <= 1) break;
                var current = TacticalLoop.CurrentCombatant(state)!;
                if (current.Faction == "lanternate")
                    TacticalLoop.ExecuteAction(state, "end_turn", catalog, maps);
                else
                    TacticalLoop.RunAiTurn(state, catalog, maps, Bestiary.LoadBestiary(Path.Combine(TestPaths.FindDataDir(), "bestiary.json")));
            }
            var closed = TacticalGrid.ChebyshevDistance(
                state.Combatants["singer_1"].X, state.Combatants["singer_1"].Y,
                state.Combatants["acolyte_a"].X, state.Combatants["acolyte_a"].Y);
            True(closed <= 1, $"ash_preacher stayed at distance {closed}");
        });

        Test("healing a downed combatant restores Alive and Fighting", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            shell.StepAiUntilPlayer();
            var lead = shell.Party!.Members[0];
            foreach (var combatant in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                combatant.Wounds = 0;
                combatant.Alive = false;
                if (!combatant.Conditions.Contains("downed")) combatant.Conditions.Add("downed");
                shell.Encounter.Board.GetUnit(combatant.Id).Fighting = false;
            }
            True(lead.Snapshot.Wounds > 0, "snapshot should still hold the pre-fight wound total");
            True(shell.UseConsumable(lead.Id, "field_apothecary_kit"), shell.LastError);
            var revived = shell.Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction) && c.Wounds > 0).ToList();
            Eq(1, revived.Count);
            Eq(3, revived[0].Wounds);
            True(revived[0].Wounds < revived[0].WoundsMax, "kit must not restore max wounds from a stale snapshot");
            True(revived[0].Alive, "healed combatant should be alive");
            True(!revived[0].Conditions.Contains("downed"), "healed combatant should leave downed");
            True(shell.Encounter.Board.GetUnit(revived[0].Id).Fighting, "healed combatant should fight again");
            True(shell.LastMessage.Contains("recovers 3"), shell.LastMessage);
        });

        Test("a wounded living unit gains exactly the kit heal mid-fight", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            shell.StepAiUntilPlayer();
            var lead = shell.Party!.Members[0];
            var players = shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction) && c.Alive).ToList();
            True(players.Count > 0);
            var wounded = Math.Max(1, players[0].WoundsMax - 5);
            foreach (var combatant in players)
                combatant.Wounds = Math.Max(1, combatant.WoundsMax - 5);
            True(shell.UseConsumable(lead.Id, "field_apothecary_kit"), shell.LastError);
            var healed = shell.Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction) && c.Wounds == Math.Min(c.WoundsMax, Math.Max(1, c.WoundsMax - 5) + 3)).ToList();
            Eq(1, healed.Count);
        });

        Test("an explicitly dead unit is not revived by RefreshLife or a kit", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var lead = shell.Party!.Members[0];
            var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            combatant.Dead = true;
            combatant.Alive = false;
            combatant.Wounds = 0;
            combatant.CriticalDamage = combatant.MaxCriticalDamage;
            lead.Snapshot.Wounds = 0;
            lead.Snapshot.CriticalDamage = lead.Snapshot.MaxCriticalDamage;
            var uses = lead.Snapshot.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3);
            True(!shell.UseConsumable(lead.Id, "field_apothecary_kit"));
            Eq("cannot heal the dead", shell.LastError);
            Eq(uses, lead.Snapshot.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3));
            True(combatant.Dead, "explicit Dead must stay sticky");
            True(!combatant.Alive);
            Eq(0, combatant.Wounds);
        });

        Test("a kit or dressing is refused at full wounds in and out of battle", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Wounds = lead.Snapshot.MaxWounds;
            if (!lead.Snapshot.Inventory.Contains("field_dressing") && !lead.Snapshot.Gear.Contains("field_dressing"))
                lead.Snapshot.Inventory.Add("field_dressing");
            lead.Snapshot.ConsumableUses["field_dressing"] = 1;
            var kitUses = lead.Snapshot.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3);
            True(!shell.UseConsumable(lead.Id, "field_apothecary_kit"));
            Eq("already at full wounds", shell.LastError);
            Eq(kitUses, lead.Snapshot.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3));
            True(!shell.UseConsumable(lead.Id, "field_dressing"));
            Eq("already at full wounds", shell.LastError);
            Eq(1, lead.Snapshot.ConsumableUses.GetValueOrDefault("field_dressing"));

            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            foreach (var combatant in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
                combatant.Wounds = combatant.WoundsMax;
            kitUses = lead.Snapshot.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3);
            True(!shell.UseConsumable(lead.Id, "field_apothecary_kit"));
            Eq("already at full wounds", shell.LastError);
            Eq(kitUses, lead.Snapshot.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3));
            True(!shell.UseConsumable(lead.Id, "field_dressing"));
            Eq("already at full wounds", shell.LastError);
            Eq(1, lead.Snapshot.ConsumableUses.GetValueOrDefault("field_dressing"));
        });

        Test("critical damage and Dead persist after a persistent battle ends", () =>
        {
            void KillLead(GameShell shell, bool tryHeal)
            {
                FinishWizard(shell);
                shell.StartHubSkirmish();
                True(shell.Encounter is not null, shell.LastError);
                var lead = shell.Party!.Members[0];
                var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
                combatant.Wounds = 0;
                combatant.CriticalDamage = combatant.MaxCriticalDamage;
                combatant.Dead = true;
                combatant.Alive = false;
                if (tryHeal)
                {
                    True(!shell.UseConsumable(lead.Id, "field_apothecary_kit"));
                    Eq("cannot heal the dead", shell.LastError);
                }
                foreach (var foe in shell.Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    foe.Wounds = 0;
                    foe.Alive = false;
                    foe.Dead = true;
                }
                TacticalLoop.RefreshStatus(shell.Encounter);
                shell.LeaveBattle();
                True(lead.Snapshot.Dead, "dead state must carry out of a persistent battle");
                Eq(lead.Snapshot.MaxCriticalDamage, lead.Snapshot.CriticalDamage);
                True(!shell.UseConsumable(lead.Id, "field_apothecary_kit"));
                Eq("cannot heal the dead", shell.LastError);
            }

            KillLead(Fresh(), tryHeal: false);
            KillLead(Fresh(), tryHeal: true);

            void WoundLead(GameShell shell, bool tryHeal)
            {
                FinishWizard(shell);
                shell.StartHubSkirmish();
                True(shell.Encounter is not null, shell.LastError);
                var lead = shell.Party!.Members[0];
                var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
                combatant.CriticalDamage = 3;
                if (tryHeal && combatant.Wounds < combatant.WoundsMax)
                    shell.UseConsumable(lead.Id, "field_apothecary_kit");
                foreach (var foe in shell.Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    foe.Wounds = 0;
                    foe.Alive = false;
                    foe.Dead = true;
                }
                TacticalLoop.RefreshStatus(shell.Encounter);
                shell.LeaveBattle();
                Eq(3, lead.Snapshot.CriticalDamage);
                True(!lead.Snapshot.Dead);
            }

            WoundLead(Fresh(), tryHeal: false);
            WoundLead(Fresh(), tryHeal: true);
        });

        Test("nonlethal crit carries into the next battle and a mid-fight save", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            void EndHubVictory()
            {
                True(shell.Encounter is not null, shell.LastError);
                foreach (var foe in shell.Encounter!.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    foe.Wounds = 0;
                    foe.Alive = false;
                    foe.Dead = true;
                }
                TacticalLoop.RefreshStatus(shell.Encounter);
                shell.LeaveBattle();
            }

            shell.StartHubSkirmish();
            var leadId = shell.Party!.Members[0].Id;
            var first = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            first.CriticalDamage = 3;
            EndHubVictory();
            Eq(3, shell.Party!.MemberById(leadId)!.Snapshot.CriticalDamage);

            shell.StartHubSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var second = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            Eq(3, second.CriticalDamage);
            True(shell.SaveGame("crit-carry"), shell.LastError);
            True(shell.LoadGame("crit-carry"), shell.LastError);
            Eq(3, shell.Party!.MemberById(leadId)!.Snapshot.CriticalDamage);
            True(shell.Encounter is not null, "save in battle 2 should restore the fight");
            var loaded = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            Eq(3, loaded.CriticalDamage);
            EndHubVictory();
            Eq(3, shell.Party!.MemberById(leadId)!.Snapshot.CriticalDamage);

            shell.StartHubSkirmish();
            var third = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            Eq(3, third.CriticalDamage);
            third.CriticalDamage = 5;
            EndHubVictory();
            Eq(5, shell.Party!.MemberById(leadId)!.Snapshot.CriticalDamage);
        });

        Test("in-battle Field Dressing treats combatant bleeding at full wounds", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var lead = shell.Party!.Members[0];
            var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            combatant.Wounds = combatant.WoundsMax;
            lead.Snapshot.Wounds = lead.Snapshot.MaxWounds;
            lead.Snapshot.Conditions.Remove("bleeding");
            if (!combatant.Conditions.Contains("bleeding"))
                combatant.Conditions.Add("bleeding");
            if (!lead.Snapshot.Inventory.Contains("field_dressing") && !lead.Snapshot.Gear.Contains("field_dressing"))
                lead.Snapshot.Inventory.Add("field_dressing");
            lead.Snapshot.ConsumableUses["field_dressing"] = 1;
            True(shell.UseConsumable(lead.Id, "field_dressing"), shell.LastError);
            True(!combatant.Conditions.Contains("bleeding"), "combatant bleeding should clear");
            True(!lead.Snapshot.Conditions.ContainsKey("bleeding"), "snapshot bleeding should clear");
            Eq(combatant.WoundsMax, combatant.Wounds);

            lead.Snapshot.Conditions["bleeding"] = 1;
            if (!combatant.Conditions.Contains("bleeding"))
                combatant.Conditions.Add("bleeding");
            lead.Snapshot.ConsumableUses["field_dressing"] = 1;
            if (!lead.Snapshot.Inventory.Contains("field_dressing"))
                lead.Snapshot.Inventory.Add("field_dressing");
            True(shell.UseConsumable(lead.Id, "field_dressing"), shell.LastError);
            True(!combatant.Conditions.Contains("bleeding"));
            True(!lead.Snapshot.Conditions.ContainsKey("bleeding"));
        });

        Test("Field Dressing can treat bleeding at full wounds", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Wounds = lead.Snapshot.MaxWounds;
            lead.Snapshot.Conditions["bleeding"] = 1;
            if (!lead.Snapshot.Inventory.Contains("field_dressing") && !lead.Snapshot.Gear.Contains("field_dressing"))
                lead.Snapshot.Inventory.Add("field_dressing");
            lead.Snapshot.ConsumableUses["field_dressing"] = 1;
            True(shell.UseConsumable(lead.Id, "field_dressing"), shell.LastError);
            True(!lead.Snapshot.Conditions.ContainsKey("bleeding"));
            Eq(lead.Snapshot.MaxWounds, lead.Snapshot.Wounds);
        });

        Test("a dead unit can still use a non-heal consumable", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var lead = shell.Party!.Members[0];
            var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            combatant.Dead = true;
            combatant.Alive = false;
            combatant.CriticalDamage = combatant.MaxCriticalDamage;
            if (!lead.Snapshot.Inventory.Contains("vigil_draught") && !lead.Snapshot.Gear.Contains("vigil_draught"))
                lead.Snapshot.Inventory.Add("vigil_draught");
            lead.Snapshot.ConsumableUses["vigil_draught"] = 1;
            lead.Snapshot.Fatigue = 2;
            True(shell.UseConsumable(lead.Id, "vigil_draught"), shell.LastError);
            True(shell.LastError != "cannot heal the dead");
            True(!shell.UseConsumable(lead.Id, "field_apothecary_kit"));
            Eq("cannot heal the dead", shell.LastError);
        });

        Test("an all-dead wipe stays Dead at the Safe House until a Lantern-Spark is burned, a mixed wipe recovers only the downed, a survivor keeps the dead dead", () =>
        {
            void WalkToWarehouse(GameShell shell)
            {
                FinishWizard(shell);
                True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
                True(shell.ChooseCase("demand_escort"), shell.LastError);
                True(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
                shell.ForcedRoll = 1;
                True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
                Eq(ShellScreen.Battle, shell.Screen);
            }

            void KillPlayers(GameShell shell, bool critDead)
            {
                foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                    if (critDead)
                    {
                        unit.CriticalDamage = unit.MaxCriticalDamage;
                        unit.Dead = true;
                    }
                }
                Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
                shell.LeaveBattle();
            }

            var allDead = Fresh();
            WalkToWarehouse(allDead);
            KillPlayers(allDead, critDead: true);
            True(allDead.Party!.Members.Where(m => m.Active).All(m => m.Snapshot.Dead), "all-dead wipe should leave every active member dead");
            True(!allDead.EnterPendingEncounter(), "wiped retinue should not enter the grid");
            True(allDead.LastError.Contains("Safe House", StringComparison.OrdinalIgnoreCase), allDead.LastError);
            Eq("No acolyte can take the grid. Return to the Safe House before the next fight. Downed fighters recover at 1 wound. The Dead stay dead unless a Lantern-Spark is burned.", allDead.LastError);
            var allDeadSparks = allDead.Party!.Members.Where(m => m.Active)
                .ToDictionary(m => m.Id, m => m.Snapshot.SparksMax);
            allDead.OpenHub();
            foreach (var member in allDead.Party!.Members.Where(m => m.Active))
            {
                True(member.Snapshot.Dead, $"{member.Name} should stay Dead after an all-dead wipe");
                Eq(0, member.Snapshot.Wounds);
                Eq(member.Snapshot.MaxCriticalDamage, member.Snapshot.CriticalDamage);
                Eq(allDeadSparks[member.Id], member.Snapshot.SparksMax, "wipe recovery must not burn a Lantern-Spark");
            }
            Eq(allDead.Party!.Members.First(m => m.Active).Id, allDead.PendingSparksMemberId,
                "an un-offered death should still get its Lantern-Spark choice");
            var burned = allDead.Party!.Members.First(m => m.Active);
            var burnedSparksBefore = burned.Snapshot.SparksMax;
            True(allDead.ResolveSparksChoice(true), allDead.LastError);
            Eq(burnedSparksBefore - 1, burned.Snapshot.SparksMax);
            True(!burned.Snapshot.Dead, "burning a Lantern-Spark should revive the chosen fighter");
            Eq(1, burned.Snapshot.Wounds);
            Eq(burned.Snapshot.MaxCriticalDamage - 1, burned.Snapshot.CriticalDamage);
            foreach (var member in allDead.Party!.Members.Where(m => m.Active && m.Id != burned.Id))
                True(member.Snapshot.Dead, $"{member.Name} should stay Dead after one Lantern-Spark is burned");
            True(allDead.EnterPendingEncounter(), allDead.LastError);

            var mixed = Fresh();
            WalkToWarehouse(mixed);
            var mixedUnits = mixed.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).ToList();
            True(mixedUnits.Count >= 2, "need two player combatants for a mixed wipe");
            mixedUnits[0].Wounds = 0;
            mixedUnits[0].Alive = false;
            mixedUnits[0].CriticalDamage = mixedUnits[0].MaxCriticalDamage;
            mixedUnits[0].Dead = true;
            foreach (var unit in mixedUnits.Skip(1))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(mixed.Encounter));
            mixed.LeaveBattle();
            mixed.OpenHub();
            var mixedFallen = mixed.Party!.Members.First(m => m.Active);
            True(mixedFallen.Snapshot.Dead, "the fighter who died in the mixed wipe should stay Dead");
            Eq(0, mixedFallen.Snapshot.Wounds);
            Eq(mixedFallen.Snapshot.MaxCriticalDamage, mixedFallen.Snapshot.CriticalDamage);
            Eq(mixedFallen.Id, mixed.PendingSparksMemberId, "an un-offered death should still get its Lantern-Spark choice");
            foreach (var member in mixed.Party!.Members.Where(m => m.Active && m.Id != mixedFallen.Id))
            {
                True(!member.Snapshot.Dead, $"{member.Name} should recover from a mixed wipe");
                Eq(1, member.Snapshot.Wounds);
            }

            var partial = Fresh();
            FinishWizard(partial);
            partial.StartHubSkirmish();
            True(partial.Encounter is not null, partial.LastError);
            var players = partial.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).ToList();
            True(players.Count >= 2, "need two player combatants for a partial death");
            players[0].Wounds = 0;
            players[0].Alive = false;
            players[0].CriticalDamage = players[0].MaxCriticalDamage;
            players[0].Dead = true;
            foreach (var foe in partial.Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                foe.Wounds = 0;
                foe.Alive = false;
                foe.Dead = true;
            }
            TacticalLoop.RefreshStatus(partial.Encounter);
            partial.LeaveBattle();
            var fallenId = partial.Party!.Members.First(m => m.Active && m.Snapshot.Dead).Id;
            partial.OpenHub();
            True(partial.Party.MemberById(fallenId)!.Snapshot.Dead, "a death in a survived battle stays permanent");
            True(partial.Party.Members.Any(m => m.Active && !m.Snapshot.Dead && m.Snapshot.Wounds > 0), "a survivor should remain standing");
        });

        Test("an earlier death stays dead after a later wipe, including retreat and save/load", () =>
        {
            void KillOneAndWin(GameShell shell)
            {
                FinishWizard(shell);
                shell.StartHubSkirmish();
                True(shell.Encounter is not null, shell.LastError);
                var players = shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)).ToList();
                True(players.Count >= 2, "need two fighters");
                players[0].Wounds = 0;
                players[0].Alive = false;
                players[0].CriticalDamage = players[0].MaxCriticalDamage;
                players[0].Dead = true;
                foreach (var foe in shell.Encounter.Combatants.Values.Where(c => !TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    foe.Wounds = 0;
                    foe.Alive = false;
                    foe.Dead = true;
                }
                TacticalLoop.RefreshStatus(shell.Encounter);
                shell.LeaveBattle();
            }

            void WipeRemaining(GameShell shell, bool retreat)
            {
                shell.StartHubSkirmish();
                True(shell.Encounter is not null, shell.LastError);
                foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
                {
                    unit.Wounds = 0;
                    unit.Alive = false;
                }
                if (retreat)
                {
                    TacticalLoop.RetreatEncounter(shell.Encounter);
                    shell.LeaveBattle();
                }
                else
                {
                    Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
                    shell.LeaveBattle();
                }
            }

            void AssertEarlierDead(GameShell shell, string fallenId)
            {
                var fallen = shell.Party!.MemberById(fallenId)!;
                True(fallen.Snapshot.Dead, "earlier death must stay dead after a later wipe");
                True(!shell.UseConsumable(fallen.Id, "field_apothecary_kit"));
                Eq("cannot heal the dead", shell.LastError);
                True(shell.Party.Members.Any(m => m.Active && m.Id != fallenId && !m.Snapshot.Dead && m.Snapshot.Wounds == 1),
                    "fighters who fell in the wipe should recover");
            }

            var defeat = Fresh();
            KillOneAndWin(defeat);
            var defeatFallen = defeat.Party!.Members.First(m => m.Active && m.Snapshot.Dead).Id;
            WipeRemaining(defeat, retreat: false);
            AssertEarlierDead(defeat, defeatFallen);

            var retreat = Fresh();
            KillOneAndWin(retreat);
            var retreatFallen = retreat.Party!.Members.First(m => m.Active && m.Snapshot.Dead).Id;
            WipeRemaining(retreat, retreat: true);
            AssertEarlierDead(retreat, retreatFallen);

            var saved = Fresh();
            KillOneAndWin(saved);
            var savedFallen = saved.Party!.Members.First(m => m.Active && m.Snapshot.Dead).Id;
            saved.StartHubSkirmish();
            foreach (var unit in saved.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(saved.Encounter));
            saved.LeaveBattle();
            True(saved.SaveGame("wipe-keep-dead"), saved.LastError);
            True(saved.LoadGame("wipe-keep-dead"), saved.LastError);
            saved.OpenHub();
            AssertEarlierDead(saved, savedFallen);
        });

        Test("repeated wipes keep critical damage and a death stays Dead", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            void WipeWithCrit(int crit)
            {
                shell.StartHubSkirmish();
                True(shell.Encounter is not null, shell.LastError);
                var lead = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
                lead.Wounds = 0;
                lead.Alive = false;
                lead.CriticalDamage = crit;
                lead.Dead = crit >= lead.MaxCriticalDamage;
                foreach (var other in shell.Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction) && c.Id != lead.Id))
                {
                    other.Wounds = 0;
                    other.Alive = false;
                }
                Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
                shell.LeaveBattle();
            }

            WipeWithCrit(7);
            var member = shell.Party!.Members.First(m => m.Active && m.Snapshot.Wounds == 1 && m.Snapshot.CriticalDamage == 7);
            Eq(7, member.Snapshot.CriticalDamage);
            WipeWithCrit(7);
            Eq(7, shell.Party.MemberById(member.Id)!.Snapshot.CriticalDamage);
            var sparksBeforeDeath = shell.Party.MemberById(member.Id)!.Snapshot.SparksMax;
            WipeWithCrit(member.Snapshot.MaxCriticalDamage);
            var fallen = shell.Party.MemberById(member.Id)!;
            True(fallen.Snapshot.Dead, "a fighter at the critical cap should stay Dead after a wipe");
            Eq(0, fallen.Snapshot.Wounds);
            Eq(member.Snapshot.MaxCriticalDamage, fallen.Snapshot.CriticalDamage);
            Eq(sparksBeforeDeath, fallen.Snapshot.SparksMax, "wipe recovery must not burn a Lantern-Spark");
            Eq(member.Id, shell.PendingSparksMemberId, "an un-offered death should still get its Lantern-Spark choice");
        });

        Test("a hub skirmish wipe recovers on return to the Safe House", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.StartHubSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
                unit.CriticalDamage = 4;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            Eq(ShellScreen.Hub, shell.Screen);
            foreach (var member in shell.Party!.Members.Where(m => m.Active && m.Snapshot.Wounds == 1))
                Eq(4, member.Snapshot.CriticalDamage);
            True(shell.Party.Members.Where(m => m.Active).All(m => m.Snapshot.Wounds > 0 && !m.Snapshot.Dead));
            shell.StartHubSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            True(!shell.LastError.Contains("No acolyte can take the grid"));
        });

        Test("a refused in-battle treatment leaves a snapshot-only condition unchanged", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            var lead = shell.Party!.Members[0];
            var combatant = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            combatant.Wounds = combatant.WoundsMax;
            combatant.Conditions.Remove("bleeding");
            lead.Snapshot.Wounds = lead.Snapshot.MaxWounds;
            lead.Snapshot.Conditions["bleeding"] = 1;
            if (!lead.Snapshot.Inventory.Contains("field_dressing") && !lead.Snapshot.Gear.Contains("field_dressing"))
                lead.Snapshot.Inventory.Add("field_dressing");
            lead.Snapshot.ConsumableUses["field_dressing"] = 1;
            True(!shell.UseConsumable(lead.Id, "field_dressing"));
            Eq("already at full wounds", shell.LastError);
            Eq(1, lead.Snapshot.Conditions.GetValueOrDefault("bleeding"));
            Eq(1, lead.Snapshot.ConsumableUses.GetValueOrDefault("field_dressing"));
        });

        Test("blocked battle message distinguishes an all-Dead retinue from downed fighters", () =>
        {
            foreach (var noSparks in new[] { false, true })
            {
                var shell = Fresh();
                FinishWizard(shell);
                foreach (var member in shell.Party!.Members.Where(m => m.Active))
                {
                    member.Snapshot.Wounds = 0;
                    member.Snapshot.CriticalDamage = member.Snapshot.MaxCriticalDamage;
                    if (noSparks) member.Snapshot.SparksMax = 0;
                }
                shell.OpenHub();
                var guard = 0;
                while (!string.IsNullOrEmpty(shell.PendingSparksMemberId) && guard++ < 20)
                    True(shell.ResolveSparksChoice(false), shell.LastError);
                True(string.IsNullOrEmpty(shell.PendingSparksMemberId), "all Lantern-Spark choices should be resolved");
                True(shell.Party.Members.Where(m => m.Active).All(m => m.Snapshot.Dead), "every active member should be Dead");
                shell.StartHubSkirmish();
                Eq("No acolyte can take the grid. Return to the Safe House before the next fight. Downed fighters recover at 1 wound. The Dead stay dead unless a Lantern-Spark is burned.", shell.LastError);
                True(!shell.LastError.Contains("fallen get back up", StringComparison.Ordinal), shell.LastError);
            }

            var downed = Fresh();
            FinishWizard(downed);
            foreach (var member in downed.Party!.Members.Where(m => m.Active))
                member.Snapshot.Wounds = 0;
            downed.StartHubSkirmish();
            Eq("No acolyte can take the grid. Return to the Safe House, where the fallen get back up at 1 wound, before the next fight.", downed.LastError);
        });

        Test("Safe House entry clears a stale retry error", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            True(shell.ChooseCase("demand_escort"), shell.LastError);
            True(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            foreach (var unit in shell.Encounter!.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            True(!shell.EnterPendingEncounter());
            Eq("No acolyte can take the grid. Return to the Safe House, where the fallen get back up at 1 wound, before the next fight.", shell.LastError);
            shell.OpenHub();
            Eq("", shell.LastError);
            True(shell.LastMessage.Contains("patched up", StringComparison.OrdinalIgnoreCase), shell.LastMessage);
        });

        Test("Safe House recovery never lowers a heal given after a defeat", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            True(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            True(shell.ChooseCase("demand_escort"), shell.LastError);
            True(shell.ChooseCase("go_warehouse_loud"), shell.LastError);
            shell.ForcedRoll = 1;
            True(shell.ChooseCase("force_warehouse") || shell.Screen == ShellScreen.Battle, shell.LastError);
            Eq(ShellScreen.Battle, shell.Screen);
            var leadUnit = shell.Encounter!.Combatants.Values.First(c => TacticalLoop.IsPlayerFaction(c.Faction));
            foreach (var unit in shell.Encounter.Combatants.Values.Where(c => TacticalLoop.IsPlayerFaction(c.Faction)))
            {
                unit.Wounds = 0;
                unit.Alive = false;
                unit.CriticalDamage = 4;
            }
            Eq("defeat", TacticalLoop.RefreshStatus(shell.Encounter));
            shell.LeaveBattle();
            var lead = shell.Party!.Members[0];
            Eq(0, lead.Snapshot.Wounds);
            Eq(4, lead.Snapshot.CriticalDamage);
            True(shell.UseConsumable(lead.Id, "field_apothecary_kit"), shell.LastError);
            Eq(3, lead.Snapshot.Wounds);
            shell.OpenHub();
            Eq(3, lead.Snapshot.Wounds);
            Eq(4, lead.Snapshot.CriticalDamage);
            foreach (var member in shell.Party.Members.Where(m => m.Active && m.Id != lead.Id))
                Eq(1, member.Snapshot.Wounds);
        });

        Test("a dead unit cannot be healed out of battle", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            var lead = shell.Party!.Members[0];
            lead.Snapshot.Wounds = 0;
            lead.Snapshot.CriticalDamage = lead.Snapshot.MaxCriticalDamage;
            var uses = lead.Snapshot.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3);
            True(!shell.UseConsumable(lead.Id, "field_apothecary_kit"));
            Eq("cannot heal the dead", shell.LastError);
            Eq(uses, lead.Snapshot.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3));
            Eq(0, lead.Snapshot.Wounds);
        });

        Test("a jammed AI rifle clears the jam and does not keep picking a rejected attack", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var shooter = Fighter("mark_a", "opposition", 8, 1, range: 24, agility: 30, role: "sniper");
            var player = Fighter("acolyte_a", "lanternate", 3, 10, range: 24);
            var state = Start([player, shooter], seed: 3);
            AdvanceTo(state, "mark_a");
            state.Combatants["mark_a"].Jammed = true;
            var result = TacticalLoop.RunAiTurn(state, catalog, maps);
            True(result.Actions.Any(a => a.ActionId == "clear_jam" && a.Ok), "jammed AI should clear the jam");
            True(!state.Combatants["mark_a"].Jammed);
            True(!result.Actions.Any(a => a.ActionId == "standard_attack" && !a.Ok && a.Reason == "weapon_jammed"),
                "jammed AI must not keep choosing a rejected attack");
        });

        Test("jammed Clear Jam with no actions left reports the action budget", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            shell.StepAiUntilPlayer();
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            actor.Jammed = true;
            actor.HalfActionsLeft = 0;
            var clear = shell.Battle().Actions.First(action => action.Id == "clear_jam");
            True(!clear.Enabled);
            Eq("no actions left", clear.Reason);
        });

        Test("charge is allowed against a downed foe", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var state = Start(
            [
                Fighter("acolyte_a", "lanternate", 5, 5, range: 1, agility: 40),
                Fighter("knife_a", "opposition", 5, 7, range: 1),
            ]);
            AdvanceTo(state, "acolyte_a");
            state.Combatants["knife_a"].Wounds = 0;
            state.Combatants["knife_a"].Alive = false;
            state.Board.GetUnit("knife_a").Fighting = false;
            var result = TacticalLoop.ExecuteAction(state, "charge", catalog, maps, destX: 5, destY: 6, targetId: "knife_a");
            True(result.Ok, result.Reason ?? "charge on a downed foe should resolve");
            Eq(5, state.Combatants["acolyte_a"].X);
            Eq(6, state.Combatants["acolyte_a"].Y);
        });

        Test("Clear Jam stays available while a rifle is jammed", () =>
        {
            var shell = Fresh();
            FinishWizard(shell);
            shell.QuickSkirmish();
            True(shell.Encounter is not null, shell.LastError);
            shell.StepAiUntilPlayer();
            var actor = TacticalLoop.CurrentCombatant(shell.Encounter!)!;
            True(actor.WeaponRange > 1, "skirmish lead should carry a rifle");
            actor.Jammed = true;
            var battle = shell.Battle();
            var clear = battle.Actions.First(action => action.Id == "clear_jam");
            True(clear.Enabled, clear.Reason);
            True(battle.Actions.First(action => action.Id == "attack").Enabled == false);
            True(shell.ClearJam(), shell.LastError);
            True(!actor.Jammed);
        });

        Test("ranged hold-and-suppress AI still aims instead of closing like a melee controller", () =>
        {
            var catalog = Catalog();
            var maps = Maps();
            var sniper = Fighter("mark_a", "opposition", 8, 1, range: 24, agility: 30, role: "sniper");
            var player = Fighter("acolyte_a", "lanternate", 3, 10, range: 24);
            var state = Start([player, sniper], seed: 5);
            AdvanceTo(state, "mark_a");
            var x = state.Combatants["mark_a"].X;
            var y = state.Combatants["mark_a"].Y;
            var result = TacticalLoop.RunAiTurn(state, catalog, maps);
            True(result.Intent == "hold_and_suppress" || result.Actions.Any(a => a.ActionId is "aim_half" or "standard_attack" or "half_move"));
            if (result.Actions.Any(a => a.ActionId == "aim_half"))
            {
                Eq(x, state.Combatants["mark_a"].X);
                Eq(y, state.Combatants["mark_a"].Y);
            }
            True(result.Actions.Any(a => a.ActionId is "aim_half" or "standard_attack" or "half_move" or "end_turn"));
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

    static void ThrowsCode(Action body, string code)
    {
        try { body(); }
        catch (TacticalLoopException ex) when (ex.Code == code) { return; }
        catch (TacticalGridException ex) when (ex.Code == code) { return; }
        throw new InvalidOperationException($"expected exception {code}");
    }
}
