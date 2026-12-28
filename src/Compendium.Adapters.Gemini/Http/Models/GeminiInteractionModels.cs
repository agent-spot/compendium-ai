// -----------------------------------------------------------------------
// <copyright file="GeminiInteractionModels.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Gemini.Http.Models;

/// <summary>
/// Body of <c>POST /v1beta/interactions</c>, for an image.
/// </summary>
internal sealed class GeminiInteractionRequest
{
    [JsonPropertyName("model")]
    public required string Model { get; init; }

    [JsonPropertyName("input")]
    public required IReadOnlyList<GeminiInteractionContent> Input { get; init; }

    [JsonPropertyName("response_format")]
    public required GeminiImageResponseFormat ResponseFormat { get; init; }

    /// <summary>
    /// Always <c>false</c>: Google otherwise keeps the prompt and the images (55 days on the paid tier).
    /// </summary>
    [JsonPropertyName("store")]
    public bool Store => false;
}

/// <summary>
/// One item of the input: a text, or an image as base64 (<see cref="Data"/>) or as an address Google fetches
/// (<see cref="Uri"/>).
/// </summary>
internal sealed class GeminiInteractionContent
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("text")]
    public string? Text { get; init; }

    [JsonPropertyName("mime_type")]
    public string? MimeType { get; init; }

    [JsonPropertyName("data")]
    public ReadOnlyMemory<byte>? Data { get; init; }

    [JsonPropertyName("uri")]
    public string? Uri { get; init; }
}

internal sealed class GeminiImageResponseFormat
{
    [JsonPropertyName("type")]
    public string Type => "image";

    [JsonPropertyName("aspect_ratio")]
    public string? AspectRatio { get; init; }

    [JsonPropertyName("image_size")]
    public required string ImageSize { get; init; }
}

/// <summary>
/// What is kept of an interaction that made at least one image.
/// </summary>
internal sealed record GeminiImageInteraction(
    IReadOnlyList<GeneratedImage> Images,
    ImageGenerationUsage Usage,
    string? Model);
