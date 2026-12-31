// -----------------------------------------------------------------------
// <copyright file="ServiceCollectionExtensionsTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.OpenAI.DependencyInjection;
using Compendium.Adapters.OpenAICompatible.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters.OpenAICompatible.Tests.DependencyInjection;

public class ServiceCollectionExtensionsTests
{
    private static ServiceProvider Services(RecordedProvider recorded, Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.ConfigureHttpClientDefaults(http => http.ConfigurePrimaryHttpMessageHandler(() => recorded));
        register(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task AFlatMapOfSettings_DescribesAProviderWhole()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenAICompatible:ProviderId"] = "example",
            ["OpenAICompatible:BaseUrl"] = RecordedProvider.BaseUrl,
            ["OpenAICompatible:ApiKey"] = RecordedProvider.ApiKey,
            ["OpenAICompatible:Names:MaxTokens"] = "max_completion_tokens",
            ["OpenAICompatible:BodyJson"] = """{"store":false}""",
            ["OpenAICompatible:Usage:CacheRead"] = "usage.cached",
            ["OpenAICompatible:Usage:CacheCounting"] = "Apart",
            ["OpenAICompatible:Errors:403"] = "InvalidApiKey",
            ["OpenAICompatible:Models:0:Id"] = "model-1",
            ["OpenAICompatible:Models:0:Accepted:0"] = "max_completion_tokens",
            ["OpenAICompatible:Models:0:Complete"] = "true",
        }).Build();
        var recorded = new RecordedProvider()
            .Answers("""{"choices":[{"finish_reason":"stop","message":{"content":"Hi"}}],"usage":{"prompt_tokens":1,"completion_tokens":1,"cached":7}}""")
            .Answers("{}", HttpStatusCode.Forbidden);
        await using var services = Services(recorded, s => s.AddCompendiumOpenAICompatible(configuration));
        var sut = services.GetRequiredService<IAIProvider>();

        var result = await sut.CompleteAsync(RecordedProvider.Request() with { MaxTokens = 50 });
        var refused = await sut.CompleteAsync(RecordedProvider.Request());

        sut.ProviderId.Should().Be("example");
        recorded.Bodies[0].Should().Be(
            """{"model":"model-1","messages":[{"role":"user","content":"Hello"}],"max_completion_tokens":50,"stream":false,"store":false}""");
        result.Value.Usage.CacheReadTokens.Should().Be(7);
        result.Value.Usage.CacheCounting.Should().Be(CacheCounting.Apart);
        refused.Error.Code.Should().Be("AI.InvalidApiKey");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSameRequest_IsTheSameBytes_AsTheOpenAIAdapters(bool stream)
    {
        var request = new CompletionRequest
        {
            Model = "gpt-4o-mini",
            SystemPrompt = "Be brief.",
            Messages = [Message.User("Hé <b>"), Message.Assistant("Yes?"), Message.User("Go")],
            Temperature = 0.2f,
            MaxTokens = 300,
            TopP = 0.8f,
            FrequencyPenalty = 0.1f,
            PresencePenalty = 0.3f,
            StopSequences = ["</end>"],
            UserId = "u-1",
        };

        async Task<string> BodyOf(Action<IServiceCollection> register)
        {
            var recorded = new RecordedProvider().Answers("{}", HttpStatusCode.BadRequest);
            await using var services = Services(recorded, register);
            var sut = services.GetRequiredService<IAIProvider>();
            if (stream)
            {
                await RecordedProvider.Read(sut.StreamCompleteAsync(request));
            }
            else
            {
                await sut.CompleteAsync(request);
            }

            return recorded.Bodies.Single();
        }

        var own = await BodyOf(s => s.AddCompendiumOpenAICompatible(o => o.BaseUrl = RecordedProvider.BaseUrl));
        var openAI = await BodyOf(s => s.AddCompendiumOpenAI(o =>
        {
            o.BaseUrl = RecordedProvider.BaseUrl;
            o.ApiKey = RecordedProvider.ApiKey;
        }));

        own.Should().Be(openAI);
    }

    [Fact]
    public async Task ACompletionThatFails_IsNotSentAgain()
    {
        var recorded = new RecordedProvider().Answers("{}", HttpStatusCode.ServiceUnavailable);
        await using var services = Services(recorded, s => s.AddCompendiumOpenAICompatible(o => o.BaseUrl = RecordedProvider.BaseUrl));

        var result = await services.GetRequiredService<IAIProvider>().CompleteAsync(RecordedProvider.Request());

        result.IsFailure.Should().BeTrue();
        recorded.Requests.Should().ContainSingle();
    }

    [Fact]
    public void OptionsThatCannotWork_AreRefused()
    {
        using var services = Services(new RecordedProvider(), s => s.AddCompendiumOpenAICompatible(_ => { }));

        services.Invoking(s => s.GetRequiredService<IAIProvider>()).Should().Throw<OptionsValidationException>();
    }
}
