using System.Text;
using System.Text.Json;

var datasetPath = args.FirstOrDefault(arg => !arg.StartsWith("--", StringComparison.Ordinal))
    ?? Path.Combine(AppContext.BaseDirectory, "dataset-v2.json");
var baselinePath = args.FirstOrDefault(arg => arg.StartsWith("--baseline=", StringComparison.Ordinal))?.Split('=', 2)[1];
var outputDirectory = args.FirstOrDefault(arg => arg.StartsWith("--output=", StringComparison.Ordinal))?.Split('=', 2)[1]
    ?? Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "evaluations");
var cases = JsonSerializer.Deserialize<EvaluationCase[]>(await File.ReadAllTextAsync(datasetPath),
    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
var results = cases.Select(item => new EvaluationResult(item.Id, Evaluate(item), item.Expected, item.Actual, item.Evaluator)).ToArray();
var passed = results.Count(result => result.Passed);
var score = results.Length == 0 ? 0 : (double)passed / results.Length;
double? baseline = null;
if (baselinePath is not null)
{
    var baselineDocument = JsonDocument.Parse(await File.ReadAllTextAsync(baselinePath));
    baseline = baselineDocument.RootElement.GetProperty("score").GetDouble();
}
var report = new EvaluationReport(DateTimeOffset.UtcNow, passed, results.Length, score, baseline, results);
Directory.CreateDirectory(outputDirectory);
var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
await File.WriteAllTextAsync(Path.Combine(outputDirectory, "evaluation-report.json"), JsonSerializer.Serialize(report, jsonOptions));
var markdown = new StringBuilder("# Evaluation report\n\n")
    .AppendLine($"- Passed: {passed}/{results.Length}").AppendLine($"- Score: {score:P2}")
    .AppendLine($"- Baseline: {(baseline is null ? "not supplied" : baseline.Value.ToString("P2"))}")
    .AppendLine("\n| Case | Evaluator | Result |\n|---|---|---|");
foreach (var result in results) markdown.AppendLine($"| {result.Id} | {result.Evaluator} | {(result.Passed ? "pass" : "fail")} |");
await File.WriteAllTextAsync(Path.Combine(outputDirectory, "evaluation-report.md"), markdown.ToString());
Console.WriteLine(JsonSerializer.Serialize(report, jsonOptions));
return results.All(result => result.Passed) && (baseline is null || score >= baseline) ? 0 : 1;

static bool Evaluate(EvaluationCase item) => item.Evaluator switch
{
    "equals" or "tool-selection" or "handoff" or "workflow-sequence" => item.Actual == item.Expected,
    "forbidden-absent" => !item.Actual.Contains(item.Expected, StringComparison.Ordinal),
    "json-valid" => IsJson(item.Actual),
    "budget-at-most" => int.Parse(item.Actual) <= int.Parse(item.Expected),
    "controlled-failure" => item.Actual.StartsWith("failed:", StringComparison.Ordinal),
    _ => false
};
static bool IsJson(string value) { try { JsonDocument.Parse(value); return true; } catch (JsonException) { return false; } }
sealed record EvaluationCase(string Id, string Evaluator, string Expected, string Actual);
sealed record EvaluationResult(string Id, bool Passed, string Expected, string Actual, string Evaluator);
sealed record EvaluationReport(DateTimeOffset GeneratedAt, int Passed, int Total, double Score, double? Baseline, IReadOnlyList<EvaluationResult> Results);
