// -----------------------------------------------------------------------
// <copyright file="RedirectRefusal.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters;

/// <summary>Compiled into every adapter that talks to a provider through <see cref="IHttpClientFactory"/>.</summary>
internal static class RedirectRefusal
{
    /// <summary>
    /// A redirect followed would take the key, the headers and the conversation to an address the options do not name:
    /// it comes back as the answer it is, one that is no success.
    /// </summary>
    public static IHttpClientBuilder RefuseRedirects(this IHttpClientBuilder builder) =>
        builder.ConfigurePrimaryHttpMessageHandler((handler, _) =>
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
}
