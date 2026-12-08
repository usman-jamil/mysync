using System.Text.Json;
using SharedKernel;

namespace MySync.Mcp.Tools;

/// <summary>What a tool may do, which decides its annotations and whether <c>--read-only</c> / <c>--no-delete</c> leave it out.</summary>
internal enum ToolEffect
{
    /// <summary>Reads only (<c>readOnlyHint</c>); kept with <c>--read-only</c>.</summary>
    ReadOnly,

    /// <summary>Changes a share, a folder or a job, nothing that can't be had back.</summary>
    Changes,

    /// <summary>Removes something for good (<c>destructiveHint</c>).</summary>
    Destructive,
}

/// <summary>
/// One tool: its name, title and description (written for a model), its input schema (JSON Schema,
/// also the list of arguments it accepts), its effect, and the code that runs it. The list of them
/// is <see cref="ToolCatalog"/>; names and arguments are the connector's contract.
/// </summary>
internal sealed record ToolDefinition(
    string Name,
    string Title,
    string Description,
    string InputSchema,
    ToolEffect Effect,
    bool Idempotent,
    Func<ToolCall, CancellationToken, Task<Result<JsonElement>>> Run)
{
    /// <summary>The schema parsed once, for <c>tools/list</c>.</summary>
    public JsonElement Schema { get; } = Parse(InputSchema);

    /// <summary>The argument names the schema declares: any other argument is refused.</summary>
    public IReadOnlySet<string> ArgumentNames { get; } = Properties(Parse(InputSchema));

    private static JsonElement Parse(string schema)
    {
        using var document = JsonDocument.Parse(schema);
        return document.RootElement.Clone();
    }

    private static HashSet<string> Properties(JsonElement schema) =>
        schema.TryGetProperty("properties", out JsonElement properties)
            ? [.. properties.EnumerateObject().Select(property => property.Name)]
            : [];
}
