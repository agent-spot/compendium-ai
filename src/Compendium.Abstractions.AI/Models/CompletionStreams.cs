// -----------------------------------------------------------------------
// <copyright file="CompletionStreams.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

namespace Compendium.Abstractions.AI.Models;

/// <summary>
/// Helpers for the adapters that read a Chat Completions stream.
/// </summary>
public static class CompletionStreams
{
    /// <summary>
    /// The mapped chunks of a stream whose usage comes after its end: with <c>stream_options.include_usage</c>, the
    /// token counts are on one more chunk, after the one that carries the finish reason. The final chunk is held until
    /// that one is read and goes out with its usage; it goes out without when the stream ends, fails or throws before:
    /// the answer is whole by then. Nothing comes after it, nor after a failure. The caller's own cancellation is thrown.
    /// </summary>
    /// <param name="source">The provider's chunks.</param>
    /// <param name="map">Maps a chunk and its index in the stream; a failure ends the stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <typeparam name="T">The provider's chunk.</typeparam>
    public static async IAsyncEnumerable<Result<CompletionChunk>> EndWithUsageAsync<T>(
        IAsyncEnumerable<Result<T>> source,
        Func<T, int, Result<CompletionChunk>> map,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(map);
        var index = 0;
        CompletionChunk? final = null;
        await using var chunks = source.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            try
            {
                if (!await chunks.MoveNextAsync().ConfigureAwait(false))
                {
                    break;
                }
            }
            catch (Exception) when (final is not null && !cancellationToken.IsCancellationRequested)
            {
                // A provider that fell silent or hung up instead of sending its usage.
                break;
            }

            var chunk = chunks.Current;
            var mapped = chunk.IsFailure ? Result.Failure<CompletionChunk>(chunk.Error) : map(chunk.Value, index++);
            if (final is not null)
            {
                // The answer is whole: only its usage is still expected.
                if (mapped.IsSuccess && mapped.Value.Usage is null)
                {
                    continue;
                }

                final = mapped.IsSuccess ? final with { Usage = mapped.Value.Usage } : final;
                break;
            }

            if (mapped.IsSuccess && mapped.Value is { IsFinal: true, Usage: null })
            {
                final = mapped.Value;
                continue;
            }

            yield return mapped;
            if (mapped.IsFailure || mapped.Value.IsFinal)
            {
                yield break;
            }
        }

        if (final is not null)
        {
            yield return Result.Success(final);
        }
    }
}
