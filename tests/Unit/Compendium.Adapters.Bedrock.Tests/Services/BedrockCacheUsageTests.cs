// -----------------------------------------------------------------------
// <copyright file="BedrockCacheUsageTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Amazon.BedrockRuntime;
using Amazon.BedrockRuntime.Model;
using Amazon.Runtime.EventStreams;
using Compendium.Adapters.Bedrock.Tests.TestSupport;

namespace Compendium.Adapters.Bedrock.Tests.Services;

/// <summary>
/// Converse counts the cache apart from <c>inputTokens</c>.
/// </summary>
public class BedrockCacheUsageTests
{
    private static readonly UsageStats Expected = new()
    {
        PromptTokens = 86,
        CompletionTokens = 300,
        CacheReadTokens = 1920,
        CacheWriteTokens = 64,
        CacheCounting = CacheCounting.Apart,
    };

    private static TokenUsage Usage => new()
    {
        InputTokens = 86,
        OutputTokens = 300,
        CacheReadInputTokens = 1920,
        CacheWriteInputTokens = 64,
    };

    [Fact]
    public async Task CompleteAsync_ReadsTheWholeUsage()
    {
        var answer = BedrockTestFactories.SuccessConverseResponse();
        answer.Usage = Usage;
        var client = Substitute.For<IAmazonBedrockRuntime>();
        client.ConverseAsync(Arg.Any<ConverseRequest>(), Arg.Any<CancellationToken>()).Returns(answer);

        var result = await BedrockTestFactories.CreateProvider(client)
            .CompleteAsync(BedrockTestFactories.SimpleCompletionRequest(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Usage.Should().Be(Expected);
    }

    [Fact]
    public async Task StreamCompleteAsync_EndsWithTheWholeUsage()
    {
        var events = new IEventStreamEvent[]
        {
            new MessageStopEvent { StopReason = StopReason.End_turn },
            new ConverseStreamMetadataEvent { Usage = Usage },
        };

        var chunks = new List<CompletionChunk>();
        await foreach (var chunk in BedrockAIProvider.TranslateEventsAsync(
            "rid", "model", BedrockTestFactories.AsAsyncEvents(events), CancellationToken.None))
        {
            chunks.Add(chunk.Value);
        }

        chunks.Should().ContainSingle().Which.Usage.Should().Be(Expected);
    }
}
