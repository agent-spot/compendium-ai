// -----------------------------------------------------------------------
// <copyright file="OpenAIImageGenerator.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.OpenAI.Configuration;
using Compendium.Adapters.OpenAI.Http;
using Compendium.Adapters.OpenAI.Http.Models;

namespace Compendium.Adapters.OpenAI.Services;

/// <summary>
/// <see cref="IImageGenerator"/> over OpenAI's Images API: <c>POST /v1/images/generations</c> from a text alone,
/// <c>POST /v1/images/edits</c> as soon as there is a reference image.
/// </summary>
/// <remarks>
/// <para>
/// A reference goes as a base64 data URL, or as its address when it has no bytes: OpenAI fetches it. The size sent is
/// described in <see cref="OpenAIImageSize"/>. What OpenAI would refuse is refused before any request: an empty prompt or one
/// over 32,000 characters, a count outside 1 to <see cref="OpenAIImageOptions.MaxImagesPerRequest"/>, more than 16 references, one over
/// 20,971,520 characters once a data URL (about 15.7 MB), a malformed or unsupported ratio are <c>AI.InvalidRequest</c>; a
/// reference that is not PNG, JPEG or WebP is <c>AI.UnsupportedContent</c>.
/// </para>
/// <para>
/// The images are returned as OpenAI made them. One that cannot be read beside others that can is left out, with a warning:
/// the others are billed, and are not lost with it.
/// </para>
/// <para>
/// Every failure is a <see cref="Result"/>, never an exception (see <see cref="OpenAIImageHttpClient.SendAsync"/> for the
/// errors of the exchange); only the caller's own cancellation throws. No request is ever sent again.
/// </para>
/// </remarks>
internal sealed class OpenAIImageGenerator : IImageGenerator
{
    internal const int MaxPromptCharacters = 32_000;
    internal const int MaxReferences = 16;
    internal const int MaxImageUrlCharacters = 20_971_520;

    private static readonly HashSet<string> ReferenceMediaTypes = new(StringComparer.Ordinal)
    {
        "image/png",
        "image/jpeg",
        "image/webp",
    };

    private readonly OpenAIImageHttpClient _httpClient;
    private readonly OpenAIImageOptions _options;
    private readonly ILogger<OpenAIImageGenerator> _logger;

    public OpenAIImageGenerator(OpenAIImageHttpClient httpClient, IOptions<OpenAIImageOptions> options, ILogger<OpenAIImageGenerator> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<GeneratedImages>> GenerateAsync(ImageGenerationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_options.Problem() is { } problem)
        {
            return Result.Failure<GeneratedImages>(
                AIErrors.ImageGenerationFailed($"the OpenAI image generation is misconfigured: {problem}"));
        }

        var references = request.References ?? [];
        if (Invalid(request, references) is { } invalid)
        {
            return Result.Failure<GeneratedImages>(invalid);
        }

        var size = OpenAIImageSize.For(request.AspectRatio, request.Resolution, _options.DefaultResolution);
        if (size.IsFailure)
        {
            return Result.Failure<GeneratedImages>(size.Error);
        }

        var model = string.IsNullOrWhiteSpace(request.Model) ? _options.DefaultModel : request.Model;
        _logger.LogDebug(
            "Asking OpenAI {Model} for {Count} images of {Size} from {References} reference images",
            model,
            request.Count,
            size.Value,
            references.Count);

        var answer = await _httpClient.SendAsync(
            new OpenAIImageRequest
            {
                Model = model,
                Prompt = request.Prompt,
                Images = references.Count == 0
                    ? null
                    : references.Select(r => new OpenAIImageReference { ImageUrl = ImageUrl(r) }).ToList(),
                Count = request.Count,
                Size = size.Value,
                Quality = string.IsNullOrEmpty(_options.Quality) ? null : _options.Quality,
                OutputFormat = _options.OutputFormat,
            },
            ct);

        return answer.IsSuccess ? Read(answer.Value, model) : Result.Failure<GeneratedImages>(answer.Error);
    }

    private Error? Invalid(ImageGenerationRequest request, IReadOnlyList<ImagePart> references)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            return AIErrors.InvalidRequest("The prompt is empty.");
        }

        // A character outside the basic plane (an emoji) counts once, not as its two UTF-16 units.
        if (request.Prompt.Length > MaxPromptCharacters && request.Prompt.EnumerateRunes().Count() > MaxPromptCharacters)
        {
            return AIErrors.InvalidRequest($"The prompt is longer than the {MaxPromptCharacters} characters OpenAI takes.");
        }

        if (request.Count < 1 || request.Count > _options.MaxImagesPerRequest)
        {
            return AIErrors.InvalidRequest($"The number of images must be between 1 and {_options.MaxImagesPerRequest}, not {request.Count}.");
        }

        if (references.Count > MaxReferences)
        {
            return AIErrors.InvalidRequest($"OpenAI takes at most {MaxReferences} reference images, not {references.Count}.");
        }

        for (var i = 0; i < references.Count; i++)
        {
            if (Invalid(references[i], i + 1) is { } invalid)
            {
                return invalid;
            }
        }

        return null;
    }

    private static Error? Invalid(ImagePart? reference, int position)
    {
        if (reference is null)
        {
            return AIErrors.InvalidRequest($"Reference image {position} is missing.");
        }

        var mediaType = MediaType(reference);
        if (!ReferenceMediaTypes.Contains(mediaType))
        {
            return AIErrors.UnsupportedContent($"OpenAI takes PNG, JPEG and WebP reference images, not '{mediaType}' (reference image {position}).");
        }

        long length;
        if (reference.Bytes is { } bytes)
        {
            if (bytes.IsEmpty)
            {
                return AIErrors.InvalidRequest($"Reference image {position} is empty.");
            }

            // Its length as a data URL, before any of it is encoded.
            length = DataUrlPrefix(mediaType).Length + ((bytes.Length + 2L) / 3 * 4);
        }
        else if (reference.Url is { IsAbsoluteUri: true } url && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
        {
            length = url.AbsoluteUri.Length;
        }
        else
        {
            return AIErrors.InvalidRequest($"Reference image {position} has neither bytes nor an absolute http or https address.");
        }

        return length > MaxImageUrlCharacters
            ? AIErrors.InvalidRequest($"Reference image {position} is too large: {length} characters once encoded, more than the {MaxImageUrlCharacters} OpenAI takes.")
            : null;
    }

    private static string ImageUrl(ImagePart reference) => reference.Bytes is { } bytes
        ? DataUrlPrefix(MediaType(reference)) + Convert.ToBase64String(bytes.Span)
        : reference.Url!.AbsoluteUri;

    private static string DataUrlPrefix(string mediaType) => $"data:{mediaType};base64,";

    // "Image/PNG; name=a.png" → "image/png".
    private static string MediaType(ImagePart reference) =>
        (reference.MediaType ?? string.Empty).Split(';', 2)[0].Trim().ToLowerInvariant();

    private Result<GeneratedImages> Read(OpenAIImageResponse answer, string askedModel)
    {
        var data = answer.Data ?? [];
        var mediaType = OutputMediaType(answer.OutputFormat) ?? OutputMediaType(_options.OutputFormat)!;
        var images = new List<GeneratedImage>(data.Count);
        foreach (var item in data)
        {
            if (Decode(item?.Base64) is { } bytes)
            {
                images.Add(new GeneratedImage(bytes, mediaType));
            }
        }

        if (images.Count == 0)
        {
            return Result.Failure<GeneratedImages>(AIErrors.ImageGenerationFailed(
                data.Count == 0 ? "OpenAI answered without an image" : "OpenAI answered with an image that cannot be read"));
        }

        if (images.Count < data.Count)
        {
            _logger.LogWarning("OpenAI answered {Answered} images, {Unreadable} of which cannot be read", data.Count, data.Count - images.Count);
        }

        var usage = answer.Usage;
        _logger.LogDebug(
            "OpenAI made {Images} images: {InputTokens} input tokens, {OutputTokens} output tokens",
            images.Count,
            usage?.InputTokens,
            usage?.OutputTokens);

        return Result.Success(new GeneratedImages
        {
            Images = images,
            Model = string.IsNullOrWhiteSpace(answer.Model) ? askedModel : answer.Model,
            Usage = new ImageGenerationUsage
            {
                Images = images.Count,
                InputTokens = usage?.InputTokens,
                InputImageTokens = usage?.InputTokensDetails?.ImageTokens,
                // CachedInputTokens stays null: the Images API does not report it.
                OutputTokens = usage?.OutputTokens,
                OutputImageTokens = usage?.OutputTokensDetails?.ImageTokens,
            },
        });
    }

    private static byte[]? Decode(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? OutputMediaType(string? format) => format switch
    {
        "png" => "image/png",
        "jpeg" => "image/jpeg",
        "webp" => "image/webp",
        _ => null,
    };
}
