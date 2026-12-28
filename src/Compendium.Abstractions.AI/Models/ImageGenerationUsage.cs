// -----------------------------------------------------------------------
// <copyright file="ImageGenerationUsage.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Represents what an image generation used. Providers price text, image input and image output tokens differently, hence
/// the detail; a count the provider does not give is <c>null</c>, never zero.
/// </summary>
public sealed record ImageGenerationUsage
{
    /// <summary>
    /// Gets the number of images made.
    /// </summary>
    public required int Images { get; init; }

    /// <summary>
    /// Gets the input tokens, text and reference images together.
    /// </summary>
    public int? InputTokens { get; init; }

    /// <summary>
    /// Gets the part of <see cref="InputTokens"/> that comes from the reference images.
    /// </summary>
    public int? InputImageTokens { get; init; }

    /// <summary>
    /// Gets the part of <see cref="InputTokens"/> read from the provider's cache.
    /// </summary>
    public int? CachedInputTokens { get; init; }

    /// <summary>
    /// Gets the output tokens billed: images, text and reasoning together.
    /// </summary>
    public int? OutputTokens { get; init; }

    /// <summary>
    /// Gets the part of <see cref="OutputTokens"/> that comes from the images.
    /// </summary>
    public int? OutputImageTokens { get; init; }
}
