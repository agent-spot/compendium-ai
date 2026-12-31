// -----------------------------------------------------------------------
// <copyright file="OpenAICompatibleHttpClient.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net.Http.Headers;
using System.Text;
using Compendium.Adapters.OpenAICompatible.Configuration;
using Polly;
using Polly.Timeout;

namespace Compendium.Adapters.OpenAICompatible.Http;

/// <summary>
/// HTTP client for the API the options describe. Answers are returned as JSON, read by path afterwards.
/// </summary>
internal sealed class OpenAICompatibleHttpClient
{
    private const string Done = "[DONE]";

    private readonly HttpClient _httpClient;
    private readonly OpenAICompatibleOptions _options;
    private readonly ILogger<OpenAICompatibleHttpClient> _logger;

    // The settings of the other adapters, so that the same body is written with the same bytes.
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public OpenAICompatibleHttpClient(
        HttpClient httpClient,
        IOptions<OpenAICompatibleOptions> options,
        ILogger<OpenAICompatibleHttpClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
        _httpClient.BaseAddress ??= new Uri(_options.BaseUrl.TrimEnd('/') + "/");
    }

    public Task<Result<JsonElement>> PostAsync(string route, JsonObject body, string model, CancellationToken cancellationToken) =>
        InTimeAsync(
            async inTime =>
            {
                var sent = await SendAsync(HttpMethod.Post, route, body, model, HttpCompletionOption.ResponseContentRead, inTime);
                if (sent.IsFailure)
                {
                    return Result.Failure<JsonElement>(sent.Error);
                }

                using var response = sent.Value;
                return Parse(await response.Content.ReadAsStringAsync(inTime), model);
            },
            cancellationToken);

    /// <summary>A GET whose answer is refused beyond <paramref name="maxBytes"/>.</summary>
    public Task<Result<JsonElement>> GetAsync(string route, int maxBytes, CancellationToken cancellationToken) =>
        InTimeAsync(
            async inTime =>
            {
                var sent = await SendAsync(HttpMethod.Get, route, null, null, HttpCompletionOption.ResponseHeadersRead, inTime);
                if (sent.IsFailure)
                {
                    return Result.Failure<JsonElement>(sent.Error);
                }

                using var response = sent.Value;
                await using var stream = await response.Content.ReadAsStreamAsync(inTime);
                using var read = new MemoryStream();
                var buffer = new byte[81_920];
                int count;
                while ((count = await stream.ReadAsync(buffer, inTime)) > 0)
                {
                    if (read.Length + count > maxBytes)
                    {
                        return Result.Failure<JsonElement>(AIErrors.ProviderError($"The answer is longer than {maxBytes} bytes."));
                    }

                    read.Write(buffer, 0, count);
                }

                return Parse(Encoding.UTF8.GetString(read.GetBuffer(), 0, (int)read.Length), null);
            },
            cancellationToken);

    /// <summary>
    /// The stream's frames. <paramref name="onDone"/> is called when its <c>[DONE]</c> is read: a stream that ends
    /// without it may have been cut. A read that fails, or an error sent in a frame, ends the stream with a failure.
    /// The time a request may take runs until the stream begins, not while it is read.
    /// </summary>
    public async IAsyncEnumerable<Result<JsonElement>> StreamAsync(
        string route,
        JsonObject body,
        string model,
        Action onDone,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var sent = await InTimeAsync(
            inTime => SendAsync(HttpMethod.Post, route, body, model, HttpCompletionOption.ResponseHeadersRead, inTime), cancellationToken);
        if (sent.IsFailure)
        {
            yield return Result.Failure<JsonElement>(sent.Error);
            yield break;
        }

        using var response = sent.Value;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        while (true)
        {
            // No yield inside a try with a catch, hence the error kept for after it.
            string? line = null;
            Error? interrupted = null;
            try
            {
                line = await reader.ReadLineAsync(cancellationToken);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "{Provider} stream cut while reading", _options.ProviderId);
                interrupted = AIErrors.StreamInterrupted($"The {_options.ProviderId} stream was cut: {Redact(ex.Message)}");
            }

            if (interrupted is not null)
            {
                yield return Result.Failure<JsonElement>(interrupted);
                yield break;
            }

            if (line is null)
            {
                yield break;
            }

            // The space after the colon is optional in server-sent events; comments and other fields are skipped.
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line[5..].Trim();
            if (data == Done)
            {
                onDone();
                yield break;
            }

            if (_options.EnableLogging)
            {
                _logger.LogDebug("{Provider} frame: {Data}", _options.ProviderId, Redact(data));
            }

            var frame = Read(data);
            if (frame is not { } json)
            {
                _logger.LogWarning("Failed to parse a {Provider} stream frame", _options.ProviderId);
                continue;
            }

            if (ErrorIn(json, model) is { } error)
            {
                yield return Result.Failure<JsonElement>(error);
                yield break;
            }

            yield return Result.Success(json);
        }
    }

    private async Task<Result<HttpResponseMessage>> SendAsync(
        HttpMethod method, string route, JsonObject? body, string? model, HttpCompletionOption completion, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, route);
        if (body is not null)
        {
            var json = body.ToJsonString(JsonOptions);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            if (_options.EnableLogging)
            {
                _logger.LogDebug("{Provider} request: {Request}", _options.ProviderId, Redact(json));
            }
        }

        AddHeaders(request.Headers);
        var response = await _httpClient.SendAsync(request, completion, cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            return Result.Success(response);
        }

        using (response)
        {
            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            var (message, code) = Describe(Read(content));
            return Result.Failure<HttpResponseMessage>(ErrorMap.For(
                _options,
                (int)response.StatusCode,
                message ?? $"HTTP {(int)response.StatusCode}",
                code,
                model,
                response.Headers.RetryAfter?.Delta));
        }
    }

    /// <summary>
    /// What <paramref name="call"/> gives within <see cref="OpenAICompatibleOptions.TimeoutSeconds"/>, all it reads
    /// included. A provider that does not answer in time, or not at all, is a failure; the caller's own cancellation is not.
    /// </summary>
    private async Task<Result<T>> InTimeAsync<T>(Func<CancellationToken, Task<Result<T>>> call, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        try
        {
            return await call(deadline.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutRejectedException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "{Provider} request timed out", _options.ProviderId);
            return Result.Failure<T>(AIErrors.Timeout(TimeSpan.FromSeconds(_options.TimeoutSeconds)));
        }
        catch (ExecutionRejectedException ex)
        {
            _logger.LogWarning(ex, "{Provider} is not called for now", _options.ProviderId);
            return Result.Failure<T>(AIErrors.ProviderUnavailable(_options.ProviderId));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            _logger.LogError(ex, "HTTP error communicating with {Provider}", _options.ProviderId);
            return Result.Failure<T>(AIErrors.ProviderError(Redact(ex.Message)));
        }
    }

    private void AddHeaders(HttpRequestHeaders headers)
    {
        foreach (var (name, value) in _options.Headers)
        {
            headers.TryAddWithoutValidation(name, value);
        }

        if (!string.IsNullOrEmpty(_options.ApiKey))
        {
            headers.TryAddWithoutValidation(
                _options.AuthHeader,
                string.IsNullOrEmpty(_options.AuthScheme) ? _options.ApiKey : $"{_options.AuthScheme} {_options.ApiKey}");
        }
    }

    private Result<JsonElement> Parse(string content, string? model)
    {
        if (_options.EnableLogging)
        {
            _logger.LogDebug("{Provider} response: {Content}", _options.ProviderId, Redact(content));
        }

        if (Read(content) is not { } json)
        {
            return Result.Failure<JsonElement>(AIErrors.ProviderError("Invalid response format"));
        }

        return ErrorIn(json, model) is { } error ? Result.Failure<JsonElement>(error) : Result.Success(json);
    }

    /// <summary>
    /// The error an answer carries under a 200, as a router does when the host behind it failed. Its code, when it is an
    /// HTTP status, reads as that status.
    /// </summary>
    private Error? ErrorIn(JsonElement json, string? model)
    {
        if (json.ValueKind != JsonValueKind.Object
            || !json.TryGetProperty("error", out var error)
            || error.ValueKind is not (JsonValueKind.Object or JsonValueKind.String))
        {
            return null;
        }

        var (message, code) = Describe(json);
        return ErrorMap.For(
            _options, int.TryParse(code, out var status) ? status : 0, message ?? "The provider returned an error.", code, model, null);
    }

    /// <summary>
    /// What an error body says: <c>error.message</c> and <c>error.code</c>, or the <c>error</c>, <c>message</c> or
    /// <c>detail</c> it has at its root, without the key. A body read in none of these ways is not passed on.
    /// </summary>
    private (string? Message, string? Code) Describe(JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } json)
        {
            return (null, null);
        }

        string? At(string path) => FieldPath.TextOf(FieldPath.One(json, path)) is { } text ? Redact(text) : null;
        return (
            At("error.message") ?? At("error") ?? At("message") ?? At("detail"),
            At("error.code") ?? At("error.type") ?? At("code"));
    }

    private string Redact(string text) =>
        string.IsNullOrEmpty(_options.ApiKey) ? text : text.Replace(_options.ApiKey, "***", StringComparison.Ordinal);

    private static JsonElement? Read(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
