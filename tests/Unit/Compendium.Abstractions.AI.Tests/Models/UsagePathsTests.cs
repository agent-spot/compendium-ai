// -----------------------------------------------------------------------
// <copyright file="UsagePathsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace Compendium.Abstractions.AI.Tests.Models;

public class UsagePathsTests
{
    private static readonly UsageStats Counted = new() { PromptTokens = 10, CompletionTokens = 5 };

    private static readonly UsagePaths All = new()
    {
        CacheRead = "cache.read",
        CacheWrite = "cache.write",
        Counting = CacheCounting.Apart,
        Reasoning = "thought",
        Cost = "cost",
        CostCurrency = "EUR",
        ServedBy = "host",
    };

    [Fact]
    public void Complete_ReadsWhatTheAnswerSays()
    {
        var usage = All.Complete(Counted, Json("""{"cache":{"read":7,"write":0},"thought":3,"cost":"0.0042","host":"h1"}"""));

        usage.Should().Be(Counted with
        {
            CacheReadTokens = 7,
            CacheWriteTokens = 0,
            CacheCounting = CacheCounting.Apart,
            ReasoningTokens = 3,
            ReportedCost = 0.0042m,
            ReportedCostCurrency = "EUR",
            ServedBy = "h1",
        });
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"cache":null,"thought":null,"cost":null,"host":null}""")]
    [InlineData("""{"cache":[7],"thought":{},"cost":"free","host":4}""")]
    [InlineData("""{"cache":{"read":-1,"write":1.5},"thought":99999999999,"cost":-2,"host":" "}""")]
    [InlineData("""[]""")]
    public void Complete_OnAnAnswerThatDoesNotSay_LeavesItUnknown(string answer) =>
        All.Complete(Counted, Json(answer)).Should().Be(Counted);

    [Fact]
    public void Complete_KeepsWhatTheUsageAlreadySays()
    {
        var read = Counted with { CacheReadTokens = 1, ReportedCost = 2m, ReportedCostCurrency = "USD", ServedBy = "h0" };

        var usage = All.Complete(read, Json("""{"cache":{"read":7},"cost":9,"host":"h1"}"""));

        usage.Should().Be(read with { CacheCounting = CacheCounting.Apart });
    }

    [Fact]
    public void Complete_FromTheFieldsLeftOverByAType_ReadsTheSame()
    {
        var fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            """{"prompt_tokens_details":{"cached_tokens":7},"completion_tokens_details":{"reasoning_tokens":3}}""");

        UsagePaths.OpenAI.Complete(Counted, fields).Should().Be(
            Counted with { CacheReadTokens = 7, CacheCounting = CacheCounting.Included, ReasoningTokens = 3 });
        UsagePaths.OpenAI.Complete(Counted, (Dictionary<string, JsonElement>?)null).Should().Be(Counted);
    }

    [Fact]
    public void Count_StopsAtEightLevels()
    {
        UsagePaths.Count(Json("""{"a":{"a":{"a":{"a":{"a":{"a":{"a":{"a":1}}}}}}}}"""), "a.a.a.a.a.a.a.a").Should().Be(1);
        UsagePaths.Count(Json("""{"a":{"a":{"a":{"a":{"a":{"a":{"a":{"a":{"a":1}}}}}}}}}"""), "a.a.a.a.a.a.a.a.a").Should().BeNull();
    }

    [Fact]
    public void Usage_WithNothingNew_IsWrittenAsBefore()
    {
        JsonSerializer.Serialize(Counted).Should().Be(
            """{"PromptTokens":10,"CompletionTokens":5,"TotalTokens":15,"ReasoningTokens":null,"EstimatedCostUsd":null}""");
    }

    private static JsonElement? Json(string text) => JsonDocument.Parse(text).RootElement;
}
