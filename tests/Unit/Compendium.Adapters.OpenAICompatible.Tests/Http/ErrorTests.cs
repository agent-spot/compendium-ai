// -----------------------------------------------------------------------
// <copyright file="ErrorTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Tests.Http;

/// <summary>
/// The errors of a provider: its own meaning of a status first, and the key never in a message.
/// </summary>
public class ErrorTests
{
    private static async Task<Error> ErrorOf(HttpStatusCode status, string body, Action<OpenAICompatibleOptions>? configure = null) =>
        (await new RecordedProvider().Answers(body, status).Provider(configure).CompleteAsync(RecordedProvider.Request())).Error;

    [Theory]
    [InlineData(401, "AI.InvalidApiKey")]
    [InlineData(402, "AI.InsufficientCredits")]
    [InlineData(404, "AI.ModelNotFound")]
    [InlineData(429, "AI.RateLimitExceeded")]
    [InlineData(500, "AI.ProviderError")]
    public async Task AStatus_HasItsUsualMeaning(int status, string code)
    {
        (await ErrorOf((HttpStatusCode)status, """{"error":{"message":"No."}}""")).Code.Should().Be(code);
    }

    [Theory]
    [InlineData("InvalidApiKey", "AI.InvalidApiKey")]
    [InlineData("ContentFiltered", "AI.ContentFiltered")]
    [InlineData("InvalidRequest", "AI.InvalidRequest")]
    [InlineData("ProviderUnavailable", "AI.ProviderUnavailable")]
    public async Task AStatus_MeansWhatTheOptionsSay(string meaning, string code)
    {
        (await ErrorOf(HttpStatusCode.Forbidden, "{}", o => o.Errors["403"] = meaning)).Code.Should().Be(code);
    }

    [Theory]
    [InlineData("""{"error":{"message":"It broke."}}""")]
    [InlineData("""{"error":"It broke."}""")]
    [InlineData("""{"message":"It broke."}""")]
    [InlineData("""{"detail":"It broke."}""")]
    public async Task TheMessage_IsReadWhereverTheProviderPutsIt(string body)
    {
        (await ErrorOf(HttpStatusCode.InternalServerError, body)).Message.Should().Contain("It broke.");
    }

    [Fact]
    public async Task AnErrorUnderA200_IsAFailure()
    {
        (await ErrorOf(HttpStatusCode.OK, """{"error":{"code":402,"message":"Empty."}}""")).Code.Should().Be("AI.InsufficientCredits");
    }

    [Fact]
    public async Task TheKey_IsNeverInAMessage()
    {
        var error = await ErrorOf(
            HttpStatusCode.InternalServerError, $$$"""{"error":{"message":"Key {{{RecordedProvider.ApiKey}}} is wrong."}}""");

        error.Message.Should().Contain("***").And.NotContain(RecordedProvider.ApiKey);
    }

    [Fact]
    public async Task ABodyThatIsNotJson_IsNotPassedOn()
    {
        var error = await ErrorOf(HttpStatusCode.BadGateway, "<html>internal-host</html>");

        error.Message.Should().Contain("502").And.NotContain("internal-host");
    }
}
