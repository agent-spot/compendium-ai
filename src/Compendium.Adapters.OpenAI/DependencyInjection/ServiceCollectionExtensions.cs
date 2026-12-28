// -----------------------------------------------------------------------
// <copyright file="ServiceCollectionExtensions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.OpenAI.Configuration;
using Compendium.Adapters.OpenAI.Http;
using Compendium.Adapters.OpenAI.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Compendium.Adapters.OpenAI.DependencyInjection;

/// <summary>
/// DI extensions for the OpenAI Compendium adapter.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers OpenAI as the <see cref="IAIProvider"/> with options bound from
    /// <paramref name="configuration"/> at section <see cref="OpenAIOptions.SectionName"/>.
    /// </summary>
    public static IServiceCollection AddCompendiumOpenAI(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<OpenAIOptions>(configuration.GetSection(OpenAIOptions.SectionName));
        return services.AddCompendiumOpenAICore();
    }

    /// <summary>
    /// Registers OpenAI as the <see cref="IAIProvider"/> with options configured inline.
    /// </summary>
    public static IServiceCollection AddCompendiumOpenAI(
        this IServiceCollection services,
        Action<OpenAIOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.Configure(configureOptions);
        return services.AddCompendiumOpenAICore();
    }

    /// <summary>
    /// Registers OpenAI as the <see cref="IImageGenerator"/> with options bound from <paramref name="configuration"/> at
    /// section <see cref="OpenAIImageOptions.SectionName"/>. Independent of <c>AddCompendiumOpenAI</c>.
    /// </summary>
    public static IServiceCollection AddCompendiumOpenAIImages(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<OpenAIImageOptions>(configuration.GetSection(OpenAIImageOptions.SectionName));
        return services.AddCompendiumOpenAIImagesCore();
    }

    /// <summary>
    /// Registers OpenAI as the <see cref="IImageGenerator"/> with options configured inline. Independent of
    /// <c>AddCompendiumOpenAI</c>.
    /// </summary>
    public static IServiceCollection AddCompendiumOpenAIImages(
        this IServiceCollection services,
        Action<OpenAIImageOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.Configure(configureOptions);
        return services.AddCompendiumOpenAIImagesCore();
    }

    private static IServiceCollection AddCompendiumOpenAICore(this IServiceCollection services)
    {
        services.AddHttpClient<OpenAIHttpClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<OpenAIOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .AddStandardResilienceHandler();

        services.AddSingleton<OpenAIAIProvider>();
        services.AddSingleton<IAIProvider>(sp => sp.GetRequiredService<OpenAIAIProvider>());

        return services;
    }

    private static IServiceCollection AddCompendiumOpenAIImagesCore(this IServiceCollection services)
    {
        // A misconfiguration fails the start (or the first resolution), not a generation.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OpenAIImageOptions>, OpenAIImageOptionsValidator>());
        services.AddOptions<OpenAIImageOptions>().ValidateOnStart();

        // A generation is billed, so a retried one may be billed twice: no resilience handler here, nor the one a host adds to
        // every client (ConfigureHttpClientDefaults), whose 30-second total would also cut a generation short.
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is marked experimental.
        services.AddHttpClient<OpenAIImageHttpClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<OpenAIImageOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .RedactLoggedHeaders(_ => true)
        .ConfigurePrimaryHttpMessageHandler((handler, _) =>
        {
            // A redirect would send the generation again.
            if (handler is SocketsHttpHandler sockets)
            {
                sockets.AllowAutoRedirect = false;
            }
        })
        .RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

        services.AddSingleton<OpenAIImageGenerator>();
        services.AddSingleton<IImageGenerator>(sp => sp.GetRequiredService<OpenAIImageGenerator>());

        return services;
    }
}
