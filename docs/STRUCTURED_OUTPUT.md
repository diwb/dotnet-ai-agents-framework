# Structured output

`ModelRequest.OutputSchema` carries a provider-neutral JSON schema. Providers advertise `StructuredOutput` only when implemented. Deserialization and domain validation belong at the consuming boundary; invalid JSON must produce a `JsonException`, never silent fallback.

The deterministic provider supports scripted valid and invalid responses for repair-policy tests. Automated repair should be bounded and counted as another model call.
