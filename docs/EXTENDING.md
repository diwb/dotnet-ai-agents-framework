# Extending

New providers implement `IModelProvider`, expose only verified capabilities and map usage/finish reasons explicitly. New tools implement `IAgentTool`, use a stable namespaced name, a restrictive schema, correct risk/idempotency metadata and cancellation-aware validation.

Future MCP integration should adapt discovered MCP tools into this interface without changing Core or granting blanket authorization.
