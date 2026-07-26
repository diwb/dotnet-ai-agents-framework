using System.Diagnostics;
using System.Text.Json;
using AgentFramework;

var iterations = args.Contains("--quick", StringComparer.Ordinal) ? 1_000 : 100_000;
var registry = new ToolRegistry([new NoOpTool()]);
var stopwatch = Stopwatch.StartNew();
for (var index = 0; index < iterations; index++) _ = registry.Get("noop");
stopwatch.Stop();
Console.WriteLine($"tool-registry: {iterations} operations in {stopwatch.Elapsed.TotalMilliseconds:F3} ms");
stopwatch.Restart();
for (var index = 0; index < iterations; index++) _ = Redactor.Redact("token=secret");
stopwatch.Stop();
Console.WriteLine($"redaction: {iterations} operations in {stopwatch.Elapsed.TotalMilliseconds:F3} ms");
return 0;

sealed class NoOpTool : IAgentTool
{
    public ToolDescriptor Descriptor { get; } = new("noop", "No operation", JsonSerializer.SerializeToElement(new { type = "object" }), ToolRisk.ReadOnly);
    public bool IsIdempotent => true;
    public Task<ToolResult> ExecuteAsync(JsonElement input, ToolContext context, CancellationToken cancellationToken) => Task.FromResult(new ToolResult(true, input));
}
