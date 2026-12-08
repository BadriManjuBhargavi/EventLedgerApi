using System.Net;
using EventLedger.Automation.Clients;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>End-to-end: client -> Gateway -> Account Service -> back, verifying responses AND final system state in both services.</summary>
[TestClass]
[TestCategory("Integration")]
public class IntegrationTests : ApiTestBase
{
    [TestMethod]
    public async Task CreditCreditDebit_EndToEnd_ResultsInBalance120()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        var credit100 = EventBuilder.New(accountId).Credit(100m).AtMinute(1).Build();
        var credit50 = EventBuilder.New(accountId).Credit(50m).AtMinute(2).Build();
        var debit30 = EventBuilder.New(accountId).Debit(30m).AtMinute(3).Build();

        // Act
        var responses = new List<ApiResponse>();
        foreach (var p in new[] { credit100, credit50, debit30 })
        {
            responses.Add(await Gateway.SubmitEventAsync(p));
        }
        var gatewayBalance = await Gateway.GetBalanceAsync(accountId);
        var accountBalance = await Accounts.GetBalanceAsync(accountId);
        var accountInfo = await Accounts.GetAccountAsync(accountId);
        var events = await GetEventsAsync(accountId);

        // Assert - API responses
        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created);
        responses.Select(r => r.Body<EventDto>().Status).Should().OnlyContain(s => s == "APPLIED");

        // Assert - final state through the Gateway
        gatewayBalance.ShouldHaveStatus(HttpStatusCode.OK).Body<BalanceDto>().Balance.Should().Be(120m);
        events.Select(e => e.EventId).Should().Equal(credit100.EventId, credit50.EventId, debit30.EventId);

        // Assert - final state inside the Account Service (the system of record for balances)
        accountBalance.ShouldHaveStatus(HttpStatusCode.OK).Body<BalanceDto>().Balance.Should().Be(120m);
        var info = accountInfo.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("account-response.json").Body<AccountDto>();
        info.TransactionCount.Should().Be(3);
        info.Currency.Should().Be("USD");
        info.LastEventTimestamp.Should().Be(debit30.EventTimestamp);
    }

    [TestMethod]
    public async Task GatewayAndAccountServiceBalances_AreAlwaysConsistent()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        for (var i = 1; i <= 6; i++)
        {
            await SubmitExpectingCreatedAsync(i % 2 == 0
                ? EventBuilder.New(accountId).Debit(i).AtMinute(i).Build()
                : EventBuilder.New(accountId).Credit(i * 10).AtMinute(i).Build());
        }

        // Act
        var viaGateway = await GetBalanceAsync(accountId);
        var direct = (await Accounts.GetBalanceAsync(accountId)).Body<BalanceDto>();

        // Assert
        viaGateway.Balance.Should().Be(direct.Balance);
        viaGateway.TransactionCount.Should().Be(direct.TransactionCount).And.Be(6);
    }

    [TestMethod]
    public async Task EventsOfDifferentAccounts_DoNotAffectEachOthersBalance()
    {
        // Arrange
        var a = TestIds.NewAccountId();
        var b = TestIds.NewAccountId();

        // Act
        await SubmitExpectingCreatedAsync(EventBuilder.New(a).Credit(500m).Build());
        await SubmitExpectingCreatedAsync(EventBuilder.New(b).Credit(7m).Build());

        // Assert
        await AssertBalanceAsync(a, 500m);
        await AssertBalanceAsync(b, 7m);
    }
}
