// -----------------------------------------------------------------------
// <copyright file="ServiceCollectionExtensions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.OpenAICompatible.Configuration;
using Compendium.Adapters.OpenAICompatible.Http;
using Compendium.Adapters.OpenAICompatible.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;

namespace Compendium.Adapters.OpenAICompatible.DependencyInjection;

/// <summary>
/// DI extensions for the OpenAI-compatible Compendium adapter.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the provider described at section <see cref="OpenAICompatibleOptions.SectionName"/> of
    /// <paramref name="configuration"/> as the <see cref="IAIProvider"/>.
    /// </summary>
    public static IServiceCollection AddCompendiumOpenAICompatible(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<OpenAICompatibleOptions>(configuration.GetSection(OpenAICompatibleOptions.SectionName));
        return services.AddCompendiumOpenAICompatibleCore();
    }

    /// <summary>
    /// Registers the provider described inline as the <see cref="IAIProvider"/>.
    /// </summary>
    public static IServiceCollection AddCompendiumOpenAICompatible(
        this IServiceCollection services,
        Action<OpenAICompatibleOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.Configure(configureOptions);
        return services.AddCompendiumOpenAICompatibleCore();
    }

    private static IServiceCollection AddCompendiumOpenAICompatibleCore(this IServiceCollection services)
    {
        services.AddSingleton<IValidateOptions<OpenAICompatibleOptions>, OpenAICompatibleOptionsValidator>();
        services.AddOptions<OpenAICompatibleOptions>().ValidateOnStart();

        // The client counts the time itself, the reading of the answer included.
        var client = services.AddHttpClient<OpenAICompatibleHttpClient>(http => http.Timeout = Timeout.InfiniteTimeSpan);

        // A redirect followed would take the key, the headers and the conversation to an address the options do not name.
        client.ConfigurePrimaryHttpMessageHandler((handler, _) =>
        {
            switch (handler)
            {
                case SocketsHttpHandler sockets:
                    sockets.AllowAutoRedirect = false;
                    break;
                case HttpClientHandler http:
                    http.AllowAutoRedirect = false;
                    break;
            }
        });
        client.AddStandardResilienceHandler().Configure((resilience, sp) =>
        {
            // The handler's own ten seconds per attempt would cut a long answer, whatever the options say.
            var timeout = TimeSpan.FromSeconds(sp.GetRequiredService<IOptions<OpenAICompatibleOptions>>().Value.TimeoutSeconds);
            resilience.AttemptTimeout.Timeout = timeout;
            resilience.TotalRequestTimeout.Timeout = timeout;
            resilience.CircuitBreaker.SamplingDuration = timeout * 2;

            // A completion sent again is paid again.
            resilience.Retry.DisableForUnsafeHttpMethods();
        });

        services.AddSingleton<OpenAICompatibleAIProvider>();
        services.AddSingleton<IAIProvider>(sp => sp.GetRequiredService<OpenAICompatibleAIProvider>());

        return services;
    }
}
