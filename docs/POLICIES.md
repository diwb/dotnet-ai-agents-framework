# Policies

The runtime enforces immutable agent configuration, provider capabilities, tool allowlists, iteration/model/tool budgets, usage budgets, timeout, cancellation and approval gates. Limits fail explicitly with a typed finish reason; capability mismatch throws before provider execution.

Hosts can compose stronger input/output and pricing policies around `AgentRuntime`. Pricing is not embedded because provider prices change.
