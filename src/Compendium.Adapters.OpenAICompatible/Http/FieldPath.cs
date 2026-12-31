// -----------------------------------------------------------------------
// <copyright file="FieldPath.cs" company="Sassy Solutions">
//     Copyright (c) 2026 Sassy Solutions. Licensed under the MIT License.
//     See LICENSE in the project root for license information.
// </copyright>
// -----------------------------------------------------------------------

namespace Compendium.Adapters.OpenAICompatible.Http;

/// <summary>
/// Reads a field by its path: property names separated by dots, each going through its array when it ends with
/// <c>[]</c> (<c>data[]</c>, <c>pricing[].price.usd</c>; <c>[]</c> alone when the root is the array). Nothing else: no
/// filter, no index, no expression.
/// </summary>
internal static class FieldPath
{
    internal const int MaxDepth = UsagePaths.MaxDepth;

    private const string Each = "[]";

    public static bool IsValid(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var steps = path.Split('.');
        return steps.Length <= MaxDepth && steps.Select((s, i) => (Step: s, Place: i)).All(s =>
        {
            var name = NameOf(s.Step);
            return (name.Length > 0 || (s.Place == 0 && s.Step == Each)) && name.IndexOfAny(['[', ']', '*', '?', '$', '(', ')']) < 0;
        });
    }

    /// <summary>Every value at <paramref name="path"/>, none when it is not there.</summary>
    public static IEnumerable<JsonElement> Read(JsonElement root, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return [];
        }

        IEnumerable<JsonElement> values = [root];
        foreach (var step in path.Split('.'))
        {
            var name = NameOf(step);
            if (name.Length > 0)
            {
                values = values.SelectMany(v => Property(v, name));
            }

            if (step.EndsWith(Each, StringComparison.Ordinal))
            {
                values = values.SelectMany(v => v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToList() : []);
            }
        }

        return values;
    }

    /// <summary>The value at <paramref name="path"/>, <see langword="null"/> when there is none or several.</summary>
    public static JsonElement? One(JsonElement root, string? path)
    {
        var values = Read(root, path).Take(2).ToList();
        return values.Count == 1 ? values[0] : null;
    }

    /// <summary>A text, a number or a boolean as text; <see langword="null"/> for anything else.</summary>
    public static string? TextOf(JsonElement? value) => value switch
    {
        { ValueKind: JsonValueKind.String } text => string.IsNullOrWhiteSpace(text.GetString()) ? null : text.GetString(),
        { ValueKind: JsonValueKind.Number } number => number.GetRawText(),
        { ValueKind: JsonValueKind.True } => "true",
        { ValueKind: JsonValueKind.False } => "false",
        _ => null,
    };

    private static string NameOf(string step) =>
        step.EndsWith(Each, StringComparison.Ordinal) ? step[..^Each.Length] : step;

    private static JsonElement[] Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? [property] : [];
}
