// -----------------------------------------------------------------------
// <copyright file="ErrorMap.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using Compendium.Adapters.OpenAICompatible.Configuration;

namespace Compendium.Adapters.OpenAICompatible.Http;

/// <summary>
/// An HTTP status as an <see cref="AIErrors"/>: the provider's own meaning first (<see cref="OpenAICompatibleOptions.Errors"/>),
/// the usual one otherwise.
/// </summary>
internal static class ErrorMap
{
    private static readonly string[] Codes =
    [
        nameof(AIErrors.InvalidApiKey), nameof(AIErrors.InsufficientCredits), nameof(AIErrors.RateLimitExceeded),
        nameof(AIErrors.ModelNotFound), nameof(AIErrors.ContentFiltered), nameof(AIErrors.ProviderUnavailable),
        nameof(AIErrors.InvalidRequest), nameof(AIErrors.ProviderError),
    ];

    public static bool Knows(string? code) => Codes.Contains(code, StringComparer.Ordinal);

    public static Error For(
        OpenAICompatibleOptions options, int status, string message, string? providerCode, string? model, TimeSpan? retryAfter)
    {
        var code = options.Errors.GetValueOrDefault(status.ToString(CultureInfo.InvariantCulture)) ?? status switch
        {
            401 => nameof(AIErrors.InvalidApiKey),
            402 => nameof(AIErrors.InsufficientCredits),
            404 when model is not null => nameof(AIErrors.ModelNotFound),
            429 => nameof(AIErrors.RateLimitExceeded),
            _ => nameof(AIErrors.ProviderError),
        };
        return code switch
        {
            nameof(AIErrors.InvalidApiKey) => AIErrors.InvalidApiKey(),
            nameof(AIErrors.InsufficientCredits) => AIErrors.InsufficientCredits(),
            nameof(AIErrors.RateLimitExceeded) => AIErrors.RateLimitExceeded(retryAfter),
            nameof(AIErrors.ModelNotFound) => AIErrors.ModelNotFound(model ?? message),
            nameof(AIErrors.ContentFiltered) => AIErrors.ContentFiltered(message),
            nameof(AIErrors.ProviderUnavailable) => AIErrors.ProviderUnavailable(options.ProviderId),
            nameof(AIErrors.InvalidRequest) => AIErrors.InvalidRequest(message),
            _ => AIErrors.ProviderError(message, providerCode),
        };
    }
}
