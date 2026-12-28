// -----------------------------------------------------------------------
// <copyright file="GeminiImageGenerator.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Frozen;
using Compendium.Adapters.Gemini.Configuration;
using Compendium.Adapters.Gemini.Http;
using Compendium.Adapters.Gemini.Http.Models;

namespace Compendium.Adapters.Gemini.Services;

/// <summary>
/// <see cref="IImageGenerator"/> over Google's Interactions API and its image models (Nano Banana).
/// </summary>
/// <remarks>
/// <para>
/// The API has no number of images: each image asked is one call, <see cref="MaxConcurrentCalls"/> at a time. When some
/// calls fail, the images of the others are returned, with their usage alone; a failure the next call would only repeat
/// (key, credit, rate limit, unknown model) stops the calls not yet sent. A model that makes several images in one call has
/// them all returned, since they are billed.
/// </para>
/// <para>
/// No call is ever sent again. Nothing of the prompt or of the images is logged. Only the caller's own cancellation throws.
/// </para>
/// </remarks>
internal sealed class GeminiImageGenerator : IImageGenerator
{
    internal const int MaxConcurrentCalls = 4;
    internal const int MaxReferences = 14;

    // The limit Google gives for a request with inline data.
    internal const long MaxInlineBytes = 100L * 1024 * 1024;

    private static readonly FrozenSet<string> CommonAspectRatios =
        new[] { "1:1", "2:3", "3:2", "3:4", "4:3", "4:5", "5:4", "9:16", "16:9", "21:9" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> AspectRatios =
        CommonAspectRatios.Concat(["1:4", "4:1", "1:8", "8:1"]).ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> InlineMediaTypes =
        new[] { "image/png", "image/jpeg", "image/webp", "image/heic", "image/heif" }.ToFrozenSet(StringComparer.Ordinal);

    // What Google fetches from an address.
    private static readonly FrozenSet<string> UrlMediaTypes =
        new[] { "image/png", "image/jpeg", "image/webp", "image/bmp" }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> RepeatedFailures = new[]
    {
        AIErrors.InvalidApiKey().Code,
        AIErrors.InsufficientCredits().Code,
        AIErrors.RateLimitExceeded().Code,
        AIErrors.ModelNotFound(string.Empty).Code,
    }.ToFrozenSet(StringComparer.Ordinal);

    private readonly GeminiImageHttpClient _httpClient;
    private readonly GeminiImageOptions _options;
    private readonly ILogger<GeminiImageGenerator> _logger;

    public GeminiImageGenerator(
        GeminiImageHttpClient httpClient,
        IOptions<GeminiImageOptions> options,
        ILogger<GeminiImageGenerator> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<GeneratedImages>> GenerateAsync(ImageGenerationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var model = string.IsNullOrWhiteSpace(request.Model) ? _options.DefaultModel : request.Model;
        var resolution = request.Resolution ?? _options.DefaultResolution;
        if (Problem(request, model, resolution) is { } problem)
        {
            return Result.Failure<GeneratedImages>(problem);
        }

        _logger.LogDebug(
            "Asking Gemini {Model} for {Count} images, {References} references, aspect ratio {AspectRatio}, {Resolution}",
            model,
            request.Count,
            request.References.Count,
            request.AspectRatio ?? "unset",
            resolution);

        var body = GeminiImageHttpClient.Serialize(Request(request, model, resolution));
        var answers = new Result<GeminiImageInteraction>?[request.Count];
        var stopped = false;
        await Parallel.ForEachAsync(
            Enumerable.Range(0, request.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentCalls, CancellationToken = ct },
            async (index, token) =>
            {
                if (Volatile.Read(ref stopped))
                {
                    return;
                }

                var answer = await _httpClient.CreateAsync(body, model, token);
                answers[index] = answer;
                if (answer.IsFailure && RepeatedFailures.Contains(answer.Error.Code))
                {
                    Volatile.Write(ref stopped, true);
                }
            });

        return Gather(answers.OfType<Result<GeminiImageInteraction>>().ToList(), model, request.Count);
    }

    private Result<GeneratedImages> Gather(List<Result<GeminiImageInteraction>> answers, string model, int asked)
    {
        var made = answers.Where(a => a.IsSuccess).Select(a => a.Value).ToList();
        var failures = answers.Where(a => a.IsFailure).Select(a => a.Error).ToList();
        if (made.Count == 0)
        {
            return Result.Failure<GeneratedImages>(failures[0]);
        }

        if (made.Count < asked)
        {
            _logger.LogWarning(
                "Gemini answered {Made} of the {Asked} image calls: {Codes}",
                made.Count,
                asked,
                string.Join(", ", failures.Select(f => f.Code).Distinct()));
        }

        var images = made.SelectMany(m => m.Images).ToList();
        return Result.Success(new GeneratedImages
        {
            Images = images,
            Usage = new ImageGenerationUsage
            {
                Images = images.Count,
                InputTokens = Sum(made, u => u.InputTokens),
                InputImageTokens = Sum(made, u => u.InputImageTokens),
                CachedInputTokens = Sum(made, u => u.CachedInputTokens),
                OutputTokens = Sum(made, u => u.OutputTokens),
                OutputImageTokens = Sum(made, u => u.OutputImageTokens),
            },
            Model = made.Select(m => m.Model).FirstOrDefault(m => m is not null) ?? model,
        });
    }

    // Unknown as soon as one call does not give it: a partial sum would pass for the whole.
    private static int? Sum(List<GeminiImageInteraction> made, Func<ImageGenerationUsage, int?> count) =>
        made.Aggregate((int?)0, (sum, m) => sum + count(m.Usage));

    private Error? Problem(ImageGenerationRequest request, string model, ImageResolution resolution)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            return AIErrors.InvalidRequest("The prompt is empty.");
        }

        if (request.Count < 1 || request.Count > _options.MaxImagesPerRequest)
        {
            return AIErrors.InvalidRequest($"The number of images must be between 1 and {_options.MaxImagesPerRequest}, not {request.Count}.");
        }

        var ratios = model is "gemini-3-pro-image" or "gemini-2.5-flash-image" ? CommonAspectRatios : AspectRatios;
        if (request.AspectRatio is { } ratio && !ratios.Contains(ratio))
        {
            return AIErrors.InvalidRequest($"The aspect ratio is not one of those {model} makes: {string.Join(", ", ratios.Order(StringComparer.Ordinal))}.");
        }

        if (!Enum.IsDefined(resolution)
            || (resolution != ImageResolution.Standard && model is "gemini-3.1-flash-lite-image" or "gemini-2.5-flash-image"))
        {
            return AIErrors.InvalidRequest($"{model} does not make images in the {resolution} resolution.");
        }

        return ReferencesProblem(request.References);
    }

    private static Error? ReferencesProblem(IReadOnlyList<ImagePart> references)
    {
        if (references.Count > MaxReferences)
        {
            return AIErrors.InvalidRequest($"Gemini takes {MaxReferences} reference images at most, not {references.Count}.");
        }

        long inlineBytes = 0;
        for (var i = 0; i < references.Count; i++)
        {
            var reference = references[i];
            var mediaType = MediaType(reference.MediaType);
            if (reference.Bytes is { } bytes)
            {
                if (bytes.IsEmpty)
                {
                    return AIErrors.InvalidRequest($"Reference image {i + 1} is empty.");
                }

                if (!InlineMediaTypes.Contains(mediaType))
                {
                    return Unsupported(i, mediaType, InlineMediaTypes);
                }

                inlineBytes += (bytes.Length + 2L) / 3 * 4;
            }
            else if (reference.Url is { } url)
            {
                if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps)
                {
                    return AIErrors.UnsupportedContent($"Reference image {i + 1}: Gemini fetches an absolute https address only.");
                }

                if (!UrlMediaTypes.Contains(mediaType))
                {
                    return Unsupported(i, mediaType, UrlMediaTypes);
                }
            }
            else
            {
                return AIErrors.InvalidRequest($"Reference image {i + 1} has neither bytes nor an address.");
            }
        }

        return inlineBytes > MaxInlineBytes
            ? AIErrors.InvalidRequest($"The reference images are {inlineBytes} bytes in base64, more than the {MaxInlineBytes} Gemini takes in a request.")
            : null;
    }

    private static Error Unsupported(int index, string mediaType, FrozenSet<string> supported) =>
        AIErrors.UnsupportedContent(
            $"Reference image {index + 1}: '{mediaType}' is not one of the types Gemini reads here: {string.Join(", ", supported.Order(StringComparer.Ordinal))}.");

    // "Image/PNG; name=a.png" → "image/png".
    private static string MediaType(string? mediaType) =>
        (mediaType ?? string.Empty).Split(';', 2)[0].Trim().ToLowerInvariant();

    private static GeminiInteractionRequest Request(ImageGenerationRequest request, string model, ImageResolution resolution) => new()
    {
        Model = model,
        Input =
        [
            new GeminiInteractionContent { Type = "text", Text = request.Prompt },
            .. request.References.Select(r => new GeminiInteractionContent
            {
                Type = "image",
                MimeType = MediaType(r.MediaType),
                Data = r.Bytes,
                Uri = r.Bytes is null ? r.Url?.AbsoluteUri : null,
            }),
        ],
        ResponseFormat = new GeminiImageResponseFormat
        {
            AspectRatio = request.AspectRatio,
            ImageSize = resolution switch
            {
                ImageResolution.High => "2K",
                ImageResolution.UltraHigh => "4K",
                _ => "1K",
            },
        },
    };
}
