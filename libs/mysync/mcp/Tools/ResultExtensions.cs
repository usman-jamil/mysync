using System.Text.Json;
using SharedKernel;

namespace MySync.Mcp.Tools;

internal static class ResultExtensions
{
    /// <summary>A handler's response turned into a tool's JSON, or its error passed on.</summary>
    public static Result<JsonElement> ToJson<T>(this Result<T> result, Func<T, JsonElement> map) =>
        result.IsFailure ? Result.Failure<JsonElement>(result.Error) : map(result.Value);
}
