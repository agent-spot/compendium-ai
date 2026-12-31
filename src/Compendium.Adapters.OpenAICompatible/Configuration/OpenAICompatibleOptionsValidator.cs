// -----------------------------------------------------------------------
// <copyright file="OpenAICompatibleOptionsValidator.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.OpenAICompatible.Http;

namespace Compendium.Adapters.OpenAICompatible.Configuration;

/// <summary>
/// Refuses at start the options that could not work, or that would send the key or a request somewhere they do not say.
/// </summary>
internal sealed class OpenAICompatibleOptionsValidator : IValidateOptions<OpenAICompatibleOptions>
{
    internal static readonly string[] ReservedBodyFields = ["model", "messages", "stream"];

    public ValidateOptionsResult Validate(string? name, OpenAICompatibleOptions options)
    {
        var failures = Failures(options).Select(f => $"{OpenAICompatibleOptions.SectionName}: {f}").ToList();
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static IEnumerable<string> Failures(OpenAICompatibleOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ProviderId))
        {
            yield return "ProviderId is required.";
        }

        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var address)
            || (address.Scheme != Uri.UriSchemeHttps && address.Scheme != Uri.UriSchemeHttp))
        {
            yield return "BaseUrl must be an absolute http or https address.";
        }

        // A route is a path under the base address: an address of its own would take the key to another host.
        foreach (var route in new[] { options.Routes.Conversation, options.Routes.Embeddings, options.Routes.Models })
        {
            if (!string.IsNullOrEmpty(route)
                && (route.StartsWith('/') || route.Contains("..", StringComparison.Ordinal) || route.Contains(':', StringComparison.Ordinal)))
            {
                yield return $"the route '{route}' must be relative to BaseUrl.";
            }
        }

        if (options.TimeoutSeconds is <= 0 or > 3_600 || options.MaxEmbeddingsBatchSize <= 0)
        {
            yield return "TimeoutSeconds must be between 1 and 3600, and MaxEmbeddingsBatchSize positive.";
        }

        if (options.DefaultMaxTokens is <= 0)
        {
            yield return "DefaultMaxTokens must be positive.";
        }

        if (string.IsNullOrWhiteSpace(options.AuthHeader))
        {
            yield return "AuthHeader is required.";
        }

        if (!string.IsNullOrEmpty(options.Dialect)
            && !string.Equals(options.Dialect, OpenAICompatibleOptions.GlmDialectName, StringComparison.OrdinalIgnoreCase))
        {
            yield return $"the dialect '{options.Dialect}' is not known.";
        }

        foreach (var effort in options.ReasoningEfforts.Keys)
        {
            if (!Enum.GetNames<ReasoningEffort>().Contains(effort, StringComparer.OrdinalIgnoreCase))
            {
                yield return $"the reasoning effort '{effort}' is not known.";
            }
        }

        if (BodyFailure(options.BodyJson) is { } body)
        {
            yield return body;
        }

        foreach (var (status, code) in options.Errors)
        {
            if (!int.TryParse(status, out var number) || number is < 400 or > 599)
            {
                yield return $"'{status}' is not the status of an HTTP error.";
            }

            if (!ErrorMap.Knows(code))
            {
                yield return $"the error code '{code}' is not known.";
            }
        }

        foreach (var failure in ListFailures(options.ModelList))
        {
            yield return failure;
        }

        var usage = options.Usage;
        foreach (var path in new[] { usage.Input, usage.Output, usage.Reasoning, usage.CacheRead, usage.CacheWrite, usage.Cost, usage.Host })
        {
            if (!string.IsNullOrEmpty(path) && (path.Contains('[', StringComparison.Ordinal) || !FieldPath.IsValid(path)))
            {
                yield return $"the usage path '{path}' must name properties only, {UsagePaths.MaxDepth} at most.";
            }
        }
    }

    private static string? BodyFailure(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            if (JsonNode.Parse(json) is not JsonObject body)
            {
                return "BodyJson must be a JSON object.";
            }

            var reserved = ReservedBodyFields.FirstOrDefault(body.ContainsKey);
            return reserved is null ? null : $"BodyJson cannot set '{reserved}'.";
        }
        catch (JsonException)
        {
            return "BodyJson is not valid JSON.";
        }
    }

    private static IEnumerable<string> ListFailures(ModelListOptions list)
    {
        if (list.MaxBytes <= 0 || list.MaxItems <= 0)
        {
            yield return "ModelList.MaxBytes and ModelList.MaxItems must be positive.";
        }

        if (string.IsNullOrEmpty(list.Id))
        {
            yield return "ModelList.Id is required.";
        }

        var prices = list.Prices;
        PriceLine[] lines = [prices.Input, prices.Output, prices.CacheRead, prices.CacheWrite];
        if (prices.Above is { } above)
        {
            lines = [.. lines, above.Input, above.Output, above.CacheRead, above.CacheWrite];
            if (above.InputTokens <= 0)
            {
                yield return "ModelList.Prices.Above.InputTokens must be positive.";
            }
        }

        string?[] paths =
        [
            list.Items, list.Id, list.Name, list.Class.Path, list.Maker.Path, list.ContextWindow.Path, list.MaxOutput.Path,
            list.InputModalities.Path, list.Tools.Path, list.RetiresOn.Path, list.Accepted.Path, prices.List,
            .. list.ServedWhen.Select(c => c.Path), .. lines.Select(l => l.Path), .. lines.SelectMany(l => l.Where).Select(c => c.Path),
        ];
        foreach (var path in paths.Where(p => !string.IsNullOrEmpty(p) && !FieldPath.IsValid(p)))
        {
            yield return $"the path '{path}' is not valid: property names, [] for an array, {FieldPath.MaxDepth} levels at most.";
        }

        // An equality on nothing would be met by nothing, or read as met: said here rather than guessed.
        if (list.ServedWhen.Concat(lines.SelectMany(l => l.Where)).Any(c => string.IsNullOrEmpty(c.Path)))
        {
            yield return "a condition of ModelList has no path.";
        }

        if (!string.IsNullOrEmpty(list.RetiresOn.Path) && !ModelListReader.DateFormats.Contains(list.RetiresOn.Format))
        {
            yield return $"the date format '{list.RetiresOn.Format}' is not known.";
        }

        if (lines.Any(l => !string.IsNullOrEmpty(l.Path)) && string.IsNullOrWhiteSpace(prices.Currency))
        {
            yield return "ModelList.Prices.Currency is required to read a price.";
        }

        foreach (var unit in lines.Select(l => l.Unit).Where(u => !ModelListReader.Units.ContainsKey(u)).Distinct())
        {
            yield return $"the price unit '{unit}' is not known.";
        }

        if (string.IsNullOrEmpty(prices.List) && lines.Any(l => l.Where.Count > 0))
        {
            yield return "ModelList.Prices.List is required to choose a price.";
        }
    }
}
