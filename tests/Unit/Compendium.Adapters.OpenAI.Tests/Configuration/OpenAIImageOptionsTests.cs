// -----------------------------------------------------------------------
// <copyright file="OpenAIImageOptionsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAI.Tests.Configuration;

public class OpenAIImageOptionsTests
{
    [Fact]
    public void Options_ByDefault_NeedOnlyAKey()
    {
        var options = new OpenAIImageOptions();
        options.Problem().Should().Be("ApiKey is required");

        options.ApiKey = "k";

        options.IsValid().Should().BeTrue();
        OpenAIImageOptions.SectionName.Should().Be("OpenAIImages");
        options.BaseUrl.Should().Be("https://api.openai.com/v1");
        options.DefaultModel.Should().Be("gpt-image-2.6-sunburst");
        options.DefaultResolution.Should().Be(ImageResolution.Standard);
        options.Quality.Should().BeNull();
        options.OutputFormat.Should().Be("png");
        options.MaxImagesPerRequest.Should().Be(10);
        options.TimeoutSeconds.Should().Be(300);
    }

    public static TheoryData<Action<OpenAIImageOptions>, string> Invalid => new()
    {
        { o => o.BaseUrl = "api.openai.com", "BaseUrl" },
        { o => o.BaseUrl = "ftp://api.openai.com", "BaseUrl" },
        { o => o.ApiKey = " ", "ApiKey" },
        { o => o.DefaultModel = "", "DefaultModel" },
        { o => o.DefaultResolution = (ImageResolution)7, "DefaultResolution" },
        { o => o.Quality = "best", "Quality" },
        { o => o.OutputFormat = "gif", "OutputFormat" },
        { o => o.OutputFormat = "", "OutputFormat" },
        { o => o.MaxImagesPerRequest = 0, "MaxImagesPerRequest" },
        { o => o.MaxImagesPerRequest = 11, "MaxImagesPerRequest" },
        { o => o.TimeoutSeconds = 0, "TimeoutSeconds" },
        { o => o.TimeoutSeconds = int.MaxValue, "TimeoutSeconds" },
    };

    [Theory]
    [MemberData(nameof(Invalid), DisableDiscoveryEnumeration = true)]
    public void Options_ThatCannotServeARequest_AreInvalid(Action<OpenAIImageOptions> configure, string named)
    {
        var options = new OpenAIImageOptions { ApiKey = "k" };
        configure(options);

        options.IsValid().Should().BeFalse();
        options.Problem().Should().StartWith(named);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("low")]
    [InlineData("medium")]
    [InlineData("high")]
    [InlineData("xhigh")]
    [InlineData("max")]
    [InlineData("auto")]
    public void Options_AQualityOpenAITakes_OrNone_IsValid(string? quality)
    {
        new OpenAIImageOptions { ApiKey = "k", Quality = quality }.IsValid().Should().BeTrue();
    }
}
