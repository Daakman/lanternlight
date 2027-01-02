using VesperInquest.Core;

namespace VesperInquest.Tests.Refactor.Entities;

static class EntitiesEquipmentTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = EntitiesKit.Data;

        Test("Entities-INV-24 HitLocations order is head, right_arm, left_arm, body, right_leg, left_leg", () =>
        {
            EntitiesKit.Seq(["head", "right_arm", "left_arm", "body", "right_leg", "left_leg"], Equipment.HitLocations);
        });

        Test("Entities-INV-25 SyncCharacterArmour writes every location and body AP", () =>
        {
            var snap = EntitiesKit.Sheet();
            snap.Inventory.AddRange(["padded_hab_vest", "undercity_wrap"]);
            Equipment.EquipArmour(snap, "padded_hab_vest", data);
            Equipment.EquipArmour(snap, "undercity_wrap", data);
            var totals = Equipment.SyncCharacterArmour(snap, data);
            EntitiesKit.Eq(6, snap.ArmourByLocation.Count);
            EntitiesKit.Eq(3, snap.ArmourByLocation["body"]);
            EntitiesKit.Eq(0, snap.ArmourByLocation["head"]);
            EntitiesKit.Eq(3, snap.ArmourRating);
            EntitiesKit.Eq(3, totals["body"]);
            snap.EquippedArmour.Clear();
            Equipment.SyncCharacterArmour(snap, data);
            EntitiesKit.Eq(0, snap.ArmourRating);
        });

        Test("Entities-INV-26 INV-27 armour equip failures and stackable overlap", () =>
        {
            var snap = EntitiesKit.Sheet();
            var notOwned = Equipment.EquipArmour(snap, "padded_hab_vest", data);
            EntitiesKit.Eq(false, notOwned.Ok);
            EntitiesKit.Eq("not_owned", notOwned.Reason);
            EntitiesKit.Eq(0, snap.EquippedArmour.Count);

            snap.Gear.Add("padded_hab_vest");
            var equipped = Equipment.EquipArmour(snap, "padded_hab_vest", data);
            EntitiesKit.Eq(true, equipped.Ok);
            EntitiesKit.True(snap.Inventory.Contains("padded_hab_vest"), "success adds missing inventory id");
            var again = Equipment.EquipArmour(snap, "padded_hab_vest", data);
            EntitiesKit.Eq("already_equipped", again.Reason);

            Equipment.AddToInventory(snap, "undercity_wrap", data);
            var stacked = Equipment.EquipArmour(snap, "undercity_wrap", data);
            EntitiesKit.Eq(true, stacked.Ok, "both stackable body pieces");
            EntitiesKit.Eq(3, snap.ArmourByLocation["body"]);

            Equipment.AddToInventory(snap, "warden_greatcoat", data);
            var overlap = Equipment.EquipArmour(snap, "warden_greatcoat", data);
            EntitiesKit.Eq(false, overlap.Ok);
            EntitiesKit.Eq("location_overlap", overlap.Reason);
            EntitiesKit.Eq("body", overlap.Location);
            EntitiesKit.Eq("padded_hab_vest", overlap.BlockingId);
            EntitiesKit.Seq(["padded_hab_vest", "undercity_wrap"], snap.EquippedArmour);

            var unequip = Equipment.UnequipArmour(snap, "padded_hab_vest", data);
            EntitiesKit.Eq(true, unequip.Ok);
            EntitiesKit.True(snap.Inventory.Contains("padded_hab_vest"), "unequip leaves inventory");
            EntitiesKit.Eq("not_equipped", Equipment.UnequipArmour(snap, "padded_hab_vest", data).Reason);
            EntitiesKit.Throws<KeyNotFoundException>(() => Equipment.EquipArmour(snap, "no_such_armour", data));
        });

        Test("Entities-INV-28 INV-29 encumbrance distinct weight and carry clamp", () =>
        {
            var empty = EntitiesKit.Sheet();
            empty.Characteristics["str"] = 1;
            empty.Characteristics["tgh"] = 1;
            var none = Equipment.ComputeEncumbrance(empty, data);
            EntitiesKit.Eq(0.0, none.TotalWeightKg);
            EntitiesKit.Eq(4.5, none.CarryLimitKg);
            EntitiesKit.Eq(false, none.Overencumbered);

            empty.Inventory.Add("riveted_plate_cuirass");
            empty.EquippedArmour.Add("riveted_plate_cuirass");
            empty.EquippedGear.Add("riveted_plate_cuirass");
            var over = Equipment.ComputeEncumbrance(empty, data);
            EntitiesKit.Eq(12.0, over.TotalWeightKg);
            EntitiesKit.Eq(4.5, over.CarryLimitKg);
            EntitiesKit.Eq(true, over.Overencumbered);
            EntitiesKit.Eq(-10, over.AgilityPenalty);
            EntitiesKit.Eq(1, over.MovementPenalty);
            EntitiesKit.Seq(["riveted_plate_cuirass"], over.Items);

            var high = EntitiesKit.Sheet();
            high.Characteristics["str"] = 100;
            high.Characteristics["tgh"] = 100;
            EntitiesKit.Eq(162.0, Equipment.ComputeEncumbrance(high, data).CarryLimitKg);

            var mid = EntitiesKit.Sheet();
            mid.Characteristics["str"] = 30;
            mid.Characteristics["tgh"] = 30;
            EntitiesKit.Eq(36.0, Equipment.ComputeEncumbrance(mid, data).CarryLimitKg);
        });

        Test("Entities-INV-30 AddToInventory unknown item and duplicate skip", () =>
        {
            var snap = EntitiesKit.Sheet();
            var unknown = EntitiesKit.Throws<KeyNotFoundException>(() => Equipment.AddToInventory(snap, "nope", data));
            EntitiesKit.Eq("unknown item: 'nope'", unknown.Message);
            Equipment.AddToInventory(snap, "field_apothecary_kit", data);
            Equipment.AddToInventory(snap, "field_apothecary_kit", data);
            EntitiesKit.Eq(1, snap.Inventory.Count(id => id == "field_apothecary_kit"));
            EntitiesKit.Eq(3, snap.ConsumableUses["field_apothecary_kit"]);
            Equipment.AddToInventory(snap, "field_dressing", data);
            EntitiesKit.Eq(1, snap.ConsumableUses["field_dressing"]);
        });

        Test("Entities-INV-31 UseConsumableGear ignores IRng and draws nothing", () =>
        {
            var snap = EntitiesKit.Sheet(wounds: 6, maxWounds: 10);
            Equipment.AddToInventory(snap, "field_apothecary_kit", data);
            var rng = new EntitiesKit.CountingRng();
            var used = Equipment.UseConsumableGear(rng, snap, "field_apothecary_kit", data);
            EntitiesKit.Eq(true, used.Ok);
            EntitiesKit.Eq(3, used.Healed);
            EntitiesKit.Eq(9, used.Wounds);
            EntitiesKit.Eq(2, used.Uses);
            EntitiesKit.Eq(0, rng.Calls);
        });

        Test("Entities-INV-32 healing consumable dead and full-wound guards", () =>
        {
            var full = EntitiesKit.Sheet(wounds: 10, maxWounds: 10);
            Equipment.AddToInventory(full, "field_apothecary_kit", data);
            var rng = new EntitiesKit.CountingRng();
            var blocked = Equipment.UseConsumableGear(rng, full, "field_apothecary_kit", data);
            EntitiesKit.Eq(false, blocked.Ok);
            EntitiesKit.Eq("already at full wounds", blocked.Reason);
            EntitiesKit.Eq(3, blocked.Uses);
            EntitiesKit.Eq(0, rng.Calls);

            full.Conditions["bleeding"] = 1;
            var cleared = Equipment.UseConsumableGear(rng, full, "field_apothecary_kit", data);
            EntitiesKit.Eq(true, cleared.Ok);
            EntitiesKit.Seq(["bleeding"], cleared.ClearedConditions);
            EntitiesKit.Eq(0, cleared.Healed);
            EntitiesKit.Eq(10, cleared.Wounds);

            var dead = EntitiesKit.Sheet(wounds: 0, maxWounds: 10, critical: 10);
            Equipment.AddToInventory(dead, "field_dressing", data);
            var deadUse = Equipment.UseConsumableGear(rng, dead, "field_dressing", data);
            EntitiesKit.Eq("cannot heal the dead", deadUse.Reason);
            EntitiesKit.Eq(1, dead.ConsumableUses["field_dressing"]);

            var dressing = EntitiesKit.Sheet(wounds: 9, maxWounds: 10);
            Equipment.AddToInventory(dressing, "field_dressing", data);
            var last = Equipment.UseConsumableGear(rng, dressing, "field_dressing", data);
            EntitiesKit.Eq(true, last.Ok);
            EntitiesKit.Eq(0, last.Uses);
            EntitiesKit.Eq(10, last.Wounds);
            EntitiesKit.True(!dressing.Inventory.Contains("field_dressing"));
            EntitiesKit.True(!dressing.ConsumableUses.ContainsKey("field_dressing"));
        });

        Test("Entities-INV-31 consumable carried test ignores Gear alone; no_uses returns 0", () =>
        {
            var snap = EntitiesKit.Sheet(wounds: 5);
            snap.Gear.Add("field_dressing");
            snap.ConsumableUses["field_dressing"] = 1;
            var rng = new EntitiesKit.CountingRng();
            EntitiesKit.Eq("not_carried", Equipment.UseConsumableGear(rng, snap, "field_dressing", data).Reason);
            snap.Inventory.Add("field_dressing");
            snap.ConsumableUses["field_dressing"] = -2;
            var none = Equipment.UseConsumableGear(rng, snap, "field_dressing", data);
            EntitiesKit.Eq("no_uses", none.Reason);
            EntitiesKit.Eq(0, none.Uses);
            EntitiesKit.Eq("not_consumable", Equipment.UseConsumableGear(rng, snap, "far_glass", data).Reason);
        });

        Test("Entities-INV-25 EnsureEquipmentState clamps crowns and replaces null collections", () =>
        {
            var snap = new MemberSnapshot { Crowns = -4 };
            snap.Inventory = null!;
            snap.EquippedArmour = null!;
            snap.EquippedGear = null!;
            snap.ConsumableUses = null!;
            Equipment.EnsureEquipmentState(snap);
            EntitiesKit.Eq(0, snap.Crowns);
            EntitiesKit.Eq(0, snap.Inventory.Count);
            EntitiesKit.Eq(0, snap.EquippedArmour.Count);
        });

        Test("Entities-INV-31 vigil draught clears fatigue without healing wounds", () =>
        {
            var snap = EntitiesKit.Sheet(wounds: 10, maxWounds: 10);
            snap.Fatigue = 3;
            Equipment.AddToInventory(snap, "vigil_draught", data);
            var rng = new EntitiesKit.CountingRng();
            var used = Equipment.UseConsumableGear(rng, snap, "vigil_draught", data);
            EntitiesKit.Eq(true, used.Ok);
            EntitiesKit.Eq(0, used.Healed);
            EntitiesKit.Eq(0, used.Fatigue);
            EntitiesKit.Eq(0, rng.Calls);
            EntitiesKit.True(!snap.Inventory.Contains("vigil_draught"));
        });

        return tests;
    }
}
