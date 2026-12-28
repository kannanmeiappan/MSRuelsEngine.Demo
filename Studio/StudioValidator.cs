using System.Globalization;
using System.Linq.Dynamic.Core.Exceptions;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.RegularExpressions;
using RulesEngine.Exceptions;
using RulesEngine.ExpressionBuilders;
using RulesEngine.Models;

namespace MSRulesEngine.Demo.Studio;

internal sealed record InputField(string? Group, string Name, string Type, Guid RuleId)
{
    public string Reference => Group is null ? Name : $"{Group}.{Name}";

    // Length prefixes keep leaf bindings distinct even when names contain underscores.
    public string Parameter => Group is null ? "field_" + Name :
        "group_" + string.Concat(Reference.Split('.').Select(segment => $"{segment.Length}_{segment}"));
}

internal sealed record CompiledWorkflow(
    ValidationReport Report, Workflow? Engine, RuleDefinition[] Rules, InputField[] Fields);

internal static partial class StudioValidator
{
    private static readonly Dictionary<string, string> Operators = new(StringComparer.Ordinal)
    {
        ["eq"] = "==", ["ne"] = "!=", ["lt"] = "<", ["lte"] = "<=", ["gt"] = ">", ["gte"] = ">="
    };

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_]{0,39}\z", RegexOptions.CultureInvariant)]
    internal static partial Regex FieldPattern();

    public static List<Issue> Rule(RuleDefinition rule)
    {
        var errors = new List<Issue>();
        var fields = new InputFields();
        var engineRule = BuildRule(rule, errors, fields);
        if (errors.Count == 0)
            ValidateEngineExpressions([engineRule], [rule], fields.Values, errors);
        return errors;
    }

    public static List<Issue> TestCase(TestCaseDefinition testCase)
    {
        var errors = new InputPayload(testCase.Input).Errors;
        CheckText(testCase.Name, 100, "name", errors, required: true);
        return errors;
    }

    public static CompiledWorkflow Workflow(WorkflowDefinition definition, RuleDefinition[] storedRules)
    {
        var errors = new List<Issue>();
        var warnings = new List<Issue>();
        var selected = new List<RuleDefinition>();
        var engineRules = new List<Rule>();
        var fields = new InputFields();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = definition.RuleIds ?? [];
        var byId = storedRules.ToDictionary(rule => rule.Id);
        var overrides = new Dictionary<Guid, RuleDefinition>();

        CheckText(definition.Name, 100, "name", errors, required: true);
        CheckText(definition.Description, 500, "description", errors);
        if (definition.RuleIds is null)
            errors.Add(new("required", "ruleIds", "Provide a list of rule identifiers."));
        if (ids.Length > 50)
            errors.Add(new("limit", "ruleIds", "A workflow can contain up to 50 rules."));
        if (definition is WorkflowPreview { RuleOverrides: { } drafts })
        {
            if (drafts.Length > 50)
                errors.Add(new("limit", "ruleOverrides", "Provide up to 50 rule overrides."));

            var associated = ids.Take(50).ToHashSet();
            for (var index = 0; index < Math.Min(drafts.Length, 50); index++)
            {
                var draft = drafts[index];
                var path = $"ruleOverrides[{index}]";
                if (draft is null || !associated.Contains(draft.Id) || !byId.ContainsKey(draft.Id))
                    errors.Add(new("invalid_override", path, "An override must identify an associated stored rule.", draft?.Id));
                else if (!overrides.TryAdd(draft.Id, draft))
                    errors.Add(new("duplicate_override", path, "Provide at most one override per rule.", draft.Id));
            }
        }

        var seen = new HashSet<Guid>();
        for (var index = 0; index < Math.Min(ids.Length, 50); index++)
        {
            var id = ids[index];
            var path = $"ruleIds[{index}]";
            if (!seen.Add(id))
            {
                errors.Add(new("duplicate_reference", path, "A rule can appear only once in a workflow.", id));
                continue;
            }

            if (!byId.TryGetValue(id, out var stored))
            {
                errors.Add(new("missing_rule", path, "The referenced rule does not exist.", id));
                continue;
            }

            var rule = overrides.GetValueOrDefault(id, stored);
            if (rule.Name is { } name && !names.Add(name))
                errors.Add(new("duplicate_name", path, $"More than one rule is named '{name}'.", id));
            selected.Add(rule);
            engineRules.Add(BuildRule(rule, errors, fields));
        }

        if (definition.RuleIds is { Length: 0 })
            warnings.Add(new("empty_workflow", "ruleIds", "This workflow has no rules to evaluate."));

        if (errors.Count != 0)
            return new(new(false, errors, warnings, null), null, [], []);

        var engine = new Workflow { WorkflowName = definition.Name!, Rules = engineRules };
        if (engineRules.Count > 0)
        {
            ValidateEngineExpressions(engineRules, selected, fields.Values, errors);
            try
            {
                new RulesEngine.RulesEngine().AddWorkflow(engine);
            }
            catch (RuleValidationException)
            {
                errors.Add(new("engine_workflow", "ruleIds", "Microsoft RulesEngine rejected the generated workflow definition."));
            }

            if (errors.Count != 0)
                return new(new(false, errors, warnings, null), null, [], []);
        }

        var export = JsonSerializer.SerializeToElement(new
        {
            engine.WorkflowName,
            Rules = engineRules.Select(rule => new
            {
                rule.RuleName,
                rule.RuleExpressionType,
                rule.Expression,
                rule.SuccessEvent,
                rule.ErrorMessage
            })
        }, new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } });

        return new(new(true, errors, warnings, export), engine, selected.ToArray(), fields.Values.ToArray());
    }

    private static void ValidateEngineExpressions(IReadOnlyList<Rule> engineRules, IReadOnlyList<RuleDefinition> definitions,
        IEnumerable<InputField> fields, List<Issue> errors)
    {
        var parameters = fields.Select(field => Expression.Parameter(field.Type switch
        {
            "number" => typeof(decimal),
            "string" => typeof(string),
            _ => typeof(bool)
        }, field.Parameter)).ToArray();
        var parser = new RuleExpressionParser(new ReSettings { EnableExceptionAsErrorMessageForRuleExpressionParsing = true });
        for (var index = 0; index < engineRules.Count; index++)
        {
            try
            {
                parser.Parse(engineRules[index].Expression, parameters, typeof(bool));
            }
            catch (ParseException)
            {
                errors.Add(new("engine_expression", "condition",
                    "Microsoft RulesEngine could not parse the generated condition.", definitions[index].Id));
            }
        }
    }

    private static Rule BuildRule(RuleDefinition rule, List<Issue> errors, InputFields fields)
    {
        CheckText(rule.Name, 100, "name", errors, rule.Id, required: true);
        CheckText(rule.Description, 500, "description", errors, rule.Id);
        CheckText(rule.SuccessEvent, 300, "successEvent", errors, rule.Id);
        CheckText(rule.ErrorMessage, 300, "errorMessage", errors, rule.Id);
        var budget = 64;
        var expression = BuildCondition(rule.Condition, "condition", rule.Id, fields, errors, 1, ref budget);
        return new Rule
        {
            RuleName = rule.Name!,
            RuleExpressionType = RuleExpressionType.LambdaExpression,
            Expression = expression,
            SuccessEvent = rule.SuccessEvent,
            ErrorMessage = rule.ErrorMessage
        };
    }

    private static string BuildCondition(Condition? condition, string path, Guid ruleId,
        InputFields fields, List<Issue> errors, int depth, ref int budget)
    {
        string Invalid(string code, string part, string message)
        {
            errors.Add(new(code, path + part, message, ruleId));
            return "";
        }

        if (depth > 5 || --budget < 0)
            return Invalid("limit", "", "Use up to five condition levels and 64 condition nodes per rule.");
        if (condition is null)
            return Invalid("required", "", "Provide a comparison or a condition group.");

        if (condition.Logic is not null || condition.Children is not null)
        {
            if (condition.Logic is not ("and" or "or"))
                return Invalid("invalid_logic", ".logic", "Use 'and' or 'or' for a condition group.");
            if (condition.Field is not null || condition.InputGroup is not null || condition.Type is not null || condition.Operator is not null ||
                condition.Value.ValueKind != JsonValueKind.Undefined)
                return Invalid("mixed_condition", "", "A group may contain logic and children only.");
            if (condition.Children is not { Length: >= 2 and <= 12 } children)
                return Invalid("invalid_group", ".children", "A group needs between two and twelve children.");

            var expressions = new List<string>(children.Length);
            for (var index = 0; index < children.Length && budget >= 0; index++)
            {
                expressions.Add(BuildCondition(children[index], $"{path}.children[{index}]", ruleId, fields,
                    errors, depth + 1, ref budget));
            }

            return "(" + string.Join(condition.Logic == "and" ? " && " : " || ", expressions) + ")";
        }

        if (condition.InputGroup is { } group && !FieldPattern().IsMatch(group))
            return Invalid("invalid_input_group", ".inputGroup", "Start with a letter and use up to 40 letters, digits or underscores.");
        if (condition.Field is not { } field || !ValidPath(field, condition.InputGroup is not null))
            return Invalid("invalid_field", ".field", "Use a field name or, for a named input, up to five dot-separated field names.");
        if (condition.Type is not ("number" or "string" or "boolean"))
            return Invalid("invalid_type", ".type", "Use number, string or boolean.");
        if (condition.Operator is null || !Operators.TryGetValue(condition.Operator, out var symbol) ||
            (condition.Type != "number" && condition.Operator is not ("eq" or "ne")))
            return Invalid("invalid_operator", ".operator", "Choose an operator supported by the field type.");
        if (!TryValue(condition.Value, condition.Type, out var value))
            return Invalid("invalid_value", ".value", $"Provide a {condition.Type} value within the supported range.");

        var binding = new InputField(condition.InputGroup, field, condition.Type, ruleId);
        if (!fields.TryAdd(binding))
            return Invalid("field_conflict", ".field", "Use consistent spelling and types, and keep scalar fields separate from objects.");
        var literal = value switch
        {
            decimal number => FormatNumber(number),
            bool flag => flag ? "true" : "false",
            string str => Quote(str),
            _ => throw new InvalidOperationException("Unsupported condition value.")
        };
        return $"{binding.Parameter} {symbol} {literal}";
    }

    private static bool ValidPath(string path, bool nested)
    {
        if (path.Length > 204)
            return false;
        var names = path.Split('.');
        return names.Length <= (nested ? 5 : 1) && names.All(name => FieldPattern().IsMatch(name));
    }

    private static string FormatNumber(decimal number)
    {
        // RulesEngine promotes integer literals in comparisons against decimal input fields.
        if (number is >= int.MinValue and <= int.MaxValue && number == decimal.Truncate(number))
            return number.ToString("0", CultureInfo.InvariantCulture);

        return number.ToString("0.############################", CultureInfo.InvariantCulture) + "M";
    }

    private sealed class InputFields
    {
        private readonly Dictionary<string, InputField> fields = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, (string Path, bool Leaf)> paths = new(StringComparer.OrdinalIgnoreCase);

        public IEnumerable<InputField> Values => fields.Values;

        public bool TryAdd(InputField field)
        {
            var reference = field.Reference;
            if (fields.TryGetValue(reference, out var existing))
                return existing.Reference == reference && existing.Type == field.Type;

            var pending = new List<(string Path, bool Leaf)>();
            var path = reference;
            while (true)
            {
                var leaf = path == reference;
                if (paths.TryGetValue(path, out var entry) && entry != (path, leaf))
                    return false;
                pending.Add((path, leaf));
                var separator = path.LastIndexOf('.');
                if (separator < 0)
                    break;
                path = path[..separator];
            }

            fields.Add(reference, field);
            foreach (var entry in pending)
                paths.TryAdd(entry.Path, entry);

            return true;
        }
    }

    private static string Quote(string value) =>
        "\"" + string.Concat(value.Select(character => "\\u" + ((int)character).ToString("X4", CultureInfo.InvariantCulture))) + "\"";

    public static bool TryValue(JsonElement element, string type, out object? value)
    {
        value = type switch
        {
            "number" when element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out var number) => number,
            "string" when element.ValueKind == JsonValueKind.String && element.GetString() is { Length: <= 512 } str => str,
            "boolean" when element.ValueKind is JsonValueKind.True or JsonValueKind.False => element.GetBoolean(),
            _ => null
        };
        return value is not null;
    }

    private static void CheckText(string? text, int limit, string path, List<Issue> errors,
        Guid? ruleId = null, bool required = false)
    {
        if (required && string.IsNullOrWhiteSpace(text))
            errors.Add(new("required", path, "A name is required.", ruleId));
        else if (text is not null && (text.Length > limit || text.Any(char.IsControl)))
            errors.Add(new("invalid_text", path, $"Use up to {limit} characters without control characters.", ruleId));
    }
}
