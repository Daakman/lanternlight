using System.Text.Json;

namespace VesperInquest.Core;

public sealed record ArmourEquipResult(
    bool Ok,
    string? Reason,
    string ArmourId,
    string? Location,
    string? BlockingId,
    IReadOnlyList<string> EquippedArmour,
    IReadOnlyDictionary<string, int> LocationArmour);

public sealed record EncumbranceResult(
    double TotalWeightKg,
    double CarryLimitKg,
    bool Overencumbered,
    int AgilityPenalty,
    int MovementPenalty,
    IReadOnlyList<string> Items);

public sealed record ConsumableUseResult(
    bool Ok,
    string? Reason,
    string GearId,
    int Uses,
    int Healed,
    int Wounds,
    IReadOnlyList<string> ClearedConditions,
    int Fatigue,
    IReadOnlyDictionary<string, int> Conditions);

/// <summary>Armour loadouts, encumbrance, and consumable gear.
/// Ported from prototype/equipment.py.</summary>
public static class Equipment
{
    public static readonly string[] HitLocations = ["head", "right_arm", "left_arm", "body", "right_leg", "left_leg"];

    public static MemberSnapshot EnsureEquipmentState(MemberSnapshot character)
    {
        character.Inventory ??= [];
        character.EquippedArmour ??= [];
        character.EquippedGear ??= [];
        character.ConsumableUses ??= [];
        character.Crowns = Math.Max(0, character.Crowns);
        return character;
    }

    public static Dictionary<string, int> ComputeLocationArmour(MemberSnapshot character, GameData data)
    {
        EnsureEquipmentState(character);
        var totals = Locations(data).ToDictionary(location => location, _ => 0);
        foreach (var armourId in character.EquippedArmour)
        {
            var piece = GameData.ById(data["armour"].GetProperty("armour"), armourId, "armour");
            var ap = JsonHelpers.IntOr(piece, "ap", 0);
            foreach (var location in JsonHelpers.StringList(piece, "locations"))
                if (totals.ContainsKey(location))
                    totals[location] += ap;
        }
        return totals;
    }

    public static ArmourEquipResult EquipArmour(MemberSnapshot character, string armourId, GameData data)
    {
        EnsureEquipmentState(character);
        var piece = GameData.ById(data["armour"].GetProperty("armour"), armourId, "armour");
        if (!character.Inventory.Contains(armourId) && !character.Gear.Contains(armourId))
            return FailEquip("not_owned", armourId, character, data);
        if (character.EquippedArmour.Contains(armourId))
            return FailEquip("already_equipped", armourId, character, data);
        var incomingStackable = JsonHelpers.BoolOr(piece, "stackable", false);
        foreach (var location in JsonHelpers.StringList(piece, "locations"))
        {
            foreach (var otherId in character.EquippedArmour)
            {
                var other = GameData.ById(data["armour"].GetProperty("armour"), otherId, "armour");
                if (!JsonHelpers.StringList(other, "locations").Contains(location)) continue;
                if (!(incomingStackable && JsonHelpers.BoolOr(other, "stackable", false)))
                {
                    return new ArmourEquipResult(false, "location_overlap", armourId, location, otherId,
                        character.EquippedArmour.ToList(), ComputeLocationArmour(character, data));
                }
            }
        }
        character.EquippedArmour.Add(armourId);
        if (!character.Inventory.Contains(armourId))
            character.Inventory.Add(armourId);
        var locationArmour = SyncCharacterArmour(character, data);
        return new ArmourEquipResult(true, null, armourId, null, null,
            character.EquippedArmour.ToList(), locationArmour);
    }

    public static ArmourEquipResult UnequipArmour(MemberSnapshot character, string armourId, GameData data)
    {
        EnsureEquipmentState(character);
        if (!character.EquippedArmour.Remove(armourId))
            return FailEquip("not_equipped", armourId, character, data);
        var locationArmour = SyncCharacterArmour(character, data);
        return new ArmourEquipResult(true, null, armourId, null, null,
            character.EquippedArmour.ToList(), locationArmour);
    }

    public static Dictionary<string, int> SyncCharacterArmour(MemberSnapshot character, GameData data)
    {
        var totals = ComputeLocationArmour(character, data);
        character.ArmourByLocation.Clear();
        foreach (var pair in totals)
            character.ArmourByLocation[pair.Key] = pair.Value;
        character.ArmourRating = totals.GetValueOrDefault("body");
        return totals;
    }

    public static EncumbranceResult ComputeEncumbrance(MemberSnapshot character, GameData data)
    {
        EnsureEquipmentState(character);
        var carried = new List<string>();
        var seen = new HashSet<string>();
        foreach (var itemId in character.Inventory.Concat(character.EquippedArmour).Concat(character.EquippedGear))
        {
            if (!seen.Add(itemId)) continue;
            carried.Add(itemId);
        }
        var total = Math.Round(carried.Sum(itemId => ItemWeight(data, itemId)), 3);
        var limit = CarryLimit(character, data);
        var over = total > limit;
        var cfg = data["gear"].GetProperty("encumbrance");
        return new EncumbranceResult(
            total, limit, over,
            over ? JsonHelpers.IntOr(cfg, "overencumbered_agility_penalty", -10) : 0,
            over ? JsonHelpers.IntOr(cfg, "overencumbered_movement_penalty", 1) : 0,
            carried);
    }

    public static List<string> AddToInventory(MemberSnapshot character, string itemId, GameData data)
    {
        EnsureEquipmentState(character);
        var armourIds = data["armour"].GetProperty("armour").EnumerateArray().Select(p => p.GetProperty("id").GetString()!).ToHashSet();
        var gearIds = data["gear"].GetProperty("gear").EnumerateArray().Select(p => p.GetProperty("id").GetString()!).ToHashSet();
        if (!armourIds.Contains(itemId) && !gearIds.Contains(itemId))
            throw new KeyNotFoundException($"unknown item: '{itemId}'");
        if (!character.Inventory.Contains(itemId))
            character.Inventory.Add(itemId);
        if (gearIds.Contains(itemId))
        {
            var spec = GameData.ById(data["gear"].GetProperty("gear"), itemId, "gear");
            if (JsonHelpers.BoolOr(spec, "consumable", false) && !character.ConsumableUses.ContainsKey(itemId))
                character.ConsumableUses[itemId] = spec.TryGetProperty("uses", out var uses) && uses.ValueKind == JsonValueKind.Number
                    ? uses.GetInt32() : 1;
        }
        return character.Inventory.ToList();
    }

    public static ConsumableUseResult UseConsumableGear(IRng rng, MemberSnapshot character, string gearId, GameData data)
    {
        _ = rng;
        EnsureEquipmentState(character);
        Conditions.EnsureConditionState(character);
        var spec = GameData.ById(data["gear"].GetProperty("gear"), gearId, "gear");
        if (!JsonHelpers.BoolOr(spec, "consumable", false))
            return FailUse("not_consumable", gearId, character);
        var carried = character.Inventory.Contains(gearId) || character.EquippedGear.Contains(gearId);
        if (!carried)
            return FailUse("not_carried", gearId, character);
        var uses = character.ConsumableUses.GetValueOrDefault(gearId,
            spec.TryGetProperty("uses", out var usesEl) && usesEl.ValueKind == JsonValueKind.Number ? usesEl.GetInt32() : 0);
        if (uses <= 0)
            return new ConsumableUseResult(false, "no_uses", gearId, 0, 0, character.Wounds, [], character.Fatigue,
                new Dictionary<string, int>(character.Conditions));
        var healAmount = 0;
        if (spec.TryGetProperty("effect", out var preview) && preview.ValueKind == JsonValueKind.Object)
            healAmount = JsonHelpers.IntOr(preview, "heal_wounds", 0);
        if (healAmount != 0 && character.Dead)
            return FailUse("cannot heal the dead", gearId, character);
        if (healAmount != 0 && character.Wounds >= character.MaxWounds && !ClearsOwnedCondition(spec, character))
            return FailUse("already at full wounds", gearId, character);
        uses -= 1;
        character.ConsumableUses[gearId] = uses;
        var cleared = new List<string>();
        var healed = 0;
        if (spec.TryGetProperty("effect", out var effect) && effect.ValueKind == JsonValueKind.Object)
        {
            foreach (var conditionId in JsonHelpers.StringList(effect, "clears_conditions"))
            {
                if (character.Conditions.ContainsKey(conditionId))
                {
                    Conditions.RemoveCondition(character, conditionId);
                    cleared.Add(conditionId);
                }
            }
            if (JsonHelpers.BoolOr(effect, "clears_fatigue", false))
                Conditions.RestFatigue(character, data);
            var heal = JsonHelpers.IntOr(effect, "heal_wounds", 0);
            if (heal != 0)
            {
                var before = Math.Max(character.Wounds, 0);
                character.Wounds = Math.Min(character.MaxWounds, before + heal);
                healed = character.Wounds - before;
            }
        }
        if (uses <= 0)
        {
            character.Inventory.Remove(gearId);
            character.Gear.Remove(gearId);
            character.EquippedGear.Remove(gearId);
            character.ConsumableUses.Remove(gearId);
        }
        return new ConsumableUseResult(true, null, gearId, uses, healed, character.Wounds, cleared, character.Fatigue,
            new Dictionary<string, int>(character.Conditions));
    }

    private static ArmourEquipResult FailEquip(string reason, string armourId, MemberSnapshot character, GameData data) =>
        new(false, reason, armourId, null, null, character.EquippedArmour.ToList(), ComputeLocationArmour(character, data));

    static bool ClearsOwnedCondition(JsonElement spec, MemberSnapshot character)
    {
        if (!spec.TryGetProperty("effect", out var effect) || effect.ValueKind != JsonValueKind.Object)
            return false;
        foreach (var conditionId in JsonHelpers.StringList(effect, "clears_conditions"))
            if (character.Conditions.ContainsKey(conditionId))
                return true;
        return false;
    }

    private static ConsumableUseResult FailUse(string reason, string gearId, MemberSnapshot character) =>
        new(false, reason, gearId, character.ConsumableUses.GetValueOrDefault(gearId), 0, character.Wounds, [],
            character.Fatigue, new Dictionary<string, int>(character.Conditions));

    private static IEnumerable<string> Locations(GameData data)
    {
        if (data["armour"].TryGetProperty("locations", out var locations) && locations.ValueKind == JsonValueKind.Array)
            return locations.EnumerateArray().Select(v => v.GetString()!);
        return HitLocations;
    }

    private static double ItemWeight(GameData data, string itemId)
    {
        foreach (var piece in data["armour"].GetProperty("armour").EnumerateArray())
            if (piece.GetProperty("id").GetString() == itemId)
                return piece.GetProperty("weight_kg").GetDouble();
        foreach (var item in data["gear"].GetProperty("gear").EnumerateArray())
            if (item.GetProperty("id").GetString() == itemId)
                return item.GetProperty("weight_kg").GetDouble();
        return 0;
    }

    private static double CarryLimit(MemberSnapshot character, GameData data)
    {
        var table = data["gear"].GetProperty("encumbrance").GetProperty("carry_kg_by_bonus_sum");
        var bonusSum = character.Bonus("str") + character.Bonus("tgh");
        if (table.TryGetProperty(bonusSum.ToString(), out var exact))
            return exact.GetDouble();
        var keys = table.EnumerateObject().Select(p => int.Parse(p.Name)).OrderBy(v => v).ToList();
        if (bonusSum <= keys[0]) return table.GetProperty(keys[0].ToString()).GetDouble();
        return table.GetProperty(keys[^1].ToString()).GetDouble();
    }
}
