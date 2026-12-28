// -----------------------------------------------------------------------
// <copyright file="OpenAIImageModels.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAI.Http.Models;

/// <summary>
/// The JSON body of <c>POST /v1/images/generations</c>, and of <c>POST /v1/images/edits</c> when it carries
/// <see cref="Images"/>.
/// </summary>
internal sealed class OpenAIImageRequest
{
    [JsonPropertyName("model")]
    public required string Model { get; init; }

    [JsonPropertyName("prompt")]
    public required string Prompt { get; init; }

    [JsonPropertyName("images")]
    public IReadOnlyList<OpenAIImageReference>? Images { get; init; }

    [JsonPropertyName("n")]
    public required int Count { get; init; }

    [JsonPropertyName("size")]
    public required string Size { get; init; }

    [JsonPropertyName("quality")]
    public string? Quality { get; init; }

    [JsonPropertyName("output_format")]
    public required string OutputFormat { get; init; }
}

/// <summary>A reference image: a base64 data URL, or an address OpenAI fetches.</summary>
internal sealed class OpenAIImageReference
{
    [JsonPropertyName("image_url")]
    public required string ImageUrl { get; init; }
}

internal sealed class OpenAIImageResponse
{
    [JsonPropertyName("data")]
    public List<OpenAIImageData?>? Data { get; set; }

    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("output_format")]
    public string? OutputFormat { get; set; }

    [JsonPropertyName("usage")]
    public OpenAIImageUsage? Usage { get; set; }
}

internal sealed class OpenAIImageData
{
    [JsonPropertyName("b64_json")]
    public string? Base64 { get; set; }
}

internal sealed class OpenAIImageUsage
{
    [JsonPropertyName("input_tokens")]
    public int? InputTokens { get; set; }

    [JsonPropertyName("input_tokens_details")]
    public OpenAIImageTokenDetails? InputTokensDetails { get; set; }

    [JsonPropertyName("output_tokens")]
    public int? OutputTokens { get; set; }

    [JsonPropertyName("output_tokens_details")]
    public OpenAIImageTokenDetails? OutputTokensDetails { get; set; }
}

internal sealed class OpenAIImageTokenDetails
{
    [JsonPropertyName("image_tokens")]
    public int? ImageTokens { get; set; }
}
