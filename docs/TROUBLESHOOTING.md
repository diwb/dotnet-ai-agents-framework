# Troubleshooting

- `NU1301`: ensure `https://api.nuget.org/v3/index.json` is reachable.
- Ollama connection failure: start Ollama, verify the endpoint and install the configured model manually.
- Tool not authorized: register the tool and add its exact stable name to the agent.
- Budget exceeded: inspect `ExecutionUsage`; increase only the specific justified limit.
- Missing spans: attach an `ActivityListener` or OpenTelemetry provider for source `AgentFramework`.
