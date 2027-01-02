using System.Text.Json;

/// <summary>Exact-value assertions for the Catalog Stage 4 suite.</summary>
static class CatalogRefactorAssert
{
    public static void Eq<T>(T expected, T actual, string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what} expected {expected}, got {actual}");
    }

    public static void Seq(IEnumerable<string> expected, IEnumerable<string> actual, string what = "")
    {
        var left = expected.ToArray();
        var right = actual.ToArray();
        if (!left.SequenceEqual(right, StringComparer.Ordinal))
            throw new InvalidOperationException($"{what} expected [{string.Join(",", left)}], got [{string.Join(",", right)}]");
    }

    public static void True(bool condition, string what = "")
    {
        if (!condition)
            throw new InvalidOperationException(what.Length > 0 ? what : "expected true");
    }

    public static TException Throws<TException>(Action body, string? message = null, string? code = null)
        where TException : Exception
    {
        try
        {
            body();
        }
        catch (TException ex)
        {
            if (message is not null)
                Eq(message, ex.Message, typeof(TException).Name + " message");
            if (code is not null)
            {
                var codeProp = ex.GetType().GetProperty("Code");
                True(codeProp is not null, typeof(TException).Name + " has no Code");
                Eq(code, codeProp!.GetValue(ex) as string, typeof(TException).Name + " code");
            }
            return ex;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
        throw new InvalidOperationException($"expected {typeof(TException).Name}");
    }

    public static void ThrowsFile(Action body, string fileName)
    {
        var ex = Throws<FileNotFoundException>(body);
        True(ex.FileName is not null && ex.FileName.Replace('\\', '/').EndsWith(fileName, StringComparison.Ordinal),
            "missing file " + fileName + " got " + ex.FileName);
        True(ex.Message.Contains(fileName, StringComparison.Ordinal), ex.Message);
    }

    public static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
