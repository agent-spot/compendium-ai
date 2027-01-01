// -----------------------------------------------------------------------
// <copyright file="BedrockErrorMappingTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using Compendium.Adapters.Bedrock.Tests.TestSupport;

namespace Compendium.Adapters.Bedrock.Tests.Services;

public class BedrockErrorMappingTests
{
    [Fact]
    public void Map_NullException_Throws() =>
        FluentActions.Invoking(() => BedrockErrorMapping.Map(null!, "m"))
            .Should().Throw<ArgumentNullException>();

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "AI.InvalidApiKey")]
    [InlineData(HttpStatusCode.Forbidden, "AI.InvalidApiKey")]
    [InlineData(HttpStatusCode.PaymentRequired, "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.NotFound, "AI.ModelNotFound")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "AI.TokenLimitExceeded")]
    [InlineData(HttpStatusCode.TooManyRequests, "AI.RateLimitExceeded")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "AI.ProviderUnavailable")]
    public void Map_KnownStatuses_MapToTypedErrors(HttpStatusCode status, string expectedCode)
    {
        var error = BedrockErrorMapping.Map(BedrockTestFactories.BedrockException(status), "m");
        error.Code.Should().Be(expectedCode);
    }

    [Fact]
    public void Map_UnknownStatus_FallsBackToProviderError()
    {
        var error = BedrockErrorMapping.Map(
            BedrockTestFactories.BedrockException(HttpStatusCode.BadGateway, code: "BadGateway", message: "upstream"),
            "m");

        error.Code.Should().Be("AI.ProviderError");
    }

    [Fact]
    public void Map_NotFound_CarriesModelIdIntoMessage()
    {
        var error = BedrockErrorMapping.Map(
            BedrockTestFactories.BedrockException(HttpStatusCode.NotFound),
            modelId: "anthropic.claude-3-haiku-20240307-v1:0");

        error.Message.Should().Contain("anthropic.claude-3-haiku-20240307-v1:0");
    }

    [Fact]
    public void MapCut_ASilence_IsATimeout_WhateverWrapsIt()
    {
        var timeout = TimeSpan.FromSeconds(7);
        var expected = AIErrors.Timeout(timeout);

        BedrockErrorMapping.MapCut(new TaskCanceledException(), timeout).Should().Be(expected);
        BedrockErrorMapping.MapCut(new Amazon.Runtime.AmazonClientException("sdk", new IOException("read", new TimeoutException())), timeout).Should().Be(expected);
    }

    [Fact]
    public void MapCut_AConnectionCut_IsAProviderError()
    {
        foreach (var cut in new Exception[] { new Amazon.Runtime.AmazonClientException("cut"), new HttpRequestException("cut"), new IOException("cut") })
        {
            BedrockErrorMapping.MapCut(cut, TimeSpan.FromSeconds(7)).Should().Be(AIErrors.ProviderError("cut"));
        }
    }

    [Fact]
    public void MapCut_AnythingElse_IsNotItsOwn() =>
        BedrockErrorMapping.MapCut(new InvalidOperationException("bug"), TimeSpan.FromSeconds(7)).Should().BeNull();
}
