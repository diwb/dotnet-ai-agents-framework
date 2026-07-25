using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentFramework;

public sealed record OllamaOptions(Uri Endpoint, string Model, TimeSpan Timeout)
{
    public static OllamaOptions Local(string model) => new(new("http://localhost:11434"), model, TimeSpan.FromMinutes(2));
}

public sealed class OllamaProvider(HttpClient client, OllamaOptions options) : IModelProvider
{
    public string Name => "ollama";
    public ModelCapabilities Capabilities => ModelCapabilities.Streaming | ModelCapabilities.SystemMessages;
    public async Task<ModelResponse> CompleteAsync(ModelRequest request, CancellationToken cancellationToken = default)
    {
        if (request.Tools.Count > 0) throw new NotSupportedException("This Ollama adapter does not advertise tool calling.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(options.Timeout);
        var payload = new { model = options.Model, stream = false, messages = request.Messages.Select(m => new { role = m.Role.ToString().ToLowerInvariant(), content = m.Content }) };
        using var response = await client.PostAsJsonAsync(new Uri(options.Endpoint, "/api/chat"), payload, timeout.Token);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"Ollama returned {(int)response.StatusCode}.", null, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<OllamaResponse>(cancellationToken: timeout.Token)
            ?? throw new JsonException("Ollama returned an empty response.");
        return new(body.Message.Content, FinishReason.Completed, [], new(body.PromptEvalCount, body.EvalCount));
    }
    public async IAsyncEnumerable<ModelStreamChunk> StreamAsync(ModelRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await CompleteAsync(request, cancellationToken);
        yield return new(response.Content, Usage: response.Usage);
    }
    private sealed record OllamaMessage([property: JsonPropertyName("content")] string Content);
    private sealed record OllamaResponse(
        [property: JsonPropertyName("message")] OllamaMessage Message,
        [property: JsonPropertyName("prompt_eval_count")] long? PromptEvalCount,
        [property: JsonPropertyName("eval_count")] long? EvalCount);
}
