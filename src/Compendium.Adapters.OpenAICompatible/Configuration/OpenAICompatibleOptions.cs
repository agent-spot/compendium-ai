// -----------------------------------------------------------------------
// <copyright file="OpenAICompatibleOptions.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Configuration;

/// <summary>
/// Everything the adapter knows of the provider it calls: it has no provider of its own in its code. The defaults are
/// OpenAI's names and paths; a name or a path set to an empty string says that the provider has none.
/// </summary>
public sealed class OpenAICompatibleOptions
{
    /// <summary>Configuration section the options are bound from.</summary>
    public const string SectionName = "OpenAICompatible";

    /// <summary>The value of <see cref="Dialect"/> for the hosts of GLM models.</summary>
    public const string GlmDialectName = "glm";

    /// <summary>The provider's id, returned as <see cref="IAIProvider.ProviderId"/> and named in the errors.</summary>
    public string ProviderId { get; set; } = "openai-compatible";

    /// <summary>The API's address, version included (<c>https://api.example.com/v1</c>). Required.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>The API key, or empty for a provider that takes none. Never logged.</summary>
    public string? ApiKey { get; set; }

    /// <summary>The header that carries the key.</summary>
    public string AuthHeader { get; set; } = "Authorization";

    /// <summary>What comes before the key in its header; empty for the key alone.</summary>
    public string AuthScheme { get; set; } = "Bearer";

    /// <summary>Headers added to every request. No secret here: they are not treated as one.</summary>
    public Dictionary<string, string> Headers { get; set; } = new();

    /// <summary>The routes, relative to <see cref="BaseUrl"/>.</summary>
    public RouteOptions Routes { get; set; } = new();

    /// <summary>The model of a request that names none.</summary>
    public string? DefaultModel { get; set; }

    /// <summary>The embedding model of a request that names none.</summary>
    public string? DefaultEmbeddingModel { get; set; }

    /// <summary>The maximum length of a request that gives none; <see langword="null"/> (the default) sends none.</summary>
    public int? DefaultMaxTokens { get; set; }

    /// <summary>The most inputs of one embeddings request; a longer list goes in several.</summary>
    public int MaxEmbeddingsBatchSize { get; set; } = 32;

    /// <summary>
    /// The time a request may take, in seconds, the reading of its answer included; for a stream, the time it may take
    /// to begin.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>Logs the bodies of the requests and of the answers at debug level. Never the key.</summary>
    public bool EnableLogging { get; set; }

    /// <summary>What the provider calls the parameters of a request.</summary>
    public ParameterNames Names { get; set; } = new();

    /// <summary>
    /// The provider's value for each <see cref="ReasoningEffort"/>, by name; a level mapped to an empty string, or left
    /// out, is not sent.
    /// </summary>
    public Dictionary<string, string> ReasoningEfforts { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(ReasoningEffort.Low)] = "low",
        [nameof(ReasoningEffort.Medium)] = "medium",
        [nameof(ReasoningEffort.High)] = "high",
        [nameof(ReasoningEffort.XHigh)] = "high",
        [nameof(ReasoningEffort.Max)] = "high",
    };

    /// <summary>
    /// A JSON object merged into the body of every conversation request, last: a constant wins over what the request says
    /// (<c>{"provider":{"data_collection":"deny"}}</c>). It cannot set the model, the messages nor <c>stream</c>.
    /// </summary>
    public string? BodyJson { get; set; }

    /// <summary>Whether a stream is asked for its usage (<c>stream_options.include_usage</c>).</summary>
    public bool StreamUsage { get; set; } = true;

    /// <summary>
    /// Whether the models follow a <see cref="CompletionRequest.ResponseSchema"/> (<c>response_format</c>,
    /// <c>json_schema</c>), unless <see cref="ModelRules.JsonSchema"/> says otherwise. Not sent by default.
    /// </summary>
    public bool JsonSchema { get; set; }

    /// <summary>
    /// The named difference of shape the provider's models have, or <see langword="null"/>:
    /// <see cref="GlmDialectName"/> asks and reads the GLM ids as the GLM family does.
    /// </summary>
    public string? Dialect { get; set; }

    /// <summary>What is known of some models. An entry with no <see cref="ModelRules.Id"/> holds for the others.</summary>
    public List<ModelRules> Models { get; set; } = new();

    /// <summary>Where an answer says what the call used.</summary>
    public UsageOptions Usage { get; set; } = new();

    /// <summary>
    /// The HTTP statuses that mean something else here than usual, each with the code of an <see cref="AIErrors"/>
    /// (<c>403</c>: <c>InvalidApiKey</c>).
    /// </summary>
    public Dictionary<string, string> Errors { get; set; } = new();

    /// <summary>How the provider's list of models is read.</summary>
    public ModelListOptions ModelList { get; set; } = new();
}

/// <summary>The routes of the API. An empty route is a thing the provider does not serve.</summary>
public sealed class RouteOptions
{
    /// <summary>Chat completions.</summary>
    public string Conversation { get; set; } = "chat/completions";

    /// <summary>Embeddings.</summary>
    public string Embeddings { get; set; } = "embeddings";

    /// <summary>The list of the models.</summary>
    public string Models { get; set; } = "models";
}

/// <summary>What the provider calls the parameters of a request. An empty name is a parameter it does not have.</summary>
public sealed class ParameterNames
{
    /// <summary>The maximum length of the answer.</summary>
    public string MaxTokens { get; set; } = "max_tokens";

    /// <summary>The temperature.</summary>
    public string Temperature { get; set; } = "temperature";

    /// <summary>The nucleus sampling.</summary>
    public string TopP { get; set; } = "top_p";

    /// <summary>The frequency penalty.</summary>
    public string FrequencyPenalty { get; set; } = "frequency_penalty";

    /// <summary>The presence penalty.</summary>
    public string PresencePenalty { get; set; } = "presence_penalty";

    /// <summary>The stop sequences.</summary>
    public string Stop { get; set; } = "stop";

    /// <summary>The reasoning effort.</summary>
    public string ReasoningEffort { get; set; } = "reasoning_effort";

    /// <summary>The end user's id.</summary>
    public string User { get; set; } = "user";
}

/// <summary>What is known of a model before calling it.</summary>
public sealed class ModelRules
{
    /// <summary>The model's id, or empty for every model without an entry of its own.</summary>
    public string? Id { get; set; }

    /// <summary>The parameters the model accepts, by the provider's names; empty when it does not say.</summary>
    public List<string> Accepted { get; set; } = new();

    /// <summary>Whether <see cref="Accepted"/> is the whole list: a parameter it leaves out is then not sent.</summary>
    public bool Complete { get; set; }

    /// <summary>
    /// Whether the model calls tools; <see langword="null"/> when it is not known. With <see langword="false"/>, a request
    /// that carries tools is refused before the call. The list of the parameters never decides it.
    /// </summary>
    public bool? Tools { get; set; }

    /// <summary>Whether the model follows a JSON schema; <see langword="null"/> for the provider's setting.</summary>
    public bool? JsonSchema { get; set; }

    /// <summary>The efforts the model takes, by the provider's values; empty when it does not say.</summary>
    public List<string> ReasoningEfforts { get; set; } = new();
}

/// <summary>
/// The paths of the usage, from the root of the answer (<see cref="UsagePaths"/>). An empty path is a value the provider
/// does not give: it stays unknown.
/// </summary>
public sealed class UsageOptions
{
    /// <summary>The prompt tokens.</summary>
    public string Input { get; set; } = "usage.prompt_tokens";

    /// <summary>The completion tokens.</summary>
    public string Output { get; set; } = "usage.completion_tokens";

    /// <summary>The completion tokens spent on reasoning.</summary>
    public string Reasoning { get; set; } = "usage.completion_tokens_details.reasoning_tokens";

    /// <summary>The tokens read from the cache.</summary>
    public string CacheRead { get; set; } = "usage.prompt_tokens_details.cached_tokens";

    /// <summary>The tokens written to the cache.</summary>
    public string CacheWrite { get; set; } = "usage.prompt_tokens_details.cache_write_tokens";

    /// <summary>Whether the tokens of the cache are counted in the prompt tokens or on top of them.</summary>
    public CacheCounting CacheCounting { get; set; } = CacheCounting.Included;

    /// <summary>The cost the provider announces.</summary>
    public string? Cost { get; set; }

    /// <summary>The currency of that cost (ISO 4217).</summary>
    public string? CostCurrency { get; set; }

    /// <summary>The host that served the call.</summary>
    public string? Host { get; set; }

    internal UsagePaths ToPaths() => new()
    {
        CacheRead = CacheRead,
        CacheWrite = CacheWrite,
        Counting = CacheCounting,
        Reasoning = Reasoning,
        Cost = Cost,
        CostCurrency = CostCurrency,
        ServedBy = Host,
    };
}
