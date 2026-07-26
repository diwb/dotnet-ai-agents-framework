using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace AgentFramework.ProviderTests;

public sealed class ProviderContractTests
{
    private static readonly ModelRequest Request = new("model", [new(MessageRole.User, "hello")], []);

    [Fact]
    public async Task DeterministicProviderRecordsHistoryAndUsage()
    {
        var provider = new DeterministicProvider([new(_ => true, _ => new("ok", FinishReason.Completed, [], new(7, 3)))]);
        var response = await provider.CompleteAsync(Request);
        Assert.Equal(7, response.Usage.InputUnits);
        Assert.Single(provider.ReceivedRequests);
    }

    [Fact]
    public async Task DeterministicProviderStreamsConfiguredContent()
    {
        var provider = new DeterministicProvider([new(_ => true, _ => new("one two", FinishReason.Completed, [], new(1, 2)))]);
        var chunks = new List<ModelStreamChunk>();
        await foreach (var chunk in provider.StreamAsync(Request)) chunks.Add(chunk);
        Assert.Contains(chunks, chunk => chunk.Content?.Contains("one", StringComparison.Ordinal) == true);
        Assert.Contains(chunks, chunk => chunk.Usage is not null);
    }

    [Fact]
    public async Task DeterministicProviderSupportsToolCalls()
    {
        var call = new ToolCall("1", "echo", JsonSerializer.SerializeToElement(new { }));
        var provider = new DeterministicProvider([new(_ => true, _ => new(null, FinishReason.ToolCalls, [call], new(1, 1)))]);
        Assert.Equal("echo", Assert.Single((await provider.CompleteAsync(Request)).ToolCalls).Name);
    }

    [Fact]
    public async Task OpenAiProviderMapsNeutralTransportResponse()
    {
        var transport = new FakeOpenAITransport(new("ok", [], 11, 4));
        var response = await new OpenAIProvider(transport).CompleteAsync(Request);
        Assert.Equal("ok", response.Content);
        Assert.Equal(11, response.Usage.InputUnits);
        Assert.Equal("model", transport.LastRequest!.Model);
    }

    [Fact]
    public async Task OpenAiProviderMapsToolCalls()
    {
        var call = new ToolCall("1", "weather", JsonSerializer.SerializeToElement(new { city = "SP" }));
        var response = await new OpenAIProvider(new FakeOpenAITransport(new(null, [call], 1, 1))).CompleteAsync(Request);
        Assert.Equal(FinishReason.ToolCalls, response.FinishReason);
    }

    [Fact]
    public async Task OpenAiProviderStreamsWithoutPaidCall()
    {
        var chunks = new List<ModelStreamChunk>();
        await foreach (var chunk in new OpenAIProvider(new FakeOpenAITransport(new("ok", [], 1, 1))).StreamAsync(Request))
            chunks.Add(chunk);
        Assert.Equal("stream", Assert.Single(chunks).Content);
    }

    [Fact]
    public void OpenAiOptionsRequireSecureEnvironmentConfiguration()
    {
        const string variable = "AGENTFRAMEWORK_MISSING_OPENAI_KEY";
        Environment.SetEnvironmentVariable(variable, null);
        Assert.Throws<InvalidOperationException>(() => OpenAIOptions.FromEnvironment("model", variable));
    }

    [Fact]
    public async Task OllamaAdapterMapsContractWithoutLiveService()
    {
        var json = """{"message":{"content":"local"},"prompt_eval_count":5,"eval_count":2}""";
        using var client = new HttpClient(new StubHandler(json)) { BaseAddress = new("http://localhost:11434") };
        var response = await new OllamaProvider(client, OllamaOptions.Local("test")).CompleteAsync(Request);
        Assert.Equal("local", response.Content);
        Assert.Equal(5, response.Usage.InputUnits);
    }

    [Fact]
    public async Task OllamaAdapterReportsUnavailability()
    {
        using var client = new HttpClient(new StubHandler("{}", HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new OllamaProvider(client, OllamaOptions.Local("test")).CompleteAsync(Request));
    }

    private sealed class FakeOpenAITransport(OpenAITransportResponse response) : IOpenAIChatTransport
    {
        public OpenAITransportRequest? LastRequest { get; private set; }
        public Task<OpenAITransportResponse> CompleteAsync(OpenAITransportRequest request, CancellationToken cancellationToken)
        { LastRequest = request; return Task.FromResult(response); }
        public async IAsyncEnumerable<OpenAITransportChunk> StreamAsync(OpenAITransportRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        { LastRequest = request; await Task.Yield(); yield return new("stream"); }
    }

    private sealed class StubHandler(string content, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") });
    }
}
