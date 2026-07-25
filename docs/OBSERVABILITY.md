# Observability

`AgentFramework` is the `ActivitySource` name. Activities cover agent runs, model calls, tools and workflow steps, tagged with execution, agent and tool identifiers. Prompt, response and arguments are excluded by default.

Applications may attach any OpenTelemetry-compatible listener/exporter. Metrics and OTLP packages are intentionally left to hosts to avoid imposing a backend.
