using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AgentFramework;

public sealed class ToolRegistry(IEnumerable<IAgentTool> tools)
{
    private readonly Dictionary<string, IAgentTool> _tools = tools.ToDictionary(x => x.Descriptor.Name, StringComparer.Ordinal);
    public int Count => _tools.Count;
    public IReadOnlyList<ToolDescriptor> Describe(IEnumerable<string> allowed) => allowed.Select(name => Get(name).Descriptor).ToArray();
    public IAgentTool Get(string name) => _tools.TryGetValue(name, out var tool)
        ? tool : throw new KeyNotFoundException($"Tool '{name}' is not registered.");
}

public sealed record RetryOptions(int MaxAttempts = 3, TimeSpan? BaseDelay = null);

public sealed class AgentRuntime(
    IModelProvider provider,
    ToolRegistry tools,
    IMemoryStore? memory = null,
    IApprovalProvider? approval = null,
    RetryOptions? retryOptions = null)
{
    public static readonly ActivitySource ActivitySource = new("AgentFramework");
    public static readonly Meter Meter = new("AgentFramework");
    private static readonly Counter<long> Executions = Meter.CreateCounter<long>("agentframework.executions");
    private static readonly Counter<long> ModelCallCounter = Meter.CreateCounter<long>("agentframework.model.calls");
    private static readonly Counter<long> ToolCallCounter = Meter.CreateCounter<long>("agentframework.tool.calls");
    private static readonly Counter<long> RetryCounter = Meter.CreateCounter<long>("agentframework.retries");

    public async Task<ExecutionResult> RunAsync(
        AgentDefinition agent,
        string input,
        string? sessionId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(input);
        var executionId = Guid.NewGuid().ToString("n");
        var stopwatch = Stopwatch.StartNew();
        using var runActivity = ActivitySource.StartActivity("agent.run");
        runActivity?.SetTag("agent.id", agent.Id);
        runActivity?.SetTag("execution.id", executionId);
        Executions.Add(1);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Min(agent.Timeout, agent.Budget.MaxDuration ?? TimeSpan.MaxValue));
        var ct = timeout.Token;
        var scope = $"{sessionId ?? executionId}:{agent.Id}";
        var history = memory is null ? [] : (await memory.LoadAsync(scope, ct)).TakeLast(50).ToList();
        history.Add(new(MessageRole.System, agent.Instructions));
        history.Add(new(MessageRole.User, input));
        var modelCalls = 0;
        var toolCalls = 0;
        var iterations = 0;
        long inputUnits = 0;
        long outputUnits = 0;
        var toolUsage = new Dictionary<string, int>(StringComparer.Ordinal);

        try
        {
            while (++iterations <= agent.Budget.MaxIterations)
            {
                ct.ThrowIfCancellationRequested();
                if (++modelCalls > agent.Budget.MaxModelCalls)
                    return Result(FinishReason.BudgetExceeded, null, "Model call budget exceeded.");

                var descriptors = tools.Describe(agent.AllowedTools);
                EnsureCapabilities(descriptors);
                using var modelActivity = ActivitySource.StartActivity("model.complete");
                modelActivity?.SetTag("provider", provider.Name);
                modelActivity?.SetTag("model", agent.Model);
                var response = await CompleteWithRetryAsync(new(agent.Model, history, descriptors), ct);
                ModelCallCounter.Add(1);
                inputUnits += response.Usage.InputUnits ?? 0;
                outputUnits += response.Usage.OutputUnits ?? 0;
                if (agent.Budget.MaxInputUnits is long maxInput && inputUnits > maxInput ||
                    agent.Budget.MaxOutputUnits is long maxOutput && outputUnits > maxOutput)
                    return Result(FinishReason.BudgetExceeded, null, "Usage budget exceeded.");

                if (!string.IsNullOrEmpty(response.Content))
                    history.Add(new(MessageRole.Assistant, response.Content));
                if (response.FinishReason != FinishReason.ToolCalls)
                {
                    await PersistAsync();
                    return Result(response.FinishReason, response.Content, null);
                }
                if (response.ToolCalls.Count == 0)
                    return Result(FinishReason.Failed, null, "Provider requested tool calls without supplying any.");

                foreach (var call in response.ToolCalls)
                {
                    if (++toolCalls > agent.Budget.MaxToolCalls)
                        return Result(FinishReason.BudgetExceeded, null, "Tool call budget exceeded.");
                    if (!agent.AllowedTools.Contains(call.Name))
                        return Result(FinishReason.Failed, null, $"Tool '{call.Name}' is not authorized.");
                    var tool = tools.Get(call.Name);
                    if (tool.Descriptor.Risk is ToolRisk.Mutating or ToolRisk.Critical)
                    {
                        if (approval is null)
                            return Result(FinishReason.Failed, null, "Approval provider is required.");
                        var decision = await approval.RequestAsync(
                            new(executionId, call.Name, "Risky tool invocation", tool.Descriptor.Risk, Redactor.Redact(call.Arguments.GetRawText())),
                            TimeSpan.FromSeconds(30), ct);
                        if (!decision.Approved)
                            return Result(FinishReason.Failed, null, $"Tool rejected: {decision.Reason}");
                    }

                    using var toolActivity = ActivitySource.StartActivity("tool.execute");
                    toolActivity?.SetTag("tool.name", call.Name);
                    ToolCallCounter.Add(1);
                    toolUsage[call.Name] = toolUsage.GetValueOrDefault(call.Name) + 1;
                    var toolResult = await tool.ExecuteAsync(call.Arguments,
                        new(executionId, agent.Id, new Dictionary<string, object?>()), ct);
                    history.Add(new(MessageRole.Tool, JsonSerializer.Serialize(toolResult), call.Name, call.Id));
                    if (!toolResult.Success)
                        return Result(FinishReason.Failed, null, toolResult.Error);
                }
            }
            return Result(FinishReason.BudgetExceeded, null, "Iteration budget exceeded.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Result(FinishReason.Cancelled, null, "Execution cancelled or timed out.");
        }

        ExecutionResult Result(FinishReason reason, string? output, string? error)
        {
            var breakdown = new List<UsageEntry>
            {
                new("agent", agent.Id, modelCalls, inputUnits, outputUnits),
                new("model", agent.Model, modelCalls, inputUnits, outputUnits)
            };
            breakdown.AddRange(toolUsage.Select(pair => new UsageEntry("tool", pair.Key, pair.Value)));
            return new(executionId, reason, output,
                new(modelCalls, toolCalls, iterations, inputUnits, outputUnits),
                history, stopwatch.Elapsed, error, breakdown);
        }

        Task PersistAsync() => memory?.SaveAsync(scope, history.TakeLast(50).ToArray(), TimeSpan.FromHours(1), ct)
            ?? Task.CompletedTask;
    }

    private async Task<ModelResponse> CompleteWithRetryAsync(ModelRequest request, CancellationToken ct)
    {
        var options = retryOptions ?? new();
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await provider.CompleteAsync(request, ct);
            }
            catch (HttpRequestException) when (attempt < options.MaxAttempts)
            {
                RetryCounter.Add(1);
                var delay = options.BaseDelay ?? TimeSpan.FromMilliseconds(20);
                await Task.Delay(TimeSpan.FromMilliseconds(delay.TotalMilliseconds * Math.Pow(2, attempt - 1)), ct);
            }
        }
    }

    private void EnsureCapabilities(IReadOnlyList<ToolDescriptor> descriptors)
    {
        if (descriptors.Count > 0 && !provider.Capabilities.HasFlag(ModelCapabilities.ToolCalling))
            throw new NotSupportedException($"Provider '{provider.Name}' does not support tool calling.");
    }

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left <= right ? left : right;
}

public sealed class StructuredOutputProcessor(IModelProvider provider)
{
    public async Task<StructuredOutputResult<T>> ExecuteAsync<T>(
        ModelRequest request,
        Func<T, bool>? validate = null,
        int maxRepairs = 1,
        JsonSerializerOptions? serializerOptions = null,
        CancellationToken cancellationToken = default)
    {
        if (request.OutputSchema is null)
            throw new ArgumentException("An output schema is required.", nameof(request));
        if (!provider.Capabilities.HasFlag(ModelCapabilities.StructuredOutput))
            throw new NotSupportedException($"Provider '{provider.Name}' does not support structured output.");
        ArgumentOutOfRangeException.ThrowIfNegative(maxRepairs);
        var messages = request.Messages.ToList();
        Exception? lastError = null;
        for (var repair = 0; repair <= maxRepairs; repair++)
        {
            var response = await provider.CompleteAsync(request with { Messages = messages }, cancellationToken);
            try
            {
                var value = JsonSerializer.Deserialize<T>(response.Content ?? string.Empty, serializerOptions)
                    ?? throw new JsonException("Structured output was null.");
                if (validate is not null && !validate(value))
                    throw new JsonException("Structured output failed validation.");
                return new(value, repair);
            }
            catch (JsonException error)
            {
                lastError = error;
                if (repair == maxRepairs)
                    break;
                messages.Add(new(MessageRole.User, "Return valid JSON matching the supplied schema."));
            }
        }
        throw new JsonException($"Structured output remained invalid after {maxRepairs} repair attempt(s).", lastError);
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
        _entries[scope] = new(
            messages.TakeLast(maxMessages).Select(message => message with { Content = Redactor.Redact(message.Content) }).ToArray(),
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
    public ConcurrentQueue<(ApprovalRequest Request, ApprovalDecision Decision)> Decisions { get; } = new();

    public Task<ApprovalDecision> RequestAsync(ApprovalRequest request, TimeSpan timeout, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var decision = new ApprovalDecision(approved, approved ? "Deterministic approval" : "Deterministic rejection");
        Decisions.Enqueue((request, decision));
        return Task.FromResult(decision);
    }
}

public sealed class WorkflowState : Dictionary<string, object?>;
public sealed record WorkflowStep(string Name, Func<WorkflowState, CancellationToken, Task> Execute);

public sealed class Workflow
{
    private readonly List<WorkflowStep> _steps = [];

    public Workflow Then(string name, Func<WorkflowState, CancellationToken, Task> action)
    {
        _steps.Add(new(name, action));
        return this;
    }

    public Workflow Branch(
        string name,
        Func<WorkflowState, bool> condition,
        Func<WorkflowState, CancellationToken, Task> whenTrue,
        Func<WorkflowState, CancellationToken, Task>? whenFalse = null) =>
        Then(name, (state, ct) => condition(state)
            ? whenTrue(state, ct)
            : whenFalse?.Invoke(state, ct) ?? Task.CompletedTask);

    public Workflow FanOut(
        string name,
        IEnumerable<Func<WorkflowState, CancellationToken, Task<object?>>> actions,
        string resultKey,
        int maxConcurrency = 4) =>
        Then(name, async (state, ct) =>
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrency, 1);
            using var gate = new SemaphoreSlim(maxConcurrency);
            var tasks = actions.Select(async action =>
            {
                await gate.WaitAsync(ct);
                try { return await action(state, ct); }
                finally { gate.Release(); }
            });
            state[resultKey] = await Task.WhenAll(tasks);
        });

    public Workflow Handoff(
        string name,
        AgentRuntime runtime,
        AgentDefinition target,
        Func<WorkflowState, string> input,
        string resultKey) =>
        Then(name, async (state, ct) =>
        {
            var result = await runtime.RunAsync(target, input(state), cancellationToken: ct);
            state[resultKey] = result;
        });

    public async Task<WorkflowState> RunAsync(WorkflowState? initial = null, CancellationToken ct = default)
    {
        var state = initial ?? new();
        foreach (var step in _steps)
        {
            using var activity = AgentRuntime.ActivitySource.StartActivity($"workflow.{step.Name}");
            await step.Execute(state, ct);
        }
        return state;
    }
}
