// -----------------------------------------------------------------------
// <copyright file="ImageTestSupport.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text;
using Compendium.Adapters.Gemini.Http;

namespace Compendium.Adapters.Gemini.Tests.Images;

/// <summary>Answers each call from its number (from 1), and keeps what was sent.</summary>
internal sealed class ImageApiHandler(Func<int, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
{
    private int _calls;

    public ImageApiHandler(Func<int, HttpResponseMessage> answer)
        : this((call, _) => Task.FromResult(answer(call)))
    {
    }

    public int Calls => _calls;

    public ConcurrentQueue<(HttpRequestMessage Request, string Body)> Sent { get; } = new();

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var call = Interlocked.Increment(ref _calls);
        Sent.Enqueue((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
        return await answer(call, cancellationToken);
    }
}

/// <summary>Records every entry, at every level, of every logger it creates.</summary>
internal sealed class RecordingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<(string Category, string Message)> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class Logger(RecordingLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            provider.Entries.Enqueue((category, formatter(state, exception) + exception));
    }
}

internal static class ImageTestSupport
{
    public const string ApiKey = "images-test-key-do-not-leak";

    public static GeminiImageGenerator Generator(
        HttpMessageHandler handler,
        Action<GeminiImageOptions>? configure = null,
        ILoggerFactory? loggers = null)
    {
        var options = new GeminiImageOptions { ApiKey = ApiKey };
        configure?.Invoke(options);
        loggers ??= Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance;
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
        return new GeminiImageGenerator(
            new GeminiImageHttpClient(client, Options.Create(options), loggers.CreateLogger<GeminiImageHttpClient>()),
            Options.Create(options),
            loggers.CreateLogger<GeminiImageGenerator>());
    }

    public static ImageGenerationRequest Request(string prompt = "A lighthouse at dawn") => new() { Prompt = prompt };
}
