namespace MySync.Cli.Rendering;

/// <summary><c>mysync web --json</c> (CLAUDE.md §10g): one document once it listens, then nothing.</summary>
internal static partial class JsonOutput
{
    /// <summary>
    /// Written when the server listens, not when it ends, so it carries no <c>exitCode</c>. The
    /// <c>url</c> holds the session token by design: it is the link to open.
    /// </summary>
    public static void WriteWebStarted(string url, int port, string folder, string shareId, string? shareName) =>
        Emit(new WebJson("web", url, port, folder, shareId, shareName), Context.WebJson);
}

internal sealed record WebJson(string Command, string Url, int Port, string Folder, string ShareId, string? ShareName);
