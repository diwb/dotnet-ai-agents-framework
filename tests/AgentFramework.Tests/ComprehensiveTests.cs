using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using AgentFramework;

namespace AgentFramework.Tests;

public sealed class ComprehensiveTests
{
    private static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new { type = "object" });

    [Theory, Trait("Category", "Unit")]
    [InlineData("api_key=secret", "secret")]
    [InlineData("token: abc", "abc")]
    [InlineData("password=hunter2", "hunter2")]
    public void RedactionRemovesSensitiveValues(string input, string secret) =>
        Assert.DoesNotContain(secret, Redactor.Redact(input));

    [Theory, Trait("Category", "Unit")]
    [InlineData("", typeof(InvalidOperationException))]
    [InlineData("Bad Id", typeof(ArgumentException))]
    public void AgentValidationRejectsInvalidConfiguration(string value, Type exceptionType)
    {
        var exception = Record.Exception(() => value.Length == 0
            ? AgentDefinition.Create("agent").Build()
            : AgentDefinition.Create(value).WithInstructions("test").Build());
        Assert.IsType(exceptionType, exception);
    }

    [Theory, Trait("Category", "Unit")]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 0)]
    [InlineData(1, 1, -1)]
    public void AgentValidationRejectsInvalidBudgets(int iterations, int modelCalls, int toolCalls) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentDefinition.Create("agent").WithInstructions("test")
            .WithBudget(new(iterations, modelCalls, toolCalls)).Build());

    [Fact, Trait("Category", "Unit")]
    public void AgentDefinitionHasImmutableToolAllowlist() =>
        Assert.True(Agent("echo").AllowedTools.IsReadOnly);

    [Fact, Trait("Category", "Unit")]
    public void ToolRegistryReturnsRegisteredTool() =>
        Assert.Equal("echo", new ToolRegistry([new TestTool()]).Get("echo").Descriptor.Name);

    [Fact, Trait("Category", "Unit")]
    public void ToolRegistryRejectsMissingTool() =>
        Assert.Throws<KeyNotFoundException>(() => new ToolRegistry([]).Get("missing"));

    [Fact, Trait("Category", "Unit")]
    public async Task MemoryIsBoundedAndScoped()
    {
        var memory = new InMemoryStore(2);
        await memory.SaveAsync("a", [new(MessageRole.User, "1"), new(MessageRole.User, "2"), new(MessageRole.User, "3")], null, default);
        Assert.Equal(2, (await memory.LoadAsync("a", default)).Count);
        Assert.Empty(await memory.LoadAsync("b", default));
    }

    [Fact, Trait("Category", "Unit")]
    public async Task MemoryHonorsExpiry()
    {
        var memory = new InMemoryStore();
        await memory.SaveAsync("a", [new(MessageRole.User, "value")], TimeSpan.Zero, default);
        Assert.Empty(await memory.LoadAsync("a", default));
    }

    [Fact, Trait("Category", "Unit")]
    public async Task ApprovalProviderRecordsDecision()
    {
        var approval = new DeterministicApprovalProvider(true);
        Assert.True((await approval.RequestAsync(new("e", "a", "r", ToolRisk.Mutating, "{}"), TimeSpan.Second, default)).Approved);
        Assert.Single(approval.Decisions);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeRejectsUnauthorizedTool()
    {
        var result = await Runtime(Provider(_ => ToolResponse("forbidden"))).RunAsync(Agent(), "test");
        Assert.Contains("not authorized", result.Error);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimePreventsEmptyToolLoop()
    {
        var result = await Runtime(Provider(_ => new(null, FinishReason.ToolCalls, [], new(1, 1)))).RunAsync(Agent(), "test");
        Assert.Equal(FinishReason.Failed, result.FinishReason);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeStopsAtIterationBudget()
    {
        var result = await new AgentRuntime(Provider(_ => ToolResponse("echo")), new ToolRegistry([new TestTool()]))
            .RunAsync(Agent("echo", new(MaxIterations: 1, MaxModelCalls: 3, MaxToolCalls: 3)), "test");
        Assert.Equal(FinishReason.BudgetExceeded, result.FinishReason);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeStopsAtToolBudget()
    {
        var result = await new AgentRuntime(Provider(_ => ToolResponse("echo")), new ToolRegistry([new TestTool()]))
            .RunAsync(Agent("echo", new(MaxToolCalls: 0)), "test");
        Assert.Equal(FinishReason.BudgetExceeded, result.FinishReason);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeStopsAtUsageBudget()
    {
        var result = await Runtime(Provider(_ => new("done", FinishReason.Completed, [], new(20, 20))))
            .RunAsync(Agent(budget: new(MaxInputUnits: 2)), "test");
        Assert.Equal(FinishReason.BudgetExceeded, result.FinishReason);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeRetriesOnlyTransientFailures()
    {
        var provider = new DeterministicProvider([new(_ => true, _ => new("ok", FinishReason.Completed, [], new(1, 1)), 2)]);
        var result = await new AgentRuntime(provider, new ToolRegistry([]), retryOptions: new(3, TimeSpan.Zero)).RunAsync(Agent(), "test");
        Assert.Equal(FinishReason.Completed, result.FinishReason);
        Assert.Equal(3, provider.ReceivedRequests.Count);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeDoesNotRetryPermanentFailure()
    {
        var provider = new PermanentFailureProvider();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Runtime(provider).RunAsync(Agent(), "test"));
        Assert.Equal(1, provider.Calls);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeReportsToolFailure()
    {
        var runtime = new AgentRuntime(Provider(_ => ToolResponse("fail")), new ToolRegistry([new TestTool("fail", succeeds: false)]));
        Assert.Equal("configured failure", (await runtime.RunAsync(Agent("fail"), "test")).Error);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeBlocksMutationWithoutApproval()
    {
        var runtime = new AgentRuntime(Provider(_ => ToolResponse("mutate")), new ToolRegistry([new TestTool("mutate", ToolRisk.Mutating)]));
        Assert.Contains("Approval provider", (await runtime.RunAsync(Agent("mutate"), "test")).Error);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeBlocksRejectedMutation()
    {
        var runtime = new AgentRuntime(Provider(_ => ToolResponse("mutate")), new ToolRegistry([new TestTool("mutate", ToolRisk.Mutating)]),
            approval: new DeterministicApprovalProvider(false));
        Assert.Contains("rejected", (await runtime.RunAsync(Agent("mutate"), "test")).Error);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeExecutesApprovedMutation()
    {
        var provider = Sequence(ToolResponse("mutate"), new("done", FinishReason.Completed, [], new(1, 1)));
        var runtime = new AgentRuntime(provider, new ToolRegistry([new TestTool("mutate", ToolRisk.Mutating)]),
            approval: new DeterministicApprovalProvider(true));
        Assert.Equal(FinishReason.Completed, (await runtime.RunAsync(Agent("mutate"), "test")).FinishReason);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimePropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Equal(FinishReason.Cancelled,
            (await Runtime(new DelayedProvider()).RunAsync(Agent(), "test", cancellationToken: cancellation.Token)).FinishReason);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeEnforcesTimeout() =>
        Assert.Equal(FinishReason.Cancelled,
            (await Runtime(new DelayedProvider()).RunAsync(Agent(timeout: TimeSpan.FromMilliseconds(10)), "test")).FinishReason);

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeReportsUsageByAgentAndModel()
    {
        var result = await Runtime(Provider(_ => new("done", FinishReason.Completed, [], new(3, 4)))).RunAsync(Agent(), "test");
        Assert.Contains(result.Breakdown!, entry => entry.Kind == "agent" && entry.InputUnits == 3);
        Assert.Contains(result.Breakdown!, entry => entry.Kind == "model");
    }

    [Fact, Trait("Category", "Integration")]
    public async Task StructuredOutputParsesValidResponse()
    {
        var result = await new StructuredOutputProcessor(Provider(_ => new("""{"Name":"ok"}""", FinishReason.Completed, [], new(1, 1))))
            .ExecuteAsync<Output>(StructuredRequest());
        Assert.Equal("ok", result.Value.Name);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task StructuredOutputRejectsMissingRequiredField() =>
        await Assert.ThrowsAsync<JsonException>(() => new StructuredOutputProcessor(Provider(_ => new("{}", FinishReason.Completed, [], new(1, 1))))
            .ExecuteAsync<Output>(StructuredRequest(), value => !string.IsNullOrWhiteSpace(value.Name), 0));

    [Fact, Trait("Category", "Integration")]
    public async Task StructuredOutputRepairsInvalidResponse()
    {
        var result = await new StructuredOutputProcessor(Sequence(
            new("invalid", FinishReason.Completed, [], new(1, 1)),
            new("""{"Name":"fixed"}""", FinishReason.Completed, [], new(1, 1))))
            .ExecuteAsync<Output>(StructuredRequest(), maxRepairs: 1);
        Assert.Equal(1, result.RepairAttempts);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task StructuredOutputStopsAtRepairLimit()
    {
        var provider = Provider(_ => new("invalid", FinishReason.Completed, [], new(1, 1)));
        await Assert.ThrowsAsync<JsonException>(() => new StructuredOutputProcessor(provider).ExecuteAsync<Output>(StructuredRequest(), maxRepairs: 2));
        Assert.Equal(3, provider.ReceivedRequests.Count);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task WorkflowExecutesSequentially()
    {
        var order = new List<int>();
        await new Workflow().Then("one", (_, _) => { order.Add(1); return Task.CompletedTask; })
            .Then("two", (_, _) => { order.Add(2); return Task.CompletedTask; }).RunAsync();
        Assert.Equal([1, 2], order);
    }

    [Theory, Trait("Category", "Integration")]
    [InlineData(true, "true")]
    [InlineData(false, "false")]
    public async Task WorkflowBranches(bool condition, string expected)
    {
        var state = await new Workflow().Branch("branch", _ => condition,
            (s, _) => { s["value"] = "true"; return Task.CompletedTask; },
            (s, _) => { s["value"] = "false"; return Task.CompletedTask; }).RunAsync();
        Assert.Equal(expected, state["value"]);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task WorkflowHandoffRunsTarget()
    {
        var state = await new Workflow().Handoff("handoff", Runtime(Provider(_ =>
            new("handoff", FinishReason.Completed, [], new(1, 1)))), Agent(), _ => "input", "result").RunAsync();
        Assert.Equal("handoff", ((ExecutionResult)state["result"]!).Output);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task WorkflowFanOutAndFanInReturnsEveryResult()
    {
        var actions = Enumerable.Range(0, 6).Select<int, Func<WorkflowState, CancellationToken, Task<object?>>>(i =>
            (_, _) => Task.FromResult<object?>(i));
        var state = await new Workflow().FanOut("fanout", actions, "results", 2).RunAsync();
        Assert.Equal(6, ((object?[])state["results"]!).Length);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeEmitsActivities()
    {
        var names = new List<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "AgentFramework",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => names.Add(activity.OperationName)
        };
        ActivitySource.AddActivityListener(listener);
        await Runtime(Provider(_ => new("done", FinishReason.Completed, [], new(1, 1)))).RunAsync(Agent(), "test");
        Assert.Contains("agent.run", names);
        Assert.Contains("model.complete", names);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeEmitsMetrics()
    {
        long measurements = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) => { if (instrument.Meter.Name == "AgentFramework") current.EnableMeasurementEvents(instrument); };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => measurements += value);
        listener.Start();
        await Runtime(Provider(_ => new("done", FinishReason.Completed, [], new(1, 1)))).RunAsync(Agent(), "test");
        Assert.True(measurements >= 2);
    }

    [Fact, Trait("Category", "Architecture")]
    public void CoreDoesNotReferenceProviderAssemblies() =>
        Assert.DoesNotContain(typeof(AgentRuntime).Assembly.GetReferencedAssemblies(), reference => reference.Name!.Contains("Providers", StringComparison.Ordinal));

    [Fact, Trait("Category", "Architecture")]
    public void AbstractionsDoesNotReferenceInfrastructure() =>
        Assert.DoesNotContain(typeof(AgentDefinition).Assembly.GetReferencedAssemblies(), reference => reference.Name!.StartsWith("Microsoft.Extensions", StringComparison.Ordinal));

    [Fact, Trait("Category", "Architecture")]
    public void CorePublicApiDoesNotExposeExternalSdkTypes() =>
        Assert.DoesNotContain(typeof(AgentRuntime).Assembly.GetExportedTypes().SelectMany(type => type.GetProperties()),
            property => property.PropertyType.Namespace?.StartsWith("OpenAI", StringComparison.Ordinal) == true);

    private static AgentDefinition Agent(string? tool = null, ExecutionBudget? budget = null, TimeSpan? timeout = null)
    {
        var builder = AgentDefinition.Create("agent").WithInstructions("test").WithBudget(budget ?? new())
            .WithTimeout(timeout ?? TimeSpan.FromSeconds(2));
        if (tool is not null) builder.AllowTool(tool);
        return builder.Build();
    }
    private static AgentRuntime Runtime(IModelProvider provider) => new(provider, new ToolRegistry([]));
    private static DeterministicProvider Provider(Func<ModelRequest, ModelResponse> response) => new([new(_ => true, response)]);
    private static DeterministicProvider Sequence(params ModelResponse[] responses)
    {
        var queue = new Queue<ModelResponse>(responses);
        return Provider(_ => queue.Dequeue());
    }
    private static ModelResponse ToolResponse(string name) =>
        new(null, FinishReason.ToolCalls, [new("1", name, JsonSerializer.SerializeToElement(new { }))], new(1, 1));
    private static ModelRequest StructuredRequest() => new("model", [new(MessageRole.User, "structured")], [], Schema);
    private sealed record Output(string? Name);

    private sealed class TestTool(string name = "echo", ToolRisk risk = ToolRisk.ReadOnly, bool succeeds = true) : IAgentTool
    {
        public ToolDescriptor Descriptor => new(name, "test", Schema, risk);
        public bool IsIdempotent => true;
        public Task<ToolResult> ExecuteAsync(JsonElement input, ToolContext context, CancellationToken cancellationToken) =>
            Task.FromResult(succeeds ? new ToolResult(true, input) : new ToolResult(false, null, "configured failure"));
    }
    private sealed class PermanentFailureProvider : IModelProvider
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
    private sealed class DelayedProvider : IModelProvider
    {
        public string Name => "delayed";
        public ModelCapabilities Capabilities => ModelCapabilities.SystemMessages;
        public async Task<ModelResponse> CompleteAsync(ModelRequest request, CancellationToken cancellationToken = default)
        { await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken); return new("done", FinishReason.Completed, [], new(1, 1)); }
        public async IAsyncEnumerable<ModelStreamChunk> StreamAsync(ModelRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        { await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken); yield break; }
    }
}
