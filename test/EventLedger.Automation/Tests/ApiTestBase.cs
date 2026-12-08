using System.Net;
using EventLedger.Automation.Clients;
using EventLedger.Automation.Configuration;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>
/// Base class for suites that talk to the real Gateway + Account Service.
/// Every test builds its own accounts/events from TestIds, so no cleanup of shared state is necessary
/// (documented "isolation by unique data" strategy) and the suite is repeatable.
/// </summary>
public abstract class ApiTestBase
{
    public TestContext TestContext { get; set; } = null!;

    protected static TestSettings Settings => TestEnvironment.Settings;

    protected GatewayClient Gateway { get; private set; } = null!;

    protected AccountServiceClient Accounts { get; private set; } = null!;

    [TestInitialize]
    public void InitializeClients()
    {
        Gateway = new GatewayClient(Settings.GatewayBaseUrl);
        Accounts = new AccountServiceClient(Settings.AccountServiceBaseUrl);
    }

    [TestCleanup]
    public void DisposeClients()
    {
        Gateway.Dispose();
        Accounts.Dispose();
    }

    protected async Task<EventDto> SubmitExpectingCreatedAsync(EventPayload payload, string? traceId = null)
    {
        var response = await Gateway.SubmitEventAsync(payload, traceId);
        response.ShouldHaveStatus(HttpStatusCode.Created);
        return response.Body<EventDto>();
    }

    protected async Task<List<EventDto>> GetEventsAsync(string accountId)
    {
        var response = await Gateway.GetEventsByAccountAsync(accountId);
        response.ShouldHaveStatus(HttpStatusCode.OK);
        return response.Body<List<EventDto>>();
    }

    protected async Task<BalanceDto> GetBalanceAsync(string accountId)
    {
        var response = await Gateway.GetBalanceAsync(accountId);
        response.ShouldHaveStatus(HttpStatusCode.OK);
        return response.Body<BalanceDto>();
    }

    protected async Task AssertBalanceAsync(string accountId, decimal expected)
    {
        var balance = await GetBalanceAsync(accountId);
        balance.Balance.Should().Be(expected, "balance of {0} must equal the sum of the submitted transactions", accountId);
    }
}
