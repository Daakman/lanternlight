using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lanternfall.Core;

static class DefectFixTests
{
    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        string SaveDir() => Path.Combine(Path.GetTempPath(), "lanternfall-defect-" + Guid.NewGuid().ToString("N"));
        GameShell Fresh(string? dataDir = null, string? saveDir = null) =>
            new(dataDir ?? FindDataDir(), seed: 42, saveDirectory: saveDir ?? SaveDir());

        void FinishWizard(GameShell shell, string name = "Acolyte Vale")
        {
            shell.StartNewCampaign();
            shell.SetCharGenName(name);
            True(shell.AdvanceCharGen());
            shell.SelectHomeworld("lantern_archive");
            True(shell.AdvanceCharGen());
            shell.SelectBackground("archive_copyist");
            True(shell.AdvanceCharGen());
            shell.SelectCareer("case_scribe");
            True(shell.AdvanceCharGen());
            shell.SetStatMode("rolled");
            shell.RollCharacteristics();
            True(shell.AdvanceCharGen());
            var gen = shell.CharGenScreen();
            shell.SelectSkill(gen.Skills[0].Id);
            shell.SelectTalent(gen.Talents[0].Id);
            True(shell.AdvanceCharGen());
            shell.RollOmenPackage();
            True(shell.AdvanceCharGen());
            shell.SelectLoadout("enforcer_kit");
            True(shell.AdvanceCharGen());
            True(shell.FinishCharGen(), shell.LastError);
        }

        Test("StrList reads List of string as well as object lists", () =>
        {
            var strings = SaveLoad.StrList(new Dictionary<string, object?>
            {
                ["ids"] = new List<string> { "case_ledger", "far_glass" },
            }, "ids");
            True(strings.SequenceEqual(new[] { "case_ledger", "far_glass" }), string.Join(",", strings));

            True(SaveLoad.StrList(new Dictionary<string, object?>(), "ids").Count == 0);
            True(SaveLoad.StrList(new Dictionary<string, object?> { ["ids"] = null }, "ids").Count == 0);
            True(SaveLoad.StrList(new Dictionary<string, object?> { ["ids"] = new List<string>() }, "ids").Count == 0);

            var objects = SaveLoad.StrList(new Dictionary<string, object?>
            {
                ["ids"] = new List<object?> { "seal", null, "writ" },
            }, "ids");
            True(objects.SequenceEqual(new[] { "seal", "writ" }), string.Join(",", objects));

            True(SaveLoad.StrList(new Dictionary<string, object?> { ["ids"] = "not-a-list" }, "ids").Count == 0);
        });

        Test("SyncPartySeals copies campaign seals and leaves skirmish seals alone", () =>
        {
            var campaign = Fresh();
            FinishWizard(campaign);
            True(campaign.Party is not null && campaign.CampaignState is not null);
            Eq(campaign.CampaignState!.Seals, campaign.Party!.Seals);
            campaign.Party.Seals = campaign.CampaignState.Seals + 7;
            True(campaign.SaveGame("slot_1"), campaign.LastError);
            Eq(campaign.CampaignState.Seals, campaign.Party.Seals, "campaign save resyncs seals");

            var skirmish = Fresh();
            skirmish.QuickSkirmish();
            True(skirmish.Party is not null);
            True(skirmish.CampaignState is null);
            Eq(0, skirmish.Party!.Seals, "title skirmish keeps the party seal count");
        });

        Test("SaveSlot accepts a directory path with a trailing separator", () =>
        {
            var envelope = SaveLoad.SerializeSave("test", "slot_a", "2026-12-23T00:00:00Z", party: new Dictionary<string, object?>
            {
                ["max_size"] = 4,
                ["members"] = new List<object?>
                {
                    new Dictionary<string, object?>
                    {
                        ["id"] = "vess", ["name"] = "Vess", ["role"] = "acolyte", ["formation_slot"] = "mid", ["active"] = true,
                        ["snapshot"] = new Dictionary<string, object?> { ["name"] = "Vess", ["max_wounds"] = 12, ["wounds"] = 12 },
                    },
                },
                ["leader_id"] = "vess",
                ["seals"] = 0,
            });
            var tmp = Path.Combine(Path.GetTempPath(), "lanternfall-slot-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            var saves = Path.Combine(tmp, "saves") + Path.DirectorySeparatorChar;
            try
            {
                var written = SaveLoad.SaveSlot(saves, "slot_a", envelope);
                True((bool)written["ok"]!, written.GetValueOrDefault("error")?.ToString() ?? "");
                var loaded = SaveLoad.LoadSlot(saves, "slot_a");
                True((bool)loaded["ok"]!, loaded.GetValueOrDefault("error")?.ToString() ?? "");
                True(File.Exists(Path.Combine(tmp, "saves", "slot_a.json")));
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            }
        });

        Test("point-buy budget comes from chargen.json", () =>
        {
            var shipped = JsonDocument.Parse(File.ReadAllText(Path.Combine(FindDataDir(), "chargen.json"))).RootElement;
            var shippedBudget = shipped.GetProperty("rules").GetProperty("point_buy_free_points").GetInt32();

            var shell = Fresh();
            OpenPointBuy(shell);
            var view = shell.CharGenScreen();
            Eq(shippedBudget, view.PointBuy.Values.Sum(), "default allocation spends the chargen.json budget");
            Eq(0, view.PointBuyRemaining);
            foreach (var id in view.PointBuy.Keys.ToList())
                shell.SetPointBuy(id, 0);
            Eq(shippedBudget, shell.CharGenScreen().PointBuyRemaining, "remaining points equal chargen.json");

            var tmp = Path.Combine(Path.GetTempPath(), "lanternfall-chargen-" + Guid.NewGuid().ToString("N"));
            CopyDirectory(FindDataDir(), tmp);
            try
            {
                var chargenPath = Path.Combine(tmp, "chargen.json");
                var node = JsonNode.Parse(File.ReadAllText(chargenPath))!;
                node["rules"]!["point_buy_free_points"] = 45;
                File.WriteAllText(chargenPath, node.ToJsonString());

                var custom = Fresh(tmp);
                OpenPointBuy(custom);
                var customView = custom.CharGenScreen();
                Eq(45, customView.PointBuy.Values.Sum(), "copied catalog budget");
                foreach (var id in customView.PointBuy.Keys.ToList())
                    custom.SetPointBuy(id, 0);
                Eq(45, custom.CharGenScreen().PointBuyRemaining, "remaining points follow the copied chargen.json");
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            }
        });

        Test("unknown adversary id errors instead of falling back", () =>
        {
            var dataDir = FindDataDir();
            var skills = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "skills.json")))
                .RootElement.GetProperty("skills").EnumerateArray()
                .Select(entry => entry.GetProperty("id").GetString()!)
                .ToHashSet(StringComparer.Ordinal);
            var bestiary = Bestiary.LoadBestiary(Path.Combine(dataDir, "bestiary.json"));
            var tmpCase = Path.Combine(Path.GetTempPath(), "lanternfall-case-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var payload = JsonNode.Parse(File.ReadAllText(Path.Combine(dataDir, "cases", "ash_ledger.json")))!;
                payload["scenes"]!["cinder_warehouse"]!["choices"]![1]!["effects"]!["encounter"]!["adversary_ids"] =
                    JsonSerializer.SerializeToNode(new[] { "not_a_foe" });
                File.WriteAllText(tmpCase, payload.ToJsonString());
                try
                {
                    ContentValidator.ValidateCaseFile(tmpCase, skills, bestiary);
                    throw new InvalidOperationException("expected content validator to reject unknown adversary");
                }
                catch (Exception ex) when (ex is not InvalidOperationException || !ex.Message.Contains("expected content validator"))
                {
                    True(ex.Message.Contains("not_a_foe") || (ex is CaseEngineException caseErr && caseErr.Code == "unknown_adversary"),
                        ex.Message);
                }
            }
            finally
            {
                if (File.Exists(tmpCase)) File.Delete(tmpCase);
            }

            var shell = Fresh();
            FinishWizard(shell);
            var startBattle = typeof(GameShell).GetMethod("StartBattle", BindingFlags.Instance | BindingFlags.NonPublic);
            True(startBattle is not null, "StartBattle");
            try
            {
                startBattle!.Invoke(shell, ["pier_nine_warehouse", new[] { "not_a_foe" }, "case", "probe", false]);
                throw new InvalidOperationException("expected unknown adversary to throw");
            }
            catch (TargetInvocationException ex)
            {
                True(ex.InnerException is BestiaryException, ex.InnerException?.GetType().Name ?? "null");
                var bestiaryError = (BestiaryException)ex.InnerException!;
                Eq("unknown_adversary", bestiaryError.Code);
                True(bestiaryError.Message.Contains("not_a_foe"), bestiaryError.Message);
            }
            True(shell.Encounter is null || shell.Encounter.Combatants.Values.All(unit => unit.TemplateId != "gutter_knife_pack"),
                "unknown adversary must not spawn gutter_knife_pack");
        });

        Test("shell weapons come from the single GameData catalog", () =>
        {
            var tmp = Path.Combine(Path.GetTempPath(), "lanternfall-weapons-" + Guid.NewGuid().ToString("N"));
            CopyDirectory(FindDataDir(), tmp);
            try
            {
                var weaponsPath = Path.Combine(tmp, "weapons.json");
                var node = JsonNode.Parse(File.ReadAllText(weaponsPath))!;
                foreach (var weapon in node["weapons"]!.AsArray())
                {
                    if (weapon?["id"]?.GetValue<string>() == "enforcer_rifle")
                        weapon["name"] = "Catalog Proof Rifle";
                }
                File.WriteAllText(weaponsPath, node.ToJsonString());

                var catalog = GameData.LoadFromDirectory(tmp);
                var catalogName = catalog["weapons"].GetProperty("weapons").EnumerateArray()
                    .First(entry => entry.GetProperty("id").GetString() == "enforcer_rifle")
                    .GetProperty("name").GetString();
                Eq("Catalog Proof Rifle", catalogName);

                var shell = Fresh(tmp);
                FinishWizard(shell);
                var lead = shell.Party!.Members[0];
                shell.OpenLoadout(lead.Id);
                var loadout = shell.Loadout();
                True(loadout.Weapons.Any(item => item.Id == "enforcer_rifle" && item.Label == catalogName),
                    string.Join(", ", loadout.Weapons.Select(item => item.Label)));
                True(loadout.Summary.Contains(catalogName!), loadout.Summary);
            }
            finally
            {
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            }
        });

        return tests;
    }

    static void OpenPointBuy(GameShell shell)
    {
        shell.StartNewCampaign();
        shell.SetCharGenName("Acolyte Vale");
        True(shell.AdvanceCharGen());
        shell.SelectHomeworld("lantern_archive");
        True(shell.AdvanceCharGen());
        shell.SelectBackground("archive_copyist");
        True(shell.AdvanceCharGen());
        shell.SelectCareer("case_scribe");
        True(shell.AdvanceCharGen());
        shell.SetStatMode("point_buy");
    }

    static void CopyDirectory(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(source, dest));
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(source, dest), overwrite: true);
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }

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
}
