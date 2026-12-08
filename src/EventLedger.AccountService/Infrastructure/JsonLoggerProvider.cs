using System.Text.Encodings.Web;
using System.Text.Json;

namespace EventLedger.AccountService.Infrastructure;

/// <summary>
/// Writes one structured JSON document per log line to the console and (optionally) to a file:
/// { "timestamp", "level", "service", "traceId", "category", "message" }.
/// The traceId is taken from the "trace_id" logging scope pushed by the request middleware.
/// </summary>
public sealed class JsonLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    public const string TraceScopeKey = "trace_id";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly string _service;
    private readonly string? _filePath;
    private readonly object _writeLock = new();
    private IExternalScopeProvider _scopeProvider = new LoggerExternalScopeProvider();

    public JsonLoggerProvider(string service, string? filePath)
    {
        _service = service;
        if (!string.IsNullOrWhiteSpace(filePath))
        {
            _filePath = Path.GetFullPath(filePath);
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new JsonLogger(categoryName, this);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopeProvider = scopeProvider;

    public void Dispose() { }

    private string? ResolveTraceId()
    {
        var holder = new string?[1];
        _scopeProvider.ForEachScope((scope, state) =>
        {
            if (scope is IEnumerable<KeyValuePair<string, object>> pairs)
            {
                foreach (var pair in pairs)
                {
                    if (pair.Key == TraceScopeKey)
                    {
                        state[0] = pair.Value?.ToString();
                    }
                }
            }
        }, holder);
        return holder[0];
    }

    private void Write(string category, LogLevel level, string message, Exception? exception)
    {
        var entry = new Dictionary<string, object?>
        {
            ["timestamp"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
            ["level"] = level.ToString(),
            ["service"] = _service,
            ["traceId"] = ResolveTraceId(),
            ["category"] = category,
            ["message"] = message
        };
        if (exception is not null)
        {
            entry["exception"] = exception.ToString();
        }

        var line = JsonSerializer.Serialize(entry, SerializerOptions);
        lock (_writeLock)
        {
            Console.Out.WriteLine(line);
            if (_filePath is not null)
            {
                try
                {
                    File.AppendAllText(_filePath, line + Environment.NewLine);
                }
                catch (IOException)
                {
                    // Never let a logging failure break request processing.
                }
            }
        }
    }

    private sealed class JsonLogger(string category, JsonLoggerProvider provider) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            => provider._scopeProvider.Push(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            provider.Write(category, logLevel, formatter(state, exception), exception);
        }
    }
}
