using System.Collections.Concurrent;
using System.Net;
using System.Text;
using api.Services;
using Microsoft.Extensions.Logging;

namespace api.Tests.Integration.Investments;

// A recorded outgoing request, with its body read before the client disposes it.
public sealed record SentRequest(HttpMethod Method, Uri Uri, string? Authorization, string Body);

// Stands in for IOL and dolarapi: every request is recorded and answered by `respond`.
public sealed class StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
{
    public ConcurrentQueue<SentRequest> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        Requests.Enqueue(new SentRequest(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));
        return respond(request, body);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status) { Content = new StringContent("") };
}

// Named clients like Program.cs registers them, with the stubs underneath. Without a
// `history` stub, the dollar history client fails like a provider that is down.
public sealed class FakeHttpClientFactory(StubHandler iol, StubHandler dollar, StubHandler? history = null) : IHttpClientFactory
{
    public static readonly Uri IolBase = new("https://iol.test/");
    public static readonly Uri DollarBase = new("https://dolar.test/");
    public static readonly Uri HistoryBase = new("https://dolar-history.test/");
    private static readonly StubHandler Down = new((_, _) => throw new HttpRequestException("down"));

    public HttpClient CreateClient(string name) => name switch
    {
        InvestmentQuoteService.IolClient => new HttpClient(iol, disposeHandler: false) { BaseAddress = IolBase },
        InvestmentQuoteService.DollarClient => new HttpClient(dollar, disposeHandler: false) { BaseAddress = DollarBase },
        InvestmentRateService.HistoryClient => new HttpClient(history ?? Down, disposeHandler: false) { BaseAddress = HistoryBase },
        _ => throw new InvalidOperationException($"Unexpected client {name}"),
    };
}

// Keeps every log line (formatted message, structured values and exception) to check
// nothing sensitive gets logged.
public sealed class CapturingLogger<T> : ILogger<T>
{
    public ConcurrentQueue<(LogLevel Level, string Text)> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var text = new StringBuilder(formatter(state, exception));
        if (state is IEnumerable<KeyValuePair<string, object?>> values)
            foreach (var (key, value) in values)
                text.Append($" | {key}={value}");
        if (exception != null)
            text.Append(" | ").Append(exception);
        Entries.Enqueue((logLevel, text.ToString()));
    }

    public string All => string.Join("\n", Entries.Select(e => e.Text));
}
