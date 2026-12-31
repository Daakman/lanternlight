using System.Text.RegularExpressions;

static class ForbiddenTermsTests
{
    // The 36 forbidden terms (Pass 2b). Every player-facing and rules-facing
    // surface in data/, src/, godot/Scripts/, design/, and README.md must use
    // Vesper Inquest's own names instead. tests/ is deliberately NOT scanned:
    // this file itself lists the terms, and LegacySaveMigrationTests holds
    // pre-rename fixtures on purpose.
    //
    // Matching: case-insensitive, word-boundary safe (lookbehind/lookahead
    // against ASCII alphanumerics so substrings inside unrelated words do
    // not count, and `_`/`-` count as boundaries), tolerant of spaces,
    // hyphens, or underscores between words of a phrase, and tolerant of a
    // trailing "s"/"es" plural on the last word.
    //
    // Documented exceptions (kept minimal and explicit):
    //  1. "lanternfall" is allowed only as an out-of-scope identifier:
    //     C# namespaces/usings and assembly/project/file-path names
    //     (Lanternfall.Core, Lanternfall.Playtester, Lanternfall.Tests,
    //     Lanternfall.TestSupport, Lanternfall.sln, Lanternfall.csproj,
    //     "Launch Lanternfall Game.bat", LANTERNFALL_* env vars,
    //     "lanternfall-playtester-*" / "lanternfall-probes-*" temp dirs,
    //     and the quoted assembly name "Lanternfall"). Any other use —
    //     e.g. prose naming the old working title — is flagged.
    //  2. Pre-rename save key literals are allowed only inside the two
    //     legacy-migration blocks of src/Lanternfall.Core/SaveLoad.cs:
    //     the LegacyKeyRenames dictionary and NormalizeHomeworldId. Those
    //     lines exist solely to read saves written before the rename; all
    //     other code must use current names. (Party.cs still falls back to
    //     legacy "insanity"/"influence" keys, which are not forbidden
    //     terms.)
    //  3. design/03-ip-and-naming.md and design/IP-PROVENANCE.md carry no
    //     exception: they were cleaned to original-content phrasing.
    //  4. The previous project directory name is allowed only on the
    //     single declaration of LegacyProjectDirectoryName in
    //     src/Lanternfall.Core/LegacySaveDirectoryMigration.cs. That
    //     constant locates pre-rename saves so they can be copied once;
    //     no prose, comment, or other code may use the old name.
    static readonly string[] ForbiddenTerms =
    [
        "warhammer", "dark heresy", "games workshop", "bolter", "lasgun",
        "psyker", "warp", "chaos", "imperium", "inquisitor", "adeptus",
        "servitor", "ork", "eldar", "tyranid", "astartes", "autogun",
        "dataslate", "tech-use", "medicae",
        "weapon skill", "ballistic skill", "fellowship", "feral world",
        "voidborn", "death world", "underhive", "hab-block", "fettered",
        "unfettered", "perils of the", "subtlety", "ubiquitous",
        "near unique", "faithful interpretation", "lanternfall",
    ];

    // Identifier-only occurrences of "lanternfall" that are not player-facing
    // content. Counted per line and subtracted from the raw match count.
    static readonly Regex[] AllowedLanternfall =
    [
        // namespace/using prefixes, known namespace segments (with any
        // further qualified type/member suffixes), project/assembly file
        // names, and the launcher batch file. A bare standalone "Lanternfall"
        // with no prefix or suffix is prose, not an identifier, and is flagged.
        new(@"(?<![A-Za-z0-9])(?:(?:namespace\s+|using\s+)Lanternfall(?:\.(?:Core|Playtester|Tests|TestSupport)(?:\.[A-Za-z_][A-Za-z0-9_]*)*)?|Lanternfall(?:\.(?:Core|Playtester|Tests|TestSupport)(?:\.[A-Za-z_][A-Za-z0-9_]*)*|\.(?:sln|csproj)| Game\.bat))(?![A-Za-z0-9.])", RegexOptions.IgnoreCase),
        new(@"\bLANTERNFALL_[A-Z0-9_]+\b"),
        new(@"""lanternfall-(?:playtester|probes)-", RegexOptions.IgnoreCase),
        new(@"""Lanternfall""", RegexOptions.IgnoreCase),
    ];

    public static List<(string Name, Action Body)> RunAll()
    {
        var tests = new List<(string, Action)>();
        void Test(string name, Action body) => tests.Add((name, body));

        Test("repo-wide forbidden terms absent from data, src, godot scripts, design, and README", () =>
        {
            var root = TestPaths.FindRepoRoot();
            var hits = new List<string>();
            foreach (var file in EnumerateScannedFiles(root))
            {
                var lines = File.ReadAllLines(file);
                var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                var legacyRanges = LegacyMigrationRanges(file, lines);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (legacyRanges.Any(range => i >= range.Start && i <= range.End))
                        continue;
                    if (IsAllowedLegacyDirectoryNameLine(file, lines[i]))
                        continue;
                    foreach (var term in ForbiddenTerms)
                    {
                        var count = PatternFor(term).Matches(lines[i]).Count;
                        if (count == 0) continue;
                        if (term == "lanternfall")
                        {
                            count -= AllowedLanternfall.Sum(re => re.Matches(lines[i]).Count);
                            if (count <= 0) continue;
                        }
                        hits.Add($"{relative}:{i + 1} [{term}] {lines[i].Trim()}");
                    }
                }
            }
            True(hits.Count == 0,
                "forbidden terms found:\n" + string.Join("\n", hits.Take(50)));
        });

        Test("forbidden-term matcher flags renamed forms and spares neighbours", () =>
        {
            True(PatternFor("weapon skill").IsMatch("Weapon Skill"), "weapon skill");
            True(PatternFor("weapon skill").IsMatch("weapon_skill"), "weapon_skill");
            True(PatternFor("weapon skill").IsMatch("weapon-skill"), "weapon-skill");
            True(PatternFor("feral world").IsMatch("feral worlds"), "feral worlds plural");
            True(PatternFor("perils of the").IsMatch("Perils of the Fall"), "perils of the fall");
            True(PatternFor("hab-block").IsMatch("hab-block"), "hab-block");
            True(PatternFor("near unique").IsMatch("near-unique"), "near-unique");
            True(PatternFor("ubiquitous").IsMatch("UBIQUITOUS"), "ubiquitous case");
            True(!PatternFor("ork").IsMatch("the work of the fork"), "work/fork spare ork");
            True(!PatternFor("cell").IsMatch("CellParty"), "CellParty spare cell");
            True(PatternFor("lanternfall").IsMatch("Lanternfall.Core"), "lanternfall raw");
            Eq(0, UnallowedLanternfallCount("namespace Lanternfall.Core;"), "namespace allowed");
            Eq(0, UnallowedLanternfallCount("using Lanternfall.Core;"), "using allowed");
            Eq(0, UnallowedLanternfallCount("Launch Lanternfall Game.bat"), "launcher allowed");
            Eq(1, UnallowedLanternfallCount("// Lanternfall was the old name"), "prose lanternfall flagged");
            True(IsAllowedLegacyDirectoryNameLine("src/Lanternfall.Core/LegacySaveDirectoryMigration.cs",
                "    public const string LegacyProjectDirectoryName = \"Lanternfall\";"), "legacy directory constant allowed");
            True(!IsAllowedLegacyDirectoryNameLine("src/Lanternfall.Core/LegacySaveDirectoryMigration.cs",
                "// Lanternfall was the old name"), "prose in migration file flagged");
            True(!IsAllowedLegacyDirectoryNameLine("src/Lanternfall.Core/SaveLoad.cs",
                "    public const string LegacyProjectDirectoryName = \"Lanternfall\";"), "constant allowed only in migration file");
        });

        return tests;
    }

    // Documented exception 4: only the constant declaration line in
    // LegacySaveDirectoryMigration.cs may name the previous project
    // directory. Everything else in that file, and the same line
    // anywhere else, is still flagged.
    static bool IsAllowedLegacyDirectoryNameLine(string file, string line)
    {
        if (!file.EndsWith("src/Lanternfall.Core/LegacySaveDirectoryMigration.cs", StringComparison.OrdinalIgnoreCase) &&
            !file.EndsWith(Path.Combine("src", "Lanternfall.Core", "LegacySaveDirectoryMigration.cs"), StringComparison.OrdinalIgnoreCase))
            return false;
        return line.Contains("const string LegacyProjectDirectoryName", StringComparison.Ordinal)
            && line.Contains("\"Lanternfall\"", StringComparison.Ordinal);
    }

    static int UnallowedLanternfallCount(string line)
    {
        var count = PatternFor("lanternfall").Matches(line).Count;
        return count - AllowedLanternfall.Sum(re => re.Matches(line).Count);
    }

    static Regex PatternFor(string term)
    {
        var words = term.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        var parts = words.Select((word, index) =>
            index == words.Length - 1 ? Regex.Escape(word) + "(?:s|es)?" : Regex.Escape(word));
        return new Regex("(?<![A-Za-z0-9])" + string.Join("[ _-]+", parts) + "(?![A-Za-z0-9])",
            RegexOptions.IgnoreCase);
    }

    static IEnumerable<string> EnumerateScannedFiles(string root)
    {
        var files = new List<string>();
        files.AddRange(Directory.EnumerateFiles(
            Path.Combine(root, "data"), "*.json", SearchOption.AllDirectories));
        files.AddRange(WalkCs(Path.Combine(root, "src")));
        files.AddRange(WalkCs(Path.Combine(root, "godot", "Scripts")));
        files.AddRange(Directory.EnumerateFiles(
            Path.Combine(root, "design"), "*.md", SearchOption.AllDirectories));
        files.Add(Path.Combine(root, "README.md"));
        files.Sort(StringComparer.Ordinal);
        return files;
    }

    static IEnumerable<string> WalkCs(string dir)
    {
        if (!Directory.Exists(dir)) yield break;
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.TopDirectoryOnly))
            yield return file;
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            if (Path.GetFileName(sub) is "bin" or "obj")
                continue;
            foreach (var nested in WalkCs(sub))
                yield return nested;
        }
    }

    // Line ranges (0-based, inclusive) in SaveLoad.cs that may contain
    // pre-rename key literals: the LegacyKeyRenames dictionary and the
    // NormalizeHomeworldId method. Empty for every other file.
    static List<(int Start, int End)> LegacyMigrationRanges(string file, string[] lines)
    {
        var ranges = new List<(int, int)>();
        if (!file.EndsWith("src/Lanternfall.Core/SaveLoad.cs", StringComparison.OrdinalIgnoreCase) &&
            !file.EndsWith(Path.Combine("src", "Lanternfall.Core", "SaveLoad.cs"), StringComparison.OrdinalIgnoreCase))
            return ranges;
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains("Dictionary<string, string> LegacyKeyRenames", StringComparison.Ordinal) ||
                lines[i].Contains("internal static string NormalizeHomeworldId", StringComparison.Ordinal))
            {
                var end = i;
                while (end < lines.Length && lines[end].Trim() != "};") end++;
                if (end < lines.Length)
                    ranges.Add((i, end));
                i = end;
            }
        }
        return ranges;
    }

    static void True(bool condition, string what = "")
    {
        if (!condition) throw new InvalidOperationException(what is { Length: > 0 } w ? w : "expected true");
    }

    static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }
}
