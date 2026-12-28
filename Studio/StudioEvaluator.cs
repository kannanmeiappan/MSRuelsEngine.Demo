using System.Text.Json;
using RulesEngine.Models;

namespace MSRulesEngine.Demo.Studio;

internal static class StudioEvaluator
{
    public static async Task<IResult> Evaluate(WorkflowDefinition definition, JsonElement input, Guid? testCaseId, StudioData data)
    {
        var compiled = StudioValidator.Workflow(definition, data.Rules);
        Guid? id = definition.Id == Guid.Empty ? null : definition.Id;
        var name = definition.Name ?? "";
        if (!compiled.Report.Valid)
            return Results.BadRequest(new EvaluationReport(id, name, [], compiled.Report.Errors));

        if (testCaseId is { } caseId)
        {
            if (input.ValueKind != JsonValueKind.Undefined)
                return Results.BadRequest(new EvaluationReport(id, name, [],
                    [new("invalid_input", "testCaseId", "Provide either sample input or a test case identifier.")]));
            var testCase = data.TestCases.FirstOrDefault(item => item.Id == caseId);
            if (testCase is null)
                return Results.NotFound(new EvaluationReport(id, name, [],
                    [new("missing_test_case", "testCaseId", "Test case was not found.")]));
            input = testCase.Input;
        }

        var payload = new InputPayload(input);
        if (payload.Errors.Count > 0)
            return Results.BadRequest(new EvaluationReport(id, name, [], payload.Errors));

        var errors = new List<Issue>();
        var parameters = new List<RuleParameter>(compiled.Fields.Length);
        foreach (var field in compiled.Fields)
        {
            var path = "input." + field.Reference;
            if (!payload.TryGet(field, out var element))
                errors.Add(new("missing_input", path, $"Provide a value for '{field.Reference}'.", field.RuleId));
            else if (!StudioValidator.TryValue(element, field.Type, out var value))
                errors.Add(new("invalid_input_type", path, $"'{field.Reference}' requires a supported {field.Type} value.", field.RuleId));
            else
                parameters.Add(new RuleParameter(field.Parameter, value));
        }

        if (errors.Count > 0)
            return Results.BadRequest(new EvaluationReport(id, name, [], errors));
        if (compiled.Rules.Length == 0)
            return Results.Ok(new EvaluationReport(id, name, [], []));

        // The engine uses ExceptionMessage for both errors and configured failure messages.
        // Keep the latter in the Studio definitions so a normal miss stays distinct.
        foreach (var rule in compiled.Engine!.Rules)
            rule.ErrorMessage = null;

        var engine = new RulesEngine.RulesEngine([compiled.Engine], new ReSettings { EnableExceptionAsErrorMessage = true });
        var definitions = compiled.Rules.ToDictionary(rule => rule.Name!, StringComparer.Ordinal);
        var results = await engine.ExecuteAllRulesAsync(name, parameters.ToArray());
        var outcome = results.Select(result =>
        {
            var rule = definitions[result.Rule.RuleName];
            var error = string.IsNullOrEmpty(result.ExceptionMessage) ? null : "The engine could not evaluate this rule.";
            var passed = result.IsSuccess && error is null;
            return new RuleEvaluation(rule.Id, result.Rule.RuleName, passed,
                error is null ? (passed ? rule.SuccessEvent : rule.ErrorMessage) : null, error);
        }).ToArray();
        var ruleErrors = outcome.Where(result => result.Error is not null)
            .Select(result => new Issue("engine_error", "condition", result.Error!, result.RuleId)).ToArray();

        return Results.Ok(new EvaluationReport(id, name, outcome, ruleErrors));
    }
}
