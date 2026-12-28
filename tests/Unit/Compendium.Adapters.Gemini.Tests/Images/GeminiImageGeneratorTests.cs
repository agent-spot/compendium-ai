// -----------------------------------------------------------------------
// <copyright file="GeminiImageGeneratorTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net.Http.Headers;
using static Compendium.Adapters.Gemini.Tests.Images.ImageTestSupport;

namespace Compendium.Adapters.Gemini.Tests.Images;

public class GeminiImageGeneratorTests
{
    [Fact]
    public async Task GenerateAsync_SendsTheDocumentedRequest()
    {
        var handler = Always(DocumentedAnswers.Completed());
        byte[] reference = [1, 2, 3, 250, 251, 252];

        var result = await Generator(handler).GenerateAsync(
            new ImageGenerationRequest
            {
                Prompt = "The same mug, on a beach",
                References =
                [
                    ImagePart.FromBytes("Image/PNG; name=mug.png", reference),
                    ImagePart.FromUrl("image/webp", new Uri("https://images.example/style.webp?sig=a%20b")),
                ],
                AspectRatio = "16:9",
                Resolution = ImageResolution.High,
                Model = "gemini-nano-banana-2.1",
            },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var (request, body) = handler.Sent.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.AbsoluteUri.Should().Be("https://generativelanguage.googleapis.com/v1beta/interactions");
        request.Headers.GetValues("x-goog-api-key").Should().Equal(ApiKey);
        request.Headers.GetValues("Api-Revision").Should().Equal("2026-05-20");
        request.Content!.Headers.ContentType!.MediaType.Should().Be("application/json");
        SameJson(body, $$"""
            {
              "model": "gemini-nano-banana-2.1",
              "input": [
                { "type": "text", "text": "The same mug, on a beach" },
                { "type": "image", "mime_type": "image/png", "data": "{{Convert.ToBase64String(reference)}}" },
                { "type": "image", "mime_type": "image/webp", "uri": "https://images.example/style.webp?sig=a%20b" }
              ],
              "response_format": { "type": "image", "aspect_ratio": "16:9", "image_size": "2K" },
              "store": false
            }
            """);
    }

    [Fact]
    public async Task GenerateAsync_WithoutOptions_SendsTheConfiguredDefaults_AndNoAspectRatio()
    {
        var handler = Always(DocumentedAnswers.Completed());

        await Generator(handler, o =>
        {
            o.BaseUrl = "https://proxy.example/google/";
            o.ApiVersion = "v1";
            o.DefaultResolution = ImageResolution.UltraHigh;
        }).GenerateAsync(Request("A cat"), CancellationToken.None);

        var (request, body) = handler.Sent.Single();
        request.RequestUri!.AbsoluteUri.Should().Be("https://proxy.example/google/v1/interactions");
        SameJson(body, """
            {
              "model": "gemini-nano-banana-3",
              "input": [ { "type": "text", "text": "A cat" } ],
              "response_format": { "type": "image", "image_size": "4K" },
              "store": false
            }
            """);
    }

    [Fact]
    public async Task GenerateAsync_BytesWinOverTheUrl()
    {
        var handler = Always(DocumentedAnswers.Completed());

        await Generator(handler).GenerateAsync(
            Request() with { References = [new ImagePart("image/png", new byte[] { 1 }, new Uri("http://not.read/a.png"))] },
            CancellationToken.None);

        handler.Sent.Single().Body.Should().Contain("\"data\":\"AQ==\"").And.NotContain("not.read");
    }

    [Fact]
    public async Task GenerateAsync_ReturnsTheImageOfTheAnswer_NeverTheDraftOfTheThought()
    {
        var result = await Generator(Always(DocumentedAnswers.Completed())).GenerateAsync(Request(), CancellationToken.None);

        var image = result.Value.Images.Should().ContainSingle().Subject;
        image.Bytes.ToArray().Should().Equal(DocumentedAnswers.Png);
        image.MediaType.Should().Be("image/png");
        result.Value.Model.Should().Be("gemini-nano-banana-3");
        result.Value.Usage.Should().Be(new ImageGenerationUsage
        {
            Images = 1,
            InputTokens = 268,
            InputImageTokens = 258,
            CachedInputTokens = 5,
            OutputTokens = 1330,
            OutputImageTokens = 1120,
        });
    }

    [Fact]
    public async Task GenerateAsync_KeepsTheMediaTypeGoogleGives()
    {
        // Even when the bytes say otherwise.
        var result = await Generator(Always(DocumentedAnswers.Completed(mimeType: "image/jpeg")))
            .GenerateAsync(Request(), CancellationToken.None);

        result.Value.Images.Single().MediaType.Should().Be("image/jpeg");
    }

    [Fact]
    public async Task GenerateAsync_WithoutMediaType_TellsItFromTheBytes_OrFails()
    {
        static string Untyped(byte[] bytes) =>
            DocumentedAnswers.Interaction($$"""{ "type": "model_output", "content": [ { "type": "image", "data": "{{Convert.ToBase64String(bytes)}}" } ] }""");

        (await Generator(Always(Untyped(DocumentedAnswers.Png))).GenerateAsync(Request(), CancellationToken.None))
            .Value.Images.Single().MediaType.Should().Be("image/png");
        (await Generator(Always(Untyped(DocumentedAnswers.Jpeg))).GenerateAsync(Request(), CancellationToken.None))
            .Value.Images.Single().MediaType.Should().Be("image/jpeg");
        (await Generator(Always(Untyped([1, 2, 3, 4]))).GenerateAsync(Request(), CancellationToken.None))
            .Error.Code.Should().Be("AI.ImageGenerationFailed");
    }

    [Fact]
    public async Task GenerateAsync_SeveralImagesInOneAnswer_ReturnsThemAll_WithoutTheUnreadableOne()
    {
        var png = Convert.ToBase64String(DocumentedAnswers.Png);
        var jpeg = Convert.ToBase64String(DocumentedAnswers.Jpeg);
        var answer = DocumentedAnswers.Interaction($$"""
            { "type": "a_step_of_the_future", "content": "not a list" },
            { "type": "model_output", "content": [
              { "type": "image", "mime_type": "image/png", "data": "{{png}}" },
              { "type": "image", "mime_type": "image/png", "data": "*** not base64 ***" } ] },
            { "type": "model_output", "content": [ { "type": "image", "mime_type": "image/jpeg", "data": "{{jpeg}}" } ] }
            """);

        var result = await Generator(Always(answer)).GenerateAsync(Request(), CancellationToken.None);

        result.Value.Images.Select(i => i.MediaType).Should().Equal("image/png", "image/jpeg");
        result.Value.Usage.Images.Should().Be(2);
    }

    [Fact]
    public async Task GenerateAsync_IncompleteAnswerWithAnImage_ReturnsIt()
    {
        var answer = DocumentedAnswers.Completed().Replace("\"completed\"", "\"incomplete\"", StringComparison.Ordinal);

        (await Generator(Always(answer)).GenerateAsync(Request(), CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task GenerateAsync_UsageGoogleDoesNotGive_IsNull_NeverZero()
    {
        var none = await Generator(Always(DocumentedAnswers.Completed(usage: null))).GenerateAsync(Request(), CancellationToken.None);
        none.Value.Usage.Should().Be(new ImageGenerationUsage { Images = 1 });

        var unknownReasoning = await Generator(Always(DocumentedAnswers.Completed("""{ "total_input_tokens": 10, "total_output_tokens": 1120 }""")))
            .GenerateAsync(Request(), CancellationToken.None);
        unknownReasoning.Value.Usage.Should().Be(new ImageGenerationUsage { Images = 1, InputTokens = 10 });

        var reasoningFromTheTotal = await Generator(Always(DocumentedAnswers.Completed(
                """{ "total_input_tokens": 10, "total_output_tokens": 1120, "total_tokens": 1180 }""")))
            .GenerateAsync(Request(), CancellationToken.None);
        reasoningFromTheTotal.Value.Usage.OutputTokens.Should().Be(1170);
    }

    [Fact]
    public async Task GenerateAsync_Count_MakesAsManyCalls_BoundedInParallel_AndAddsTheUsage()
    {
        var running = 0;
        var most = 0;
        var gate = new object();
        var handler = new ImageApiHandler(async (_, ct) =>
        {
            lock (gate)
            {
                most = Math.Max(most, ++running);
            }

            await Task.Delay(30, ct);
            lock (gate)
            {
                running--;
            }

            return ImageApiHandler.Json(DocumentedAnswers.Completed());
        });

        var result = await Generator(handler).GenerateAsync(Request() with { Count = 9 }, CancellationToken.None);

        handler.Calls.Should().Be(9);
        handler.Sent.Select(s => s.Body).Distinct().Should().ContainSingle();
        most.Should().BeInRange(2, GeminiImageGenerator.MaxConcurrentCalls);
        result.Value.Images.Should().HaveCount(9);
        result.Value.Usage.Should().Be(new ImageGenerationUsage
        {
            Images = 9,
            InputTokens = 9 * 268,
            InputImageTokens = 9 * 258,
            CachedInputTokens = 9 * 5,
            OutputTokens = 9 * 1330,
            OutputImageTokens = 9 * 1120,
        });
    }

    [Fact]
    public async Task GenerateAsync_SomeCallsFail_ReturnsTheImagesMade_WithTheirUsageAlone()
    {
        var handler = new ImageApiHandler(call => call == 2
            ? ImageApiHandler.Json(DocumentedAnswers.Error("api_error"), HttpStatusCode.InternalServerError)
            : ImageApiHandler.Json(DocumentedAnswers.Completed()));

        var result = await Generator(handler).GenerateAsync(Request() with { Count = 3 }, CancellationToken.None);

        handler.Calls.Should().Be(3, "the failed call is not sent again");
        result.Value.Images.Should().HaveCount(2);
        result.Value.Usage.Images.Should().Be(2);
        result.Value.Usage.InputTokens.Should().Be(2 * 268);
        result.Value.Usage.OutputTokens.Should().Be(2 * 1330);
    }

    [Fact]
    public async Task GenerateAsync_OneCallWithoutUsage_LeavesTheSumUnknown()
    {
        var handler = new ImageApiHandler(call => ImageApiHandler.Json(DocumentedAnswers.Completed(call == 1 ? null : DocumentedAnswers.Usage)));

        var result = await Generator(handler).GenerateAsync(Request() with { Count = 2 }, CancellationToken.None);

        result.Value.Usage.Should().Be(new ImageGenerationUsage { Images = 2 });
    }

    [Fact]
    public async Task GenerateAsync_AFailureTheNextCallWouldRepeat_StopsTheCallsNotSent()
    {
        var handler = Always(DocumentedAnswers.Error("payment_required"), HttpStatusCode.PaymentRequired);

        var result = await Generator(handler).GenerateAsync(Request() with { Count = 10 }, CancellationToken.None);

        result.Error.Code.Should().Be("AI.InsufficientCredits");
        handler.Calls.Should().BeLessThanOrEqualTo(GeminiImageGenerator.MaxConcurrentCalls);
    }

    [Theory]
    [InlineData(401, "authentication", "AI.InvalidApiKey")]
    [InlineData(403, "permission_denied", "AI.InvalidApiKey")]
    [InlineData(402, "payment_required", "AI.InsufficientCredits")]
    [InlineData(404, "model_not_found", "AI.ModelNotFound")]
    [InlineData(404, "not_found", "AI.ModelNotFound")]
    [InlineData(429, "rate_limit_exceeded", "AI.RateLimitExceeded")]
    [InlineData(429, "quota_exceeded", "AI.RateLimitExceeded")]
    [InlineData(429, "too_many_requests", "AI.RateLimitExceeded")]
    [InlineData(400, "safety", "AI.ContentFiltered")]
    [InlineData(400, "jailbreak", "AI.ContentFiltered")]
    [InlineData(400, "blocklist", "AI.ContentFiltered")]
    [InlineData(400, "prohibited_content", "AI.ContentFiltered")]
    [InlineData(400, "recitation", "AI.ContentFiltered")]
    [InlineData(400, "language", "AI.ContentFiltered")]
    [InlineData(400, "spii", "AI.ContentFiltered")]
    [InlineData(400, "content_blocked", "AI.ContentFiltered")]
    [InlineData(400, "image_safety", "AI.ContentFiltered")]
    [InlineData(400, "image_prohibited_content", "AI.ContentFiltered")]
    [InlineData(400, "image_recitation", "AI.ContentFiltered")]
    [InlineData(400, "image_other", "AI.ContentFiltered")]
    [InlineData(400, "invalid_request", "AI.ImageGenerationFailed")]
    [InlineData(400, "failed_precondition", "AI.ImageGenerationFailed")]
    [InlineData(400, "no_image", "AI.ImageGenerationFailed")]
    [InlineData(500, "api_error", "AI.ImageGenerationFailed")]
    [InlineData(503, "service_unavailable", "AI.ImageGenerationFailed")]
    [InlineData(504, "deadline_exceeded", "AI.ImageGenerationFailed")]
    public async Task GenerateAsync_MapsGooglesErrors_InOneCall_WithoutGooglesMessage(int status, string code, string expected)
    {
        var handler = Always(DocumentedAnswers.Error(code), (HttpStatusCode)status);

        var result = await Generator(handler).GenerateAsync(Request() with { Model = "gemini-x" }, CancellationToken.None);

        handler.Calls.Should().Be(1);
        result.Error.Code.Should().Be(expected);
        result.Error.Message.Should().NotContain("quotes the request");
        if (expected is "AI.ContentFiltered" or "AI.ImageGenerationFailed")
        {
            result.Error.Message.Should().Contain(code);
        }

        if (expected == "AI.ModelNotFound")
        {
            result.Error.Message.Should().Contain("gemini-x");
        }
    }

    [Fact]
    public async Task GenerateAsync_InvalidKeyInGooglesOlderErrorShape_IsInvalidApiKey()
    {
        var handler = Always(
            """
            { "error": { "code": 400, "message": "m", "status": "INVALID_ARGUMENT",
              "details": [ { "@type": "type.googleapis.com/google.rpc.ErrorInfo", "reason": "API_KEY_INVALID" } ] } }
            """,
            HttpStatusCode.BadRequest);

        (await Generator(handler).GenerateAsync(Request(), CancellationToken.None)).Error.Code.Should().Be("AI.InvalidApiKey");
    }

    [Fact]
    public async Task GenerateAsync_NotFoundWithoutGooglesError_DoesNotBlameTheModel()
    {
        var handler = Always("<html>Not here</html>", HttpStatusCode.NotFound);

        var error = (await Generator(handler).GenerateAsync(Request(), CancellationToken.None)).Error;

        error.Code.Should().Be("AI.ImageGenerationFailed");
        error.Message.Should().Contain("404").And.NotContain("html");
    }

    [Fact]
    public async Task GenerateAsync_ACodeThatIsFreeText_IsNotRepeated()
    {
        var handler = Always(DocumentedAnswers.Error("the prompt was: a secret"), HttpStatusCode.BadRequest);

        (await Generator(handler).GenerateAsync(Request(), CancellationToken.None)).Error.Message.Should().NotContain("secret");
    }

    [Fact]
    public async Task GenerateAsync_RateLimited_GivesTheRetryAfter()
    {
        var delay = new ImageApiHandler(_ => RateLimited(new RetryConditionHeaderValue(TimeSpan.FromSeconds(42))));
        (await Generator(delay).GenerateAsync(Request(), CancellationToken.None)).Error
            .Should().Be(AIErrors.RateLimitExceeded(TimeSpan.FromSeconds(42)));

        var date = new ImageApiHandler(_ => RateLimited(new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(5))));
        (await Generator(date).GenerateAsync(Request(), CancellationToken.None)).Error.Message.Should().Contain("Retry after 29");

        static HttpResponseMessage RateLimited(RetryConditionHeaderValue retryAfter)
        {
            var response = ImageApiHandler.Json(DocumentedAnswers.Error("rate_limit_exceeded"), HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = retryAfter;
            return response;
        }
    }

    public static TheoryData<string> AnswersWithoutImage => new()
    {
        DocumentedAnswers.Interaction(""),
        DocumentedAnswers.Interaction("""{ "type": "model_output", "content": [ { "type": "text", "text": "the prompt again" } ] }"""),
        DocumentedAnswers.Interaction($$"""{ "type": "thought", "summary": [ { "type": "image", "mime_type": "image/png", "data": "{{Convert.ToBase64String(DocumentedAnswers.Draft)}}" } ] }"""),
        DocumentedAnswers.Interaction("""{ "type": "model_output", "content": [ { "type": "image", "mime_type": "image/png", "data": "*** not base64 ***" } ] }"""),
        DocumentedAnswers.Interaction("""{ "type": "model_output", "content": [ { "type": "image", "mime_type": "image/png", "data": "" } ] }"""),
        DocumentedAnswers.Interaction("""{ "type": "model_output", "content": [ { "type": "image", "mime_type": "image/png", "uri": "https://files.example/1" } ] }"""),
        DocumentedAnswers.Interaction("", status: "failed", extra: """ "errors": [ { "code": "no_image", "message": "the prompt again" } ], """),
        DocumentedAnswers.Completed()[..200],
        "{}",
        "[]",
        "null",
        string.Empty,
    };

    [Theory]
    [MemberData(nameof(AnswersWithoutImage))]
    public async Task GenerateAsync_OkWithoutAReadableImage_IsImageGenerationFailed(string answer)
    {
        var error = (await Generator(Always(answer)).GenerateAsync(Request(), CancellationToken.None)).Error;

        error.Code.Should().Be("AI.ImageGenerationFailed");
        error.Message.Should().NotContain("the prompt again").And.NotContain("not base64");
    }

    [Theory]
    [InlineData("image_safety")]
    [InlineData("https://errors.example/codes/IMAGE_SAFETY")]
    public async Task GenerateAsync_FailedInteraction_BlockedForSafety_IsContentFiltered(string code)
    {
        var answer = DocumentedAnswers.Interaction("", status: "failed", extra: $$""" "errors": [ { "code": "{{code}}", "message": "m" } ], """);

        (await Generator(Always(answer)).GenerateAsync(Request(), CancellationToken.None)).Error.Code.Should().Be("AI.ContentFiltered");
    }

    [Fact]
    public async Task GenerateAsync_OurTimeout_IsTimeout_InOneCall()
    {
        var handler = new ImageApiHandler(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("never reached");
        });

        var result = await Generator(handler, o => o.TimeoutSeconds = 1).GenerateAsync(Request(), CancellationToken.None);

        result.Error.Should().Be(AIErrors.Timeout(TimeSpan.FromSeconds(1)));
        handler.Calls.Should().Be(1);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public async Task GenerateAsync_TheCallersCancellation_Throws(int count)
    {
        using var cts = new CancellationTokenSource();
        var handler = new ImageApiHandler(async (_, ct) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("never reached");
        });

        var act = () => Generator(handler).GenerateAsync(Request() with { Count = count }, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task GenerateAsync_TransportError_IsImageGenerationFailed_InOneCall()
    {
        var handler = new ImageApiHandler((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"));

        var result = await Generator(handler).GenerateAsync(Request(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.ImageGenerationFailed");
        handler.Calls.Should().Be(1);
    }

    public static TheoryData<string, ImageGenerationRequest, string> Refused()
    {
        var png = ImagePart.FromBytes("image/png", new byte[] { 1 });
        const string invalid = "AI.InvalidRequest";
        const string unsupported = "AI.UnsupportedContent";
        return new()
        {
            { "empty prompt", Request(" "), invalid },
            { "no image asked", Request() with { Count = 0 }, invalid },
            { "too many images", Request() with { Count = 11 }, invalid },
            { "malformed ratio", Request() with { AspectRatio = "wide" }, invalid },
            { "empty ratio", Request() with { AspectRatio = "" }, invalid },
            { "unsupported ratio", Request() with { AspectRatio = "7:5" }, invalid },
            { "ratio the model lacks", Request() with { AspectRatio = "1:8", Model = "gemini-3-pro-image" }, invalid },
            { "resolution the model lacks", Request() with { Resolution = ImageResolution.High, Model = "gemini-3.1-flash-lite-image" }, invalid },
            { "unknown resolution", Request() with { Resolution = (ImageResolution)9 }, invalid },
            { "15 references", Request() with { References = Enumerable.Repeat(png, 15).ToList() }, invalid },
            { "empty reference", Request() with { References = [ImagePart.FromBytes("image/png", ReadOnlyMemory<byte>.Empty)] }, invalid },
            { "reference without content", Request() with { References = [new ImagePart("image/png")] }, invalid },
            { "gif bytes", Request() with { References = [png, ImagePart.FromBytes("image/gif", new byte[] { 1 })] }, unsupported },
            { "pdf bytes", Request() with { References = [ImagePart.FromBytes("application/pdf", new byte[] { 1 })] }, unsupported },
            { "heic address", Request() with { References = [ImagePart.FromUrl("image/heic", new Uri("https://a.example/1"))] }, unsupported },
            { "http address", Request() with { References = [ImagePart.FromUrl("image/png", new Uri("http://a.example/1"))] }, unsupported },
            { "relative address", Request() with { References = [ImagePart.FromUrl("image/png", new Uri("/1.png", UriKind.Relative))] }, unsupported },
        };
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public async Task GenerateAsync_WhatGeminiDoesNotTake_IsRefusedBeforeAnyCall(string why, ImageGenerationRequest request, string expected)
    {
        var handler = Always(DocumentedAnswers.Completed());

        var result = await Generator(handler).GenerateAsync(request, CancellationToken.None);

        result.Error.Code.Should().Be(expected, why);
        handler.Calls.Should().Be(0, why);
    }

    [Fact]
    public async Task GenerateAsync_ReferencesOverTheRequestLimit_AreRefusedBeforeAnyCall()
    {
        var handler = Always(DocumentedAnswers.Completed());
        var large = ImagePart.FromBytes("image/png", new byte[40 * 1024 * 1024]);

        var result = await Generator(handler).GenerateAsync(Request() with { References = [large, large] }, CancellationToken.None);

        result.Error.Code.Should().Be("AI.InvalidRequest");
        handler.Calls.Should().Be(0);
    }

    [Theory]
    [InlineData("1:1"), InlineData("2:3"), InlineData("3:2"), InlineData("3:4"), InlineData("4:3"), InlineData("4:5"), InlineData("5:4")]
    [InlineData("9:16"), InlineData("16:9"), InlineData("21:9"), InlineData("1:4"), InlineData("4:1"), InlineData("1:8"), InlineData("8:1")]
    public async Task GenerateAsync_EveryDocumentedAspectRatio_IsSent(string ratio)
    {
        var handler = Always(DocumentedAnswers.Completed());

        await Generator(handler).GenerateAsync(Request() with { AspectRatio = ratio }, CancellationToken.None);

        handler.Sent.Single().Body.Should().Contain($"\"aspect_ratio\":\"{ratio}\"");
    }

    [Fact]
    public async Task GenerateAsync_FourteenReferences_AreSent()
    {
        var handler = Always(DocumentedAnswers.Completed());
        var references = Enumerable.Range(1, 14).Select(i => ImagePart.FromBytes("image/jpeg", new[] { (byte)i })).ToList();

        (await Generator(handler).GenerateAsync(Request() with { References = references }, CancellationToken.None)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task GenerateAsync_NullRequest_Throws()
    {
        var act = () => Generator(Always("{}")).GenerateAsync(null!, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    private static ImageApiHandler Always(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(_ => ImageApiHandler.Json(body, status));

    private static void SameJson(string actual, string expected) =>
        JsonElement.DeepEquals(JsonDocument.Parse(actual).RootElement, JsonDocument.Parse(expected).RootElement)
            .Should().BeTrue($"{actual} should be {expected}");
}
