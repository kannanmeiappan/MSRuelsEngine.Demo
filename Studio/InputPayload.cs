using System.Text.Json;

namespace MSRulesEngine.Demo.Studio;

internal sealed class InputPayload
{
    private readonly JsonElement root;
    private readonly Dictionary<string, JsonElement> groups = new(StringComparer.Ordinal);

    public List<Issue> Errors { get; } = [];

    public InputPayload(JsonElement input)
    {
        root = input;
        if (input.ValueKind == JsonValueKind.Object)
        {
            CheckDuplicates(input, "input");
            return;
        }

        if (input.ValueKind != JsonValueKind.Array || input.GetArrayLength() is < 1 or > 32)
        {
            Errors.Add(new("invalid_input", "input", "Provide a JSON object or an array of one to 32 named inputs."));
            return;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < input.GetArrayLength(); index++)
        {
            var path = $"input[{index}]";
            var item = input[index];
            if (item.ValueKind != JsonValueKind.Object)
            {
                Errors.Add(new("invalid_input_group", path, "Provide an object with InputRuleName and Parameters."));
                continue;
            }

            var members = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var member in item.EnumerateObject())
            {
                if (!member.Name.Equals("InputRuleName", StringComparison.OrdinalIgnoreCase) &&
                    !member.Name.Equals("Parameters", StringComparison.OrdinalIgnoreCase))
                    Errors.Add(new("unknown_input_group_property", path, $"Unexpected property '{member.Name}'."));
                else if (!members.TryAdd(member.Name, member.Value))
                    Errors.Add(new("duplicate_input", path, $"Provide '{member.Name}' once."));
            }

            var nameValue = members.GetValueOrDefault("InputRuleName");
            var name = nameValue.ValueKind == JsonValueKind.String ? nameValue.GetString() : null;
            var parameters = members.GetValueOrDefault("Parameters");
            if (name is null || !StudioValidator.FieldPattern().IsMatch(name))
                Errors.Add(new("invalid_input_group", path + ".InputRuleName", "Start with a letter and use up to 40 letters, digits or underscores."));
            else if (!seen.Add(name))
                Errors.Add(new("duplicate_input_group", path + ".InputRuleName", $"Provide input group '{name}' once."));
            else if (parameters.ValueKind == JsonValueKind.Object)
                groups.Add(name, parameters);

            if (parameters.ValueKind != JsonValueKind.Object)
                Errors.Add(new("invalid_parameters", path + ".Parameters", "Provide the group's parameters as a JSON object."));
            else
                CheckDuplicates(parameters, path + ".Parameters");
        }
    }

    public bool TryGet(InputField field, out JsonElement value)
    {
        value = default;
        if (field.Group is null)
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(field.Name, out value);

        if (root.ValueKind == JsonValueKind.Object)
            root.TryGetProperty(field.Group, out value);
        else
            groups.TryGetValue(field.Group, out value);

        foreach (var segment in field.Name.Split('.'))
        {
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(segment, out value))
                return false;
        }

        return true;
    }

    private void CheckDuplicates(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                var childPath = path + "." + property.Name;
                if (!names.Add(property.Name))
                    Errors.Add(new("duplicate_input", childPath, "Provide each input field once."));
                else
                    CheckDuplicates(property.Value, childPath);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            for (var index = 0; index < element.GetArrayLength(); index++)
                CheckDuplicates(element[index], $"{path}[{index}]");
        }
    }
}
