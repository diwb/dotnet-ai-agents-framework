# Agents

An agent is an immutable `AgentDefinition`: stable identifier, display name, system instructions, model profile, tool allowlist, timeout and execution budget. Build-time validation rejects missing instructions, invalid identifiers and nonsensical limits.

Agents do not own provider clients or mutable global state. `AgentRuntime` combines an agent with provider, tool registry, memory and approval ports for one execution. Handoff is modeled at workflow boundaries by passing typed state to a step that invokes the next agent.

```mermaid
flowchart LR
  Planner --> Researcher
  Researcher --> Reviewer
  Reviewer --> Synthesizer
  Policy -. blocks .-> Synthesizer
```
