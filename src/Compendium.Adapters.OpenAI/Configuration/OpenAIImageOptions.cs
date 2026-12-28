// -----------------------------------------------------------------------
// <copyright file="OpenAIImageOptions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAI.Configuration;

/// <summary>
/// Configuration of the <see cref="IImageGenerator"/> over OpenAI's Images API (<c>POST /v1/images/generations</c> and
/// <c>POST /v1/images/edits</c>).
/// </summary>
/// <remarks>
/// Apart from <see cref="OpenAIOptions"/>: the image generation is registered on its own (<c>AddCompendiumOpenAIImages</c>),
/// with its own timeout, and may use another key.
/// </remarks>
public sealed class OpenAIImageOptions
{
    /// <summary>The configuration section name.</summary>
    public const string SectionName = "OpenAIImages";

    /// <summary>OpenAI's API (<see cref="BaseUrl"/>).</summary>
    public const string DefaultBaseUrl = "https://api.openai.com/v1";

    /// <summary>The model for fine detail, used by default (<see cref="DefaultModel"/>).</summary>
    public const string SunburstModel = "gpt-image-2.6-sunburst";

    /// <summary>The model for quick iterations.</summary>
    public const string FlareModel = "gpt-image-2.6-flare";

    /// <summary>The most images OpenAI makes in one request (<c>n</c>).</summary>
    public const int MaxImagesPerCall = 10;

    // The longest timeout HttpClient takes.
    private const int MaxTimeoutSeconds = int.MaxValue / 1000;

    private static readonly string[] Qualities = ["low", "medium", "high", "xhigh", "max", "auto"];

    private static readonly string[] OutputFormats = ["png", "jpeg", "webp"];

    /// <summary>
    /// The API's base URL, version included: an absolute <c>http</c> or <c>https</c> URL to which <c>/images/generations</c>
    /// and <c>/images/edits</c> are appended. Default <see cref="DefaultBaseUrl"/>.
    /// </summary>
    public string BaseUrl { get; set; } = DefaultBaseUrl;

    /// <summary>The API key, sent as <c>Authorization: Bearer &lt;key&gt;</c>. Required; never logged.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>The optional organization id, sent as the <c>OpenAI-Organization</c> header.</summary>
    public string? Organization { get; set; }

    /// <summary>The optional project id, sent as the <c>OpenAI-Project</c> header.</summary>
    public string? Project { get; set; }

    /// <summary>
    /// The model when <see cref="ImageGenerationRequest.Model"/> is unset. Default <see cref="SunburstModel"/>. The sizes
    /// other than 1024x1024, 1536x1024 and 1024x1536 are documented for the Sunburst and Flare models only.
    /// </summary>
    public string DefaultModel { get; set; } = SunburstModel;

    /// <summary>
    /// The resolution when <see cref="ImageGenerationRequest.Resolution"/> is unset. Default
    /// <see cref="ImageResolution.Standard"/>.
    /// </summary>
    public ImageResolution DefaultResolution { get; set; } = ImageResolution.Standard;

    /// <summary>
    /// The rendering quality: <c>low</c>, <c>medium</c>, <c>high</c>, <c>xhigh</c>, <c>max</c> or <c>auto</c>. The cost of an
    /// image depends on it. Sent only when set; OpenAI's own default otherwise (<c>auto</c>).
    /// </summary>
    public string? Quality { get; set; }

    /// <summary>The format of the images: <c>png</c>, <c>jpeg</c> or <c>webp</c>. Default <c>png</c>.</summary>
    public string OutputFormat { get; set; } = "png";

    /// <summary>
    /// The most images one call may ask for, at most <see cref="MaxImagesPerCall"/>; a call asking for more fails before any
    /// request. Default <see cref="MaxImagesPerCall"/>.
    /// </summary>
    public int MaxImagesPerRequest { get; set; } = MaxImagesPerCall;

    /// <summary>
    /// The time one request may take, in seconds; past it, the call ends with <c>AI.Timeout</c> and is not sent again: OpenAI
    /// may have billed it. A complex image takes minutes. Default 300.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Whether the options can serve a request. Checked when the generator is resolved (<c>AddCompendiumOpenAIImages</c>
    /// validates on start) and again before each call.
    /// </summary>
    public bool IsValid() => Problem() is null;

    /// <summary>What makes the options unable to serve a request, or <see langword="null"/>. Never the key.</summary>
    internal string? Problem()
    {
        if (!Uri.TryCreate(BaseUrl, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            return "BaseUrl must be an absolute http or https URL";
        }

        if (string.IsNullOrWhiteSpace(ApiKey))
        {
            return "ApiKey is required";
        }

        if (string.IsNullOrWhiteSpace(DefaultModel))
        {
            return "DefaultModel is required";
        }

        if (!Enum.IsDefined(DefaultResolution))
        {
            return $"DefaultResolution is unknown: {(int)DefaultResolution}";
        }

        if (!string.IsNullOrEmpty(Quality) && !Qualities.Contains(Quality, StringComparer.Ordinal))
        {
            return $"Quality must be one of {string.Join(", ", Qualities)}, not '{Quality}'";
        }

        if (!OutputFormats.Contains(OutputFormat, StringComparer.Ordinal))
        {
            return $"OutputFormat must be one of {string.Join(", ", OutputFormats)}, not '{OutputFormat}'";
        }

        if (MaxImagesPerRequest is < 1 or > MaxImagesPerCall)
        {
            return $"MaxImagesPerRequest must be between 1 and {MaxImagesPerCall}, not {MaxImagesPerRequest}";
        }

        return TimeoutSeconds is < 1 or > MaxTimeoutSeconds
            ? $"TimeoutSeconds must be between 1 and {MaxTimeoutSeconds}, not {TimeoutSeconds}"
            : null;
    }
}

/// <summary>Fails the start, or the first resolution, with what is wrong in the options.</summary>
internal sealed class OpenAIImageOptionsValidator : IValidateOptions<OpenAIImageOptions>
{
    public ValidateOptionsResult Validate(string? name, OpenAIImageOptions options) =>
        options.Problem() is { } problem
            ? ValidateOptionsResult.Fail($"{nameof(OpenAIImageOptions)}: {problem}.")
            : ValidateOptionsResult.Success;
}
