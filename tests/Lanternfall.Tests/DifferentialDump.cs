using Lanternfall.Core;

static class DifferentialDump
{
    public static string Run()
    {
        var data = GameData.LoadFromDirectory(TestPaths.FindDataDir());
        var output = new Dictionary<string, object?>();

        var actor = new MemberSnapshot
        {
            Name = "Sparked",
            HomeworldId = "n/a",
            CareerId = "fixture",
            Characteristics = new Dictionary<string, int>
            {
                ["ws"] = 40, ["bs"] = 40, ["str"] = 30, ["tgh"] = 30, ["agil"] = 40,
                ["int"] = 30, ["per"] = 30, ["wp"] = 30, ["fel"] = 30,
            },
            MaxWounds = 12,
            Wounds = 4,
            FateMax = 2,
            FateCurrent = 2,
        };
        var rng = new SeqRng([3]);
        var fate = Fate.SpendFate(rng, actor, "heal_d5_wounds", data);
        output["fate_heal"] = new Dictionary<string, object?>
        {
            ["ok"] = fate.Ok,
            ["healed"] = fate.Healed,
            ["heal_roll"] = fate.HealRoll,
            ["fate_current"] = actor.FateCurrent,
            ["wounds"] = actor.Wounds,
            ["rng_used"] = rng.Used,
        };

        var wounded = new MemberSnapshot { Name = "Fallen", MaxWounds = 8, Wounds = 0 };
        output["incapacitation"] = new Dictionary<string, object?>
        {
            ["wounds"] = wounded.Wounds,
            ["incapacitated"] = wounded.Incapacitated,
        };

        var xpChar = new MemberSnapshot
        {
            Name = "Scholar",
            CareerId = "case_scribe",
            MaxWounds = 12,
            Wounds = 12,
        };
        Progression.AwardXp(xpChar, 40, data);
        output["xp"] = new Dictionary<string, object?>
        {
            ["xp_total"] = xpChar.XpTotal,
            ["xp"] = xpChar.Xp,
            ["career_rank"] = xpChar.CareerRank,
        };

        var envelope = SaveLoad.SerializeSave(
            "emberreach_arc", "slot_a", "2026-12-23T00:00:00Z",
            party: new Dictionary<string, object?>
            {
                ["max_size"] = 4,
                ["members"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["id"] = "lead",
                        ["name"] = "Acolyte Vale",
                        ["role"] = "acolyte",
                        ["formation_slot"] = "front",
                        ["active"] = true,
                        ["snapshot"] = new Dictionary<string, object?>
                        {
                            ["name"] = "Acolyte Vale",
                            ["max_wounds"] = 12,
                            ["wounds"] = 9,
                            ["xp_total"] = 40,
                        },
                    },
                },
                ["leader_id"] = "lead",
                ["seals"] = 1,
            });
        var tmp = Path.Combine(Path.GetTempPath(), "lanternfall-diff-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var written = SaveLoad.SaveSlot(tmp, "slot_a", envelope);
            var loaded = SaveLoad.DeserializeSave(File.ReadAllText(Path.Combine(tmp, "slot_a.json")));
            var party = (CellParty)loaded["party"]!;
            output["save_load"] = new Dictionary<string, object?>
            {
                ["ok"] = written.GetValueOrDefault("ok") is true,
                ["checksum"] = loaded["checksum"],
                ["wounds"] = party.Members[0].Snapshot.Wounds,
                ["xp_total"] = party.Members[0].Snapshot.XpTotal,
                ["leader_id"] = party.LeaderId,
            };
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { /* temp */ }
        }

        var catalog = TacticalLoop.LoadTurnOrder();
        var maps = TacticalGrid.LoadTacticalMaps();
        var spread = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["head"] = 0, ["right_arm"] = 1, ["left_arm"] = 1, ["body"] = 8,
            ["right_leg"] = 0, ["left_leg"] = 0,
        };
        var roster = new List<LoopCombatant>
        {
            new()
            {
                Id = "acolyte_a", Faction = "lanternate", Agility = 40, Ws = 40, Bs = 99, Tgh = 35,
                Wounds = 20, WoundsMax = 20, Armour = 0, WeaponDamageSides = 10, WeaponBonus = 4,
                WeaponPen = 3, WeaponRange = 24, WeaponClip = 10, Ammo = 10, ReloadActions = 1,
                X = 3, Y = 5, Facing = "n",
            },
            new()
            {
                Id = "mark_a", Faction = "opposition", Agility = 20, Ws = 20, Bs = 20, Tgh = 11,
                Wounds = 40, WoundsMax = 40, Armour = 0, ArmourByLocation = spread,
                WeaponDamageSides = 10, WeaponBonus = 0, WeaponPen = 0, WeaponRange = 1,
                X = 3, Y = 2, Facing = "s",
            },
        };
        var encounter = TacticalLoop.StartTacticalEncounter("pier_nine_warehouse", roster, 0, catalog, maps);
        var loopRng = new TurnOrderRng(encounter.RngState, catalog);
        var shot = TacticalLoop.ResolveAttack(encounter, "acolyte_a", "mark_a", loopRng, catalog, maps, melee: false, reaction: "");
        var mapping = new Dictionary<string, object?>();
        foreach (var roll in new[] { 1, 10, 11, 20, 21, 30, 31, 70, 71, 85, 86, 100 })
            mapping[roll.ToString()] = TacticalLoop.HitLocation(roll);
        output["tactical_hit_location"] = new Dictionary<string, object?>
        {
            ["mapping"] = mapping,
            ["hit"] = shot.GetValueOrDefault("hit") is true,
            ["roll"] = Convert.ToInt32(shot["roll"]),
            ["hit_location"] = Convert.ToString(shot["hit_location"]),
            ["location_ap"] = Convert.ToInt32(shot["location_ap"]),
            ["soak"] = Convert.ToInt32(shot["soak"]),
            ["damage_dealt"] = Convert.ToInt32(shot["damage_dealt"]),
            ["defender_wounds"] = Convert.ToInt32(shot["defender_wounds"]),
            ["cover_ap"] = Convert.ToInt32(shot["cover_ap"]),
        };

        return SaveLoad.CanonicalJson(output);
    }

    sealed class SeqRng : IRng
    {
        readonly Queue<int> _values;
        public int Used { get; private set; }
        public SeqRng(IEnumerable<int> values) => _values = new Queue<int>(values);
        public int RandInt(int minInclusive, int maxInclusive)
        {
            if (_values.Count == 0) throw new InvalidOperationException($"rng exhausted at call {Used}");
            var value = _values.Dequeue();
            Used++;
            if (value < minInclusive || value > maxInclusive)
                throw new InvalidOperationException($"rng value {value} outside [{minInclusive}, {maxInclusive}]");
            return value;
        }
    }
}
