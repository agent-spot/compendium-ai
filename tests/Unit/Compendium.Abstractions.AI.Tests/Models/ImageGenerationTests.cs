// -----------------------------------------------------------------------
// <copyright file="ImageGenerationTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace Compendium.Abstractions.AI.Tests.Models;

public class ImageGenerationTests
{
    [Fact]
    public void Request_WithOnlyAPrompt_AsksForOneImageAndLeavesTheRestToTheAdapter()
    {
        var request = new ImageGenerationRequest { Prompt = "A red bicycle" };

        request.Count.Should().Be(1);
        request.References.Should().BeEmpty();
        request.AspectRatio.Should().BeNull();
        request.Resolution.Should().BeNull();
        request.Model.Should().BeNull();
    }

    [Theory]
    [InlineData(ImageResolution.Standard, "\"Standard\"")]
    [InlineData(ImageResolution.High, "\"High\"")]
    [InlineData(ImageResolution.UltraHigh, "\"UltraHigh\"")]
    public void Resolution_IsWrittenByItsName(ImageResolution resolution, string json)
    {
        JsonSerializer.Serialize(resolution).Should().Be(json);
        JsonSerializer.Deserialize<ImageResolution>(json).Should().Be(resolution);
    }

    [Fact]
    public void Usage_WithoutTokenCounts_LeavesThemUnknownRatherThanZero()
    {
        var usage = new ImageGenerationUsage { Images = 2 };

        usage.Images.Should().Be(2);
        usage.InputTokens.Should().BeNull();
        usage.InputImageTokens.Should().BeNull();
        usage.CachedInputTokens.Should().BeNull();
        usage.OutputTokens.Should().BeNull();
        usage.OutputImageTokens.Should().BeNull();
    }

    [Fact]
    public void Images_KeepTheBytesOfTheProvider()
    {
        byte[] bytes = [1, 2, 3];

        var images = new GeneratedImages
        {
            Images = [new GeneratedImage(bytes, "image/png")],
            Usage = new ImageGenerationUsage { Images = 1 },
            Model = "a-model",
        };

        images.Images.Should().ContainSingle().Which.Bytes.ToArray().Should().Equal(bytes);
        images.Images[0].MediaType.Should().Be("image/png");
        images.Model.Should().Be("a-model");
    }
}
