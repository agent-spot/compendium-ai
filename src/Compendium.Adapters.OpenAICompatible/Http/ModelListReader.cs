// -----------------------------------------------------------------------
// <copyright file="ModelListReader.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using Compendium.Adapters.OpenAICompatible.Configuration;

namespace Compendium.Adapters.OpenAICompatible.Http;

/// <summary>
/// Reads the provider's list of models as <see cref="ModelListOptions"/> says. What is not found, or not understood, is
/// unknown; what could be read in two ways is refused.
/// </summary>
internal static class ModelListReader
{
    private const string Unix = "unix";

    internal static readonly string[] DateFormats = ["yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy", Unix];

    /// <summary>What a price per unit is multiplied by to be a price per million tokens.</summary>
    internal static readonly IReadOnlyDictionary<string, decimal> Units = new Dictionary<string, decimal>(StringComparer.Ordinal)
    {
        ["1M tokens"] = 1m,
        ["1K tokens"] = 1_000m,
        ["token"] = 1_000_000m,
    };

    public static Result<IReadOnlyList<AIModel>> Read(JsonElement answer, ModelListOptions options, string providerId)
    {
        // An answer without the list is not an empty list: every model would look withdrawn.
        var list = options.Items.EndsWith("[]", StringComparison.Ordinal) ? options.Items[..^2] : options.Items;
        var found = list.Length == 0 ? answer : FieldPath.Read(answer, list).FirstOrDefault();
        if (found.ValueKind == JsonValueKind.Undefined || (list != options.Items && found.ValueKind != JsonValueKind.Array))
        {
            return Refused($"the model list has nothing at '{options.Items}'");
        }

        var models = new List<AIModel>();
        var read = 0;
        foreach (var item in FieldPath.Read(answer, options.Items))
        {
            if (++read > options.MaxItems)
            {
                return Refused($"the model list has more than {options.MaxItems} models");
            }

            var id = FieldPath.TextOf(FieldPath.One(item, options.Id));
            if (id is null || !options.ServedWhen.All(c => Meets(item, c)))
            {
                continue;
            }

            var model = ToModel(item, id, options, providerId);
            if (model.IsFailure)
            {
                return Result.Failure<IReadOnlyList<AIModel>>(model.Error);
            }

            models.Add(model.Value);
        }

        return Result.Success<IReadOnlyList<AIModel>>(models);
    }

    private static Result<IReadOnlyList<AIModel>> Refused(string reason) =>
        Result.Failure<IReadOnlyList<AIModel>>(AIErrors.ProviderError($"Invalid response format: {reason}."));

    private static Result<AIModel> ToModel(JsonElement item, string id, ModelListOptions options, string providerId)
    {
        var classes = Texts(item, options.Class);
        var modalities = Texts(item, options.InputModalities);
        var accepted = Texts(item, options.Accepted);
        var model = new AIModel
        {
            Id = id,
            Name = FieldPath.TextOf(FieldPath.One(item, options.Name)) ?? id,
            Provider = Texts(item, options.Maker)?.FirstOrDefault() ?? providerId,
            ContextWindow = Count(item, options.ContextWindow),
            MaxOutputTokens = Count(item, options.MaxOutput),
            SupportsEmbeddings = classes?.Contains(options.EmbeddingsClass, StringComparer.OrdinalIgnoreCase) == true,
            SupportsVision = modalities?.Contains("image", StringComparer.OrdinalIgnoreCase) == true,

            // What a request can carry through this adapter, which sends text only.
            InputModalities = modalities?.Contains("text", StringComparer.OrdinalIgnoreCase) == true ? Modalities.Text : null,
            SupportsTools = Texts(item, options.Tools) is ["true"],
            Classes = classes,
            Parameters = accepted is null ? null : new ModelParameters { Accepted = accepted, Complete = options.AcceptedComplete },
            RetiresOn = Date(item, options.RetiresOn),
        };
        return WithPrices(model, item, options.Prices);
    }

    private static Result<AIModel> WithPrices(AIModel model, JsonElement item, PriceOptions prices)
    {
        PriceLine[] lines = [prices.Input, prices.Output, prices.CacheRead, prices.CacheWrite];
        if (prices.Above is { } tier)
        {
            lines = [.. lines, tier.Input, tier.Output, tier.CacheRead, tier.CacheWrite];
        }

        var values = new decimal?[8];
        for (var i = 0; i < lines.Length; i++)
        {
            var price = Price(model.Id, item, lines[i], prices);
            if (price.IsFailure)
            {
                return Result.Failure<AIModel>(price.Error);
            }

            values[i] = price.Value;
        }

        return Result.Success(model with
        {
            PricingInputPerMillion = values[0],
            PricingOutputPerMillion = values[1],
            PricingCacheReadPerMillion = values[2],
            PricingCacheWritePerMillion = values[3],
            PricingCurrency = values.Any(v => v is not null) ? prices.Currency : null,
            PricingTiers = values[4..].All(v => v is null)
                ? null
                :
                [
                    new ModelPriceTier
                    {
                        AboveInputTokens = prices.Above!.InputTokens,
                        InputPerMillion = values[4],
                        OutputPerMillion = values[5],
                        CacheReadPerMillion = values[6],
                        CacheWritePerMillion = values[7],
                    },
                ],
        });
    }

    private static Result<decimal?> Price(string model, JsonElement item, PriceLine line, PriceOptions prices)
    {
        if (string.IsNullOrEmpty(line.Path))
        {
            return Result.Success<decimal?>(null);
        }

        var source = item;
        if (!string.IsNullOrEmpty(prices.List))
        {
            var matching = FieldPath.Read(item, prices.List).Where(e => line.Where.All(c => Meets(e, c))).Take(2).ToList();
            if (matching.Count > 1)
            {
                return Result.Failure<decimal?>(AIErrors.ProviderError(
                    $"Invalid response format: several prices of '{model}' match the one expected at '{prices.List}' ({line.Path})."));
            }

            if (matching.Count == 0)
            {
                return Result.Success<decimal?>(null);
            }

            source = matching[0];
        }

        var amount = Amount(FieldPath.One(source, line.Path));
        return Result.Success(amount is null || (amount == 0 && prices.ZeroIsUnknown) ? null : amount * Units[line.Unit]);
    }

    private static bool Meets(JsonElement element, FieldCondition condition) =>
        string.Equals(FieldPath.TextOf(FieldPath.One(element, condition.Path)), condition.EqualTo, StringComparison.Ordinal);

    /// <summary>The texts of a field, through its table when it has one; <see langword="null"/> when nothing is known.</summary>
    private static List<string>? Texts(JsonElement item, FieldRule rule)
    {
        var texts = FieldPath.Read(item, rule.Path)
            .SelectMany(v => v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : [v])
            .Select(v => FieldPath.TextOf(v))
            .Select(t => t is null || rule.Values.Count == 0 ? t : rule.Values.GetValueOrDefault(t))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return texts.Count == 0 ? null : texts;
    }

    private static int? Count(JsonElement item, FieldRule rule) =>
        Amount(FieldPath.One(item, rule.Path)) is { } amount
        && amount <= int.MaxValue
        && decimal.Truncate(amount) == amount
        && !(amount == 0 && rule.ZeroIsUnknown)
            ? (int)amount
            : null;

    private static decimal? Amount(JsonElement? value) =>
        decimal.TryParse(FieldPath.TextOf(value), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) && amount >= 0
            ? amount
            : null;

    private static DateOnly? Date(JsonElement item, DateRule rule)
    {
        var text = FieldPath.TextOf(FieldPath.One(item, rule.Path));
        if (text is null)
        {
            return null;
        }

        if (rule.Format == Unix)
        {
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                && seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
                ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime)
                : null;
        }

        return DateOnly.TryParseExact(text, rule.Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
    }
}
