using EventLedger.Automation.Configuration;

namespace EventLedger.Automation;

/// <summary>
/// Assembly-level lifecycle. Tests run sequentially (no [Parallelize]) on purpose: several scenarios assert on
/// shared observable state (metrics, the Gateway circuit breaker, injected faults).
/// </summary>
[TestClass]
public static class AssemblySpecific
{
    [AssemblyInitialize]
    [Timeout(900000)] // environment start-up (docker compose up --build --wait) must finish within 15 minutes
    public static async Task AssemblyInit(TestContext context)
    {
        await TestEnvironment.StartAsync();
    }

    [AssemblyCleanup]
    public static async Task AssemblyCleanup()
    {
        await TestEnvironment.StopAsync();
    }
}
