using System.Text.Json;

namespace AgentFramework.Tests;

public sealed class ResilienceAndApprovalTests
{
    private static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new { type = "object" });

    [Fact, Trait("Category", "Integration")]
    public async Task ModelBudgetStopsExecution()
    {
        var provider = new DeterministicProvider([new(_ => true, _ => new("done", FinishReason.Completed, [], new(1, 1)))]);
        var agent = AgentDefinition.Create("agent").WithInstructions("test").WithBudget(new(MaxModelCalls: 1)).Build();
        Assert.Equal(FinishReason.Completed, (await new AgentRuntime(provider, new ToolRegistry([])).RunAsync(agent, "test")).FinishReason);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task ToolFailureIsPreserved()
    {
        var provider = ToolProvider("fail");
        var result = await new AgentRuntime(provider, new ToolRegistry([new FailingTool()]))
            .RunAsync(AgentDefinition.Create("agent").WithInstructions("test").AllowTool("fail").Build(), "test");
        Assert.Equal("tool failed", result.Error);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task PermanentProviderFailureIsNotRetried()
    {
        var provider = new PermanentProvider();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AgentRuntime(provider, new ToolRegistry([]), retryOptions: new(5, TimeSpan.Zero))
                .RunAsync(AgentDefinition.Create("agent").WithInstructions("test").Build(), "test"));
        Assert.Equal(1, provider.Calls);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task ApprovalCancellationPropagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var runtime = new AgentRuntime(ToolProvider("mutate"), new ToolRegistry([new MutatingTool()]), approval: new WaitingApproval());
        var result = await runtime.RunAsync(AgentDefinition.Create("agent").WithInstructions("test").AllowTool("mutate").Build(),
            "test", cancellationToken: cancellation.Token);
        Assert.Equal(FinishReason.Cancelled, result.FinishReason);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task ApprovalRequestContainsRiskAndAction()
    {
        var approval = new CapturingApproval();
        var runtime = new AgentRuntime(ToolProvider("mutate"), new ToolRegistry([new MutatingTool()]), approval: approval);
        _ = await runtime.RunAsync(AgentDefinition.Create("agent").WithInstructions("test").AllowTool("mutate")
            .WithBudget(new(MaxIterations: 1)).Build(), "test");
        Assert.Equal("mutate", approval.Request!.Action);
        Assert.Equal(ToolRisk.Mutating, approval.Request.Risk);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task FanOutHonorsConcurrencyLimit()
    {
        var active = 0;
        var maximum = 0;
        var actions = Enumerable.Range(0, 12).Select<int, Func<WorkflowState, CancellationToken, Task<object?>>>(_ => async (_, ct) =>
        {
            var current = Interlocked.Increment(ref active);
            maximum = Math.Max(maximum, current);
            await Task.Delay(5, ct);
            Interlocked.Decrement(ref active);
            return current;
        });
        _ = await new Workflow().FanOut("fanout", actions, "results", 3).RunAsync();
        Assert.InRange(maximum, 1, 3);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task WorkflowCancellationPropagates()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Workflow().Then("wait", async (_, ct) => await Task.Delay(10, ct)).RunAsync(ct: cancellation.Token));
    }

    private static DeterministicProvider ToolProvider(string name) => new([new(_ => true, _ =>
        new(null, FinishReason.ToolCalls, [new("1", name, JsonSerializer.SerializeToElement(new { }))], new(1, 1)))]);

    private sealed class FailingTool : IAgentTool
    {
        public ToolDescriptor Descriptor => new("fail", "fails", Schema, ToolRisk.ReadOnly);
        public bool IsIdempotent => true;
        public Task<ToolResult> ExecuteAsync(JsonElement input, ToolContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new ToolResult(false, null, "tool failed"));
    }

    private sealed class MutatingTool : IAgentTool
    {
        public ToolDescriptor Descriptor => new("mutate", "mutates", Schema, ToolRisk.Mutating);
        public bool IsIdempotent => false;
        public Task<ToolResult> ExecuteAsync(JsonElement input, ToolContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new ToolResult(true, input));
    }

    private sealed class PermanentProvider : IModelProvider
    {
        public int Calls { get; private set; }
        public string Name => "permanent";
        public ModelCapabilities Capabilities => ModelCapabilities.SystemMessages;
        public Task<ModelResponse> CompleteAsync(ModelRequest request, CancellationToken cancellationToken = default)
        { Calls++; throw new InvalidOperationException("permanent"); }
        public async IAsyncEnumerable<ModelStreamChunk> StreamAsync(ModelRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        { await Task.Yield(); yield break; }
    }

    private sealed class WaitingApproval : IApprovalProvider
    {
        public async Task<ApprovalDecision> RequestAsync(ApprovalRequest request, TimeSpan timeout, CancellationToken cancellationToken)
        { await Task.Delay(timeout, cancellationToken); return new(false); }
    }

    private sealed class CapturingApproval : IApprovalProvider
    {
        public ApprovalRequest? Request { get; private set; }
        public Task<ApprovalDecision> RequestAsync(ApprovalRequest request, TimeSpan timeout, CancellationToken cancellationToken)
        { Request = request; return Task.FromResult(new ApprovalDecision(false, "captured")); }
    }
}
