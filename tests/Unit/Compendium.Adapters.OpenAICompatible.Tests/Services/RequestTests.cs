// -----------------------------------------------------------------------
// <copyright file="RequestTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Tests.Services;

/// <summary>
/// What is put on the wire: the request as OpenAI's format writes it, with the names, the limits and the constants the
/// options give, and nothing a model is known to refuse.
/// </summary>
public class RequestTests
{
    private const string Answer = """{"id":"a-1","choices":[{"finish_reason":"stop","message":{"content":"Hi"}}],"usage":{"prompt_tokens":1,"completion_tokens":1}}""";

    private static readonly AgentTool Weather = new(
        "weather", "The weather of a city.", """{"type":"object","properties":{"city":{"type":"string"}}}""");

    private static CompletionRequest Full => new()
    {
        Model = "model-1",
        SystemPrompt = "Be brief.",
        Messages = [Message.User("Hi")],
        Temperature = 0.2f,
        MaxTokens = 300,
        TopP = 0.8f,
        FrequencyPenalty = 0.1f,
        PresencePenalty = 0.3f,
        StopSequences = ["END"],
        UserId = "u-1",
    };

    private static async Task<RecordedProvider> Send(CompletionRequest request, Action<OpenAICompatibleOptions>? configure = null)
    {
        var recorded = new RecordedProvider().Answers(Answer);
        var result = await recorded.Provider(configure).CompleteAsync(request);
        result.IsSuccess.Should().BeTrue();
        return recorded;
    }

    [Fact]
    public async Task ARequest_IsWrittenInTheFormat_WithTheKeyInItsHeader()
    {
        var recorded = await Send(Full);

        recorded.Bodies.Should().Equal(
            """{"model":"model-1","messages":[{"role":"system","content":"Be brief."},{"role":"user","content":"Hi"}],"temperature":0.2,"max_tokens":300,"top_p":0.8,"frequency_penalty":0.1,"presence_penalty":0.3,"stop":["END"],"stream":false,"user":"u-1"}""");
        var sent = recorded.Requests.Single();
        sent.RequestUri!.ToString().Should().Be("https://api.example.com/v1/chat/completions");
        sent.Headers.GetValues("Authorization").Should().Equal($"Bearer {RecordedProvider.ApiKey}");
    }

    [Fact]
    public async Task TheAddressTheAuthenticationAndTheHeaders_AreTheProviders()
    {
        var recorded = await Send(Full, o =>
        {
            o.BaseUrl = "https://api.example.com/openai/";
            o.Routes.Conversation = "v2/chat";
            o.AuthHeader = "api-key";
            o.AuthScheme = string.Empty;
            o.Headers["X-Title"] = "a title";
        });

        var sent = recorded.Requests.Single();
        sent.RequestUri!.ToString().Should().Be("https://api.example.com/openai/v2/chat");
        sent.Headers.GetValues("api-key").Should().Equal(RecordedProvider.ApiKey);
        sent.Headers.GetValues("X-Title").Should().Equal("a title");
        sent.Headers.Contains("Authorization").Should().BeFalse();
    }

    [Fact]
    public async Task AProviderWithoutAKey_GetsNoAuthentication()
    {
        var recorded = await Send(Full, o => o.ApiKey = null);

        recorded.Requests.Single().Headers.Contains("Authorization").Should().BeFalse();
    }

    [Fact]
    public async Task TheParameters_TakeTheProvidersNames_AndAnEmptyNameIsNotSent()
    {
        var recorded = await Send(Full, o =>
        {
            o.Names.MaxTokens = "max_completion_tokens";
            o.Names.User = string.Empty;
        });

        recorded.Body.ContainsKey("max_tokens").Should().BeFalse();
        ((int)recorded.Body["max_completion_tokens"]!).Should().Be(300);
        recorded.Body.ContainsKey("user").Should().BeFalse();
    }

    [Fact]
    public async Task AParameter_IsLeftOut_OnlyWhenTheModelsListIsWholeAndLeavesItOut()
    {
        static Action<OpenAICompatibleOptions> Accepting(bool complete) => o =>
            o.Models.Add(new ModelRules { Id = "model-1", Accepted = ["max_tokens"], Complete = complete });

        var whole = await Send(Full, Accepting(complete: true));
        var partial = await Send(Full, Accepting(complete: false));
        var other = await Send(Full with { Model = "model-2" }, Accepting(complete: true));

        whole.Body.Select(p => p.Key).Should().Equal("model", "messages", "max_tokens", "stream");
        partial.Body.ContainsKey("top_p").Should().BeTrue();
        other.Body.ContainsKey("top_p").Should().BeTrue();
    }

    [Fact]
    public async Task ATemperatureNobodyChose_IsNotSent_ToAModelWhoseListLeavesItOut()
    {
        var request = RecordedProvider.Request();

        var unknown = await Send(request);
        var without = await Send(request, o => o.Models.Add(new ModelRules { Accepted = ["max_tokens"] }));
        var with = await Send(request, o => o.Models.Add(new ModelRules { Accepted = ["temperature"] }));

        ((float)unknown.Body["temperature"]!).Should().Be(CompletionRequest.FallbackTemperature);
        without.Body.ContainsKey("temperature").Should().BeFalse();
        with.Body.ContainsKey("temperature").Should().BeTrue();
    }

    [Fact]
    public async Task ToolsAreRefusedBeforeTheCall_ByAModelKnownNotToCallThem()
    {
        var recorded = new RecordedProvider().Answers(Answer);
        var sut = recorded.Provider(o => o.Models.Add(new ModelRules { Id = "model-1", Tools = false }));
        var request = Full.WithTools([Weather]);

        var result = await sut.CompleteAsync(request);
        var stream = await RecordedProvider.Read(sut.StreamCompleteAsync(request));

        result.Error.Code.Should().Be("AI.InvalidRequest");
        stream.Should().ContainSingle().Which.Error.Code.Should().Be("AI.InvalidRequest");
        recorded.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ToolsAreSent_WhateverTheListOfTheParametersSays()
    {
        var recorded = await Send(
            Full.WithTools([Weather], "weather").WithParallelToolCalls(false),
            o => o.Models.Add(new ModelRules { Id = "model-1", Accepted = ["temperature"], Complete = true }));

        recorded.Body["tools"]!.ToJsonString().Should().Be(
            """[{"type":"function","function":{"name":"weather","description":"The weather of a city.","parameters":{"type":"object","properties":{"city":{"type":"string"}}}}}]""");
        recorded.Body["tool_choice"]!.ToJsonString().Should().Be("""{"type":"function","function":{"name":"weather"}}""");
        ((bool)recorded.Body["parallel_tool_calls"]!).Should().BeFalse();
    }

    [Fact]
    public async Task ATurnWithToolCalls_AndItsResult_GoBackAsTheFormatWritesThem()
    {
        var recorded = await Send(new CompletionRequest
        {
            Model = "model-1",
            Messages =
            [
                Message.User("Paris?"),
                new Message
                {
                    Role = MessageRole.Assistant,
                    Content = string.Empty,
                    ToolCalls = [new ToolCall { Id = "c1", Name = "weather", ArgumentsJson = "{\"city\":\"Paris\"}" }],
                },
                new Message { Role = MessageRole.Tool, Content = "Rain", ToolCallId = "c1" },
            ],
        });

        var messages = recorded.Body["messages"]!.AsArray();
        messages[1]!["tool_calls"]![0]!["id"]!.GetValue<string>().Should().Be("c1");
        messages[1]!["tool_calls"]![0]!["function"]!["arguments"]!.GetValue<string>().Should().Be("{\"city\":\"Paris\"}");
        messages[2]!["role"]!.GetValue<string>().Should().Be("tool");
        messages[2]!["tool_call_id"]!.GetValue<string>().Should().Be("c1");
    }

    [Fact]
    public async Task ASchema_IsSent_OnlyWhereItIsFollowed()
    {
        var request = Full with { ResponseSchema = new ResponseSchema { Name = "city", SchemaJson = """{"type":"object"}""" } };

        var silent = await Send(request);
        var provider = await Send(request, o => o.JsonSchema = true);
        var model = await Send(request, o =>
        {
            o.JsonSchema = true;
            o.Models.Add(new ModelRules { Id = "model-1", JsonSchema = false });
        });

        silent.Body.ContainsKey("response_format").Should().BeFalse();
        provider.Body["response_format"]!["type"]!.GetValue<string>().Should().Be("json_schema");
        provider.Body["response_format"]!["json_schema"]!["schema"]!.ToJsonString().Should().Be("""{"type":"object"}""");
        model.Body.ContainsKey("response_format").Should().BeFalse();
    }

    [Fact]
    public async Task TheReasoning_IsAskedInTheProvidersWords_WithItsRoomInTheLimit()
    {
        var request = Full with { Reasoning = new ReasoningOptions { Effort = ReasoningEffort.XHigh, BudgetTokens = 1000 } };

        var usual = await Send(request);
        var named = await Send(request, o => o.ReasoningEfforts["XHigh"] = "xhigh");
        var refused = await Send(request, o => o.Models.Add(new ModelRules { ReasoningEfforts = ["low"] }));

        usual.Body["reasoning_effort"]!.GetValue<string>().Should().Be("high");
        ((int)usual.Body["max_tokens"]!).Should().Be(1300);
        named.Body["reasoning_effort"]!.GetValue<string>().Should().Be("xhigh");
        refused.Body.ContainsKey("reasoning_effort").Should().BeFalse();
    }

    [Fact]
    public async Task TheGlmDialect_IsSpoken_OnlyWhenTheOptionsNameIt()
    {
        var request = Full with { Model = "vendor/glm-5.3", Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Max } };

        var plain = await Send(request);
        var dialect = await Send(request, o => o.Dialect = "glm");

        plain.Body["reasoning_effort"]!.GetValue<string>().Should().Be("high");
        dialect.Body["reasoning_effort"]!.GetValue<string>().Should().Be("max");
        ((int)dialect.Body["max_tokens"]!).Should().BeGreaterThan(300);
    }

    [Fact]
    public async Task TheConstants_AreInEveryConversation_AndWinOverTheRequest()
    {
        var recorded = await Send(Full, o => o.BodyJson = """{"provider":{"data_collection":"deny"},"top_p":1}""");

        recorded.Body["provider"]!.ToJsonString().Should().Be("""{"data_collection":"deny"}""");
        ((int)recorded.Body["top_p"]!).Should().Be(1);
    }

    [Fact]
    public async Task TheConstants_CompleteAnObjectTheRequestWrites()
    {
        var recorded = new RecordedProvider().Streams("""{"choices":[{"delta":{"content":"Hi"},"finish_reason":"stop"}]}""");
        var sut = recorded.Provider(o => o.BodyJson = """{"stream_options":{"extra":true}}""");

        await RecordedProvider.Read(sut.StreamCompleteAsync(Full));

        recorded.Body["stream_options"]!.ToJsonString().Should().Be("""{"include_usage":true,"extra":true}""");
    }

    [Fact]
    public async Task APartThatIsNotText_IsRefusedBeforeTheCall()
    {
        var recorded = new RecordedProvider().Answers(Answer);
        var request = new CompletionRequest
        {
            Model = "model-1",
            Messages = [Message.User("See", ImagePart.FromBytes("image/png", new byte[] { 1 }))],
        };

        var result = await recorded.Provider().CompleteAsync(request);

        result.Error.Code.Should().Be("AI.UnsupportedContent");
        recorded.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ARequestWithoutAModel_IsRefusedBeforeTheCall_WhenThereIsNoDefaultOne()
    {
        var recorded = new RecordedProvider().Answers(Answer);

        var result = await recorded.Provider(o => o.DefaultModel = null).CompleteAsync(RecordedProvider.Request(string.Empty));

        result.Error.Code.Should().Be("AI.InvalidRequest");
        recorded.Requests.Should().BeEmpty();
    }
}
