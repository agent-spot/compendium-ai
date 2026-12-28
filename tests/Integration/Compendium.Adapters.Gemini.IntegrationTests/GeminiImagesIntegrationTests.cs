// -----------------------------------------------------------------------
// <copyright file="GeminiImagesIntegrationTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Gemini.IntegrationTests;

/// <summary>
/// Makes one real image, billed to the key's project (image models have no free tier). Skipped without the API-key env var.
/// </summary>
[Trait("Category", "RequiresGemini")]
public sealed class GeminiImagesIntegrationTests
{
    private const string EnvVar = "GEMINI_API_KEY";

    [SkippableFact]
    public async Task Generate_OneImage_ReturnsItsBytesAndUsage()
    {
        var apiKey = Environment.GetEnvironmentVariable(EnvVar);
        Skip.If(string.IsNullOrEmpty(apiKey), $"{EnvVar} not set");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCompendiumGeminiImages(o => o.ApiKey = apiKey!);
        await using var sp = services.BuildServiceProvider();

        var result = await sp.GetRequiredService<IImageGenerator>().GenerateAsync(
            new ImageGenerationRequest { Prompt = "A plain red circle on a white background", AspectRatio = "1:1" },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue($"generation should succeed; error: {(result.IsFailure ? result.Error.Message : "")}");
        result.Value.Images.Should().NotBeEmpty();
        result.Value.Images[0].Bytes.Length.Should().BeGreaterThan(0);
        result.Value.Images[0].MediaType.Should().StartWith("image/");
        result.Value.Usage.OutputTokens.Should().BeGreaterThan(0);
    }
}
