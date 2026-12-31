// -----------------------------------------------------------------------
// <copyright file="ModelFacts.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// The request parameters a model accepts, by the names its API gives them.
/// </summary>
public sealed record ModelParameters
{
    /// <summary>
    /// Gets the parameters the provider says the model accepts.
    /// </summary>
    public required IReadOnlyList<string> Accepted { get; init; }

    /// <summary>
    /// Gets whether <see cref="Accepted"/> is the whole list: a parameter it leaves out is then refused. A provider that
    /// names only some of what its models accept leaves it <see langword="false"/> (the default).
    /// </summary>
    public bool Complete { get; init; }

    /// <summary>
    /// Whether the model accepts <paramref name="name"/>: <see langword="null"/> when the provider does not say (the list
    /// is empty, or leaves the parameter out without being whole).
    /// </summary>
    public bool? Accepts(string name)
    {
        if (Accepted is not { Count: > 0 })
        {
            return null;
        }

        return Accepted.Contains(name, StringComparer.Ordinal) ? true : Complete ? false : null;
    }
}

/// <summary>
/// The prices of a model for the calls whose input goes above a size (long context). The whole call is billed at the
/// tier's prices, not only the tokens above it. A price left <see langword="null"/> is unknown, never free.
/// </summary>
public sealed record ModelPriceTier
{
    /// <summary>
    /// Gets the number of input tokens above which the tier applies.
    /// </summary>
    public required int AboveInputTokens { get; init; }

    /// <summary>
    /// Gets the price per million input tokens.
    /// </summary>
    public decimal? InputPerMillion { get; init; }

    /// <summary>
    /// Gets the price per million output tokens.
    /// </summary>
    public decimal? OutputPerMillion { get; init; }

    /// <summary>
    /// Gets the price per million input tokens read from the cache.
    /// </summary>
    public decimal? CacheReadPerMillion { get; init; }

    /// <summary>
    /// Gets the price per million input tokens written to the cache.
    /// </summary>
    public decimal? CacheWritePerMillion { get; init; }
}
