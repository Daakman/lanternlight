using VesperInquest.Core;

namespace VesperInquest.Tests.Refactor.Entities;

static class EntitiesBestiaryTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var catalog = EntitiesKit.BestiaryCatalog;

        Test("Entities-INV-45 catalog has 20 adversaries, 5 per faction, locked armour order", () =>
        {
            EntitiesKit.Eq(20, catalog.Adversaries.Count);
            foreach (var faction in new[] { "spire_underworld", "hollow_cult", "unlight_horrors", "rogue_mechanisms" })
                EntitiesKit.Eq(5, catalog.Adversaries.Count(a => a.Faction == faction), faction);
            EntitiesKit.Seq(["head", "body", "left_arm", "right_arm", "left_leg", "right_leg"], catalog.ArmourLocations);
            EntitiesKit.Seq(["mel", "mrk", "str", "tgh", "agil", "int", "per", "wp", "prs"], catalog.CharacteristicIds);
            var pack = Bestiary.GetAdversary("gutter_knife_pack", catalog);
            EntitiesKit.Eq("Gutter-Knife Pack", pack.Name);
            EntitiesKit.Eq(10, pack.SwarmMagnitude);
            EntitiesKit.Eq(8, pack.Wounds);
            EntitiesKit.Eq(12, pack.ThreatRating);
            var unknown = EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.GetAdversary("nope", catalog), "unknown_adversary");
            EntitiesKit.Eq("unknown adversary: 'nope'", unknown.Message);
        });

        Test("Entities-INV-45 FilterAdversaries preserves catalog order", () =>
        {
            EntitiesKit.Seq(["gutter_knife_pack"],
                Bestiary.FilterAdversaries(catalog, faction: "spire_underworld", tier: "minion").Select(a => a.Id));
            EntitiesKit.Seq(["gutter_knife_pack", "unlight_initiate", "wisp_stalker", "feral_lumen_drone"],
                Bestiary.FilterAdversaries(catalog, maxThreat: 20).Select(a => a.Id));
            EntitiesKit.Seq(["chem_needle_adept"],
                Bestiary.FilterAdversaries(catalog, aiRole: "sniper").Select(a => a.Id));
        });

        Test("Entities-INV-46 BuildEncounter seed mix, id sort, replacement, and 64 guard", () =>
        {
            EntitiesKit.Eq(120, Bestiary.CalculateEncounterBudget(4, 1, "standard", catalog));
            EntitiesKit.Eq(22, Bestiary.CalculateEncounterBudget(1, 1, "routine", catalog));
            EntitiesKit.Eq(1200, Bestiary.CalculateEncounterBudget(6, 8, "deadly", catalog));
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.CalculateEncounterBudget(0, 1, "standard", catalog), "invalid_party_size");
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.CalculateEncounterBudget(4, 0, "standard", catalog), "invalid_rank");
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.CalculateEncounterBudget(4, 1, "nope", catalog), "invalid_difficulty");

            var built = Bestiary.BuildEncounter(catalog, "spire_underworld", 40, 42);
            EntitiesKit.Seq(["ash_broker_runner", "gutter_knife_pack"], built.AdversaryIds);
            EntitiesKit.Eq(34, built.TotalThreat);
            EntitiesKit.Eq(6, built.RemainingBudget);
            EntitiesKit.Eq(42, built.Seed);

            var cult = Bestiary.BuildEncounter(catalog, "hollow_cult", 80, 7);
            EntitiesKit.Seq(["ash_preacher", "ash_preacher", "ash_preacher"], cult.AdversaryIds);
            EntitiesKit.Eq(72, cult.TotalThreat);
            EntitiesKit.Eq(8, cult.RemainingBudget);

            var empty = Bestiary.BuildEncounter(catalog, "spire_underworld", 0, 42);
            EntitiesKit.Eq(0, empty.AdversaryIds.Count);
            EntitiesKit.Eq(0, empty.RemainingBudget);

            var huge = Bestiary.BuildEncounter(catalog, "spire_underworld", 10000, 42);
            EntitiesKit.Eq(64, huge.AdversaryIds.Count);
            EntitiesKit.Eq(3128, huge.TotalThreat);
            EntitiesKit.Eq(6872, huge.RemainingBudget);
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.BuildEncounter(catalog, "nope", 10, 1), "invalid_faction");
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.BuildEncounter(catalog, "spire_underworld", -1, 1), "invalid_budget");
        });

        Test("Entities-INV-46 EvaluateEncounter ratio milli and role counts start at zero", () =>
        {
            var eval = Bestiary.EvaluateEncounter(catalog, ["gutter_knife_pack", "ash_broker_runner"], 4, 1);
            EntitiesKit.Eq(34, eval.TotalThreat);
            EntitiesKit.Eq(283, eval.BudgetRatioMilli);
            EntitiesKit.Eq(0.283, eval.BudgetRatio);
            EntitiesKit.Eq("routine", eval.DifficultyBand);
            EntitiesKit.Eq(0, eval.MaxFearRating);
            EntitiesKit.Eq(true, eval.HasSwarm);
            EntitiesKit.Eq(120, eval.StandardBudget);
            EntitiesKit.Eq(2, eval.RoleCounts["skirmisher"]);
            EntitiesKit.Eq(0, eval.RoleCounts["bruiser"]);
            EntitiesKit.Eq(0, eval.RoleCounts["controller"]);
            EntitiesKit.Eq(6, eval.RoleCounts.Count);
        });

        Test("Entities-INV-47 SpawnAdversary copies template values and clones collections", () =>
        {
            var template = Bestiary.GetAdversary("gutter_knife_pack", catalog);
            var spawned = Bestiary.SpawnAdversary(template, "pack-1");
            EntitiesKit.Eq("pack-1", spawned.InstanceId);
            EntitiesKit.Eq("gutter_knife_pack", spawned.TemplateId);
            EntitiesKit.Eq(8, spawned.MaxWounds);
            EntitiesKit.Eq(8, spawned.CurrentWounds);
            EntitiesKit.Eq(10, spawned.StartingMagnitude);
            EntitiesKit.Eq(10, spawned.CurrentMagnitude);
            EntitiesKit.Eq(0, spawned.Fatigue);
            EntitiesKit.Eq(false, spawned.Broken);
            spawned.Characteristics["mel"] = 1;
            EntitiesKit.Eq(32, template.Characteristics["mel"]);
            spawned.Weapons[0].Traits.Add("mutated");
            EntitiesKit.True(!template.Weapons[0].Traits.Contains("mutated"));
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.SpawnAdversary(template, ""), "invalid_instance");
        });

        Test("Entities-INV-48 INV-49 swarm blast extra half and dispersed wounds 0", () =>
        {
            var raw = Bestiary.SpawnAdversary(Bestiary.GetAdversary("gutter_knife_pack", catalog), "s1");
            var hit = Bestiary.ApplySwarmDamage(raw, 1, false, catalog);
            EntitiesKit.Eq(9, hit.Magnitude);
            EntitiesKit.Eq(1, hit.MagnitudeLost);
            EntitiesKit.Eq("vast", hit.SizeTier);
            EntitiesKit.Eq(3, hit.BonusDamage);
            EntitiesKit.Eq(90, hit.HealthPercent);
            EntitiesKit.Eq(false, hit.Broken);

            var blastOne = Bestiary.ApplySwarmDamage(
                Bestiary.SpawnAdversary(Bestiary.GetAdversary("gutter_knife_pack", catalog), "s2"), 1, true, catalog);
            EntitiesKit.Eq(2, blastOne.MagnitudeLost, "raw 1 blast becomes raw+1");
            EntitiesKit.Eq(8, blastOne.Magnitude);

            var blastTwo = Bestiary.ApplySwarmDamage(
                Bestiary.SpawnAdversary(Bestiary.GetAdversary("gutter_knife_pack", catalog), "s3"), 2, true, catalog);
            EntitiesKit.Eq(3, blastTwo.MagnitudeLost);
            EntitiesKit.Eq(7, blastTwo.Magnitude);

            var brokenInst = Bestiary.SpawnAdversary(Bestiary.GetAdversary("gutter_knife_pack", catalog), "s4");
            var broken = Bestiary.ApplySwarmDamage(brokenInst, 8, false, catalog);
            EntitiesKit.Eq(2, broken.Magnitude);
            EntitiesKit.Eq(true, broken.Broken);
            EntitiesKit.Eq(20, broken.HealthPercent);
            EntitiesKit.Eq("remnants", broken.SizeTier);
            EntitiesKit.Eq(8, brokenInst.CurrentWounds);

            var goneInst = Bestiary.SpawnAdversary(Bestiary.GetAdversary("gutter_knife_pack", catalog), "s5");
            var gone = Bestiary.ApplySwarmDamage(goneInst, 10, false, catalog);
            EntitiesKit.Eq(0, gone.Magnitude);
            EntitiesKit.Eq(true, gone.Broken);
            EntitiesKit.Eq(true, gone.Dispersed);
            EntitiesKit.Eq("dispersed", gone.SizeTier);
            EntitiesKit.Eq(0, goneInst.CurrentWounds);

            var notSwarm = Bestiary.SpawnAdversary(Bestiary.GetAdversary("ash_broker_runner", catalog), "n1");
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.ApplySwarmDamage(notSwarm, 1, false, catalog), "not_swarm");
            EntitiesKit.ThrowsCode<BestiaryException>(
                () => Bestiary.ApplySwarmDamage(Bestiary.SpawnAdversary(Bestiary.GetAdversary("gutter_knife_pack", catalog), "s6"), -1, false, catalog),
                "invalid_damage");
        });

        Test("Entities-INV-47 ChooseTacticalIntent fallback, low health, and controller no-allies", () =>
        {
            var pack = Bestiary.SpawnAdversary(Bestiary.GetAdversary("gutter_knife_pack", catalog), "i1");
            EntitiesKit.Eq("flank_or_skirmish", Bestiary.ChooseTacticalIntent(pack, "engaged", 1, catalog));
            var runner = Bestiary.SpawnAdversary(Bestiary.GetAdversary("ash_broker_runner", catalog), "i2");
            runner.CurrentWounds = 3;
            EntitiesKit.Eq("flank_or_skirmish", Bestiary.ChooseTacticalIntent(runner, "engaged", 1, catalog));
            runner.CurrentWounds = 2;
            EntitiesKit.Eq("fallback_and_regroup", Bestiary.ChooseTacticalIntent(runner, "engaged", 1, catalog));
            runner.CurrentWounds = 0;
            EntitiesKit.Eq("fallback_and_regroup", Bestiary.ChooseTacticalIntent(runner, "engaged", 1, catalog));

            var preacher = Bestiary.SpawnAdversary(Bestiary.GetAdversary("ash_preacher", catalog), "i3");
            EntitiesKit.Eq("controller", preacher.AiRole);
            EntitiesKit.Eq("hold_and_suppress", Bestiary.ChooseTacticalIntent(preacher, "engaged", 0, catalog));
            EntitiesKit.Eq("rally_or_command", Bestiary.ChooseTacticalIntent(preacher, "engaged", 1, catalog));
            EntitiesKit.Eq("rally_or_command", Bestiary.ChooseTacticalIntent(preacher, "long", 1, catalog));
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.ChooseTacticalIntent(preacher, "nope", 1, catalog), "invalid_distance");
            EntitiesKit.ThrowsCode<BestiaryException>(() => Bestiary.ChooseTacticalIntent(preacher, "engaged", -1, catalog), "invalid_allies");
        });

        return tests;
    }
}
