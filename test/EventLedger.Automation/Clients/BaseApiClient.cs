using System.Diagnostics;
using System.Net;
using EventLedger.Automation.Configuration;
using RestSharp;

namespace EventLedger.Automation.Clients;

/// <summary>
/// Shared RestSharp plumbing: one place that sends requests, measures latency, flattens headers and
/// converts transport failures into an ApiResponse so tests can assert instead of catching exceptions.
/// </summary>
public abstract class BaseApiClient : IDisposable
{
    public const string TraceHeader = "Trace-ID";

    private readonly RestClient _client;

    protected BaseApiClient(string baseUrl)
    {
        BaseUrl = baseUrl;
        _client = new RestClient(new RestClientOptions(baseUrl));
    }

    public string BaseUrl { get; }

    protected async Task<ApiResponse> SendAsync(
        Method method,
        string resource,
        string? jsonBody = null,
        string? traceId = null,
        IDictionary<string, string>? headers = null)
    {
        var request = new RestRequest(resource, method);
        if (traceId is not null)
        {
            request.AddHeader(TraceHeader, traceId);
        }
        if (headers is not null)
        {
            foreach (var header in headers)
            {
                request.AddHeader(header.Key, header.Value);
            }
        }
        if (jsonBody is not null)
        {
            request.AddStringBody(jsonBody, ContentType.Json);
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(TestEnvironment.Settings.RequestTimeoutSeconds));
        var stopwatch = Stopwatch.StartNew();
        var description = $"{method.ToString().ToUpperInvariant()} {BaseUrl}/{resource.TrimStart('/')}";

        RestResponse response;
        try
        {
            response = await _client.ExecuteAsync(request, cts.Token);
        }
        catch (Exception ex)
        {
            return new ApiResponse
            {
                Request = description,
                StatusCode = 0,
                Elapsed = stopwatch.Elapsed,
                TransportError = ex.Message
            };
        }

        stopwatch.Stop();
        var flattened = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (response.Headers is not null)
        {
            foreach (var header in response.Headers)
            {
                if (header.Name is not null && header.Value is not null)
                {
                    flattened[header.Name] = header.Value;
                }
            }
        }
        if (response.ContentHeaders is not null)
        {
            foreach (var header in response.ContentHeaders)
            {
                if (header.Name is not null && header.Value is not null)
                {
                    flattened[header.Name] = header.Value;
                }
            }
        }

        return new ApiResponse
        {
            Request = description,
            StatusCode = response.StatusCode,
            Content = response.Content,
            Headers = flattened,
            Elapsed = stopwatch.Elapsed,
            TransportError = response.ErrorException?.Message
        };
    }

    public void Dispose() => _client.Dispose();
}
