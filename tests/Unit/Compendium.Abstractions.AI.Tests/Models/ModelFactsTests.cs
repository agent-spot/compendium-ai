// -----------------------------------------------------------------------
// <copyright file="ModelFactsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace Compendium.Abstractions.AI.Tests.Models;

public class ModelFactsTests
{
    [Theory]
    [InlineData("temperature", true, true)]
    [InlineData("temperature", false, true)]
    [InlineData("top_p", true, false)]
    [InlineData("top_p", false, null)]
    public void Accepts_RefusesOnlyWhatACompleteListLeavesOut(string name, bool complete, bool? expected) =>
        new ModelParameters { Accepted = ["temperature"], Complete = complete }.Accepts(name).Should().Be(expected);

    [Fact]
    public void Accepts_OnAnEmptyList_KnowsNothing() =>
        new ModelParameters { Accepted = [], Complete = true }.Accepts("temperature").Should().BeNull();

    [Fact]
    public void Model_WithNothingNew_IsWrittenAsBefore()
    {
        var json = JsonSerializer.Serialize(new AIModel { Id = "m", Name = "M", Provider = "p" });

        json.Should().Be(
            """{"Id":"m","Name":"M","Provider":"p","ContextWindow":null,"MaxOutputTokens":null,"SupportsStreaming":true,"SupportsEmbeddings":false,"SupportsVision":false,"SupportsTools":false,"PricingInputPerMillion":null,"PricingOutputPerMillion":null,"Metadata":null}""");
    }
}
