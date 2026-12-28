// -----------------------------------------------------------------------
// <copyright file="GeminiImageOptions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Gemini.Configuration;

/// <summary>
/// Configuration of the <see cref="IImageGenerator"/> over Google's Interactions API (<c>POST /v1beta/interactions</c>).
/// </summary>
/// <remarks>
/// Apart from <see cref="GeminiOptions"/>: the image generation is registered on its own (<c>AddCompendiumGeminiImages</c>),
/// with its own timeout, and may use another key.
/// </remarks>
public sealed class GeminiImageOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "GeminiImages";

    /// <summary>The API key, required. Sent in the <c>x-goog-api-key</c> header only, never in a URL, a log or an error.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// The API's base URL, an absolute <c>http</c> or <c>https</c> URL; <c>/{ApiVersion}/interactions</c> is appended.
    /// </summary>
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com";

    /// <summary>The API version, the segment after the base URL.</summary>
    public string ApiVersion { get; set; } = "v1beta";

    /// <summary>The model used when the request names none. Image models have no free tier.</summary>
    public string DefaultModel { get; set; } = "gemini-nano-banana-3";

    /// <summary>The resolution used when the request names none.</summary>
    public ImageResolution DefaultResolution { get; set; } = ImageResolution.Standard;

    /// <summary>The largest <see cref="ImageGenerationRequest.Count"/> accepted: each image is a billed call.</summary>
    public int MaxImagesPerRequest { get; set; } = 10;

    /// <summary>
    /// The timeout of each call, in seconds, up to a day. Google advises at least 300 for the large resolutions.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 300;

    /// <summary>The message the start fails with when <see cref="IsValid"/> is false; it never quotes the key.</summary>
    internal const string InvalidMessage =
        "GeminiImageOptions: BaseUrl must be an absolute http or https URL, ApiKey is required and made of printable ASCII characters, ApiVersion and DefaultModel are required, DefaultResolution must be a known resolution, MaxImagesPerRequest at least 1, and TimeoutSeconds between 1 and 86400.";

    /// <summary>Whether these options can serve a request.</summary>
    internal bool IsValid() =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp)
        && !string.IsNullOrWhiteSpace(ApiKey)
        && ApiKey.Trim().All(c => c is > ' ' and <= '~')
        && !string.IsNullOrWhiteSpace(ApiVersion)
        && !string.IsNullOrWhiteSpace(DefaultModel)
        && Enum.IsDefined(DefaultResolution)
        && MaxImagesPerRequest >= 1
        && TimeoutSeconds is >= 1 and <= 86_400;
}
