# Threat model

## Trust boundaries

User/model content, tool arguments, provider responses and external knowledge are untrusted. The host, registered tool implementations and policy configuration are trusted administrative surfaces.

## Threats and mitigations

| Threat | Mitigation | Residual responsibility |
|---|---|---|
| Prompt injection / confused deputy | Tool allowlist, schemas, explicit instructions | Host must isolate untrusted content and authorize identity |
| Tool abuse / exfiltration | No dangerous default tools; approval for mutations | Tool implementers enforce resource-level permissions and egress |
| Secret/log leakage | Redaction before memory; no content in spans | Host configures secret stores and log sinks |
| Loops / denial of wallet | Iteration, call, duration and usage budgets | Host supplies current pricing and global quotas |
| Memory poisoning | Scope, expiry and bounds | Durable stores need provenance and tenant isolation |
| Replay / retry of mutation | Risk and idempotency metadata; no implicit retry | Hosts use idempotency keys for external effects |
| Resource exhaustion | Bounded fan-out and cancellation | Host enforces process/container quotas |
| Serialization attacks | `System.Text.Json`, typed contracts | Hosts cap payload bytes and validate domain schemas |

The framework does not promise complete prompt-injection prevention, sandbox third-party tools, authenticate users or control provider data retention.
