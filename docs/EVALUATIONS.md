# Evaluations

The local evaluation executable reads a JSON dataset, applies exact deterministic comparisons, prints a JSON report and exits non-zero on regression. The checked-in dataset covers the quick-start answer, forbidden-tool absence and expected handoff order.

Run `dotnet run --project tools/AgentFramework.Evaluations`. LLM-as-judge is outside the deterministic CI path.
