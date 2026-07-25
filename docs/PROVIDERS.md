# Providers

`IModelProvider` exposes capabilities, completion and streaming without leaking external SDK types. Consumers must check the advertised flags.

The deterministic provider routes requests through ordered predicates and responders, records received requests, can inject failures and streams predictable chunks. Ollama uses the local chat API with configurable endpoint, model and timeout. It reports usage only when Ollama returns it and does not claim tool calling.

An OpenAI adapter is intentionally not included in this release: adding an official SDK without being able to restore and validate the current package would create an unverified public boundary. A future adapter must live in its own project, map SDK types explicitly and receive credentials only from host configuration.
