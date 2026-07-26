using System.Collections.Immutable;
using System.Text.Json;

namespace AgentFramework;

public enum MessageRole { System, User, Assistant, Tool }
public enum FinishReason { Completed, ToolCalls, BudgetExceeded, Cancelled, Failed }
public enum ToolRisk { ReadOnly, Mutating, Critical }

[Flags]
public enum ModelCapabilities
{
    None = 0, Streaming = 1, ToolCalling = 2, StructuredOutput = 4,
    UsageReporting = 8, SystemMessages = 16, ParallelToolCalls = 32
}

public sealed record AgentMessage(MessageRole Role, string Content, string? Name = null, string? ToolCallId = null);
public sealed record ToolCall(string Id, string Name, JsonElement Arguments);
public sealed record ModelUsage(long? InputUnits, long? OutputUnits, bool Estimated = false);
public sealed record ModelRequest(
    string Model,
    IReadOnlyList<AgentMessage> Messages,
    IReadOnlyList<ToolDescriptor> Tools,
    JsonElement? OutputSchema = null,
    IReadOnlyDictionary<string, object?>? Metadata = null);
public sealed record ModelResponse(
    string? Content,
    FinishReason FinishReason,
    IReadOnlyList<ToolCall> ToolCalls,
    ModelUsage Usage);
public sealed record ModelStreamChunk(string? Content, ToolCall? ToolCall = null, ModelUsage? Usage = null);

public interface IModelProvider
{
    string Name { get; }
    ModelCapabilities Capabilities { get; }
    Task<ModelResponse> CompleteAsync(ModelRequest request, CancellationToken cancellationToken = default);
    IAsyncEnumerable<ModelStreamChunk> StreamAsync(ModelRequest request, CancellationToken cancellationToken = default);
}

public sealed record ToolDescriptor(string Name, string Description, JsonElement InputSchema, ToolRisk Risk);
public sealed record ToolContext(string ExecutionId, string AgentId, IReadOnlyDictionary<string, object?> Metadata);
public sealed record ToolResult(bool Success, JsonElement? Value, string? Error = null);

public interface IAgentTool
{
    ToolDescriptor Descriptor { get; }
    bool IsIdempotent { get; }
    Task<ToolResult> ExecuteAsync(JsonElement input, ToolContext context, CancellationToken cancellationToken);
}

public sealed record ApprovalRequest(string ExecutionId, string Action, string Reason, ToolRisk Risk, string PayloadSummary);
public sealed record ApprovalDecision(bool Approved, string? Reason = null);
public interface IApprovalProvider
{
    Task<ApprovalDecision> RequestAsync(ApprovalRequest request, TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed record ExecutionBudget(
    int MaxIterations = 12,
    int MaxModelCalls = 12,
    int MaxToolCalls = 20,
    TimeSpan? MaxDuration = null,
    long? MaxInputUnits = null,
    long? MaxOutputUnits = null,
    decimal? MaxEstimatedCost = null);

public sealed record AgentDefinition
{
    private AgentDefinition() { }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Instructions { get; init; }
    public string Model { get; init; } = "deterministic";
    public ImmutableHashSet<string> AllowedTools { get; init; } = [];
    public ExecutionBudget Budget { get; init; } = new();
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);
    public ImmutableDictionary<string, string> Metadata { get; init; } = ImmutableDictionary<string, string>.Empty;

    public static AgentBuilder Create(string id) => new(id);

    public sealed class AgentBuilder
    {
        private readonly string _id;
        private string _name;
        private string? _instructions;
        private string _model = "deterministic";
        private readonly HashSet<string> _tools = new(StringComparer.Ordinal);
        private ExecutionBudget _budget = new();
        private TimeSpan _timeout = TimeSpan.FromMinutes(2);

        internal AgentBuilder(string id)
        {
            _id = id;
            _name = id;
        }

        public AgentBuilder Named(string name) { _name = name; return this; }
        public AgentBuilder WithInstructions(string instructions) { _instructions = instructions; return this; }
        public AgentBuilder UsingModel(string model) { _model = model; return this; }
        public AgentBuilder AllowTool(string name) { _tools.Add(name); return this; }
        public AgentBuilder WithBudget(ExecutionBudget budget) { _budget = budget; return this; }
        public AgentBuilder WithTimeout(TimeSpan timeout) { _timeout = timeout; return this; }
        public AgentDefinition Build()
        {
            if (string.IsNullOrWhiteSpace(_id) || _id.Any(c => !(char.IsLower(c) || char.IsDigit(c) || c is '-' or '_')))
                throw new ArgumentException("Agent id must contain lowercase letters, digits, '-' or '_'.");
            if (string.IsNullOrWhiteSpace(_instructions)) throw new InvalidOperationException("Instructions are required.");
            if (_budget.MaxIterations < 1 || _budget.MaxModelCalls < 1 || _budget.MaxToolCalls < 0)
                throw new ArgumentOutOfRangeException(nameof(_budget), "Budget limits are invalid.");
            if (_timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(_timeout));
            return new()
            {
                Id = _id,
                Name = _name,
                Instructions = _instructions,
                Model = _model,
                AllowedTools = _tools.ToImmutableHashSet(StringComparer.Ordinal),
                Budget = _budget,
                Timeout = _timeout
            };
        }
    }
}

public sealed record ExecutionUsage(int ModelCalls, int ToolCalls, int Iterations, long? InputUnits, long? OutputUnits);
public sealed record UsageEntry(string Kind, string Name, int Calls, long? InputUnits = null, long? OutputUnits = null);
public sealed record ExecutionResult(string ExecutionId, FinishReason FinishReason, string? Output,
    ExecutionUsage Usage, IReadOnlyList<AgentMessage> History, TimeSpan Duration, string? Error = null,
    IReadOnlyList<UsageEntry>? Breakdown = null);

public sealed record StructuredOutputResult<T>(T Value, int RepairAttempts);

public interface IMemoryStore
{
    Task<IReadOnlyList<AgentMessage>> LoadAsync(string scope, CancellationToken cancellationToken);
    Task SaveAsync(string scope, IReadOnlyList<AgentMessage> messages, TimeSpan? ttl, CancellationToken cancellationToken);
}
