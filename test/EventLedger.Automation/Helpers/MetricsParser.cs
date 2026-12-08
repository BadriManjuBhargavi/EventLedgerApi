using System.Globalization;

namespace EventLedger.Automation.Helpers;

public static class MetricsParser
{
    /// <summary>Parses Prometheus text format (unlabelled samples) into name -> value.</summary>
    public static Dictionary<string, double> Parse(string? text)
    {
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var raw in (text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.StartsWith('#'))
            {
                continue;
            }

            var space = line.LastIndexOf(' ');
            if (space <= 0)
            {
                continue;
            }

            if (double.TryParse(line[(space + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                result[line[..space]] = value;
            }
        }
        return result;
    }
}
