// -----------------------------------------------------------------------
// <copyright file="AnswerTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Tests.Services;

/// <summary>
/// What is read back: the answer, the reasoning kept apart, the tool calls, whole or in pieces, and how a stream ends.
/// </summary>
public class AnswerTests
{
    private static async Task<List<Result<CompletionChunk>>> Stream(CompletionRequest request, params string[] frames) =>
        await RecordedProvider.Read(new RecordedProvider().Streams(frames).Provider().StreamCompleteAsync(request));

    private static CompletionRequest Reasoned => RecordedProvider.Request() with { Reasoning = new ReasoningOptions { IncludeReasoning = true } };

    [Theory]
    [InlineData("""{"content":"Answer.","reasoning_content":"Think."}""")]
    [InlineData("""{"content":"Answer.","reasoning":"Think."}""")]
    [InlineData("""{"content":[{"type":"thinking","thinking":[{"type":"text","text":"Think."}]},{"type":"text","text":"Answer."}]}""")]
    public async Task TheReasoning_IsKeptApart_AndGivenWhenAskedFor(string message)
    {
        var recorded = new RecordedProvider().Answers(
            $$"""{"id":"a-1","model":"served-1","created":1790000000,"choices":[{"finish_reason":"stop","message":{{message}}}]}""");
        var sut = recorded.Provider();

        var asked = await sut.CompleteAsync(Reasoned);
        var unasked = await sut.CompleteAsync(RecordedProvider.Request());

        asked.Value.Content.Should().Be("Answer.");
        asked.Value.Reasoning.Should().Be("Think.");
        asked.Value.Model.Should().Be("served-1");
        asked.Value.CreatedAt.Should().Be(DateTimeOffset.FromUnixTimeSeconds(1790000000).UtcDateTime);
        unasked.Value.Content.Should().Be("Answer.");
        unasked.Value.Reasoning.Should().BeNull();
    }

    [Fact]
    public async Task AStream_GivesTheReasoningThenTheAnswer_SpacesIncluded()
    {
        var chunks = await Stream(
            Reasoned,
            """{"id":"a-1","choices":[{"delta":{"reasoning_content":"Think."}}]}""",
            """{"id":"a-1","choices":[{"delta":{"content":"An"}}]}""",
            """{"id":"a-1","choices":[{"delta":{"content":" "}}]}""",
            """{"id":"a-1","choices":[{"delta":{"content":"answer"},"finish_reason":"length"}]}""",
            "[DONE]");

        chunks.Select(c => c.Value.ReasoningDelta).Should().Equal("Think.", null, null, null);
        string.Concat(chunks.Select(c => c.Value.ContentDelta)).Should().Be("An answer");
        chunks.Select(c => c.Value.Index).Should().Equal(0, 1, 2, 3);
        chunks[^1].Value.FinishReason.Should().Be(FinishReason.Length);
    }

    [Fact]
    public async Task AResponse_GivesItsToolCalls()
    {
        var recorded = new RecordedProvider().Answers(
            """{"id":"a-1","choices":[{"finish_reason":"tool_calls","message":{"content":null,"tool_calls":[{"id":"c1","type":"function","function":{"name":"weather","arguments":"{\"city\":\"Paris\"}"}},{"id":"null","function":{"name":"time","arguments":{"zone":"UTC"}}}]}}]}""");

        var result = await recorded.Provider().CompleteAsync(RecordedProvider.Request());

        result.Value.FinishReason.Should().Be(FinishReason.ToolCall);
        result.Value.ToolCalls.Should().HaveCount(2);
        result.Value.ToolCalls![0].Should().Be(new ToolCall { Id = "c1", Name = "weather", ArgumentsJson = "{\"city\":\"Paris\"}" });
        result.Value.ToolCalls[1].Name.Should().Be("time");
        result.Value.ToolCalls[1].ArgumentsJson.Should().Be("""{"zone":"UTC"}""");
        result.Value.ToolCalls[1].Id.Should().MatchRegex("^[0-9a-f]{9}$");
    }

    [Fact]
    public async Task AStream_PutsItsToolCallsTogether_OnTheFinalChunk()
    {
        var chunks = await Stream(
            RecordedProvider.Request(),
            """{"id":"a-1","choices":[{"delta":{"tool_calls":[{"index":0,"id":"c1","function":{"name":"weather","arguments":""}}]}}]}""",
            """{"id":"a-1","choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"{\"city\":"}},{"index":1,"id":"c2","function":{"name":"time"}}]}}]}""",
            """{"id":"a-1","choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"Paris\"}"}}]}}]}""",
            """{"id":"a-1","choices":[{"delta":{},"finish_reason":"tool_calls"}]}""",
            "[DONE]");

        var final = chunks.Should().ContainSingle().Which.Value;
        final.FinishReason.Should().Be(FinishReason.ToolCall);
        final.ToolCalls.Should().Equal(
            new ToolCall { Id = "c1", Name = "weather", ArgumentsJson = "{\"city\":\"Paris\"}" },
            new ToolCall { Id = "c2", Name = "time", ArgumentsJson = "{}" });
    }

    [Fact]
    public async Task WholeCalls_AllUnderTheIndexZero_StayApart()
    {
        var chunks = await Stream(
            RecordedProvider.Request(),
            """{"choices":[{"delta":{"tool_calls":[{"index":0,"id":"c1","function":{"name":"a","arguments":"{}"}}]}}]}""",
            """{"choices":[{"delta":{"tool_calls":[{"index":0,"id":"c2","function":{"name":"b","arguments":"{}"}}]},"finish_reason":"tool_calls"}]}""");

        chunks[^1].Value.ToolCalls!.Select(c => c.Name).Should().Equal("a", "b");
    }

    [Fact]
    public async Task AStreamCutBeforeItsEnd_SaysSo()
    {
        var chunks = await Stream(RecordedProvider.Request(), """{"choices":[{"delta":{"content":"Hal"}}]}""");

        chunks.Should().HaveCount(2);
        chunks[0].Value.ContentDelta.Should().Be("Hal");
        chunks[1].Error.Code.Should().Be("AI.StreamInterrupted");
    }

    [Fact]
    public async Task AStreamAnnouncedDoneWithoutAReason_EndsWithAFinalChunk()
    {
        var text = await Stream(
            RecordedProvider.Request(),
            """{"choices":[{"delta":{"content":"Hi"}}]}""",
            """{"choices":[],"usage":{"prompt_tokens":3,"completion_tokens":1}}""",
            "[DONE]");
        var tool = await Stream(
            RecordedProvider.Request(),
            """{"choices":[{"delta":{"tool_calls":[{"index":0,"id":"c1","function":{"name":"a","arguments":"{}"}}]}}]}""",
            "[DONE]");

        text[^1].Value.IsFinal.Should().BeTrue();
        text[^1].Value.FinishReason.Should().Be(FinishReason.Other);
        text[^1].Value.Usage!.PromptTokens.Should().Be(3);
        tool[^1].Value.FinishReason.Should().Be(FinishReason.ToolCall);
        tool[^1].Value.ToolCalls.Should().ContainSingle();
    }

    [Fact]
    public async Task CommentsAndUnreadableFrames_AreSkipped()
    {
        var recorded = new RecordedProvider().Answers(
            ": waiting\n\ndata:{\"choices\":[{\"delta\":{\"content\":\"Hi\"}}]}\n\ndata: {oops\n\ndata: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\n",
            mediaType: "text/event-stream");

        var chunks = await RecordedProvider.Read(recorded.Provider().StreamCompleteAsync(RecordedProvider.Request()));

        chunks.Should().OnlyContain(c => c.IsSuccess);
        string.Concat(chunks.Select(c => c.Value.ContentDelta)).Should().Be("Hi");
    }

    [Fact]
    public async Task AnErrorInAStream_EndsItWithThatError()
    {
        var chunks = await Stream(
            RecordedProvider.Request(),
            """{"choices":[{"delta":{"content":"Hal"}}]}""",
            """{"error":{"code":429,"message":"Slow down"}}""",
            """{"choices":[{"delta":{"content":"never"}}]}""");

        chunks.Should().HaveCount(2);
        chunks[1].Error.Code.Should().Be("AI.RateLimitExceeded");
    }

    [Fact]
    public async Task AnAnswerWithoutAChoice_IsAFailure()
    {
        var result = await new RecordedProvider().Answers("""{"id":"a-1","choices":[]}""").Provider().CompleteAsync(RecordedProvider.Request());

        result.Error.Code.Should().Be("AI.ProviderError");
    }

    [Fact]
    public async Task Embeddings_GoInBatches_AndComeBackInTheOrderOfTheInputs()
    {
        var recorded = new RecordedProvider()
            .Answers("""{"data":[{"index":1,"embedding":[2]},{"index":0,"embedding":[1,0.5]}],"usage":{"prompt_tokens":4}}""")
            .Answers("""{"data":[{"index":0,"embedding":[3]}],"usage":{"prompt_tokens":2}}""");
        var sut = recorded.Provider(o =>
        {
            o.MaxEmbeddingsBatchSize = 2;
            o.BodyJson = """{"provider":{"data_collection":"deny"}}""";
        });

        var result = await sut.EmbedAsync(new EmbeddingRequest { Model = "embed-1", Inputs = ["a", "b", "c"], Dimensions = 2 });

        recorded.Bodies.Should().Equal(
            """{"model":"embed-1","input":["a","b"],"dimensions":2}""",
            """{"model":"embed-1","input":["c"],"dimensions":2}""");
        result.Value.Embeddings.Select(e => e.Index).Should().Equal(0, 1, 2);
        result.Value.Embeddings.Select(e => e.Vector[0]).Should().Equal(1f, 2f, 3f);
        result.Value.Usage.PromptTokens.Should().Be(6);
    }

    [Theory]
    [InlineData("""{"data":[{"index":0,"embedding":[1]}]}""")]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},{"index":0,"embedding":[2]}]}""")]
    [InlineData("""{"data":[{"index":0,"embedding":[1]},{"index":1,"embedding":[]}]}""")]
    public async Task EmbeddingsThatDoNotAnswerEveryInput_AreAFailure(string answer)
    {
        var result = await new RecordedProvider().Answers(answer).Provider()
            .EmbedAsync(new EmbeddingRequest { Model = "embed-1", Inputs = ["a", "b"] });

        result.Error.Code.Should().Be("AI.ProviderError");
    }

    [Fact]
    public async Task WhatTheProviderDoesNotServe_IsRefusedBeforeTheCall()
    {
        var recorded = new RecordedProvider().Answers("{}");
        var sut = recorded.Provider(o => o.Routes = new RouteOptions { Conversation = "", Embeddings = "", Models = "" });

        (await sut.CompleteAsync(RecordedProvider.Request())).Error.Code.Should().Be("AI.InvalidRequest");
        (await sut.EmbedAsync(new EmbeddingRequest { Model = "m", Inputs = ["a"] })).Error.Code.Should().Be("AI.InvalidRequest");
        (await sut.ListModelsAsync()).Error.Code.Should().Be("AI.InvalidRequest");
        (await sut.HealthCheckAsync()).IsFailure.Should().BeTrue();
        recorded.Requests.Should().BeEmpty();
    }
}
