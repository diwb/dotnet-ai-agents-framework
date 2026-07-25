# Decisions

1. Target .NET 10 because it is the newest stable SDK present in the execution environment.
2. Keep abstractions dependency-free and represent schemas with `JsonElement`.
3. Use `ActivitySource` directly so hosts select their OpenTelemetry distribution.
4. Provide a focused deterministic and Ollama provider set; omit an unvalidated OpenAI SDK adapter.
5. Keep workflows in-process and typed enough for composition without inventing a durable DSL.
6. Never embed provider pricing because it becomes stale.
