// -----------------------------------------------------------------------
// <copyright file="RealHandlerTests.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics;
using Compendium.Adapters.OpenAICompatible.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace Compendium.Adapters.OpenAICompatible.Tests.Http;

/// <summary>
/// What a recorded answer cannot show: the registered client, with its real handler, before a provider that redirects or
/// falls silent.
/// </summary>
public class RealHandlerTests
{
    private const string Key = "sk-local-key";
    private const string Completion = """{"choices":[{"finish_reason":"stop","message":{"content":"Hi"}}],"data":[{"id":"m-1"}]}""";

    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(15);

    public static TheoryData<string> Calls => new() { "completion", "stream", "list" };

    private static ServiceProvider Services(LocalProvider provider, int timeoutSeconds = 30)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCompendiumOpenAICompatible(o =>
        {
            o.BaseUrl = provider.BaseUrl;
            o.ApiKey = Key;
            o.AuthHeader = "api-key";
            o.AuthScheme = string.Empty;
            o.Headers["X-Account"] = "account-1";
            o.TimeoutSeconds = timeoutSeconds;
        });
        return services.BuildServiceProvider();
    }

    private static async Task<Error?> ErrorOf(IAIProvider provider, string call, CancellationToken cancellationToken = default) => call switch
    {
        "completion" => ErrorIn(await provider.CompleteAsync(RecordedProvider.Request(), cancellationToken)),
        "stream" => (await RecordedProvider.Read(provider.StreamCompleteAsync(RecordedProvider.Request(), cancellationToken)))
            .Select(ErrorIn).FirstOrDefault(e => e is not null),
        _ => ErrorIn(await provider.ListModelsAsync(cancellationToken)),
    };

    private static Error? ErrorIn<T>(Result<T> result) => result.IsFailure ? result.Error : null;

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task ARedirect_IsAFailure_AndTakesNothingToTheAddressItNames(string call)
    {
        await using var other = LocalProvider.Answers(
            $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Completion.Length}\r\nConnection: close\r\n\r\n{Completion}");
        await using var provider = LocalProvider.Answers(
            $"HTTP/1.1 307 Temporary Redirect\r\nLocation: {other.BaseUrl}/elsewhere\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await using var services = Services(provider);

        var error = await ErrorOf(services.GetRequiredService<IAIProvider>(), call).WaitAsync(TooLong);

        other.Requests.Should().BeEmpty();
        provider.Requests.Should().ContainSingle().Which.Should().Contain($"api-key: {Key}");
        error!.Code.Should().Be("AI.ProviderError");
        error.Message.Should().Contain("307");
    }

    [Theory]
    [InlineData("completion", "HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\n{")]
    [InlineData("list", "HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\n{")]
    [InlineData("stream", "HTTP/1.1 500 Internal Server Error\r\nContent-Length: 100\r\n\r\n{")]
    [InlineData("completion", "")]
    [InlineData("list", "")]
    [InlineData("stream", "")]
    public async Task AProviderThatFallsSilent_IsATimeout_EvenInTheMiddleOfItsAnswer(string call, string beginning)
    {
        await using var provider = LocalProvider.FallsSilentAfter(beginning);
        await using var services = Services(provider, timeoutSeconds: 1);

        var error = await ErrorOf(services.GetRequiredService<IAIProvider>(), call).WaitAsync(TooLong);

        error!.Code.Should().Be("AI.Timeout");
    }

    [Fact]
    public async Task AStreamThatHasBegun_MayLastLongerThanTheTimeout()
    {
        await using var provider = new LocalProvider(async (write, stop) =>
        {
            await write("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n");
            await write("data: {\"choices\":[{\"delta\":{\"content\":\"Hi\"}}]}\n\n");
            await Task.Delay(TimeSpan.FromSeconds(2), stop);
            await write("data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n");
        });
        await using var services = Services(provider, timeoutSeconds: 1);
        var watch = Stopwatch.StartNew();

        var chunks = await RecordedProvider.Read(
            services.GetRequiredService<IAIProvider>().StreamCompleteAsync(RecordedProvider.Request())).WaitAsync(TooLong);

        watch.Elapsed.Should().BeGreaterThan(TimeSpan.FromSeconds(1.5));
        chunks.Should().OnlyContain(c => c.IsSuccess);
        chunks[^1].Value.IsFinal.Should().BeTrue();
    }

    [Theory]
    [InlineData("completion")]
    [InlineData("list")]
    public async Task TheCallersOwnCancellation_IsNotATimeout(string call)
    {
        await using var provider = LocalProvider.FallsSilentAfter("HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\n{");
        await using var services = Services(provider);
        using var caller = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var calling = () => ErrorOf(services.GetRequiredService<IAIProvider>(), call, caller.Token).WaitAsync(TooLong);

        await calling.Should().ThrowAsync<OperationCanceledException>();
    }
}
