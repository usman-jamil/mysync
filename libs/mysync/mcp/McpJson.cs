using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MySync.JsonContract;

namespace MySync.Mcp;

/// <summary>
/// The JSON a tool returns: the CLI's <c>--json</c> documents where a command exists (<c>MySync.JsonContract</c>),
/// written compact; source-generated, no reflection.
/// </summary>
internal static class McpJson
{
    private static readonly JsonSerializerOptions Compact = new(JsonContractContext.Default.Options)
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static JsonContractContext Contract { get; } = new(Compact);

    public static JsonElement Element<T>(T value, JsonTypeInfo<T> type) => JsonSerializer.SerializeToElement(value, type);

    /// <summary>A result as text, for clients that read the text content only.</summary>
    public static string Text(JsonElement element) => JsonSerializer.Serialize(element, Contract.JsonElement);
}
