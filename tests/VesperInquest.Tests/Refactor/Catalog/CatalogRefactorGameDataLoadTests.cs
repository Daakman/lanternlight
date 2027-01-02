using System.Text.Json;
using System.Text.Json.Nodes;
using VesperInquest.Core;

/// <summary>Catalog-INV-03..06, 48: GameData load order, clones, ignore-case keys, validator order.</summary>
static class CatalogRefactorGameDataLoadTests
{
    static readonly string[] GameDataKeys =
    [
        "characteristics", "skills", "homeworlds", "careers", "weapons", "combat", "talents", "progression",
        "corruption", "fracture", "powers", "perils", "sparks", "conditions", "armour", "gear", "investigation",
        "criticals", "shell_content", "iso_rooms",
    ];

    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var dataDir = CatalogRefactorTemp.DataDir;
        var data = GameData.LoadFromDirectory(dataDir);

        Test("Catalog-INV-03 GameData loads exactly the 20 catalog keys and omits chargen", () =>
        {
            foreach (var key in GameDataKeys)
                CatalogRefactorAssert.Eq(JsonValueKind.Object, data[key].ValueKind, key);
            CatalogRefactorAssert.Throws<KeyNotFoundException>(() => { _ = data["chargen"]; },
                "The given key 'chargen' was not present in the dictionary.");
            CatalogRefactorAssert.Throws<KeyNotFoundException>(() => { _ = data["bestiary"]; },
                "The given key 'bestiary' was not present in the dictionary.");
            CatalogRefactorAssert.Throws<KeyNotFoundException>(() => { _ = data["downtime"]; },
                "The given key 'downtime' was not present in the dictionary.");
            CatalogRefactorAssert.Throws<KeyNotFoundException>(() => { _ = data["turn_order"]; },
                "The given key 'turn_order' was not present in the dictionary.");
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.Delete(Path.Combine(tmp, "characteristics.json"));
                File.Delete(Path.Combine(tmp, "skills.json"));
                CatalogRefactorAssert.ThrowsFile(() => GameData.LoadFromDirectory(tmp), "characteristics.json");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.Delete(Path.Combine(tmp, "skills.json"));
                CatalogRefactorAssert.ThrowsFile(() => GameData.LoadFromDirectory(tmp), "skills.json");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.Delete(Path.Combine(tmp, "iso_rooms.json"));
                CatalogRefactorAssert.ThrowsFile(() => GameData.LoadFromDirectory(tmp), "iso_rooms.json");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.Delete(Path.Combine(tmp, "chargen.json"));
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.Eq(20, loaded["skills"].GetProperty("skills").GetArrayLength());
            });
        });

        Test("Catalog-INV-04 GameData clones survive parse and match a second load", () =>
        {
            var again = GameData.LoadFromDirectory(dataDir);
            foreach (var key in GameDataKeys)
            {
                CatalogRefactorAssert.Eq(data[key].GetRawText(), again[key].GetRawText(), key);
                using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, key + ".json")));
                CatalogRefactorAssert.Eq(doc.RootElement.GetRawText(), data[key].GetRawText(), key + " disk");
            }
            CatalogRefactorAssert.Eq(9, data["characteristics"].GetProperty("characteristics").GetArrayLength());
            CatalogRefactorAssert.Eq(20, data["skills"].GetProperty("skills").GetArrayLength());
            CatalogRefactorAssert.Eq(6, data["homeworlds"].GetProperty("homeworlds").GetArrayLength());
            CatalogRefactorAssert.Eq(6, data["careers"].GetProperty("careers").GetArrayLength());
            CatalogRefactorAssert.Eq(9, data["weapons"].GetProperty("weapons").GetArrayLength());
            CatalogRefactorAssert.Eq(24, data["talents"].GetProperty("talents").GetArrayLength());
            CatalogRefactorAssert.Eq(18, data["powers"].GetProperty("powers").GetArrayLength());
            CatalogRefactorAssert.Eq(5, data["powers"].GetProperty("disciplines").GetArrayLength());
            CatalogRefactorAssert.Eq(12, data["armour"].GetProperty("armour").GetArrayLength());
            CatalogRefactorAssert.Eq(14, data["gear"].GetProperty("gear").GetArrayLength());
            CatalogRefactorAssert.Eq(9, data["conditions"].GetProperty("conditions").GetArrayLength());
            CatalogRefactorAssert.Eq(5, data["sparks"].GetProperty("uses").GetArrayLength());
            CatalogRefactorAssert.Eq(12, data["perils"].GetProperty("hollow_ripples").GetArrayLength());
            CatalogRefactorAssert.Eq(12, data["perils"].GetProperty("hollow_backlash").GetArrayLength());
            CatalogRefactorAssert.Eq(23, data["iso_rooms"].GetProperty("rooms").GetArrayLength());
            CatalogRefactorAssert.Eq(24, data["iso_rooms"].GetProperty("bindings").GetArrayLength());
            CatalogRefactorAssert.Eq("emberreach_safehouse", data["iso_rooms"].GetProperty("safehouse_id").GetString());
            CatalogRefactorAssert.Eq(30, data["characteristics"].GetProperty("base_value").GetInt32());
            CatalogRefactorAssert.Eq("sunlance_rifle", data["weapons"].GetProperty("weapons")[0].GetProperty("id").GetString());
            CatalogRefactorAssert.Eq("1d10+3", data["weapons"].GetProperty("weapons")[0].GetProperty("damage").GetString());
        });

        Test("Catalog-INV-05 GameData key lookup is ordinal ignore-case", () =>
        {
            CatalogRefactorAssert.Eq(data["characteristics"].GetRawText(), data["CHARACTERISTICS"].GetRawText());
            CatalogRefactorAssert.Eq(data["iso_rooms"].GetRawText(), data["Iso_Rooms"].GetRawText());
            CatalogRefactorAssert.Eq(data["shell_content"].GetRawText(), data["SHELL_CONTENT"].GetRawText());
            CatalogRefactorAssert.Throws<KeyNotFoundException>(() => { _ = data["not_a_catalog"]; },
                "The given key 'not_a_catalog' was not present in the dictionary.");
        });

        Test("Catalog-INV-06 validator n failure means later validators have not run", () =>
        {
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "characteristics.json", n => n["characteristics"]![0]!.AsObject().Remove("abbr"));
                CatalogRefactorTemp.Mutate(tmp, "iso_rooms.json", n => n["safehouse_id"] = "missing_room");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "characteristics.json: 'mel' has no 'abbr'");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "talents.json", n => n["talents"]![0]!["category"] = "Weird");
                CatalogRefactorTemp.Mutate(tmp, "iso_rooms.json", n => n["safehouse_id"] = "missing_room");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "talents.json: 'snap_draw' has unknown category");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "corruption.json", n => n.AsObject().Remove("purification"));
                CatalogRefactorTemp.Mutate(tmp, "iso_rooms.json", n => n["safehouse_id"] = "missing_room");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "corruption.json: missing purification rules");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "shell_content.json", n => n["dialogue"]!["default_greeting"] = "Hello there");
                CatalogRefactorTemp.Mutate(tmp, "iso_rooms.json", n => n["safehouse_id"] = "missing_room");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "shell_content.json dialogue.default_greeting must include {npc}");
            });
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "iso_rooms.json", n => n["safehouse_id"] = "missing_room");
                CatalogRefactorAssert.Throws<InvalidDataException>(() => GameData.LoadFromDirectory(tmp),
                    "iso_rooms.json: safehouse_id 'missing_room' is not a room");
            });
            data.ValidateCatalogData();
            data.ValidateProgressionData();
            data.ValidateAfflictionData();
            data.ValidatePowersData();
            data.ValidateSparksGearData();
            data.ValidateInvestigationData();
            data.ValidateShellContentData(dataDir);
            data.ValidateIsoRoomsData(dataDir);
            CatalogRefactorAssert.Eq(9, data["characteristics"].GetProperty("characteristics").GetArrayLength());
        });

        Test("Catalog-INV-48 GameData.LoadFromDirectory does not call ContentValidator", () =>
        {
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                CatalogRefactorTemp.Mutate(tmp, "cases/ash_ledger.json", n =>
                {
                    foreach (var scene in n["scenes"]!.AsObject())
                    {
                        if (scene.Value?["choices"] is not System.Text.Json.Nodes.JsonArray choices) continue;
                        foreach (var choice in choices)
                        {
                            if (choice?["skill_check"] is System.Text.Json.Nodes.JsonObject skill)
                            {
                                skill["skill"] = "not_a_skill";
                                return;
                            }
                        }
                    }
                });
                var loaded = GameData.LoadFromDirectory(tmp);
                CatalogRefactorAssert.Eq(20, loaded["skills"].GetProperty("skills").GetArrayLength());
                CatalogRefactorAssert.Throws<InvalidOperationException>(() => ContentValidator.ValidateDataDirectory(tmp),
                    "ash_ledger.json choice 'search_pilings' references unknown skill 'not_a_skill'");
            });
        });

        Test("Catalog-INV-03 malformed JSON fails with the current reader error", () =>
        {
            CatalogRefactorTemp.WithCopy(tmp =>
            {
                File.WriteAllText(Path.Combine(tmp, "skills.json"), "{not json");
                var ex = CatalogRefactorAssert.Throws<JsonException>(() => GameData.LoadFromDirectory(tmp));
                CatalogRefactorAssert.Eq("'n' is an invalid start of a property name. Expected a '\"'. LineNumber: 0 | BytePositionInLine: 1.",
                    ex.Message);
            });
        });

        return tests;
    }
}
