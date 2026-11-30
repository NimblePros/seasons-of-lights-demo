# Seasons of Lights Demo

Demo code for two [NimblePros blog](https://blog.nimblepros.com) posts about using small language models for greener AI in .NET 11:

| Post | Publishes | Tag |
|---|---|---|
| [The Lamplighter Pattern: Let a Small Model Light the Way](https://blog.nimblepros.com/blogs/lamplighter-pattern-small-model-routing/) | Dec 10, 2026 | [`lamplighter-pattern`](../../tree/lamplighter-pattern) |
| [Longest Night, Greenest Grid: Carbon-Aware AI in .NET](https://blog.nimblepros.com/blogs/longest-night-greenest-grid-carbon-aware-ai/) | Dec 21, 2026 | `longest-night-greenest-grid` *(coming soon)* |

Check out a post's tag to see the code exactly as that post describes it.

## The scenario

The API is a help desk for **Lamplighter Lights**, a fictional shop that sells holiday lights and candles. Customer questions come in three kinds:

- **Simple:** "What time do you close on Christmas Eve?"
- **Complex:** "Half my LED strand went dark after I plugged in a second one. What should I check?"
- **Needs tools:** "Where is order 1042?"

## The Lamplighter Pattern

Before streetlights were electric, a *lamplighter* walked the streets at dusk with a small flame and lit the big lamps, one at a time, only where light was needed. `LamplighterChatClient` works the same way:

1. A small model (the lamplighter) classifies every request with structured output: `Simple`, `Complex`, or `NeedsTools`.
2. It answers `Simple` requests itself, without tools.
3. It "lights" the larger model only for `Complex` and `NeedsTools` requests, and only offers tools on `NeedsTools`.
4. If the lamplighter can't answer a simple request after all, it replies `ESCALATE` and the large model answers instead.
5. If classification fails for any reason, the request goes to the large model, so a routing failure never costs answer quality.

Callers just ask DI for an `IChatClient`. They never know which model answered. Each response carries the route in `AdditionalProperties` and as tags on the current trace.

## Project layout

```
src/
  SeasonsOfLights.AppHost/          Aspire: Ollama + both models, optional cloud model
  SeasonsOfLights.ServiceDefaults/  OpenTelemetry, health checks, resilience
  SeasonsOfLights.Api/              Minimal API
    Routing/                        LamplighterChatClient, RouteDecision, prompts
    Shop/                           Shop facts and the fake order lookup tool
tests/
  SeasonsOfLights.Api.Tests/        xUnit v3 + Shouldly + NSubstitute, plus routing evals
evals/
  routing-prompts.json              20 labeled prompts for measuring routing accuracy
```

## Hardware requirements

Both models run locally by default, through Ollama.

| Model | Role | Download | Memory when loaded (4K context) |
|---|---|---|---|
| `phi4-mini` | Lamplighter (small model) | 2.5 GB | 3.1 GB |
| `llama3.1:8b` | Large model | 4.9 GB | 5.3 GB |

**Minimum (it runs, slowly):**

- 16 GB of system RAM, running on the CPU only
- About 15 GB of free disk space for the Ollama container image and both models
- Docker Desktop or Podman, or a local Ollama install (see [Running Ollama locally instead of in a container](#running-ollama-locally-instead-of-in-a-container))

Expect CPU-only responses from the 8B model to be much slower than on a GPU.

**Recommended:**

- An NVIDIA or AMD GPU with **12 GB or more of VRAM**, so both models (about 8.4 GB together) stay loaded at the same time, **or**
- An Apple Silicon Mac with 16 GB or more of unified memory, using a local Ollama install

**With 8 GB of VRAM:** this was tested on an RTX 3070 Ti Laptop GPU (8 GB). Everything works, but the two models don't fit in VRAM together, so Ollama swaps them. Whenever the route changes from one model to the other, there's an extra delay while the other model loads.

**Using a cloud model for the large model** (see [Using a cloud model](#using-a-cloud-model)) leaves only `phi4-mini` running locally: about 4 GB of VRAM, or 8 GB of system RAM on the CPU only.

## Running it

Prerequisites: the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0) and Docker (or Podman).

```bash
dotnet run --project src/SeasonsOfLights.AppHost
```

The Aspire dashboard opens in your browser. The first run downloads both models, which can take a while. The API waits until both models are ready.

Then send requests with [`SeasonsOfLights.Api.http`](src/SeasonsOfLights.Api/SeasonsOfLights.Api.http), or with curl (use the API's URL from the dashboard):

```bash
curl -X POST <api-url>/ask -H "Content-Type: application/json" \
  -d '{ "question": "What time do you close on Christmas Eve?" }'
```

```json
{
  "answer": "On Christmas Eve, Lamplighter Lights closes at 3 p.m.",
  "route": "Simple",
  "escalated": false,
  "modelId": "phi4-mini"
}
```

### Using your GPU

GPU passthrough to the Ollama container is off by default. To turn it on, set `Ollama:Gpu` in `src/SeasonsOfLights.AppHost/appsettings.json` (or in user secrets) to `Nvidia` or `Amd`. On Windows, this requires Docker Desktop with the WSL 2 backend.

### Running Ollama locally instead of in a container

Docker on macOS can't use the GPU, so on a Mac, install [Ollama](https://ollama.com) and set:

```json
"Ollama": { "Mode": "Local" }
```

Aspire then starts your local Ollama install instead of a container.

### Choosing different models

The model names are in the AppHost's `appsettings.json`:

```json
"Models": {
  "Lamplighter": "phi4-mini",
  "Large": "llama3.1:8b"
}
```

Any [Ollama model](https://ollama.com/library) works. The large model needs [tool support](https://ollama.com/search?c=tools) for the order lookup.

### Using a cloud model

To use a cloud model as the large model, set `Models:UseCloudForLarge` to `true`. Aspire then asks for three parameters (or you can set them in the AppHost's user secrets):

| Parameter | Example |
|---|---|
| `cloud-endpoint` | `https://api.openai.com/v1` or `https://<resource>.openai.azure.com/openai/v1/` |
| `cloud-api-key` | Your API key (stored as a secret) |
| `cloud-model` | `gpt-5-mini`, or your Azure deployment name |

Any OpenAI-compatible endpoint works: OpenAI, Azure OpenAI (v1 API), or Microsoft Foundry.

```bash
cd src/SeasonsOfLights.AppHost
dotnet user-secrets set Parameters:cloud-endpoint "https://api.openai.com/v1"
dotnet user-secrets set Parameters:cloud-api-key "<your key>"
dotnet user-secrets set Parameters:cloud-model "gpt-5-mini"
```

## Tests

```bash
dotnet test
```

Unit tests use NSubstitute fakes for both models, so they don't need Ollama or a network connection.

### Routing evals

`RoutingEvals` runs [`evals/routing-prompts.json`](evals/routing-prompts.json) against a real small model and reports how often the lamplighter sends each request to the right model. It's skipped unless `SEASONS_OLLAMA_ENDPOINT` is set:

```bash
SEASONS_OLLAMA_ENDPOINT=http://localhost:11434 dotnet test --filter-trait "Category=Evals" --output Detailed
```

Set `SEASONS_LAMPLIGHTER_MODEL` to try a different small model (the default is `phi4-mini`). The test passes when at least 85% of requests go to the right model. A mix-up between `Complex` and `NeedsTools` still counts as the right model, because both go to the large model.

With `phi4-mini`, 19 of 20 prompts went to the right model (95%). The one miss sent a simple question about the holiday shipping cutoff to the large model. That costs extra energy, but not answer quality.

## License

[MIT](LICENSE)
