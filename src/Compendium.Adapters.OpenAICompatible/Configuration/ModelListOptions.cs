// -----------------------------------------------------------------------
// <copyright file="ModelListOptions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Configuration;

/// <summary>
/// How the provider's list of models is read: where the models are, and where each says what it is. A field the options do
/// not place is unknown, and so is one that is not found: <see langword="null"/>, never "no" nor zero.
/// </summary>
/// <remarks>
/// A path names properties (<c>pricing.input</c>), <c>[]</c> going through an array (<c>data[]</c>), eight levels at most.
/// There is no filter, no index and no expression.
/// </remarks>
public sealed class ModelListOptions
{
    /// <summary>The path of the models, from the root of the answer.</summary>
    public string Items { get; set; } = "data[]";

    /// <summary>The path of a model's id.</summary>
    public string Id { get; set; } = "id";

    /// <summary>The path of a model's display name; its id when there is none.</summary>
    public string? Name { get; set; }

    /// <summary>The most bytes of the answer that are read; a longer one is refused.</summary>
    public int MaxBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>The most models that are read; a longer list is refused.</summary>
    public int MaxItems { get; set; } = 2_000;

    /// <summary>The equalities a model must all meet to be listed.</summary>
    public List<FieldCondition> ServedWhen { get; set; } = new();

    /// <summary>What the model is for, one or several values.</summary>
    public FieldRule Class { get; set; } = new();

    /// <summary>The <see cref="Class"/> that makes a model an embedding one.</summary>
    public string EmbeddingsClass { get; set; } = "embeddings";

    /// <summary>Who made the model.</summary>
    public FieldRule Maker { get; set; } = new() { Path = "owned_by" };

    /// <summary>The context window, in tokens.</summary>
    public FieldRule ContextWindow { get; set; } = new();

    /// <summary>The longest answer, in tokens.</summary>
    public FieldRule MaxOutput { get; set; } = new();

    /// <summary>What the model reads; <c>image</c> marks a vision model.</summary>
    public FieldRule InputModalities { get; set; } = new();

    /// <summary>Whether the model calls tools: a boolean.</summary>
    public FieldRule Tools { get; set; } = new();

    /// <summary>The date from which the model is no longer served.</summary>
    public DateRule RetiresOn { get; set; } = new();

    /// <summary>The parameters the model accepts.</summary>
    public FieldRule Accepted { get; set; } = new();

    /// <summary>Whether that list is the whole one (<see cref="ModelParameters.Complete"/>).</summary>
    public bool AcceptedComplete { get; set; }

    /// <summary>The prices.</summary>
    public PriceOptions Prices { get; set; } = new();
}

/// <summary>Where a value is, and what it means.</summary>
public class FieldRule
{
    /// <summary>The path of the value; empty when the provider does not give it.</summary>
    public string? Path { get; set; }

    /// <summary>What each value means here. When the table has entries, a value it does not name is unknown.</summary>
    public Dictionary<string, string> Values { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Whether a zero says that the value is not known.</summary>
    public bool ZeroIsUnknown { get; set; } = true;
}

/// <summary>Where a date is, and how it is written.</summary>
public sealed class DateRule
{
    /// <summary>The path of the date; empty when the provider does not give it.</summary>
    public string? Path { get; set; }

    /// <summary>How the date is written: <c>yyyy-MM-dd</c>, <c>dd/MM/yyyy</c>, <c>MM/dd/yyyy</c> or <c>unix</c>.</summary>
    public string Format { get; set; } = "yyyy-MM-dd";
}

/// <summary>An equality between a field and a constant.</summary>
public sealed class FieldCondition
{
    /// <summary>The path of the field.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>The value it must have; <c>true</c> and <c>false</c> for a boolean.</summary>
    public string EqualTo { get; set; } = string.Empty;
}

/// <summary>Where the prices of a model are.</summary>
public sealed class PriceOptions
{
    /// <summary>The currency of the prices (ISO 4217). Required as soon as a price is read.</summary>
    public string? Currency { get; set; }

    /// <summary>
    /// The path of a list of prices, from the model (<c>pricing[]</c>), when each is an element to choose with
    /// <see cref="PriceLine.Where"/>. Empty when the prices are fields of the model.
    /// </summary>
    public string? List { get; set; }

    /// <summary>Whether a zero says that the price is not known (the default), not that it is free.</summary>
    public bool ZeroIsUnknown { get; set; } = true;

    /// <summary>The input.</summary>
    public PriceLine Input { get; set; } = new();

    /// <summary>The output.</summary>
    public PriceLine Output { get; set; } = new();

    /// <summary>The input read from the cache.</summary>
    public PriceLine CacheRead { get; set; } = new();

    /// <summary>The input written to the cache.</summary>
    public PriceLine CacheWrite { get; set; } = new();

    /// <summary>The prices of the long contexts, when the provider has some.</summary>
    public PriceTierOptions? Above { get; set; }
}

/// <summary>Where one price is.</summary>
public sealed class PriceLine
{
    /// <summary>The path of the price, from the model or from the element of the list.</summary>
    public string? Path { get; set; }

    /// <summary>
    /// The fields the element of the list must have. No element: the price is unknown. Several: the list is refused,
    /// since nothing says which one is right.
    /// </summary>
    public List<FieldCondition> Where { get; set; } = new();

    /// <summary>What the price is for: <c>1M tokens</c>, <c>1K tokens</c> or <c>token</c>.</summary>
    public string Unit { get; set; } = "1M tokens";
}

/// <summary>Where the prices of the calls above a size are.</summary>
public sealed class PriceTierOptions
{
    /// <summary>The number of input tokens above which these prices hold.</summary>
    public int InputTokens { get; set; }

    /// <summary>The input.</summary>
    public PriceLine Input { get; set; } = new();

    /// <summary>The output.</summary>
    public PriceLine Output { get; set; } = new();

    /// <summary>The input read from the cache.</summary>
    public PriceLine CacheRead { get; set; } = new();

    /// <summary>The input written to the cache.</summary>
    public PriceLine CacheWrite { get; set; } = new();
}
