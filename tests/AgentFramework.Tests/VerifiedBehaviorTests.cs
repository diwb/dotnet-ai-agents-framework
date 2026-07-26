using System.Diagnostics;
using System.Text.Json;

namespace AgentFramework.Tests;

public sealed class VerifiedBehaviorTests
{
    private static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new { type = "object" });

    public static TheoryData<string, string> RedactionCases => new()
    {
        { "api_key=secret", "secret" }, { "api-key:abc", "abc" }, { "token=value", "value" },
        { "TOKEN: value", "value" }, { "password=hunter2", "hunter2" }, { "PASSWORD: pass", "pass" },
        { "prefix api_key=123 suffix", "123" }, { "token=xyz;", "xyz" }, { "password=qwerty,", "qwerty" },
        { "Api_Key=mixed", "mixed" }, { "API_KEY=upper", "upper" }, { "token = spaced", "spaced" }
    };

    [Theory, MemberData(nameof(RedactionCases)), Trait("Category", "Unit")]
    public void RedactionRemovesSecrets(string input, string secret) => Assert.DoesNotContain(secret, Redactor.Redact(input));

    public static TheoryData<string> ValidIds => new()
    {
        "agent", "agent-1", "agent_1", "a", "planner", "researcher-2", "reviewer", "synthesizer",
        "tool-agent", "agent99", "x_y", "a-b-c"
    };

    [Theory, MemberData(nameof(ValidIds)), Trait("Category", "Unit")]
    public void ValidAgentIdsBuild(string id) => Assert.Equal(id, AgentDefinition.Create(id).WithInstructions("test").Build().Id);

    public static TheoryData<string> InvalidIds => new() { "Agent", "bad id", "bad.id", "agent!", "a/b", "A_B" };

    [Theory, MemberData(nameof(InvalidIds)), Trait("Category", "Unit")]
    public void InvalidAgentIdsFail(string id) => Assert.Throws<ArgumentException>(() =>
        AgentDefinition.Create(id).WithInstructions("test").Build());

    [Theory, InlineData(0, 1, 0), InlineData(1, 0, 0), InlineData(1, 1, -1), Trait("Category", "Unit")]
    public void InvalidBudgetsFail(int iterations, int models, int tools) => Assert.Throws<ArgumentOutOfRangeException>(() =>
        AgentDefinition.Create("agent").WithInstructions("test").WithBudget(new(iterations, models, tools)).Build());

    [Fact, Trait("Category", "Unit")]
    public void RegistryResolvesTool() => Assert.Equal("echo", new ToolRegistry([new EchoTool()]).Get("echo").Descriptor.Name);

    [Fact, Trait("Category", "Unit")]
    public void RegistryRejectsMissingTool() => Assert.Throws<KeyNotFoundException>(() => new ToolRegistry([]).Get("missing"));

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeContinuesAfterToolCall()
    {
        var queue = new Queue<ModelResponse>([Tool("echo"), Done("complete")]);
        var runtime = new AgentRuntime(Provider(_ => queue.Dequeue()), new ToolRegistry([new EchoTool()]));
        Assert.Equal("complete", (await runtime.RunAsync(Agent("echo"), "test")).Output);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeRejectsUnauthorizedTool() =>
        Assert.Contains("not authorized", (await Runtime(Provider(_ => Tool("forbidden"))).RunAsync(Agent(), "test")).Error);

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeRetriesTransientFailure()
    {
        var provider = new DeterministicProvider([new(_ => true, _ => Done("ok"), 2)]);
        Assert.Equal(FinishReason.Completed,
            (await new AgentRuntime(provider, new ToolRegistry([]), retryOptions: new(3, TimeSpan.Zero)).RunAsync(Agent(), "test")).FinishReason);
        Assert.Equal(3, provider.ReceivedRequests.Count);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task StructuredOutputRepairsAndValidates()
    {
        var queue = new Queue<ModelResponse>([Done("invalid"), Done("""{"Name":"fixed"}""")]);
        var result = await new StructuredOutputProcessor(Provider(_ => queue.Dequeue()))
            .ExecuteAsync<Output>(new("m", [new(MessageRole.User, "json")], [], Schema), value => value.Name == "fixed", 1);
        Assert.Equal(1, result.RepairAttempts);
    }

    [Theory, InlineData(true, "yes"), InlineData(false, "no"), Trait("Category", "Integration")]
    public async Task WorkflowBranches(bool condition, string expected)
    {
        var state = await new Workflow().Branch("branch", _ => condition,
            (s, _) => { s["value"] = "yes"; return Task.CompletedTask; },
            (s, _) => { s["value"] = "no"; return Task.CompletedTask; }).RunAsync();
        Assert.Equal(expected, state["value"]);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task WorkflowHandoffRunsAgent()
    {
        var state = await new Workflow().Handoff("handoff", Runtime(Provider(_ => Done("handed"))),
            Agent(), _ => "input", "result").RunAsync();
        Assert.Equal("handed", ((ExecutionResult)state["result"]!).Output);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task ApprovalRejectsMutation()
    {
        var runtime = new AgentRuntime(Provider(_ => Tool("mutate")), new ToolRegistry([new EchoTool("mutate", ToolRisk.Mutating)]),
            approval: new DeterministicApprovalProvider(false));
        Assert.Contains("rejected", (await runtime.RunAsync(Agent("mutate"), "test")).Error);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task RuntimeEmitsExecutionAndModelSpans()
    {
        var names = new List<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "AgentFramework",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => names.Add(activity.OperationName)
        };
        ActivitySource.AddActivityListener(listener);
        await Runtime(Provider(_ => Done("ok"))).RunAsync(Agent(), "test");
        Assert.Contains("agent.run", names);
        Assert.Contains("model.complete", names);
    }

    [Fact, Trait("Category", "Architecture")]
    public void CoreDoesNotReferenceProviders() => Assert.DoesNotContain(
        typeof(AgentRuntime).Assembly.GetReferencedAssemblies(), item => item.Name!.Contains("Providers", StringComparison.Ordinal));

    [Fact, Trait("Category", "Architecture")]
    public void AbstractionsDoesNotReferenceInfrastructure() => Assert.DoesNotContain(
        typeof(AgentDefinition).Assembly.GetReferencedAssemblies(), item => item.Name!.StartsWith("Microsoft.Extensions", StringComparison.Ordinal));

    [Fact, Trait("Category", "Architecture")]
    public void CoreDoesNotExposeOpenAiTypes() => Assert.DoesNotContain(
        typeof(AgentRuntime).Assembly.GetExportedTypes().SelectMany(type => type.GetProperties()),
        property => property.PropertyType.Namespace?.StartsWith("OpenAI", StringComparison.Ordinal) == true);

    private static AgentDefinition Agent(string? tool = null)
    {
        var builder = AgentDefinition.Create("agent").WithInstructions("test");
        if (tool is not null) builder.AllowTool(tool);
        return builder.Build();
    }
    private static AgentRuntime Runtime(IModelProvider provider) => new(provider, new ToolRegistry([]));
    private static DeterministicProvider Provider(Func<ModelRequest, ModelResponse> response) => new([new(_ => true, response)]);
    private static ModelResponse Done(string value) => new(value, FinishReason.Completed, [], new(1, 1));
    private static ModelResponse Tool(string name) => new(null, FinishReason.ToolCalls,
        [new("1", name, JsonSerializer.SerializeToElement(new { }))], new(1, 1));
    private sealed record Output(string? Name);
    private sealed class EchoTool(string name = "echo", ToolRisk risk = ToolRisk.ReadOnly) : IAgentTool
    {
        public ToolDescriptor Descriptor => new(name, "echo", Schema, risk);
        public bool IsIdempotent => true;
        public Task<ToolResult> ExecuteAsync(JsonElement input, ToolContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new ToolResult(true, input));
    }
}
