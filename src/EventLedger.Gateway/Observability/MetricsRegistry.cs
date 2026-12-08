using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace EventLedger.Gateway.Observability;

/// <summary>Minimal thread-safe counter/gauge registry rendered in Prometheus text exposition format.</summary>
public sealed class MetricsRegistry
{
    private readonly ConcurrentDictionary<string, long> _counters = new();
    private readonly ConcurrentDictionary<string, long> _gauges = new();

    public MetricsRegistry()
    {
        foreach (var name in MetricNames.Counters)
        {
            _counters.TryAdd(name, 0);
        }
        _gauges.TryAdd(MetricNames.CircuitState, 0);
    }

    public void Increment(string name, long by = 1) => _counters.AddOrUpdate(name, by, (_, current) => current + by);

    public void SetGauge(string name, long value) => _gauges[name] = value;

    public long GetCounter(string name) => _counters.TryGetValue(name, out var value) ? value : 0;

    public string RenderPrometheus()
    {
        var sb = new StringBuilder();
        foreach (var pair in _counters.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sb.Append("# TYPE ").Append(pair.Key).Append(" counter\n");
            sb.Append(pair.Key).Append(' ').Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        foreach (var pair in _gauges.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sb.Append("# TYPE ").Append(pair.Key).Append(" gauge\n");
            sb.Append(pair.Key).Append(' ').Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        return sb.ToString();
    }
}
