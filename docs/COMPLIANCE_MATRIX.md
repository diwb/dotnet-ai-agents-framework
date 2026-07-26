# Compliance matrix

Status reflects executable code and tests in version 1.0.0. Documentation alone is not counted as implementation.

| Required capability | Status | Code evidence | Test/sample evidence | Decision |
|---|---|---|---|---|
| Immutable validated agents | Implemented | `AgentDefinition`, `AgentBuilder` | `VerifiedBehaviorTests` agent/budget cases | Fail early on invalid configuration |
| Provider-neutral messages/capabilities | Implemented | `IModelProvider`, `ModelCapabilities` | `ProviderContractTests` | External SDK types stay in adapters |
| Runtime continuation after tools | Implemented | `AgentRuntime.RunAsync` | `RuntimeContinuesAfterToolCall`, quickstart | Bounded loop |
| Tool allowlist and risk | Implemented | `ToolRegistry`, runtime authorization | unauthorized/mutation tests | No dangerous default tools |
| Iteration/model/tool/usage budgets | Implemented | `ExecutionBudget`, runtime counters | budget and loop tests | Pricing remains host-supplied |
| Retry transient failures only | Implemented | `CompleteWithRetryAsync` | transient/permanent tests | `HttpRequestException` classified transient |
| Timeout and cancellation | Implemented | linked cancellation source | runtime/workflow/approval cancellation tests | Propagated through provider/tools |
| Sequential/branch/fan-out/fan-in | Implemented | `Workflow` | workflow and concurrency tests; research sample | In-process execution |
| Handoff | Implemented | `Workflow.Handoff` | handoff test | State carries result explicitly |
| Partial/error results | Implemented | `ExecutionResult` | tool/policy failure tests | Errors are never swallowed |
| Accounting breakdown | Implemented | `UsageEntry`, `ExecutionResult.Breakdown` | usage tests | Agent/model/tool granularity |
| Structured output | Implemented | `StructuredOutputProcessor` | valid/missing/repair/limit tests | Bounded repair |
| Human approval | Implemented | `IApprovalProvider`, runtime gate | approval tests and `approval` sample | Mutation blocked without approval |
| In-memory scoped memory | Implemented | `InMemoryStore` | scope/bounds/redaction tests | Durable stores are extension points |
| ActivitySource spans and metrics | Implemented | `AgentRuntime.ActivitySource`, `Meter` | observability tests | Content excluded from tags |
| Deterministic provider | Implemented | `DeterministicProvider` | provider contract tests | Offline default |
| Ollama provider | Implemented | `OllamaProvider` | stubbed HTTP contract tests | No automatic model download |
| OpenAI provider | Implemented | `OpenAIProvider`, `OfficialOpenAIChatTransport` | fake transport tests, optional sample | Official SDK 2.12.0 |
| Evaluation harness | Implemented | `ProgramV2.cs` | 8-case dataset, baseline, JSON/Markdown reports | CI fails on regression |
| Benchmarks | Implemented | `AgentFramework.Benchmarks` | `--quick` execution | No comparative claims |
| Architecture boundaries | Implemented | project graph | three architecture tests | Core never references providers |
| NuGet packaging | Implemented | pack metadata | final package inspection | Libraries only; symbols included |
| GitHub CI/CodeQL/Release | Implemented after publication | `.github/workflows` | workflow URLs and Release in final audit | No NuGet.org publication |
