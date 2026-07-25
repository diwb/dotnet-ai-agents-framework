using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace AgentFramework;

public sealed record DeterministicScenario(
    Func<ModelRequest, bool> Matches,
    Func<ModelRequest, ModelResponse> Respond,
    int FailuresBeforeSuccess = 0);

public sealed class DeterministicProvider(IEnumerable<DeterministicScenario> scenarios) : IModelProvider
{
    private readonly DeterministicScenario[] _scenarios = scenarios.ToArray();
    private readonly ConcurrentDictionary<int, int> _attempts = new();
    private readonly ConcurrentQueue<ModelRequest> _requests = new();
    public string Name => "deterministic";
    public ModelCapabilities Capabilities => ModelCapabilities.Streaming | ModelCapabilities.ToolCalling |
        ModelCapabilities.StructuredOutput | ModelCapabilities.UsageReporting | ModelCapabilities.SystemMessages |
        ModelCapabilities.ParallelToolCalls;
    public IReadOnlyList<ModelRequest> ReceivedRequests => _requests.ToArray();

    public Task<ModelResponse> CompleteAsync(ModelRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Enqueue(request);
        for (var i = 0; i < _scenarios.Length; i++)
        {
            var scenario = _scenarios[i];
            if (!scenario.Matches(request)) continue;
            var attempt = _attempts.AddOrUpdate(i, 1, (_, value) => value + 1);
            if (attempt <= scenario.FailuresBeforeSuccess) throw new HttpRequestException("Configured transient failure.");
            return Task.FromResult(scenario.Respond(request));
        }
        throw new InvalidOperationException("No deterministic scenario matched the request.");
    }

    public async IAsyncEnumerable<ModelStreamChunk> StreamAsync(ModelRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await CompleteAsync(request, cancellationToken);
        if (response.Content is not null)
            foreach (var word in response.Content.Split(' '))
            { cancellationToken.ThrowIfCancellationRequested(); yield return new(word + " "); await Task.Yield(); }
        foreach (var call in response.ToolCalls) yield return new(null, call);
        yield return new(null, Usage: response.Usage);
    }
}
