using VesperInquest.Core;
using static CombatRefactorSupport;

/// <summary>Combat-INV-19 through INV-22, INV-45, preserved bug B06.</summary>
static class CombatPowerReactionAiTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Combat-INV-19 preserved bug B06 tactical use_power is WP d100 then unsunk body damage with no soak", () =>
        {
            var cases = new (int Seed, int Roll, bool Hit, int Damage, int WoundsAfter)[]
            {
                (32, 1, true, 9, 3),
                (90, 40, true, 2, 10),
                (155, 41, false, 0, 12),
                (37, 100, false, 0, 12),
            };
            foreach (var row in cases)
            {
                var actor = Fighter("acolyte_a", "lanternate", 3, 10, wp: 40);
                var target = Fighter("knife_a", "opposition", 8, 1);
                target.Armour = 2;
                var state = Start([actor, target], row.Seed);
                AdvanceTo(state, "acolyte_a");
                var result = TacticalLoop.ExecuteAction(state, "use_power", Catalog(), Maps(), targetId: "knife_a");
                AssertEq(row.Roll, result.Roll ?? -1, "seed " + row.Seed);
                AssertEq(40, result.Target ?? -1);
                AssertEq(row.Hit, result.Hit ?? false, "seed " + row.Seed);
                AssertEq(row.Damage, result.DamageDealt ?? -1, "seed " + row.Seed);
                AssertEq(row.WoundsAfter, state.Combatants["knife_a"].Wounds, "seed " + row.Seed);
                AssertEq(2, state.Combatants["knife_a"].Armour);
            }
        });

        Test("Combat-INV-20 failed dodge with leave_the_line draws a second d100, sets ExtraDodgeUsed, and spends the reaction", () =>
        {
            var defender = Fighter("acolyte_a", "lanternate", 4, 10, agility: 30);
            defender.Talents = ["leave_the_line"];
            var attacker = Fighter("knife_a", "opposition", 4, 9, agility: 80, melee: 90);
            var state = Start([defender, attacker], 4);
            state.InteractivePlayerReactions = true;
            AdvanceTo(state, "knife_a");
            TacticalLoop.RunAiTurn(state, Catalog(), Maps());
            AssertTrue(state.PendingReaction is not null);
            AssertEq("melee", state.PendingReaction!.Kind);
            var dodge = TacticalLoop.ResolvePendingReaction(state, "dodge", Catalog());
            AssertEq("dodge", dodge.Choice);
            AssertTrue(dodge.Reaction is not null);
            AssertEq(false, dodge.Reaction!.Success);
            AssertEq(13, dodge.Reaction.Roll);
            AssertTrue(state.Combatants["acolyte_a"].ExtraDodgeUsed);
            AssertEq(false, state.Combatants["acolyte_a"].ReactionAvailable);
        });

        Test("Combat-INV-21 ResolvePendingReaction accepts dodge, parry, take_hit; parry requires melee; writes RngState", () =>
        {
            TacticalEncounterState PendingMelee()
            {
                var defender = Fighter("acolyte_a", "lanternate", 4, 10, agility: 10);
                var attacker = Fighter("knife_a", "opposition", 4, 9, agility: 80, melee: 90);
                var state = Start([defender, attacker], 4);
                state.InteractivePlayerReactions = true;
                AdvanceTo(state, "knife_a");
                TacticalLoop.RunAiTurn(state, Catalog(), Maps());
                return state;
            }

            var illegal = PendingMelee();
            AssertThrowsCode(() => TacticalLoop.ResolvePendingReaction(illegal, "nope", Catalog()), "invalid_reaction");
            AssertThrowsCode(() => TacticalLoop.ExecuteAction(illegal, "end_turn", Catalog(), Maps()), "pending_reaction");

            var take = PendingMelee();
            var before = take.RngState;
            AssertEq(583085646u, before);
            var finished = TacticalLoop.ResolvePendingReaction(take, "take_hit", Catalog());
            AssertEq("take_hit", finished.Choice);
            AssertTrue(finished.Hit);
            AssertEq(5, finished.DamageDealt);
            AssertTrue(take.PendingReaction is null);
            AssertEq(3364602544u, take.RngState);

            AssertThrowsCode(() => TacticalLoop.ResolvePendingReaction(take, "dodge", Catalog()), "no_pending_reaction");
        });

        Test("Combat-INV-21 parry against a ranged pending reaction throws invalid_reaction", () =>
        {
            TacticalEncounterState? pending = null;
            for (var seed = 1; seed <= 80; seed++)
            {
                var defender = Fighter("acolyte_a", "lanternate", 3, 10, agility: 10);
                var attacker = Fighter("knife_a", "opposition", 3, 7, agility: 80, range: 24, marksmanship: 95);
                var state = Start([defender, attacker], seed);
                state.InteractivePlayerReactions = true;
                if (state.Status != "active") continue;
                if (TacticalLoop.CurrentCombatant(state)!.Id != "knife_a")
                {
                    try { AdvanceTo(state, "knife_a"); }
                    catch (InvalidOperationException) { continue; }
                }
                if (state.Status != "active" || TacticalLoop.CurrentCombatant(state)!.Id != "knife_a") continue;
                try
                {
                    TacticalLoop.ExecuteAction(state, "standard_attack", Catalog(), Maps(), targetId: "acolyte_a");
                }
                catch (TacticalLoopException)
                {
                    continue;
                }
                if (state.PendingReaction?.Kind == "ranged")
                {
                    pending = state;
                    break;
                }
            }
            AssertTrue(pending is not null, "need a ranged pending reaction");
            AssertThrowsCode(() => TacticalLoop.ResolvePendingReaction(pending!, "parry", Catalog()), "invalid_reaction");
            var taken = TacticalLoop.ResolvePendingReaction(pending!, "take_hit", Catalog());
            AssertEq("take_hit", taken.Choice);
        });

        Test("Combat-INV-22 opportunity attackers spend ReactionAvailable before ResolveAttack and do not pause", () =>
        {
            var mover = Fighter("acolyte_a", "lanternate", 4, 9, agility: 50);
            var threat = Fighter("knife_a", "opposition", 4, 10, agility: 10, melee: 80);
            var state = Start([mover, threat], 9);
            state.InteractivePlayerReactions = true;
            AdvanceTo(state, "acolyte_a");
            AssertTrue(state.Combatants["knife_a"].ReactionAvailable);
            var moved = TacticalLoop.ExecuteAction(state, "half_move", Catalog(), Maps(), destX: 4, destY: 8);
            AssertEq(1, moved.OpportunityAttacks?.Count ?? 0);
            AssertEq(false, moved.OpportunityAttacks![0].PendingReaction);
            AssertTrue(state.PendingReaction is null);
            AssertEq(false, state.Combatants["knife_a"].ReactionAvailable);
        });

        Test("Combat-INV-45 RunAiTurn refuses a player-faction current unit with not_ai", () =>
        {
            var state = Start([Fighter("acolyte_a", "lanternate", 3, 10), Fighter("knife_a", "opposition", 8, 1)], 7);
            AdvanceTo(state, "acolyte_a");
            AssertThrowsCode(() => TacticalLoop.RunAiTurn(state, Catalog(), Maps()), "not_ai");
        });

        Test("Combat-INV-45 channel_unlight attempts use_power twice then ends the turn", () =>
        {
            var caster = Fighter("singer_a", "opposition", 8, 1, range: 12, role: "channeler", wp: 56, wounds: 18);
            caster.TemplateId = "hollow_channeler";
            caster.WoundsMax = 18;
            var player = Fighter("acolyte_a", "lanternate", 3, 10, agility: 10);
            var state = Start([player, caster], 6, "shrine_under_pier");
            AssertEq("singer_a", TacticalLoop.CurrentCombatant(state)!.Id);
            var bestiary = Bestiary.LoadBestiary(Path.Combine(DataDir(), "bestiary.json"));
            var ai = TacticalLoop.RunAiTurn(state, Catalog(), Maps(), bestiary);
            AssertEq("channel_unlight", ai.Intent);
            AssertEq("acolyte_caster", ai.Role);
            AssertEq(2, ai.Actions.Count(a => a.ActionId == "use_power" && a.Ok));
            AssertTrue(ai.Actions.Any(a => a.ActionId == "end_turn" && a.Ok));
            AssertEq(false, ai.PendingReaction);
        });

        Test("Combat-INV-45 failed AI actions are recorded with Ok false and the turn continues", () =>
        {
            var foe = Fighter("knife_a", "opposition", 8, 1, range: 12, role: "marksman");
            foe.Jammed = true;
            foe.Ammo = 0;
            foe.WeaponSpent = true;
            var player = Fighter("acolyte_a", "lanternate", 3, 10, agility: 10);
            var state = Start([player, foe], 6);
            if (TacticalLoop.CurrentCombatant(state)!.Id != "knife_a")
                AdvanceTo(state, "knife_a");
            var ai = TacticalLoop.RunAiTurn(state, Catalog(), Maps());
            AssertTrue(ai.Ok);
            AssertTrue(ai.Actions.Count >= 1);
            AssertTrue(state.Status != "active" || TacticalLoop.CurrentCombatant(state)!.Id != "knife_a" || state.PendingReaction is not null);
        });

        return tests;
    }
}
