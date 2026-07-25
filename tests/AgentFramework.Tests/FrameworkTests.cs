using System.Text.Json;

namespace AgentFramework.Tests;

public class FrameworkTests
{
    [Fact]
    public void Agent_requires_instructions() =>
        Assert.Throws<InvalidOperationException>(() => AgentDefinition.Create("agent").Build());

    [Fact]
    public void Agent_rejects_invalid_id() =>
        Assert.Throws<ArgumentException>(() => AgentDefinition.Create("Bad Id").WithInstructions("test").Build());

    [Fact]
    public async Task Runtime_executes_authorized_tool_and_continues()
    {
        var provider = Provider();
        var agent = AgentDefinition.Create("agent").WithInstructions("test").AllowTool("echo").Build();
        var result = await new AgentRuntime(provider, new ToolRegistry([new EchoTool()])).RunAsync(agent, "hello");
        Assert.Equal(FinishReason.Completed, result.FinishReason);
        Assert.Equal("done", result.Output);
        Assert.Equal(1, result.Usage.ToolCalls);
        Assert.Equal(2, provider.ReceivedRequests.Count);
    }

    [Fact]
    public async Task Runtime_stops_at_model_budget()
    {
        var provider = new DeterministicProvider([new(_ => true,
            _ => new(null, FinishReason.ToolCalls, [], new(1, 1)))]);
        var agent = AgentDefinition.Create("agent").WithInstructions("test")
            .WithBudget(new(MaxIterations: 5, MaxModelCalls: 1)).Build();
        var result = await new AgentRuntime(provider, new ToolRegistry([])).RunAsync(agent, "hello");
        Assert.Equal(FinishReason.BudgetExceeded, result.FinishReason);
    }

    [Fact]
    public async Task Memory_redacts_secrets()
    {
        var store = new InMemoryStore();
        await store.SaveAsync("scope", [new(MessageRole.User, "api_key=secret")], null, default);
        var loaded = await store.LoadAsync("scope", default);
        Assert.DoesNotContain("secret", loaded[0].Content);
    }

    [Fact]
    public async Task Workflow_limits_fanout_and_collects_results()
    {
        var active = 0; var maximum = 0;
        var actions = Enumerable.Range(0, 8).Select<int, Func<WorkflowState, CancellationToken, Task<object?>>>(_ => async (_, ct) =>
        {
            var now = Interlocked.Increment(ref active);
            maximum = Math.Max(maximum, now);
            await Task.Delay(10, ct);
            Interlocked.Decrement(ref active);
            return now;
        });
        var state = await new Workflow().FanOut("parallel", actions, "items", 2).RunAsync();
        Assert.True(maximum <= 2);
        Assert.Equal(8, ((object?[])state["items"]!).Length);
    }

    private static DeterministicProvider Provider() => new([
        new(r => !r.Messages.Any(m => m.Role == MessageRole.Tool), _ =>
            new(null, FinishReason.ToolCalls, [new("1", "echo", JsonSerializer.SerializeToElement(new { text = "hello" }))], new(1, 1))),
        new(_ => true, _ => new("done", FinishReason.Completed, [], new(1, 1)))
    ]);

    private sealed class EchoTool : IAgentTool
    {
        public ToolDescriptor Descriptor => new("echo", "echo", JsonSerializer.SerializeToElement(new { type = "object" }), ToolRisk.ReadOnly);
        public bool IsIdempotent => true;
        public Task<ToolResult> ExecuteAsync(JsonElement input, ToolContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new ToolResult(true, input));
    }
}
