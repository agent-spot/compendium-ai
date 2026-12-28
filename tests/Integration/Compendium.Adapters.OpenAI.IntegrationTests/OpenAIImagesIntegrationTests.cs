// -----------------------------------------------------------------------
// <copyright file="OpenAIImagesIntegrationTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAI.IntegrationTests;

/// <summary>
/// Makes one low-quality image with the real OpenAI Images API, which bills it. Skipped when <c>OPENAI_API_KEY</c> is not
/// set, like <see cref="OpenAIIntegrationTests"/>.
/// </summary>
[Trait("Category", "RequiresOpenAI")]
public sealed class OpenAIImagesIntegrationTests
{
    private static string? ApiKey => Environment.GetEnvironmentVariable("OPENAI_API_KEY");

    [SkippableFact]
    public async Task Generate_BasicRoundTrip_ReturnsAPngAndItsUsage()
    {
        Skip.If(string.IsNullOrEmpty(ApiKey), "OPENAI_API_KEY not set");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCompendiumOpenAIImages(o =>
        {
            o.ApiKey = ApiKey!;
            o.DefaultModel = OpenAIImageOptions.FlareModel;
            o.Quality = "low";
        });
        await using var sp = services.BuildServiceProvider();

        var result = await sp.GetRequiredService<IImageGenerator>().GenerateAsync(
            new ImageGenerationRequest { Prompt = "A plain red circle on a white background", AspectRatio = "1:1" },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue($"the generation should succeed; error: {(result.IsFailure ? result.Error.Message : "")}");
        var image = result.Value.Images.Should().ContainSingle().Subject;
        image.MediaType.Should().Be("image/png");
        image.Bytes.ToArray().Should().StartWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 });
        result.Value.Usage.OutputTokens.Should().BeGreaterThan(0);
    }
}
