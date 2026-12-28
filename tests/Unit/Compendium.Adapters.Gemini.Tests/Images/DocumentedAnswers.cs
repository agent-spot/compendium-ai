// -----------------------------------------------------------------------
// <copyright file="DocumentedAnswers.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.Gemini.Tests.Images;

/// <summary>
/// Answers of the Interactions API, WRITTEN BY HAND from the shapes Google documents. None was recorded from a real call.
/// </summary>
/// <remarks>
/// Shapes: https://aistudio.google.com/api-reference/interactions-api/create-interaction (interaction, steps, usage),
/// https://aistudio.google.com/docs/image-generation (image and thought steps) and
/// https://aistudio.google.com/docs/api-errors (errors).
/// </remarks>
internal static class DocumentedAnswers
{
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 4, 5, 6];
    public static readonly byte[] Draft = [0x89, 0x50, 0x4E, 0x47, 9, 9, 9];

    public const string Usage = """
        {
          "input_tokens_by_modality": [ { "modality": "text", "tokens": 10 }, { "modality": "image", "tokens": 258 } ],
          "output_tokens_by_modality": [ { "modality": "image", "tokens": 1120 } ],
          "total_cached_tokens": 5,
          "total_input_tokens": 268,
          "total_output_tokens": 1130,
          "total_thought_tokens": 200,
          "total_tokens": 1598,
          "total_tool_use_tokens": 0
        }
        """;

    /// <summary>A completed interaction: a thought with a draft image, then the text and the image of the answer.</summary>
    public static string Completed(string? usage = Usage, string mimeType = "image/png") => Interaction(
        $$"""
        {
          "type": "thought",
          "signature": "thought_sig_abcd1234",
          "summary": [
            { "type": "text", "text": "Testing the composition." },
            { "type": "image", "mime_type": "image/png", "data": "{{Convert.ToBase64String(Draft)}}" }
          ]
        },
        {
          "type": "model_output",
          "content": [
            { "type": "text", "text": "Here is your image." },
            { "type": "image", "mime_type": "{{mimeType}}", "data": "{{Convert.ToBase64String(Png)}}" }
          ]
        }
        """,
        usage: usage);

    public static string Interaction(string steps, string status = "completed", string? usage = Usage, string extra = "") => $$"""
        {
          "created": "2026-05-26T12:25:15Z",
          "id": "v1_documented",
          "model": "gemini-nano-banana-3",
          "object": "interaction",
          "status": "{{status}}",
          "steps": [ {{steps}} ],
          {{extra}}
          "usage": {{usage ?? "null"}},
          "updated": "2026-05-26T12:25:15Z"
        }
        """;

    public static string Error(string code, string message = "A message that quotes the request.") =>
        $$"""{ "error": { "code": "{{code}}", "message": "{{message}}" } }""";
}
