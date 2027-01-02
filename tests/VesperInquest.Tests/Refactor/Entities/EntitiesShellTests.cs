using VesperInquest.Core;

namespace VesperInquest.Tests.Refactor.Entities;

static class EntitiesShellTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Entities-INV-50 chargen wizard strings, default name, and omen package once; INV-39", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            shell.StartNewCampaign();
            EntitiesKit.Eq(ShellScreen.CharGen, shell.Screen);
            EntitiesKit.Eq("Magister Ivelle waits on a name.", shell.LastMessage);
            var view = shell.CharGenScreen();
            EntitiesKit.Eq("Acolyte Vale", view.Name);
            EntitiesKit.Eq(0, view.Step);
            EntitiesKit.Eq("Name", view.StepName);
            EntitiesKit.Eq("The Magister may assign other acolytes to your retinue as deemed necessary.", view.RetinueNote);
            EntitiesKit.Eq(
                "Baseline Lanternate issue from homeworld, background, and career stays in the kit beside the loadout you choose.",
                view.BaselineGearNote);

            shell.SetCharGenName("   ");
            EntitiesKit.Eq(false, shell.AdvanceCharGen());
            EntitiesKit.Eq("complete this step first", shell.LastError);
            shell.RollCharacteristics();
            EntitiesKit.Eq("choose a homeworld first", shell.LastError);
            shell.AddCompanion();
            EntitiesKit.Eq("create the lead acolyte first", shell.LastError);

            shell.SetCharGenName("Acolyte Vale");
            EntitiesKit.Eq(true, shell.AdvanceCharGen());
            shell.SelectHomeworld("lantern_archive");
            EntitiesKit.Eq(true, shell.AdvanceCharGen());
            shell.SelectBackground("archive_copyist");
            EntitiesKit.Eq(true, shell.AdvanceCharGen());
            shell.SelectCareer("case_scribe");
            EntitiesKit.Eq(true, shell.AdvanceCharGen());
            shell.SetStatMode("rolled");
            shell.RollCharacteristics();
            EntitiesKit.Eq("Characteristics rolled.", shell.LastMessage);
            view = shell.CharGenScreen();
            EntitiesKit.Eq(28, view.Characteristics["mel"]);
            EntitiesKit.Eq(17, view.Characteristics["str"]);
            EntitiesKit.Eq(35, view.Characteristics["int"]);
            EntitiesKit.Eq(true, shell.AdvanceCharGen());
            view = shell.CharGenScreen();
            EntitiesKit.Eq("lore_hollow", view.Skills[0].Id);
            EntitiesKit.Eq("sharp_watch", view.Talents[0].Id);
            shell.SelectSkill(view.Skills[0].Id);
            shell.SelectTalent(view.Talents[0].Id);
            EntitiesKit.Eq(true, shell.AdvanceCharGen());
            shell.RollOmenPackage();
            EntitiesKit.Eq("Wounds 2, Lantern-Sparks 1, omen 58.", shell.LastMessage);
            view = shell.CharGenScreen();
            EntitiesKit.Eq(2, view.WoundsRoll);
            EntitiesKit.Eq(1, view.SparksRoll);
            EntitiesKit.Eq(58, view.OmenRoll);
            EntitiesKit.Eq("Uneasy Hands", view.OmenName);
            EntitiesKit.Eq(false, view.CanRollOmenPackage);
            shell.RollOmenPackage();
            EntitiesKit.Eq("Wounds, Lantern-Sparks, and omen can each be rolled only once.", shell.LastError);
            EntitiesKit.Eq(58, shell.CharGenScreen().OmenRoll, "second omen call does not redraw");
            EntitiesKit.Eq(true, shell.AdvanceCharGen());
            shell.SelectLoadout("enforcer_kit");
            EntitiesKit.Eq(true, shell.AdvanceCharGen());
            view = shell.CharGenScreen();
            EntitiesKit.Eq(8, view.Step);
            EntitiesKit.Eq("Retinue", view.StepName);
            EntitiesKit.Eq(true, view.CanFinish);
            EntitiesKit.Eq("acolyte_vale_1", view.Recruits[0].Id);
            EntitiesKit.Eq(9, view.Recruits[0].MaxWounds);
            shell.AddCompanion();
            EntitiesKit.Eq(
                "companions join after they are introduced in the case, starting with Acolyte Bren at the Magister's briefing",
                shell.LastError);
            shell.BackCharGen();
            EntitiesKit.Eq(7, shell.CharGenScreen().Step);
            shell.BackCharGen();
            EntitiesKit.Eq(6, shell.CharGenScreen().Step);
        });

        Test("Entities-INV-50 INV-51 INV-52 INV-53 FinishCharGen party, seals, ids, and field-issue no-op", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            EntitiesKit.WalkWizard(shell);
            EntitiesKit.Eq(true, shell.FinishCharGen());
            EntitiesKit.Eq(ShellScreen.Case, shell.Screen);
            EntitiesKit.Eq("The Emberreach Arc opens in the Magister's Study.", shell.LastMessage);
            EntitiesKit.Eq("", shell.LastError);
            var party = shell.Party!;
            EntitiesKit.Eq(4, party.MaxSize);
            EntitiesKit.Eq("Emberreach retinue", party.Notes);
            EntitiesKit.Eq(1, party.Seals);
            EntitiesKit.Eq("acolyte_vale_1", party.Members[0].Id);
            EntitiesKit.Eq("case_scribe", party.Members[0].Role);
            EntitiesKit.Eq("front", party.Members[0].FormationSlot);
            var snap = party.Members[0].Snapshot;
            EntitiesKit.Eq(9, snap.MaxWounds);
            EntitiesKit.Eq(9, snap.Wounds);
            EntitiesKit.Eq(28, snap.Characteristics["mel"]);
            EntitiesKit.Eq(40, snap.Characteristics["int"]);
            EntitiesKit.Eq(28, snap.Characteristics["agil"]);
            EntitiesKit.Eq("enforcer_rifle", snap.EquippedWeapon);
            EntitiesKit.Seq(["padded_hab_vest"], snap.EquippedArmour);
            EntitiesKit.Eq(3, snap.ConsumableUses["field_apothecary_kit"]);
            EntitiesKit.Seq(
                ["case_ledger", "far_glass", "enforcer_rifle", "combat_stick", "padded_hab_vest", "field_apothecary_kit"],
                snap.Gear);
            EntitiesKit.Eq("Case-Scribe", snap.CareerRankTitle);
            EntitiesKit.Eq(false, shell.FinishCharGen());
            EntitiesKit.Eq("character creation is already finished", shell.LastError);
        });

        Test("Entities-INV-52 recruit slug replaces non-alphanumerics; empty slug becomes acolyte", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            EntitiesKit.WalkWizard(shell, name: "Vale-9!");
            EntitiesKit.Eq("vale_9_1", shell.CharGenScreen().Recruits[0].Id);
            var blank = EntitiesKit.FreshShell(7);
            EntitiesKit.WalkWizard(blank, name: "!!!");
            EntitiesKit.Eq("acolyte_1", blank.CharGenScreen().Recruits[0].Id);
        });

        Test("Entities-INV-51 chapel_candle starting_seals 0 still finishes with 1 seal", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            EntitiesKit.WalkWizard(shell, background: "chapel_candle", career: "lanternate_watcher");
            EntitiesKit.Eq(true, shell.FinishCharGen(), shell.LastError);
            EntitiesKit.Eq(1, shell.Party!.Seals);
        });

        Test("Entities-INV-35 wizard point-buy reset fills 8s then leftover on mel; clamp 0..15", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            shell.StartNewCampaign();
            shell.SetCharGenName("Acolyte Vale");
            shell.AdvanceCharGen();
            shell.SelectHomeworld("ash_hab_stacks");
            shell.AdvanceCharGen();
            shell.SelectBackground("dock_clerk");
            shell.AdvanceCharGen();
            shell.SelectCareer("lanternate_watcher");
            shell.AdvanceCharGen();
            shell.SetStatMode("point_buy");
            var view = shell.CharGenScreen();
            EntitiesKit.Eq(0, view.PointBuyRemaining);
            EntitiesKit.Eq(8, view.PointBuy["mel"]);
            EntitiesKit.Eq(4, view.PointBuy["wp"]);
            EntitiesKit.Eq(0, view.PointBuy["prs"]);
            shell.SetPointBuy("mel", 8);
            view = shell.CharGenScreen();
            EntitiesKit.Eq(33, view.Characteristics["mel"]);
            EntitiesKit.Eq(28, view.Characteristics["tgh"]);
            shell.SetPointBuy("mel", 99);
            EntitiesKit.Eq(15, shell.CharGenScreen().PointBuy["mel"]);
            shell.SetPointBuy("nope", 1);
            EntitiesKit.Eq("unknown characteristic", shell.LastError);
        });

        Test("Entities-INV-50 INV-54 loadout strings, battle lock, and in-battle consumable sync", () =>
        {
            var title = EntitiesKit.FreshShell();
            title.OpenLoadout();
            EntitiesKit.Eq("no retinue", title.LastError);
            title.OpenSpendXp();
            EntitiesKit.Eq("no campaign", title.LastError);

            var shell = EntitiesKit.FreshShell(42);
            EntitiesKit.WalkWizard(shell);
            EntitiesKit.Eq(true, shell.FinishCharGen());
            shell.OpenLoadout();
            var load = shell.Loadout();
            EntitiesKit.Eq("acolyte_vale_1", load.MemberId);
            EntitiesKit.Eq("Acolyte Vale", load.MemberName);
            EntitiesKit.Eq("Return to the case", load.ReturnLabel);
            EntitiesKit.Eq(
                "Weapon: Enforcer rifle · 1d10+1 · pen 1 · range normal · semi-automatic  ·  Armour: Padded Hab-Vest (Body AP 2)  ·  Field Apothecary Kit (3 uses)  ·  Baseline Lanternate issue: Case Ledger, Far-Glass",
                load.Summary);
            EntitiesKit.Eq("Use Field Apothecary Kit", load.Consumables[0].Label);
            EntitiesKit.Eq("3 use(s) ready", load.Consumables[0].Detail);
            EntitiesKit.Eq(false, load.Consumables[0].Enabled);
            EntitiesKit.Eq(true, shell.EquipWeapon("acolyte_vale_1", "combat_stick"));
            EntitiesKit.Eq("Readied Combat stick.", shell.LastMessage);
            shell.CloseLoadout();
            EntitiesKit.Eq(ShellScreen.Case, shell.Screen);

            var skirmish = EntitiesKit.FreshShell(42);
            skirmish.QuickSkirmish();
            EntitiesKit.Eq(ShellScreen.Battle, skirmish.Screen);
            EntitiesKit.Eq(2, skirmish.Party!.Members.Count);
            EntitiesKit.Eq("acolyte_vale_1", skirmish.Party.Members[0].Id);
            EntitiesKit.Eq("acolyte_bren_2", skirmish.Party.Members[1].Id);
            EntitiesKit.Eq("front", skirmish.Party.Members[0].FormationSlot);
            EntitiesKit.Eq("mid", skirmish.Party.Members[1].FormationSlot);
            EntitiesKit.Eq(false, skirmish.EquipWeapon("acolyte_vale_1", "combat_stick"));
            EntitiesKit.Eq("cannot change weapons or armour during a battle", skirmish.LastError);
            EntitiesKit.Eq(false, skirmish.EquipArmourPiece("acolyte_vale_1", "padded_hab_vest"));
            EntitiesKit.Eq("cannot change weapons or armour during a battle", skirmish.LastError);
            skirmish.Party.Members[0].Snapshot.Wounds = 8;
            EntitiesKit.Eq(false, skirmish.UseConsumable("acolyte_vale_1", "field_apothecary_kit"));
            EntitiesKit.Eq("already at full wounds", skirmish.LastError, "INV-54 consumable is allowed; battle wounds sync first");
            EntitiesKit.Eq(8, skirmish.Party.Members[0].Snapshot.Wounds, "failed use restores the pre-sync snapshot wounds");
        });

        Test("Entities-INV-50 spend-XP strings and play-path +5 purchase", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            EntitiesKit.WalkWizard(shell);
            EntitiesKit.Eq(true, shell.FinishCharGen());
            EntitiesKit.Eq(true, shell.ChooseCase("take_bren_along"), shell.LastError);
            shell.OpenHub();
            shell.OpenSpendXp();
            var view = shell.SpendXp();
            EntitiesKit.Eq("Acolyte Vale has 400 XP to spend. Lifetime XP 400. Rank 1: Case-Scribe.", view.Summary);
            EntitiesKit.Eq("Return to the Safe House", view.ReturnLabel);
            EntitiesKit.Eq("Case-Scribe", view.Party[0].Role);
            var intel = view.Characteristics.Single(c => c.Id == "int");
            EntitiesKit.Eq("Intelligence (INT)", intel.Label);
            EntitiesKit.Eq("Costs 100 XP. Next step: simple.", intel.Detail);
            EntitiesKit.Eq(true, intel.Enabled);
            var before = shell.Party!.Members[0].Snapshot.Characteristics["int"];
            EntitiesKit.Eq(true, shell.BuyAdvance(view.MemberId, "characteristic", "int"));
            EntitiesKit.Eq("Intelligence (INT) purchased for 100 XP. 300 XP remains.", shell.LastMessage);
            EntitiesKit.Eq(before + 5, shell.Party.Members[0].Snapshot.Characteristics["int"]);
            EntitiesKit.Eq(300, shell.Party.Members[0].Snapshot.XpAvailable);
            shell.CloseSpendXp();
            EntitiesKit.Eq(ShellScreen.Hub, shell.Screen);
        });

        Test("Entities-INV-53 field issue on load when inventory and gear are empty", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            EntitiesKit.WalkWizard(shell);
            EntitiesKit.Eq(true, shell.FinishCharGen());
            var snap = shell.Party!.Members[0].Snapshot;
            snap.Inventory.Clear();
            snap.Gear.Clear();
            snap.EquippedArmour.Clear();
            snap.EquippedGear.Clear();
            snap.EquippedWeapon = "";
            snap.ConsumableUses.Clear();
            snap.ArmourRating = 0;
            snap.ArmourByLocation.Clear();
            EntitiesKit.Eq(true, shell.SaveGame("emberreach"), shell.LastError);
            EntitiesKit.Eq(true, shell.LoadGame("emberreach"), shell.LastError);
            var restored = shell.Party!.Members[0].Snapshot;
            EntitiesKit.Seq(["enforcer_rifle", "combat_stick", "padded_hab_vest", "field_apothecary_kit"], restored.Inventory);
            EntitiesKit.Seq(["enforcer_rifle", "combat_stick", "padded_hab_vest", "field_apothecary_kit"], restored.Gear);
            EntitiesKit.Eq("enforcer_rifle", restored.EquippedWeapon);
            EntitiesKit.Seq(["padded_hab_vest"], restored.EquippedArmour);
            EntitiesKit.Eq(2, restored.ArmourRating);
            EntitiesKit.Eq(2, restored.ArmourByLocation["body"]);
            EntitiesKit.Eq(3, restored.ConsumableUses["field_apothecary_kit"]);
        });

        Test("Entities-INV-53 warden_kit finish does not add padded_hab_vest", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            EntitiesKit.WalkWizard(shell, loadout: "warden_kit");
            EntitiesKit.Eq(true, shell.FinishCharGen(), shell.LastError);
            var snap = shell.Party!.Members[0].Snapshot;
            EntitiesKit.Eq("enforcer_rifle", snap.EquippedWeapon);
            EntitiesKit.Seq(["warden_greatcoat"], snap.EquippedArmour);
            EntitiesKit.True(!snap.Inventory.Contains("padded_hab_vest"));
            EntitiesKit.True(!snap.Gear.Contains("combat_stick"));
        });

        Test("Entities-INV-55 Core assembly does not reference Godot", () =>
        {
            var refs = typeof(Party).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
            EntitiesKit.True(refs.All(name => !name.Contains("Godot", StringComparison.OrdinalIgnoreCase)),
                string.Join(",", refs));
            EntitiesKit.True(refs.Contains("System.Text.Json"));
        });

        Test("Entities-INV-50 unknown loadout member and weapon strings", () =>
        {
            var shell = EntitiesKit.FreshShell(42);
            EntitiesKit.WalkWizard(shell);
            EntitiesKit.Eq(true, shell.FinishCharGen());
            EntitiesKit.Eq(false, shell.EquipWeapon("nope", "enforcer_rifle"));
            EntitiesKit.Eq("unknown member", shell.LastError);
            EntitiesKit.Eq(false, shell.EquipWeapon("acolyte_vale_1", "far_glass"));
            EntitiesKit.Eq("unknown weapon", shell.LastError);
            EntitiesKit.Eq(false, shell.EquipWeapon("acolyte_vale_1", "autorifle"));
            EntitiesKit.Eq("that weapon is not in inventory", shell.LastError);
            EntitiesKit.Eq(false, shell.EquipArmourPiece("acolyte_vale_1", "nope"));
            EntitiesKit.Eq("unknown armour", shell.LastError);
            EntitiesKit.Eq(false, shell.UseConsumable("acolyte_vale_1", "nope"));
            EntitiesKit.Eq("unknown gear", shell.LastError);
        });

        return tests;
    }
}
