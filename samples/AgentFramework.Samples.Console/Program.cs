using System.Text.Json;
using AgentFramework;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) => { eventArgs.Cancel = true; cancellation.Cancel(); };
var command = args.FirstOrDefault()?.ToLowerInvariant() ?? "help";
if (command == "help" || command is "-h" or "--help")
{
    Console.WriteLine("AgentFramework samples\n  quickstart  Safe tool calling without an API key\n  research    Parallel multi-agent workflow\n  approval    Human approval contract demo\n  ollama      Optional local Ollama call");
    return 0;
}

var schema = JsonSerializer.SerializeToElement(new { type = "object", properties = new { expression = new { type = "string" } }, required = new[] { "expression" } });
var calculator = new CalculatorTool(schema);
var scenarios = new[]
{
    new DeterministicScenario(
        request => request.Tools.Any(t => t.Name == "calculator") && request.Messages[^1].Role == MessageRole.User && !request.Messages.Any(m => m.Role == MessageRole.Tool),
        _ => new(null, FinishReason.ToolCalls, [new("calc-1", "calculator", JsonSerializer.SerializeToElement(new { expression = "6*7" }))], new(12, 4))),
    new DeterministicScenario(
        request => request.Messages.Any(m => m.Role == MessageRole.Tool),
        _ => new("The calculated answer is 42.", FinishReason.Completed, [], new(18, 7))),
    new DeterministicScenario(_ => true,
        request => new($"Completed: {request.Messages.Last().Content}", FinishReason.Completed, [], new(10, 6)))
};
var provider = new DeterministicProvider(scenarios);
var runtime = new AgentRuntime(provider, new ToolRegistry([calculator]), new InMemoryStore(), new DeterministicApprovalProvider(true));

switch (command)
{
    case "quickstart":
        var agent = AgentDefinition.Create("assistant").Named("Assistant")
            .WithInstructions("Use the calculator for arithmetic.").AllowTool("calculator").Build();
        Print(await runtime.RunAsync(agent, "What is 6 times 7?", cancellationToken: cancellation.Token));
        break;
    case "research":
        var workflow = new Workflow()
            .Then("plan", (state, _) => { state["plan"] = new[] { "runtime", "security", "testing" }; return Task.CompletedTask; })
            .FanOut("research", Enumerable.Range(1, 3).Select<int, Func<WorkflowState, CancellationToken, Task<object?>>>(i =>
                async (_, ct) =>
                {
                    var researcher = AgentDefinition.Create($"researcher-{i}").WithInstructions("Summarize the assigned local topic.").Build();
                    return (await runtime.RunAsync(researcher, $"topic-{i}", cancellationToken: ct)).Output;
                }), "findings", maxConcurrency: 2)
            .Then("review", (state, _) => { state["reviewed"] = ((object?[])state["findings"]!).Where(x => x is not null).ToArray(); return Task.CompletedTask; })
            .Then("synthesize", (state, _) => { state["result"] = string.Join(Environment.NewLine, (object?[])state["reviewed"]!); return Task.CompletedTask; });
        var result = await workflow.RunAsync(ct: cancellation.Token);
        Console.WriteLine(result["result"]);
        break;
    case "approval":
        var decision = await new ConsoleApprovalProvider().RequestAsync(
            new("sample", "catalog.update", "Demonstrate approval", ToolRisk.Mutating, "{\"item\":\"demo\"}"),
            TimeSpan.FromMinutes(1), cancellation.Token);
        Console.WriteLine(decision.Approved ? "Approved." : "Rejected.");
        break;
    case "ollama":
        using (var client = new HttpClient())
        {
            var ollama = new OllamaProvider(client, OllamaOptions.Local(Environment.GetEnvironmentVariable("OLLAMA_MODEL") ?? "llama3.2"));
            var response = await ollama.CompleteAsync(new("local", [new(MessageRole.User, "Reply with one short sentence.")], []), cancellation.Token);
            Console.WriteLine(response.Content);
        }
        break;
    default:
        Console.Error.WriteLine($"Unknown command '{command}'. Run with --help.");
        return 2;
}
return 0;

static void Print(ExecutionResult result)
{
    Console.WriteLine($"Execution: {result.ExecutionId}");
    Console.WriteLine($"Status: {result.FinishReason}");
    Console.WriteLine($"Output: {result.Output}");
    Console.WriteLine($"Usage: {result.Usage.ModelCalls} model / {result.Usage.ToolCalls} tool calls");
}

file sealed class CalculatorTool(JsonElement schema) : IAgentTool
{
    public ToolDescriptor Descriptor => new("calculator", "Multiplies two integer operands.", schema, ToolRisk.ReadOnly);
    public bool IsIdempotent => true;
    public Task<ToolResult> ExecuteAsync(JsonElement input, ToolContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!input.TryGetProperty("expression", out var expression) || expression.GetString() != "6*7")
            return Task.FromResult(new ToolResult(false, null, "Only the demonstration expression 6*7 is allowed."));
        return Task.FromResult(new ToolResult(true, JsonSerializer.SerializeToElement(new { value = 42 })));
    }
}

file sealed class ConsoleApprovalProvider : IApprovalProvider
{
    public async Task<ApprovalDecision> RequestAsync(ApprovalRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Console.Write($"{request.Action} ({request.Risk}): {request.Reason}. Approve? [y/N] ");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        var answer = await Console.In.ReadLineAsync(cts.Token);
        return new(string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase), "Console decision");
    }
}
