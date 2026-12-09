// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PaintClone.Mcp;

internal static class ToolArguments
{
    internal static bool Matches(JsonElement schema, JsonElement value)
    {
        if (schema.TryGetProperty("anyOf", out var alternatives) &&
            !alternatives.EnumerateArray().Any(option => Matches(option, value))) return false;

        if (schema.TryGetProperty("type", out var type))
        {
            bool valid = type.ValueKind == JsonValueKind.Array
                ? type.EnumerateArray().Any(option => MatchesType(option, value))
                : MatchesType(type, value);
            if (!valid) return false;
        }

        if (schema.TryGetProperty("enum", out var choices) &&
            !choices.EnumerateArray().Any(choice => choice.GetRawText() == value.GetRawText() ||
                choice.ValueKind == JsonValueKind.String && value.ValueKind == JsonValueKind.String &&
                string.Equals(choice.GetString(), value.GetString(), StringComparison.OrdinalIgnoreCase))) return false;

        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required) &&
                required.EnumerateArray().Any(name => !value.TryGetProperty(name.GetString()!, out _))) return false;
            bool hasProperties = schema.TryGetProperty("properties", out var properties);
            bool hasAdditional = schema.TryGetProperty("additionalProperties", out var additional);
            foreach (var property in value.EnumerateObject())
            {
                if (hasProperties && properties.TryGetProperty(property.Name, out var rule))
                {
                    if (!Matches(rule, property.Value)) return false;
                }
                else if (hasAdditional && (additional.ValueKind == JsonValueKind.False ||
                    additional.ValueKind == JsonValueKind.Object && !Matches(additional, property.Value))) return false;
            }
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            if (Outside(schema, value.GetArrayLength(), "minItems", "maxItems")) return false;
            if (schema.TryGetProperty("items", out var items) && !value.EnumerateArray().All(item => Matches(items, item)))
                return false;
        }
        if (value.TryGetFiniteNumber(out var numeric) && Outside(schema, numeric, "minimum", "maximum")) return false;
        return value.ValueKind != JsonValueKind.String || !schema.TryGetProperty("pattern", out var pattern) ||
            Regex.IsMatch(value.GetString()!, pattern.GetString()!, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    }

    private static bool MatchesType(JsonElement type, JsonElement value) =>
        type.ValueKind == JsonValueKind.String && (type.GetString() switch
        {
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "string" => value.ValueKind == JsonValueKind.String,
            "integer" => value.TryGetFiniteNumber(out var number) && Math.Truncate(number) == number,
            "number" => value.TryGetFiniteNumber(out _),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => false,
        });

    private static bool Outside(JsonElement schema, double value, string min, string max) =>
        schema.TryGetProperty(min, out var lower) && value < lower.GetDouble() ||
        schema.TryGetProperty(max, out var upper) && value > upper.GetDouble();

    private static bool TryGetFiniteNumber(this JsonElement value, out double number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number) && double.IsFinite(number);
    }
}
