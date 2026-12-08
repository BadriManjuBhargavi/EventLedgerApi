using EventLedger.Automation.Clients;
using EventLedger.Automation.Docker;
using EventLedger.Automation.Helpers;
using Microsoft.Extensions.Configuration;

namespace EventLedger.Automation.Configuration;

/// <summary>
/// Process-wide test environment: configuration plus optional docker-compose orchestration.
/// Every test talks to the REAL Event Gateway and the REAL Account Service - nothing is mocked.
/// </summary>
public static class TestEnvironment
{
    private static readonly Lazy<TestSettings> LazySettings = new(Load);

    public static TestSettings Settings => LazySettings.Value;

    private static TestSettings Load()
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddEnvironmentVariables() // e.g. Automation__GatewayBaseUrl=http://event-gateway:8080
            .Build();

        return configuration.GetSection("Automation").Get<TestSettings>() ?? new TestSettings();
    }

    public static async Task StartAsync()
    {
        await DockerEnvironment.EnsureUpAsync(Settings);

        using var gateway = new GatewayClient(Settings.GatewayBaseUrl);
        using var account = new AccountServiceClient(Settings.AccountServiceBaseUrl);

        await Eventually.IsTrueAsync(async () => (await gateway.GetHealthAsync()).IsSuccess,
            TimeSpan.FromSeconds(90), $"Event Gateway did not become healthy at {Settings.GatewayBaseUrl}. Is the stack running? (docker compose up --build)");
        await Eventually.IsTrueAsync(async () => (await account.GetHealthAsync()).IsSuccess,
            TimeSpan.FromSeconds(90), $"Account Service did not become healthy at {Settings.AccountServiceBaseUrl}.");
    }

    public static Task StopAsync() => DockerEnvironment.TearDownAsync(Settings);
}
