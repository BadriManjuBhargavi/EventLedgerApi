using EventLedger.Automation.Configuration;
using EventLedger.Automation.Helpers;

namespace EventLedger.Automation.Tests;

/// <summary>
/// Base class for failure scenarios (resiliency, degradation, trace, contract). It uses the same REAL Gateway and
/// REAL Account Service as every other suite; failures are injected into the real Account Service per account.
/// Setup/cleanup guarantee a clean slate: no active faults and a closed circuit breaker (the breaker is global
/// state of the Gateway, so it is reset before AND after each test).
/// </summary>
public abstract class FaultTestBase : ApiTestBase
{
    protected AccountFaults Faults { get; private set; } = null!;

    protected static ResilienceSettings Resilience => TestEnvironment.Settings.Resilience;

    /// <summary>Upper bound for "does not hang": every attempt may time out, plus backoff, plus generous slack.</summary>
    protected static TimeSpan MaxExpectedDuration =>
        TimeSpan.FromMilliseconds(Resilience.TotalAttempts * Resilience.TimeoutMs + 5000);

    [TestInitialize]
    public async Task InitializeFaultSupportAsync()
    {
        Faults = new AccountFaults(Accounts);
        await Faults.ClearAllAsync();
        await ResetCircuitOrFailAsync();
    }

    [TestCleanup]
    public async Task CleanupFaultSupportAsync()
    {
        if (Faults is not null)
        {
            await Faults.ClearAllAsync();
        }

        await Gateway.ResetCircuitAsync();
    }

    private async Task ResetCircuitOrFailAsync()
    {
        var reset = await Gateway.ResetCircuitAsync();
        if (!reset.IsSuccess)
        {
            Assert.Fail("Could not reset the Gateway circuit breaker. The Gateway must run with AccountService__AllowAdminReset=true " +
                        $"(docker-compose.yml or the Gateway launch profile). Response: {reset.Describe()}");
        }
    }

    protected async Task<double> CounterAsync(string name) => (await Gateway.ReadMetricsAsync()).GetValueOrDefault(name);
}
