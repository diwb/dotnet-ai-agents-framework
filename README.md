# AgentFramework

Provider-agnostic .NET framework for observable, testable and policy-controlled AI agent workflows, tools, memory and evaluations.

AgentFramework keeps provider contracts separate from orchestration. It includes an offline deterministic provider, an optional Ollama adapter, typed tool boundaries, explicit budgets, approval gates, bounded memory, structured lifecycle tracing and composable workflows.

## Quick start

Requires the .NET 10 SDK. No API key is needed.

```bash
dotnet run --project samples/AgentFramework.Samples.Console -- quickstart
dotnet run --project samples/AgentFramework.Samples.Console -- research
dotnet run --project tools/AgentFramework.Evaluations
```

```csharp
var agent = AgentDefinition.Create("assistant")
    .WithInstructions("Use only authorized tools.")
    .AllowTool("calculator")
    .WithBudget(new ExecutionBudget(MaxIterations: 6))
    .Build();

var result = await runtime.RunAsync(agent, "What is 6 times 7?");
```

## Architecture

```mermaid
flowchart LR
  Host --> Core
  Core --> Abstractions
  Deterministic --> Abstractions
  Ollama --> Abstractions
  Samples --> Core
  Samples --> Deterministic
```

- `AgentFramework.Abstractions`: messages, providers, tools, approvals, budgets and agent definitions.
- `AgentFramework.Core`: runtime, allowlisted tools, bounded/redacted memory, lifecycle activities and workflows.
- `AgentFramework.Providers.Deterministic`: configurable routing, tool calls, failures, streaming and request history.
- `AgentFramework.Providers.Ollama`: local `/api/chat` adapter with timeout and cancellation.
- `AgentFramework.Evaluations`: deterministic JSON dataset runner suitable for CI.

The runtime rejects unauthorized tools, unsupported provider capabilities and exceeded budgets. Mutating or critical tools require an approval provider. Prompts and tool payloads are not attached to activities, and persisted memory is redacted.

## Ollama

Start Ollama and install a model yourself, then set `OLLAMA_MODEL` and run:

```bash
dotnet run --project samples/AgentFramework.Samples.Console -- ollama
```

The adapter intentionally advertises only the capabilities implemented by its stable contract. This repository does not download models.

## Build, test and package

```bash
dotnet restore
dotnet build -c Release --no-restore
dotnet test -c Release --no-build
dotnet format --verify-no-changes
dotnet pack -c Release --no-build -o artifacts/packages
```

See [architecture](docs/ARCHITECTURE.md), [security model](docs/THREAT_MODEL.md), [provider guide](docs/PROVIDERS.md), and [final audit](docs/FINAL_AUDIT.md).

## Status

Version 1.0.0 is a compact reference implementation intended for evaluation and extension. It is not a claim of universal prompt-injection prevention or suitability for every production environment. Hosts remain responsible for identity, secret management, network egress, durable storage and provider-specific compliance.

MIT licensed. Contributions follow [CONTRIBUTING.md](CONTRIBUTING.md). Security reports follow [SECURITY.md](SECURITY.md).
