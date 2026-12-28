using System.Text.Json;
using System.Text.Json.Serialization;

namespace MSRulesEngine.Demo.Studio;

public sealed record RuleDefinition(
    string? Name,
    string? Description,
    string? SuccessEvent,
    string? ErrorMessage,
    Condition? Condition)
{
    public Guid Id { get; init; }
}

// A group has Logic and Children. A comparison has Field, Type, Operator and Value.
public sealed record Condition
{
    public string? Logic { get; init; }
    public Condition?[]? Children { get; init; }
    public string? Field { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InputGroup { get; init; }
    public string? Type { get; init; }
    public string? Operator { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Value { get; init; }
}

public record WorkflowDefinition(string? Name, string? Description, Guid[]? RuleIds)
{
    public Guid Id { get; init; }
}

public sealed record WorkflowPreview(string? Name, string? Description, Guid[]? RuleIds)
    : WorkflowDefinition(Name, Description, RuleIds)
{
    public RuleDefinition?[]? RuleOverrides { get; init; }
}

public sealed record SavedEvaluation(JsonElement Input, Guid? TestCaseId = null);
public sealed record DraftEvaluation(WorkflowPreview? Workflow, JsonElement Input, Guid? TestCaseId = null);
public sealed record TestCaseDefinition(string? Name, JsonElement Input)
{
    public Guid Id { get; init; }
}

public sealed record Issue(string Code, string Path, string Message, Guid? RuleId = null);

public sealed record ValidationReport(
    bool Valid, IReadOnlyList<Issue> Errors, IReadOnlyList<Issue> Warnings, JsonElement? EngineWorkflow);

public sealed record RuleEvaluation(Guid RuleId, string RuleName, bool Passed, string? Message, string? Error);
public sealed record EvaluationReport(
    Guid? WorkflowId, string WorkflowName, IReadOnlyList<RuleEvaluation> Results, IReadOnlyList<Issue> Errors);

public sealed record StudioData(RuleDefinition[] Rules, WorkflowDefinition[] Workflows)
{
    public TestCaseDefinition[] TestCases { get; init; } = [];
    public int DemoVersion { get; init; }
}

internal static class StudioJson
{
    public static void Configure(JsonSerializerOptions options)
    {
        options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
        options.MaxDepth = 32;
    }

    public static readonly JsonSerializerOptions Storage = CreateStorageOptions();

    private static JsonSerializerOptions CreateStorageOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        Configure(options);
        return options;
    }
}
