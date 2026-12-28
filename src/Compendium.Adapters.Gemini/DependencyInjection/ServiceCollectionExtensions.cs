// -----------------------------------------------------------------------
// <copyright file="ServiceCollectionExtensions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Gemini.Configuration;
using Compendium.Adapters.Gemini.Http;
using Compendium.Adapters.Gemini.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters.Gemini.DependencyInjection;

/// <summary>
/// DI extensions for the Gemini Compendium adapter.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers Gemini as the <see cref="IAIProvider"/> with options bound from
    /// <paramref name="configuration"/> at section <see cref="GeminiOptions.SectionName"/>.
    /// </summary>
    public static IServiceCollection AddCompendiumGemini(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<GeminiOptions>(configuration.GetSection(GeminiOptions.SectionName));
        return services.AddCompendiumGeminiCore();
    }

    /// <summary>
    /// Registers Gemini as the <see cref="IAIProvider"/> with options configured inline.
    /// </summary>
    public static IServiceCollection AddCompendiumGemini(
        this IServiceCollection services,
        Action<GeminiOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.Configure(configureOptions);
        return services.AddCompendiumGeminiCore();
    }

    /// <summary>
    /// Registers the <see cref="IImageGenerator"/> over Gemini's image models, with options bound from
    /// <paramref name="configuration"/> at section <see cref="GeminiImageOptions.SectionName"/>.
    /// </summary>
    public static IServiceCollection AddCompendiumGeminiImages(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddOptions<GeminiImageOptions>().Bind(configuration.GetSection(GeminiImageOptions.SectionName));
        return services.AddCompendiumGeminiImagesCore();
    }

    /// <summary>
    /// Registers the <see cref="IImageGenerator"/> over Gemini's image models, with options configured inline.
    /// </summary>
    public static IServiceCollection AddCompendiumGeminiImages(
        this IServiceCollection services,
        Action<GeminiImageOptions> configureOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureOptions);

        services.AddOptions<GeminiImageOptions>().Configure(configureOptions);
        return services.AddCompendiumGeminiImagesCore();
    }

    private static IServiceCollection AddCompendiumGeminiCore(this IServiceCollection services)
    {
        services.AddHttpClient<GeminiHttpClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<GeminiOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        })
        .AddStandardResilienceHandler();

        services.AddSingleton<GeminiAIProvider>();
        services.AddSingleton<IAIProvider>(sp => sp.GetRequiredService<GeminiAIProvider>());

        return services;
    }

    private static IServiceCollection AddCompendiumGeminiImagesCore(this IServiceCollection services)
    {
        // A misconfiguration fails the start (or the first resolution), not a generation.
        services.AddOptions<GeminiImageOptions>()
            .Validate(options => options.IsValid(), GeminiImageOptions.InvalidMessage)
            .ValidateOnStart();

        var client = services.AddHttpClient<GeminiImageHttpClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<GeminiImageOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });

        client.RedactLoggedHeaders(_ => true);

        // A redirect would send the generation again, and the key to another host.
        client.ConfigurePrimaryHttpMessageHandler((handler, _) =>
        {
            if (handler is SocketsHttpHandler sockets)
            {
                sockets.AllowAutoRedirect = false;
            }
        });

        // No retry: a generation sent again may be billed twice. This also drops the resilience handler an application
        // gives to all its clients (ConfigureHttpClientDefaults).
#pragma warning disable EXTEXP0001 // RemoveAllResilienceHandlers is marked experimental.
        client.RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

        services.AddSingleton<GeminiImageGenerator>();
        services.AddSingleton<IImageGenerator>(sp => sp.GetRequiredService<GeminiImageGenerator>());

        return services;
    }
}
