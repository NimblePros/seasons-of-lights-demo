# Seasons of Lights Demo

Demo code for two [NimblePros blog](https://blog.nimblepros.com) posts about using small language models for greener AI in .NET 11:

| Post | Publishes | Tag |
|---|---|---|
| [The Lamplighter Pattern: Let a Small Model Light the Way](https://blog.nimblepros.com/blogs/lamplighter-pattern-small-model-routing/) | Dec 10, 2026 | [`lamplighter-pattern`](../../tree/lamplighter-pattern) |
| [Longest Night, Greenest Grid: Carbon-Aware AI in .NET](https://blog.nimblepros.com/blogs/longest-night-greenest-grid-carbon-aware-ai/) | Dec 21, 2026 | [`longest-night-greenest-grid`](../../tree/longest-night-greenest-grid) |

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

## Longest Night, Greenest Grid

The winter solstice post adds two things: measuring what the AI work costs, and running the work that can wait when the grid is cleanest.

### The Yule log: measure first

- **GenAI telemetry.** The Aspire Ollama integration already wraps every model client in Microsoft.Extensions.AI's `OpenTelemetryChatClient`, so traces come for free. ServiceDefaults registers the `Experimental.Microsoft.Extensions.AI` meter so the GenAI metrics (such as `gen_ai.client.token.usage`) show up in the Aspire dashboard too.
- **Estimated energy.** `EnergyEstimatingChatClient` wraps each model client and records `seasons.ai.energy.estimated` (Wh) from the token counts the model reports, tagged by model and by operation (`classify` or `chat`). It wraps the model clients, not the router, so the lamplighter's classification calls are counted too.
- **Input and output tokens are estimated separately.** Output tokens cost far more than input tokens, because each one is a full pass through the model. See [Energy estimates](#energy-estimates) for the numbers.

### Waiting for the returning light

- **Deferrable jobs.** Two jobs that nobody needs right away:
  - `summarize-tickets`: summarizes the day's support tickets with the small model. A batch job already knows its task, so it calls the small model directly instead of paying for a routing decision per ticket.
  - `reembed-faq`: rebuilds the FAQ embeddings with `all-minilm`, a stand-in for re-indexing a RAG app.
- **`CarbonAwareJobScheduler`** (a `BackgroundService`) asks for a carbon forecast, finds the cleanest window that still finishes before the job's deadline, waits for it, and runs the job. **The deadline always wins:** with no forecast, or no time to wait, a job runs right away.
- **Before and after.** Every run records its estimated energy, its estimated grams of CO2e, and what it would have emitted if it had run immediately. The scheduler also records `seasons.jobs.emissions.estimated` and `seasons.jobs.emissions.avoided` metrics.

### Carbon forecasts

| `CarbonAware:DataSource` (AppHost) | What it uses | Account needed |
|---|---|---|
| `Sample` (default) | A built-in **illustrative** daily curve, not real grid data | No |
| `WattTime` | The [Carbon Aware SDK](https://github.com/Green-Software-Foundation/carbon-aware-sdk) container with [WattTime](https://watttime.org) | Yes |
| `ElectricityMaps` | The Carbon Aware SDK container with [Electricity Maps](https://www.electricitymaps.com) | Yes |

The [Carbon Aware SDK](https://github.com/Green-Software-Foundation/carbon-aware-sdk) is the Green Software Foundation's open-source tool for carbon-aware software, and it's written in C#. With `WattTime` or `ElectricityMaps`, the AppHost runs the SDK's official Web API image (`ghcr.io/green-software-foundation/carbon-aware-sdk:v1.8.0`) and the API reads forecasts from it. The SDK's JSON data source can't produce forecasts, which is why the default is a built-in sample instead.

To use WattTime, set the data source and a location in the AppHost's `appsettings.json`:

```json
"CarbonAware": { "DataSource": "WattTime", "Location": "westus" }
```

Then set your WattTime account in user secrets (Aspire also prompts for them if they're missing):

```bash
cd src/SeasonsOfLights.AppHost
dotnet user-secrets set Parameters:watttime-username "<your username>"
dotnet user-secrets set Parameters:watttime-password "<your password>"
```

For Electricity Maps, use `"DataSource": "ElectricityMaps"` and set `Parameters:electricitymaps-token`. The `Location` is any location the SDK understands, such as an Azure region name. Check your provider's plan for which regions it covers.

### Trying the scheduler

```http
### Run now: the baseline
POST {{api}}/jobs/summarize-tickets/run-now

### Wait for the cleanest window in the next 8 hours
POST {{api}}/jobs/summarize-tickets/schedule?deadlineHours=8

### See every plan and result
GET {{api}}/jobs/

### The forecast the scheduler is using
GET {{api}}/carbon/forecast
```

A scheduled job really does wait for its window, so check `GET /jobs/` later to see the result.

## Project layout

```
src/
  SeasonsOfLights.AppHost/          Aspire: Ollama + models, optional cloud model, optional Carbon Aware SDK
  SeasonsOfLights.ServiceDefaults/  OpenTelemetry (including GenAI metrics), health checks, resilience
  SeasonsOfLights.Api/              Minimal API
    Routing/                        LamplighterChatClient, RouteDecision, prompts
    Telemetry/                      Energy estimates for every model call
    Carbon/                         Forecast sources (sample and Carbon Aware SDK) and the planner
    Scheduling/                     Deferrable jobs and the carbon-aware scheduler
    Shop/                           Shop facts, sample tickets, and the fake order lookup tool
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
| `all-minilm` | Embeddings (reembed-faq job) | 45 MB | 27 MB |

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

Unit tests use NSubstitute fakes for the models, a fake `TimeProvider` for the scheduler, and a stub HTTP handler for the Carbon Aware SDK, so they don't need Ollama, Docker, or a network connection.

### Routing evals

`RoutingEvals` runs [`evals/routing-prompts.json`](evals/routing-prompts.json) against a real small model and reports how often the lamplighter sends each request to the right model. It's skipped unless `SEASONS_OLLAMA_ENDPOINT` is set:

```bash
SEASONS_OLLAMA_ENDPOINT=http://localhost:11434 dotnet test --filter-trait "Category=Evals" --output Detailed
```

Set `SEASONS_LAMPLIGHTER_MODEL` to try a different small model (the default is `phi4-mini`). The test passes when at least 85% of requests go to the right model. A mix-up between `Complex` and `NeedsTools` still counts as the right model, because both go to the large model.

With `phi4-mini`, 19 of 20 prompts went to the right model (95%). The one miss sent a simple question about the holiday shipping cutoff to the large model. That costs extra energy, but not answer quality.

## Energy estimates

The default estimates in the API's `appsettings.json` were measured on one machine: an **NVIDIA RTX 3070 Ti Laptop GPU (8 GB)**, with each model fully loaded on the GPU in Ollama.

| Model | Wh per 1K input tokens | Wh per 1K output tokens | Output speed |
|---|---|---|---|
| `phi4-mini` | 0.012 | 0.31 | about 95 tokens/s |
| `llama3.1:8b` | 0.014 | 0.53 | about 58 tokens/s |
| `all-minilm` | 0.004 | (embeddings only) | |

How they were measured:

- The 20 prompts in `evals/routing-prompts.json` were sent to each model twice, with a short help-desk system prompt and up to 200 output tokens.
- GPU board power was sampled every 100 ms with `nvidia-smi` during the run (about 104 to 111 W on average; about 20 W at idle).
- Energy was split between input and output tokens using the prompt and generation durations that Ollama reports, then divided by the token counts.
- The values are averages of two runs that agreed within about 3%. A first run, before the laptop GPU had ramped up, was discarded.

What they leave out: CPU, memory, power supply losses, cooling, and the embodied carbon of the hardware. They also include the GPU's idle power. Treat them as **estimates for this kind of hardware**, not facts about yours. To use your own numbers, measure the same way, or set the values in `EnergyEstimates` in the API's `appsettings.json`.

## License

[MIT](LICENSE)
