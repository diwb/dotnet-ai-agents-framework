using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentFramework;

public sealed class ToolRegistry(IEnumerable<IAgentTool> tools)
{
    private readonly Dictionary<string, IAgentTool> _tools =
        tools.ToDictionary(x => x.Descriptor.Name, StringComparer.Ordinal);
    public IReadOnlyList<ToolDescriptor> Describe(IEnumerable<string> allowed) =>
        allowed.Select(name => Get(name).Descriptor).ToArray();
    public IAgentTool Get(string name) => _tools.TryGetValue(name, out var tool)
        ? tool : throw new KeyNotFoundException($"Tool '{name}' is not registered.");
}

public sealed class AgentRuntime(IModelProvider provider, ToolRegistry tools,
    IMemoryStore? memory = null, IApprovalProvider? approval = null)
{
    public static readonly ActivitySource ActivitySource = new("AgentFramework");

    public async Task<ExecutionResult> RunAsync(AgentDefinition agent, string input,
        string? sessionId = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        var id = Guid.NewGuid().ToString("n");
        var started = Stopwatch.StartNew();
        using var activity = ActivitySource.StartActivity("agent.run");
        activity?.SetTag("agent.id", agent.Id);
        activity?.SetTag("execution.id", id);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(agent.Timeout < (agent.Budget.MaxDuration ?? TimeSpan.MaxValue)
            ? agent.Timeout : agent.Budget.MaxDuration!.Value);
        var ct = timeout.Token;
        var scope = $"{sessionId ?? id}:{agent.Id}";
        var history = memory is null ? [] : (await memory.LoadAsync(scope, ct)).TakeLast(50).ToList();
        history.Add(new(MessageRole.System, agent.Instructions));
        history.Add(new(MessageRole.User, input));
        var modelCalls = 0; var toolCalls = 0; var iterations = 0; long inputUnits = 0; long outputUnits = 0;
        try
        {
            while (++iterations <= agent.Budget.MaxIterations)
            {
                ct.ThrowIfCancellationRequested();
                if (++modelCalls > agent.Budget.MaxModelCalls)
                    return Result(FinishReason.BudgetExceeded, null, "Model call budget exceeded.");
                var descriptors = tools.Describe(agent.AllowedTools);
                EnsureCapabilities(provider, descriptors);
                using var modelActivity = ActivitySource.StartActivity("model.complete");
                var response = await provider.CompleteAsync(new(agent.Model, history, descriptors), ct);
                inputUnits += response.Usage.InputUnits ?? 0; outputUnits += response.Usage.OutputUnits ?? 0;
                if (agent.Budget.MaxInputUnits is long mi && inputUnits > mi ||
                    agent.Budget.MaxOutputUnits is long mo && outputUnits > mo)
                    return Result(FinishReason.BudgetExceeded, null, "Usage budget exceeded.");
                if (!string.IsNullOrEmpty(response.Content)) history.Add(new(MessageRole.Assistant, response.Content));
                if (response.FinishReason != FinishReason.ToolCalls)
                {
                    await PersistAsync();
                    return Result(response.FinishReason, response.Content, null);
                }
                foreach (var call in response.ToolCalls)
                {
                    if (++toolCalls > agent.Budget.MaxToolCalls)
                        return Result(FinishReason.BudgetExceeded, null, "Tool call budget exceeded.");
                    if (!agent.AllowedTools.Contains(call.Name))
                        return Result(FinishReason.Failed, null, $"Tool '{call.Name}' is not authorized.");
                    var tool = tools.Get(call.Name);
                    if (tool.Descriptor.Risk is ToolRisk.Mutating or ToolRisk.Critical)
                    {
                        if (approval is null) return Result(FinishReason.Failed, null, "Approval provider is required.");
                        var decision = await approval.RequestAsync(new(id, call.Name, "Risky tool invocation",
                            tool.Descriptor.Risk, Redactor.Redact(call.Arguments.GetRawText())), TimeSpan.FromSeconds(30), ct);
                        if (!decision.Approved) return Result(FinishReason.Failed, null, $"Tool rejected: {decision.Reason}");
                    }
                    using var toolActivity = ActivitySource.StartActivity("tool.execute");
                    toolActivity?.SetTag("tool.name", call.Name);
                    var result = await tool.ExecuteAsync(call.Arguments, new(id, agent.Id, new Dictionary<string, object?>()), ct);
                    history.Add(new(MessageRole.Tool, JsonSerializer.Serialize(result), call.Name, call.Id));
                    if (!result.Success) return Result(FinishReason.Failed, null, result.Error);
                }
            }
            return Result(FinishReason.BudgetExceeded, null, "Iteration budget exceeded.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Result(FinishReason.Cancelled, null, "Execution cancelled or timed out.");
        }

        ExecutionResult Result(FinishReason reason, string? output, string? error) =>
            new(id, reason, output, new(modelCalls, toolCalls, iterations, inputUnits, outputUnits),
                history, started.Elapsed, error);
        Task PersistAsync() => memory?.SaveAsync(scope, history.TakeLast(50).ToArray(), TimeSpan.FromHours(1), ct)
            ?? Task.CompletedTask;
    }

    private static void EnsureCapabilities(IModelProvider provider, IReadOnlyList<ToolDescriptor> tools)
    {
        if (tools.Count > 0 && !provider.Capabilities.HasFlag(ModelCapabilities.ToolCalling))
            throw new NotSupportedException($"Provider '{provider.Name}' does not support tool calling.");
    }
}

public sealed class InMemoryStore(int maxMessages = 100) : IMemoryStore
{
    private sealed record Entry(IReadOnlyList<AgentMessage> Messages, DateTimeOffset? Expires);
    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    public Task<IReadOnlyList<AgentMessage>> LoadAsync(string scope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_entries.TryGetValue(scope, out var entry) || entry.Expires < DateTimeOffset.UtcNow)
            return Task.FromResult<IReadOnlyList<AgentMessage>>([]);
        return Task.FromResult(entry.Messages);
    }
    public Task SaveAsync(string scope, IReadOnlyList<AgentMessage> messages, TimeSpan? ttl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _entries[scope] = new(messages.TakeLast(maxMessages).Select(m => m with { Content = Redactor.Redact(m.Content) }).ToArray(),
            ttl is null ? null : DateTimeOffset.UtcNow + ttl);
        return Task.CompletedTask;
    }
}

public static partial class Redactor
{
    [GeneratedRegex(@"(?i)(api[_-]?key|token|password)\s*[:=]\s*[^\s,;]+")]
    private static partial Regex SecretPattern();
    public static string Redact(string value) => SecretPattern().Replace(value, "$1=[REDACTED]");
}

public sealed class DeterministicApprovalProvider(bool approved) : IApprovalProvider
{
    public Task<ApprovalDecision> RequestAsync(ApprovalRequest request, TimeSpan timeout, CancellationToken cancellationToken) =>
        Task.FromResult(new ApprovalDecision(approved, approved ? "Test approval" : "Test rejection"));
}

public sealed class WorkflowState : Dictionary<string, object?>;
public sealed record WorkflowStep(string Name, Func<WorkflowState, CancellationToken, Task> Execute);
public sealed class Workflow
{
    private readonly List<WorkflowStep> _steps = [];
    public Workflow Then(string name, Func<WorkflowState, CancellationToken, Task> action)
    { _steps.Add(new(name, action)); return this; }
    public Workflow Branch(string name, Func<WorkflowState, bool> condition,
        Func<WorkflowState, CancellationToken, Task> whenTrue,
        Func<WorkflowState, CancellationToken, Task>? whenFalse = null) =>
        Then(name, (state, ct) => condition(state) ? whenTrue(state, ct) : whenFalse?.Invoke(state, ct) ?? Task.CompletedTask);
    public Workflow FanOut(string name, IEnumerable<Func<WorkflowState, CancellationToken, Task<object?>>> actions,
        string resultKey, int maxConcurrency = 4) => Then(name, async (state, ct) =>
    {
        using var gate = new SemaphoreSlim(maxConcurrency);
        var tasks = actions.Select(async action => { await gate.WaitAsync(ct); try { return await action(state, ct); } finally { gate.Release(); } });
        state[resultKey] = await Task.WhenAll(tasks);
    });
    public async Task<WorkflowState> RunAsync(WorkflowState? initial = null, CancellationToken ct = default)
    {
        var state = initial ?? new();
        foreach (var step in _steps) { using var activity = AgentRuntime.ActivitySource.StartActivity($"workflow.{step.Name}"); await step.Execute(state, ct); }
        return state;
    }
}
