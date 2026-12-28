// -----------------------------------------------------------------------
// <copyright file="GeminiImageRegistrationTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Gemini.DependencyInjection;
using Compendium.Adapters.Gemini.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Compendium.Adapters.Gemini.Tests.Images.ImageTestSupport;

namespace Compendium.Adapters.Gemini.Tests.Images;

public class GeminiImageRegistrationTests
{
    [Fact]
    public void AddCompendiumGeminiImages_WithConfiguration_BindsTheGeminiImagesSection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GeminiImages:ApiKey"] = "k",
                ["GeminiImages:BaseUrl"] = "https://proxy.example",
                ["GeminiImages:ApiVersion"] = "v1",
                ["GeminiImages:DefaultModel"] = "gemini-3-pro-image",
                ["GeminiImages:DefaultResolution"] = "High",
                ["GeminiImages:MaxImagesPerRequest"] = "3",
                ["GeminiImages:TimeoutSeconds"] = "60",
            })
            .Build();

        using var sp = Services().AddCompendiumGeminiImages(configuration).BuildServiceProvider();

        sp.GetRequiredService<IOptions<GeminiImageOptions>>().Value.Should().BeEquivalentTo(new GeminiImageOptions
        {
            ApiKey = "k",
            BaseUrl = "https://proxy.example",
            ApiVersion = "v1",
            DefaultModel = "gemini-3-pro-image",
            DefaultResolution = ImageResolution.High,
            MaxImagesPerRequest = 3,
            TimeoutSeconds = 60,
        });
        sp.GetRequiredService<IImageGenerator>().Should().BeOfType<GeminiImageGenerator>();
    }

    [Fact]
    public void Defaults_AreTheDocumentedOnes()
    {
        new GeminiImageOptions().Should().BeEquivalentTo(new GeminiImageOptions
        {
            ApiKey = string.Empty,
            BaseUrl = "https://generativelanguage.googleapis.com",
            ApiVersion = "v1beta",
            DefaultModel = "gemini-nano-banana-3",
            DefaultResolution = ImageResolution.Standard,
            MaxImagesPerRequest = 10,
            TimeoutSeconds = 300,
        });
    }

    [Fact]
    public void AddCompendiumGeminiImages_Alone_RegistersNoAIProvider()
    {
        using var sp = Services().AddCompendiumGeminiImages(o => o.ApiKey = "k").BuildServiceProvider();

        sp.GetRequiredService<IImageGenerator>().Should().BeSameAs(sp.GetRequiredService<GeminiImageGenerator>());
        sp.GetService<IAIProvider>().Should().BeNull();
    }

    [Fact]
    public void AddCompendiumGeminiImages_WithTheAIProvider_BothResolve_WithTheirOwnOptions()
    {
        using var sp = Services()
            .AddCompendiumGemini(o => o.ApiKey = "chat")
            .AddCompendiumGeminiImages(o => o.ApiKey = "images")
            .BuildServiceProvider();

        sp.GetRequiredService<IAIProvider>().Should().BeOfType<GeminiAIProvider>();
        sp.GetRequiredService<IImageGenerator>().Should().BeOfType<GeminiImageGenerator>();
        sp.GetRequiredService<IOptions<GeminiOptions>>().Value.ApiKey.Should().Be("chat");
        sp.GetRequiredService<IOptions<GeminiImageOptions>>().Value.ApiKey.Should().Be("images");
    }

    public static TheoryData<string, Action<GeminiImageOptions>> Misconfigurations => new()
    {
        { "no key", o => o.ApiKey = " " },
        { "key on two lines", o => o.ApiKey = "secret-part\nother" },
        { "key outside ASCII", o => o.ApiKey = "secret-part-é" },
        { "relative base URL", o => o.BaseUrl = "generativelanguage.googleapis.com" },
        { "ftp base URL", o => o.BaseUrl = "ftp://generativelanguage.googleapis.com" },
        { "no version", o => o.ApiVersion = "" },
        { "no model", o => o.DefaultModel = "" },
        { "unknown resolution", o => o.DefaultResolution = (ImageResolution)9 },
        { "no image allowed", o => o.MaxImagesPerRequest = 0 },
        { "no timeout", o => o.TimeoutSeconds = 0 },
        { "timeout too long", o => o.TimeoutSeconds = int.MaxValue },
    };

    [Theory]
    [MemberData(nameof(Misconfigurations))]
    public void AddCompendiumGeminiImages_OptionsThatCannotServe_FailTheStart_WithoutTheKey(string why, Action<GeminiImageOptions> misconfigure)
    {
        using var sp = Services()
            .AddCompendiumGeminiImages(o =>
            {
                o.ApiKey = "k";
                misconfigure(o);
            })
            .BuildServiceProvider();

        // What a host runs before it starts.
        var start = () => sp.GetRequiredService<IStartupValidator>().Validate();

        start.Should().Throw<OptionsValidationException>(why)
            .Which.Message.Should().StartWith("GeminiImageOptions:").And.NotContain("secret-part");
        ((Action)(() => sp.GetRequiredService<IImageGenerator>())).Should().Throw<OptionsValidationException>(why);
    }

    [Fact]
    public async Task AddCompendiumGeminiImages_NeverRetries_EvenWhenTheApplicationGivesEveryClientAResilienceHandler()
    {
        var handler = new ImageApiHandler(_ => ImageApiHandler.Json(DocumentedAnswers.Error("service_unavailable"), HttpStatusCode.ServiceUnavailable));
        var services = Services();
        services.AddCompendiumGeminiImages(o => o.ApiKey = "k");
        services.ConfigureHttpClientDefaults(b => b.AddStandardResilienceHandler());
        services.AddHttpClient<GeminiImageHttpClient>().ConfigurePrimaryHttpMessageHandler(() => handler);
        await using var sp = services.BuildServiceProvider();

        var result = await sp.GetRequiredService<IImageGenerator>().GenerateAsync(Request(), CancellationToken.None);

        result.Error.Code.Should().Be("AI.ImageGenerationFailed");
        handler.Calls.Should().Be(1);
    }

    [Fact]
    public async Task AddCompendiumGeminiImages_FollowsNoRedirect()
    {
        // A real listener: the redirect is followed, or not, by the primary handler of the registration.
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var origin = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        var connections = 0;
        var server = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    connections++;
                    var stream = client.GetStream();
                    var received = string.Empty;
                    var buffer = new byte[8192];
                    while (!received.Contains("\"store\":false}", StringComparison.Ordinal))
                    {
                        received += System.Text.Encoding.UTF8.GetString(buffer, 0, await stream.ReadAsync(buffer));
                    }

                    await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 307 Temporary Redirect\r\nLocation: {origin}/elsewhere\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                }
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ObjectDisposedException or OperationCanceledException)
            {
                // The listener stopped.
            }
        });
        await using var sp = Services()
            .AddCompendiumGeminiImages(o =>
            {
                o.ApiKey = "k";
                o.BaseUrl = origin;
                o.TimeoutSeconds = 10;
            })
            .BuildServiceProvider();

        var result = await sp.GetRequiredService<IImageGenerator>().GenerateAsync(Request(), CancellationToken.None);
        listener.Stop();
        await server;

        result.Error.Message.Should().Contain("307");
        connections.Should().Be(1);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(503)]
    public async Task Logs_AtEveryLevel_CarryNeitherTheKeyNorTheContent(int status)
    {
        const string prompt = "a prompt that stays out of the logs";
        var reference = Enumerable.Range(0, 60).Select(i => (byte)(i * 3)).ToArray();
        var logs = new RecordingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        services.AddCompendiumGeminiImages(o => o.ApiKey = ApiKey);
        services.AddHttpClient<GeminiImageHttpClient>().ConfigurePrimaryHttpMessageHandler(() => new ImageApiHandler(call =>
            status == 200 && call != 2
                ? ImageApiHandler.Json(DocumentedAnswers.Completed())
                : ImageApiHandler.Json(DocumentedAnswers.Error("invalid_request", $"{prompt} {ApiKey}"), (HttpStatusCode)Math.Max(status, 400))));
        await using var sp = services.BuildServiceProvider();

        var result = await sp.GetRequiredService<IImageGenerator>().GenerateAsync(
            Request(prompt) with
            {
                Count = 2,
                References = [ImagePart.FromBytes("image/png", reference), ImagePart.FromUrl("image/png", new Uri("https://a.example/signed?token=abc"))],
            },
            CancellationToken.None);

        string[] secrets =
        [
            ApiKey,
            prompt,
            Convert.ToBase64String(reference)[..24],
            Convert.ToBase64String(DocumentedAnswers.Png),
            "Here is your image",
            "signed?token",
        ];
        logs.Entries.Should().Contain(e => e.Category.StartsWith("System.Net.Http.HttpClient", StringComparison.Ordinal), "the client's own logging ran");
        logs.Entries.Should().Contain(e => e.Message.Contains("x-goog-api-key: *", StringComparison.Ordinal), "headers are logged at Trace, redacted");
        logs.Entries.Should().NotContain(e => secrets.Any(s => e.Message.Contains(s, StringComparison.Ordinal)));
        if (result.IsFailure)
        {
            secrets.Should().NotContain(s => result.Error.Message.Contains(s, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void AddCompendiumGeminiImages_NullArguments_Throw()
    {
        var services = Services();

        ((Action)(() => services.AddCompendiumGeminiImages((Action<GeminiImageOptions>)null!))).Should().Throw<ArgumentNullException>();
        ((Action)(() => services.AddCompendiumGeminiImages((IConfiguration)null!))).Should().Throw<ArgumentNullException>();
        ((Action)(() => ((IServiceCollection)null!).AddCompendiumGeminiImages(_ => { }))).Should().Throw<ArgumentNullException>();
        ((Action)(() => ((IServiceCollection)null!).AddCompendiumGeminiImages(new ConfigurationBuilder().Build()))).Should().Throw<ArgumentNullException>();
    }

    private static ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        return services;
    }
}
