// -----------------------------------------------------------------------
// <copyright file="ServiceCollectionExtensions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.ZAi.Configuration;
using Compendium.Adapters.ZAi.Http;
using Compendium.Adapters.ZAi.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters.ZAi.DependencyInjection;

/// <summary>
/// DI extensions for the Z.ai Compendium adapter.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers Z.ai as the <see cref="IAIProvider"/> with options bound from <paramref name="configuration"/> at section
    /// <see cref="ZAiOptions.SectionName"/>.
    /// </summary>
    public static IServiceCollection AddCompendiumZAi(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<ZAiOptions>(configuration.GetSection(ZAiOptions.SectionName));
        return services.AddCompendiumZAiCore();
    }

    /// <summary>
    /// Registers Z.ai as the <see cref="IAIProvider"/> with options configured inline.
    /// </summary>
    public static IServiceCollection AddCompendiumZAi(
        this IServiceCollection services,
        Action<ZAiOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.Configure(configureOptions);
        return services.AddCompendiumZAiCore();
    }

    private static IServiceCollection AddCompendiumZAiCore(this IServiceCollection services)
    {
        services.AddHttpClient<ZAiHttpClient>()
            .RefuseRedirects()
            .AddProviderResilience(sp => sp.GetRequiredService<IOptions<ZAiOptions>>().Value.TimeoutSeconds);

        services.AddSingleton<ZAiAIProvider>();
        services.AddSingleton<IAIProvider>(sp => sp.GetRequiredService<ZAiAIProvider>());

        return services;
    }
}
