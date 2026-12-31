// -----------------------------------------------------------------------
// <copyright file="LocalProvider.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net.Sockets;
using System.Text;

namespace Compendium.Adapters.OpenAICompatible.Tests.TestSupport;

/// <summary>
/// A provider that listens on this machine, for what only the real HTTP handler shows. It writes its answer as it is
/// given, status line included, and keeps what it was sent.
/// </summary>
internal sealed class LocalProvider : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Func<Func<string, Task>, CancellationToken, Task> _answer;
    private readonly Task _listening;

    /// <param name="answer">Writes the answer; the connection closes when it returns.</param>
    public LocalProvider(Func<Func<string, Task>, CancellationToken, Task> answer)
    {
        _answer = answer;
        _listener.Start();
        _listening = ListenAsync();
    }

    public ConcurrentQueue<string> Requests { get; } = new();

    public string BaseUrl => $"http://{_listener.LocalEndpoint}/v1";

    public static LocalProvider Answers(string answer) => new((write, _) => write(answer));

    /// <summary>One that writes the beginning of an answer, then nothing, and does not hang up.</summary>
    public static LocalProvider FallsSilentAfter(string beginning) => new(async (write, stop) =>
    {
        await write(beginning);
        await Task.Delay(Timeout.Infinite, stop);
    });

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _listening;
        _stop.Dispose();
    }

    private async Task ListenAsync()
    {
        var answers = new List<Task>();
        try
        {
            while (true)
            {
                answers.Add(AnswerAsync(await _listener.AcceptTcpClientAsync(_stop.Token)));
            }
        }
        catch (OperationCanceledException)
        {
            await Task.WhenAll(answers);
        }
    }

    private async Task AnswerAsync(TcpClient connection)
    {
        using var closed = connection;
        try
        {
            var stream = connection.GetStream();
            Requests.Enqueue(await ReadAsync(stream));
            await _answer(async text => await stream.WriteAsync(Encoding.UTF8.GetBytes(text), _stop.Token), _stop.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            // The other side hung up, or the test is over.
        }
    }

    private async Task<string> ReadAsync(NetworkStream stream)
    {
        var text = string.Empty;
        var buffer = new byte[8_192];
        int count;
        while (!IsWhole(text) && (count = await stream.ReadAsync(buffer, _stop.Token)) > 0)
        {
            text += Encoding.UTF8.GetString(buffer, 0, count);
        }

        return text;
    }

    private static bool IsWhole(string request)
    {
        var end = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (end < 0)
        {
            return false;
        }

        const string Length = "Content-Length: ";
        var length = request[..end].Split("\r\n").FirstOrDefault(l => l.StartsWith(Length, StringComparison.OrdinalIgnoreCase));
        return length is null || request.Length - end - 4 >= int.Parse(length[Length.Length..]);
    }
}
