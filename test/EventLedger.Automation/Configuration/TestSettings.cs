namespace EventLedger.Automation.Configuration;

public sealed class TestSettings
{
    public string GatewayBaseUrl { get; set; } = "http://localhost:5000";
    public string AccountServiceBaseUrl { get; set; } = "http://localhost:5001";
    public int RequestTimeoutSeconds { get; set; } = 30;
    public ResilienceSettings Resilience { get; set; } = new();
    public DockerSettings Docker { get; set; } = new();
    public LogSettings Logs { get; set; } = new();
}

/// <summary>Mirrors the resilience configuration of the event-gateway service in docker-compose.yml (and the Gateway launch profile).</summary>
public sealed class ResilienceSettings
{
    public int MaxRetries { get; set; } = 2;
    public int TimeoutMs { get; set; } = 1000;
    public int CircuitFailureThreshold { get; set; } = 3;
    public int CircuitBreakDurationMs { get; set; } = 3000;

    public int TotalAttempts => 1 + MaxRetries;
}

public sealed class DockerSettings
{
    public bool ManageEnvironment { get; set; } = true;
    public string ComposeFile { get; set; } = "docker-compose.yml";
    public bool TearDownAfterRun { get; set; }
    public int StartupTimeoutSeconds { get; set; } = 600;
}

public sealed class LogSettings
{
    public string GatewayLogPath { get; set; } = string.Empty;
    public string AccountServiceLogPath { get; set; } = string.Empty;
}
