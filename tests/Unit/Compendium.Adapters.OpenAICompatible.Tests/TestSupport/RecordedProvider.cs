// -----------------------------------------------------------------------
// <copyright file="RecordedProvider.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;
using Microsoft.Extensions.Logging;

namespace Compendium.Adapters.OpenAICompatible.Tests.TestSupport;

/// <summary>
/// A provider that gives recorded answers, in order (the last one again after that), and keeps what it was sent.
/// </summary>
internal sealed class RecordedProvider : HttpMessageHandler
{
    public const string BaseUrl = "https://api.example.com/v1";
    public const string ApiKey = "sk-recorded-key";

    private readonly Queue<(HttpStatusCode Status, string Body, string MediaType)> _answers = new();

    public List<HttpRequestMessage> Requests { get; } = new();

    public List<string> Bodies { get; } = new();

    /// <summary>What the HTTP client logged.</summary>
    public RecordedLogs Logs { get; } = new();

    public JsonObject Body => (JsonObject)JsonNode.Parse(Bodies[^1])!;

    public RecordedProvider Answers(string body, HttpStatusCode status = HttpStatusCode.OK, string mediaType = "application/json")
    {
        _answers.Enqueue((status, body, mediaType));
        return this;
    }

    /// <summary>A stream of these frames, each a <c>data:</c> line.</summary>
    public RecordedProvider Streams(params string[] frames) =>
        Answers(string.Concat(frames.Select(f => $"data: {f}\n\n")), mediaType: "text/event-stream");

    public OpenAICompatibleAIProvider Provider(Action<OpenAICompatibleOptions>? configure = null)
    {
        var options = new OpenAICompatibleOptions { ProviderId = "recorded", BaseUrl = BaseUrl, ApiKey = ApiKey, DefaultModel = "model-1" };
        configure?.Invoke(options);
        new OpenAICompatibleOptionsValidator().Validate(null, options).FailureMessage.Should().BeNull("the options of a test are valid");
        var wrapped = Options.Create(options);
        return new OpenAICompatibleAIProvider(
            new OpenAICompatibleHttpClient(new HttpClient(this), wrapped, Logs),
            wrapped,
            NullLogger<OpenAICompatibleAIProvider>.Instance);
    }

    public static CompletionRequest Request(string model = "model-1") =>
        new() { Model = model, Messages = [Message.User("Hello")] };

    public static async Task<List<Result<CompletionChunk>>> Read(IAsyncEnumerable<Result<CompletionChunk>> stream)
    {
        var chunks = new List<Result<CompletionChunk>>();
        await foreach (var chunk in stream)
        {
            chunks.Add(chunk);
        }

        return chunks;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken));
        var (status, body, mediaType) = _answers.Count > 1 ? _answers.Dequeue() : _answers.Peek();
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
    }
}

/// <summary>The messages of a log, every level on.</summary>
internal sealed class RecordedLogs : ILogger<OpenAICompatibleHttpClient>
{
    public List<string> Messages { get; } = new();

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Messages.Add(formatter(state, exception));
}
