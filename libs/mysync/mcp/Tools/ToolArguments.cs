using System.Text.Json;
using MySync.Domain.Mcp;
using SharedKernel;

namespace MySync.Mcp.Tools;

/// <summary>
/// A tool call's arguments, read by name with their types checked. Every problem is
/// <see cref="McpErrors.InvalidArgument"/>, naming the argument (never echoing its value: it may be a secret).
/// </summary>
internal sealed class ToolArguments(string tool, IReadOnlyDictionary<string, JsonElement> values)
{
    public static ToolArguments Empty(string tool) => new(tool, new Dictionary<string, JsonElement>(StringComparer.Ordinal));

    /// <summary>An argument the tool doesn't take, if there is one.</summary>
    public Result CheckKnown(IReadOnlySet<string> names)
    {
        string? unknown = values.Keys.Where(name => !names.Contains(name)).Order(StringComparer.Ordinal).FirstOrDefault();
        if (unknown is null)
        {
            return Result.Success();
        }

        string accepted = names.Count == 0 ? "none" : string.Join(", ", names.Order(StringComparer.Ordinal));
        return Result.Failure(McpErrors.InvalidArgument(tool, $"it takes no argument '{unknown}'. Arguments: {accepted}."));
    }

    public Result<string> RequiredString(string name)
    {
        Result<string?> value = OptionalString(name);
        if (value.IsFailure)
        {
            return Result.Failure<string>(value.Error);
        }

        return string.IsNullOrEmpty(value.Value)
            ? Result.Failure<string>(McpErrors.InvalidArgument(tool, $"'{name}' is required."))
            : value.Value;
    }

    public Result<string?> OptionalString(string name)
    {
        if (!values.TryGetValue(name, out JsonElement element) || element.ValueKind == JsonValueKind.Null)
        {
            return Result.Success<string?>(null);
        }

        return element.ValueKind == JsonValueKind.String
            ? Result.Success<string?>(element.GetString())
            : Result.Failure<string?>(McpErrors.InvalidArgument(tool, $"'{name}' must be a string."));
    }

    public Result<bool> OptionalBool(string name, bool fallback = false)
    {
        if (!values.TryGetValue(name, out JsonElement element) || element.ValueKind == JsonValueKind.Null)
        {
            return fallback;
        }

        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => Result.Failure<bool>(McpErrors.InvalidArgument(tool, $"'{name}' must be true or false.")),
        };
    }

    /// <summary>A whole number in <paramref name="minimum"/>–<paramref name="maximum"/>, or <paramref name="fallback"/> when absent.</summary>
    public Result<int> OptionalInt(string name, int fallback, int minimum, int maximum)
    {
        if (!values.TryGetValue(name, out JsonElement element) || element.ValueKind == JsonValueKind.Null)
        {
            return fallback;
        }

        return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int value) && value >= minimum && value <= maximum
            ? value
            : Result.Failure<int>(McpErrors.InvalidArgument(tool, $"'{name}' must be a whole number from {minimum} to {maximum}."));
    }

    /// <summary>A list of strings (an absent one is empty).</summary>
    public Result<IReadOnlyList<string>> OptionalStrings(string name)
    {
        if (!values.TryGetValue(name, out JsonElement element) || element.ValueKind == JsonValueKind.Null)
        {
            return Result.Success<IReadOnlyList<string>>([]);
        }

        if (element.ValueKind != JsonValueKind.Array || element.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))
        {
            return Result.Failure<IReadOnlyList<string>>(McpErrors.InvalidArgument(tool, $"'{name}' must be a list of strings."));
        }

        return Result.Success<IReadOnlyList<string>>([.. element.EnumerateArray().Select(item => item.GetString()!)]);
    }
}
