# Testing

The xUnit suite covers agent validation, tool continuation, budget termination, redaction and bounded fan-out. Deterministic scenarios make all tests offline and repeatable. Run `dotnet test -c Release`.

Architecture boundaries are enforced by project references: Core cannot see provider projects and Abstractions has no project/package references.
