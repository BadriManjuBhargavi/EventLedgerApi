namespace EventLedger.Gateway.Observability;

public static class MetricNames
{
    public const string Requests = "gateway_requests_total";
    public const string RequestFailures = "gateway_request_failures_total";
    public const string RequestDurationMsSum = "gateway_request_duration_ms_sum";
    public const string RequestDurationMsCount = "gateway_request_duration_ms_count";
    public const string DownstreamCalls = "gateway_downstream_calls_total";
    public const string DownstreamFailures = "gateway_downstream_failures_total";
    public const string DownstreamRetries = "gateway_downstream_retries_total";
    public const string CircuitOpenRejections = "gateway_circuit_open_rejections_total";
    public const string EventsCreated = "gateway_events_created_total";
    public const string DuplicateEvents = "gateway_duplicate_events_total";
    public const string CircuitState = "gateway_circuit_state";

    public static readonly string[] Counters =
    [
        Requests, RequestFailures, RequestDurationMsSum, RequestDurationMsCount,
        DownstreamCalls, DownstreamFailures, DownstreamRetries, CircuitOpenRejections,
        EventsCreated, DuplicateEvents
    ];
}
