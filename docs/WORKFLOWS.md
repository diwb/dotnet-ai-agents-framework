# Workflows

`Workflow` composes sequential steps, conditional branches and bounded fan-out/fan-in over a shared `WorkflowState`. Every step propagates cancellation and emits an activity. The research sample demonstrates plan, parallel research, review and synthesis.

Workflow state is process-local and deliberately simple. Durable or distributed execution requires an external coordinator.
