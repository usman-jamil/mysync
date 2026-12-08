using SharedKernel;
using Result = SharedKernel.Result;

namespace MySync.Mcp.Tools;

internal static class Checks
{
    /// <summary>The first failure among a tool's argument checks, or success.</summary>
    public static Result First(params ReadOnlySpan<Result> results)
    {
        foreach (Result result in results)
        {
            if (result.IsFailure)
            {
                return result;
            }
        }

        return Result.Success();
    }
}
