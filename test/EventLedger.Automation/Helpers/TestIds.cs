namespace EventLedger.Automation.Helpers;

/// <summary>
/// Collision-free identifiers: every test creates its own account and event ids, so tests never depend on
/// (or are broken by) data left behind by previous runs. See README "Test data isolation".
/// </summary>
public static class TestIds
{
    private static readonly string RunId = Guid.NewGuid().ToString("N")[..8];
    private static int _counter;

    public static string NewAccountId(string prefix = "acct") => $"{prefix}-{RunId}-{Interlocked.Increment(ref _counter):D4}-{Guid.NewGuid().ToString("N")[..6]}";

    public static string NewEventId(string prefix = "evt") => $"{prefix}-{RunId}-{Interlocked.Increment(ref _counter):D4}-{Guid.NewGuid().ToString("N")[..6]}";

    public static string NewTraceId() => $"trace-{Guid.NewGuid():N}";
}
