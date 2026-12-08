using MySync.Application.Sync.Run;
using SharedKernel;

namespace MySync.Mcp;

/// <summary>How <c>mysync mcp</c> was started (CLAUDE.md §10h). Built by the CLI, which owns the exit codes and the redaction.</summary>
public sealed record McpConnectorOptions
{
    /// <summary>mysync's version, reported as the server's.</summary>
    public required string Version { get; init; }

    /// <summary>The folders the local tools may use (<c>--allow</c>), and the start folder.</summary>
    public required McpAllowedFolders Allowed { get; init; }

    /// <summary><c>--allow-secret-values</c>: <c>kv_get</c> returns values.</summary>
    public bool AllowSecretValues { get; init; }

    /// <summary><c>--read-only</c>: only the read-only tools are exposed.</summary>
    public bool ReadOnly { get; init; }

    /// <summary><c>--no-delete</c>: <c>delete_share</c> isn't exposed.</summary>
    public bool NoDelete { get; init; }

    /// <summary>How long one <c>search_local_text</c> may run before it returns what it found.</summary>
    public TimeSpan SearchTimeLimit { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>How long a transfer tool waits for its job before answering with the job's ID (20 s; tests shorten it).</summary>
    public TimeSpan JobWait { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// The large first upload (CLAUDE.md §9): above this many files, or <see cref="LargeTotalBytes"/>, a first
    /// upload needs <c>confirm_large</c>. The CLI's own thresholds (<c>SyncCommands</c>), passed in.
    /// </summary>
    public required int LargeFileCount { get; init; }

    /// <summary>See <see cref="LargeFileCount"/>.</summary>
    public required long LargeTotalBytes { get; init; }

    /// <summary>The CLI's exit code for an error (CLAUDE.md §10 "Exit codes"): nothing below <c>apps/</c> knows the table.</summary>
    public required Func<Error, int> ExitCodeOf { get; init; }

    /// <summary>The CLI's exit code for a sync's report (conflicts 3, skipped paths 9).</summary>
    public required Func<SyncReport, int> SyncExitCodeOf { get; init; }

    /// <summary>The CLI's redaction (connection strings, AWS secrets, presigned URLs), applied to every error text.</summary>
    public required Func<string?, string> Redact { get; init; }
}
