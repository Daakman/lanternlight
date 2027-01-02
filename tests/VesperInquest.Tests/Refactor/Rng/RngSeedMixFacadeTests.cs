using VesperInquest.Core;

/// <summary>Seed mixes, chargen/bestiary draw order, and FNV facades.</summary>
static class RngSeedMixFacadeTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rng-INV-21 encounter mix is seed XOR Fnv1a32(mapId), and initiative rolls match Die draws", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps();
            var mixed = Mix(1, "pier_nine_warehouse");
            RngRefactorAssert.Eq(3824648319u, mixed);
            var state = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", TwoUnits(), 1, catalog, maps);
            RngRefactorAssert.Eq(10, state.Combatants["acolyte_a"].InitiativeRoll);
            RngRefactorAssert.Eq(3, state.Combatants["mark_a"].InitiativeRoll);
            var rng = new TurnOrderRng(mixed, catalog);
            RngRefactorAssert.Eq(10, rng.Die(10));
            RngRefactorAssert.Eq(3, rng.Die(10));
            RngRefactorAssert.Eq(0, state.Combatants["acolyte_a"].InitiativeReroll);
        });

        Test("Rng-INV-11 initiative side stream uses mapId:id:read_the_room and does not consume encounter draws", () =>
        {
            var catalog = RngRefactorAssert.TurnOrder();
            var maps = TacticalGrid.LoadTacticalMaps();
            var roster = TwoUnits();
            roster[0].Talents = ["read_the_room"];
            var encounter = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, 1, catalog, maps);
            var encounterRng = new TurnOrderRng(Mix(1, "pier_nine_warehouse"), catalog);
            var first = encounterRng.Die(10);
            var second = encounterRng.Die(10);
            RngRefactorAssert.Eq(10, first);
            RngRefactorAssert.Eq(3, second);
            var side = new TurnOrderRng(Mix(1, "pier_nine_warehouse:acolyte_a:read_the_room"), catalog);
            RngRefactorAssert.Eq(895476324u, side.State);
            RngRefactorAssert.Eq(3, side.Die(10));
            RngRefactorAssert.Eq(5, side.Die(10));
            var kept = side.Die(10);
            RngRefactorAssert.Eq(6, kept);
            RngRefactorAssert.Eq(6, encounter.Combatants["acolyte_a"].InitiativeReroll);
            RngRefactorAssert.Eq(Math.Max(first, kept), encounter.Combatants["acolyte_a"].InitiativeRoll);
            var withoutTalent = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", TwoUnits(), 1, catalog, maps);
            var replay = new TurnOrderRng(Mix(1, "pier_nine_warehouse"), catalog);
            RngRefactorAssert.Eq(replay.Die(10), withoutTalent.Combatants["acolyte_a"].InitiativeRoll);
            RngRefactorAssert.Eq(replay.Die(10), withoutTalent.Combatants["mark_a"].InitiativeRoll);
        });

        Test("Rng-INV-22 GenerateRandomAcolyte mixes the name and draws 26 LCG faces in catalog order", () =>
        {
            var catalog = RngRefactorAssert.Chargen();
            var result = CharGen.GenerateRandomAcolyte(catalog, "Acolyte Vale", 42);
            RngRefactorAssert.Eq("ash_hab_stacks", result.Member.HomeworldId);
            RngRefactorAssert.Eq("case_scribe", result.Member.CareerId);
            var dice = (List<int>)result.Summary["dice"]!;
            RngRefactorAssert.Sequence([10, 8, 1, 9, 5, 7, 9, 3, 2, 10, 6, 9, 1, 4, 3, 8, 10, 5], dice, "chargen dice");
            var other = CharGen.GenerateRandomAcolyte(catalog, "Other Name", 42);
            RngRefactorAssert.True(
                other.Member.HomeworldId != result.Member.HomeworldId
                || other.Member.CareerId != result.Member.CareerId
                || !((List<int>)other.Summary["dice"]!).SequenceEqual(dice),
                "name mix must change the chargen stream");
        });

        Test("Rng-INV-22 characteristic rolls seed from (uint)seed without the acolyte name", () =>
        {
            var catalog = RngRefactorAssert.Chargen();
            var rolled = CharGen.RollCharacteristics(catalog, "lantern_archive", seed: 42);
            var dice = (List<int>)rolled["dice"]!;
            RngRefactorAssert.Sequence([3, 1, 6, 3, 4, 1, 5, 2, 9, 10, 9, 5, 7, 9, 6, 1, 2, 10], dice, "seed 42 faces");
            var again = CharGen.RollCharacteristics(catalog, "ash_hab_stacks", seed: 42);
            RngRefactorAssert.True(((List<int>)again["dice"]!).SequenceEqual(dice), "homeworld must not remix the characteristic seed");
            var reroll = CharGen.RollCharacteristics(catalog, "lantern_archive", seed: 42, rerollLowest: true);
            var rerollDice = (List<int>)reroll["reroll_dice"]!;
            RngRefactorAssert.Sequence([10, 9], rerollDice, "reroll continues after 18 faces");
        });

        Test("Rng-INV-23 bestiary budget seed changes with faction, budget, and seed, and BuildEncounter pins the roster", () =>
        {
            var catalog = RngRefactorAssert.BestiaryLive();
            var a = Bestiary.BuildEncounter(catalog, "hollow_cult", 40, 1);
            var b = Bestiary.BuildEncounter(catalog, "hollow_cult", 41, 1);
            var c = Bestiary.BuildEncounter(catalog, "hollow_cult", 40, 2);
            var d = Bestiary.BuildEncounter(catalog, "spire_underworld", 40, 1);
            RngRefactorAssert.True(a.AdversaryIds.SequenceEqual(new[] { "ash_preacher", "unlight_initiate" }),
                string.Join(",", a.AdversaryIds));
            RngRefactorAssert.Eq(35, a.TotalThreat);
            RngRefactorAssert.Eq(5, a.RemainingBudget);
            RngRefactorAssert.True(!a.AdversaryIds.SequenceEqual(b.AdversaryIds) || a.TotalThreat != b.TotalThreat, "budget must remix");
            RngRefactorAssert.True(!a.AdversaryIds.SequenceEqual(c.AdversaryIds) || a.Seed != c.Seed, "seed field stays the caller seed");
            RngRefactorAssert.Eq(2, c.Seed);
            RngRefactorAssert.True(!d.AdversaryIds.SequenceEqual(a.AdversaryIds), "faction must remix");
            var mask = 4294967295u;
            var mix = 2246822519u;
            RngRefactorAssert.Eq(3308721342u, BudgetSeed("hollow_cult", 40, 1, mask, mix));
            RngRefactorAssert.Eq(1529076521u, BudgetSeed("hollow_cult", 41, 1, mask, mix));
            RngRefactorAssert.Eq(3308721341u, BudgetSeed("hollow_cult", 40, 2, mask, mix));
            RngRefactorAssert.Eq(1735295730u, BudgetSeed("spire_underworld", 40, 1, mask, mix));
        });

        Test("Rng-INV-24 downtime cycle seed mix includes cycle_mix and affliction XOR", () =>
        {
            RngRefactorAssert.Eq(1771169614u, CycleSeed(1, "emberreach", 0));
            RngRefactorAssert.Eq(3967429945u, CycleSeed(1, "emberreach", 1));
            RngRefactorAssert.Eq(1648784288u, CycleSeed(1, "emberreach", 2));
            RngRefactorAssert.Eq(3525356632u, CycleSeed(1, "emberreach", 0) ^ Lcg.Fnv1a32("emberreach:0:affliction"));
            RngRefactorAssert.Eq(233908974u, CycleSeed(1, "emberreach", 1) ^ Lcg.Fnv1a32("emberreach:1:affliction"));
            var catalog = RngRefactorAssert.DowntimeCatalogLive();
            var cycle0 = new LcgRng(unchecked((int)CycleSeed(1, "emberreach", 0)), catalog);
            var cycle1 = new LcgRng(unchecked((int)CycleSeed(1, "emberreach", 1)), catalog);
            RngRefactorAssert.True(cycle0.RandInt(1, 100) != cycle1.RandInt(1, 100) || cycle0.State != cycle1.State,
                "cycle change must produce a different downtime stream");
            var affliction = new LcgRng(unchecked((int)(CycleSeed(1, "emberreach", 0) ^ Lcg.Fnv1a32("emberreach:0:affliction"))), catalog);
            var fresh = new LcgRng(unchecked((int)CycleSeed(1, "emberreach", 0)), catalog);
            RngRefactorAssert.True(affliction.State != fresh.State, "affliction seed is cycle XOR FNV label");
        });

        Test("Rng-INV-31 Fnv1a32 facades match Lcg.Fnv1a32 when catalogs are supplied", () =>
        {
            var turn = RngRefactorAssert.TurnOrder();
            var chargen = RngRefactorAssert.Chargen();
            var bestiary = RngRefactorAssert.BestiaryLive();
            var downtime = RngRefactorAssert.DowntimeCatalogLive();
            foreach (var text in new[] { "", "a", "pier_nine_warehouse", "Acolyte Vale", "hollow_cult", "emberreach" })
            {
                var expected = Lcg.Fnv1a32(text);
                RngRefactorAssert.Eq(expected, TacticalLoop.Fnv1a32(text, turn), "TacticalLoop " + text);
                RngRefactorAssert.Eq(expected, CharGen.Fnv1a32(text, chargen), "CharGen " + text);
                RngRefactorAssert.Eq(expected, Bestiary.Fnv1a32(text, bestiary), "Bestiary " + text);
                RngRefactorAssert.Eq(expected, Downtime.Fnv1a32(text, downtime), "Downtime " + text);
            }
            RngRefactorAssert.Eq(Lcg.LcgNext(42u), TacticalLoop.LcgNext(42u, turn));
            RngRefactorAssert.Eq(Lcg.LcgNext(42u), TacticalLoop.LcgNext(42L, turn));
            RngRefactorAssert.Eq(Lcg.LcgNext(42u), CharGen.LcgNext(42u, chargen));
            RngRefactorAssert.Eq(Lcg.LcgNext(42u), Bestiary.LcgNext(42u, bestiary));
            RngRefactorAssert.Eq(Lcg.LcgNext(42u), Downtime.LcgNext(42u, downtime));
            RngRefactorAssert.Eq(unchecked((int)Lcg.LcgNext(42u)), Downtime.LcgNext(42, downtime));
            RngRefactorAssert.Eq(4294967295u, TacticalLoop.LcgMask(turn));
        });

        Test("Rng-INV-20 facade LcgNext ignores catalog constants and calls Lcg.LcgNext", () =>
        {
            RngRefactorAssert.Eq(1083814273u, TacticalLoop.LcgNext(42u, RngRefactorAssert.TurnOrder()));
            RngRefactorAssert.Eq(1013904223u, CharGen.LcgNext(0u, RngRefactorAssert.Chargen()));
        });

        return tests;
    }

    static uint Mix(int seed, string mapId) =>
        (((uint)seed) ^ Lcg.Fnv1a32(mapId));

    static uint BudgetSeed(string faction, int budget, int seed, uint mask, uint mix)
    {
        var mixed = ((uint)seed & mask) ^ Lcg.Fnv1a32(faction);
        mixed ^= (((uint)budget & mask) * mix) & mask;
        return mixed & mask;
    }

    static uint CycleSeed(int hubSeed, string campaignId, int cycle)
    {
        const uint mask = 4294967295u;
        const uint cycleMix = 2246822519u;
        var mixed = ((uint)hubSeed & mask) ^ Lcg.Fnv1a32(campaignId);
        mixed ^= (((uint)cycle & mask) * cycleMix) & mask;
        return mixed & mask;
    }

    static List<LoopCombatant> TwoUnits() =>
    [
        new LoopCombatant
        {
            Id = "acolyte_a", Faction = "lanternate", Agility = 40, Melee = 40, Marksmanship = 99, Tgh = 35,
            Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 4,
            WeaponPen = 0, WeaponRange = 24, WeaponClip = 10, Ammo = 10, ReloadActions = 1,
            X = 3, Y = 5, Facing = "n",
        },
        new LoopCombatant
        {
            Id = "mark_a", Faction = "opposition", Agility = 20, Melee = 20, Marksmanship = 20, Tgh = 11,
            Wounds = 40, WoundsMax = 40, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 0,
            WeaponPen = 0, WeaponRange = 1, X = 3, Y = 2, Facing = "s",
        },
    ];
}
