# Security design

The library minimizes authority: agent-specific tool allowlists, explicit schemas, risk classes, approval gates, bounded execution, cancellation, capability checks, redacted memory and content-free tracing. These controls reduce impact; they do not make untrusted model output safe.

See `THREAT_MODEL.md` for trust boundaries and residual risk.
