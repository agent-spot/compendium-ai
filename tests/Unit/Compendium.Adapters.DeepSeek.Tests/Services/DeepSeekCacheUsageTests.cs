// -----------------------------------------------------------------------
// <copyright file="DeepSeekCacheUsageTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.DeepSeek.Tests.TestSupport;

namespace Compendium.Adapters.DeepSeek.Tests.Services;

/// <summary>
/// DeepSeek splits prompt_tokens in hits and misses of its cache.
/// </summary>
public class DeepSeekCacheUsageTests
{
    private const string Answer =
        """
        {"id":"c1","object":"chat.completion","created":1,"model":"m","choices":[{"index":0,"message":{"role":"assistant","content":"Hi"},"finish_reason":"stop"}],"usage":{"prompt_tokens":2006,"completion_tokens":300,"total_tokens":2306,"prompt_cache_hit_tokens":1920,"prompt_cache_miss_tokens":86}}
        """;

    private const string Stream =
        """
        data: {"id":"c1","object":"chat.completion.chunk","created":1,"model":"m","choices":[{"index":0,"delta":{"role":"assistant","content":"Hi"},"finish_reason":null}]}

        data: {"id":"c1","object":"chat.completion.chunk","created":1,"model":"m","choices":[{"index":0,"delta":{},"finish_reason":"stop"}],"usage":{"prompt_tokens":2006,"completion_tokens":300,"total_tokens":2306,"prompt_cache_hit_tokens":1920,"prompt_cache_miss_tokens":86}}

        data: [DONE]


        """;

    private static readonly UsageStats Expected = new()
    {
        PromptTokens = 2006,
        CompletionTokens = 300,
        CacheReadTokens = 1920,
        CacheCounting = CacheCounting.Included,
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
