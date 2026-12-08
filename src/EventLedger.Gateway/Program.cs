using System.Text.Json.Serialization;
using EventLedger.Gateway.Data;
using EventLedger.Gateway.Infrastructure;
using EventLedger.Gateway.Observability;
using EventLedger.Gateway.Resilience;
using EventLedger.Gateway.Services;

const string ServiceName = "event-gateway";

var builder = WebApplication.CreateBuilder(args);

// Structured JSON logging (console + file), carrying the traceId of the current request.
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new JsonLoggerProvider(ServiceName, builder.Configuration["Logging:JsonFile:Path"]));

var accountOptions = builder.Configuration.GetSection(AccountServiceOptions.SectionName).Get<AccountServiceOptions>()
                     ?? new AccountServiceOptions();
var connectionString = builder.Configuration.GetConnectionString("Sqlite") ?? "Data Source=data/gateway.db";

builder.Services.AddSingleton(accountOptions);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<MetricsRegistry>();
builder.Services.AddSingleton<StripedAsyncLock>();
builder.Services.AddSingleton<ICircuitBreaker>(_ => new CircuitBreaker(
    accountOptions.CircuitBreaker.FailureThreshold,
    TimeSpan.FromMilliseconds(accountOptions.CircuitBreaker.BreakDurationMs)));
builder.Services.AddSingleton<IEventRepository>(_ => new SqliteEventRepository(connectionString));

// Timeouts are enforced per attempt inside AccountServiceClient, so the HttpClient itself never times out.
builder.Services.AddHttpClient<IAccountServiceClient, AccountServiceClient>(client =>
{
    client.BaseAddress = new Uri(accountOptions.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = Timeout.InfiniteTimeSpan;
});
builder.Services.AddScoped<IEventService, EventService>();

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        // Binding/JSON errors are turned into our own ErrorResponse by the controllers.
        options.SuppressModelStateInvalidFilter = true;
    })
    .AddJsonOptions(options => options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Create the schema eagerly so a broken database fails fast at startup.
app.Services.GetRequiredService<IEventRepository>();
app.Logger.LogInformation("{Service} starting. Account Service base URL: {BaseUrl}, timeout {TimeoutMs}ms, retries {Retries}",
    ServiceName, accountOptions.BaseUrl, accountOptions.TimeoutMs, accountOptions.MaxRetries);

app.UseMiddleware<RequestObservabilityMiddleware>();
app.UseSwagger();
app.UseSwaggerUI();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
app.MapControllers();

app.Run();
