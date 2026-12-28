// -----------------------------------------------------------------------
// <copyright file="ImageGenerationRequest.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents the images to make.
/// </summary>
public sealed record ImageGenerationRequest
{
    /// <summary>
    /// Gets what to draw. Never logged.
    /// </summary>
    public required string Prompt { get; init; }

    /// <summary>
    /// Gets the images to follow (a character, a product, a style), in the order the prompt speaks of them; none by default.
    /// Never logged.
    /// </summary>
    public IReadOnlyList<ImagePart> References { get; init; } = [];

    /// <summary>
    /// Gets the number of images to make; one by default.
    /// </summary>
    public int Count { get; init; } = 1;

    /// <summary>
    /// Gets the shape of the images as <c>width:height</c>, such as <c>1:1</c>, <c>4:5</c> or <c>16:9</c>; when unset,
    /// the provider's choice, or a square where the provider takes no resolution without a shape.
    /// </summary>
    public string? AspectRatio { get; init; }

    /// <summary>
    /// Gets the resolution of the images; the adapter's configured default when unset.
    /// </summary>
    public ImageResolution? Resolution { get; init; }

    /// <summary>
    /// Gets the optional model identifier to use; the adapter's configured default when unset.
    /// </summary>
    public string? Model { get; init; }
}

/// <summary>
/// The resolution of a generated image, as a class: providers bill by it. The exact pixels follow from the aspect ratio and
/// the provider.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ImageResolution
{
    /// <summary>
    /// About one million pixels (1024 × 1024 for a square).
    /// </summary>
    Standard = 0,

    /// <summary>
    /// About four million pixels (2048 × 2048 for a square).
    /// </summary>
    High = 1,

    /// <summary>
    /// The provider's 4K class, whose number of pixels differs from one provider to another.
    /// </summary>
    UltraHigh = 2
}
