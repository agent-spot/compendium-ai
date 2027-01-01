// -----------------------------------------------------------------------
// <copyright file="RealHandlerTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Amazon.BedrockRuntime;
using AwesomeAssertions;
using Compendium.Abstractions.AI;
using Compendium.Abstractions.AI.Models;
using Compendium.Adapters.Anthropic.DependencyInjection;
using Compendium.Adapters.AzureOpenAI.Configuration;
using Compendium.Adapters.AzureOpenAI.DependencyInjection;
using Compendium.Adapters.Bedrock.DependencyInjection;
using Compendium.Adapters.Cohere.DependencyInjection;
using Compendium.Adapters.DeepSeek.DependencyInjection;
using Compendium.Adapters.Gemini.DependencyInjection;
using Compendium.Adapters.HuggingFace.DependencyInjection;
using Compendium.Adapters.LiteLLM.DependencyInjection;
using Compendium.Adapters.Mercury.DependencyInjection;
using Compendium.Adapters.Mistral.DependencyInjection;
using Compendium.Adapters.Ollama.DependencyInjection;
using Compendium.Adapters.OpenAI.DependencyInjection;
using Compendium.Adapters.OpenAICompatible.DependencyInjection;
using Compendium.Adapters.OpenAICompatible.Tests.TestSupport;
using Compendium.Adapters.OpenRouter.DependencyInjection;
using Compendium.Adapters.ZAi.DependencyInjection;
using Compendium.Adapters.ZeroEntropy.DependencyInjection;
using Compendium.Core.Results;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Compendium.Adapters.RealHandler.Tests;

/// <summary>
/// Every adapter as it is registered, with its real HTTP handler, before a provider of this machine that redirects, fails,
/// hangs up or falls silent. No recorded answer shows any of it.
/// </summary>
public class RealHandlerTests
{
    private const string Key = "sk-local-key";
    private const string Question = "a question nobody else reads";

    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(10);

    /// <summary>Each adapter of a model: its name, and its registration on an address, a key and a timeout.</summary>
    private static readonly Dictionary<string, Action<IServiceCollection, string, int>> _models = new()
    {
        ["anthropic"] = (s, url, t) => s.AddCompendiumAnthropic(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url + "/", Key, t)),
        ["azure-openai"] = (s, url, t) => s.AddCompendiumAzureOpenAI(o =>
            (o.AuthMode, o.Endpoint, o.ApiKey, o.TimeoutSeconds) = (AzureOpenAIAuthMode.ApiKey, url, Key, t)),
        ["bedrock"] = (s, _, t) => s.AddCompendiumBedrock(o =>
            (o.Region, o.AccessKey, o.SecretKey, o.Timeout) = ("eu-west-1", Key, "local", TimeSpan.FromSeconds(t))),
        ["deepseek"] = (s, url, t) => s.AddCompendiumDeepSeek(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["gemini"] = (s, url, t) => s.AddCompendiumGemini(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["huggingface"] = (s, url, t) => s.AddCompendiumHuggingFace(o => (o.EndpointUrl, o.HfToken, o.TimeoutSeconds) = (url, Key, t)),
        ["litellm"] = (s, url, t) => s.AddCompendiumLiteLLM(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["mercury"] = (s, url, t) => s.AddCompendiumMercury(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["mistral"] = (s, url, t) => s.AddCompendiumMistral(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["ollama"] = (s, url, t) => s.AddCompendiumOllama(o => (o.BaseUrl, o.TimeoutSeconds) = (url, t)),
        ["openai"] = (s, url, t) => s.AddCompendiumOpenAI(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["openai-compatible"] = (s, url, t) => s.AddCompendiumOpenAICompatible(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["openrouter"] = (s, url, t) => s.AddOpenRouter(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["zai"] = (s, url, t) => s.AddCompendiumZAi(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
    };

    private static readonly Dictionary<string, Action<IServiceCollection, string, int>> _rerankers = new()
    {
        ["cohere"] = (s, url, t) => s.AddCompendiumCohereReranker(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["tei"] = (s, url, t) => s.AddCompendiumTeiReranker(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
        ["zeroentropy"] = (s, url, t) => s.AddCompendiumZeroEntropyReranker(o => (o.BaseUrl, o.ApiKey, o.TimeoutSeconds) = (url, Key, t)),
    };

    public static TheoryData<string, string> Calls
    {
        get
        {
            var calls = new TheoryData<string, string>();
            foreach (var model in _models.Keys)
            {
                calls.Add(model, "completion");
                calls.Add(model, "stream");
            }

            foreach (var reranker in _rerankers.Keys)
            {
                calls.Add(reranker, "rerank");
            }

            return calls;
        }
    }

    public static TheoryData<string, string> WholeAnswers
    {
        get
        {
            var calls = new TheoryData<string, string>();
            foreach (var call in Calls.Where(c => (string)c[1] != "stream"))
            {
                calls.Add((string)call[0], (string)call[1]);
            }

            return calls;
        }
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task ARedirect_IsAFailure_AndTakesNothingToTheAddressItNames(string adapter, string call)
    {
        await using var other = LocalProvider.Answers(Answer("200 OK"));
        await using var provider = LocalProvider.Answers(Answer("307 Temporary Redirect", $"Location: {other.BaseUrl}/elsewhere\r\n"));
        await using var services = Services(adapter, provider);

        var error = await ErrorOf(services, call).WaitAsync(TooLong);

        other.Requests.Should().BeEmpty();
        provider.Requests.Should().ContainSingle().Which.Should().Contain(Question);
        error.Should().NotBeNull();
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task ACallTheProviderFailed_IsNeverSentAgain(string adapter, string call)
    {
        await using var provider = LocalProvider.Answers(Answer("503 Service Unavailable"));
        await using var services = Services(adapter, provider);

        (await ErrorOf(services, call).WaitAsync(TooLong)).Should().NotBeNull();

        provider.Requests.Should().ContainSingle();
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task ACallTheProviderHungUpOn_IsNeverSentAgain(string adapter, string call)
    {
        await using var provider = LocalProvider.Answers(string.Empty);
        await using var services = Services(adapter, provider);

        try
        {
            (await ErrorOf(services, call).WaitAsync(TooLong)).Should().NotBeNull();
        }
        catch (HttpRequestException)
        {
            // Some adapters let the failure to open a stream out as it is; what matters here is that it was asked for once.
            call.Should().Be("stream");
        }

        provider.Requests.Should().ContainSingle();
    }

    [Theory]
    [MemberData(nameof(WholeAnswers))]
    public async Task AProviderThatFallsSilentInTheMiddleOfItsAnswer_IsWaitedForNoLongerThanTheTimeout(string adapter, string call)
    {
        await using var provider = LocalProvider.FallsSilentAfter("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 100\r\n\r\n{");
        await using var services = Services(adapter, provider, timeoutSeconds: 1);

        var error = await ErrorOf(services, call).WaitAsync(TooLong);

        error!.Code.Should().Be(call == "rerank" ? "AI.RerankFailed" : "AI.Timeout");
        provider.Requests.Should().ContainSingle();
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task AProviderThatNeverBeginsItsAnswer_IsWaitedForNoLongerThanTheTimeout(string adapter, string call)
    {
        await using var provider = LocalProvider.FallsSilentAfter(string.Empty);
        await using var services = Services(adapter, provider, timeoutSeconds: 1);

        try
        {
            (await ErrorOf(services, call).WaitAsync(TooLong))!.Code.Should().Be(call == "rerank" ? "AI.RerankFailed" : "AI.Timeout");
        }
        catch (TaskCanceledException)
        {
            // As above: the client's own timeout, never the one of the resilience around it.
            call.Should().Be("stream");
        }

        provider.Requests.Should().ContainSingle();
    }

    private static string Answer(string status, string headers = "") =>
        $"HTTP/1.1 {status}\r\n{headers}Content-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{{}}";

    private static ServiceProvider Services(string adapter, LocalProvider provider, int timeoutSeconds = 30)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        (_models.GetValueOrDefault(adapter) ?? _rerankers[adapter])(services, provider.BaseUrl, timeoutSeconds);
        var built = services.BuildServiceProvider();
        if (adapter == "bedrock")
        {
            // The one adapter without an address among its options: AWS's is told by the region.
            ((AmazonBedrockRuntimeConfig)built.GetRequiredService<IAmazonBedrockRuntime>().Config).ServiceURL = provider.BaseUrl;
        }

        return built;
    }

    private static async Task<Error?> ErrorOf(IServiceProvider services, string call)
    {
        var request = new CompletionRequest { Model = "m-1", Messages = [Message.User(Question)] };
        switch (call)
        {
            case "completion":
                return ErrorIn(await services.GetRequiredService<IAIProvider>().CompleteAsync(request));
            case "rerank":
                return ErrorIn(await services.GetRequiredService<IReranker>().RerankAsync(Question, ["a document"], new RerankOptions(), CancellationToken.None));
            default:
                await foreach (var chunk in services.GetRequiredService<IAIProvider>().StreamCompleteAsync(request))
                {
                    if (chunk.IsFailure)
                    {
                        return chunk.Error;
                    }
                }

                return null;
        }
    }

    private static Error? ErrorIn<T>(Result<T> result) => result.IsFailure ? result.Error : null;
}
