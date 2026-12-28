// -----------------------------------------------------------------------
// <copyright file="OpenAIImageRegistrationTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;
using Compendium.Adapters.OpenAI.DependencyInjection;
using Compendium.Adapters.OpenAI.Http;
using Compendium.Adapters.OpenAI.Tests.TestSupport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters.OpenAI.Tests.DependencyInjection;

public class OpenAIImageRegistrationTests
{
    [Fact]
    public void AddCompendiumOpenAIImages_WithConfigureAction_RegistersTheGeneratorAlone()
    {
        var services = Services();

        services.AddCompendiumOpenAIImages(o =>
        {
            o.ApiKey = "k";
            o.TimeoutSeconds = 30;
        });
        using var sp = services.BuildServiceProvider();

        sp.GetRequiredService<IImageGenerator>().Should().BeOfType<OpenAIImageGenerator>()
            .And.BeSameAs(sp.GetRequiredService<OpenAIImageGenerator>());
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(OpenAIImageHttpClient)).Timeout.Should().Be(TimeSpan.FromSeconds(30));
        sp.GetService<IAIProvider>().Should().BeNull("the images are registered on their own");
    }

    [Fact]
    public void AddCompendiumOpenAIImages_WithConfiguration_BindsItsOwnSection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["OpenAI:ApiKey"] = "chat-key",
                ["OpenAIImages:ApiKey"] = "image-key",
                ["OpenAIImages:BaseUrl"] = "https://openai.internal/v1",
                ["OpenAIImages:Organization"] = "org-1",
                ["OpenAIImages:Project"] = "proj-1",
                ["OpenAIImages:DefaultModel"] = "gpt-image-2.6-flare",
                ["OpenAIImages:DefaultResolution"] = "High",
                ["OpenAIImages:Quality"] = "low",
                ["OpenAIImages:OutputFormat"] = "webp",
                ["OpenAIImages:MaxImagesPerRequest"] = "4",
                ["OpenAIImages:TimeoutSeconds"] = "60",
            })
            .Build();
        var services = Services();

        services.AddCompendiumOpenAIImages(configuration);
        using var sp = services.BuildServiceProvider();

        sp.GetRequiredService<IOptions<OpenAIImageOptions>>().Value.Should().BeEquivalentTo(new OpenAIImageOptions
        {
            ApiKey = "image-key",
            BaseUrl = "https://openai.internal/v1",
            Organization = "org-1",
            Project = "proj-1",
            DefaultModel = "gpt-image-2.6-flare",
            DefaultResolution = ImageResolution.High,
            Quality = "low",
            OutputFormat = "webp",
            MaxImagesPerRequest = 4,
            TimeoutSeconds = 60,
        });
        sp.GetService<IImageGenerator>().Should().NotBeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothRegistrations_CoexistInOneContainer_EachWithItsKey(bool imagesFirst)
    {
        var services = Services();
        if (imagesFirst)
        {
            services.AddCompendiumOpenAIImages(o => o.ApiKey = "image-key");
        }

        services.AddCompendiumOpenAI(o => o.ApiKey = "chat-key");
        if (!imagesFirst)
        {
            services.AddCompendiumOpenAIImages(o => o.ApiKey = "image-key");
        }

        var handler = new CountingHandler(HttpStatusCode.BadRequest);
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => handler));
        await using var sp = services.BuildServiceProvider();

        await sp.GetRequiredService<IAIProvider>().CompleteAsync(TestFactories.SimpleCompletionRequest());
        await sp.GetRequiredService<IImageGenerator>().GenerateAsync(new ImageGenerationRequest { Prompt = "a mug" }, CancellationToken.None);

        handler.Requests.Should().Equal(
            ("https://api.openai.com/v1/chat/completions", "Bearer chat-key"),
            ("https://api.openai.com/v1/images/generations", "Bearer image-key"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddCompendiumOpenAIImages_NeverSendsAGenerationAgain_EvenWhenTheHostRetriesEveryClient(bool hostFirst)
    {
        var services = Services();
        var handler = new CountingHandler(HttpStatusCode.ServiceUnavailable);
        void AddHostDefaults() => services.ConfigureHttpClientDefaults(b => b.AddStandardResilienceHandler());
        if (hostFirst)
        {
            AddHostDefaults();
        }

        services.AddCompendiumOpenAIImages(o => o.ApiKey = "k");
        services.AddHttpClient<OpenAIImageHttpClient>().ConfigurePrimaryHttpMessageHandler(() => handler);
        if (!hostFirst)
        {
            AddHostDefaults();
        }

        await using var sp = services.BuildServiceProvider();

        var result = await sp.GetRequiredService<IImageGenerator>().GenerateAsync(
            new ImageGenerationRequest { Prompt = "a mug" },
            CancellationToken.None);

        result.Error.Code.Should().Be("AI.ImageGenerationFailed");
        handler.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task AddCompendiumOpenAIImages_FollowsNoRedirect()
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
                    while (!received.Contains("\"output_format\":\"png\"}", StringComparison.Ordinal))
                    {
                        received += Encoding.UTF8.GetString(buffer, 0, await stream.ReadAsync(buffer));
                    }

                    await stream.WriteAsync(Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 307 Temporary Redirect\r\nLocation: {origin}/elsewhere\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                }
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ObjectDisposedException or OperationCanceledException)
            {
                // The listener stopped.
            }
        });
        var services = Services();
        services.AddCompendiumOpenAIImages(o =>
        {
            o.ApiKey = "k";
            o.BaseUrl = origin;
            o.TimeoutSeconds = 10;
        });
        await using var sp = services.BuildServiceProvider();

        var result = await sp.GetRequiredService<IImageGenerator>().GenerateAsync(
            new ImageGenerationRequest { Prompt = "a mug" },
            CancellationToken.None);
        listener.Stop();
        await server;

        result.Error.Message.Should().Contain("307");
        connections.Should().Be(1);
    }

    [Fact]
    public void AddCompendiumOpenAIImages_WithOptionsThatCannotServe_FailsAtResolutionAndOnStart()
    {
        var services = Services();

        services.AddCompendiumOpenAIImages(o =>
        {
            o.ApiKey = "secret-key";
            o.Quality = "best";
        });
        using var sp = services.BuildServiceProvider();

        ((Action)(() => sp.GetRequiredService<IImageGenerator>())).Should().Throw<OptionsValidationException>()
            .Which.Message.Should().Contain("OpenAIImageOptions: Quality must be one of").And.NotContain("secret-key");
        // What a host runs before it starts.
        ((Action)(() => sp.GetRequiredService<IStartupValidator>().Validate())).Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public async Task AddCompendiumOpenAIImages_NeverLogsTheKeyNorTheRequest_EvenAtTrace()
    {
        const string key = "sk-registered-key-do-not-log";
        byte[] reference = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6, 7, 8];
        var logs = new RecordingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        services.AddCompendiumOpenAIImages(o => o.ApiKey = key);
        services.AddHttpClient<OpenAIImageHttpClient>().ConfigurePrimaryHttpMessageHandler(() => new CountingHandler(HttpStatusCode.OK));
        await using var sp = services.BuildServiceProvider();

        var result = await sp.GetRequiredService<IImageGenerator>().GenerateAsync(
            new ImageGenerationRequest { Prompt = "a secret mug", References = [ImagePart.FromBytes("image/png", reference)] },
            CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        logs.Entries.Should().Contain(e => e.Category.StartsWith("System.Net.Http.HttpClient", StringComparison.Ordinal), "the client's own logging ran");
        logs.Entries.Should().NotContain(e =>
            e.Message.Contains(key, StringComparison.Ordinal)
            || e.Message.Contains("secret mug", StringComparison.Ordinal)
            || e.Message.Contains("base64", StringComparison.Ordinal)
            || e.Message.Contains(Convert.ToBase64String(reference), StringComparison.Ordinal)
            || e.Message.Contains("AQID", StringComparison.Ordinal));
    }

    [Fact]
    public void AddCompendiumOpenAIImages_NullArguments_Throw()
    {
        var services = Services();

        ((Action)(() => services.AddCompendiumOpenAIImages((Action<OpenAIImageOptions>)null!))).Should().Throw<ArgumentNullException>();
        ((Action)(() => services.AddCompendiumOpenAIImages((IConfiguration)null!))).Should().Throw<ArgumentNullException>();
        ((Action)(() => ((IServiceCollection)null!).AddCompendiumOpenAIImages(_ => { }))).Should().Throw<ArgumentNullException>();
        ((Action)(() => ((IServiceCollection)null!).AddCompendiumOpenAIImages(new ConfigurationBuilder().Build()))).Should().Throw<ArgumentNullException>();
    }

    private static ServiceCollection Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        return services;
    }

    // Answers one image ("AQID"), from the documented shape, whatever the status.
    private sealed class CountingHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<(string Url, string? Authorization)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent("""{"data":[{"b64_json":"AQID"}],"output_format":"png"}""", Encoding.UTF8, "application/json"),
            });
        }
    }
}
