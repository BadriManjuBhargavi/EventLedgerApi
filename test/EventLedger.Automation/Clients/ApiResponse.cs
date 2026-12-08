using System.Net;
using System.Text.Json;
using EventLedger.Automation.Helpers;

namespace EventLedger.Automation.Clients;

/// <summary>Transport-agnostic view of an HTTP response with helpers that make assertion failures readable.</summary>
public sealed class ApiResponse
{
    public required string Request { get; init; }
    public required HttpStatusCode StatusCode { get; init; }
    public string? Content { get; init; }
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public TimeSpan Elapsed { get; init; }
    public string? TransportError { get; init; }

    public bool IsSuccess => (int)StatusCode is >= 200 and < 300;

    public string? TraceId => Header("Trace-ID");

    public string? Header(string name) =>
        Headers.TryGetValue(name, out var value) ? value : null;

    public T Body<T>() =>
        Json.Deserialize<T>(Content) ?? throw new InvalidOperationException($"Response body could not be read as {typeof(T).Name}: {Describe()}");

    public JsonElement JsonBody()
    {
        using var doc = JsonDocument.Parse(Content ?? throw new InvalidOperationException($"No body: {Describe()}"));
        return doc.RootElement.Clone();
    }

    public override string ToString() => Describe();

    /// <summary>One-line description used as the "because" text of assertions.</summary>
    public string Describe() =>
        $"{Request} => {(int)StatusCode} {StatusCode} in {Elapsed.TotalMilliseconds:0}ms" +
        $"{(TransportError is null ? string.Empty : $" [transport error: {TransportError}]")}" +
        $" body: {Truncate(Content)}";

    private static string Truncate(string? value) =>
        string.IsNullOrEmpty(value) ? "<empty>" : value.Length > 600 ? value[..600] + "…" : value;
}
