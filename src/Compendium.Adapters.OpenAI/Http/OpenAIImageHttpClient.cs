// -----------------------------------------------------------------------
// <copyright file="OpenAIImageHttpClient.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using Compendium.Adapters.OpenAI.Configuration;
using Compendium.Adapters.OpenAI.Http.Models;

namespace Compendium.Adapters.OpenAI.Http;

/// <summary>
/// HTTP client for OpenAI's Images API: the Bearer key, and every failure of the exchange as a typed <see cref="Error"/>.
/// </summary>
/// <remarks>
/// A request is sent once. Neither its body (the prompt, the reference images) nor the answer's (the images) is ever logged.
/// An error carries OpenAI's status, <c>code</c>, <c>type</c> and <c>param</c>, never its message, which may quote what it
/// refused; the request id is logged to find the rest at OpenAI.
/// </remarks>
internal sealed class OpenAIImageHttpClient
{
    private const int MaxTokenLength = 80;
    private const string InsufficientQuota = "insufficient_quota";

    // Refusals that are about money, not pace. OpenAI's guides "Error codes" and "Rate limits" document them on a 429, but for
    // billing_hard_limit_reached, which they do not list.
    private static readonly HashSet<string> BillingCodes = new(StringComparer.Ordinal)
    {
        "billing_not_active",
        "credit_balance_exhausted",
        "organization_spend_limit_exceeded",
        "project_spend_limit_exceeded",
        "api_key_spend_limit_exceeded",
        "organization_usage_limit_exceeded",
        InsufficientQuota,
        "billing_hard_limit_reached",
    };

    // The default encoder writes each '+' of a base64 image as six characters.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly HttpClient _httpClient;
    private readonly OpenAIImageOptions _options;
    private readonly ILogger<OpenAIImageHttpClient> _logger;

    public OpenAIImageHttpClient(HttpClient httpClient, IOptions<OpenAIImageOptions> options, ILogger<OpenAIImageHttpClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        AddHeader("Authorization", string.IsNullOrWhiteSpace(_options.ApiKey) ? null : $"Bearer {_options.ApiKey.Trim()}");
        AddHeader("OpenAI-Organization", _options.Organization);
        AddHeader("OpenAI-Project", _options.Project);
    }

    /// <summary>
    /// Sends one request: to <c>/images/edits</c> when it carries reference images, to <c>/images/generations</c> otherwise.
    /// A refusal for safety is <c>AI.ContentFiltered</c>, 401 <c>AI.InvalidApiKey</c>, an exhausted balance, quota or spend
    /// limit <c>AI.InsufficientCredits</c>, any other 429 <c>AI.RateLimitExceeded</c> (with its delay), an unknown model
    /// <c>AI.ModelNotFound</c>, a timeout <c>AI.Timeout</c>; any other answer, an unreadable body or a transport error is
    /// <c>AI.ImageGenerationFailed</c>. A cancelled <paramref name="cancellationToken"/> throws.
    /// </summary>
    public async Task<Result<OpenAIImageResponse>> SendAsync(OpenAIImageRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var url = $"{_options.BaseUrl.TrimEnd('/')}/images/{(request.Images is null ? "generations" : "edits")}";
            using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var response = await _httpClient.PostAsync(new Uri(url), content, cancellationToken);
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var refusal = await ReadRefusalAsync(body, cancellationToken);
                var error = ToError(response, refusal, request.Model);
                _logger.LogWarning(
                    "OpenAI images answered {StatusCode} ({OpenAICode}), request {RequestId}: {Code}",
                    (int)response.StatusCode,
                    refusal.Code ?? refusal.Type,
                    RequestId(response),
                    error.Code);
                return Result.Failure<OpenAIImageResponse>(error);
            }

            var answer = await JsonSerializer.DeserializeAsync<OpenAIImageResponse>(body, JsonOptions, cancellationToken);
            return answer is not null
                ? Result.Success(answer)
                : Failed("OpenAI answered with an empty body");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            _logger.LogWarning(ex, "OpenAI images request timed out");
            return Result.Failure<OpenAIImageResponse>(AIErrors.Timeout(TimeSpan.FromSeconds(_options.TimeoutSeconds)));
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "HTTP error talking to OpenAI images");
            return Failed($"HTTP error talking to OpenAI: {ex.Message}");
        }
        catch (JsonException)
        {
            _logger.LogWarning("Unreadable OpenAI images answer");
            return Failed("OpenAI answered with an unreadable body");
        }
    }

    // Without validation: a malformed value fails the request, not the constructor with the value in its message.
    private void AddHeader(string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !_httpClient.DefaultRequestHeaders.Contains(name))
        {
            _httpClient.DefaultRequestHeaders.TryAddWithoutValidation(name, value.Trim());
        }
    }

    private static Result<OpenAIImageResponse> Failed(string reason) =>
        Result.Failure<OpenAIImageResponse>(AIErrors.ImageGenerationFailed(reason));

    private static Error ToError(HttpResponseMessage response, Refusal refusal, string model)
    {
        if (refusal.Code == "moderation_blocked")
        {
            return AIErrors.ContentFiltered(refusal.ModerationStage switch
            {
                "input" => "OpenAI refused the prompt or a reference image for safety reasons.",
                "output" => "OpenAI withheld the generated image for safety reasons.",
                _ => "OpenAI refused the image generation for safety reasons.",
            });
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            return AIErrors.InvalidApiKey();
        }

        if (response.StatusCode == HttpStatusCode.PaymentRequired || IsAboutMoney(refusal))
        {
            return AIErrors.InsufficientCredits();
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            return AIErrors.RateLimitExceeded(RetryAfter(response));
        }

        if (refusal.Code == "model_not_found"
            || (refusal.Param == "model" && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound))
        {
            return AIErrors.ModelNotFound(model);
        }

        return AIErrors.ImageGenerationFailed(Describe(response, refusal));
    }

    // The type is insufficient_quota for the whole family, whatever the code; a code that is about pace still wins.
    private static bool IsAboutMoney(Refusal refusal) =>
        (refusal.Code is not null && BillingCodes.Contains(refusal.Code))
        || (refusal.Type == InsufficientQuota && refusal.Code is not ("rate_limit_exceeded" or "slow_down"));

    private static string Describe(HttpResponseMessage response, Refusal refusal)
    {
        var details = new[] { ("code", refusal.Code), ("type", refusal.Type), ("param", refusal.Param) }
            .Where(d => d.Item2 is not null)
            .Select(d => $"{d.Item1} {d.Item2}")
            .ToList();
        var status = $"OpenAI answered {(int)response.StatusCode}";
        if (details.Count > 0)
        {
            status += $" ({string.Join(", ", details)})";
        }

        return refusal.AsksForVerification
            ? $"{status}: the organization must be verified at OpenAI before it can use this model"
            : status;
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("retry-after-ms", out var values)
            && double.TryParse(
                values.First(),
                System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture,
                out var milliseconds)
            && milliseconds is > 0 and < int.MaxValue)
        {
            return TimeSpan.FromMilliseconds(milliseconds);
        }

        if (response.Headers.RetryAfter is not { } retryAfter)
        {
            return null;
        }

        if (retryAfter.Delta is { } delta)
        {
            return delta;
        }

        return retryAfter.Date is { } date && date > DateTimeOffset.UtcNow ? date - DateTimeOffset.UtcNow : null;
    }

    private static string? RequestId(HttpResponseMessage response) =>
        response.Headers.TryGetValues("x-request-id", out var values) ? Token(values.First()) : null;

    private static async Task<Refusal> ReadRefusalAsync(Stream body, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
            if (Property(document.RootElement, "error") is not { } error)
            {
                return default;
            }

            return new Refusal(
                Token(Text(error, "code")),
                Token(Text(error, "type")),
                Token(Text(error, "param")),
                Property(error, "moderation_details") is { } moderation ? Text(moderation, "moderation_stage") : null,
                Text(error, "message")?.Contains("must be verified", StringComparison.OrdinalIgnoreCase) == true);
        }
        catch (JsonException)
        {
            // Not OpenAI's error body (a proxy's page, say): the status alone.
            return default;
        }
    }

    private static JsonElement? Property(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    private static string? Text(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    // An identifier such as "invalid_value" or "images[0].image_url"; anything else is not repeated.
    private static string? Token(string? value) =>
        value is { Length: > 0 and <= MaxTokenLength } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '[' or ']')
            ? value
            : null;

    private readonly record struct Refusal(string? Code, string? Type, string? Param, string? ModerationStage, bool AsksForVerification);
}
