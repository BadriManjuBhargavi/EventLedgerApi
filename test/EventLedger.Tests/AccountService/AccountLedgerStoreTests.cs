using EventLedger.AccountService.Data;
using EventLedger.AccountService.Models;
using FluentAssertions;

namespace EventLedger.Tests.AccountService;

[TestClass]
public class AccountLedgerStoreTests
{
    private string _dbPath = string.Empty;
    private AccountLedgerStore _store = null!;

    [TestInitialize]
    public void Init()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"ledger-{Guid.NewGuid():N}.db");
        _store = new AccountLedgerStore($"Data Source={_dbPath}");
    }

    [TestCleanup]
    public void Cleanup()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_dbPath) + "*"))
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    private static ValidatedTransaction Tx(string eventId, string type, decimal amount, string account = "acct-1", string currency = "USD", int minute = 0) =>
        new(eventId, account, type, amount, currency, new DateTimeOffset(2026, 5, 15, 10, minute, 0, TimeSpan.Zero));

    [TestMethod]
    public async Task Apply_CreditThenDebit_UpdatesBalance()
    {
        // Arrange
        await _store.ApplyAsync(Tx("e1", "CREDIT", 100m), CancellationToken.None);

        // Act
        var result = await _store.ApplyAsync(Tx("e2", "DEBIT", 30m), CancellationToken.None);

        // Assert
        result.Status.Should().Be(ApplyStatus.Applied);
        result.Account!.Balance.Should().Be(70m);
        result.Account.TransactionCount.Should().Be(2);
    }

    [TestMethod]
    public async Task Apply_SameEventTwice_AppliesOnce()
    {
        // Arrange
        await _store.ApplyAsync(Tx("e1", "CREDIT", 100m), CancellationToken.None);

        // Act
        var second = await _store.ApplyAsync(Tx("e1", "CREDIT", 100m), CancellationToken.None);

        // Assert
        second.Status.Should().Be(ApplyStatus.Duplicate);
        (await _store.GetAccountAsync("acct-1", CancellationToken.None))!.Balance.Should().Be(100m);
    }

    [TestMethod]
    public async Task Apply_SameEventDifferentAmount_IsConflict()
    {
        // Arrange
        await _store.ApplyAsync(Tx("e1", "CREDIT", 100m), CancellationToken.None);

        // Act
        var result = await _store.ApplyAsync(Tx("e1", "CREDIT", 500m), CancellationToken.None);

        // Assert
        result.Status.Should().Be(ApplyStatus.Conflict);
        (await _store.GetAccountAsync("acct-1", CancellationToken.None))!.Balance.Should().Be(100m);
    }

    [TestMethod]
    public async Task Apply_DifferentCurrencyOnExistingAccount_IsRejected()
    {
        // Arrange
        await _store.ApplyAsync(Tx("e1", "CREDIT", 100m), CancellationToken.None);

        // Act
        var result = await _store.ApplyAsync(Tx("e2", "CREDIT", 10m, currency: "EUR"), CancellationToken.None);

        // Assert
        result.Status.Should().Be(ApplyStatus.CurrencyMismatch);
        (await _store.GetAccountAsync("acct-1", CancellationToken.None))!.TransactionCount.Should().Be(1);
    }

    [TestMethod]
    public async Task Apply_OutOfOrderTimestamps_BalanceIsOrderIndependent()
    {
        // Arrange / Act
        await _store.ApplyAsync(Tx("e5", "CREDIT", 100m, minute: 5), CancellationToken.None);
        await _store.ApplyAsync(Tx("e3", "DEBIT", 20m, minute: 3), CancellationToken.None);
        var last = await _store.ApplyAsync(Tx("e4", "CREDIT", 50m, minute: 4), CancellationToken.None);

        // Assert
        last.Account!.Balance.Should().Be(130m);
        last.Account.LastEventTimestamp!.Value.Minute.Should().Be(5);
    }

    [TestMethod]
    public async Task Apply_ConcurrentDuplicates_AppliesExactlyOnce()
    {
        // Arrange
        var tx = Tx("dup", "CREDIT", 100m);

        // Act
        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => _store.ApplyAsync(tx, CancellationToken.None))));

        // Assert
        results.Count(r => r.Status == ApplyStatus.Applied).Should().Be(1);
        results.Count(r => r.Status == ApplyStatus.Duplicate).Should().Be(19);
        (await _store.GetAccountAsync("acct-1", CancellationToken.None))!.Balance.Should().Be(100m);
    }

    [TestMethod]
    public async Task Apply_DecimalAmounts_AreExact()
    {
        // Arrange
        await _store.ApplyAsync(Tx("e1", "CREDIT", 0.1m), CancellationToken.None);

        // Act
        var result = await _store.ApplyAsync(Tx("e2", "CREDIT", 0.2m), CancellationToken.None);

        // Assert
        result.Account!.Balance.Should().Be(0.3m);
    }

    [TestMethod]
    public async Task GetAccount_Unknown_ReturnsNull()
    {
        // Arrange / Act
        var account = await _store.GetAccountAsync("nope", CancellationToken.None);

        // Assert
        account.Should().BeNull();
    }
}
