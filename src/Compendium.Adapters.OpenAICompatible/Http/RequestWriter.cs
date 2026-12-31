// -----------------------------------------------------------------------
// <copyright file="RequestWriter.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using Compendium.Abstractions.AI.Agents.Models;
using Compendium.Adapters.OpenAICompatible.Configuration;
using Compendium.Adapters.OpenAICompatible.Tools;
using Compendium.Adapters.ZAi.Glm;

namespace Compendium.Adapters.OpenAICompatible.Http;

/// <summary>
/// Writes a <see cref="CompletionRequest"/> as the body the provider takes, or refuses it before any call.
/// </summary>
internal sealed class RequestWriter
{
    private readonly OpenAICompatibleOptions _options;
    private readonly ILogger _logger;
    private readonly JsonObject? _constants;

    public RequestWriter(OpenAICompatibleOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
        _constants = string.IsNullOrWhiteSpace(options.BodyJson) ? null : JsonNode.Parse(options.BodyJson) as JsonObject;
    }

    /// <summary>The model's rules: its own, else those of the entry without an id, else none.</summary>
    public ModelRules RulesFor(string model) =>
        _options.Models.Find(m => string.Equals(m.Id, model, StringComparison.Ordinal))
        ?? _options.Models.Find(m => string.IsNullOrEmpty(m.Id))
        ?? new ModelRules();

    /// <summary>The GLM model <paramref name="model"/> names, when the options ask for that dialect.</summary>
    public GlmModel? GlmFor(string model) =>
        string.Equals(_options.Dialect, OpenAICompatibleOptions.GlmDialectName, StringComparison.OrdinalIgnoreCase)
            ? GlmDialect.Recognise(model)
            : null;

    public bool TakesJsonSchema(string model)
    {
        var rules = RulesFor(model);
        return rules.JsonSchema ?? (_options.JsonSchema && FactsOf(rules).Accepts("response_format") != false);
    }

    public Result<JsonObject> Conversation(CompletionRequest request, string model, bool stream)
    {
        var text = ContentParts.TextOnly(request, _options.ProviderId);
        if (text.IsFailure)
        {
            return Result.Failure<JsonObject>(text.Error);
        }

        var tools = ToolsOf(request);
        var rules = RulesFor(model);
        if (tools.Count > 0 && rules.Tools == false)
        {
            return Result.Failure<JsonObject>(AIErrors.InvalidRequest(
                $"The model '{model}' calls no tools, and the request carries {tools.Count}."));
        }

        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = Messages(request),
        };
        AddParameters(body, request, model, rules);
        if (request.StopSequences is { } stop)
        {
            Add(body, rules, _options.Names.Stop, new JsonArray([.. stop.Select(s => JsonValue.Create(s))]));
        }

        body["stream"] = stream;
        if (stream && _options.StreamUsage)
        {
            body["stream_options"] = new JsonObject { ["include_usage"] = true };
        }

        var withTools = AddTools(body, request, tools);
        if (withTools.IsFailure)
        {
            return Result.Failure<JsonObject>(withTools.Error);
        }

        if (request.ResponseSchema is { } schema)
        {
            if (TakesJsonSchema(model))
            {
                var parsed = schema.Parse();
                if (parsed.IsFailure)
                {
                    return Result.Failure<JsonObject>(parsed.Error);
                }

                body["response_format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject
                    {
                        ["name"] = schema.Name,
                        ["schema"] = JsonObject.Create(parsed.Value),
                        ["strict"] = schema.Strict,
                    },
                };
            }
            else
            {
                _logger.LogWarning(
                    "{Provider} does not constrain model {Model} to a JSON schema: ResponseSchema {Schema} is not sent",
                    _options.ProviderId,
                    model,
                    schema.Name);
            }
        }

        if (request.UserId is { } user)
        {
            Add(body, rules, _options.Names.User, user);
        }

        if (_constants is not null)
        {
            Merge(body, _constants);
        }

        return Result.Success(body);
    }

    private void AddParameters(JsonObject body, CompletionRequest request, string model, ModelRules rules)
    {
        var names = _options.Names;

        // The temperature the caller did not choose is sent only where nothing is said of the model, or where it takes one.
        var chosen = request.Temperature
            ?? (rules.Accepted.Count == 0 || rules.Accepted.Contains(names.Temperature) ? CompletionRequest.FallbackTemperature : null);
        Add(body, rules, names.Temperature, chosen);

        var glm = GlmFor(model);
        var hostTakesMax = rules.ReasoningEfforts.Count == 0 || rules.ReasoningEfforts.Contains("max");
        var maxTokens = request.MaxTokens ?? _options.DefaultMaxTokens;
        if (maxTokens is { } answer)
        {
            // The limit bounds the reasoning too: its room comes on top of the answer's.
            maxTokens = glm is null
                ? (int)Math.Min((long)answer + Math.Max(0, request.Reasoning?.BudgetTokens ?? 0), int.MaxValue)
                : GlmDialect.MaxTokens(glm, answer, request.Reasoning, answer, hostTakesMax);
        }

        Add(body, rules, names.MaxTokens, maxTokens);

        var effort = glm is null ? EffortFor(request.Reasoning) : GlmDialect.EffortFor(glm, request.Reasoning, hostTakesMax);
        if (!string.IsNullOrEmpty(effort))
        {
            if (rules.ReasoningEfforts.Count == 0 || rules.ReasoningEfforts.Contains(effort))
            {
                Add(body, rules, names.ReasoningEffort, effort);
            }
            else
            {
                _logger.LogDebug("The model {Model} does not take the reasoning effort {Effort}: not sent", model, effort);
            }
        }

        Add(body, rules, names.TopP, request.TopP);
        Add(body, rules, names.FrequencyPenalty, request.FrequencyPenalty);
        Add(body, rules, names.PresencePenalty, request.PresencePenalty);
    }

    private string? EffortFor(ReasoningOptions? reasoning) =>
        reasoning?.Effort is { } effort
            ? _options.ReasoningEfforts.FirstOrDefault(
                e => string.Equals(e.Key, effort.ToString(), StringComparison.OrdinalIgnoreCase)).Value
            : null;

    /// <summary>
    /// Adds a parameter the request sets, unless the provider has no such parameter or the model is known not to take it.
    /// A parameter nothing is known of is sent.
    /// </summary>
    private void Add(JsonObject body, ModelRules rules, string name, JsonNode? value)
    {
        if (value is null || string.IsNullOrEmpty(name))
        {
            return;
        }

        if (FactsOf(rules).Accepts(name) == false)
        {
            _logger.LogDebug("The model {Model} does not take {Parameter}: not sent", (string?)body["model"], name);
            return;
        }

        body[name] = value;
    }

    private static ModelParameters FactsOf(ModelRules rules) => new() { Accepted = rules.Accepted, Complete = rules.Complete };

    private static JsonArray Messages(CompletionRequest request)
    {
        var messages = new JsonArray();
        if (!string.IsNullOrEmpty(request.SystemPrompt))
        {
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = request.SystemPrompt });
        }

        foreach (var message in request.Messages)
        {
            var written = new JsonObject
            {
                ["role"] = message.Role.ToString().ToLowerInvariant(),
                ["content"] = message.Content,
            };
            if (message.Name is not null)
            {
                written["name"] = message.Name;
            }

            if (message.Role == MessageRole.Tool && !string.IsNullOrEmpty(message.ToolCallId))
            {
                written["tool_call_id"] = message.ToolCallId;
            }

            if (message.Role == MessageRole.Assistant && message.ToolCalls is { Count: > 0 } calls)
            {
                written["tool_calls"] = new JsonArray([.. calls.Select(c => new JsonObject
                {
                    ["id"] = c.Id,
                    ["type"] = "function",
                    ["function"] = new JsonObject { ["name"] = c.Name, ["arguments"] = c.ArgumentsJson },
                })]);
            }

            messages.Add(written);
        }

        return messages;
    }

    private static IReadOnlyList<AgentTool> ToolsOf(CompletionRequest request) =>
        request.AdditionalParameters?.GetValueOrDefault(OpenAICompatibleToolCallingExtensions.ToolsKey) as IReadOnlyList<AgentTool> ?? [];

    private static Result AddTools(JsonObject body, CompletionRequest request, IReadOnlyList<AgentTool> tools)
    {
        // Without tools, neither of the other two fields means anything, and OpenAI refuses them.
        if (tools.Count == 0)
        {
            return Result.Success();
        }

        var definitions = new JsonArray();
        foreach (var tool in tools)
        {
            var function = new JsonObject { ["name"] = tool.Name, ["description"] = tool.Description };
            if (!string.IsNullOrWhiteSpace(tool.InputSchemaJson))
            {
                try
                {
                    function["parameters"] = JsonNode.Parse(tool.InputSchemaJson);
                }
                catch (JsonException)
                {
                    return Result.Failure(AIErrors.InvalidRequest($"The input schema of the tool '{tool.Name}' is not valid JSON."));
                }
            }

            definitions.Add(new JsonObject { ["type"] = "function", ["function"] = function });
        }

        body["tools"] = definitions;
        if (request.AdditionalParameters!.GetValueOrDefault(OpenAICompatibleToolCallingExtensions.ToolChoiceKey) is string { Length: > 0 } choice)
        {
            body["tool_choice"] = choice is "auto" or "required" or "any" or "none"
                ? choice
                : new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = choice } };
        }

        if (request.AdditionalParameters!.GetValueOrDefault(OpenAICompatibleToolCallingExtensions.ParallelToolCallsKey) is bool parallel)
        {
            body["parallel_tool_calls"] = parallel;
        }

        return Result.Success();
    }

    private static void Merge(JsonObject body, JsonObject constants)
    {
        foreach (var (name, value) in constants)
        {
            if (value is JsonObject inner && body[name] is JsonObject existing)
            {
                Merge(existing, inner);
            }
            else
            {
                body[name] = value?.DeepClone();
            }
        }
    }
}
