using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using MSRulesEngine.Demo.Studio;
using Xunit;

namespace Studio.Tests;

public sealed class StudioApiTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "studio-tests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RuleCrud()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var rule = await CreateRule(client, "Shipping");
        Assert.Contains(rule.Id, (await client.GetFromJsonAsync<RuleDefinition[]>("/api/rules"))!.Select(item => item.Id));

        var changed = await Read<RuleDefinition>(await client.PutAsJsonAsync("/api/rules/" + rule.Id, rule with
        {
            Name = "Standard shipping", SuccessEvent = "Use standard shipping"
        }), HttpStatusCode.OK);
        Assert.Equal("Standard shipping", changed.Name);
        Assert.Equal("Use standard shipping", (await client.GetFromJsonAsync<RuleDefinition>("/api/rules/" + rule.Id))!.SuccessEvent);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/rules/" + rule.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/rules/" + rule.Id)).StatusCode);
    }

    [Fact]
    public async Task WorkflowCrudAndReferencedRuleDeletion()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var rule = await CreateRule(client, "Domestic");
        var definition = await CreateWorkflow(client, "Shipping workflow", rule.Id);
        Assert.Contains(definition.Id, (await client.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!.Select(item => item.Id));
        Assert.Equal([rule.Id], (await client.GetFromJsonAsync<WorkflowDefinition>("/api/workflows/" + definition.Id))!.RuleIds!);

        var path = "/api/workflows/" + definition.Id;
        var rulePath = "/api/rules/" + rule.Id;
        var blocked = await Read<JsonElement>(await client.DeleteAsync(rulePath), HttpStatusCode.Conflict);
        Assert.Equal(definition.Id, blocked.GetProperty("workflows")[0].GetProperty("id").GetGuid());
        var changed = await Read<WorkflowDefinition>(await client.PutAsJsonAsync(path, definition with
        {
            Name = "Updated workflow", RuleIds = []
        }), HttpStatusCode.OK);
        Assert.Equal("Updated workflow", changed.Name);
        Assert.Empty(changed.RuleIds!);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(rulePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(path)).StatusCode);
    }

    [Fact]
    public async Task WorkflowValidationReportsReferencesNamesAndWarnings()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var rule = await CreateRule(client, "Duplicate");
        var secondRule = await CreateRule(client, "duplicate");
        var missing = Guid.NewGuid();
        var validation = await Read<ValidationReport>(await client.PostAsJsonAsync("/api/workflows/validate",
            new WorkflowDefinition("Test workflow", null, [missing, rule.Id, rule.Id, secondRule.Id])), HttpStatusCode.OK);

        Assert.False(validation.Valid);
        Assert.Null(validation.EngineWorkflow);
        Assert.Contains(validation.Errors, error => error is { Code: "missing_rule", Path: "ruleIds[0]" } && error.RuleId == missing);
        Assert.Contains(validation.Errors, error => error is { Code: "duplicate_reference" } && error.RuleId == rule.Id);
        Assert.Contains(validation.Errors, error => error is { Code: "duplicate_name" } && error.RuleId == secondRule.Id);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/workflows",
            new WorkflowDefinition("Missing rule", null, [missing]))).StatusCode);

        var empty = await Read<ValidationReport>(await client.PostAsJsonAsync("/api/workflows/validate",
            new WorkflowDefinition("Empty", null, [])), HttpStatusCode.OK);
        Assert.True(empty.Valid);
        Assert.Equal("empty_workflow", Assert.Single(empty.Warnings).Code);
    }

    [Fact]
    public async Task RuleUpdatesCannotInvalidateWorkflows()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var rule = await CreateRule(client, "Primary");
        var secondRule = await CreateRule(client, "Secondary");
        await CreateWorkflow(client, "Original", rule.Id, secondRule.Id);
        var response = await client.PutAsJsonAsync("/api/rules/" + secondRule.Id, secondRule with { Name = rule.Name });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("Secondary", (await client.GetFromJsonAsync<RuleDefinition>("/api/rules/" + secondRule.Id))!.Name);
    }

    [Theory]
    [InlineData(800, "Auto-approve")]
    [InlineData(1000, "Manager approval required")]
    [InlineData(5000, "Manager approval required")]
    [InlineData(10000, "Manager approval required")]
    [InlineData(12000, "Manager and Finance approval required")]
    public async Task PurchaseApprovalBoundaries(int amount, string outcome)
    {
        using var server = Open();
        using var client = server.CreateClient();
        var workflow = Assert.Single((await client.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!,
            item => item.Name == "Purchase Approval");
        var result = await Read<EvaluationReport>(await client.PostAsJsonAsync(
            $"/api/workflows/{workflow.Id}/evaluate", new { input = new Dictionary<string, int> { ["Amount"] = amount } }), HttpStatusCode.OK);

        Assert.Empty(result.Errors);
        Assert.Equal(workflow.Id, result.WorkflowId);
        Assert.Equal("Purchase Approval", result.WorkflowName);
        Assert.Equal(3, result.Results.Count);
        Assert.Equal(outcome, Assert.Single(result.Results, item => item.Passed).Message);
        Assert.All(result.Results.Where(item => !item.Passed), item => Assert.Equal("Conditions did not match.", item.Message));
    }

    [Fact]
    public async Task PurchaseApprovalExportsWholeNumberThresholdsAndKeepsDecimalComparisons()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var workflow = Assert.Single((await client.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!,
            item => item.Name == "Purchase Approval");
        var validation = await Read<ValidationReport>(await client.PostAsJsonAsync("/api/workflows/validate", workflow), HttpStatusCode.OK);
        Assert.True(validation.Valid);
        var firstRule = validation.EngineWorkflow!.Value.GetProperty("Rules")[0];
        Assert.Equal("field_Amount < 1000", firstRule.GetProperty("Expression").GetString());
        Assert.Equal("Auto-approve", firstRule.GetProperty("SuccessEvent").GetString());

        var input = new Dictionary<string, decimal> { ["Amount"] = 999.9999999999999999999999999m };
        var report = await Read<EvaluationReport>(await client.PostAsJsonAsync(
            $"/api/workflows/{workflow.Id}/evaluate", new { input }), HttpStatusCode.OK);
        Assert.Empty(report.Errors);
        Assert.Equal("Auto-approve", Assert.Single(report.Results, rule => rule.Passed).Message);
    }

    [Fact]
    public async Task DraftEvaluationUsesEditedRulesAndNestedGroups()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var rule = await CreateRule(client, "Shipping");
        const string region = "East \"quoted\" \\ \n 雪";
        var condition = new Condition
        {
            Logic = "or",
            Children =
            [
                new Condition { Field = "Priority", Type = "boolean", Operator = "eq", Value = JsonSerializer.SerializeToElement(true) },
                new Condition
                {
                    Logic = "and",
                    Children =
                    [
                        new Condition { Field = "Region", Type = "string", Operator = "eq", Value = JsonSerializer.SerializeToElement(region) },
                        new Condition { Field = "Weight", Type = "number", Operator = "lte", Value = JsonSerializer.SerializeToElement(-1.25m) }
                    ]
                }
            ]
        };
        var draft = new WorkflowPreview("Draft shipping", null, [rule.Id])
        {
            RuleOverrides = [rule with { Condition = condition, SuccessEvent = "Draft match" }]
        };
        var report = await Read<ValidationReport>(await client.PostAsJsonAsync("/api/workflows/validate", draft), HttpStatusCode.OK);
        Assert.True(report.Valid);
        Assert.Contains("field_Region", report.EngineWorkflow!.Value.GetProperty("Rules")[0].GetProperty("Expression").GetString());
        var input = new Dictionary<string, object> { ["Priority"] = false, ["Region"] = region, ["Weight"] = -1.25m };
        var evaluation = await Read<EvaluationReport>(await client.PostAsJsonAsync("/api/workflows/evaluate",
            new { workflow = draft, input }), HttpStatusCode.OK);
        Assert.Empty(evaluation.Errors);
        Assert.Null(evaluation.WorkflowId);
        var match = Assert.Single(evaluation.Results);
        Assert.True(match.Passed);
        Assert.Equal("Draft match", match.Message);
        Assert.Equal("number", (await client.GetFromJsonAsync<RuleDefinition>("/api/rules/" + rule.Id))!.Condition!.Type);
    }

    [Theory]
    [InlineData("{}", "missing_input")]
    [InlineData("{\"Amount\":\"800\"}", "invalid_input_type")]
    [InlineData("{\"Amount\":1e100}", "invalid_input_type")]
    [InlineData("{\"amount\":800}", "missing_input")]
    [InlineData("{\"Amount\":1,\"Amount\":2}", "duplicate_input")]
    [InlineData("[]", "invalid_input")]
    public async Task InvalidInputsReturnIssues(string input, string code)
    {
        using var server = Open();
        using var client = server.CreateClient();
        var workflow = Assert.Single((await client.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!,
            item => item.Name == "Purchase Approval");
        using var body = new StringContent("{\"input\":" + input + "}", Encoding.UTF8, "application/json");
        var response = await Read<EvaluationReport>(await client.PostAsync($"/api/workflows/{workflow.Id}/evaluate", body),
            HttpStatusCode.BadRequest);
        Assert.Empty(response.Results);
        Assert.Contains(response.Errors, item => item.Code == code);
    }

    [Fact]
    public async Task NamedPurchaseInputsResolveNestedFieldsAndPersistAsOneTestCase()
    {
        const string groupedInput = """
            [
              {"InputRuleName":"purchase","Parameters":{"Amount":800,"Currency":"CAD"}},
              {"InputRuleName":"requester","Parameters":{"Profile":{"IsActive":true},"LastUpdated":"2021-09-14T18:00:00-07:00"}}
            ]
            """;
        Guid testCaseId;
        Guid workflowId;
        using (var server = Open())
        using (var client = server.CreateClient())
        {
            var rule = await Post<RuleDefinition>(client, "/api/rules", new RuleDefinition("Auto-approve active requester",
                null, "Auto-approve", "Review request", new Condition
                {
                    Logic = "and",
                    Children =
                    [
                        new Condition { InputGroup = "purchase", Field = "Amount", Type = "number", Operator = "lt",
                            Value = JsonSerializer.SerializeToElement(1000) },
                        new Condition { InputGroup = "requester", Field = "Profile.IsActive", Type = "boolean", Operator = "eq",
                            Value = JsonSerializer.SerializeToElement(true) }
                    ]
                }));
            var workflow = await CreateWorkflow(client, "Grouped Purchase Approval", rule.Id);
            workflowId = workflow.Id;
            var input = JsonSerializer.Deserialize<JsonElement>(groupedInput);
            var saved = await Post<TestCaseDefinition>(client, "/api/test-cases", new("Active requester", input));
            testCaseId = saved.Id;
            var draft = await Read<EvaluationReport>(await client.PostAsJsonAsync("/api/workflows/evaluate",
                new { workflow, input }), HttpStatusCode.OK);
            Assert.Equal("Auto-approve", Assert.Single(draft.Results, item => item.Passed).Message);
        }

        using var reopened = Open();
        using var reloadedClient = reopened.CreateClient();
        var casePath = "/api/test-cases/" + testCaseId;
        var evaluationPath = $"/api/workflows/{workflowId}/evaluate";
        var reloaded = (await reloadedClient.GetFromJsonAsync<TestCaseDefinition>(casePath))!;
        Assert.True(JsonElement.DeepEquals(JsonSerializer.Deserialize<JsonElement>(groupedInput), reloaded.Input));
        Assert.Contains((await reloadedClient.GetFromJsonAsync<TestCaseDefinition[]>("/api/test-cases"))!,
            item => item.Id == testCaseId && item.Name == "Active requester");
        var result = await Read<EvaluationReport>(await reloadedClient.PostAsJsonAsync(evaluationPath, new { testCaseId }), HttpStatusCode.OK);
        Assert.Equal("Auto-approve", Assert.Single(result.Results, item => item.Passed).Message);

        var inactiveInput = JsonSerializer.Deserialize<JsonElement>(groupedInput.Replace("true", "false", StringComparison.Ordinal));
        var updated = await Read<TestCaseDefinition>(await reloadedClient.PutAsJsonAsync(casePath, reloaded with
        {
            Name = "Inactive requester", Input = inactiveInput
        }), HttpStatusCode.OK);
        Assert.Equal("Inactive requester", updated.Name);
        result = await Read<EvaluationReport>(await reloadedClient.PostAsJsonAsync(evaluationPath, new { testCaseId }), HttpStatusCode.OK);
        Assert.Equal("Review request", Assert.Single(result.Results).Message);
        Assert.False(Assert.Single(result.Results).Passed);
        var invalid = await Read<EvaluationReport>(await reloadedClient.PostAsJsonAsync(evaluationPath,
            new { input = JsonSerializer.Deserialize<JsonElement>("""{"purchase":{"Amount":800},"requester":{"Profile":{"IsActive":"true"}}}""") }),
            HttpStatusCode.BadRequest);
        Assert.Contains(invalid.Errors, issue => issue is { Code: "invalid_input_type", Path: "input.requester.Profile.IsActive" });
        Assert.Equal(HttpStatusCode.NoContent, (await reloadedClient.DeleteAsync(casePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reloadedClient.PostAsJsonAsync(evaluationPath, new { testCaseId })).StatusCode);
    }

    [Theory]
    [InlineData("""[{"InputRuleName":"purchase","Parameters":{}},{"InputRuleName":"Purchase","Parameters":{}}]""", "duplicate_input_group")]
    [InlineData("""[{"InputRuleName":"purchase","Parameters":{"Amount":800,"Amount":1000}}]""", "duplicate_input")]
    [InlineData("""[{"InputRuleName":"purchase","Parameters":[]}]""", "invalid_parameters")]
    public async Task TestCaseValidationRejectsAmbiguousGroupedInputs(string json, string errorCode)
    {
        using var server = Open();
        using var client = server.CreateClient();
        var input = JsonSerializer.Deserialize<JsonElement>(json);
        var response = await Read<ValidationReport>(await client.PostAsJsonAsync("/api/test-cases",
            new TestCaseDefinition("Invalid case", input)), HttpStatusCode.BadRequest);
        Assert.Contains(response.Errors, issue => issue.Code == errorCode);
    }

    [Fact]
    public async Task ExistingStoreGetsFinanceExampleOnceAndPreservesOriginalWorkflow()
    {
        WorkflowDefinition original;
        using (var server = Open())
        using (var client = server.CreateClient())
        {
            original = Assert.Single((await client.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!,
                item => item.Name == "Purchase Approval");
        }
        var file = Path.Combine(directory, "studio.json");
        var data = JsonSerializer.Deserialize<StudioData>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var legacyRules = data.Rules.Where(rule => original.RuleIds!.Contains(rule.Id)).ToArray();
        File.WriteAllText(file, JsonSerializer.Serialize(new { rules = legacyRules, workflows = new[] { original } }));

        Guid financeId;
        using (var reopened = Open())
        using (var reloaded = reopened.CreateClient())
        {
            var workflows = (await reloaded.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!;
            Assert.Equal(2, workflows.Length);
            var preserved = Assert.Single(workflows, item => item.Name == "Purchase Approval");
            Assert.Equal(original.Id, preserved.Id);
            Assert.Equal(original.RuleIds!, preserved.RuleIds!);
            financeId = Assert.Single(workflows, item => item.Name == "Purchase Approval · Finance Manager").Id;
            Assert.Equal(2, (await reloaded.GetFromJsonAsync<TestCaseDefinition[]>("/api/test-cases"))!.Length);
        }

        using var reopenedAgain = Open();
        using var secondClient = reopenedAgain.CreateClient();
        var secondLoad = (await secondClient.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!;
        Assert.Equal(2, secondLoad.Length);
        Assert.Equal(financeId, Assert.Single(secondLoad, item => item.Name == "Purchase Approval · Finance Manager").Id);
    }

    [Theory]
    [InlineData(12000, true, 2, true, "Capital equipment", false, true)]
    [InlineData(12000, true, 2, true, "Services", true, true)]
    [InlineData(12000, true, 2, true, "Services", false, false)]
    [InlineData(10000, true, 2, true, "Capital equipment", false, false)]
    [InlineData(12000, false, 2, true, "Capital equipment", false, false)]
    [InlineData(12000, true, 1, true, "Capital equipment", false, false)]
    [InlineData(12000, true, 2, false, "Capital equipment", false, false)]
    public async Task FinanceManagerRequiresAllGatesAndEitherPurchaseType(
        int amount, bool budgetAvailable, int quoteCount, bool approvedVendor, string category, bool crossBorder, bool expected)
    {
        using var server = Open();
        using var client = server.CreateClient();
        var workflow = Assert.Single((await client.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!,
            item => item.Name == "Purchase Approval · Finance Manager");
        var input = JsonSerializer.SerializeToElement(new
        {
            purchase = new { Amount = amount, BudgetAvailable = budgetAvailable, QuoteCount = quoteCount, Category = category, IsCrossBorder = crossBorder },
            vendor = new { IsApproved = approvedVendor }
        });

        var report = await Read<EvaluationReport>(await client.PostAsJsonAsync($"/api/workflows/{workflow.Id}/evaluate",
            new { input }), HttpStatusCode.OK);
        Assert.Empty(report.Errors);
        Assert.Equal(expected, Assert.Single(report.Results).Passed);
        if (expected)
            Assert.Equal("Manager and Finance approval required", Assert.Single(report.Results).Message);
    }

    [Fact]
    public async Task FinanceManagerSavedExamplesShowMatchAndMiss()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var workflow = Assert.Single((await client.GetFromJsonAsync<WorkflowDefinition[]>("/api/workflows"))!,
            item => item.Name == "Purchase Approval · Finance Manager");
        var testCases = (await client.GetFromJsonAsync<TestCaseDefinition[]>("/api/test-cases"))!;
        foreach (var (name, expected) in new[] { ("Capital equipment", true), ("Domestic services", false) })
        {
            var testCase = Assert.Single(testCases, item => item.Name == $"Finance Manager · {name}");
            var report = await Read<EvaluationReport>(await client.PostAsJsonAsync($"/api/workflows/{workflow.Id}/evaluate",
                new { testCaseId = testCase.Id }), HttpStatusCode.OK);
            Assert.Empty(report.Errors);
            Assert.Equal(expected, Assert.Single(report.Results).Passed);
        }
    }

    [Fact]
    public async Task RuleValidationRejectsUnsupportedConditionsAndUnknownProperties()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var invalid = new RuleDefinition("Invalid", null, null, null,
            new Condition { Field = "Score.Total", Type = "number", Operator = "eq", Value = JsonSerializer.SerializeToElement(1) });
        var result = await Read<ValidationReport>(await client.PostAsJsonAsync("/api/rules", invalid), HttpStatusCode.BadRequest);
        Assert.Equal("invalid_field", Assert.Single(result.Errors).Code);

        using var unexpected = new StringContent("""{"name":"Invalid","expression":"true"}""", Encoding.UTF8, "application/json");
        var problem = await Read<JsonElement>(await client.PostAsync("/api/rules", unexpected), HttpStatusCode.BadRequest);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        using var malformed = new StringContent("{", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/rules", malformed)).StatusCode);
    }

    [Fact]
    public async Task PersistenceSurvivesRestart()
    {
        Guid ruleId;
        Guid workflowId;
        using (var server = Open())
        using (var client = server.CreateClient())
        {
            ruleId = (await CreateRule(client, "Persistent rule")).Id;
            workflowId = (await CreateWorkflow(client, "Persistent workflow", ruleId)).Id;
        }

        using var reopened = Open();
        using var reopenedClient = reopened.CreateClient();
        Assert.Equal("Persistent rule", (await reopenedClient.GetFromJsonAsync<RuleDefinition>("/api/rules/" + ruleId))!.Name);
        Assert.Equal([ruleId], (await reopenedClient.GetFromJsonAsync<WorkflowDefinition>("/api/workflows/" + workflowId))!.RuleIds!);
        Assert.Equal(5, (await reopenedClient.GetFromJsonAsync<RuleDefinition[]>("/api/rules"))!.Length);
    }

    [Fact]
    public async Task ConcurrentRuleDeletionAndAssociationKeepReferencesConsistent()
    {
        using var server = Open();
        using var client = server.CreateClient();
        var rule = await CreateRule(client, "Concurrent rule");
        var add = client.PostAsJsonAsync("/api/workflows", new WorkflowDefinition("Concurrent workflow", null, [rule.Id]));
        var delete = client.DeleteAsync("/api/rules/" + rule.Id);
        var responses = await Task.WhenAll(add, delete);
        if (responses[0].StatusCode == HttpStatusCode.Created)
            Assert.Equal(HttpStatusCode.Conflict, responses[1].StatusCode);
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, responses[0].StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, responses[1].StatusCode);
        }
    }

    private WebApplicationFactory<Program> Open() => new StudioFactory(Path.Combine(directory, "studio.json"));

    private static Task<RuleDefinition> CreateRule(HttpClient client, string name) => Post<RuleDefinition>(client, "/api/rules",
        new RuleDefinition(name, null, "Matched", "No match", new Condition
        {
            Field = "Weight", Type = "number", Operator = "gt", Value = JsonSerializer.SerializeToElement(5)
        }));

    private static Task<WorkflowDefinition> CreateWorkflow(HttpClient client, string name, params Guid[] ids) =>
        Post<WorkflowDefinition>(client, "/api/workflows", new WorkflowDefinition(name, null, ids));

    private static async Task<T> Post<T>(HttpClient client, string path, T body) =>
        await Read<T>(await client.PostAsJsonAsync(path, body), HttpStatusCode.Created);

    private static async Task<T> Read<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, received {response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private sealed class StudioFactory(string path) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("Studio:StoragePath", path);
    }
}
