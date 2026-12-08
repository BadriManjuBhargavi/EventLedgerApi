using System.Text.Json;
using EventLedger.Automation.Configuration;

namespace EventLedger.Automation.Helpers;

/// <summary>Reads the structured JSON log files written by the services (shared read-only with the tests).</summary>
public static class LogReader
{
    public static string? ResolveGatewayLog() => Resolve(TestEnvironment.Settings.Logs.GatewayLogPath);

    public static string? ResolveAccountServiceLog() => Resolve(TestEnvironment.Settings.Logs.AccountServiceLogPath);

    private static string? Resolve(string configured)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }
        var path = RepoLocator.Resolve(configured);
        return File.Exists(path) ? path : null;
    }

    public static IReadOnlyList<JsonElement> ReadEntries(string path)
    {
        var entries = new List<JsonElement>();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(line);
                entries.Add(doc.RootElement.Clone());
            }
            catch (JsonException)
            {
                // partially written line; ignore
            }
        }
        return entries;
    }

    public static IReadOnlyList<JsonElement> EntriesForTrace(string path, string traceId) =>
        ReadEntries(path)
            .Where(e => e.TryGetProperty("traceId", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == traceId)
            .ToList();
}
