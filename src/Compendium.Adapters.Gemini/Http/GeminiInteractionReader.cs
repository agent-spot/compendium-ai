// -----------------------------------------------------------------------
// <copyright file="GeminiInteractionReader.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Adapters.Gemini.Http.Models;

namespace Compendium.Adapters.Gemini.Http;

/// <summary>
/// Reads an answer of the Interactions API. It goes through the JSON rather than through a typed model, so that a step or a
/// field of an unknown shape never loses an image already billed.
/// </summary>
internal static class GeminiInteractionReader
{
    private const int MaxCodeLength = 64;

    // https://aistudio.google.com/docs/api-errors#generation-blocked-codes, plus "jailbreak" from
    // https://aistudio.google.com/docs/safety-settings#when-content-is-blocked.
    private static readonly HashSet<string> BlockedCodes = new(StringComparer.Ordinal)
    {
        "safety", "recitation", "language", "prohibited_content", "spii", "blocklist", "jailbreak", "content_blocked",
        "image_safety", "image_prohibited_content", "image_recitation", "image_other",
    };

    /// <summary>
    /// The images of the <c>model_output</c> steps, with the usage. The images of a <c>thought</c> step are drafts: they are
    /// never returned.
    /// </summary>
    public static Result<GeminiImageInteraction> Read(JsonElement interaction)
    {
        var status = Code(Text(interaction, "status"));
        if (status is "failed" or "cancelled")
        {
            return Result.Failure<GeminiImageInteraction>(NoImage(interaction, status));
        }

        var images = new List<GeneratedImage>();
        var unreadable = false;
        foreach (var step in Items(interaction, "steps"))
        {
            if (Text(step, "type") != "model_output")
            {
                continue;
            }

            foreach (var content in Items(step, "content"))
            {
                if (Text(content, "type") != "image")
                {
                    continue;
                }

                if (Image(content) is { } image)
                {
                    images.Add(image);
                }
                else
                {
                    unreadable = true;
                }
            }
        }

        if (images.Count > 0)
        {
            return Result.Success(new GeminiImageInteraction(images, Usage(interaction, images.Count), Text(interaction, "model")));
        }

        return Result.Failure<GeminiImageInteraction>(unreadable
            ? AIErrors.ImageGenerationFailed("Google answered with an unreadable image")
            : NoImage(interaction, status));
    }

    /// <summary>
    /// The error of a refused generation (<c>AI.ContentFiltered</c>), or <c>null</c> when <paramref name="code"/> is not one.
    /// </summary>
    public static Error? Blocked(string? code) =>
        code is not null && BlockedCodes.Contains(code)
            ? AIErrors.ContentFiltered($"Google refused the content ({code}).")
            : null;

    /// <summary>
    /// The code of an <c>error</c> object: its <c>code</c>, or its <c>status</c> when the code is Google's older numeric
    /// one. Its message is never read: it may quote the request.
    /// </summary>
    public static string? ErrorCode(JsonElement error) => Code(Text(error, "code")) ?? Code(Text(error, "status"));

    /// <summary>The items of an array property; none when it is missing or not an array.</summary>
    public static IEnumerable<JsonElement> Items(JsonElement parent, string name) =>
        Property(parent, name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    /// <summary>A string property; <c>null</c> when it is missing, blank or not a string.</summary>
    public static string? Text(JsonElement parent, string name) =>
        Property(parent, name) is { ValueKind: JsonValueKind.String } value && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text
            : null;

    /// <summary>A property; <c>null</c> when it is missing.</summary>
    public static JsonElement? Property(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) ? value : null;

    private static Error NoImage(JsonElement interaction, string? status)
    {
        var code = Items(interaction, "errors").Select(ErrorCode).FirstOrDefault(c => c is not null);
        return Blocked(code)
            ?? AIErrors.ImageGenerationFailed($"Google answered without an image ({code ?? status ?? "no status"})");
    }

    // A code goes into errors and logs: only an identifier does, never free text. A URI is reduced to its last segment.
    private static string? Code(string? value)
    {
        var code = value?[(value.LastIndexOf('/') + 1)..].ToLowerInvariant();
        return code is { Length: > 0 and <= MaxCodeLength } && code.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')
            ? code
            : null;
    }

    private static GeneratedImage? Image(JsonElement content)
    {
        if (Property(content, "data") is not { ValueKind: JsonValueKind.String } data
            || !data.TryGetBytesFromBase64(out var bytes)
            || bytes.Length == 0)
        {
            return null;
        }

        return (Text(content, "mime_type") ?? Sniff(bytes)) is { } mediaType ? new GeneratedImage(bytes, mediaType) : null;
    }

    // The media type is optional in Google's schema. Without it, the two formats the API makes are told by their signature.
    private static string? Sniff(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith<byte>([0x89, (byte)'P', (byte)'N', (byte)'G']) ? "image/png"
        : bytes.StartsWith<byte>([0xFF, 0xD8, 0xFF]) ? "image/jpeg"
        : null;

    private static ImageGenerationUsage Usage(JsonElement interaction, int images)
    {
        var usage = Property(interaction, "usage") ?? default;
        var input = Count(usage, "total_input_tokens");
        return new ImageGenerationUsage
        {
            Images = images,
            InputTokens = input,
            InputImageTokens = ImageTokens(usage, "input_tokens_by_modality"),
            CachedInputTokens = Count(usage, "total_cached_tokens"),
            OutputTokens = OutputTokens(usage, input),
            OutputImageTokens = ImageTokens(usage, "output_tokens_by_modality"),
        };
    }

    // Google counts the reasoning apart from the output and bills both. When it does not give the reasoning, the total
    // tells; without the total either, the count is unknown rather than too low.
    private static int? OutputTokens(JsonElement usage, int? input)
    {
        if (Count(usage, "total_output_tokens") is not { } output)
        {
            return null;
        }

        return Count(usage, "total_thought_tokens") is { } thought
            ? output + thought
            : Count(usage, "total_tokens") - input - (Count(usage, "total_tool_use_tokens") ?? 0);
    }

    private static int? ImageTokens(JsonElement usage, string name)
    {
        var counts = Items(usage, name)
            .Where(m => string.Equals(Text(m, "modality"), "image", StringComparison.OrdinalIgnoreCase))
            .Select(m => Count(m, "tokens"))
            .ToList();
        return counts.Count == 0 || counts.Contains(null) ? null : counts.Sum();
    }

    private static int? Count(JsonElement parent, string name) =>
        Property(parent, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var count) ? count : null;
}
