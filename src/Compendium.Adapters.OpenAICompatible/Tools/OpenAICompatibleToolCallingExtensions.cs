// -----------------------------------------------------------------------
// <copyright file="OpenAICompatibleToolCallingExtensions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Abstractions.AI.Agents.Models;

namespace Compendium.Adapters.OpenAICompatible.Tools;

/// <summary>
/// Attaches tools to a <see cref="CompletionRequest"/>. The calls come back in <see cref="CompletionResponse.ToolCalls"/>,
/// or on the final <see cref="CompletionChunk.ToolCalls"/> of a stream.
/// </summary>
public static class OpenAICompatibleToolCallingExtensions
{
    /// <summary>Key inside <see cref="CompletionRequest.AdditionalParameters"/> carrying the tool list.</summary>
    public const string ToolsKey = "openai-compatible.tools";

    /// <summary>Key inside <see cref="CompletionRequest.AdditionalParameters"/> carrying the tool_choice value.</summary>
    public const string ToolChoiceKey = "openai-compatible.tool_choice";

    /// <summary>Key inside <see cref="CompletionRequest.AdditionalParameters"/> carrying the parallel_tool_calls value.</summary>
    public const string ParallelToolCallsKey = "openai-compatible.parallel_tool_calls";

    /// <summary>
    /// Attaches a tool catalog to a completion request.
    /// </summary>
    /// <param name="request">The request to clone.</param>
    /// <param name="tools">The tools to expose; ignored when empty.</param>
    /// <param name="toolChoice">Optional choice strategy ("auto", "required", "any", "none", or a tool name).</param>
    public static CompletionRequest WithTools(
        this CompletionRequest request,
        IReadOnlyList<AgentTool> tools,
        string? toolChoice = null)
    {
        ArgumentNullException.ThrowIfNull(tools);
        var cloned = With(request, ToolsKey, tools);
        return string.IsNullOrEmpty(toolChoice) ? cloned : With(cloned, ToolChoiceKey, toolChoice);
    }

    /// <summary>
    /// Sets <c>parallel_tool_calls</c>: with <see langword="false"/>, the model calls one tool at most per turn. Without
    /// this call, the field is not sent and the provider's default applies.
    /// </summary>
    /// <param name="request">The request to clone.</param>
    /// <param name="allowed">Whether the model may call several tools in one turn.</param>
    public static CompletionRequest WithParallelToolCalls(this CompletionRequest request, bool allowed) =>
        With(request, ParallelToolCallsKey, allowed);

    private static CompletionRequest With(CompletionRequest request, string key, object value)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request with
        {
            AdditionalParameters = new Dictionary<string, object>(request.AdditionalParameters ?? new Dictionary<string, object>())
            {
                [key] = value
            }
        };
    }
}
