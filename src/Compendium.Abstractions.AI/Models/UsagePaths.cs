// -----------------------------------------------------------------------
// <copyright file="UsagePaths.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Whether the tokens of the prompt cache are counted in <see cref="UsageStats.PromptTokens"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CacheCounting
{
    /// <summary>
    /// The cached tokens are a part of the prompt tokens (OpenAI and the APIs compatible with it, Gemini).
    /// </summary>
    Included,

    /// <summary>
    /// The cached tokens come on top of the prompt tokens (Anthropic, Bedrock's Converse).
    /// </summary>
    Apart
}

/// <summary>
/// Where a provider's answer says what a call used beyond its two token counts: one dotted path per value
/// (<c>prompt_tokens_details.cached_tokens</c>), <see langword="null"/> when the provider does not say.
/// </summary>
/// <remarks>
/// A path names properties only, at most <see cref="MaxDepth"/> of them. What it does not find, or finds in a shape that
/// is not a value of its kind (a text, a negative count, a fraction of a token), is unknown: never zero, never a failure
/// of the call.
/// </remarks>
public sealed record UsagePaths
{
    /// <summary>
    /// The most properties a path goes through.
    /// </summary>
    public const int MaxDepth = 8;

    /// <summary>
    /// The paths of OpenAI's <c>usage</c> object, shared by the APIs compatible with it.
    /// </summary>
    public static UsagePaths OpenAI { get; } = new()
    {
        CacheRead = "prompt_tokens_details.cached_tokens",
        CacheWrite = "prompt_tokens_details.cache_write_tokens",
        Reasoning = "completion_tokens_details.reasoning_tokens",
    };

    /// <summary>
    /// Gets the path of the tokens read from the cache.
    /// </summary>
    public string? CacheRead { get; init; }

    /// <summary>
    /// Gets the path of the tokens written to the cache.
    /// </summary>
    public string? CacheWrite { get; init; }

    /// <summary>
    /// Gets how the provider counts both: in the prompt tokens (the default) or on top of them.
    /// </summary>
    public CacheCounting Counting { get; init; } = CacheCounting.Included;

    /// <summary>
    /// Gets the path of the completion tokens spent on reasoning.
    /// </summary>
    public string? Reasoning { get; init; }

    /// <summary>
    /// Gets the path of the cost the provider announces for the call.
    /// </summary>
    public string? Cost { get; init; }

    /// <summary>
    /// Gets the currency of that cost (ISO 4217), or <see langword="null"/> when the provider does not say.
    /// </summary>
    public string? CostCurrency { get; init; }

    /// <summary>
    /// Gets the path of the host that served the call.
    /// </summary>
    public string? ServedBy { get; init; }

    /// <summary>
    /// <paramref name="usage"/> completed with what <paramref name="answer"/> says at these paths; a value
    /// <paramref name="usage"/> already carries is kept.
    /// </summary>
    public UsageStats Complete(UsageStats usage, JsonElement? answer) =>
        Complete(usage, path => At(answer, path));

    /// <summary>
    /// As <see cref="Complete(UsageStats, JsonElement?)"/>, over the properties of an object
    /// (<see cref="JsonExtensionDataAttribute"/>).
    /// </summary>
    public UsageStats Complete(UsageStats usage, IReadOnlyDictionary<string, JsonElement>? fields) =>
        Complete(usage, path => At(fields, path));

    /// <summary>
    /// The value at <paramref name="path"/> when it is a count of tokens: a whole number, zero or more, that a provider
    /// may write as a string. <see langword="null"/> otherwise.
    /// </summary>
    public static int? Count(JsonElement? answer, string? path) => ToCount(At(answer, path));

    /// <summary>
    /// The value at <paramref name="path"/> when it is an amount: a number, zero or more, that a provider may write as a
    /// string. <see langword="null"/> otherwise.
    /// </summary>
    public static decimal? Amount(JsonElement? answer, string? path) => ToAmount(At(answer, path));

    /// <summary>
    /// The value at <paramref name="path"/> when it is a text that says something. <see langword="null"/> otherwise.
    /// </summary>
    public static string? Text(JsonElement? answer, string? path) => ToText(At(answer, path));

    private UsageStats Complete(UsageStats usage, Func<string?, JsonElement?> at)
    {
        ArgumentNullException.ThrowIfNull(usage);
        var read = usage.CacheReadTokens ?? ToCount(at(CacheRead));
        var written = usage.CacheWriteTokens ?? ToCount(at(CacheWrite));
        var cost = usage.ReportedCost ?? ToAmount(at(Cost));
        return usage with
        {
            CacheReadTokens = read,
            CacheWriteTokens = written,
            CacheCounting = usage.CacheCounting ?? (read is null && written is null ? null : Counting),
            ReasoningTokens = usage.ReasoningTokens ?? ToCount(at(Reasoning)),
            ReportedCost = cost,
            ReportedCostCurrency = usage.ReportedCostCurrency ?? (cost is null ? null : CostCurrency),
            ServedBy = usage.ServedBy ?? ToText(at(ServedBy)),
        };
    }

    private static JsonElement? At(IReadOnlyDictionary<string, JsonElement>? fields, string? path)
    {
        if (fields is null || string.IsNullOrEmpty(path))
        {
            return null;
        }

        var names = path.Split('.');
        return names.Length <= MaxDepth && fields.TryGetValue(names[0], out var first) ? Walk(first, names.AsSpan(1)) : null;
    }

    private static JsonElement? At(JsonElement? answer, string? path)
    {
        if (answer is not { } root || string.IsNullOrEmpty(path))
        {
            return null;
        }

        var names = path.Split('.');
        return names.Length <= MaxDepth ? Walk(root, names) : null;
    }

    private static JsonElement? Walk(JsonElement current, ReadOnlySpan<string> names)
    {
        foreach (var name in names)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
            {
                return null;
            }
        }

        return current;
    }

    private static int? ToCount(JsonElement? value) =>
        ToAmount(value) is { } amount && amount <= int.MaxValue && decimal.Truncate(amount) == amount ? (int)amount : null;

    private static decimal? ToAmount(JsonElement? value)
    {
        decimal amount;
        var read = value switch
        {
            { ValueKind: JsonValueKind.Number } number => number.TryGetDecimal(out amount),
            { ValueKind: JsonValueKind.String } text => decimal.TryParse(
                text.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out amount),
            _ => Unread(out amount),
        };
        return read && amount >= 0 ? amount : null;
    }

    private static bool Unread(out decimal amount)
    {
        amount = 0;
        return false;
    }

    private static string? ToText(JsonElement? value) =>
        value is { ValueKind: JsonValueKind.String } text && !string.IsNullOrWhiteSpace(text.GetString())
            ? text.GetString()
            : null;
}
