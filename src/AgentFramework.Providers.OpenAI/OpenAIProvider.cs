using System.Runtime.CompilerServices;
using System.Text.Json;
using OpenAI.Chat;

namespace AgentFramework;

public sealed record OpenAIOptions(string Model, string ApiKey)
{
    public static OpenAIOptions FromEnvironment(string model, string variable = "OPENAI_API_KEY")
    {
        var key = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException($"Environment variable '{variable}' is not configured.");
        return new(model, key);
    }
}

public interface IOpenAIChatTransport
{
    Task<OpenAITransportResponse> CompleteAsync(OpenAITransportRequest request, CancellationToken cancellationToken);
    IAsyncEnumerable<OpenAITransportChunk> StreamAsync(OpenAITransportRequest request, CancellationToken cancellationToken);
}

public sealed record OpenAITransportRequest(string Model, IReadOnlyList<AgentMessage> Messages,
    IReadOnlyList<ToolDescriptor> Tools, JsonElement? OutputSchema);
public sealed record OpenAITransportResponse(string? Content, IReadOnlyList<ToolCall> ToolCalls,
    long? InputTokens, long? OutputTokens);
public sealed record OpenAITransportChunk(string? Content, ModelUsage? Usage = null);

public sealed class OpenAIProvider(IOpenAIChatTransport transport) : IModelProvider
{
    public string Name => "openai";
    public ModelCapabilities Capabilities => ModelCapabilities.Streaming | ModelCapabilities.ToolCalling |
        ModelCapabilities.StructuredOutput | ModelCapabilities.UsageReporting |
        ModelCapabilities.SystemMessages | ModelCapabilities.ParallelToolCalls;

    public async Task<ModelResponse> CompleteAsync(ModelRequest request, CancellationToken cancellationToken = default)
    {
        var response = await transport.CompleteAsync(Map(request), cancellationToken);
        return new(response.Content, response.ToolCalls.Count > 0 ? FinishReason.ToolCalls : FinishReason.Completed,
            response.ToolCalls, new(response.InputTokens, response.OutputTokens));
    }

    public async IAsyncEnumerable<ModelStreamChunk> StreamAsync(ModelRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var chunk in transport.StreamAsync(Map(request), cancellationToken))
            yield return new(chunk.Content, Usage: chunk.Usage);
    }

    private static OpenAITransportRequest Map(ModelRequest request) =>
        new(request.Model, request.Messages, request.Tools, request.OutputSchema);
}

public sealed class OfficialOpenAIChatTransport : IOpenAIChatTransport
{
    private readonly ChatClient _client;
    private readonly string _model;

    public OfficialOpenAIChatTransport(OpenAIOptions options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ApiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Model);
        _model = options.Model;
        _client = new(options.Model, options.ApiKey);
    }

    public async Task<OpenAITransportResponse> CompleteAsync(OpenAITransportRequest request, CancellationToken cancellationToken)
    {
        var completion = await _client.CompleteChatAsync(MapMessages(request.Messages), MapOptions(request), cancellationToken);
        var value = completion.Value;
        var content = string.Concat(value.Content.Select(part => part.Text));
        var calls = value.ToolCalls.Select(call => new ToolCall(call.Id, call.FunctionName,
            JsonSerializer.Deserialize<JsonElement>(call.FunctionArguments.ToString()))).ToArray();
        return new(content, calls, value.Usage?.InputTokenCount, value.Usage?.OutputTokenCount);
    }

    public async IAsyncEnumerable<OpenAITransportChunk> StreamAsync(OpenAITransportRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var update in _client.CompleteChatStreamingAsync(MapMessages(request.Messages), MapOptions(request), cancellationToken))
        {
            foreach (var part in update.ContentUpdate)
                if (!string.IsNullOrEmpty(part.Text)) yield return new(part.Text);
            if (update.Usage is not null)
                yield return new(null, new(update.Usage.InputTokenCount, update.Usage.OutputTokenCount));
        }
    }

    private static List<ChatMessage> MapMessages(IReadOnlyList<AgentMessage> messages) =>
        messages.Select<AgentMessage, ChatMessage>(message => message.Role switch
        {
            MessageRole.System => new SystemChatMessage(message.Content),
            MessageRole.User => new UserChatMessage(message.Content),
            MessageRole.Assistant => new AssistantChatMessage(message.Content),
            MessageRole.Tool => new ToolChatMessage(message.ToolCallId ?? throw new InvalidOperationException("Tool call id is required."), message.Content),
            _ => throw new ArgumentOutOfRangeException(nameof(messages))
        }).ToList();

    private static ChatCompletionOptions MapOptions(OpenAITransportRequest request)
    {
        var options = new ChatCompletionOptions { AllowParallelToolCalls = true };
        foreach (var tool in request.Tools)
            options.Tools.Add(ChatTool.CreateFunctionTool(tool.Name, tool.Description, BinaryData.FromString(tool.InputSchema.GetRawText())));
        if (request.OutputSchema is JsonElement schema)
            options.ResponseFormat = ChatResponseFormat.CreateJsonSchemaFormat("response", BinaryData.FromString(schema.GetRawText()), jsonSchemaIsStrict: true);
        return options;
    }
}
