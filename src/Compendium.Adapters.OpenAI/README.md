# Compendium.Adapters.OpenAI

Direct adapter for the **OpenAI REST API** (`https://api.openai.com/v1`) that implements [`IAIProvider`](https://www.nuget.org/packages/Compendium.Abstractions.AI) from `Compendium.Abstractions.AI`.

| What | Value |
|---|---|
| Target framework | net9.0;net10.0 |
| Abstractions pin | `Compendium.Abstractions.AI` 1.0.1 |
| HTTP stack | Typed `HttpClient` + `Microsoft.Extensions.Http.Resilience` (standard pipeline) + `System.Text.Json` |
| Auth | `Authorization: Bearer <ApiKey>`, optional `OpenAI-Organization` / `OpenAI-Project` headers |
| Surface | Chat completions (sync + SSE streaming), embeddings (batched), tool calling, structured outputs; image generation (`IImageGenerator`, registered apart) |
| Tests | xUnit 2.9 + FluentAssertions + NSubstitute + RichardSzalay.MockHttp |

Sits alongside [`Compendium.Adapters.OpenRouter`](https://github.com/sassy-solutions/compendium-adapter-openrouter) (gateway routing). Use this adapter when you want to talk directly to OpenAI — for latency, billing isolation, or OpenAI-only models (e.g. `text-embedding-3-large`).

## Installation

```bash
dotnet add package Compendium.Adapters.OpenAI
```

## Configuration

Register at startup:

```csharp
services.AddCompendiumOpenAI(opt =>
{
    opt.ApiKey = builder.Configuration["OpenAI:ApiKey"]!;
    opt.DefaultModel = "gpt-4o-mini";
    opt.DefaultEmbeddingModel = "text-embedding-3-small";
});
```

…or bind from `IConfiguration` (section `OpenAI`):

```csharp
services.AddCompendiumOpenAI(builder.Configuration);
```

```jsonc
{
  "OpenAI": {
    "ApiKey": "sk-...",
    "DefaultModel": "gpt-4o-mini",
    "DefaultEmbeddingModel": "text-embedding-3-small",
    "Organization": "org-...",     // optional
    "Project": "proj_...",         // optional
    "TimeoutSeconds": 120,
    "MaxEmbeddingsBatchSize": 2048
  }
}
```

The standard resilience pipeline (`AddStandardResilienceHandler`) is applied automatically (not to the image generation, below); tune retry/timeout behaviour by configuring `OpenAIOptions.TimeoutSeconds` and `RetryAttempts`.

## Usage

### Chat (sync)

```csharp
var provider = sp.GetRequiredService<IAIProvider>();
var result = await provider.CompleteAsync(new CompletionRequest
{
    Model = "gpt-4o-mini",
    SystemPrompt = "Be concise.",
    Messages = new List<Message> { Message.User("Pick a colour.") },
    MaxTokens = 64
});
if (result.IsSuccess) Console.WriteLine(result.Value.Content);
```

### Chat (streaming)

```csharp
await foreach (var chunk in provider.StreamCompleteAsync(request))
{
    if (chunk.IsSuccess) Console.Write(chunk.Value.ContentDelta);
}
```

The final chunk carries `IsFinal=true`, `FinishReason`, and `Usage` (token counts).

### Embeddings (batched)

`EmbedAsync` chunks the input list into requests no larger than `MaxEmbeddingsBatchSize` (default 2048, OpenAI's hard limit) and aggregates the embeddings, re-mapping indices to the original input order.

```csharp
var result = await provider.EmbedAsync(new EmbeddingRequest
{
    Model = "text-embedding-3-small",
    Inputs = manyTexts
});
```

### Tool calling

```csharp
using Compendium.Adapters.OpenAI.Tools;
using Compendium.Abstractions.AI.Agents.Models;

var tools = new List<AgentTool>
{
    new(
        Name: "get_weather",
        Description: "Returns the current weather for the named city.",
        InputSchemaJson: """{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}""")
};

var request = new CompletionRequest
{
    Model = "gpt-4o-mini",
    Messages = new List<Message> { Message.User("What's the weather in Paris?") }
}.WithTools(tools, toolChoice: "auto");

var result = await provider.CompleteAsync(request);
foreach (var call in result.Value.GetToolCalls())
{
    Console.WriteLine($"{call.ToolName}({call.ArgumentsJson})");
}
```

Tool definitions are serialised into OpenAI's `tools[]` array; the assistant's `tool_calls` are surfaced as `IReadOnlyList<AgentToolInvocation>` via `CompletionResponse.GetToolCalls()`. `ResultText` / `Latency` on each invocation are left empty/zero — your tool registry fills them in when it executes the call.

### Structured outputs

```csharp
using Compendium.Adapters.OpenAI.StructuredOutputs;

var schema = """
{
  "type":"object",
  "properties":{ "city": {"type":"string"}, "tempC": {"type":"number"} },
  "required":["city","tempC"],
  "additionalProperties": false
}
""";

var request = new CompletionRequest
{
    Model = "gpt-4o-mini",
    Messages = new List<Message> { Message.User("Weather in Paris as JSON.") }
}.WithStructuredOutput(schema, schemaName: "Weather");

// or: plain json_object mode (no schema)
request = request.WithJsonMode();
```

Globally opt every request into `response_format: { type: "json_object" }` with `OpenAIOptions.UseStructuredOutputsByDefault = true`.

The provider-agnostic way is `CompletionRequest.ResponseSchema` (`new ResponseSchema { Name = "Weather", SchemaJson = schema }`):
the same `response_format.json_schema` here, the same request on every adapter, and `IAIProvider.SupportsJsonSchema(model)` to ask first. It
takes precedence over the keys above. See the repository README, "Structured output".

### Images (`IImageGenerator`)

OpenAI's Images API makes images from a text, and from reference images (a character, a product, a style). It is registered
on its own, with its own options (section `OpenAIImages`), with or without `AddCompendiumOpenAI`, and may use another key:

```csharp
services.AddCompendiumOpenAIImages(builder.Configuration);   // or AddCompendiumOpenAIImages(o => { o.ApiKey = ...; })
```

```jsonc
{
  "OpenAIImages": {
    "ApiKey": "...",                              // required; sent as Bearer, never logged
    "BaseUrl": "https://api.openai.com/v1",
    "Organization": "org-...",                    // optional
    "Project": "proj_...",                        // optional
    "DefaultModel": "gpt-image-2.6-sunburst",     // fine detail; gpt-image-2.6-flare is the quick one
    "DefaultResolution": "Standard",              // Standard, High or UltraHigh
    "Quality": "medium",                          // optional: low, medium, high, xhigh, max, auto; sent only when set
    "OutputFormat": "png",                        // png, jpeg or webp
    "MaxCount": 10,                               // the most images per call, 10 at OpenAI
    "TimeoutSeconds": 300
  }
}
```

The options are validated on start. Then:

```csharp
var result = await images.GenerateAsync(
    new ImageGenerationRequest
    {
        Prompt = "The same mug on a wooden table, morning light",
        References = [ImagePart.FromBytes("image/png", mugPng)],
        AspectRatio = "4:5",
        Resolution = ImageResolution.High,
    },
    ct);

foreach (var image in result.Value.Images)
{
    // image.Bytes, image.MediaType: exactly what OpenAI sent
}
```

- Without a reference, the request goes to `/images/generations`; with one or more, to `/images/edits`, as JSON. A
  reference is PNG, JPEG or WebP, sent as a base64 data URL, or as its `Url` when it has no bytes (OpenAI fetches it). At
  most 16, each at most 20,971,520 characters once encoded, about 15.7 MB.
- The size sent keeps the ratio as close as OpenAI's multiples of 16 permit, within 15% of the pixels aimed at:

  | Ratio | `Standard` | `High` | `UltraHigh` |
  |---|---|---|---|
  | 1:1 | 1024x1024 | 2048x2048 | 2880x2880 |
  | 4:5 | 896x1120 | 1856x2320 | 2560x3200 |
  | 9:16 | 720x1280 | 1584x2816 | 2160x3840 |
  | 16:9 | 1280x720 | 2816x1584 | 3840x2160 |
  | 3:2 | 1536x1024 | 2496x1664 | 3504x2336 |
  | 2:3 | 1024x1536 | 1664x2496 | 2336x3504 |

  A ratio outside 1:3 to 3:1 is `AI.InvalidRequest`. These sizes are documented for the Sunburst and Flare models; an older
  model takes only 1024x1024, 1536x1024 and 1024x1536.
- Without a ratio, the model chooses the shape (`size: auto`) when the call names no resolution and `DefaultResolution` is
  `Standard`. OpenAI's `auto` takes no resolution, so a resolution asked by the call, or a higher default, gives a square of
  that resolution: the resolution decides the price, the missing ratio means any shape will do.
- The usage carries the input and output tokens, with the part of the images. `CachedInputTokens` is always `null`: the
  Images API does not report it.
- Fewer images than asked are returned as they are, those made being billed.
- **Nothing is ever sent again**: a generation is billed, even when its answer is lost. The client has no resilience handler,
  and removes the one an application adds to all its clients (`ConfigureHttpClientDefaults`).
- Neither the prompt, the images nor the key is logged or repeated in an error. OpenAI's own message is left out too, since
  it may quote the request; its `code`, `type` and `param` are given, and its request id is logged.

| OpenAI's answer | `Error.Code` |
|---|---|
| `moderation_blocked` | `AI.ContentFiltered` |
| 401 | `AI.InvalidApiKey` |
| 402, or a code about the balance, the quota or a spend limit (on a 429, mostly) | `AI.InsufficientCredits` |
| any other 429 | `AI.RateLimitExceeded`, with `retry-after-ms` or `Retry-After` |
| `model_not_found`, or 400 / 404 about the `model` parameter | `AI.ModelNotFound` |
| anything else, a 200 without a readable image, a transport error | `AI.ImageGenerationFailed` |
| nothing within `TimeoutSeconds` | `AI.Timeout` |

### Cancellation

Every async surface accepts a `CancellationToken`. The adapter:

- re-throws `OperationCanceledException` when the caller cancelled, so callers can `await` cleanly;
- maps non-caller cancellations (timeouts) into `Result.Failure(AIErrors.Timeout(...))`;
- aborts streaming loops on cancellation between SSE chunks.

### Error mapping

| HTTP | `Error.Code` |
|---|---|
| 401 | `AI.InvalidApiKey` |
| 402 | `AI.InsufficientCredits` |
| 404 | `AI.ModelNotFound` |
| 429 | `AI.RateLimitExceeded` |
| 5xx / other | `AI.ProviderError` |
| Timeout (non-cancellation) | `AI.Timeout` |

The image generation has its own table, above.

## Observability

`OpenAIOptions.EnableLogging = true` emits the raw request/response bodies at `Debug` level via the injected `ILogger<OpenAIHttpClient>`. Keep it off in production — payloads can contain user PII.

## Sample

[`samples/01-chat-with-tool`](samples/01-chat-with-tool) wires up a 1-tool agent and dumps the model's tool-call decision. Run with `OPENAI_API_KEY=sk-... dotnet run --project samples/01-chat-with-tool`.

## Integration tests

Live tests live in [`tests/Integration/Compendium.Adapters.OpenAI.IntegrationTests`](tests/Integration). They:

- skip automatically when `OPENAI_API_KEY` is unset;
- are excluded from the default CI run via `--filter "FullyQualifiedName!~IntegrationTests"`;
- hit `gpt-4o-mini` / `text-embedding-3-small`, and make one low-quality image with `gpt-image-2.6-flare`, so they cost cents per full run.

```bash
export OPENAI_API_KEY=sk-...
dotnet test -c Release --filter "FullyQualifiedName~IntegrationTests"
```

## SDK choice (ADR)

Decision: **hand-rolled HttpClient + System.Text.Json**, no `OpenAI` official SDK dependency.

Reasons:

- Avoids the heavy transitive graph and rapid version churn of the official SDK.
- Lets the framework's pinned `Microsoft.Extensions.Http.Resilience` pipeline handle retries / circuit breaking.
- Mirrors the proven `Compendium.Adapters.OpenRouter` pattern (98.7 % coverage).
- The wire format is small and stable — chat / embeddings / tools / `response_format`.

If the official SDK stabilises (sane transitive graph, stable type surface), we may pivot — document any switch with an updated ADR in `docs/`.

## Out of scope (first preview)

- Realtime API, Assistants API, fine-tuning, batch API.
- Images as GIF or SVG, masks, transparent background, streamed partial images, follow-up edits (`previous_request_id`).
- Azure OpenAI — separate adapter (different auth and URL shape).

## License

MIT — same as Compendium itself.
