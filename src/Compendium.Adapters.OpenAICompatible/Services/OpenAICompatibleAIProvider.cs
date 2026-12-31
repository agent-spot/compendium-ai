// -----------------------------------------------------------------------
// <copyright file="OpenAICompatibleAIProvider.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;
using Compendium.Adapters.OpenAICompatible.Configuration;
using Compendium.Adapters.OpenAICompatible.Http;
using Compendium.Adapters.OpenAICompatible.Tools;
using Compendium.Adapters.ZAi.Glm;

namespace Compendium.Adapters.OpenAICompatible.Services;

/// <summary>
/// <see cref="IAIProvider"/> for any provider that speaks the OpenAI Chat Completions format, as
/// <see cref="OpenAICompatibleOptions"/> describes it.
/// </summary>
/// <remarks>
/// It sends text only: a message with <see cref="Message.Parts"/> is refused before the call. The reasoning a provider
/// returns (<c>reasoning_content</c>, <c>reasoning</c>, or <c>thinking</c> parts) is passed on when
/// <see cref="ReasoningOptions.IncludeReasoning"/> asks for it, and never put in the answer.
/// </remarks>
internal sealed class OpenAICompatibleAIProvider : IAIProvider
{
    private readonly OpenAICompatibleHttpClient _httpClient;
    private readonly OpenAICompatibleOptions _options;
    private readonly RequestWriter _writer;
    private readonly UsagePaths _usage;
    private readonly ILogger<OpenAICompatibleAIProvider> _logger;

    public OpenAICompatibleAIProvider(
        OpenAICompatibleHttpClient httpClient,
        IOptions<OpenAICompatibleOptions> options,
        ILogger<OpenAICompatibleAIProvider> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _writer = new RequestWriter(_options, logger);
        _usage = _options.Usage.ToPaths();
        _logger = logger;
    }

    /// <inheritdoc />
    public string ProviderId => _options.ProviderId;

    /// <inheritdoc />
    public async Task<Result<CompletionResponse>> CompleteAsync(
        CompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var model = ModelOf(request.Model, _options.DefaultModel);
        var body = Prepare(request, model, stream: false);
        if (body.IsFailure)
        {
            return Result.Failure<CompletionResponse>(body.Error);
        }

        _logger.LogDebug("Sending {Provider} chat completion to model {Model}", ProviderId, model);
        var answer = await _httpClient.PostAsync(_options.Routes.Conversation, body.Value, model, cancellationToken);
        return answer.IsSuccess ? ToResponse(answer.Value, request, model) : Result.Failure<CompletionResponse>(answer.Error);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The final chunk carries the finish reason, the tool calls put together, and the usage, which most providers send
    /// after it. A stream that ends with neither a finish reason nor <c>[DONE]</c> was cut, and says so.
    /// </remarks>
    public IAsyncEnumerable<Result<CompletionChunk>> StreamCompleteAsync(
        CompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CompletionStreams.EndWithUsageAsync(
            ReadStreamAsync(request, cancellationToken),
            (chunk, index) => Result.Success(chunk with { Index = index }),
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<EmbeddingResponse>> EmbedAsync(
        EmbeddingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrEmpty(_options.Routes.Embeddings))
        {
            return Result.Failure<EmbeddingResponse>(NotServed("embeddings"));
        }

        var model = ModelOf(request.Model, _options.DefaultEmbeddingModel);
        if (model.Length == 0 || request.Inputs is not { Count: > 0 })
        {
            return Result.Failure<EmbeddingResponse>(
                AIErrors.InvalidRequest("A model and at least one input are required to compute embeddings."));
        }

        var embeddings = new List<Embedding>(request.Inputs.Count);
        var promptTokens = 0;
        foreach (var batch in request.Inputs.Chunk(Math.Max(1, _options.MaxEmbeddingsBatchSize)))
        {
            var body = new JsonObject
            {
                ["model"] = model,
                ["input"] = new JsonArray([.. batch.Select(i => JsonValue.Create(i))]),
            };
            if (request.Dimensions is { } dimensions)
            {
                body["dimensions"] = dimensions;
            }

            var answer = await _httpClient.PostAsync(_options.Routes.Embeddings, body, model, cancellationToken);
            if (answer.IsFailure)
            {
                return Result.Failure<EmbeddingResponse>(answer.Error);
            }

            var vectors = VectorsOf(answer.Value, batch.Length);
            if (vectors is null)
            {
                return Result.Failure<EmbeddingResponse>(
                    AIErrors.ProviderError($"Invalid response format: {batch.Length} embeddings were expected."));
            }

            var offset = embeddings.Count;
            embeddings.AddRange(vectors.Select((vector, place) => new Embedding { Index = offset + place, Vector = vector }));
            promptTokens += UsagePaths.Count(answer.Value, _options.Usage.Input) ?? 0;
        }

        return Result.Success(new EmbeddingResponse
        {
            Model = model,
            Embeddings = embeddings,
            Usage = new EmbeddingUsage { PromptTokens = promptTokens },
        });
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<AIModel>>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_options.Routes.Models))
        {
            return Result.Failure<IReadOnlyList<AIModel>>(NotServed("a list of models"));
        }

        var answer = await _httpClient.GetAsync(_options.Routes.Models, _options.ModelList.MaxBytes, cancellationToken);
        if (answer.IsFailure)
        {
            return Result.Failure<IReadOnlyList<AIModel>>(answer.Error);
        }

        return ModelListReader.Read(answer.Value, _options.ModelList, ProviderId).Map(models =>
            (IReadOnlyList<AIModel>)models.Select(m => _writer.GlmFor(m.Id) is { } glm ? GlmDialect.Describe(m, glm) : m).ToList());
    }

    /// <inheritdoc />
    public bool SupportsJsonSchema(string model) => _writer.TakesJsonSchema(model);

    /// <inheritdoc />
    /// <remarks>Reads the list of models: a provider without that route cannot be checked, and says so.</remarks>
    public async Task<Result> HealthCheckAsync(CancellationToken cancellationToken = default)
    {
        var models = await ListModelsAsync(cancellationToken);
        return models.IsSuccess ? Result.Success() : Result.Failure(models.Error);
    }

    private static string ModelOf(string? asked, string? otherwise) =>
        string.IsNullOrEmpty(asked) ? otherwise ?? string.Empty : asked;

    private Error NotServed(string what) => AIErrors.InvalidRequest($"The provider '{ProviderId}' does not serve {what}.");

    private Result<JsonObject> Prepare(CompletionRequest request, string model, bool stream)
    {
        if (string.IsNullOrEmpty(_options.Routes.Conversation))
        {
            return Result.Failure<JsonObject>(NotServed("conversations"));
        }

        return model.Length == 0
            ? Result.Failure<JsonObject>(AIErrors.InvalidRequest("The request names no model, and there is no default one."))
            : _writer.Conversation(request, model, stream);
    }

    private async IAsyncEnumerable<Result<CompletionChunk>> ReadStreamAsync(
        CompletionRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var model = ModelOf(request.Model, _options.DefaultModel);
        var body = Prepare(request, model, stream: true);
        if (body.IsFailure)
        {
            yield return Result.Failure<CompletionChunk>(body.Error);
            yield break;
        }

        _logger.LogDebug("Sending {Provider} streaming chat completion to model {Model}", ProviderId, model);
        var id = string.Empty;
        var done = false;
        var finished = false;
        UsageStats? last = null;
        var calls = new ToolCallAssembler();
        await foreach (var frame in _httpClient.StreamAsync(
            _options.Routes.Conversation, body.Value, model, () => done = true, cancellationToken))
        {
            if (frame.IsFailure)
            {
                yield return Result.Failure<CompletionChunk>(frame.Error);
                yield break;
            }

            id = id.Length == 0 ? UsagePaths.Text(frame.Value, "id") ?? id : id;
            var usage = UsageOf(frame.Value);
            last = usage ?? last;
            var choice = ChoiceOf(frame.Value);
            var delta = choice is { } c ? FieldPath.One(c, "delta") : null;
            calls.Add(delta);
            var (text, reasoning) = TextsOf(delta);
            reasoning = GlmDialect.Surface(reasoning, request.Reasoning);
            var reason = UsagePaths.Text(choice, "finish_reason");
            finished |= reason is not null;
            if (text.Length == 0 && reasoning is null && reason is null && usage is null)
            {
                continue;
            }

            yield return Result.Success(new CompletionChunk
            {
                Id = id,
                ContentDelta = text,
                ReasoningDelta = reasoning,
                IsFinal = reason is not null,
                FinishReason = reason is null ? null : MapFinishReason(reason, model),
                Usage = usage,
                ToolCalls = reason is null ? null : calls.Build(id),
            });
        }

        if (finished || cancellationToken.IsCancellationRequested)
        {
            yield break;
        }

        if (!done)
        {
            yield return Result.Failure<CompletionChunk>(AIErrors.StreamInterrupted(
                $"The {ProviderId} stream ended before its end was announced; the answer may be partial."));
            yield break;
        }

        var built = calls.Build(id);
        yield return Result.Success(new CompletionChunk
        {
            Id = id,
            ContentDelta = string.Empty,
            IsFinal = true,
            FinishReason = built is null ? FinishReason.Other : FinishReason.ToolCall,
            Usage = last,
            ToolCalls = built,
        });
    }

    private Result<CompletionResponse> ToResponse(JsonElement answer, CompletionRequest request, string model)
    {
        if (ChoiceOf(answer) is not { } choice)
        {
            return Result.Failure<CompletionResponse>(AIErrors.ProviderError("Invalid response format: the answer has no choice."));
        }

        var id = UsagePaths.Text(answer, "id") ?? string.Empty;
        var message = FieldPath.One(choice, "message");
        var (text, reasoning) = TextsOf(message);
        var calls = new ToolCallAssembler();
        calls.Add(message, whole: true);
        var response = new CompletionResponse
        {
            Id = id,
            Model = UsagePaths.Text(answer, "model") ?? model,
            Content = text,
            Reasoning = GlmDialect.Surface(reasoning, request.Reasoning),
            FinishReason = MapFinishReason(UsagePaths.Text(choice, "finish_reason"), model),
            ToolCalls = calls.Build(id),
            Usage = UsageOf(answer) ?? new UsageStats { PromptTokens = 0, CompletionTokens = 0 },
        };
        return Result.Success(UsagePaths.Count(answer, "created") is { } created and > 0
            ? response with { CreatedAt = DateTimeOffset.FromUnixTimeSeconds(created).UtcDateTime }
            : response);
    }

    private UsageStats? UsageOf(JsonElement answer)
    {
        var input = UsagePaths.Count(answer, _options.Usage.Input);
        var output = UsagePaths.Count(answer, _options.Usage.Output);
        return input is null && output is null
            ? null
            : _usage.Complete(new UsageStats { PromptTokens = input ?? 0, CompletionTokens = output ?? 0 }, answer);
    }

    private static JsonElement? ChoiceOf(JsonElement answer) =>
        FieldPath.Read(answer, "choices[]").Select(c => (JsonElement?)c).FirstOrDefault();

    /// <summary>
    /// The answer and the reasoning of a message or of a delta. The content is a text, or a list of parts whose
    /// <c>text</c> are the answer and whose <c>thinking</c> are the reasoning.
    /// </summary>
    private static (string Text, string? Reasoning) TextsOf(JsonElement? message)
    {
        if (message is not { } from)
        {
            return (string.Empty, null);
        }

        var reasoning = StringAt(from, "reasoning_content") ?? StringAt(from, "reasoning");
        if (StringAt(from, "content") is { } text)
        {
            return (text, reasoning);
        }

        var answer = new StringBuilder();
        var thinking = new StringBuilder(reasoning);
        foreach (var part in FieldPath.Read(from, "content[]"))
        {
            if (StringAt(part, "type") == "thinking")
            {
                thinking.Append(StringAt(part, "thinking"));
                thinking.AppendJoin(string.Empty, FieldPath.Read(part, "thinking[]").Select(p => StringAt(p, "text")));
            }
            else
            {
                answer.Append(StringAt(part, "text"));
            }
        }

        return (answer.ToString(), thinking.Length == 0 ? null : thinking.ToString());
    }

    // Spaces alone are a piece of the answer here, not an absence.
    private static string? StringAt(JsonElement from, string path) =>
        FieldPath.One(from, path) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static List<float[]>? VectorsOf(JsonElement answer, int expected)
    {
        var vectors = new float[expected][];
        var place = 0;
        foreach (var item in FieldPath.Read(answer, "data[]"))
        {
            var index = UsagePaths.Count(item, "index") ?? place;
            place++;
            var numbers = FieldPath.Read(item, "embedding[]").ToList();
            if (index >= expected || vectors[index] is not null || numbers.Count == 0 || numbers.Exists(n => n.ValueKind != JsonValueKind.Number))
            {
                return null;
            }

            vectors[index] = numbers.ConvertAll(n => n.GetSingle()).ToArray();
        }

        return place == expected ? [.. vectors] : null;
    }

    /// <summary>The finish reason; one this table does not know is <see cref="FinishReason.Other"/>, and logged.</summary>
    private FinishReason MapFinishReason(string? reason, string model)
    {
        var read = GlmDialect.MapFinishReason(reason);
        if (read == FinishReason.Other)
        {
            _logger.LogWarning("{Provider} ended {Model} with the finish reason {Reason}, read as Other", ProviderId, model, reason);
        }

        return read;
    }
}
