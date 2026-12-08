using System.Text.Json;

namespace EventLedger.Automation.Helpers;

/// <summary>
/// Lightweight response-contract validation. A shape file maps property name -> JSON type
/// ("string" | "number" | "boolean" | "object" | "array"); a trailing '?' on the name marks it optional.
/// Shape files live in ExpectedResponses/ and act as the executable contract of each endpoint.
/// </summary>
public static class JsonShape
{
    public static IReadOnlyList<string> Validate(string? json, string shapeJson)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return ["Response body is empty."];
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return [$"Response body is not valid JSON: {ex.Message}"];
        }

        using (doc)
        using (var shape = JsonDocument.Parse(shapeJson))
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return ["Response root is not a JSON object."];
            }

            foreach (var property in shape.RootElement.EnumerateObject())
            {
                var optional = property.Name.EndsWith('?');
                var name = optional ? property.Name[..^1] : property.Name;
                var expected = property.Value.GetString()!;

                if (!doc.RootElement.TryGetProperty(name, out var actual))
                {
                    if (!optional)
                    {
                        problems.Add($"Missing required property '{name}'.");
                    }
                    continue;
                }

                if (actual.ValueKind == JsonValueKind.Null && optional)
                {
                    continue;
                }

                if (!Matches(actual.ValueKind, expected))
                {
                    problems.Add($"Property '{name}' should be {expected} but was {actual.ValueKind}.");
                }
            }
        }

        return problems;
    }

    public static IReadOnlyList<string> ValidateFile(string? json, string shapeFileName)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ExpectedResponses", shapeFileName);
        return Validate(json, File.ReadAllText(path));
    }

    private static bool Matches(JsonValueKind kind, string expected) => expected switch
    {
        "string" => kind == JsonValueKind.String,
        "number" => kind == JsonValueKind.Number,
        "boolean" => kind is JsonValueKind.True or JsonValueKind.False,
        "object" => kind == JsonValueKind.Object,
        "array" => kind == JsonValueKind.Array,
        _ => throw new ArgumentException($"Unknown shape type '{expected}'.")
    };
}
