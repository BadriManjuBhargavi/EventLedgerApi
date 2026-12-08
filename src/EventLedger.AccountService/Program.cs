using System.Text.Json.Serialization;
using EventLedger.AccountService.Data;
using EventLedger.AccountService.Infrastructure;
using EventLedger.AccountService.Observability;
using EventLedger.AccountService.Testing;

const string ServiceName = "account-service";

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddProvider(new JsonLoggerProvider(ServiceName, builder.Configuration["Logging:JsonFile:Path"]));

var connectionString = builder.Configuration.GetConnectionString("Sqlite") ?? "Data Source=data/account-service.db";

var faultOptions = builder.Configuration.GetSection("FaultInjection").Get<FaultInjectionOptions>() ?? new FaultInjectionOptions();
builder.Services.AddSingleton(faultOptions);
builder.Services.AddSingleton<FaultInjectionState>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<MetricsRegistry>();
builder.Services.AddSingleton<IAccountLedgerStore>(sp => new AccountLedgerStore(connectionString, sp.GetRequiredService<TimeProvider>()));

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options => options.SuppressModelStateInvalidFilter = true)
    .AddJsonOptions(options => options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.Services.GetRequiredService<IAccountLedgerStore>();
app.Logger.LogInformation("{Service} starting", ServiceName);

app.UseMiddleware<RequestObservabilityMiddleware>();
if (faultOptions.Enabled)
{
    // Test environments only: lets the automation suite simulate failures of THIS real service.
    app.Logger.LogWarning("Fault injection is ENABLED (test environments only).");
    app.UseMiddleware<FaultInjectionMiddleware>();
}
app.UseSwagger();
app.UseSwaggerUI();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
app.MapControllers();

app.Run();
