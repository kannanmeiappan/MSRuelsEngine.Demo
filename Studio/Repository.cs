using System.Text.Json;

namespace MSRulesEngine.Demo.Studio;

public interface IStudioRepository
{
    StudioData Read();
    T Update<T>(Func<StudioData, Change<T>> update);
}

public sealed record Change<T>(T Result, StudioData? Data = null);

internal sealed class JsonStudioRepository : IStudioRepository
{
    private readonly object gate = new();
    private readonly string path;
    private StudioData data;

    public JsonStudioRepository(string path)
    {
        this.path = path;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            data = PurchaseApproval.AddFinanceExample(PurchaseApproval.Create());
            Write(data);
            return;
        }

        data = JsonSerializer.Deserialize<StudioData>(File.ReadAllBytes(path), StudioJson.Storage)
            ?? throw new InvalidDataException("The Studio data file is empty.");
        if (data.Rules is null || data.Workflows is null ||
            data.Rules.Any(rule => rule is null || rule.Id == Guid.Empty || StudioValidator.Rule(rule).Count != 0) ||
            data.Rules.Select(rule => rule.Id).Distinct().Count() != data.Rules.Length ||
            data.Workflows.Any(workflow => workflow is null || workflow.Id == Guid.Empty ||
                !StudioValidator.Workflow(workflow, data.Rules).Report.Valid) ||
            data.Workflows.Select(workflow => workflow.Id).Distinct().Count() != data.Workflows.Length ||
            data.TestCases is null ||
            data.TestCases.Any(testCase => testCase is null || testCase.Id == Guid.Empty || StudioValidator.TestCase(testCase).Count != 0) ||
            data.TestCases.Select(testCase => testCase.Id).Distinct().Count() != data.TestCases.Length)
        {
            throw new InvalidDataException("The Studio data file contains invalid definitions. Restore a valid file before restarting.");
        }

        var upgraded = PurchaseApproval.AddFinanceExample(data);
        if (upgraded != data)
        {
            Write(upgraded);
            data = upgraded;
        }
    }

    public StudioData Read()
    {
        lock (gate)
            return data;
    }

    public T Update<T>(Func<StudioData, Change<T>> update)
    {
        lock (gate)
        {
            var change = update(data);
            if (change.Data is not null)
            {
                Write(change.Data);
                data = change.Data;
            }

            return change.Result;
        }
    }

    private void Write(StudioData next)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, next, StudioJson.Storage);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
                File.Replace(temporary, path, null);
            else
                File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}

internal static class PurchaseApproval
{
    internal const string FinanceWorkflowName = "Purchase Approval · Finance Manager";

    public static StudioData Create()
    {
        RuleDefinition[] rules =
        [
            CreateRule("Auto-approve", "Purchases below 1,000.", "Auto-approve", Compare("lt", 1000)),
            CreateRule("Manager review", "Purchases from 1,000 through 10,000.", "Manager approval required",
                new Condition { Logic = "and", Children = [Compare("gte", 1000), Compare("lte", 10000)] }),
            CreateRule("Manager + finance", "Purchases above 10,000.", "Manager and Finance approval required",
                Compare("gt", 10000))
        ];
        return new StudioData(rules, [
            new WorkflowDefinition("Purchase Approval", "Route purchase requests by amount.", rules.Select(rule => rule.Id).ToArray())
            {
                Id = Guid.NewGuid()
            }
        ]);
    }

    public static StudioData AddFinanceExample(StudioData data)
    {
        if (data.DemoVersion >= 1)
            return data;

        var rule = new RuleDefinition("Manager + finance · six conditions",
            "Route purchases that meet the amount, budget, quotes, vendor, and purchase type requirements.",
            "Manager and Finance approval required", "Finance routing criteria did not match.",
            new Condition
            {
                Logic = "and",
                Children =
                [
                    NamedComparison("purchase", "Amount", "number", "gt", 10000),
                    NamedComparison("purchase", "BudgetAvailable", "boolean", "eq", true),
                    NamedComparison("purchase", "QuoteCount", "number", "gte", 2),
                    NamedComparison("vendor", "IsApproved", "boolean", "eq", true),
                    new Condition
                    {
                        Logic = "or",
                        Children =
                        [
                            NamedComparison("purchase", "Category", "string", "eq", "Capital equipment"),
                            NamedComparison("purchase", "IsCrossBorder", "boolean", "eq", true)
                        ]
                    }
                ]
            }) { Id = Guid.NewGuid() };
        var workflow = new WorkflowDefinition(FinanceWorkflowName,
            "Try a finance routing rule with six comparisons across two input groups.", [rule.Id]) { Id = Guid.NewGuid() };

        return data with
        {
            Rules = [.. data.Rules, rule],
            Workflows = [.. data.Workflows, workflow],
            TestCases =
            [
                .. data.TestCases,
                FinanceCase("Finance Manager · Capital equipment", "Capital equipment"),
                FinanceCase("Finance Manager · Domestic services", "Services")
            ],
            DemoVersion = 1
        };
    }

    private static Condition NamedComparison<T>(string group, string field, string type, string op, T value) => new()
    {
        InputGroup = group,
        Field = field,
        Type = type,
        Operator = op,
        Value = JsonSerializer.SerializeToElement(value)
    };

    private static TestCaseDefinition FinanceCase(string name, string category) =>
        new(name, JsonSerializer.SerializeToElement(new[]
        {
            new { InputRuleName = "purchase", Parameters = (object)new
            {
                Amount = 12000, BudgetAvailable = true, QuoteCount = 2, Category = category, IsCrossBorder = false
            } },
            new { InputRuleName = "vendor", Parameters = (object)new { IsApproved = true } }
        })) { Id = Guid.NewGuid() };

    private static RuleDefinition CreateRule(string name, string description, string outcome, Condition condition) =>
        new(name, description, outcome, "Conditions did not match.", condition) { Id = Guid.NewGuid() };

    private static Condition Compare(string op, decimal threshold) => new()
    {
        Field = "Amount",
        Type = "number",
        Operator = op,
        Value = JsonSerializer.SerializeToElement(threshold)
    };
}
