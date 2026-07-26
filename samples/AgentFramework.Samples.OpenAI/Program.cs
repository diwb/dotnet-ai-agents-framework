using AgentFramework;

if (args.Contains("--validate", StringComparer.Ordinal))
{
    Console.WriteLine("OpenAI sample compiled. Set OPENAI_API_KEY to execute a paid request explicitly.");
    return 0;
}
var options = OpenAIOptions.FromEnvironment(Environment.GetEnvironmentVariable("OPENAI_MODEL") ?? "gpt-5-mini");
var provider = new OpenAIProvider(new OfficialOpenAIChatTransport(options));
var response = await provider.CompleteAsync(new(options.Model, [new(MessageRole.User, "Reply with one short sentence.")], []));
Console.WriteLine(response.Content);
return 0;
