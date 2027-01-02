using System.Text.Json;
using VesperInquest.Core;

/// <summary>Catalog-INV-14, 15, 49: ById, DifficultyPenalty, JsonHelpers loose reads.</summary>
static class CatalogRefactorLookupTests
{
    public static List<(string Name, Action Body)> Collect()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));
        var data = GameData.LoadFromDirectory(CatalogRefactorTemp.DataDir);

        Test("Catalog-INV-14 ById is ordinal case-sensitive and names the kind", () =>
        {
            var skills = data["skills"].GetProperty("skills");
            CatalogRefactorAssert.Eq("athletics", GameData.ById(skills, "athletics", "skill").GetProperty("id").GetString());
            CatalogRefactorAssert.Eq("athletics", GameData.ById(skills, "athletics").GetProperty("id").GetString());
            CatalogRefactorAssert.Throws<KeyNotFoundException>(() => GameData.ById(skills, "ATHLETICS", "skill"),
                "unknown skill: 'ATHLETICS'");
            CatalogRefactorAssert.Throws<KeyNotFoundException>(() => GameData.ById(skills, "nope", "skill"),
                "unknown skill: 'nope'");
            CatalogRefactorAssert.Throws<KeyNotFoundException>(() => GameData.ById(skills, "nope"),
                "unknown entry: 'nope'");
        });

        Test("Catalog-INV-15 DifficultyPenalty lowercases and rejects unknown names", () =>
        {
            CatalogRefactorAssert.Eq(30, data.DifficultyPenalty("easy"));
            CatalogRefactorAssert.Eq(30, data.DifficultyPenalty("EASY"));
            CatalogRefactorAssert.Eq(0, data.DifficultyPenalty("normal"));
            CatalogRefactorAssert.Eq(0, data.DifficultyPenalty("Normal"));
            CatalogRefactorAssert.Eq(20, data.DifficultyPenalty("hard"));
            CatalogRefactorAssert.Eq(20, data.DifficultyPenalty("HARD"));
            CatalogRefactorAssert.Eq(40, data.DifficultyPenalty("extreme"));
            CatalogRefactorAssert.Eq(40, data.DifficultyPenalty("EXTREME"));
            var routine = CatalogRefactorAssert.Throws<ArgumentException>(() => data.DifficultyPenalty("ROUTINE"));
            CatalogRefactorAssert.Eq("unknown difficulty: 'ROUTINE' (Parameter 'difficulty')", routine.Message);
            CatalogRefactorAssert.Eq("difficulty", routine.ParamName);
            var lower = CatalogRefactorAssert.Throws<ArgumentException>(() => data.DifficultyPenalty("routine"));
            CatalogRefactorAssert.Eq("unknown difficulty: 'routine' (Parameter 'difficulty')", lower.Message);
        });

        Test("Catalog-INV-49 JsonHelpers keep loose missing-property behaviour", () =>
        {
            var entry = CatalogRefactorAssert.Parse(
                """{"n":7,"s":"x","b":true,"nil":null,"arr":["a","b"],"map":{"k":3},"bad":1,"wrong":"no"}""");
            CatalogRefactorAssert.Eq(9, JsonHelpers.IntOr(entry, "missing", 9));
            CatalogRefactorAssert.Eq(7, JsonHelpers.IntOr(entry, "n", 9));
            CatalogRefactorAssert.Eq(9, JsonHelpers.IntOr(entry, "s", 9));
            CatalogRefactorAssert.Eq("fb", JsonHelpers.StringOr(entry, "missing", "fb"));
            CatalogRefactorAssert.Eq("x", JsonHelpers.StringOr(entry, "s", "fb"));
            CatalogRefactorAssert.Eq("fb", JsonHelpers.StringOr(entry, "nil", "fb"));
            CatalogRefactorAssert.Eq("fb", JsonHelpers.StringOr(entry, "n", "fb"));
            CatalogRefactorAssert.True(JsonHelpers.BoolOr(entry, "missing", true));
            CatalogRefactorAssert.True(JsonHelpers.BoolOr(entry, "b", false));
            CatalogRefactorAssert.Eq(0, JsonHelpers.IntMap(entry, "missing").Count);
            CatalogRefactorAssert.Eq(0, JsonHelpers.IntMap(entry, "arr").Count);
            CatalogRefactorAssert.Eq(3, JsonHelpers.IntMap(entry, "map")["k"]);
            CatalogRefactorAssert.Eq(0, JsonHelpers.StringList(entry, "missing").Count);
            CatalogRefactorAssert.Seq(["a", "b"], JsonHelpers.StringList(entry, "arr"));
            var boolEx = CatalogRefactorAssert.Throws<InvalidOperationException>(() => JsonHelpers.BoolOr(entry, "bad", false));
            CatalogRefactorAssert.Eq(
                "The requested operation requires an element of type 'Boolean', but the target element has type 'Number'.",
                boolEx.Message);
            var badMap = CatalogRefactorAssert.Parse("""{"map":{"k":"x"}}""");
            CatalogRefactorAssert.Throws<InvalidOperationException>(() => JsonHelpers.IntMap(badMap, "map"));
        });

        return tests;
    }
}
