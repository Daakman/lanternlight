using System.Text.Json;
using Lanternfall.Core;

static class DifferentialDump
{
    static readonly Dictionary<string, int> DefaultChars = new()
    {
        ["ws"] = 40, ["bs"] = 40, ["str"] = 30, ["tgh"] = 30, ["agil"] = 40,
        ["int"] = 30, ["per"] = 30, ["wp"] = 30, ["fel"] = 30,
    };

    public static string Run()
    {
        var data = GameData.LoadFromDirectory(FindDataDir());
        var output = new Dictionary<string, object?>();

        var attacker = Char("Attacker");
        var defender = Char("Defender", armour: 1);
        var rng = new SeqRng([0, 1, 4]);
        var single = Combat.Attack(data, rng, attacker, defender, "combat_stick");
        output["single_attack"] = AttackPayload(single, defender, rng.Used);
        output["hit_location_01"] = Combat.HitLocation(data, 1);
        output["hit_location_50"] = Combat.HitLocation(data, 50);

        attacker = Char("Gunner");
        defender = Char("Target", wounds: 20, armour: 0);
        rng = new SeqRng([0, 1, 3, 5, 2, 4, 6]);
        var burst = Combat.RangedAttack(data, rng, attacker, defender, "autorifle", fireMode: "semi");
        var burstPayload = AttackPayload(burst, defender, rng.Used);
        burstPayload["ammo_spent"] = burst.AmmoSpent;
        output["burst_attack"] = burstPayload;

        var actor = Char("Sparked");
        actor.FateMax = 2;
        actor.FateCurrent = 2;
        actor.Wounds = 4;
        rng = new SeqRng([3]);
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

        rng = new SeqRng([7]);
        output["initiative"] = new Dictionary<string, object?>
        {
            ["score"] = Combat.Initiative(rng, Char("Lead")),
            ["rng_used"] = rng.Used,
        };

        var wounded = Char("Fallen", wounds: 8);
        wounded.Wounds = 0;
        output["incapacitation"] = new Dictionary<string, object?>
        {
            ["wounds"] = wounded.Wounds,
            ["incapacitated"] = wounded.Wounds <= 0,
        };

        var xpChar = Char("Scholar");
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

        return SaveLoad.CanonicalJson(output);
    }

    static Dictionary<string, object?> AttackPayload(AttackResult result, Character defender, int rngUsed) => new()
    {
        ["hit"] = result.Hit,
        ["dodged"] = result.Dodged,
        ["damage_roll"] = result.DamageRoll,
        ["damage_dealt"] = result.DamageDealt,
        ["wounds_lost"] = result.WoundsLost,
        ["critical_gained"] = result.CriticalGained,
        ["test_roll"] = result.TestRoll,
        ["hits"] = result.Hits,
        ["hit_location"] = result.HitLocation,
        ["hit_locations"] = result.HitLocations.Cast<object?>().ToList(),
        ["defender_wounds"] = defender.Wounds,
        ["defender_critical"] = defender.CriticalDamage,
        ["incapacitated"] = defender.Wounds <= 0 || defender.CriticalDamage >= defender.MaxCriticalDamage,
        ["rng_used"] = rngUsed,
    };

    static Character Char(string name, int wounds = 12, int armour = 2) => new()
    {
        Name = name,
        HomeworldId = "n/a",
        CareerId = "fixture",
        Characteristics = new Dictionary<string, int>(DefaultChars),
        Skills = [],
        MaxWounds = wounds,
        Wounds = wounds,
        ArmourRating = armour,
    };

    static string FindDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "data", "characteristics.json")))
                return Path.Combine(dir.FullName, "data");
            dir = dir.Parent;
        }
        throw new FileNotFoundException("could not locate data/characteristics.json from " + AppContext.BaseDirectory);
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
