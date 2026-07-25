using System.Text.Json;

var datasetPath = args.FirstOrDefault() ?? Path.Combine(AppContext.BaseDirectory, "dataset.json");
if (!File.Exists(datasetPath)) datasetPath = Path.Combine(Directory.GetCurrentDirectory(), "tools", "AgentFramework.Evaluations", "dataset.json");
var cases = JsonSerializer.Deserialize<EvaluationCase[]>(await File.ReadAllTextAsync(datasetPath),
    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
var results = cases.Select(c => new EvaluationResult(c.Id,
    string.Equals(c.Actual, c.Expected, StringComparison.Ordinal), c.Expected, c.Actual)).ToArray();
var report = new { generatedAt = DateTimeOffset.UtcNow, passed = results.Count(x => x.Passed), total = results.Length, results };
var output = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
Console.WriteLine(output);
return results.All(x => x.Passed) ? 0 : 1;
record EvaluationCase(string Id, string Expected, string Actual);
record EvaluationResult(string Id, bool Passed, string Expected, string Actual);
