// -----------------------------------------------------------------------
// <copyright file="CompletionStreamsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Abstractions.AI.Tests.Models;

public class CompletionStreamsTests
{
    private static readonly UsageStats Usage = new() { PromptTokens = 10, CompletionTokens = 5 };

    private static readonly CompletionChunk Text = new() { Id = "c", ContentDelta = "Hi" };

    private static readonly CompletionChunk Final = new() { Id = "c", ContentDelta = "", IsFinal = true, FinishReason = FinishReason.Stop };

    private static readonly CompletionChunk UsageOnly = new() { Id = "c", ContentDelta = "", Usage = Usage };

    [Fact]
    public async Task EndWithUsageAsync_PutsTheUsageThatFollowsOnTheFinalChunk()
    {
        var chunks = await Read(Result.Success(Text), Result.Success(Final), Result.Success(UsageOnly));

        chunks.Select(c => c.Value).Should().Equal(Text, Final with { Index = 1, Usage = Usage });
    }

    [Fact]
    public async Task EndWithUsageAsync_WithoutAnyUsage_StillEndsWithTheFinalChunk()
    {
        var chunks = await Read(Result.Success(Text), Result.Success(Final));

        chunks.Select(c => c.Value).Should().Equal(Text, Final with { Index = 1 });
    }

    [Fact]
    public async Task EndWithUsageAsync_WhenTheStreamBreaksAfterTheAnswer_KeepsTheAnswer()
    {
        var chunks = await Read(Result.Success(Final), Result.Failure<CompletionChunk>(AIErrors.StreamInterrupted()));

        chunks.Should().ContainSingle().Which.Value.Should().Be(Final);
    }

    [Fact]
    public async Task EndWithUsageAsync_WhenTheStreamBreaksBeforeTheEnd_EndsWithTheFailure()
    {
        var chunks = await Read(
            Result.Success(Text), Result.Failure<CompletionChunk>(AIErrors.StreamInterrupted()), Result.Success(Final));

        chunks.Should().HaveCount(2);
        chunks[1].Error.Code.Should().Be("AI.StreamInterrupted");
    }

    [Fact]
    public async Task EndWithUsageAsync_WhenTheFinalChunkHasItsUsage_ReadsNoFurther()
    {
        var final = Final with { Usage = Usage };

        var chunks = await Read(Result.Success(final), Result.Success(Text));

        chunks.Should().ContainSingle().Which.Value.Should().Be(final);
    }

    private static async Task<List<Result<CompletionChunk>>> Read(params Result<CompletionChunk>[] source)
    {
        var chunks = new List<Result<CompletionChunk>>();
        await foreach (var chunk in CompletionStreams.EndWithUsageAsync(
            Source(source), (c, index) => Result.Success(c with { Index = index })))
        {
            chunks.Add(chunk);
        }

        return chunks;
    }

    private static async IAsyncEnumerable<Result<CompletionChunk>> Source(IEnumerable<Result<CompletionChunk>> chunks)
    {
        foreach (var chunk in chunks)
        {
            await Task.Yield();
            yield return chunk;
        }
    }
}
