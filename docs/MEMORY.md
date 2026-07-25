# Memory

Conversation history, workflow state and external knowledge are separate concepts. `InMemoryStore` is bounded, scoped by session/execution and agent, supports expiry and redacts common secret assignments before persistence. It is not durable and is not a vector store.

Persistent implementations should encrypt at rest, enforce tenant isolation, validate serialized size and apply domain-specific redaction.
