// -----------------------------------------------------------------------
// <copyright file="UsageTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Tests.Services;

/// <summary>
/// The usage of a call, for each place the known providers of the format write it: the options name the paths, a response
/// and a stream read the same thing.
/// </summary>
public class UsageTests
{
    public static TheoryData<string, string, UsageStats> Formats => new()
    {
        {
            // OpenAI and most of those that follow it.
            "details",
            """
            "usage":{"prompt_tokens":100,"completion_tokens":20,"prompt_tokens_details":{"cached_tokens":60,"cache_write_tokens":30},"completion_tokens_details":{"reasoning_tokens":5}}
            """,
            new UsageStats
            {
                PromptTokens = 100, CompletionTokens = 20, ReasoningTokens = 5,
                CacheReadTokens = 60, CacheWriteTokens = 30, CacheCounting = CacheCounting.Included,
            }
        },
        {
            // At the root of the usage.
            "root",
            """
            "usage":{"prompt_tokens":100,"completion_tokens":20,"cached_tokens":60}
            """,
            new UsageStats { PromptTokens = 100, CompletionTokens = 20, CacheReadTokens = 60, CacheCounting = CacheCounting.Included }
        },
        {
            // Hits and misses.
            "hits",
            """
            "usage":{"prompt_tokens":100,"completion_tokens":20,"prompt_cache_hit_tokens":60,"prompt_cache_miss_tokens":40}
            """,
            new UsageStats { PromptTokens = 100, CompletionTokens = 20, CacheReadTokens = 60, CacheCounting = CacheCounting.Included }
        },
        {
            // On top of the prompt tokens.
            "apart",
            """
            "usage":{"prompt_tokens":10,"completion_tokens":20,"cache_read_input_tokens":60,"cache_creation_input_tokens":30}
            """,
            new UsageStats
            {
                PromptTokens = 10, CompletionTokens = 20,
                CacheReadTokens = 60, CacheWriteTokens = 30, CacheCounting = CacheCounting.Apart,
            }
        },
        {
            // A router: the cost of the call and who served it, the latter outside the usage.
            "router",
            """
            "provider":"Host A","usage":{"prompt_tokens":100,"completion_tokens":20,"cost":0.00125,"prompt_tokens_details":{"cached_tokens":0}}
            """,
            new UsageStats
            {
                PromptTokens = 100, CompletionTokens = 20, CacheReadTokens = 0, CacheCounting = CacheCounting.Included,
                ReportedCost = 0.00125m, ReportedCostCurrency = "USD", ServedBy = "Host A",
            }
        },
        {
            "silent",
            """
            "usage":{"prompt_tokens":100,"completion_tokens":20}
            """,
            new UsageStats { PromptTokens = 100, CompletionTokens = 20 }
        },
    };

    private static void Configure(OpenAICompatibleOptions options, string format)
    {
        var usage = options.Usage;
        switch (format)
        {
            case "root":
                usage.CacheRead = "usage.cached_tokens";
                break;
            case "hits":
                usage.CacheRead = "usage.prompt_cache_hit_tokens";
                break;
            case "apart":
                usage.CacheRead = "usage.cache_read_input_tokens";
                usage.CacheWrite = "usage.cache_creation_input_tokens";
                usage.CacheCounting = CacheCounting.Apart;
                break;
            case "router":
                usage.Cost = "usage.cost";
                usage.CostCurrency = "USD";
                usage.Host = "provider";
                break;
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task AResponse_SaysWhatTheCallUsed(string format, string usage, UsageStats expected)
    {
        var recorded = new RecordedProvider().Answers(
            $$$"""{"id":"a-1","choices":[{"finish_reason":"stop","message":{"content":"Hi"}}],{{{usage.Trim()}}}}""");

        var result = await recorded.Provider(o => Configure(o, format)).CompleteAsync(RecordedProvider.Request());

        result.Value.Usage.Should().Be(expected);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task AStream_SaysIt_OnItsFinalChunk_WhenItComesAfterTheEnd(string format, string usage, UsageStats expected)
    {
        var recorded = new RecordedProvider().Streams(
            """{"id":"a-1","choices":[{"delta":{"content":"Hi"}}]}""",
            """{"id":"a-1","choices":[{"delta":{},"finish_reason":"stop"}]}""",
            $$$"""{"id":"a-1","choices":[],{{{usage.Trim()}}}}""",
            "[DONE]");

        var chunks = await RecordedProvider.Read(recorded.Provider(o => Configure(o, format)).StreamCompleteAsync(RecordedProvider.Request()));

        chunks.Should().HaveCount(2);
        chunks[^1].Value.IsFinal.Should().BeTrue();
        chunks[^1].Value.Usage.Should().Be(expected);
    }

    [Fact]
    public async Task APathTheProviderDoesNotHave_LeavesTheValueUnknown()
    {
        var recorded = new RecordedProvider().Answers(
            """{"choices":[{"finish_reason":"stop","message":{"content":"Hi"}}],"usage":{"prompt_tokens":9,"completion_tokens":1,"prompt_tokens_details":{"cached_tokens":4}}}""");

        var result = await recorded.Provider(o => o.Usage.CacheRead = string.Empty).CompleteAsync(RecordedProvider.Request());

        result.Value.Usage.CacheReadTokens.Should().BeNull();
        result.Value.Usage.CacheCounting.Should().BeNull();
    }
}
