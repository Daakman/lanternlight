using VesperInquest.Core;
using static SessionHarness;

/// <summary>Shell d100, ForcedRoll/ForcedTarget, assistants, reroll sparks, covert lead target.</summary>
static class SessionRngCaseTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Session-INV-09 B08 preserved bug B08, fix later: seed 42 omen then one-draw shell d100 is 23, not Dice 24", () =>
        {
            var shell = Fresh();
            shell.StartNewCampaign();
            shell.SetCharGenName("Acolyte Vale");
            Hold(shell.AdvanceCharGen(), shell.LastError);
            shell.SelectHomeworld("lantern_archive");
            Hold(shell.AdvanceCharGen(), shell.LastError);
            shell.SelectBackground("archive_copyist");
            Hold(shell.AdvanceCharGen(), shell.LastError);
            shell.SelectCareer("case_scribe");
            Hold(shell.AdvanceCharGen(), shell.LastError);
            shell.SetStatMode("rolled");
            shell.RollCharacteristics();
            Hold(shell.AdvanceCharGen(), shell.LastError);
            var gen = shell.CharGenScreen();
            shell.SelectSkill(gen.Skills[0].Id);
            shell.SelectTalent(gen.Talents[0].Id);
            Hold(shell.AdvanceCharGen(), shell.LastError);
            shell.RollOmenPackage();
            Pin("Wounds 2, Lantern-Sparks 1, omen 58.", shell.LastMessage);
            Hold(shell.AdvanceCharGen(), shell.LastError);
            shell.SelectLoadout("enforcer_kit");
            Hold(shell.AdvanceCharGen(), shell.LastError);
            Hold(shell.FinishCharGen(), shell.LastError);
            var stream = AfterOmen(42);
            Pin(23, stream.D100());
            var dice = AfterOmen(42);
            Pin(24, dice.DiceD100());
            Hold(shell.ChooseCase("take_bren_along"), shell.LastError);
            WalkToPierQuiet(shell);
            var lead = shell.Party!.Members[0].Snapshot;
            Pin(33, shell.SkillTarget(lead, "per", "awareness", covert: true));
            shell.ForcedTarget = 23;
            Hold(shell.ChooseCase("search_pilings"), shell.LastError);
            Hold(!shell.Case().PendingReroll);
            Hold(shell.Case().Clues.Contains("Ash-Stain on the Pilings"));
            Pin("You hang from the wet timber until the grey tide-line warms under your glove. The ash clings like a fingerprint and does not wash. The pilings have kept a stain the river was meant to take. A clue settles into the case file: Ash-Stain on the Pilings.", shell.LastMessage);

            var two = Fresh();
            ReadyCase(two);
            WalkToPierQuiet(two);
            two.ForcedTarget = 23;
            two.ForcedRoll = 24;
            Hold(two.ChooseCase("search_pilings"), two.LastError);
            Hold(two.Case().PendingReroll);
            Pin(0, two.Case().Clues.Count);
        });

        Test("Session-INV-09 INV-36 dialogue Bren and view builds draw nothing on the Shell stream", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            Hold(shell.ChooseCase("dialogue:open:Magister Ivelle"), shell.LastError);
            _ = shell.Case();
            Hold(shell.ChooseCase("dialogue:close"), shell.LastError);
            _ = shell.HubLeadChoices();
            WalkToPierQuiet(shell);
            shell.ForcedTarget = 23;
            Hold(shell.ChooseCase("search_pilings"), shell.LastError);
            Hold(!shell.Case().PendingReroll);
            Hold(shell.Case().Clues.Contains("Ash-Stain on the Pilings"));
        });

        Test("Session-INV-10 INV-11 ForcedRoll suppresses the Shell draw; ForcedTarget replaces the case target", () =>
        {
            var forced = Fresh();
            ReadyCase(forced);
            WalkToPierQuiet(forced);
            forced.ForcedRoll = 1;
            Hold(forced.ChooseCase("search_pilings"), forced.LastError);
            Pin<int?>(null, forced.ForcedRoll);
            Pin<int?>(null, forced.ForcedTarget);
            forced.ForcedTarget = 23;
            Hold(forced.ChooseCase("question_haulers"), forced.LastError);
            Hold(!forced.Case().PendingReroll);
            Hold(forced.Case().Clues.Contains("Hauler's Whisper"));

            var consumed = Fresh();
            ReadyCase(consumed);
            WalkToPierQuiet(consumed);
            Hold(consumed.ChooseCase("search_pilings"), consumed.LastError);
            consumed.ForcedTarget = 23;
            Hold(consumed.ChooseCase("question_haulers"), consumed.LastError);
            Hold(consumed.Case().PendingReroll);

            var target = Fresh();
            ReadyCase(target);
            WalkToPierQuiet(target);
            target.ForcedTarget = 1;
            target.ForcedRoll = 2;
            Hold(target.ChooseCase("search_pilings"), target.LastError);
            Hold(target.Case().PendingReroll);
            Pin<int?>(null, target.ForcedRoll);
            Pin<int?>(null, target.ForcedTarget);
        });

        Test("Session-INV-10 INV-11 rejected choice leaves ForcedRoll and ForcedTarget; skill check clears both", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            shell.ForcedRoll = 17;
            shell.ForcedTarget = 40;
            Hold(!shell.ChooseCase("no_such_choice"));
            Pin(17, shell.ForcedRoll);
            Pin(40, shell.ForcedTarget);
            Hold(shell.ChooseCase("depart_for_pier_nine"), shell.LastError);
            Pin<int?>(null, shell.ForcedRoll);
            Pin<int?>(null, shell.ForcedTarget);
        });

        Test("Session-INV-10 table: case skill boundaries 1, target, target+1, 100", () =>
        {
            foreach (var (roll, success) in new (int Roll, bool Success)[] { (1, true), (33, true), (34, false), (100, false) })
            {
                var shell = Fresh();
                ReadyCase(shell);
                WalkToPierQuiet(shell);
                Pin(33, shell.SkillTarget(shell.Party!.Members[0].Snapshot, "per", "awareness", covert: true));
                shell.ForcedRoll = roll;
                Hold(shell.ChooseCase("search_pilings"), $"roll {roll}: {shell.LastError}");
                Pin(!success, shell.Case().PendingReroll, $"roll {roll} pending");
                Pin(success, shell.Case().Clues.Contains("Ash-Stain on the Pilings"), $"roll {roll} clue");
            }
        });

        Test("Session-INV-10 degree edges: dramatic success needs margin 10; 100 always fails", () =>
        {
            var dramatic = Dice.ResolveTest(23, 33);
            Hold(dramatic.Success);
            Hold(dramatic.DramaticSuccess);
            Pin(1, dramatic.DegreesOfSuccess);
            var near = Dice.ResolveTest(33, 33);
            Hold(near.Success);
            Hold(!near.DramaticSuccess);
            Pin(0, near.DegreesOfSuccess);
            var miss = Dice.ResolveTest(34, 33);
            Hold(!miss.Success);
            Hold(!miss.DramaticFailure);
            var critFail = Dice.ResolveTest(100, 100);
            Hold(!critFail.Success);
            Hold(critFail.CriticalFailure);
            var critOk = Dice.ResolveTest(1, 1);
            Hold(critOk.Success);
            Hold(critOk.CriticalSuccess);

            var shell = Fresh();
            ReadyCase(shell);
            WalkToPierQuiet(shell);
            shell.ForcedTarget = 33;
            shell.ForcedRoll = 23;
            Hold(shell.ChooseCase("search_pilings"), shell.LastError);
            Hold(!shell.Case().PendingReroll);
        });

        Test("Session-INV-12 preserved bug B25, fix later: case reroll decrements SparksCurrent directly", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            WalkToPierQuiet(shell);
            var lead = shell.Party!.Members[0].Snapshot;
            Pin(2, lead.SparksCurrent);
            Pin(2, lead.SparksMax);
            shell.ForcedRoll = 100;
            Hold(shell.ChooseCase("search_pilings"), shell.LastError);
            Hold(shell.Case().PendingReroll);
            Pin(2, lead.SparksCurrent);
            Hold(shell.LastMessage.Contains("Spend a Lantern-Spark to reroll Search the pilings for ash that should have washed away."));
            shell.ForcedRoll = 1;
            Hold(shell.ChooseCase("reroll:search_pilings"), shell.LastError);
            Pin(1, lead.SparksCurrent);
            Pin(2, lead.SparksMax);
            Hold(!shell.Case().PendingReroll);
            Hold(shell.Case().Clues.Contains("Ash-Stain on the Pilings"));
            Pin(1, shell.Case().LanternSparks);
        });

        Test("Session-INV-13 preserved bug B21, fix later: assistants cap at 2 even with three qualified helpers", () =>
        {
            var none = Fresh();
            ReadyCase(none);
            WalkToPierQuiet(none);
            Pin(0, none.Party!.MemberById(GameShell.CompanionBrenId)!.Snapshot.Skills.GetValueOrDefault("awareness"));
            none.ForcedTarget = 33;
            none.ForcedRoll = 34;
            Hold(none.ChooseCase("search_pilings"), none.LastError);
            Hold(none.Case().PendingReroll);

            var capped = Fresh();
            ReadyCase(capped);
            WalkToPierQuiet(capped);
            capped.Party!.MemberById(GameShell.CompanionBrenId)!.Snapshot.Skills["awareness"] = 10;
            for (var i = 0; i < 2; i++)
            {
                var extra = new MemberSnapshot
                {
                    Name = "Helper " + i,
                    Characteristics = new Dictionary<string, int>(capped.Party.Members[0].Snapshot.Characteristics),
                    Skills = new Dictionary<string, int> { ["awareness"] = 10 },
                    MaxWounds = 10,
                    Wounds = 10,
                };
                Party.AddMember(capped.Party, new PartyMember
                {
                    Id = "helper_" + i,
                    Name = extra.Name,
                    Role = "case_scribe",
                    Active = true,
                    Snapshot = extra,
                });
            }
            Pin(4, capped.Party.Members.Count);
            capped.ForcedTarget = 33;
            capped.ForcedRoll = 53;
            Hold(capped.ChooseCase("search_pilings"), capped.LastError);
            Hold(!capped.Case().PendingReroll);
            Hold(capped.Case().Clues.Contains("Ash-Stain on the Pilings"));

            var over = Fresh();
            ReadyCase(over);
            WalkToPierQuiet(over);
            over.Party!.MemberById(GameShell.CompanionBrenId)!.Snapshot.Skills["awareness"] = 10;
            for (var i = 0; i < 2; i++)
            {
                var extra = new MemberSnapshot
                {
                    Name = "Helper " + i,
                    Skills = new Dictionary<string, int> { ["awareness"] = 10 },
                    MaxWounds = 10,
                    Wounds = 10,
                };
                Party.AddMember(over.Party, new PartyMember
                {
                    Id = "helper_" + i,
                    Name = extra.Name,
                    Role = "case_scribe",
                    Active = true,
                    Snapshot = extra,
                });
            }
            over.ForcedTarget = 33;
            over.ForcedRoll = 54;
            Hold(over.ChooseCase("search_pilings"), over.LastError);
            Hold(over.Case().PendingReroll);
        });

        Test("Session-INV-31 LeadTarget is covert unless loud_arrival, observed at Heat 5", () =>
        {
            var quiet = Fresh();
            ReadyCase(quiet);
            WalkToPierQuiet(quiet);
            quiet.CampaignState!.Hub.Heat = 5;
            var lead = quiet.Party!.Members[0].Snapshot;
            var covert = quiet.SkillTarget(lead, "per", "awareness", covert: true);
            var loud = quiet.SkillTarget(lead, "per", "awareness", covert: false);
            Pin(23, covert);
            Pin(33, loud);
            quiet.ForcedRoll = 33;
            Hold(quiet.ChooseCase("search_pilings"), quiet.LastError);
            Hold(quiet.Case().PendingReroll);

            var noisy = Fresh();
            ReadyCase(noisy);
            Hold(noisy.ChooseCase("depart_for_pier_nine"), noisy.LastError);
            Hold(noisy.ChooseCase("demand_escort"), noisy.LastError);
            Hold(noisy.CampaignState!.CaseState!.Flags.Contains("loud_arrival"));
            noisy.CampaignState.Hub.Heat = 5;
            var nlead = noisy.Party!.Members[0].Snapshot;
            Pin(23, noisy.SkillTarget(nlead, "per", "awareness", covert: true));
            Pin(33, noisy.SkillTarget(nlead, "per", "awareness", covert: false));
            noisy.ForcedRoll = 33;
            Hold(noisy.ChooseCase("search_pilings"), noisy.LastError);
            Hold(!noisy.Case().PendingReroll);
        });

        Test("Session-INV-09 requisition consumes two Dice d100 draws on the Shell stream", () =>
        {
            var shell = Fresh();
            ReadyCase(shell);
            shell.OpenHub();
            shell.OpenRequisition();
            Hold(!shell.RequisitionItem("hooded_lantern"));
            Pin("Acolyte Vale is refused Hooded Lantern.", shell.LastMessage);
            shell.CloseRequisition();
            shell.LeaveSafehouse();
            WalkToPierQuiet(shell);
            var stream = AfterOmen(42);
            stream.DiceD100();
            Pin(3, stream.D100());
            shell.ForcedTarget = 3;
            Hold(shell.ChooseCase("search_pilings"), shell.LastError);
            Hold(!shell.Case().PendingReroll);
        });

        return tests;
    }
}
