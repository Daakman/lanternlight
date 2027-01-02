using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using VesperInquest.Core;

/// <summary>Catalog-INV-01, 02, 50, 54: BCL-only core, no RNG draws, frozen data, surviving facades.</summary>
static class CatalogRefactorArchitectureTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("Catalog-INV-01 Core assembly references no Godot assembly", () =>
        {
            var refs = typeof(GameData).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
            CatalogRefactorAssert.True(refs.All(name => !name.Contains("Godot", StringComparison.OrdinalIgnoreCase)),
                string.Join(",", refs));
            CatalogRefactorAssert.Eq(9, refs.Length, "referenced assembly count");
            foreach (var expected in new[]
                     {
                         "System.Runtime", "System.Collections", "System.Text.Json", "System.Text.RegularExpressions",
                         "System.Linq", "System.Memory", "System.Runtime.InteropServices",
                         "System.Text.Encoding.Extensions", "System.Security.Cryptography",
                     })
                CatalogRefactorAssert.True(refs.Contains(expected), "missing ref " + expected);
        });

        Test("Catalog-INV-02 catalog loaders take no RNG and leave a seeded stream untouched", () =>
        {
            foreach (var method in new[]
                     {
                         typeof(GameData).GetMethod(nameof(GameData.LoadFromDirectory)),
                         typeof(CharGen).GetMethod(nameof(CharGen.LoadChargenData)),
                         typeof(Downtime).GetMethod(nameof(Downtime.LoadDowntime)),
                         typeof(Bestiary).GetMethod(nameof(Bestiary.LoadBestiary)),
                         typeof(Campaign).GetMethod(nameof(Campaign.LoadCampaign)),
                         typeof(TacticalLoop).GetMethod(nameof(TacticalLoop.LoadTurnOrder)),
                         typeof(TacticalGrid).GetMethod(nameof(TacticalGrid.LoadTacticalMaps)),
                         typeof(IsoRoomCatalog).GetMethod(nameof(IsoRoomCatalog.Load)),
                         typeof(TacticalCombatCatalog).GetMethod(nameof(TacticalCombatCatalog.Load)),
                         typeof(ContentValidator).GetMethod(nameof(ContentValidator.ValidateDataDirectory)),
                     })
            {
                CatalogRefactorAssert.True(method is not null, "missing loader");
                CatalogRefactorAssert.True(method!.GetParameters().All(p => p.ParameterType != typeof(IRng)),
                    method.Name + " takes IRng");
            }

            var rng = new RandomRng(42);
            var before = rng.RandInt(1, 100);
            var dataDir = CatalogRefactorTemp.DataDir;
            _ = GameData.LoadFromDirectory(dataDir);
            _ = CharGen.LoadChargenData(Path.Combine(dataDir, "chargen.json"));
            _ = Downtime.LoadDowntimeFromDirectory(dataDir);
            _ = Bestiary.LoadBestiary(Path.Combine(dataDir, "bestiary.json"));
            _ = Campaign.LoadCampaign(dataDir: dataDir);
            _ = TacticalLoop.LoadTurnOrder(Path.Combine(dataDir, "turn_order.json"));
            _ = TacticalGrid.LoadTacticalMaps(Path.Combine(dataDir, "tactical_maps.json"));
            _ = IsoRoomCatalog.Load(dataDir);
            _ = TacticalCombatCatalog.Load(dataDir);
            ContentValidator.ValidateDataDirectory(dataDir);
            var replay = new RandomRng(42);
            CatalogRefactorAssert.Eq(before, replay.RandInt(1, 100), "seed 42 first draw");
            CatalogRefactorAssert.Eq(replay.RandInt(1, 100), rng.RandInt(1, 100), "catalog load drew from RNG");
        });

        Test("Catalog-INV-50 shipped data files keep exact LF-normalized SHA-256 hashes and 29-file count", () =>
        {
            var expected = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["armour.json"] = "e27732d9baa933e8e4237b06fe93e8a713351f500f8e24e86e8cebf5b5725e88",
                ["bestiary.json"] = "f46b650adba6a3bb7ba05481f7aa75f707ee8142f1330035709aeb968ee4de33",
                ["campaigns/emberreach_arc.json"] = "6339c67b3eb86b634046d9630c1f601f12738e89328fdcbe475675683cbb07bc",
                ["careers.json"] = "201eb6fb8c7cd03ee4bdaaad2d5f2c107f713dd858a4358ae77fce044904d999",
                ["cases/ash_ledger.json"] = "77f87a91eb902d2e1f84cee515f4bd70dd4a295c25d04b75bcee9ace031a19a1",
                ["cases/cinder_choir.json"] = "cf1d9fc9737de6a29027f09a61e6adace32ff555bf6775a3812703aed960ec48",
                ["cases/lantern_vault.json"] = "2fbf5d10ff75a2748c3e096406ab85ceb8bdd573080479dbb6b8b9a719e100c4",
                ["characteristics.json"] = "bc666277c0f5b51858bcc7bd3836c564aed65a73cd593e5c11ab465e99601c8a",
                ["chargen.json"] = "9f3c9137506ad5aa9f57ecfb5f4a80eb67f81e5e3aa755ae4ad3cbd4f3a7d65f",
                ["combat.json"] = "d0958a4449705040288a85b3a4982bc9d4a66d1a60034194cc7fa4072989bbbe",
                ["conditions.json"] = "4ee46d4c77a00807027f77ab72ab380601c9c9f6615bf6a49b9eeae56f7f01a5",
                ["corruption.json"] = "0fc88b610ecd9e80f98467f265d6a0c088bbfe7263bde76dd0a7fba6573cb683",
                ["criticals.json"] = "b9efdcd1ba292287fa3e218f43b427b76484aa527b4a375d75d260dca52c264c",
                ["downtime.json"] = "7d0727f9bce520a6cebc665eec8168807cb74d6fad1cda2a43e0599fdebe50be",
                ["fracture.json"] = "dcdc36983cd074a7002b5bf34624f0b683bb1ff50e0b2a27f12b215ea6321de0",
                ["gear.json"] = "412413e8c1782032286604d0f3de7748f84e01e288815b7c886a90c4c2b88a63",
                ["homeworlds.json"] = "b1a17041d0c8c25c6922b46066916ac9cc925b0d22104f7affefb276ee230915",
                ["investigation.json"] = "ff8486e2868ea93ecb642717eb268f14409d24dc469df7adabecd1f74b163a9b",
                ["iso_rooms.json"] = "67b987ec653d13ba632aee5f35d9e972ced25a42ba1c93b161ce2625d4c7472e",
                ["perils.json"] = "1a5cd8719aee30207a3e331c5710615d1ed25305fc55e9ea5e7a417ed96b1804",
                ["powers.json"] = "b3bf04f339842aeb14a805120352fc6e8fd4ad15e3b46f30b38d158f71d63756",
                ["progression.json"] = "625a7328ae411bd143cf46ad98d80afa6d684c828ff6a247e5dd2411aa88c954",
                ["shell_content.json"] = "0720cd6737577a2c8c618d06294a3c4a6d1ab96f92afd83e37eb80f8effdaa63",
                ["skills.json"] = "0b4387518da38df1842ca5a371c61c57b820dc822c85f1eb13a5d752a84778b2",
                ["sparks.json"] = "7fb4ab7abd039e494ac59a425e6fbc1bb8369e03468a8a32d8c57d1a6c043b96",
                ["tactical_maps.json"] = "e6a498c3c8af0c7fd87433bd2fbdcd891206fbe3c7139d4c4ed55ef5ce6bdb8c",
                ["talents.json"] = "a0634cbb0f35da2be0e49e296dfc309f023c7b3ae3070cf4d7519d2814d8ce86",
                ["turn_order.json"] = "1fe1ff76a5903e095cd0511fc8c2da34b59e1de4dabcb442b23dae4ed44be743",
                ["weapons.json"] = "674a343e02c0a989178f0e6d4eb65df8b74cb6ee50213d6be71363ce1e587278",
            };
            var dataDir = CatalogRefactorTemp.DataDir;
            var files = Directory.GetFiles(dataDir, "*.json", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(dataDir, path).Replace('\\', '/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            CatalogRefactorAssert.Eq(29, files.Length, "data json count");
            CatalogRefactorAssert.Eq(29, expected.Count, "pinned hash count");
            foreach (var (relative, hash) in expected)
            {
                var bytes = File.ReadAllBytes(Path.Combine(dataDir, relative));
                var normalized = NormalizeNewlines(bytes);
                var actual = Convert.ToHexString(SHA256.HashData(normalized)).ToLowerInvariant();
                CatalogRefactorAssert.Eq(hash, actual, relative);
            }
        });

        Test("Catalog-INV-54 surviving public facade signatures stay callable", () =>
        {
            AssertMethod(typeof(GameData), nameof(GameData.LoadFromDirectory), typeof(GameData), typeof(string));
            AssertMethod(typeof(GameData), nameof(GameData.ValidateCatalogData), typeof(void));
            AssertMethod(typeof(GameData), nameof(GameData.ValidateProgressionData), typeof(void));
            AssertMethod(typeof(GameData), nameof(GameData.ValidateAfflictionData), typeof(void));
            AssertMethod(typeof(GameData), nameof(GameData.ValidatePowersData), typeof(void));
            AssertMethod(typeof(GameData), nameof(GameData.ValidateSparksGearData), typeof(void));
            AssertMethod(typeof(GameData), nameof(GameData.ValidateInvestigationData), typeof(void));
            AssertMethod(typeof(GameData), nameof(GameData.ValidateShellContentData), typeof(void), typeof(string));
            AssertMethod(typeof(GameData), nameof(GameData.ValidateIsoRoomsData), typeof(void), typeof(string));
            AssertMethod(typeof(GameData), nameof(GameData.ById), typeof(JsonElement), typeof(JsonElement), typeof(string), typeof(string));
            AssertMethod(typeof(GameData), nameof(GameData.DifficultyPenalty), typeof(int), typeof(string));
            AssertMethod(typeof(CharGen), nameof(CharGen.LoadChargenData), typeof(CharGenCatalog), typeof(string));
            AssertMethod(typeof(CharGen), nameof(CharGen.ValidateChargenData), typeof(void), typeof(JsonElement));
            AssertMethod(typeof(Downtime), nameof(Downtime.LoadDowntime), typeof(DowntimeCatalog), typeof(string));
            AssertMethod(typeof(Downtime), nameof(Downtime.LoadDowntimeFromDirectory), typeof(DowntimeCatalog), typeof(string));
            AssertMethod(typeof(Downtime), nameof(Downtime.ValidateDowntime), typeof(DowntimeCatalog), typeof(JsonElement));
            AssertMethod(typeof(Bestiary), nameof(Bestiary.LoadBestiary), typeof(BestiaryCatalog), typeof(string));
            AssertMethod(typeof(Bestiary), nameof(Bestiary.ValidateBestiary), typeof(BestiaryCatalog), typeof(JsonElement));
            AssertMethod(typeof(Campaign), nameof(Campaign.LoadCampaign), typeof(CampaignCatalog), typeof(string), typeof(string), typeof(BestiaryCatalog));
            AssertMethod(typeof(Campaign), nameof(Campaign.ValidateCampaign), typeof(CampaignCatalog), typeof(JsonElement), typeof(string), typeof(BestiaryCatalog));
            AssertMethod(typeof(TacticalLoop), nameof(TacticalLoop.LoadTurnOrder), typeof(TurnOrderCatalog), typeof(string));
            AssertMethod(typeof(TacticalLoop), nameof(TacticalLoop.ValidateTurnOrder), typeof(TurnOrderCatalog), typeof(JsonElement));
            AssertMethod(typeof(TacticalLoop), nameof(TacticalLoop.BindDataDirectory), typeof(void), typeof(string));
            AssertMethod(typeof(TacticalLoop), nameof(TacticalLoop.CombatCatalog), typeof(TacticalCombatCatalog), typeof(string));
            AssertMethod(typeof(TacticalGrid), nameof(TacticalGrid.LoadTacticalMaps), typeof(JsonElement), typeof(string));
            AssertMethod(typeof(TacticalGrid), nameof(TacticalGrid.ValidateTacticalMaps), typeof(JsonElement), typeof(JsonElement));
            AssertMethod(typeof(IsoRoomCatalog), nameof(IsoRoomCatalog.Load), typeof(JsonElement), typeof(string));
            AssertMethod(typeof(IsoRoomCatalog), nameof(IsoRoomCatalog.Validate), typeof(void), typeof(JsonElement), typeof(string));
            AssertMethod(typeof(ContentValidator), nameof(ContentValidator.ValidateDataDirectory), typeof(void), typeof(string));
            AssertMethod(typeof(ShellContent), nameof(ShellContent.FromGameData), typeof(ShellContent), typeof(GameData));
            AssertMethod(typeof(TurnOrderRules), nameof(TurnOrderRules.Parse), typeof(TurnOrderRules), typeof(JsonElement));
            AssertMethod(typeof(TacticalCombatCatalog), nameof(TacticalCombatCatalog.Load), typeof(TacticalCombatCatalog), typeof(string));
            CatalogRefactorAssert.Eq("iso_rooms.json", IsoRoomCatalog.FileName);
            CatalogRefactorAssert.Eq("emberreach_safehouse", IsoRoomCatalog.SafehouseRoomId);
        });

        return tests;
    }

    static byte[] NormalizeNewlines(byte[] bytes)
    {
        var text = System.Text.Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal);
        return System.Text.Encoding.UTF8.GetBytes(text);
    }

    static void AssertMethod(Type type, string name, Type returns, params Type[] args)
    {
        var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance, args);
        CatalogRefactorAssert.True(method is not null, type.Name + "." + name + " missing");
        CatalogRefactorAssert.Eq(returns, method!.ReturnType, type.Name + "." + name + " return");
    }
}
