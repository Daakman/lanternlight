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
