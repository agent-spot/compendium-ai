// -----------------------------------------------------------------------
// <copyright file="GeneratedImages.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents the images a provider made, and what they used.
/// </summary>
public sealed record GeneratedImages
{
    /// <summary>
    /// Gets the images, at least one.
    /// </summary>
    public required IReadOnlyList<GeneratedImage> Images { get; init; }

    /// <summary>
    /// Gets what the generation used.
    /// </summary>
    public required ImageGenerationUsage Usage { get; init; }

    /// <summary>
    /// Gets the model that made the images: as the provider names it when it says, otherwise as it was asked for.
    /// </summary>
    public required string Model { get; init; }
}

/// <summary>
/// Represents one generated image.
/// </summary>
/// <param name="Bytes">
/// The image's bytes exactly as the provider sent them: re-encoding would drop the provenance data (such as C2PA) they carry.
/// </param>
/// <param name="MediaType">The image's media type, such as <c>image/png</c>.</param>
public sealed record GeneratedImage(ReadOnlyMemory<byte> Bytes, string MediaType);
