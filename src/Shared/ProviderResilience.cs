// -----------------------------------------------------------------------
// <copyright file="ProviderResilience.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace Compendium.Adapters;

/// <summary>Compiled into every adapter of a model that talks to its provider through <see cref="IHttpClientFactory"/>.</summary>
internal static class ProviderResilience
{
    /// <summary>
    /// The standard resilience, for calls that are long and paid: a completion is never sent again, and the adapter's own
    /// timeout is the one that ends a call, down to the last byte of an answer read whole. To a stream it gives that long to
    /// begin.
    /// </summary>
    /// <remarks>
    /// The standard handler lifts <see cref="HttpClient.Timeout"/>, and its own timeouts end at the headers: a provider that
    /// fell silent in the middle of an answer was waited for without end. Call this last, so that the timeout is set after it.
    /// </remarks>
    public static IHttpClientBuilder AddProviderResilience(this IHttpClientBuilder builder, Func<IServiceProvider, int> timeoutSeconds)
    {
        builder.AddStandardResilienceHandler().Configure((options, services) =>
        {
            // Beyond the client's timeout: a timeout of this handler is an exception the adapters do not know.
            var beyond = TimeSpan.FromSeconds(timeoutSeconds(services) * 2d);
            options.AttemptTimeout.Timeout = beyond;
            options.TotalRequestTimeout.Timeout = beyond;
            options.CircuitBreaker.SamplingDuration = beyond * 2;
            options.Retry.DisableForUnsafeHttpMethods();
        });
        return builder.ConfigureHttpClient((services, client) => client.Timeout = TimeSpan.FromSeconds(timeoutSeconds(services)));
    }
}
