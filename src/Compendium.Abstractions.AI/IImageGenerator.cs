// -----------------------------------------------------------------------
// <copyright file="IImageGenerator.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Abstractions.AI.Models;

namespace Compendium.Abstractions.AI;

/// <summary>
/// Makes images from a text and, when given, from reference images: the same character, product or style from one image to
/// the next. Implementations delegate to providers such as Gemini or OpenAI.
/// </summary>
/// <remarks>
/// A generation is billed by the provider: an implementation never sends one again by itself after a timeout or an
/// interrupted answer, which may have been billed.
/// </remarks>
public interface IImageGenerator
{
    /// <summary>
    /// Makes the requested images.
    /// </summary>
    /// <param name="request">What to draw, the reference images, and the shape of the images.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>
    /// A result containing at least one image and what the generation used, or an error. Their number may differ
    /// from <see cref="ImageGenerationRequest.Count"/>: fewer when the provider made only some of them, more when a model
    /// makes several at once. Those made are billed, so they are all returned rather than lost. A value the provider does not support is <see cref="AIErrors.InvalidRequest"/> or
    /// <see cref="AIErrors.UnsupportedContent"/> before any call, never replaced silently.
    /// </returns>
    Task<Result<GeneratedImages>> GenerateAsync(ImageGenerationRequest request, CancellationToken ct);
}
