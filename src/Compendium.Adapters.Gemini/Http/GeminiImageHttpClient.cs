// -----------------------------------------------------------------------
// <copyright file="GeminiImageHttpClient.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using Compendium.Adapters.Gemini.Configuration;
using Compendium.Adapters.Gemini.Http.Models;

namespace Compendium.Adapters.Gemini.Http;

/// <summary>
/// HTTP client for Google's Interactions API, for images: the key in its header, and every failure of the exchange as a
/// typed <see cref="Error"/>.
/// </summary>
/// <remarks>
/// Neither the request (the prompt, the reference images) nor the answer (the images) is ever logged. An error carries
/// Google's code and the status, never Google's message, which may quote the request.
/// </remarks>
internal sealed class GeminiImageHttpClient
{
    internal const string ApiKeyHeader = "x-goog-api-key";

    // Fixes the shape of the exchange: Google changes it from one revision to the next.
    internal const string ApiRevisionHeader = "Api-Revision";
    internal const string ApiRevision = "2026-05-20";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _httpClient;
    private readonly GeminiImageOptions _options;
    private readonly ILogger<GeminiImageHttpClient> _logger;

    public GeminiImageHttpClient(HttpClient httpClient, IOptions<GeminiImageOptions> options, ILogger<GeminiImageHttpClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    private Uri InteractionsUrl => new($"{_options.BaseUrl.TrimEnd('/')}/{_options.ApiVersion.Trim('/')}/interactions");

    /// <summary>The body of a request, made once for all the calls that send it.</summary>
    public static byte[] Serialize(GeminiInteractionRequest request) => JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions);

    /// <summary>
    /// Sends one generation, once. A cancelled <paramref name="cancellationToken"/> throws; every other failure is a result.
    /// </summary>
    /// <param name="body">The request's body (<see cref="Serialize"/>).</param>
    /// <param name="model">The model the body names, for the error when it does not exist.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<Result<GeminiImageInteraction>> CreateAsync(byte[] body, string model, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, InteractionsUrl) { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            request.Headers.TryAddWithoutValidation(ApiKeyHeader, _options.ApiKey.Trim());
            request.Headers.TryAddWithoutValidation(ApiRevisionHeader, ApiRevision);

            // The whole answer is read here, within the client's timeout.
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var error = await ErrorAsync(response, stream, model, cancellationToken);
                _logger.LogWarning("Gemini image generation answered {StatusCode}: {Code}", (int)response.StatusCode, error.Code);
                return Result.Failure<GeminiImageInteraction>(error);
            }

            using var answer = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            return GeminiInteractionReader.Read(answer.RootElement);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Gemini image generation timed out after {TimeoutSeconds} seconds", _options.TimeoutSeconds);
            return Result.Failure<GeminiImageInteraction>(AIErrors.Timeout(TimeSpan.FromSeconds(_options.TimeoutSeconds)));
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "HTTP error talking to Gemini image generation");
            return Result.Failure<GeminiImageInteraction>(
                AIErrors.ImageGenerationFailed($"HTTP error talking to Google ({ex.HttpRequestError})"));
        }
        catch (JsonException)
        {
            _logger.LogWarning("Unreadable Gemini image generation answer");
            return Result.Failure<GeminiImageInteraction>(AIErrors.ImageGenerationFailed("Google answered with an unreadable body"));
        }
    }

    private static async Task<Error> ErrorAsync(HttpResponseMessage response, Stream stream, string model, CancellationToken cancellationToken)
    {
        string? code = null;
        var invalidKey = false;
        try
        {
            using var body = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            if (GeminiInteractionReader.Property(body.RootElement, "error") is { } error)
            {
                code = GeminiInteractionReader.ErrorCode(error);

                // Google's older error shape, still possible before the request reaches the Interactions API: a 400 whose
                // details say that the key is not valid.
                invalidKey = GeminiInteractionReader.Items(error, "details")
                    .Any(d => GeminiInteractionReader.Text(d, "reason") == "API_KEY_INVALID");
            }
        }
        catch (JsonException)
        {
            // Not Google's error body (a proxy's page, say): the status alone.
        }

        if (invalidKey)
        {
            return AIErrors.InvalidApiKey();
        }

        if (GeminiInteractionReader.Blocked(code) is { } blocked)
        {
            return blocked;
        }

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AIErrors.InvalidApiKey(),
            HttpStatusCode.PaymentRequired => AIErrors.InsufficientCredits(),
            HttpStatusCode.TooManyRequests => AIErrors.RateLimitExceeded(RetryAfter(response)),

            // A 404 without Google's code comes from a wrong BaseUrl or ApiVersion, not from the model.
            HttpStatusCode.NotFound when code is "model_not_found" or "not_found" => AIErrors.ModelNotFound(model),
            _ => AIErrors.ImageGenerationFailed(
                code is null ? $"Google answered {(int)response.StatusCode}" : $"Google answered {(int)response.StatusCode} ({code})"),
        };
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response) => response.Headers.RetryAfter switch
    {
        { Delta: { } delta } => delta,
        { Date: { } date } when date > DateTimeOffset.UtcNow => date - DateTimeOffset.UtcNow,
        _ => null,
    };
}
