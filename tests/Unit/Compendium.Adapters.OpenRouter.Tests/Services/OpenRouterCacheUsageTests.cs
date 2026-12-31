// -----------------------------------------------------------------------
// <copyright file="OpenRouterCacheUsageTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.OpenRouter.Tests.TestSupport;

namespace Compendium.Adapters.OpenRouter.Tests.Services;

/// <summary>
/// OpenRouter counts the cache inside prompt_tokens, gives the cost of the call in dollars and names the host.
/// </summary>
public class OpenRouterCacheUsageTests
{
    private const string Answer =
        """
        {"id":"c1","object":"chat.completion","created":1,"model":"m","provider":"DeepInfra","choices":[{"index":0,"message":{"role":"assistant","content":"Hi"},"finish_reason":"stop"}],"usage":{"prompt_tokens":2006,"completion_tokens":300,"total_tokens":2306,"cost":0.0042,"prompt_tokens_details":{"cached_tokens":1920,"cache_write_tokens":64}}}
        """;

    private const string Stream =
        """
        data: {"id":"c1","object":"chat.completion.chunk","created":1,"model":"m","provider":"DeepInfra","choices":[{"index":0,"delta":{"role":"assistant","content":"Hi"},"finish_reason":null}]}

        data: {"id":"c1","object":"chat.completion.chunk","created":1,"model":"m","provider":"DeepInfra","choices":[{"index":0,"delta":{},"finish_reason":"stop"}],"usage":null}

        data: {"id":"c1","object":"chat.completion.chunk","created":1,"model":"m","provider":"DeepInfra","choices":[{"index":0,"delta":{"content":""},"finish_reason":null}],"usage":{"prompt_tokens":2006,"completion_tokens":300,"total_tokens":2306,"cost":0.0042,"prompt_tokens_details":{"cached_tokens":1920,"cache_write_tokens":64}}}

        data: [DONE]


        """;

    private static readonly UsageStats Expected = new()
    {
        PromptTokens = 2006,
        CompletionTokens = 300,
        CacheReadTokens = 1920,
        CacheWriteTokens = 64,
        CacheCounting = CacheCounting.Included,
        ReportedCost = 0.0042m,
        ReportedCostCurrency = "USD",
        ServedBy = "DeepInfra",
    };

    [Fact]
    public async Task CompleteAsync_ReadsTheWholeUsage()
    {
        var (client, handler) = TestFactories.CreateHttpClient();
        var sut = TestFactories.CreateProvider(client);
        handler.When("*").Respond("application/json", Answer);

        var result = await sut.CompleteAsync(TestFactories.SimpleCompletionRequest());

        result.IsSuccess.Should().BeTrue();
        result.Value.Usage.Should().Be(Expected);
    }

    [Fact]
    public async Task StreamCompleteAsync_EndsWithTheWholeUsage()
    {
        var (client, handler) = TestFactories.CreateHttpClient();
        var sut = TestFactories.CreateProvider(client);
        handler.When("*").Respond("text/event-stream", Stream);

        var chunks = new List<CompletionChunk>();
        await foreach (var chunk in sut.StreamCompleteAsync(TestFactories.SimpleCompletionRequest()))
        {
            chunk.IsSuccess.Should().BeTrue();
            chunks.Add(chunk.Value);
        }

        string.Concat(chunks.Select(c => c.ContentDelta)).Should().Be("Hi");
        chunks.Count(c => c.IsFinal).Should().Be(1);
        chunks[^1].IsFinal.Should().BeTrue();
        chunks[^1].Usage.Should().Be(Expected);
    }
}
