using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

// Updates a real-input playtest report.json with the runner log outcome.
// Usage: dotnet run godot/update_real_input_report.cs -- REPORT ERROR_COUNT STATUS
// Exit 0 only when the report status is "pass", the exit status is 0, and
// there were no Godot errors; exit 1 otherwise.

if (args.Length != 3
    || !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var errorCount)
    || !int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var status))
{
    Console.Error.WriteLine("usage: dotnet run godot/update_real_input_report.cs -- REPORT ERROR_COUNT STATUS");
    return 1;
}

var path = args[0];
JsonObject report;
try
{
    var parsed = JsonNode.Parse(File.ReadAllText(path));
    report = parsed as JsonObject
        ?? new JsonObject { ["status"] = "fail", ["errors"] = new JsonObject { ["messages"] = new JsonArray("report.json missing") } };
}
catch (FileNotFoundException)
{
    report = new JsonObject { ["status"] = "fail", ["errors"] = new JsonObject { ["messages"] = new JsonArray("report.json missing") } };
}
catch (JsonException)
{
    Console.Error.WriteLine($"could not parse report: {path}");
    return 1;
}

var errors = report["errors"] as JsonObject ?? new JsonObject();
report["errors"] = errors;
errors["godot"] = errorCount;
if (errorCount != 0)
{
    report["status"] = "fail";
    var messages = errors["messages"] as JsonArray ?? new JsonArray();
    errors["messages"] = messages;
    JsonNode messageNode = JsonValue.Create($"{errorCount} Godot error line(s) in the runner log");
    messages.Add(messageNode);
}
if (status != 0)
{
    report["status"] = "fail";
}

using var stream = new MemoryStream();
using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
{
    report.WriteTo(writer);
    writer.Flush();
}
var json = Encoding.UTF8.GetString(stream.ToArray()) + "\n";
File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
Console.WriteLine($"Updated {path} (godot errors: {errorCount}, exit: {status})");
return report["status"]?.GetValue<string>() == "pass" && status == 0 && errorCount == 0 ? 0 : 1;
