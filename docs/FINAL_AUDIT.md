# Final audit

## Summary

AgentFramework 1.0.0 is a provider-agnostic .NET 10 framework for policy-controlled agents, typed tools, bounded workflows, memory, human approval, observability, structured output and deterministic evaluations. The repository is published at <https://github.com/diwb/dotnet-ai-agents-framework>.

## Architecture and implemented capabilities

- Dependency-free public contracts in `AgentFramework.Abstractions`.
- Runtime in `AgentFramework.Core` with capability checks, tool continuation, allowlists, iteration/model/tool/usage budgets, timeout, cancellation, transient-only retry and explicit failures.
- Sequential, conditional, bounded fan-out/fan-in and agent handoff workflows.
- Risk-classified tools and mandatory approval for mutating or critical operations.
- Bounded, scoped, expiring and redacted in-memory storage.
- Generic structured-output deserialization, validation and bounded repair.
- `ActivitySource` spans for execution, model, workflow step and tool plus `Meter` counters.
- Usage breakdown by agent, model and tool.

The detailed requirement-to-code mapping is in `COMPLIANCE_MATRIX.md`.

## Projects and packages

Libraries:

1. `AgentFramework.Abstractions`
2. `AgentFramework.Core`
3. `AgentFramework.Providers.Deterministic`
4. `AgentFramework.Providers.Ollama`
5. `AgentFramework.Providers.OpenAI`

Executables and validation:

1. `AgentFramework.Samples.Console`
2. `AgentFramework.Samples.OpenAI`
3. `AgentFramework.Evaluations`
4. `AgentFramework.Benchmarks`
5. `AgentFramework.Tests`
6. `AgentFramework.ProviderTests`

## Providers

- Deterministic: routed responses, configurable failures, tool calls, predictable usage, streaming and received-history capture.
- Ollama: configurable endpoint/model/timeout, cancellation, usage mapping and optional local execution. No model is downloaded automatically.
- OpenAI: official `OpenAI` SDK 2.12.0 isolated behind `IOpenAIChatTransport`; secure environment configuration, cancellation, streaming, tool calls, JSON Schema structured output and usage mapping. Tests use a fake transport and make no paid calls.

## Validation evidence

- Environment: .NET SDK 10.0.110 locally; `global.json` minimum 10.0.109 with `latestFeature`.
- Restore: passed locally and in GitHub Actions.
- Build Release: passed locally and in CI.
- Format: `dotnet format --verify-no-changes --no-restore` passed locally and in CI.
- Tests: 63 passed, 0 failed.
  - Unit: 35.
  - Integration/provider contract: 25.
  - Architecture: 3.
- Coverage:
  - Core/behavior test run line rate: 83.33%.
  - Provider contract test run line rate: 41.11%, including neutral OpenAI transport and stubbed Ollama HTTP boundaries.
- Evaluations: 8/8 passed against a 100% baseline; JSON and Markdown reports generated.
- Regression behavior: intentional regression returned exit code 1.
- Vulnerability audit: no known vulnerable packages in all 11 projects.
- CodeQL: passed.

## Samples executed

- Quick start: completed offline with two model calls, one calculator tool call and answer `42`.
- Research workflow: planner/research/review/synthesis path completed with bounded parallel research.
- Human approval: mutating catalog action requested approval and executed only after console approval.
- OpenAI: `--validate` compiled and ran without a key or paid request.
- Ollama: adapter contract validated with stubbed HTTP; live execution remains optional because no local model download is performed.
- Evaluation harness: generated JSON and Markdown.

## Benchmarks

The quick validation executed 1,000 tool-registry lookups and 1,000 redaction operations successfully. Results are environment-specific and no comparative performance claim is made.

## Package inspection

Five `.nupkg` and five `.snupkg` files were generated. Every library package contains:

- compiled assembly;
- nuspec metadata;
- README;
- MIT license expression;
- XML documentation.

Every symbol package contains a portable PDB. Deterministic build metadata is enabled. `Microsoft.SourceLink.GitHub` 8.0.0 is included privately; local sandbox builds reported empty source-control information, while clean GitHub Actions checkouts supplied repository context. Packages are attached to the GitHub Release and are not published to NuGet.org.

## GitHub

- Repository: <https://github.com/diwb/dotnet-ai-agents-framework>
- Release: <https://github.com/diwb/dotnet-ai-agents-framework/releases/tag/v1.0.0>
- CI: <https://github.com/diwb/dotnet-ai-agents-framework/actions/runs/30214734998>
- CodeQL: <https://github.com/diwb/dotnet-ai-agents-framework/actions/runs/30214734967>
- Workflows: <https://github.com/diwb/dotnet-ai-agents-framework/actions>
- Validation commit: `99b4e2e940296492fc83ecb6bcc3aa18b85a75ba`.
- Final published commit: the `v1.0.0` tag target; its full hash is reported in the release metadata and final delivery response.

## Limitations and risks

- Workflows and built-in memory are in-process, not durable or distributed.
- Pricing is host-supplied because provider prices change.
- Ollama live behavior depends on a separately installed service and model.
- OpenAI live behavior requires an explicit user-supplied key and may incur provider charges; no paid call was made during validation.
- XML files are generated, but comprehensive per-member XML prose remains an API-documentation improvement.
- Local Source Link generation is limited by sandbox source-control discovery; CI uses a clean GitHub checkout.
- CodeQL v3 and Node 20 deprecation annotations are upstream action-version maintenance items tracked by Dependabot, not analysis failures.

## Roadmap

Durable workflow/state adapters, host-provided pricing strategies, MCP adaptation in portfolio project 4, richer OpenTelemetry metric exporters and comprehensive member-level XML documentation.
