namespace MSRulesEngine.Demo.Studio;

internal static class StudioApi
{
    public static void MapStudioApi(this WebApplication app)
    {
        var rules = app.MapGroup("/api/rules");
        rules.MapGet("", (IStudioRepository repository) => repository.Read().Rules);
        rules.MapGet("/{id:guid}", (Guid id, IStudioRepository repository) =>
            repository.Read().Rules.FirstOrDefault(rule => rule.Id == id) is { } rule
                ? Results.Ok(rule) : Missing("Rule"));
        rules.MapPost("", (RuleDefinition rule, IStudioRepository repository) => SaveRule(rule, null, repository));
        rules.MapPut("/{id:guid}", (Guid id, RuleDefinition rule, IStudioRepository repository) => SaveRule(rule, id, repository));
        rules.MapDelete("/{id:guid}", DeleteRule);

        var workflows = app.MapGroup("/api/workflows");
        workflows.MapGet("", (IStudioRepository repository) => repository.Read().Workflows);
        workflows.MapGet("/{id:guid}", (Guid id, IStudioRepository repository) =>
            FindWorkflow(id, repository.Read()) is { } workflow ? Results.Ok(workflow) : Missing("Workflow"));
        workflows.MapPost("", (WorkflowDefinition workflow, IStudioRepository repository) => SaveWorkflow(workflow, null, repository));
        workflows.MapPut("/{id:guid}", (Guid id, WorkflowDefinition workflow, IStudioRepository repository) => SaveWorkflow(workflow, id, repository));
        workflows.MapDelete("/{id:guid}", (Guid id, IStudioRepository repository) => repository.Update<IResult>(data =>
            FindWorkflow(id, data) is null
                ? new(Missing("Workflow"))
                : new(Results.NoContent(), data with { Workflows = data.Workflows.Where(workflow => workflow.Id != id).ToArray() })));
        workflows.MapPost("/validate", (WorkflowPreview workflow, IStudioRepository repository) =>
            Results.Ok(StudioValidator.Workflow(workflow, repository.Read().Rules).Report));
        workflows.MapPost("/evaluate", (DraftEvaluation request, IStudioRepository repository) =>
            request.Workflow is { } workflow
                ? StudioEvaluator.Evaluate(workflow, request.Input, request.TestCaseId, repository.Read())
                : Task.FromResult<IResult>(Results.Problem(statusCode: 400, detail: "Provide a workflow definition.")));
        workflows.MapPost("/{id:guid}/evaluate", (Guid id, SavedEvaluation request, IStudioRepository repository) =>
        {
            var snapshot = repository.Read();
            return FindWorkflow(id, snapshot) is { } workflow
                ? StudioEvaluator.Evaluate(workflow, request.Input, request.TestCaseId, snapshot)
                : Task.FromResult(Missing("Workflow"));
        });

        var cases = app.MapGroup("/api/test-cases");
        cases.MapGet("", (IStudioRepository repository) => repository.Read().TestCases);
        cases.MapGet("/{id:guid}", (Guid id, IStudioRepository repository) =>
            repository.Read().TestCases.FirstOrDefault(item => item.Id == id) is { } testCase
                ? Results.Ok(testCase) : Missing("Test case"));
        cases.MapPost("", (TestCaseDefinition testCase, IStudioRepository repository) => SaveTestCase(testCase, null, repository));
        cases.MapPut("/{id:guid}", (Guid id, TestCaseDefinition testCase, IStudioRepository repository) => SaveTestCase(testCase, id, repository));
        cases.MapDelete("/{id:guid}", (Guid id, IStudioRepository repository) => repository.Update<IResult>(data =>
            !data.TestCases.Any(item => item.Id == id)
                ? new(Missing("Test case"))
                : new(Results.NoContent(), data with { TestCases = data.TestCases.Where(item => item.Id != id).ToArray() })));
    }

    private static IResult SaveTestCase(TestCaseDefinition testCase, Guid? id, IStudioRepository repository) =>
        repository.Update<IResult>(data =>
        {
            if (id.HasValue && !data.TestCases.Any(item => item.Id == id))
                return new(Missing("Test case"));
            if (!MatchesId(testCase.Id, id))
                return new(BadId());

            var errors = StudioValidator.TestCase(testCase);
            if (errors.Count > 0)
                return new(Results.BadRequest(new ValidationReport(false, errors, [], null)));

            testCase = testCase with { Id = id ?? Guid.NewGuid() };
            TestCaseDefinition[] updated = id.HasValue
                ? data.TestCases.Select(item => item.Id == id ? testCase : item).ToArray() : [.. data.TestCases, testCase];
            return new(id.HasValue ? Results.Ok(testCase) : Results.Created($"/api/test-cases/{testCase.Id}", testCase),
                data with { TestCases = updated });
        });

    private static IResult SaveRule(RuleDefinition rule, Guid? id, IStudioRepository repository) =>
        repository.Update<IResult>(data =>
        {
            if (id.HasValue && !data.Rules.Any(item => item.Id == id))
                return new(Missing("Rule"));
            if (!MatchesId(rule.Id, id))
                return new(BadId());

            rule = rule with { Id = id ?? Guid.NewGuid() };
            var errors = StudioValidator.Rule(rule);
            if (errors.Count > 0)
                return new(Results.BadRequest(new ValidationReport(false, errors, [], null)));

            RuleDefinition[] updated = id.HasValue
                ? data.Rules.Select(item => item.Id == id ? rule : item).ToArray() : [.. data.Rules, rule];
            foreach (var workflow in data.Workflows.Where(item => item.RuleIds!.Contains(rule.Id)))
            {
                var report = StudioValidator.Workflow(workflow, updated).Report;
                if (!report.Valid)
                    return new(Results.Conflict(new
                    {
                        detail = $"This change would invalidate workflow '{workflow.Name}'.",
                        workflowId = workflow.Id,
                        report.Errors
                    }));
            }

            return new(id.HasValue ? Results.Ok(rule) : Results.Created($"/api/rules/{rule.Id}", rule),
                data with { Rules = updated });
        });

    private static IResult SaveWorkflow(WorkflowDefinition workflow, Guid? id, IStudioRepository repository) =>
        repository.Update<IResult>(data =>
        {
            if (id.HasValue && FindWorkflow(id.Value, data) is null)
                return new(Missing("Workflow"));
            if (!MatchesId(workflow.Id, id))
                return new(BadId());

            workflow = workflow with { Id = id ?? Guid.NewGuid() };
            var report = StudioValidator.Workflow(workflow, data.Rules).Report;
            if (!report.Valid)
                return new(Results.BadRequest(report));

            WorkflowDefinition[] updated = id.HasValue
                ? data.Workflows.Select(item => item.Id == id ? workflow : item).ToArray() : [.. data.Workflows, workflow];
            return new(id.HasValue ? Results.Ok(workflow) : Results.Created($"/api/workflows/{workflow.Id}", workflow),
                data with { Workflows = updated });
        });

    private static IResult DeleteRule(Guid id, IStudioRepository repository) => repository.Update<IResult>(data =>
    {
        if (!data.Rules.Any(rule => rule.Id == id))
            return new(Missing("Rule"));

        var workflows = data.Workflows.Where(workflow => workflow.RuleIds!.Contains(id))
            .Select(workflow => new { workflow.Id, workflow.Name }).ToArray();
        if (workflows.Length > 0)
            return new(Results.Conflict(new { detail = "Remove the rule from its workflows before deleting it.", workflows }));

        return new(Results.NoContent(), data with { Rules = data.Rules.Where(rule => rule.Id != id).ToArray() });
    });

    private static WorkflowDefinition? FindWorkflow(Guid id, StudioData data) =>
        data.Workflows.FirstOrDefault(workflow => workflow.Id == id);

    private static bool MatchesId(Guid supplied, Guid? route) => supplied == Guid.Empty || supplied == route;

    private static IResult BadId() =>
        Results.Problem(statusCode: 400, detail: "Omit the body identifier or match it to the route identifier.");

    private static IResult Missing(string record) =>
        Results.Problem(statusCode: 404, detail: $"{record} was not found.");
}
