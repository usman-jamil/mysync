using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MySync.Domain.Mcp;
using SharedKernel;

namespace MySync.Mcp;

/// <summary>
/// <c>mysync mcp --print-config</c> (CLAUDE.md §10h): the snippet that adds this binary to a client.
/// Placeholders for every storage setting, <b>never a value</b>, whatever the environment holds: the
/// output is pasted into files and chats. Formats as each client documents them (checked 2026-12-08).
/// </summary>
public static class McpClientConfig
{
    public const string ClaudeCode = "claude-code";
    public const string ClaudeDesktop = "claude-desktop";

    /// <summary>The placeholder for <c>--allow</c> in Claude Desktop, which starts the connector in no useful folder.</summary>
    public const string AllowPlaceholder = "<a folder mysync may use>";

    /// <summary>
    /// Claude Code: one <c>claude mcp add</c> line (it inherits the terminal's environment, so no
    /// setting is in it). Claude Desktop: a <c>claude_desktop_config.json</c> entry, with the chosen
    /// provider's variables as placeholders and <c>--allow</c>.
    /// </summary>
    /// <param name="client"><see cref="ClaudeCode"/> or <see cref="ClaudeDesktop"/>.</param>
    /// <param name="executable">This binary's absolute path.</param>
    /// <param name="s3">Whether <c>MYSYNC_PROVIDER</c> chooses S3 (its variables), else Azure's.</param>
    /// <param name="windows">Quote the command line for cmd and PowerShell rather than a POSIX shell.</param>
    public static Result<string> Build(string client, string executable, bool s3, bool windows)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrEmpty(executable);
        return client.Trim() switch
        {
            ClaudeCode => $"claude mcp add --transport stdio mysync -- {Quote(executable, windows)} mcp{Environment.NewLine}",
            ClaudeDesktop => Desktop(executable, s3),
            _ => Result.Failure<string>(McpErrors.UnknownClient(client)),
        };
    }

    /// <summary>The variables Claude Desktop must be given, with a placeholder each (the provider's own only, as the connector reads only those).</summary>
    public static IReadOnlyList<(string Name, string Placeholder)> DesktopVariables(bool s3) => s3
        ?
        [
            ("MYSYNC_PROVIDER", "s3"),
            ("MYSYNC_S3_BUCKET", "<your share bucket>"),
            ("MYSYNC_S3_REGION", "<its region, e.g. eu-west-1>"),
            ("AWS_PROFILE", "<an AWS profile with the share bucket's permissions>"),
        ]
        : [("AZURE_STORAGE_CONNECTION_STRING", "<a connection string for the share storage account>")];

    private static string Desktop(string executable, bool s3)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter json = new(buffer, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartObject();
            json.WriteStartObject("mcpServers");
            json.WriteStartObject("mysync");
            json.WriteString("command", executable);
            json.WriteStartArray("args");
            json.WriteStringValue("mcp");
            json.WriteStringValue("--allow");
            json.WriteStringValue(AllowPlaceholder);
            json.WriteEndArray();
            json.WriteStartObject("env");
            foreach ((string name, string placeholder) in DesktopVariables(s3))
            {
                json.WriteString(name, placeholder);
            }

            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray()) + Environment.NewLine;
    }

    /// <summary>Bare when it holds nothing a shell reads specially; else POSIX single quotes, or double quotes on Windows (where a path can't hold <c>"</c>).</summary>
    private static string Quote(string path, bool windows)
    {
        if (path.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '\\' or '.' or '_' or '-' or ':'))
        {
            return path;
        }

        return windows ? $"\"{path}\"" : $"'{path.Replace("'", "'\\''", StringComparison.Ordinal)}'";
    }
}
