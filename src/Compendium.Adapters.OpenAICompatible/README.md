# Compendium.Adapters.OpenAICompatible

One [`IAIProvider`](https://www.nuget.org/packages/Compendium.Abstractions.AI) for the providers that speak the OpenAI Chat Completions format. It has no provider in its code: the options say everything it knows of the one it calls.

| What | Value |
|---|---|
| Target framework | net9.0;net10.0 |
| HTTP stack | Typed `HttpClient` + `Microsoft.Extensions.Http.Resilience` + `System.Text.Json` |
| Surface | Chat completions (whole and streamed), native tools, structured output, reasoning, embeddings (batched), list of models |
| Not covered | Images and documents: a message with parts is refused before the call |

## Configuration

An address is enough for a provider that follows OpenAI to the letter:

```csharp
services.AddCompendiumOpenAICompatible(o =>
{
    o.ProviderId = "example";
    o.BaseUrl = "https://api.example.com/v1";
    o.ApiKey = builder.Configuration["Example:ApiKey"];
});
```

The rest says where the provider differs, here from the section `OpenAICompatible` (`AddCompendiumOpenAICompatible(builder.Configuration)`):

```jsonc
{
  "OpenAICompatible": {
    "ProviderId": "example",
    "BaseUrl": "https://api.example.com/v1",
    "ApiKey": "...",
    "Names": { "MaxTokens": "max_completion_tokens", "User": "" }, // "" : the provider has none
    "BodyJson": "{\"store\":false}",                               // merged last into every conversation
    "JsonSchema": true,
    "Errors": { "403": "InvalidApiKey" },
    "Models": [
      { "Id": "small-1", "Tools": false, "Accepted": ["max_completion_tokens"], "Complete": true }
    ],
    "Usage": {
      "CacheRead": "usage.prompt_tokens_details.cached_tokens",
      "CacheCounting": "Included",
      "Cost": "usage.cost", "CostCurrency": "USD",
      "Host": "provider"
    },
    "ModelList": {
      "ContextWindow": { "Path": "context_length" },
      "RetiresOn": { "Path": "deprecation_date", "Format": "yyyy-MM-dd" },
      "Prices": {
        "Currency": "USD",
        "Input": { "Path": "pricing.prompt", "Unit": "token" },
        "Output": { "Path": "pricing.completion", "Unit": "token" }
      }
    }
  }
}
```

The options are validated on start.

## Rules

- **Unknown is not no.** A path that finds nothing leaves the value `null`. A parameter is left out of a request only when the model's `Accepted` list is `Complete` and does not name it.
- **Tools** are refused before the call only when `Tools` is `false` for the model; the list of the parameters never decides it.
- **A path** names properties (`pricing.input`), `[]` going through an array (`data[]`), eight levels at most. There is no filter, index or expression; an element of a list is chosen by equalities (`Where`), and a price that two elements match is refused.
- **A list of models** that is missing from the answer is a failure, not an empty list. `HealthCheckAsync` reads that list.
- **A stream** gives its usage and its tool calls on the final chunk. One that ends without a finish reason nor `[DONE]` is `AI.StreamInterrupted`.
- **A completion is never sent twice**: only the reads are retried.
- **The key** goes in its header, and is taken out of the errors and of the logs. `Headers` is not a place for a secret.
- **A redirect is not followed**: it is a failure, and nothing goes to the address it names. If you replace the primary handler of the `HttpClient` with one of your own, turn its redirects off.
- **`TimeoutSeconds`** covers a request and the whole of its answer (`AI.Timeout`); for a stream, only until it begins.
- **`Dialect: "glm"`** asks and reads the GLM models as [`Compendium.Adapters.ZAi.Glm`](https://github.com/SCOJH/compendium-ai/blob/main/docs/adr/0001-glm-dialect.md) says.

## Tools

```csharp
var request = new CompletionRequest { Model = "model-1", Messages = [Message.User("Paris?")] }
    .WithTools([new AgentTool("weather", "The weather of a city.", schemaJson)]);
```

The calls come back in `CompletionResponse.ToolCalls`, or on the final chunk's `ToolCalls`.
