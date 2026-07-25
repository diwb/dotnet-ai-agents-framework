# Architecture

The public contracts contain no infrastructure dependency. Core depends only on those contracts; providers implement them independently.

```mermaid
sequenceDiagram
  participant Host
  participant Runtime
  participant Policy as Budget/authorization
  participant Provider
  participant Tool
  Host->>Runtime: Run(agent, input)
  Runtime->>Policy: Validate limits and capabilities
  Runtime->>Provider: Complete(history, allowed schemas)
  Provider-->>Runtime: Tool call
  Runtime->>Policy: Authorize and optionally approve
  Runtime->>Tool: Execute(validated arguments)
  Tool-->>Runtime: Result
  Runtime->>Provider: Continue with tool result
  Provider-->>Runtime: Final response and usage
```

Agent definitions are immutable after construction. Runtime state is execution-local. Memory and approval are injected ports. `ActivitySource` emits execution, model, workflow-step and tool spans without content.
