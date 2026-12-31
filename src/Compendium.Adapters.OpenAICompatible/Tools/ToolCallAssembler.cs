// -----------------------------------------------------------------------
// <copyright file="ToolCallAssembler.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using Compendium.Adapters.OpenAICompatible.Http;

namespace Compendium.Adapters.OpenAICompatible.Tools;

/// <summary>
/// Puts together the tool calls of one answer from its <c>tool_calls</c>, whole or in pieces over a stream's deltas.
/// </summary>
/// <remarks>
/// The pieces of one call share an <c>index</c>; a piece with no <c>index</c> continues the last call. A piece that carries
/// an id other than its call's starts a new call: some providers send every call whole under the index 0. An empty id, or
/// the text <c>"null"</c>, counts as none. The name is taken once, never joined.
/// </remarks>
internal sealed class ToolCallAssembler
{
    private readonly List<Call> _calls = new();
    private readonly Dictionary<int, Call> _byIndex = new();

    /// <summary>
    /// Adds the <c>tool_calls</c> of a delta, or of a message, where each is a call of its own
    /// (<paramref name="whole"/>); one without any adds nothing.
    /// </summary>
    public void Add(JsonElement? message, bool whole = false)
    {
        if (message is not { } from)
        {
            return;
        }

        foreach (var piece in FieldPath.Read(from, "tool_calls[]"))
        {
            var index = UsagePaths.Count(piece, "index");
            var id = UsagePaths.Text(piece, "id") is { } sent && sent != "null" ? sent : null;
            var call = whole ? null : index is { } known ? _byIndex.GetValueOrDefault(known) : _calls.LastOrDefault();
            if (call is null || (id is not null && call.Id is not null && id != call.Id))
            {
                call = new Call();
                _calls.Add(call);
                if (index is { } place)
                {
                    _byIndex[place] = call;
                }
            }

            call.Id ??= id;
            call.Name ??= UsagePaths.Text(piece, "function.name");
            if (FieldPath.One(piece, "function.arguments") is { } arguments && arguments.ValueKind != JsonValueKind.Null)
            {
                // A string by the format, piece by piece; an object from the servers that parse it.
                call.Arguments.Append(arguments.ValueKind == JsonValueKind.String ? arguments.GetString() : arguments.GetRawText());
            }
        }
    }

    /// <summary>
    /// The calls put together, or <see langword="null"/> when there is none. A call whose arguments never came gets
    /// <c>{}</c>; one that never got an id gets one drawn from the answer's id and its place, so that its result can
    /// answer it.
    /// </summary>
    public IReadOnlyList<ToolCall>? Build(string? answerId) => _calls.Count == 0
        ? null
        : _calls.Select((c, place) => new ToolCall
        {
            Id = c.Id ?? IdFor(answerId, place),
            Name = c.Name ?? string.Empty,
            ArgumentsJson = c.Arguments.Length == 0 ? "{}" : c.Arguments.ToString(),
        }).ToList();

    // Nine letters and digits, which every known format takes.
    private static string IdFor(string? answerId, int place)
    {
        var answer = string.IsNullOrEmpty(answerId) ? Guid.NewGuid().ToString("N") : answerId;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{answer}\n{place}")))[..9];
    }

    private sealed class Call
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public StringBuilder Arguments { get; } = new();
    }
}
