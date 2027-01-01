// -----------------------------------------------------------------------
// <copyright file="BedrockHttpClientFactory.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Amazon.Runtime;

namespace Compendium.Adapters.Bedrock.Http;

/// <summary>
/// The HTTP clients the AWS SDK sends through: no redirect is followed, and the timeout of a call runs to the last byte of an
/// answer read whole. The SDK's own clients end it at the headers, then read the answer without a token nor a limit.
/// </summary>
internal sealed class BedrockHttpClientFactory : HttpClientFactory
{
    /// <inheritdoc />
    public override HttpClient CreateHttpClient(IClientConfig clientConfig)
    {
        ArgumentNullException.ThrowIfNull(clientConfig);
        var client = new HttpClient(new WholeAnswerHandler(new SocketsHttpHandler { AllowAutoRedirect = false }));
        if (clientConfig.Timeout is { } timeout)
        {
            client.Timeout = timeout;
        }

        return client;
    }

    /// <summary>Reads every answer but a stream before it hands it over, while the client's timeout still runs.</summary>
    private sealed class WholeAnswerHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private const string EventStream = "application/vnd.amazon.eventstream";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Content.Headers.ContentType?.MediaType == EventStream)
            {
                return response;
            }

            try
            {
                await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }
}
