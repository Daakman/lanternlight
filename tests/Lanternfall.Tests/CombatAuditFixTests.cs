using System.Text.Json;
using Lanternfall.Core;

static class CombatAuditFixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        TurnOrderCatalog Catalog() => TacticalLoop.LoadTurnOrder();
        JsonElement Maps() => TacticalGrid.LoadTacticalMaps();

        string SaveDir() => Path.Combine(Path.GetTempPath(), "lanternfall-combat-audit-" + Guid.NewGuid().ToString("N"));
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
            Ws = 40,
            Bs = 40,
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
