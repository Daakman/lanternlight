using VesperInquest.Core;

static class RulesDiceTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Rules-INV-01 ResolveTest rejects rolls outside 1..100 and leaves target unclamped", () =>
        {
            var low = RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.ResolveTest(0, 50));
            RulesHarness.Eq("roll", low.ParamName);
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.ResolveTest(101, 50));
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.ResolveTest(-1, 50));
            var unclamped = Dice.ResolveTest(50, 200);
            RulesHarness.Eq(200, unclamped.Target);
            RulesHarness.True(unclamped.Success, "roll 50 vs unclamped 200 succeeds");
            var negative = Dice.ResolveTest(2, -10);
            RulesHarness.Eq(-10, negative.Target);
            RulesHarness.True(!negative.Success, "roll 2 vs target -10 fails");
        });

        Test("Rules-INV-02 Rules-INV-03 natural 1 always succeeds and 100 always fails", () =>
        {
            foreach (var target in new[] { -10, 0, 1, 50, 100, 120 })
            {
                var one = Dice.ResolveTest(1, target);
                RulesHarness.True(one.Success && one.CriticalSuccess && !one.CriticalFailure, $"01 vs {target}");
                var hundred = Dice.ResolveTest(100, target);
                RulesHarness.True(!hundred.Success && hundred.CriticalFailure && !hundred.CriticalSuccess, $"100 vs {target}");
            }
            RulesHarness.True(Dice.ResolveTest(50, 50).Success, "roll == target succeeds");
            RulesHarness.True(!Dice.ResolveTest(51, 50).Success, "roll == target+1 fails");
        });

        Test("Rules-INV-04 degrees are floored tens of the margin and zero on the opposite outcome", () =>
        {
            var table = new (int Roll, int Target, int Dos, int Dof)[]
            {
                (1, 50, 4, 0), (2, 50, 4, 0), (40, 50, 1, 0), (41, 50, 0, 0),
                (50, 50, 0, 0), (51, 50, 0, 0), (60, 50, 0, 1), (61, 50, 0, 1),
                (99, 50, 0, 4), (100, 50, 0, 5), (1, 0, 0, 0), (100, 120, 0, 0),
                (30, 50, 2, 0), (70, 50, 0, 2), (11, 10, 0, 0),
            };
            foreach (var row in table)
            {
                var result = Dice.ResolveTest(row.Roll, row.Target);
                RulesHarness.Eq(row.Dos, result.DegreesOfSuccess, $"DoS {row.Roll} vs {row.Target}");
                RulesHarness.Eq(row.Dof, result.DegreesOfFailure, $"DoF {row.Roll} vs {row.Target}");
                RulesHarness.Eq(row.Target - row.Roll, result.Margin, "margin");
            }
        });

        Test("Rules-INV-05 dramatic success and failure need a margin of 10; crit with margin 0 is not dramatic", () =>
        {
            RulesHarness.True(Dice.ResolveTest(40, 50).DramaticSuccess, "margin 10 dramatic success");
            RulesHarness.True(!Dice.ResolveTest(41, 50).DramaticSuccess, "margin 9 is not dramatic");
            RulesHarness.True(Dice.ResolveTest(60, 50).DramaticFailure, "margin 10 dramatic failure");
            RulesHarness.True(!Dice.ResolveTest(59, 50).DramaticFailure, "margin 9 is not dramatic failure");
            var crit = Dice.ResolveTest(1, 1);
            RulesHarness.True(crit.Success && crit.CriticalSuccess && !crit.DramaticSuccess, "01 vs 1 margin 0");
            var fail = Dice.ResolveTest(100, 100);
            RulesHarness.True(!fail.Success && fail.CriticalFailure && !fail.DramaticFailure, "100 vs 100 margin 0");
            RulesHarness.True(Dice.ResolveTest(1, 11).DramaticSuccess, "01 vs 11 margin 10");
            RulesHarness.True(Dice.ResolveTest(100, 90).DramaticFailure, "100 vs 90 margin 10");
        });

        Test("Rules-INV-06 B08 preserved bug RollD100 draws tens then units; 0 then 10 is 10; 9 then 10 is 100", () =>
        {
            var stub = RulesHarness.Stub(0, 1);
            RulesHarness.Eq(1, Dice.RollD100(stub));
            RulesHarness.Eq(2, stub.Draws);
            RulesHarness.Seq(new[] { (0, 9), (1, 10) }, stub.Log.Select(d => (d.Min, d.Max)), "draw ranges");
            RulesHarness.Eq(10, Dice.RollD100(RulesHarness.Stub(0, 10)));
            RulesHarness.Eq(100, Dice.RollD100(RulesHarness.Stub(9, 10)));
            RulesHarness.Eq(47, Dice.RollD100(RulesHarness.Stub(4, 7)));
            RulesHarness.Eq(90, Dice.RollD100(RulesHarness.Stub(8, 10)));
            var test = RulesHarness.Stub(4, 7);
            var rolled = Dice.RollTest(test, 50);
            RulesHarness.Eq(47, rolled.Roll);
            RulesHarness.True(rolled.Success, "47 vs 50");
            RulesHarness.Eq(2, test.Draws);
        });

        Test("Rules-INV-07 RollDie throws below 2 sides and otherwise draws once in 1..sides", () =>
        {
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.RollDie(RulesHarness.Stub(1), 1));
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.RollDie(RulesHarness.Stub(1), 0));
            var stub = RulesHarness.Stub(7);
            RulesHarness.Eq(7, Dice.RollDie(stub, 10));
            RulesHarness.Eq(1, stub.Draws);
            RulesHarness.Eq((1, 10, 7), stub.Log[0]);
        });

        Test("Rules-INV-08 Dice.CharacteristicBonus throws below 1 and uses (value-1)/10", () =>
        {
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.CharacteristicBonus(0));
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.CharacteristicBonus(-3));
            RulesHarness.Eq(0, Dice.CharacteristicBonus(1));
            RulesHarness.Eq(0, Dice.CharacteristicBonus(10));
            RulesHarness.Eq(1, Dice.CharacteristicBonus(11));
            RulesHarness.Eq(4, Dice.CharacteristicBonus(45));
            RulesHarness.Eq(9, Dice.CharacteristicBonus(100));
        });

        Test("Rules-INV-09 Dice.RollDamage trims, rolls count dice, adds modifier, and keeps the original expression in the error", () =>
        {
            var stub = RulesHarness.Stub(7);
            RulesHarness.Eq(10, Dice.RollDamage(stub, " 1d10+3 "));
            RulesHarness.Eq(1, stub.Draws);
            RulesHarness.Eq(11, Dice.RollDamage(RulesHarness.Stub(2, 9), "2d10"));
            RulesHarness.Eq(4, Dice.RollDamage(RulesHarness.Stub(5), "1d10-1"));
            var bad = RulesHarness.Throws<FormatException>(() => Dice.RollDamage(RulesHarness.Stub(1), " banana "));
            RulesHarness.Eq("bad damage expression: ' banana '", bad.Message);
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.RollDamage(RulesHarness.Stub(1), "1d1"));
        });

        Test("Rules-INV-10 B39 preserved bug three damage parsers keep distinct exception types and messages", () =>
        {
            RulesHarness.Eq(8, Dice.RollDamage(RulesHarness.Stub(5), "1d10+3"));
            RulesHarness.Eq(8, Powers.RollExpression(RulesHarness.Stub(5), " 1d10+3 "));
            var dice = RulesHarness.Throws<FormatException>(() => Dice.RollDamage(RulesHarness.Stub(1), "nope"));
            RulesHarness.Eq("bad damage expression: 'nope'", dice.Message);
            var powers = RulesHarness.Throws<ArgumentException>(() => Powers.RollExpression(RulesHarness.Stub(1), "nope"));
            RulesHarness.Eq("bad dice expression: 'nope'", powers.Message.Split(" (Parameter")[0]);
            var dir = RulesHarness.CopyDataDir();
            try
            {
                var path = Path.Combine(dir, "conditions.json");
                File.WriteAllText(path, File.ReadAllText(path).Replace("\"damage\": \"1d10\"", "\"damage\": \" 1d10\""));
                var data = GameData.LoadFromDirectory(dir);
                var sheet = RulesHarness.Sheet();
                Conditions.ApplyCondition(sheet, "burning", data);
                var cond = RulesHarness.Throws<FormatException>(() => Conditions.TickConditions(RulesHarness.Stub(4), sheet, data));
                RulesHarness.Eq("bad damage expression ' 1d10'", cond.Message);
            }
            finally { Directory.Delete(dir, true); }
        });

        Test("Rules-INV-58 B38 preserved bug TacticalLoop.CharacteristicBonus throws TacticalLoopException invalid_characteristic", () =>
        {
            var ex = RulesHarness.ThrowsCode(() => TacticalLoop.CharacteristicBonus(0), "invalid_characteristic");
            RulesHarness.True(ex.Message.Contains("characteristic must be an integer >= 1"), ex.Message);
            RulesHarness.Eq(0, TacticalLoop.CharacteristicBonus(1));
            RulesHarness.Eq(1, TacticalLoop.CharacteristicBonus(11));
            RulesHarness.Throws<ArgumentOutOfRangeException>(() => Dice.CharacteristicBonus(0));
        });

        return tests;
    }
}
