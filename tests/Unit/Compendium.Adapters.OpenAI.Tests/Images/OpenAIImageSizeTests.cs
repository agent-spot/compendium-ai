// -----------------------------------------------------------------------
// <copyright file="OpenAIImageSizeTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAI.Tests.Images;

/// <summary>
/// The sizes asked for, against the limits OpenAI documents: multiples of 16, at most 3840, 1:3 to 3:1, 655,360 to 8,294,400
/// pixels (developers.openai.com, guide "Image generation").
/// </summary>
public class OpenAIImageSizeTests
{
    [Theory]
    [InlineData("1:1", "1024x1024", "2048x2048", "2880x2880")]
    [InlineData("4:5", "896x1120", "1856x2320", "2560x3200")]
    [InlineData("9:16", "720x1280", "1584x2816", "2160x3840")]
    [InlineData("16:9", "1280x720", "2816x1584", "3840x2160")]
    [InlineData("3:2", "1536x1024", "2496x1664", "3504x2336")]
    [InlineData("2:3", "1024x1536", "1664x2496", "2336x3504")]
    [InlineData("1:3", "592x1776", "1184x3552", "1280x3840")]
    [InlineData("3:1", "1776x592", "3552x1184", "3840x1280")]
    [InlineData("191:100", "1344x704", "2720x1424", "3728x1952")]
    [InlineData("6:4", "1536x1024", "2496x1664", "3504x2336")]
    public void For_ARatio_IsTheSizeOfEachResolution(string ratio, string standard, string high, string ultraHigh)
    {
        Size(ratio, ImageResolution.Standard).Should().Be(standard);
        Size(ratio, ImageResolution.High).Should().Be(high);
        Size(ratio, ImageResolution.UltraHigh).Should().Be(ultraHigh);
    }

    [Fact]
    public void For_EveryRatioOpenAITakes_StaysWithinItsLimits_AndCloseToTheRatio()
    {
        foreach (var resolution in Enum.GetValues<ImageResolution>())
        {
            for (var w = 1; w <= 32; w++)
            {
                for (var h = 1; h <= 32; h++)
                {
                    if (w > 3 * h || h > 3 * w)
                    {
                        continue;
                    }

                    var edges = Size($"{w}:{h}", resolution).Split('x').Select(int.Parse).ToArray();
                    var because = $"{w}:{h} at {resolution} is {edges[0]}x{edges[1]}";

                    edges.Should().OnlyContain(e => e % 16 == 0 && e <= 3840, because);
                    (edges[0] * edges[1]).Should().BeInRange(655_360, 8_294_400, because);
                    ((double)edges[0] / edges[1]).Should().BeInRange(1.0 / 3, 3, because)
                        .And.BeApproximately((double)w / h, 0.01 * w / h, because);
                }
            }
        }
    }

    [Fact]
    public void For_NoRatioAndNoResolution_IsASquareOfTheDefaultResolution()
    {
        OpenAIImageSize.For(null, null, ImageResolution.Standard).Value.Should().Be("1024x1024");
    }

    [Theory]
    [InlineData(ImageResolution.Standard, "1024x1024")]
    [InlineData(ImageResolution.High, "2048x2048")]
    [InlineData(ImageResolution.UltraHigh, "2880x2880")]
    public void For_AResolutionWithoutARatio_IsASquareOfThatResolution(ImageResolution asked, string size)
    {
        OpenAIImageSize.For(null, asked, ImageResolution.Standard).Value.Should().Be(size);
    }

    [Fact]
    public void For_AHigherDefaultWithoutARatio_IsASquareOfThatResolution()
    {
        OpenAIImageSize.For(null, null, ImageResolution.High).Value.Should().Be("2048x2048");
    }

    [Fact]
    public void For_ARatioWithoutAResolution_TakesTheDefaultOne()
    {
        OpenAIImageSize.For("16:9", null, ImageResolution.UltraHigh).Value.Should().Be("3840x2160");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("16")]
    [InlineData("16:")]
    [InlineData(":9")]
    [InlineData("16/9")]
    [InlineData("16x9")]
    [InlineData("16:9:1")]
    [InlineData("0:1")]
    [InlineData("1:0")]
    [InlineData("-16:9")]
    [InlineData("1.91:1")]
    [InlineData(" 16:9")]
    [InlineData("99999999999:1")]
    [InlineData("landscape")]
    public void For_AMalformedRatio_IsInvalidRequest(string ratio)
    {
        var size = OpenAIImageSize.For(ratio, null, ImageResolution.Standard);

        size.Error.Code.Should().Be("AI.InvalidRequest");
        size.Error.Message.Should().Contain("width:height");
    }

    [Theory]
    [InlineData("4:1")]
    [InlineData("1:4")]
    [InlineData("301:100")]
    [InlineData("2147483647:1")]
    public void For_ARatioOpenAIDoesNotTake_IsInvalidRequest(string ratio)
    {
        var size = OpenAIImageSize.For(ratio, null, ImageResolution.Standard);

        size.Error.Code.Should().Be("AI.InvalidRequest");
        size.Error.Message.Should().Contain("between 1:3 and 3:1").And.Contain(ratio);
    }

    [Fact]
    public void For_AnUnknownResolution_IsInvalidRequest()
    {
        OpenAIImageSize.For("1:1", (ImageResolution)9, ImageResolution.Standard).Error.Code.Should().Be("AI.InvalidRequest");
    }

    private static string Size(string ratio, ImageResolution resolution) =>
        OpenAIImageSize.For(ratio, resolution, ImageResolution.Standard).Value;
}
