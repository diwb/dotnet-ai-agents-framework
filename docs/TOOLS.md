# Tools

Tools have stable names, JSON input schemas, risk classification, idempotency metadata and cancellation-aware handlers. The runtime exposes only agent-allowlisted descriptors and rejects calls outside that list.

Read-only, mutating and critical risk levels are distinct. Mutating and critical calls require `IApprovalProvider`; hosts should additionally validate schemas and identity at their trust boundary. Arbitrary shell, filesystem, SQL and unrestricted HTTP tools are not supplied.
