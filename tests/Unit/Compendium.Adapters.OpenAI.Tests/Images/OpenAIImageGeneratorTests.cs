// -----------------------------------------------------------------------
// <copyright file="OpenAIImageGeneratorTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net.Http.Headers;
using System.Text;
using Compendium.Adapters.OpenAI.Http;
using Compendium.Adapters.OpenAI.Tests.TestSupport;

namespace Compendium.Adapters.OpenAI.Tests.Images;

/// <summary>
/// <see cref="OpenAIImageGenerator"/> against a simulated Images API. The answers below are written from the shapes OpenAI
/// documents (developers.openai.com: API reference "Create image" and "Create image edit", guides "Image generation" and
/// "Error codes"); none is recorded from a real call.
/// </summary>
public class OpenAIImageGeneratorTests
{
    private const string BaseUrl = "https://api.openai.test/v1";
    private const string GenerationsUrl = BaseUrl + "/images/generations";
    private const string EditsUrl = BaseUrl + "/images/edits";
    private const string ApiKey = "sk-image-test-key-do-not-log";
    private const string Prompt = "A lighthouse keeper reading by lamplight";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 0xFB, 0xEF, 0xBE, 2];
    private static readonly byte[] OtherPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 8, 7];

    // From the documented shape of ImagesResponse, not from a real call.
    private static readonly string DocumentedAnswer = $$"""
        {
          "created": 1798416000,
          "background": "opaque",
          "data": [{ "b64_json": "{{Convert.ToBase64String(Png)}}" }],
          "model": "gpt-image-2.6-sunburst-2026-11-01",
          "output_format": "png",
          "quality": "medium",
          "size": "1024x1024",
          "usage": {
            "input_tokens": 850,
            "input_tokens_details": { "image_tokens": 800, "text_tokens": 50 },
            "output_tokens": 1500,
            "total_tokens": 2350,
            "output_tokens_details": { "image_tokens": 1449, "text_tokens": 51 }
          }
        }
        """;

    [Fact]
    public async Task GenerateAsync_WithoutReferences_PostsToGenerations()
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer));

        var result = await sut.GenerateAsync(Request() with { AspectRatio = "4:5", Count = 3 }, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var call = calls.Should().ContainSingle().Subject;
        call.Url.Should().Be(GenerationsUrl);
        call.ContentType.Should().Be("application/json");
        call.Headers["Authorization"].Should().Be($"Bearer {ApiKey}");
        call.Headers.Should().NotContainKey("OpenAI-Organization").And.NotContainKey("OpenAI-Project");
        var body = JsonDocument.Parse(call.Body).RootElement;
        body.EnumerateObject().Select(p => p.Name).Should().Equal("model", "prompt", "n", "size", "output_format");
        body.GetProperty("model").GetString().Should().Be("gpt-image-2.6-sunburst");
        body.GetProperty("prompt").GetString().Should().Be(Prompt);
        body.GetProperty("n").GetInt32().Should().Be(3);
        body.GetProperty("size").GetString().Should().Be("896x1120");
        body.GetProperty("output_format").GetString().Should().Be("png");
    }

    [Fact]
    public async Task GenerateAsync_WithReferences_PostsThemToEdits_InTheirOrder()
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer));
        var address = new Uri("https://images.example/mug.webp?signature=a%2Bb");

        var result = await sut.GenerateAsync(
            Request() with
            {
                References =
                [
                    ImagePart.FromBytes("Image/PNG; name=a.png", Png),
                    ImagePart.FromUrl("image/webp", address),
                    new ImagePart("image/jpeg", OtherPng, address),
                ],
            },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var call = calls.Should().ContainSingle().Subject;
        call.Url.Should().Be(EditsUrl);
        var body = JsonDocument.Parse(call.Body).RootElement;
        body.EnumerateObject().Select(p => p.Name).Should().Equal("model", "prompt", "images", "n", "size", "output_format");
        body.GetProperty("size").GetString().Should().Be("1024x1024");
        var images = body.GetProperty("images").EnumerateArray().ToList();
        images.Should().OnlyContain(i => i.EnumerateObject().Count() == 1);
        images.Select(i => i.GetProperty("image_url").GetString()).Should().Equal(
            "data:image/png;base64," + Convert.ToBase64String(Png),
            address.AbsoluteUri,
            "data:image/jpeg;base64," + Convert.ToBase64String(OtherPng));
        Convert.ToBase64String(Png).Should().Contain("+");
        call.Body.Should().Contain(Convert.ToBase64String(Png), "the base64 is not escaped, which would make it longer");
    }

    [Fact]
    public async Task GenerateAsync_TheOptions_AreSent()
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer), o =>
        {
            o.BaseUrl = BaseUrl + "/";
            o.ApiKey = ApiKey + "\n";
            o.Organization = "org-1";
            o.Project = "proj-1";
            o.DefaultModel = "gpt-image-2.6-flare";
            o.DefaultResolution = ImageResolution.High;
            o.Quality = "xhigh";
            o.OutputFormat = "webp";
        });

        await sut.GenerateAsync(Request() with { AspectRatio = "16:9", Model = " " }, CancellationToken.None);

        var call = calls.Single();
        call.Url.Should().Be(GenerationsUrl);
        call.Headers["Authorization"].Should().Be($"Bearer {ApiKey}", "a key read from a file with its newline is trimmed");
        call.Headers["OpenAI-Organization"].Should().Be("org-1");
        call.Headers["OpenAI-Project"].Should().Be("proj-1");
        var body = JsonDocument.Parse(call.Body).RootElement;
        body.GetProperty("model").GetString().Should().Be("gpt-image-2.6-flare");
        body.GetProperty("size").GetString().Should().Be("2816x1584");
        body.GetProperty("quality").GetString().Should().Be("xhigh");
        body.GetProperty("output_format").GetString().Should().Be("webp");
    }

    [Fact]
    public async Task GenerateAsync_TheCallsModelAndResolution_Win()
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer), o => o.DefaultResolution = ImageResolution.UltraHigh);

        await sut.GenerateAsync(
            Request() with { Model = "gpt-image-2.6-flare", Resolution = ImageResolution.Standard },
            CancellationToken.None);

        var body = JsonDocument.Parse(calls.Single().Body).RootElement;
        body.GetProperty("model").GetString().Should().Be("gpt-image-2.6-flare");
        body.GetProperty("size").GetString().Should().Be("1024x1024");
    }

    [Fact]
    public async Task GenerateAsync_ReturnsTheBytesUntouched_TheModelAndTheUsage()
    {
        var (sut, _) = Create(Answer(DocumentedAnswer));

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        var image = result.Value.Images.Should().ContainSingle().Subject;
        image.Bytes.ToArray().Should().Equal(Png);
        image.MediaType.Should().Be("image/png");
        result.Value.Model.Should().Be("gpt-image-2.6-sunburst-2026-11-01");
        result.Value.Usage.Should().Be(new ImageGenerationUsage
        {
            Images = 1,
            InputTokens = 850,
            InputImageTokens = 800,
            CachedInputTokens = null,
            OutputTokens = 1500,
            OutputImageTokens = 1449,
        });
    }

    [Fact]
    public async Task GenerateAsync_WhatOpenAIDoesNotSay_IsNullOrAsAsked()
    {
        var (sut, _) = Create(
            Answer($$"""{"data":[{"b64_json":"{{Convert.ToBase64String(Png)}}"}]}"""),
            o => o.OutputFormat = "jpeg");

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Value.Usage.Should().Be(new ImageGenerationUsage { Images = 1 });
        result.Value.Model.Should().Be("gpt-image-2.6-sunburst");
        result.Value.Images.Single().MediaType.Should().Be("image/jpeg");
    }

    [Theory]
    [InlineData("png", "image/png")]
    [InlineData("jpeg", "image/jpeg")]
    [InlineData("webp", "image/webp")]
    [InlineData("unheard-of", "image/webp")]
    public async Task GenerateAsync_TheMediaType_IsTheFormatOpenAIAnswers(string format, string mediaType)
    {
        var (sut, _) = Create(
            Answer($$"""{"output_format":"{{format}}","data":[{"b64_json":"{{Convert.ToBase64String(Png)}}"}]}"""),
            o => o.OutputFormat = "webp");

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Value.Images.Single().MediaType.Should().Be(mediaType);
    }

    [Fact]
    public async Task GenerateAsync_SeveralImages_ComeBackInOrder_EvenFewerThanAsked()
    {
        var (sut, _) = Create(Answer(
            $$"""{"data":[{"b64_json":"{{Convert.ToBase64String(Png)}}"},{"b64_json":"{{Convert.ToBase64String(OtherPng)}}"}]}"""));

        var result = await sut.GenerateAsync(Request() with { Count = 4 }, CancellationToken.None);

        result.Value.Images.Select(i => Convert.ToHexString(i.Bytes.Span)).Should().Equal(Convert.ToHexString(Png), Convert.ToHexString(OtherPng));
        result.Value.Usage.Images.Should().Be(2);
    }

    [Fact]
    public async Task GenerateAsync_AnUnreadableImageAmongOthers_IsLeftOut()
    {
        var (sut, _) = Create(Answer(
            $$"""{"data":[{"b64_json":"%%%"},null,{"b64_json":"{{Convert.ToBase64String(OtherPng)}}"}]}"""));

        var result = await sut.GenerateAsync(Request() with { Count = 3 }, CancellationToken.None);

        result.Value.Images.Should().ContainSingle().Which.Bytes.ToArray().Should().Equal(OtherPng);
        result.Value.Usage.Images.Should().Be(1);
    }

    [Theory]
    [InlineData("""{"data":[]}""", "without an image")]
    [InlineData("""{"created":0}""", "without an image")]
    [InlineData("""{"data":[{}]}""", "cannot be read")]
    [InlineData("""{"data":[{"b64_json":""}]}""", "cannot be read")]
    [InlineData("""{"data":[{"b64_json":"not base64!"}]}""", "cannot be read")]
    [InlineData("null", "empty body")]
    [InlineData("", "unreadable body")]
    [InlineData("{not json", "unreadable body")]
    public async Task GenerateAsync_A200WithoutAnImage_IsImageGenerationFailed(string answer, string reason)
    {
        var (sut, calls) = Create(Answer(answer));

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.ImageGenerationFailed");
        result.Error.Message.Should().Contain(reason);
        calls.Should().ContainSingle("it was billed");
    }

    [Theory]
    [InlineData("""{"moderation_stage":"input","categories":["harassment"]}""", "refused the prompt or a reference image")]
    [InlineData("""{"moderation_stage":"output","categories":[]}""", "withheld the generated image")]
    [InlineData("""{"moderation_stage":"unknown"}""", "refused the image generation")]
    [InlineData("null", "refused the image generation")]
    public async Task GenerateAsync_ARefusalForSafety_IsContentFiltered(string details, string reason)
    {
        var (sut, _) = Create(() => Json(
            HttpStatusCode.BadRequest,
            $$$"""{"error":{"type":"image_generation_user_error","code":"moderation_blocked","moderation_details":{{{details}}}}}"""));

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.ContentFiltered");
        result.Error.Message.Should().Contain(reason);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, """{"error":{"message":"Incorrect API key provided: sk-image-********-log.","type":"invalid_request_error","code":"invalid_api_key"}}""", "AI.InvalidApiKey")]
    [InlineData(HttpStatusCode.Unauthorized, "", "AI.InvalidApiKey")]
    [InlineData(HttpStatusCode.PaymentRequired, "{}", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"type":"insufficient_quota","code":"credit_balance_exhausted"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":"billing_not_active"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":"organization_spend_limit_exceeded"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":"project_spend_limit_exceeded"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":"api_key_spend_limit_exceeded"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":"organization_usage_limit_exceeded"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"type":"insufficient_quota","code":"insufficient_quota"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"type":"insufficient_quota","code":"some_new_limit"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"type":"insufficient_quota","code":null}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"code":"billing_hard_limit_reached"}}""", "AI.InsufficientCredits")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"code":"rate_limit_exceeded"}}""", "AI.RateLimitExceeded")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"type":"rate_limit_error","code":"slow_down"}}""", "AI.RateLimitExceeded")]
    [InlineData(HttpStatusCode.TooManyRequests, """{"error":{"type":"insufficient_quota","code":"rate_limit_exceeded"}}""", "AI.RateLimitExceeded")]
    [InlineData(HttpStatusCode.TooManyRequests, "<html>", "AI.RateLimitExceeded")]
    [InlineData(HttpStatusCode.NotFound, """{"error":{"type":"invalid_request_error","code":"model_not_found","param":null}}""", "AI.ModelNotFound")]
    [InlineData(HttpStatusCode.Forbidden, """{"error":{"code":"model_not_found"}}""", "AI.ModelNotFound")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"code":"invalid_value","param":"model"}}""", "AI.ModelNotFound")]
    [InlineData(HttpStatusCode.NotFound, """{"error":{"type":"invalid_request_error"}}""", "AI.ImageGenerationFailed")]
    [InlineData(HttpStatusCode.InternalServerError, """{"error":{"param":"model"}}""", "AI.ImageGenerationFailed")]
    public async Task GenerateAsync_ARefusal_IsItsTypedError(HttpStatusCode status, string body, string code)
    {
        var (sut, calls) = Create(() => Json(status, body));

        var result = await sut.GenerateAsync(Request() with { Model = "gpt-image-9" }, CancellationToken.None);

        result.Error.Code.Should().Be(code);
        calls.Should().ContainSingle();
        if (code == "AI.ModelNotFound")
        {
            result.Error.Message.Should().Contain("gpt-image-9");
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"message":"Invalid size","type":"invalid_request_error","code":"invalid_value","param":"size"}}""", "OpenAI answered 400 (code invalid_value, type invalid_request_error, param size).")]
    [InlineData(HttpStatusCode.ServiceUnavailable, """{"error":{"type":"service_unavailable_error","code":"server_is_overloaded"}}""", "OpenAI answered 503 (code server_is_overloaded, type service_unavailable_error).")]
    [InlineData(HttpStatusCode.Forbidden, """{"error":{"message":"Your organization must be verified to use the model `x`.","type":"invalid_request_error","param":null,"code":null}}""", "OpenAI answered 403 (type invalid_request_error): the organization must be verified at OpenAI")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":{"code":42,"type":["x"],"param":"a lighthouse, by lamplight"}}""", "OpenAI answered 400.")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"no"}""", "OpenAI answered 400.")]
    [InlineData(HttpStatusCode.BadRequest, "[]", "OpenAI answered 400.")]
    [InlineData(HttpStatusCode.BadGateway, "<html>bad gateway</html>", "OpenAI answered 502.")]
    [InlineData(HttpStatusCode.InternalServerError, "", "OpenAI answered 500.")]
    public async Task GenerateAsync_AnotherError_IsImageGenerationFailed_WithWhatIdentifiesIt(HttpStatusCode status, string body, string message)
    {
        var (sut, calls) = Create(() => Json(status, body));

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.ImageGenerationFailed");
        result.Error.Message.Should().Contain(message);
        calls.Should().ContainSingle();
    }

    [Theory]
    [InlineData("1500", "42", 1.5)]
    [InlineData("soon", "42", 42)]
    [InlineData(null, "42", 42)]
    public async Task GenerateAsync_ARateLimit_CarriesItsDelay(string? milliseconds, string seconds, double expected)
    {
        var (sut, _) = Create(() =>
        {
            var response = Json(HttpStatusCode.TooManyRequests, """{"error":{"code":"rate_limit_exceeded"}}""");
            response.Headers.TryAddWithoutValidation("Retry-After", seconds);
            if (milliseconds is not null)
            {
                response.Headers.TryAddWithoutValidation("retry-after-ms", milliseconds);
            }

            return response;
        });

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Error.Should().Be(AIErrors.RateLimitExceeded(TimeSpan.FromSeconds(expected)));
    }

    [Fact]
    public async Task GenerateAsync_ARateLimit_WithADate_APastOne_OrNothing()
    {
        var dates = new Queue<DateTimeOffset?>([DateTimeOffset.UtcNow.AddMinutes(5), DateTimeOffset.UtcNow.AddMinutes(-5), null]);
        var (sut, _) = Create(() =>
        {
            var response = Json(HttpStatusCode.TooManyRequests, "{}");
            response.Headers.RetryAfter = dates.Dequeue() is { } date ? new RetryConditionHeaderValue(date) : null;
            return response;
        });

        var ahead = await sut.GenerateAsync(Request(), CancellationToken.None);
        var past = await sut.GenerateAsync(Request(), CancellationToken.None);
        var none = await sut.GenerateAsync(Request(), CancellationToken.None);

        ahead.Error.Message.Should().Contain("Retry after");
        past.Error.Should().Be(AIErrors.RateLimitExceeded());
        none.Error.Should().Be(AIErrors.RateLimitExceeded());
    }

    [Fact]
    public async Task GenerateAsync_OurTimeout_IsTimeout_AndIsNotSentAgain()
    {
        var (sut, calls) = Create(() => throw new TaskCanceledException("timeout"), o => o.TimeoutSeconds = 7);

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Error.Should().Be(AIErrors.Timeout(TimeSpan.FromSeconds(7)));
        calls.Should().ContainSingle();
    }

    [Fact]
    public async Task GenerateAsync_ATransportError_IsImageGenerationFailed_AndIsNotSentAgain()
    {
        var (sut, calls) = Create(() => throw new HttpRequestException("connection refused"));

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.ImageGenerationFailed");
        result.Error.Message.Should().Contain("connection refused");
        calls.Should().ContainSingle();
    }

    [Fact]
    public async Task GenerateAsync_TheCallersCancellation_Throws()
    {
        using var cts = new CancellationTokenSource();
        var (sut, _) = Create(() =>
        {
            cts.Cancel();
            throw new TaskCanceledException();
        });

        var act = () => sut.GenerateAsync(Request(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    public static TheoryData<ImageGenerationRequest, string, string> InvalidRequests => new()
    {
        { Request() with { Prompt = "" }, "AI.InvalidRequest", "The prompt is empty" },
        { Request() with { Prompt = " \n" }, "AI.InvalidRequest", "The prompt is empty" },
        { Request() with { Prompt = new string('x', 32_001) }, "AI.InvalidRequest", "32000 characters" },
        { Request() with { Count = 0 }, "AI.InvalidRequest", "between 1 and 10, not 0" },
        { Request() with { Count = 11 }, "AI.InvalidRequest", "between 1 and 10, not 11" },
        { Request() with { AspectRatio = "wide" }, "AI.InvalidRequest", "width:height" },
        { Request() with { AspectRatio = "4:1" }, "AI.InvalidRequest", "between 1:3 and 3:1" },
        { Request() with { Resolution = (ImageResolution)9 }, "AI.InvalidRequest", "unknown" },
        { Request() with { References = Enumerable.Repeat(ImagePart.FromBytes("image/png", Png), 17).ToList() }, "AI.InvalidRequest", "at most 16 reference images, not 17" },
        { Request() with { References = [ImagePart.FromBytes("image/png", Png), ImagePart.FromBytes("image/gif", Png)] }, "AI.UnsupportedContent", "not 'image/gif' (reference image 2)" },
        { Request() with { References = [ImagePart.FromBytes("", Png)] }, "AI.UnsupportedContent", "not ''" },
        { Request() with { References = [null!] }, "AI.InvalidRequest", "Reference image 1 is missing" },
        { Request() with { References = [ImagePart.FromBytes("image/png", ReadOnlyMemory<byte>.Empty)] }, "AI.InvalidRequest", "Reference image 1 is empty" },
        { Request() with { References = [new ImagePart("image/png")] }, "AI.InvalidRequest", "neither bytes nor an absolute" },
        { Request() with { References = [ImagePart.FromUrl("image/png", new Uri("a.png", UriKind.Relative))] }, "AI.InvalidRequest", "neither bytes nor an absolute" },
        { Request() with { References = [ImagePart.FromUrl("image/png", new Uri("file:///etc/a.png"))] }, "AI.InvalidRequest", "neither bytes nor an absolute" },
    };

    [Theory]
    [MemberData(nameof(InvalidRequests), DisableDiscoveryEnumeration = true)]
    public async Task GenerateAsync_AnInvalidRequest_FailsWithoutACall(ImageGenerationRequest request, string code, string reason)
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer));

        var result = await sut.GenerateAsync(request, CancellationToken.None);

        result.Error.Code.Should().Be(code);
        result.Error.Message.Should().Contain(reason);
        calls.Should().BeEmpty();
    }

    [Fact]
    public async Task GenerateAsync_MoreImagesThanTheOptionsAllow_FailsWithoutACall()
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer), o => o.MaxImagesPerRequest = 2);

        var result = await sut.GenerateAsync(Request() with { Count = 3 }, CancellationToken.None);

        result.Error.Code.Should().Be("AI.InvalidRequest");
        result.Error.Message.Should().Contain("between 1 and 2, not 3");
        calls.Should().BeEmpty();
    }

    [Fact]
    public async Task GenerateAsync_AtTheLimits_IsSent()
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer));

        // 32,000 characters, each two UTF-16 units; 16 references; 10 images.
        var result = await sut.GenerateAsync(
            Request() with
            {
                Prompt = string.Concat(Enumerable.Repeat("🎨", 32_000)),
                Count = 10,
                References = Enumerable.Repeat(ImagePart.FromBytes("image/png", Png), 16).ToList(),
            },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        calls.Should().ContainSingle();
    }

    [Fact]
    public async Task GenerateAsync_TheLargestReference_IsSent_AndOneByteGroupMoreIsNot()
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer));

        // "data:image/png;base64," is 22 characters: 5,242,874 groups of three bytes fill the 20,971,520 characters but two.
        const int largest = (20_971_520 - 22) / 4 * 3;
        var sent = await sut.GenerateAsync(
            Request() with { References = [ImagePart.FromBytes("image/png", new byte[largest])] },
            CancellationToken.None);
        var refused = await sut.GenerateAsync(
            Request() with { References = [ImagePart.FromBytes("image/png", new byte[largest + 1])] },
            CancellationToken.None);

        sent.IsSuccess.Should().BeTrue();
        refused.Error.Code.Should().Be("AI.InvalidRequest");
        refused.Error.Message.Should().Contain("Reference image 1 is too large");
        var url = JsonDocument.Parse(calls.Should().ContainSingle().Subject.Body).RootElement
            .GetProperty("images")[0].GetProperty("image_url").GetString()!;
        url.Length.Should().BeInRange(20_971_516, 20_971_520);
    }

    [Fact]
    public async Task GenerateAsync_NullRequest_Throws()
    {
        var (sut, _) = Create(Answer(DocumentedAnswer));

        await ((Func<Task>)(() => sut.GenerateAsync(null!, CancellationToken.None))).Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task GenerateAsync_MisconfiguredOptions_FailWithoutACall()
    {
        var (sut, calls) = Create(Answer(DocumentedAnswer), o => o.DefaultModel = " ");

        var result = await sut.GenerateAsync(Request(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.ImageGenerationFailed");
        result.Error.Message.Should().Contain("misconfigured: DefaultModel is required").And.NotContain(ApiKey);
        calls.Should().BeEmpty();
    }

    [Fact]
    public async Task GenerateAsync_NothingOfTheRequestNorTheKey_IsLoggedOrRepeatedInAnError()
    {
        var logs = new RecordingLoggerProvider();
        var reference = Convert.ToBase64String(Png);
        var echo = JsonSerializer.Serialize(new
        {
            error = new
            {
                message = $"Invalid: '{Prompt}', 'data:image/png;base64,{reference}', key {ApiKey}",
                type = "invalid_request_error",
                code = Prompt,
                param = $"data:image/png;base64,{reference}",
            },
        });
        var answers = new Queue<HttpResponseMessage>(
        [
            Json(HttpStatusCode.OK, DocumentedAnswer),
            Json(HttpStatusCode.BadRequest, echo),
            Json(HttpStatusCode.Unauthorized, echo),
            Json(HttpStatusCode.OK, $$"""{"data":[{"b64_json":"{{reference}}"},{"b64_json":"{{reference}}!"}]}"""),
            Json(HttpStatusCode.OK, $$"""{"data": {{reference}} """),
        ]);
        foreach (var answer in answers)
        {
            answer.Headers.TryAddWithoutValidation("x-request-id", "req_123");
        }

        var (sut, _) = Create(answers.Dequeue, logs: logs);
        var request = Request() with { References = [ImagePart.FromBytes("image/png", Png)] };

        var errors = new List<string>();
        while (answers.Count > 0)
        {
            var result = await sut.GenerateAsync(request, CancellationToken.None);
            if (result.IsFailure)
            {
                errors.Add(result.Error.ToString());
            }
        }

        errors.Should().HaveCount(3);
        logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("req_123"), "the request id finds the rest at OpenAI");
        foreach (var text in errors.Concat(logs.Entries.Select(e => e.Message)))
        {
            text.Should().NotContain("lighthouse").And.NotContain(reference).And.NotContain("base64,").And.NotContain(ApiKey);
        }
    }

    private static ImageGenerationRequest Request() => new() { Prompt = Prompt };

    private static (OpenAIImageGenerator Sut, List<Call> Calls) Create(
        Func<HttpResponseMessage> answer,
        Action<OpenAIImageOptions>? configure = null,
        ILoggerProvider? logs = null)
    {
        var options = new OpenAIImageOptions { BaseUrl = BaseUrl, ApiKey = ApiKey };
        configure?.Invoke(options);
        // Not disposed: the loggers outlive this method.
        var factory = LoggerFactory.Create(b =>
        {
            b.SetMinimumLevel(LogLevel.Trace);
            if (logs is not null)
            {
                b.AddProvider(logs);
            }
        });
        var calls = new List<Call>();
        var handler = new MockHttpMessageHandler();
        handler.When(HttpMethod.Post, "*").Respond(request =>
        {
            calls.Add(new Call(
                request.RequestUri!.AbsoluteUri,
                request.Content!.Headers.ContentType!.MediaType!,
                request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)),
                request.Content.ReadAsStringAsync().GetAwaiter().GetResult()));
            return answer();
        });
        var client = new OpenAIImageHttpClient(handler.ToHttpClient(), Options.Create(options), factory.CreateLogger<OpenAIImageHttpClient>());
        return (new OpenAIImageGenerator(client, Options.Create(options), factory.CreateLogger<OpenAIImageGenerator>()), calls);
    }

    private static Func<HttpResponseMessage> Answer(string json) => () => Json(HttpStatusCode.OK, json);

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record Call(string Url, string ContentType, Dictionary<string, string> Headers, string Body);
}
