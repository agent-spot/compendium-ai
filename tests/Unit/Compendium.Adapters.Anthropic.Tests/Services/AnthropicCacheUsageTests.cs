// -----------------------------------------------------------------------
// <copyright file="AnthropicCacheUsageTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Anthropic.Tests.TestSupport;

namespace Compendium.Adapters.Anthropic.Tests.Services;

/// <summary>
/// Anthropic counts the cache apart from input_tokens, and gives it in the first event of a stream.
/// </summary>
public class AnthropicCacheUsageTests
{
    private const string Answer =
        """
        {"id":"msg_1","type":"message","role":"assistant","model":"m","content":[{"type":"text","text":"Hi"}],"stop_reason":"end_turn","usage":{"input_tokens":86,"cache_creation_input_tokens":64,"cache_read_input_tokens":1920,"output_tokens":300}}
        """;

    private const string Stream =
        """
        event: message_start
        data: {"type":"message_start","message":{"id":"msg_1","model":"m","usage":{"input_tokens":86,"cache_creation_input_tokens":64,"cache_read_input_tokens":1920,"output_tokens":1}}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hi"}}

        event: message_delta
        data: {"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":300}}

        event: message_stop
        data: {"type":"message_stop"}


        """;

    private static readonly UsageStats Expected = new()
    {
        PromptTokens = 86,
        CompletionTokens = 300,
        CacheReadTokens = 1920,
        CacheWriteTokens = 64,
        CacheCounting = CacheCounting.Apart,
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
