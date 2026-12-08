using System.Text.Json;
using Shouldly;
using Xunit;

namespace MySync.Mcp.UnitTests;

/// <summary><c>--print-config</c>'s snippets (CLAUDE.md §10h): each client's documented format, placeholders only.</summary>
public sealed class ClientConfigTests
{
    [Fact]
    public void ClaudeCode_Should_BeOneClaudeMcpAddLine()
    {
        string line = McpClientConfig.Build("claude-code", "/home/usman/.local/bin/mysync", s3: false, windows: false).Value;

        line.TrimEnd().ShouldBe("claude mcp add --transport stdio mysync -- /home/usman/.local/bin/mysync mcp");
    }

    [Theory]
    [InlineData("/Users/usman/my tools/mysync", false, "'/Users/usman/my tools/mysync'")]
    [InlineData("/opt/it's/mysync", false, @"'/opt/it'\''s/mysync'")]
    [InlineData(@"C:\Users\Usman\AppData\Local\Programs\mysync\mysync.exe", true, @"C:\Users\Usman\AppData\Local\Programs\mysync\mysync.exe")]
    [InlineData(@"C:\Program Files\mysync\mysync.exe", true, "\"C:\\Program Files\\mysync\\mysync.exe\"")]
    public void ClaudeCode_Should_QuoteAPathAShellWouldSplit(string path, bool windows, string expected) =>
        McpClientConfig.Build("claude-code", path, s3: false, windows).Value.TrimEnd().ShouldBe($"claude mcp add --transport stdio mysync -- {expected} mcp");

    [Theory]
    [InlineData(false, new[] { "AZURE_STORAGE_CONNECTION_STRING" })]
    [InlineData(true, new[] { "MYSYNC_PROVIDER", "MYSYNC_S3_BUCKET", "MYSYNC_S3_REGION", "AWS_PROFILE" })]
    public void ClaudeDesktop_Should_BeAConfigEntry_WithTheProvidersVariablesAsPlaceholders_AndAllow(bool s3, string[] variables)
    {
        string text = McpClientConfig.Build("claude-desktop", @"C:\Program Files\mysync\mysync.exe", s3, windows: true).Value;

        using var json = JsonDocument.Parse(text);
        JsonElement server = json.RootElement.GetProperty("mcpServers").GetProperty("mysync");
        server.GetProperty("command").GetString().ShouldBe(@"C:\Program Files\mysync\mysync.exe");
        server.GetProperty("args").EnumerateArray().Select(a => a.GetString()).ShouldBe(["mcp", "--allow", McpClientConfig.AllowPlaceholder]);
        JsonElement env = server.GetProperty("env");
        env.EnumerateObject().Select(p => p.Name).ShouldBe(variables);
        foreach (JsonProperty variable in env.EnumerateObject().Where(p => p.Name != "MYSYNC_PROVIDER"))
        {
            variable.Value.GetString().ShouldStartWith("<");
        }

        text.ShouldContain("\"<a folder mysync may use>\""); // readable, not \u003C-escaped
    }

    [Fact]
    public void AnotherClient_Should_BeRefused() =>
        McpClientConfig.Build("vscode", "/bin/mysync", s3: false, windows: false).Error.Code.ShouldBe("Mcp.UnknownClient");
}
