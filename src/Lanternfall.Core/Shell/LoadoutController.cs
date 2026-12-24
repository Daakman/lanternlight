using System.Text.Json;

namespace Lanternfall.Core;

public sealed partial class GameShell
{
    /// <summary>Owns loadout menu state, member selection, weapon/armour/gear
    /// equip actions, item catalog lookups, field-issue kit, and loadout
    /// screen and option builders for <see cref="GameShell"/>.</summary>
    sealed class LoadoutController
    {
        readonly GameShell _host;
        string _loadoutMemberId = "";
        ShellScreen _loadoutReturn = ShellScreen.Hub;

        public LoadoutController(GameShell host) => _host = host;

        public void OpenLoadout(string? memberId = null)
        {
            _loadoutReturn = _host.Screen is ShellScreen.Loadout ? _loadoutReturn : _host.Screen;
            _loadoutMemberId = memberId ?? _host.Party?.Members.FirstOrDefault()?.Id ?? "";
            _host.Screen = ShellScreen.Loadout;
            _host.LastError = "";
        }

        public void CloseLoadout()
        {
            _host.Screen = _loadoutReturn is ShellScreen.Loadout ? ShellScreen.Hub : _loadoutReturn;
        }

        public LoadoutView Loadout()
        {
            if (_host.Party is null) throw new ShellRuleException("no_retinue", "no retinue");
            if (string.IsNullOrEmpty(_loadoutMemberId) || _host.Party.MemberById(_loadoutMemberId) is null)
                _loadoutMemberId = _host.Party.Members[0].Id;
            var member = _host.Party.MemberById(_loadoutMemberId)!;
            var snap = member.Snapshot;
            var view = new LoadoutView
            {
                MemberId = member.Id,
                MemberName = member.Name,
                Summary = LoadoutSummary(snap) + BaselineIssueSuffix(snap),
                ReturnLabel = _loadoutReturn == ShellScreen.Battle ? "Return to the grid" : _loadoutReturn == ShellScreen.Case ? "Return to the case" : "Return to the Safe House",
            };
            foreach (var row in _host.Party.Members)
                view.Party.Add(new ShellPartyRow { Id = row.Id, Name = row.Name, Role = row.Snapshot.CareerRankTitle, Active = row.Active, Wounds = row.Snapshot.Wounds, MaxWounds = row.Snapshot.MaxWounds });
            foreach (var itemId in snap.Inventory.Concat(snap.Gear).Distinct())
            {
                if (WeaponById(itemId) is { } weapon)
                {
                    view.Weapons.Add(new ShellOption
                    {
                        Id = itemId,
                        Label = weapon.GetProperty("name").GetString() ?? itemId,
                        Detail = (snap.EquippedWeapon == itemId ? "Equipped. " : "") + WeaponDetail(weapon),
                        Enabled = snap.EquippedWeapon != itemId,
                    });
                }
                else if (ArmourById(itemId) is { } armour)
                {
                    view.Armour.Add(new ShellOption
                    {
                        Id = itemId,
                        Label = armour.GetProperty("name").GetString() ?? itemId,
                        Detail = $"AP {armour.GetProperty("ap").GetInt32()} · {string.Join(", ", armour.GetProperty("locations").EnumerateArray().Select(v => v.GetString()))}",
                        Enabled = !snap.EquippedArmour.Contains(itemId),
                    });
                }
                else
                {
                    var gear = GearById(itemId);
                    var uses = snap.ConsumableUses.GetValueOrDefault(itemId);
                    view.Gear.Add(new ShellOption
                    {
                        Id = itemId,
                        Label = gear?.GetProperty("name").GetString() ?? Pretty(itemId),
                        Detail = gear is { } spec && spec.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "",
                    });
                    if (gear is { } consumable && consumable.TryGetProperty("consumable", out var flag) && flag.GetBoolean())
                        view.Consumables.Add(new ShellOption { Id = itemId, Label = $"Use {consumable.GetProperty("name").GetString()}", Detail = $"{Math.Max(uses, 1)} use(s) ready", Enabled = uses != 0 });
                }
            }
            return view;
        }

        public bool EquipWeapon(string memberId, string weaponId)
        {
            try
            {
                var snap = RequireMember(memberId).Snapshot;
                if (!snap.Inventory.Contains(weaponId) && !snap.Gear.Contains(weaponId)) { _host.Fail("that weapon is not in inventory"); return false; }
                if (WeaponById(weaponId) is null) { _host.Fail("unknown weapon"); return false; }
                snap.EquippedWeapon = weaponId;
                if (!snap.EquippedGear.Contains(weaponId)) snap.EquippedGear.Add(weaponId);
                _host.LastMessage = $"Readied {WeaponById(weaponId)!.Value.GetProperty("name").GetString()}.";
                _host.LastError = "";
                return true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
        }

        public bool EquipArmourPiece(string memberId, string armourId)
        {
            try
            {
                var snap = RequireMember(memberId).Snapshot;
                var character = CharacterFromSnapshot(snap);
                var result = Equipment.EquipArmour(character, armourId, _host._gameData);
                if (!result.Ok) { _host.Fail(result.Reason ?? "cannot equip that armour"); return false; }
                snap.EquippedArmour = [.. character.EquippedArmour];
                snap.ArmourByLocation = new Dictionary<string, int>(character.ArmourByLocation);
                snap.ArmourRating = character.ArmourRating;
                if (!snap.Inventory.Contains(armourId)) snap.Inventory.Add(armourId);
                _host.LastMessage = $"Equipped {ArmourById(armourId)?.GetProperty("name").GetString() ?? armourId}.";
                _host.LastError = "";
                return true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
        }

        public bool UseConsumable(string memberId, string gearId)
        {
            try
            {
                var member = RequireMember(memberId);
                var snap = member.Snapshot;
                var character = CharacterFromSnapshot(snap);
                var result = Equipment.UseConsumableGear(new ShellRng(_host._rng), character, gearId, _host._gameData);
                if (!result.Ok) { _host.Fail(result.Reason ?? "cannot use that item"); return false; }
                snap.Wounds = character.Wounds;
                snap.ConsumableUses = new Dictionary<string, int>(character.ConsumableUses);
                snap.Conditions = new Dictionary<string, int>(character.Conditions);
                _host._battle.ApplyConsumableWounds(memberId, snap.Wounds);
                _host.LastMessage = $"{member.Name} uses {GearById(gearId)?.GetProperty("name").GetString() ?? gearId} and recovers {result.Healed} wound(s).";
                _host.LastError = "";
                return true;
            }
            catch (ShellRuleException ex) { _host.Fail(ex.Message); return false; }
        }

        internal string LeadLoadoutSummary()
        {
            var lead = _host.Party?.Members.FirstOrDefault(m => m.Active) ?? _host.Party?.Members.FirstOrDefault();
            return lead is null ? "" : LoadoutSummary(lead.Snapshot);
        }

        internal string LoadoutSummary(MemberSnapshot snap)
        {
            var weapon = FindWeapon(snap);
            var weaponText = weapon is { } armed
                ? $"{armed.GetProperty("name").GetString()} · {armed.GetProperty("damage").GetString()} · pen {armed.GetProperty("penetration").GetInt32()} · range {armed.GetProperty("range_band").GetString()} · {string.Join(", ", armed.GetProperty("traits").EnumerateArray().Select(v => v.GetString()))}"
                : "Unarmed · 1d5 · melee";
            var armour = snap.EquippedArmour.Count == 0 ? "no armour" : string.Join(", ", snap.EquippedArmour.Select(id => ArmourById(id)?.GetProperty("name").GetString() ?? id));
            var ap = snap.ArmourByLocation.GetValueOrDefault("body", snap.ArmourRating);
            var kit = snap.Inventory.Contains("field_apothecary_kit") || snap.Gear.Contains("field_apothecary_kit")
                ? $"Field Apothecary Kit ({snap.ConsumableUses.GetValueOrDefault("field_apothecary_kit", 3)} uses)"
                : "no med-pack";
            return $"Weapon: {weaponText}  ·  Armour: {armour} (Body AP {ap})  ·  {kit}";
        }

        static string BaselineIssueSuffix(MemberSnapshot snap)
        {
            var names = new List<string>();
            foreach (var id in new[] { "case_ledger", "far_glass" })
            {
                if (snap.Inventory.Contains(id) || snap.Gear.Contains(id))
                    names.Add(id == "case_ledger" ? "Case Ledger" : "Far-Glass");
            }
            return names.Count == 0 ? "" : "  ·  Baseline Lanternate issue: " + string.Join(", ", names);
        }

        internal void EnsureFieldIssue(MemberSnapshot snap)
        {
            if (FindWeapon(snap) is not null && snap.EquippedArmour.Count > 0) return;
            foreach (var item in new[] { "enforcer_rifle", "combat_stick", "padded_hab_vest", "field_apothecary_kit" })
            {
                if (!snap.Inventory.Contains(item)) snap.Inventory.Add(item);
                if (!snap.Gear.Contains(item)) snap.Gear.Add(item);
            }
            if (string.IsNullOrEmpty(snap.EquippedWeapon)) snap.EquippedWeapon = "enforcer_rifle";
            if (snap.EquippedArmour.Count == 0) snap.EquippedArmour.Add("padded_hab_vest");
            if (snap.ArmourRating <= 0) snap.ArmourRating = 2;
            if (!snap.ArmourByLocation.ContainsKey("body")) snap.ArmourByLocation["body"] = 2;
            if (!snap.ConsumableUses.ContainsKey("field_apothecary_kit")) snap.ConsumableUses["field_apothecary_kit"] = 3;
        }

        PartyMember RequireMember(string memberId) =>
            _host.Party?.MemberById(memberId) ?? throw new ShellRuleException("unknown_member", "unknown member");

        static Character CharacterFromSnapshot(MemberSnapshot snap) => new()
        {
            Name = snap.Name,
            HomeworldId = snap.HomeworldId,
            CareerId = snap.CareerId,
            Characteristics = new Dictionary<string, int>(snap.Characteristics),
            Skills = new Dictionary<string, int>(snap.Skills),
            Wounds = snap.Wounds,
            MaxWounds = snap.MaxWounds,
            Inventory = [.. snap.Inventory],
            EquippedArmour = [.. snap.EquippedArmour],
            EquippedGear = [.. snap.EquippedGear],
            ConsumableUses = new Dictionary<string, int>(snap.ConsumableUses),
            Conditions = new Dictionary<string, int>(snap.Conditions),
            ArmourRating = snap.ArmourRating,
            ArmourByLocation = new Dictionary<string, int>(snap.ArmourByLocation),
        };

        static string WeaponDetail(JsonElement weapon)
        {
            var traits = weapon.TryGetProperty("traits", out var traitEl)
                ? string.Join(", ", traitEl.EnumerateArray().Select(v => v.GetString()))
                : "";
            var range = weapon.GetProperty("range_band").GetString() ?? "";
            var modes = range == "melee"
                ? "melee"
                : weapon.TryGetProperty("rof", out var rof) && rof.ValueKind == JsonValueKind.Object
                    ? $"single {rof.GetProperty("single").GetInt32()} / semi {rof.GetProperty("semi").GetInt32()} / full {rof.GetProperty("full").GetInt32()}"
                    : "";
            var traitText = string.IsNullOrWhiteSpace(traits) ? "" : traits;
            return string.Join(" · ", new[] { weapon.GetProperty("damage").GetString(), $"pen {weapon.GetProperty("penetration").GetInt32()}", $"range {range}", traitText, modes }.Where(part => !string.IsNullOrWhiteSpace(part)));
        }

        internal JsonElement? FindWeapon(MemberSnapshot snap)
        {
            var preferred = new List<string>();
            if (!string.IsNullOrEmpty(snap.EquippedWeapon)) preferred.Add(snap.EquippedWeapon);
            preferred.AddRange(snap.EquippedGear.Concat(snap.Gear).Concat(snap.Inventory));
            foreach (var itemId in preferred)
            {
                foreach (var weapon in _host._gameData["weapons"].GetProperty("weapons").EnumerateArray())
                    if (weapon.GetProperty("id").GetString() == itemId)
                        return weapon;
            }
            return null;
        }

        JsonElement? WeaponById(string id)
        {
            foreach (var weapon in _host._gameData["weapons"].GetProperty("weapons").EnumerateArray())
                if (weapon.GetProperty("id").GetString() == id) return weapon;
            return null;
        }

        JsonElement? ArmourById(string id)
        {
            foreach (var armour in _host._gameData["armour"].GetProperty("armour").EnumerateArray())
                if (armour.GetProperty("id").GetString() == id) return armour;
            return null;
        }

        internal JsonElement? GearById(string id)
        {
            foreach (var gear in _host._gameData["gear"].GetProperty("gear").EnumerateArray())
                if (gear.GetProperty("id").GetString() == id) return gear;
            return null;
        }
    }
}
