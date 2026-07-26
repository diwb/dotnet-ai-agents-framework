# OpenAI provider

`AgentFramework.Providers.OpenAI` uses the official `OpenAI` NuGet package version 2.12.0. `OfficialOpenAIChatTransport` maps neutral messages, tools, JSON Schema, streaming updates, finish reasons and token usage to the SDK. Core and Abstractions have no OpenAI package reference.

Credentials are accepted only through `OpenAIOptions`; the sample uses `OpenAIOptions.FromEnvironment` and never supplies a default key. Build and tests use `IOpenAIChatTransport` fakes and make no paid calls.

```powershell
$env:OPENAI_API_KEY = "..."
$env:OPENAI_MODEL = "gpt-5-mini"
dotnet run --project samples/AgentFramework.Samples.OpenAI
```

Run `--validate` to validate the sample without a key or network request.
